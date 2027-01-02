using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JueMingR.Infrastructure.Blueprint
{
    public sealed partial class FileBlueprintLibrary
    {
#if DEBUG
        public long DebugTemplateScans { get; private set; }
        public long DebugPackageBlockReads { get; private set; }
#endif
        // The same library worker schedules refresh slices and other reads.
        // Never expose a candidate to active projections via its real ID.
        public IEnumerable<int> RefreshSteps(Func<Guid, string, byte[], byte[], byte[]> metadata,
            Func<Guid, byte[], IEnumerable<bool>> validate)
        {
            Ready();
            if (rebuilding != null || metadata == null || validate == null) throw new InvalidOperationException("blueprint-refresh-busy");
            rebuilding = new Catalog();
            try
            {
                foreach (var binding in catalog.Bindings) rebuilding.Bindings.Add(binding.Key, binding.Value);
                var preferred = new List<string>(); var others = new List<string>();
                var old = new HashSet<Guid>();
                Guard(directory); Guard(Store);
#if DEBUG
                DebugTemplateScans++;
#endif
                foreach (string path in Directory.EnumerateFileSystemEntries(directory))
                {
                    string leaf = Path.GetFileName(path);
                    Guid id;
                    if (Guid.TryParseExact(leaf, "N", out id) && id != Guid.Empty && leaf == id.ToString("N")) old.Add(id);
                    else if (String.Equals(Path.GetExtension(path), ".jmbp", StringComparison.OrdinalIgnoreCase))
                    {
                        string stem = Path.GetFileNameWithoutExtension(path);
                        (catalog.Names.ContainsKey(stem) ? preferred : others).Add(path);
                    }
                    yield return 1;
                }
                foreach (string path in Directory.EnumerateFiles(Store, "*.migrating"))
                {
                    Guid id;
                    if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out id) && id != Guid.Empty) old.Add(id);
                    yield return 1;
                }
                int isolated = 0, legacyFiles = 0;
                var ambiguous = new HashSet<Guid>();
                preferred.AddRange(others);
                foreach (string path in preferred)
                {
                    using (var steps = Inspect(path, metadata, validate, ambiguous).GetEnumerator())
                    {
                        while (true)
                        {
                            bool more;
                            try { more = steps.MoveNext(); }
                            catch (Exception ex) when (Recoverable(ex))
                            {
                                isolated++;
                                if (ex.Message == "blueprint-import-v1") legacyFiles++;
                                break;
                            }
                            if (!more) break;
                            yield return steps.Current;
                        }
                    }
                    yield return 1;
                }
                var published = new List<Guid>();
                foreach (Guid id in old)
                {
                    using (var steps = Migrate(id, metadata, validate, published).GetEnumerator())
                    {
                        while (true)
                        {
                            bool more;
                            try { more = steps.MoveNext(); }
                            catch (Exception ex) when (Recoverable(ex)) { isolated++; break; }
                            if (!more) break;
                            yield return steps.Current;
                        }
                    }
                    yield return 1;
                }
                // Count the first member of each previously unknown conflict,
                // too. No bare enumeration order is allowed to choose an ID.
                isolated += ambiguous.Count;
                catalog = rebuilding; IsolatedCount = isolated;
                foreach (var index in liveIndexes) index.AttachMigratedPackage(catalog);
                RefreshNotice = isolated == 0 ? null : "有 " + isolated + " 项未加入图库，原件已保留。" +
                    (legacyFiles > 0 ? "旧版 .jmbp 请用“导入”打开。" : "请检查文件是否完整、被占用或身份冲突。");
                try { ReplaceCatalog(catalog); }
                catch (Exception ex) when (Recoverable(ex))
                {
                    catalogDamaged = RefreshNeeded = true;
                    RefreshNotice = "已读取蓝图，索引未保存，请检查目录后再次刷新。";
                }
                // Until the whole catalog is durable, live and restarted
                // readers still resolve these UUIDs through their old bytes.
                // Finalizing a single file before this switch creates a gap
                // on the next scheduling slice, including uncached blocks.
                if (!catalogDamaged) foreach (Guid id in published)
                {
                    string intent = Migration(id);
                    try { Guard(intent); Guard(intent + ".done"); File.Move(intent, intent + ".done"); }
                    catch (Exception ex) when (Recoverable(ex))
                    {
                        RefreshNeeded = true;
                        RefreshNotice = "蓝图已保存，部分迁移记录待确认，请再次刷新。";
                    }
                }
            }
            finally { rebuilding = null; validating = null; validationId = Guid.Empty; }
        }

        private IEnumerable<int> Inspect(string path, Func<Guid, string, byte[], byte[], byte[]> metadata,
            Func<Guid, byte[], IEnumerable<bool>> validate, HashSet<Guid> ambiguous)
        {
            Guard(path);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Package p = Package.Read(stream);
                string name = Path.GetFileNameWithoutExtension(path);
                if (!String.Equals(PackagePath(name), path, StringComparison.OrdinalIgnoreCase) ||
                    File.Exists(DeletedPath(p.Id))) throw new InvalidDataException("blueprint-package-retired");
                Entry prior;
                catalog.Items.TryGetValue(p.Id, out prior);
                string hash = Convert.ToBase64String(Hash(p.Root));
                string bound;
                if (ambiguous.Contains(p.Id) || catalog.Bindings.TryGetValue(p.Id, out bound) && bound != hash)
                    throw new InvalidDataException("blueprint-uuid-conflict");
                string original = Path.Combine(directory, p.Id.ToString("N"));
                if (!Directory.Exists(original) && Directory.Exists(Backup(p.Id))) original = Backup(p.Id);
                if (Directory.Exists(original))
                {
                    Guard(original);
                    var previous = Entry.From(p.Id, ReadBounded(Path.Combine(original, "metadata.json"), 65536));
                    if (previous.Deleted || previous.ContentHash != hash || File.Exists(Path.Combine(original, ".delete.bin")))
                        throw new InvalidDataException("blueprint-legacy-conflict");
                }
                foreach (int n in p.Verify(stream)) yield return n;
                byte[] bytes = metadata(p.Id, name, p.Root, prior?.Metadata);
                var entry = Entry.From(p.Id, bytes);
                if (entry.Deleted || entry.Name != name || entry.ContentHash != hash) throw new InvalidDataException("blueprint-metadata-disagreement");
                entry.Path = path; entry.Digest = p.Digest; entry.Length = p.Length; entry.Modified = File.GetLastWriteTimeUtc(path).Ticks;
                foreach (int n in ValidateCandidate(entry, p.Root, validate)) yield return n;
                Entry duplicate;
                if (rebuilding.Items.TryGetValue(entry.Id, out duplicate))
                {
                    if (!Equal(duplicate.Digest, entry.Digest))
                    {
                        if (!catalog.Bindings.ContainsKey(entry.Id))
                        {
                            rebuilding.Remove(entry.Id); rebuilding.Bindings.Remove(entry.Id);
                            ambiguous.Add(entry.Id);
                        }
                        throw new InvalidDataException("blueprint-uuid-conflict");
                    }
                    if (prior == null || prior.Name != entry.Name) yield break;
                }
                if (rebuilding.Names.TryGetValue(entry.Name, out Guid other) && other != entry.Id)
                    throw new InvalidDataException("blueprint-name-conflict");
                rebuilding.Put(entry);
            }
        }

        private IEnumerable<int> ValidateCandidate(Entry entry, byte[] root, Func<Guid, byte[], IEnumerable<bool>> validate)
        {
            validationId = Guid.NewGuid(); validating = entry;
            try { foreach (bool ignored in validate(validationId, root)) yield return 1; }
            finally { validating = null; validationId = Guid.Empty; }
        }

        // One migration owns exactly one UUID. The durable intent ties the
        // original metadata hash to the chosen title and immutable body. A
        // crash can leave the original directory on either side of the
        // archive move, or a published file awaiting catalog reconstruction.
        private IEnumerable<int> Migrate(Guid id, Func<Guid, string, byte[], byte[], byte[]> metadata,
            Func<Guid, byte[], IEnumerable<bool>> validate, List<Guid> published)
        {
            string origin = Path.Combine(directory, id.ToString("N"));
            string intent = Migration(id), archived = Backup(id), finished = intent + ".done";
            Guard(origin); Guard(intent); Guard(archived); Guard(finished);
            if (File.Exists(DeletedPath(id)) || File.Exists(finished)) yield break;
            bool resume = File.Exists(intent);
            if (Directory.Exists(archived) && (!resume || Directory.Exists(origin))) throw new IOException("blueprint-legacy-archive-conflict");
            string source = Asset(id);
            if (File.Exists(Path.Combine(source, ".delete.bin"))) yield break;
            ValidateCleanupNames(id, false);
            byte[] old = ReadBounded(Path.Combine(source, "metadata.json"), 65536);
            Entry before = Entry.From(id, old);
            if (before.Deleted) yield break;
            byte[] root = ReadBounded(Path.Combine(source, "content", "root.bin"), 65536);
            if (before.ContentHash != Convert.ToBase64String(Hash(root))) throw new InvalidDataException("blueprint-legacy-root");
            byte[] record;
            Guid ticket = Guid.NewGuid();
            if (resume)
            {
                byte[] data = ReadBounded(intent, 65600);
                if (data.Length <= 48) throw new InvalidDataException("blueprint-migration-incomplete");
                byte[] baseline = new byte[32]; Array.Copy(data, baseline, 32);
                if (!Equal(baseline, Hash(old))) throw new InvalidDataException("blueprint-legacy-metadata-changed");
                var bytes = new byte[16]; Array.Copy(data, 32, bytes, 0, bytes.Length); ticket = new Guid(bytes);
                record = new byte[data.Length - 48]; Array.Copy(data, 48, record, 0, record.Length);
            }
            else record = metadata(id, null, root, old);
            if (record == null) yield break;
            Entry row = Entry.From(id, record);
            if (row.Deleted || row.ContentHash != before.ContentHash) throw new InvalidDataException("blueprint-migration-binding");
            if (resume && !Equal(record, metadata(id, row.Name, root, record)))
                throw new InvalidDataException("blueprint-migration-record");
            string target = PackagePath(row.Name);
            Entry found;
            if (rebuilding.Items.TryGetValue(id, out found))
            {
                if (found.ContentHash != row.ContentHash) throw new InvalidDataException("blueprint-uuid-conflict");
                if (resume && Directory.Exists(archived)) published.Add(id);
                yield break;
            }
            if (NameTaken(row.Name, id)) throw new IOException("blueprint-legacy-name-conflict");
            foreach (int n in ValidateLayoutSteps(id, false, BitConverter.ToInt64(root, 24), 32)) yield return n;
            string candidate = Path.Combine(Store, ticket.ToString("N") + ".upgrade");
            Guard(candidate);
            // The intent was written only after sealing the candidate. A
            // missing candidate can mean the published file was removed.
            // Never re-create it from an archive on an ambiguous retry.
            if (!resume)
                foreach (int n in Pack(id, Path.Combine(source, "content"), root, candidate)) yield return n;
            using (var file = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Package p = Package.Read(file);
                if (p.Id != id || !Equal(p.Root, root)) throw new InvalidDataException("blueprint-migration-package");
                if (resume) foreach (int n in p.Verify(file)) yield return n;
                row.Digest = p.Digest; row.Length = p.Length; row.Path = candidate;
                foreach (int n in ValidateCandidate(row, root, validate)) yield return n;
            }
            if (!resume)
            {
                string temp = candidate + ".intent";
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(Hash(old), 0, 32); stream.Write(ticket.ToByteArray(), 0, 16);
                    stream.Write(record, 0, record.Length); stream.Flush(true);
                }
                File.Move(temp, intent);
            }
            if (Directory.Exists(origin))
            {
                foreach (var index in liveIndexes) index.TransferLegacyIndex(row);
                Directory.CreateDirectory(Path.GetDirectoryName(archived)); Guard(archived); Guard(origin);
                Directory.Move(origin, archived);
            }
            // Recheck the captured directory, never a path that can now be
            // occupied by an unrelated template. No backup is auto-deleted.
            Guard(archived);
            if (!Equal(old, ReadBounded(Path.Combine(archived, "metadata.json"), 65536)) ||
                !Equal(root, ReadBounded(Path.Combine(archived, "content", "root.bin"), 65536)) ||
                File.Exists(Path.Combine(archived, ".delete.bin"))) throw new IOException("blueprint-legacy-changed");
            using (var file = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var p = Package.Read(file);
                string indexPath = Path.Combine(archived, "content", "index.bin"); Guard(indexPath);
                using (var index = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (index.Length != p.Count * 32) throw new InvalidDataException("blueprint-archive-index-size");
                    byte[] expected = new byte[32];
                    for (long i = 0; i < p.Count; i++)
                    {
                        ReadExactly(index, expected);
                        string block = Path.Combine(archived, "content", "chunks", i.ToString("D20", System.Globalization.CultureInfo.InvariantCulture) + ".bin");
                        byte[] bytes = ReadBounded(block, MaximumBlockBytes);
                        if (!Equal(expected, Hash(bytes)) || !Equal(bytes, p.Block(file, i))) throw new IOException("blueprint-archive-changed");
                        yield return 1;
                    }
                }
            }
            MovePackage(candidate, target, id, row.ContentHash, row.Digest);
            row.Path = target; row.Modified = File.GetLastWriteTimeUtc(target).Ticks;
            rebuilding.Put(row); published.Add(id);
        }
    }
}
