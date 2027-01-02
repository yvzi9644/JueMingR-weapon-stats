using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using JueMingR.Platform.Blueprint;
using JueMingR.Platform.Settings;

namespace JueMingR.Infrastructure.Blueprint
{
    public sealed partial class FileBlueprintLibrary
    {
        private sealed class Entry
        {
            internal Guid Id;
            internal string Name, ContentHash, Identity, Path;
            internal byte[] Metadata, Digest;
            internal long Length, Modified;
            internal bool Deleted;

            // Features owns the title and schema. Extract only routing fields
            // from its encoded record; no directory or path is accepted here.
            internal static Entry From(Guid id, byte[] bytes)
            {
                if (bytes == null || bytes.Length < 1 || bytes.Length > 65536) throw new InvalidDataException("blueprint-metadata-size");
                var value = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 8 }
                    .Deserialize<Dictionary<string, object>>(new UTF8Encoding(false, true).GetString(bytes));
                if ((string)value["assetId"] != id.ToString("N")) throw new InvalidDataException("blueprint-metadata-id");
                return new Entry { Id = id, Name = (string)value["name"], ContentHash = (string)value["contentHash"],
                    Metadata = bytes, Identity = Convert.ToBase64String(Hash(bytes)), Deleted = (bool)value["deleted"] };
            }
        }

        private sealed class Catalog
        {
            internal readonly Dictionary<Guid, Entry> Items = new Dictionary<Guid, Entry>();
            internal readonly Dictionary<string, Guid> Names = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string, HashSet<Guid>> ByHash = new Dictionary<string, HashSet<Guid>>(StringComparer.Ordinal);
            // Keep the binding when a file is externally absent. It can come
            // back under a new name, but a different body cannot take its ID.
            internal readonly Dictionary<Guid, string> Bindings = new Dictionary<Guid, string>();
            internal void Remove(Guid id)
            {
                if (Items.TryGetValue(id, out Entry prior))
                {
                    Names.Remove(prior.Name); Items.Remove(id);
                    var set = ByHash[prior.ContentHash]; set.Remove(id);
                    if (set.Count == 0) ByHash.Remove(prior.ContentHash);
                }
            }
            internal void Put(Entry row)
            {
                if (Bindings.TryGetValue(row.Id, out string hash) && hash != row.ContentHash)
                    throw new InvalidDataException("blueprint-uuid-conflict");
                Bindings[row.Id] = row.ContentHash;
                Remove(row.Id);
                if (row.Deleted) return;
                Names.Add(row.Name, row.Id); Items.Add(row.Id, row);
                if (!ByHash.TryGetValue(row.ContentHash, out var group)) ByHash[row.ContentHash] = group = new HashSet<Guid>();
                group.Add(row.Id);
            }
        }

        private Catalog catalog = new Catalog();
        private Catalog rebuilding;
        private Guid validationId;
        private Entry validating;
        private Guid preparedAsset;
        private byte[] preparedDigest;
        private BlueprintCleanupProof retireProof;
        private string Store
        {
            get
            {
                // Production is .../blueprints/templates. A test or alternate
                // caller owning only a scratch directory cannot write above it.
                var info = new DirectoryInfo(directory);
                return info.Name.Equals("templates", StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(info.Parent?.Name, "blueprints", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(info.Parent.FullName, ".templates-store") : Path.Combine(directory, ".templates-store");
            }
        }
        private string CatalogPath => Path.Combine(Store, "catalog.bin");
        private string Pending(Guid id) => Path.Combine(Store, id.ToString("N") + ".candidate");
        private string DeletedPath(Guid id) => Path.Combine(Store, id.ToString("N") + ".deleted");
        private string Backup(Guid id) => Path.Combine(Store, "legacy", id.ToString("N"));
        private string Migration(Guid id) => Path.Combine(Store, id.ToString("N") + ".migrating");
        private string PackagePath(string name, bool checkFile = true)
        {
            if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.Trim() != name || name.EndsWith(".", StringComparison.Ordinal)) throw new InvalidDataException("blueprint-library-name");
            string device = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (device == "CON" || device == "AUX" || device == "PRN" || device == "NUL" || device == "CONIN$" || device == "CONOUT$" ||
                device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) || device.StartsWith("LPT", StringComparison.Ordinal)) &&
                "0123456789¹²³".IndexOf(device[3]) >= 0) throw new InvalidDataException("blueprint-library-device-name");
            string path = Path.Combine(directory, name + ".jmbp");
            if (path.Length >= 260 || name.Length > 250 || Path.GetFullPath(path) != path) throw new PathTooLongException();
            if (checkFile) Guard(path);
            return path;
        }

        public bool RefreshNeeded { get; private set; }
        public IEnumerable<string> Names { get { Ready(); return catalog.Names.Keys; } }
        public int IsolatedCount { get; private set; }
        public string RefreshNotice { get; private set; }
        public bool NameTaken(string name, Guid exceptId)
        {
            Ready();
            if ((rebuilding ?? catalog).Names.TryGetValue(name, out Guid other)) return other != exceptId;
            string path = PackagePath(name);
            if (catalog.Items.TryGetValue(exceptId, out Entry prior) && String.Equals(prior.Path, path, StringComparison.OrdinalIgnoreCase)) return false;
            return File.Exists(path) || Directory.Exists(path);
        }
        public bool HasIdentity(Guid id)
        {
            Ready();
            return catalog.Bindings.ContainsKey(id) || Directory.Exists(Asset(id)) || File.Exists(DeletedPath(id)) ||
                Directory.Exists(Backup(id)) || File.Exists(Pending(id)) || File.Exists(Migration(id)) || File.Exists(Migration(id) + ".done");
        }
        public IEnumerable<Guid> FindByContent(string contentHash)
        {
            Ready();
            HashSet<Guid> group;
            if (catalog.ByHash.TryGetValue(contentHash, out group)) foreach (Guid id in group) yield return id;
        }

        // Ordinary commits append one framed cache entry. Only a requested
        // refresh compacts the catalog. A partial frame invalidates the cache,
        // never the template, and never authorizes deletion of a template.
        private const int CatalogMagic = 0x32434D4A;
        private long catalogLength;
        private bool catalogDamaged;
        private void LoadCatalog(bool newDirectory)
        {
            Guard(Store); Directory.CreateDirectory(Store); Guard(Store); Guard(CatalogPath);
            if (!File.Exists(CatalogPath))
            {
                RefreshNeeded = !newDirectory;
                if (RefreshNeeded) RefreshNotice = "请刷新蓝图库，查找已有文件。";
                return;
            }
            try
            {
                var loaded = new Catalog();
                using (var stream = new FileStream(CatalogPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream))
                {
                    if (reader.ReadInt32() != CatalogMagic) throw new InvalidDataException("blueprint-catalog-version");
                    RefreshNeeded = reader.ReadBoolean();
                    while (stream.Position < stream.Length)
                    {
                        int size = reader.ReadInt32();
                        if (size < 48 || size > 66000) throw new InvalidDataException("blueprint-catalog-size");
                        byte[] body = reader.ReadBytes(size);
                        if (!Equal(Hash(body), reader.ReadBytes(32))) throw new InvalidDataException("blueprint-catalog-record");
                        using (var r = new BinaryReader(new MemoryStream(body, false)))
                        {
                            Guid id = new Guid(r.ReadBytes(16));
                            if (id == Guid.Empty) throw new InvalidDataException("blueprint-catalog-id");
                            string hash = Convert.ToBase64String(r.ReadBytes(32));
                            if (size == 48) { loaded.Bindings.Add(id, hash); continue; }
                            long length = r.ReadInt64(), modified = r.ReadInt64();
                            byte[] digest = r.ReadBytes(32);
                            var entry = Entry.From(id, r.ReadBytes(size - 96));
                            if (entry.ContentHash != hash) throw new InvalidDataException("blueprint-catalog-body");
                            entry.Length = length; entry.Modified = modified; entry.Digest = digest;
                            // Replay only the local index. A broken or linked
                            // public leaf is isolated when that ID is opened.
                            entry.Path = PackagePath(entry.Name, false);
                            loaded.Put(entry);
                        }
                    }
                    catalogLength = stream.Length;
                }
                // A successful retirement can precede its cache append.
                // A stale index cannot make that UUID visible again.
                foreach (Guid id in new List<Guid>(loaded.Items.Keys))
                    if (File.Exists(DeletedPath(id))) { loaded.Remove(id); RefreshNeeded = true; }
                catalog = loaded;
                if (RefreshNeeded) RefreshNotice = "请刷新蓝图库，查找已有文件。";
            }
            catch (Exception e) when (Recoverable(e))
            {
                catalogDamaged = RefreshNeeded = true;
                RefreshNotice = "蓝图库索引无法读取，请刷新重建。";
            }
        }

        private static bool Recoverable(Exception error) => !(error is OutOfMemoryException || error is AccessViolationException || error is OperationCanceledException);
        private static void Record(BinaryWriter output, Guid id, string hash, Entry entry)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(id.ToByteArray()); writer.Write(IdentityBytes(hash));
                if (entry != null)
                {
                    writer.Write(entry.Length); writer.Write(entry.Modified); writer.Write(entry.Digest); writer.Write(entry.Metadata);
                }
                byte[] bytes = stream.ToArray();
                output.Write(bytes.Length); output.Write(bytes); output.Write(Hash(bytes));
            }
        }
        private void Append(Entry entry)
        {
            if (catalogDamaged) throw new InvalidDataException("blueprint-catalog-refresh");
            Guard(CatalogPath);
            using (var stream = new FileStream(CatalogPath, catalogLength == 0 ? FileMode.CreateNew : FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var writer = new BinaryWriter(stream))
            {
                if (stream.Length != catalogLength) throw new IOException("blueprint-catalog-changed");
                if (catalogLength == 0) { writer.Write(CatalogMagic); writer.Write(RefreshNeeded); }
                else stream.Position = catalogLength;
                Record(writer, entry.Id, entry.ContentHash, entry);
                writer.Flush(); stream.Flush(true); catalogLength = stream.Length;
            }
        }
        private void ReplaceCatalog(Catalog next)
        {
            string temp = Path.Combine(Store, Guid.NewGuid().ToString("N") + ".index");
            Guard(temp); Guard(CatalogPath);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(CatalogMagic); writer.Write(false);
                foreach (var pair in next.Bindings)
                {
                    next.Items.TryGetValue(pair.Key, out var row);
                    Record(writer, pair.Key, pair.Value, row);
                }
                writer.Flush(); stream.Flush(true); catalogLength = stream.Length;
            }
            if (File.Exists(CatalogPath))
            {
                string backup = catalogDamaged ? temp + ".original" : CatalogPath + ".bak";
                Guard(backup); File.Replace(temp, CatalogPath, backup);
            }
            else File.Move(temp, CatalogPath);
            catalogDamaged = RefreshNeeded = false;
        }

        private bool TryPackage(Guid id, out Entry entry)
        {
            if (validating != null && id == validationId) { entry = validating; return true; }
            return catalog.Items.TryGetValue(id, out entry);
        }
        private PreferenceWriteResult Publish(string expected, byte[] contents)
        {
            var id = metadataAsset;
            var entry = Entry.From(id, contents);
            bool exists = catalog.Items.TryGetValue(id, out var prior);
            if (rebuilding != null || (exists ? prior.Identity != expected || prior.ContentHash != entry.ContentHash :
                preparedAsset != id || expected != "missing" || entry.Deleted))
                return new PreferenceWriteResult(PreferenceWriteStatus.Conflict, null, "blueprint-source-changed", isProtected: true);
            if (entry.Deleted && (retireProof == null || retireProof.MetadataIdentity != entry.Identity ||
                retireProof.SourceMetadataIdentity != expected || retireProof.RootIdentity != entry.ContentHash))
                throw new InvalidDataException("blueprint-delete-identity");
            if (!entry.Deleted && NameTaken(entry.Name, id)) return new PreferenceWriteResult(PreferenceWriteStatus.Conflict, null, "blueprint-name-conflict");
            string source = exists ? prior.Path : Pending(id);
            string target = entry.Deleted ? DeletedPath(id) : PackagePath(entry.Name);
            bool moved = false;
            try
            {
                byte[] expectedDigest = exists ? prior.Digest : preparedDigest;
                MovePackage(source, target, id, entry.ContentHash, expectedDigest);
                moved = true;
                using (var file = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Package check = Package.Read(file);
                    if (check.Id != id || !Equal(check.Digest, expectedDigest) || Convert.ToBase64String(Hash(check.Root)) != entry.ContentHash)
                        throw new IOException("blueprint-publish-readback");
                    entry.Digest = check.Digest; entry.Length = check.Length; entry.Path = target;
                    entry.Modified = File.GetLastWriteTimeUtc(target).Ticks;
                }
                preparedAsset = Guid.Empty; preparedDigest = null;
                catalog.Put(entry);
            }
            catch (Exception e) when (Recoverable(e))
            {
                // A read-only process may allow validation but deny DELETE
                // access. Only a proven unchanged original at the exact old
                // path can restore the suspended instances. Never follow a
                // renamed handle or rely on a matching filename alone.
                bool unchanged = exists && entry.Deleted && !moved && !File.Exists(target) &&
                    !Directory.Exists(target) && UnchangedSource(prior);
                return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure, null, "blueprint-package-publish", moved, moved || exists && !unchanged);
            }
            try { Append(entry); }
            catch (Exception e) when (Recoverable(e))
            {
                // The file commit is already confirmed. Do not retry it or
                // roll it back because the derived directory cache failed.
                catalogDamaged = RefreshNeeded = true;
                RefreshNotice = "蓝图文件已更改，索引未保存，请刷新蓝图库。";
                return new PreferenceWriteResult(PreferenceWriteStatus.Saved, entry.Identity, "blueprint-catalog-refresh");
            }
            return new PreferenceWriteResult(PreferenceWriteStatus.Saved, entry.Identity, null);
        }
        private static bool UnchangedSource(Entry entry)
        {
            try
            {
                using (var file = OpenPackageAt(entry.Path, entry, out var package, FileShare.Read))
                    foreach (int ignored in package.Verify(file)) { }
                return true;
            }
            catch (Exception e) when (Recoverable(e)) { return false; }
        }

        // An active projection may outlive an external, same-directory
        // rename. Only an already-open handle can supply the new leaf before
        // manual refresh. Never search the directory or mutate the catalog
        // here. A replacement still has to pass the original full identity.
        private readonly HashSet<PackageIndex> liveIndexes = new HashSet<PackageIndex>();
        private FileStream OpenPackage(Entry entry, out Package package)
        {
            try { return OpenPackageAt(entry.Path, entry, out package); }
            catch (Exception ex) when (Recoverable(ex) && !ReferenceEquals(validating, entry))
            {
                foreach (var index in liveIndexes)
                {
                    string path = index.CurrentPackagePath(entry);
                    if (path != null && !String.Equals(path, entry.Path, StringComparison.OrdinalIgnoreCase))
                        return OpenPackageAt(path, entry, out package);
                }
                throw;
            }
        }
        private static FileStream OpenPackageAt(string path, Entry entry, out Package package, FileShare share = FileShare.Read | FileShare.Delete)
        {
            Guard(path);
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, share);
            try
            {
                package = Package.Read(file);
                if (package.Id != entry.Id || package.Length != entry.Length || !Equal(package.Digest, entry.Digest) ||
                    Convert.ToBase64String(Hash(package.Root)) != entry.ContentHash)
                    throw new IOException("blueprint-package-identity");
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        // Rename the handle we verified, never a path reopened after a race.
        // FILE_RENAME_INFO.ReplaceIfExists is false, including publication
        // and private retirement. Outstanding read-only index views allow a
        // rename, but no concurrent writer is admitted during verification.
        private static void MovePackage(string source, string target, Guid id, string hash, byte[] digest)
        {
            Guard(source); Guard(target);
            using (SafeFileHandle handle = OpenForRename(source, 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new IOException("blueprint-package-busy", Marshal.GetLastWin32Error());
                using (var file = new FileStream(handle, FileAccess.Read))
                {
                    var p = Package.Read(file);
                    if (p.Id != id || Convert.ToBase64String(Hash(p.Root)) != hash || digest != null && !Equal(p.Digest, digest))
                        throw new InvalidDataException("blueprint-package-changed");
                    foreach (int ignored in p.Verify(file)) { }
                    byte[] encoded = Encoding.Unicode.GetBytes(target);
                    int offset = 2 * IntPtr.Size + sizeof(int);
                    byte[] data = new byte[offset + encoded.Length + 2];
                    Array.Copy(BitConverter.GetBytes(encoded.Length), 0, data, offset - sizeof(int), sizeof(int));
                    Array.Copy(encoded, 0, data, offset, encoded.Length);
                    if (!SetFileInformationByHandle(handle, 3, data, data.Length))
                        throw new IOException("blueprint-package-move", Marshal.GetLastWin32Error());
                }
            }
        }
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle OpenForRename(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint FinalPackagePath(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, int count);
    }
}
