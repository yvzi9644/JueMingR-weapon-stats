using System;
using System.Collections.Generic;
using JueMingR.Platform.Instruments;

namespace JueMingR.Features.Instruments
{
    public sealed partial class InstrumentLibraryWorker
    {
        private IReadOnlyList<InstrumentStoredFile> Scan(out string warning) =>
            storage.Scan(MaximumEntries, InstrumentSong.MaximumBytes, MaximumSources, out warning);

        private void Load(bool refresh)
        {
            var files = Scan(out var warning);
            Reconcile(files);
            writable = true;
            message = warning ?? (refresh ? $"曲库已刷新，共 {entries.Count} 首。" : null);
        }

        // A refresh may reuse an arrangement by content, but only the same
        // physical revision can retain its ID. Directory order must not move
        // existing rows just because a preceding import put new files first.
        private void Reconcile(IReadOnlyList<InstrumentStoredFile> files)
        {
            var previous = new Dictionary<string, InstrumentEntry>();
            var parsed = new Dictionary<InstrumentSource, InstrumentEntry>();
            foreach (var entry in entries)
            {
                if (entry.Identity != null) previous.Add(entry.Identity, entry);
                if (entry.Source != null && !entry.Pending) parsed[entry.Source] = entry;
            }

            var fresh = new List<InstrumentEntry>(files.Count);
            var retained = new Dictionary<string, InstrumentEntry>();
            foreach (var file in files)
            {
                if (file.Error != null || file.Source == null || string.IsNullOrEmpty(file.Identity))
                {
                    fresh.Add(new InstrumentEntry(file, null));
                    continue;
                }
                if (previous.TryGetValue(file.Identity, out var old))
                {
                    retained.Add(old.Id, old.Rename(file));
                    continue;
                }

                var source = new InstrumentSource(file.Source);
                var added = new InstrumentEntry(file, source);
                if (parsed.TryGetValue(source, out var cached))
                    added = added.Complete(cached.Song, cached.Status, cached.RequiredEvents);
                fresh.Add(added);
            }
            foreach (var entry in entries)
                if (retained.TryGetValue(entry.Id, out var row)) fresh.Add(row);
            entries = fresh;
        }

        private void ChangeFile(Edit edit)
        {
            int index = entries.FindIndex(e => e.Id == edit.Id);
            if (index < 0 || !entries[index].CanEdit)
            {
                message = "无法确认这份乐谱，请刷新曲库。";
                return;
            }
            var entry = entries[index];
            if (edit.Action == Command.Delete)
            {
                storage.DeleteToRecycle(entry.Name, entry.Identity);
                entries.RemoveAt(index);
                message = "已移至曲库旁的 recycle 文件夹。";
                return;
            }

            if (entry.Name != edit.Name)
            {
                // The storage owner chooses a free suffix. A successful
                // rename can therefore differ from the submitted draft.
                var file = storage.Rename(entry.Name, entry.Identity, edit.Name);
                entries[index] = entry.Rename(file);
                if (file.Name != edit.Name) message = "已有同名乐谱，已改为「" + file.Name + "」。";
            }
            renamedId = entry.Id;
        }

        private sealed class Selection
        {
            internal string Name, Error;
            internal InstrumentSource Source;
            internal bool Deferred;
        }

        private static Selection ReadSelection(IInstrumentFile file, HashSet<InstrumentSource> seen, int remaining)
        {
            byte[] bytes;
            string name;
            try { bytes = file.Read(InstrumentSong.MaximumBytes, out name); }
            catch (FormatException e) { return new Selection { Error = e.Message }; }
            catch (Exception) { return new Selection { Error = "未能读取文件，请重新选择。" }; }
            if (bytes == null || bytes.Length > InstrumentSong.MaximumBytes)
                return new Selection { Error = "未能读取所选乐谱。" };
            var source = new InstrumentSource(bytes);
            if (seen.Contains(source)) return new Selection { Error = "曲库中已有相同乐谱。", Deferred = true };
            if (bytes.Length > remaining) return new Selection { Error = "曲库文件合计不能超过 8 MiB。", Deferred = true };
            return new Selection { Name = name, Source = source };
        }

        private Selection[] Stage(IInstrumentFile[] files, HashSet<InstrumentSource> seen, int remaining)
        {
            // Reservations bound the initial read phase. A skipped source
            // holds no bytes and may be eligible if an earlier copy fails.
            var reserved = new HashSet<InstrumentSource>(seen);
            var staged = new Selection[files.Length];
            int slots = MaximumEntries - entries.Count;
            for (int i = 0; i < files.Length && slots > 0 && !cancelImport; i++)
            {
                var selection = ReadSelection(files[i], reserved, remaining);
                staged[i] = selection;
                if (selection.Source == null) continue;
                reserved.Add(selection.Source);
                remaining -= selection.Source.Bytes.Length;
                slots--;
            }
            return staged;
        }

        private void ImportFiles(IInstrumentFile[] files)
        {
            if (cancelImport) { message = "导入已取消。"; return; }

            // Incorporate external edits before deduplication. One scan for
            // the whole selection keeps both the worker and the storage
            // owner's capacity check on the same directory revision.
            var currentFiles = Scan(out var warning);
            Reconcile(currentFiles);
            if (!string.IsNullOrEmpty(warning)) { message = warning; return; }
            const string full = "曲库已满，最多 512 首";
            if (entries.Count >= MaximumEntries) { message = full; return; }

            var seen = new HashSet<InstrumentSource>();
            int remaining = MaximumSources;
            foreach (var entry in entries)
            {
                if (entry.Source == null) continue;
                remaining -= entry.Source.Bytes.Length;
                seen.Add(entry.Source);
            }

            var staged = Stage(files, seen, remaining);
            if (cancelImport) { message = "导入已取消。"; return; }

            // Cancellation above cannot leave a partial batch. Once copying
            // starts, only confirmed files own capacity and duplicate keys.
            var added = new List<InstrumentEntry>();
            string skipped = null;
            bool refused = false, overLimit = false;
            for (int i = 0; i < files.Length; i++)
            {
                if (entries.Count + added.Count >= MaximumEntries)
                {
                    overLimit = true;
                    break;
                }
                if (cancelImport) { skipped = "其余导入已取消。"; break; }
                // After a definite refusal the first deferred input can
                // displace the rest of the plan. Release it before reading
                // that suffix in order, at most once more per source.
                if (refused && staged != null && (staged[i] == null || staged[i].Deferred)) staged = null;
                var selection = staged?[i] ?? ReadSelection(files[i], seen, remaining);
                if (cancelImport) { skipped = "其余导入已取消。"; break; }
                string reason = selection.Error;
                try
                {
                    if (reason == null)
                    {
                        var file = storage.Create(selection.Name, selection.Source.Bytes);
                        added.Add(new InstrumentEntry(file, selection.Source));
                        seen.Add(selection.Source);
                        remaining -= selection.Source.Bytes.Length;
                    }
                }
                catch (FormatException e)
                {
                    // The storage owner reserves FormatException for a
                    // refusal before commit. Other files may still fit.
                    refused = true;
                    reason = e.Message;
                }
                catch (Exception)
                {
                    // Each copy is an independent commit. Do not count an
                    // uncertain write as either a success or a skipped file.
                    writable = false;
                    message = $"已导入 {added.Count} 份。第 {i + 1} 份保存结果不明，请刷新曲库。";
                    break;
                }
                if (reason != null && skipped == null)
                    skipped = files.Length == 1 ? reason : $"第 {i + 1} 份未导入，" + reason;
            }
            imported = added.Count;
            entries.InsertRange(0, added);
            if (message != null) return;
            if (overLimit && entries.Count >= MaximumEntries) message = $"已导入 {imported} 首，" + full;
            else if (files.Length == 1) message = skipped ?? "已导入曲目。";
            else message = $"已导入 {imported} 份乐谱" +
                (skipped == null ? "。" : $"，跳过 {files.Length - imported} 份。" + skipped);
        }
    }
}
