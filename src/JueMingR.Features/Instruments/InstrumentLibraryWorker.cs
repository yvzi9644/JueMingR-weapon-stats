using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using JueMingR.Platform.Instruments;

namespace JueMingR.Features.Instruments
{
    public sealed partial class InstrumentLibraryWorker
    {
        public const int MaximumEntries = 512;
        public const int MaximumSelection = 128;
        private const int MaximumSources = 8 * 1024 * 1024;
        // All eight versions of a parsed source share a 32 MiB event pool.
        // Each event's grid, time, index and pitch occupy 24 bytes on x86.
        private const int MaximumEvents = 32 * 1024 * 1024 / 24;
        private const string NoSpace = "曲库音符过多，请删除其他曲目后重试。";

        private enum Command { Refresh, OpenFolder, Import, Rename, Delete }
        private sealed class Edit
        {
            internal Command Action;
            internal IInstrumentFile[] Files;
            internal string Id, Name;
            internal long Ticket;
        }

        private readonly IInstrumentLibraryStorage storage;
        private readonly object gate = new object();
        private readonly Thread thread;
        private volatile InstrumentLibrarySnapshot current = InstrumentLibrarySnapshot.Empty;
        private Edit request;
        private volatile bool stopping, cancelImport;
        private CancellationTokenSource active;
        private string generating;

        // Only the worker changes the list. Each pending group shares the
        // same bytes, but keeps independent file identities and display names.
        private List<InstrumentEntry> entries = new List<InstrumentEntry>();
        private readonly Queue<List<int>> pending = new Queue<List<int>>();
        private int events, imported;
        private long completed;
        private bool writable;
        private string message, renamedId;

        public InstrumentLibraryWorker(IInstrumentLibraryStorage storage)
        {
            this.storage = storage;
            thread = new Thread(Run) { IsBackground = true, Name = "JueMingR.InstrumentLibrary" };
            thread.Start();
        }

        public InstrumentLibrarySnapshot Current => current;
        public long Refresh() => Submit(new Edit { Action = Command.Refresh });
        public long OpenFolder() => Submit(new Edit { Action = Command.OpenFolder });
        public long Import(IReadOnlyList<IInstrumentFile> files)
        {
            if (files == null || files.Count == 0 || files.Count > MaximumSelection) return 0;
            var batch = new IInstrumentFile[files.Count];
            for (int i = 0; i < batch.Length; i++) batch[i] = files[i];
            return Submit(new Edit { Action = Command.Import, Files = batch });
        }

        public long Rename(string id, string name) => !InstrumentScoreReader.ValidName(name) ? 0 :
            Submit(new Edit { Action = Command.Rename, Id = id, Name = name });
        public long Delete(string id) => Submit(new Edit { Action = Command.Delete, Id = id });

        private long Submit(Edit edit)
        {
            lock (gate)
            {
                var published = current;
                if (stopping || request != null || published == InstrumentLibrarySnapshot.Empty) return 0;
                if (edit.Action != Command.Refresh && edit.Action != Command.OpenFolder && !published.Writable) return 0;
                if ((edit.Action == Command.Delete || edit.Action == Command.Rename) &&
                    published.Find(edit.Id)?.CanEdit != true) return 0;
                edit.Ticket = published.Completed + 1;
                request = edit;
                if (edit.Action == Command.Delete && generating == edit.Id) active.Cancel();
                Monitor.Pulse(gate);
                return edit.Ticket;
            }
        }

        public bool Stop(int milliseconds)
        {
            lock (gate)
            {
                stopping = true;
                if (milliseconds <= 0) cancelImport = true;
                active?.Cancel();
                Monitor.Pulse(gate);
            }
            // Never join on the frame thread. Accepted writes can finish
            // during process exit. The worker alone releases a busy lease.
            if (milliseconds > 0 && thread.Join(milliseconds)) return true;
            cancelImport = true;
            return false;
        }

        private void Publish() => current = new InstrumentLibrarySnapshot(
            entries.ToArray(), writable, message, completed, imported, renamedId);

        private void Run()
        {
            try
            {
                Execute(new Edit { Action = Command.Refresh });
                var progress = new Stopwatch();
                while (true)
                {
                    Edit edit;
                    lock (gate)
                    {
                        while (request == null && !stopping && pending.Count == 0) Monitor.Wait(gate);
                        edit = request;
                        if (edit == null)
                        {
                            if (stopping) return;
                            generating = entries[pending.Peek()[0]].Id;
                            active = new CancellationTokenSource();
                        }
                    }

                    if (edit != null)
                    {
                        Execute(edit);
                        progress.Reset();
                    }
                    else
                    {
                        Generate(pending.Dequeue());
                        // Show the first result promptly. Coalesce further
                        // snapshots so a batch of short scores cannot force a
                        // UI rebuild per file. A command publishes its own rows.
                        if (!progress.IsRunning || progress.ElapsedMilliseconds >= 100 || pending.Count == 0)
                        {
                            lock (gate)
                            {
                                if (!stopping && request == null) Publish();
                            }
                            progress.Restart();
                        }
                    }
                }
            }
            catch (Exception)
            {
                lock (gate)
                {
                    stopping = true;
                    writable = false;
                    message = "曲库处理已中断，请退出游戏后检查曲库文件。";
                    if (request != null) completed = request.Ticket;
                    for (int i = 0; i < entries.Count; i++)
                        if (entries[i].Pending) entries[i] = entries[i].Complete(null, "生成已中断。");
                    Publish();
                }
            }
            finally { storage.Dispose(); }
        }

        private void Execute(Edit edit)
        {
            imported = 0;
            message = renamedId = null;
            try
            {
                switch (edit.Action)
                {
                    case Command.Refresh: Load(edit.Ticket != 0); break;
                    case Command.OpenFolder: if (!stopping) storage.OpenFolder(); break;
                    case Command.Import: ImportFiles(edit.Files); break;
                    default: ChangeFile(edit); break;
                }
            }
            catch (Exception error)
            {
                // Keep the last confirmed rows. Unconfirmed changes are
                // reconciled by an explicit refresh, never by a blind retry.
                if (edit.Action == Command.Refresh || edit.Action == Command.Import) writable = false;
                message = error is FormatException ? error.Message :
                    edit.Action == Command.OpenFolder ? "无法打开曲库文件夹。" :
                    edit.Action == Command.Refresh || edit.Action == Command.Import ? "无法读取曲库，请检查文件后刷新。" :
                    "无法确认文件是否已更改，请刷新曲库。";
            }
            if (edit.Action != Command.OpenFolder) PreparePending();
            lock (gate)
            {
                completed = edit.Ticket;
                request = null;
                Publish();
            }
        }

        // Rebuild only after a list operation. Each parse then charges the
        // actual immutable event arrays once, without rescanning all songs.
        private void PreparePending()
        {
            events = 0;
            pending.Clear();
            var retained = new HashSet<InstrumentSong>();
            foreach (var entry in entries)
                if (entry.Song != null && retained.Add(entry.Song)) events += entry.RequiredEvents;

            var groups = new Dictionary<InstrumentSource, List<int>>();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                // Remember the actual cost of an excluded score. A no-op
                // refresh or a rename cannot launch another oversized parse.
                if (entry.Song == null && entry.RequiredEvents > 0 && entry.RequiredEvents <= MaximumEvents - events)
                    entries[i] = entry = entry.Queue();
                if (!entry.Pending) continue;
                if (!groups.TryGetValue(entry.Source, out var group))
                {
                    groups.Add(entry.Source, group = new List<int>());
                    pending.Enqueue(group);
                }
                group.Add(i);
            }
        }

        private void Generate(List<int> group)
        {
            var source = entries[group[0]];
            InstrumentSong song = null;
            int count = 0;
            string reason = null;
            try
            {
                song = InstrumentSong.Parse(source.Source.Bytes, active.Token);
                foreach (var version in song.Versions) count += version.Events.Count;
                if (count > MaximumEvents - events) { song = null; reason = NoSpace; }
            }
            catch (OperationCanceledException) { }
            catch (FormatException e) { reason = e.Message; }
            catch (Exception) { reason = "无法生成演奏版本。"; }

            lock (gate)
            {
                // A deletion can race a completed parse. Never publish a
                // cancelled result. Rebuilding the queue after the command
                // restores any remaining copies, even if recycling failed.
                bool cancelled = active.IsCancellationRequested;
                active.Dispose();
                active = null;
                generating = null;
                if (cancelled) return;
                if (song != null) events += count;
                foreach (int i in group) entries[i] = entries[i].Complete(song, reason, count);
            }
        }
    }
}
