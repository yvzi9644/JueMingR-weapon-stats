using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using JueMingR.Platform.Blueprint;
using JueMingR.Platform.Settings;

namespace JueMingR.Infrastructure.Blueprint
{
    // The stable library lease spans every asset operation. Unknown entries
    // and links are never cleanup work.
    public sealed partial class FileBlueprintLibrary : IBlueprintLibraryFiles, IBlueprintLibraryExchangeSteps, IBlueprintLibraryCatalog
    {
        public const int MaximumBlockBytes = 1048576;
        private readonly string directory;
        private FileStream lease;
        private bool readingLegacy;
        private readonly byte[] stageKey = NewStageKey();
        private FileStream stageIndex;
        private Guid stageWriter;
        private Guid metadataAsset;
        private bool disposed;
        public FileBlueprintLibrary(string fullTemplatesDirectory)
        {
            if (String.IsNullOrWhiteSpace(fullTemplatesDirectory) || !Path.IsPathRooted(fullTemplatesDirectory)) throw new ArgumentException("blueprint-explicit-root");
            directory = Path.GetFullPath(fullTemplatesDirectory);
            if (!String.Equals(Path.GetPathRoot(directory), Path.GetPathRoot(fullTemplatesDirectory), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("blueprint-absolute-root");
        }
        public void Open()
        {
            Alive(); if (lease != null) return;
            Guard(directory); bool fresh = !Directory.Exists(directory);
            Directory.CreateDirectory(directory); Guard(directory);
            string path = Path.Combine(directory, ".library.lock"); Guard(path);
            lease = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try { LoadCatalog(fresh); }
            catch { lease.Dispose(); lease = null; throw; }
        }
        public IEnumerable<Guid> EnumerateAssets() { Ready(); return catalog.Items.Keys; }
        public PreferenceReadResult OpenMetadata(Guid assetId, bool ownedUnpublishedContent = false)
        {
            Ready(); CloseMetadata(); metadataAsset = assetId;
            if (catalog.Items.TryGetValue(assetId, out var entry))
                return new PreferenceReadResult(PreferenceReadStatus.Loaded, entry.Metadata, entry.Identity, null);
            if (ownedUnpublishedContent && preparedAsset == assetId)
                return new PreferenceReadResult(PreferenceReadStatus.Missing, null, "missing", null);
            // A scene can request one unmigrated UUID before the first explicit
            // refresh. Never enumerate, adopt a tombstone or revive a backup.
            string asset = Asset(assetId); Guard(asset);
            if (catalog.Bindings.ContainsKey(assetId) || File.Exists(DeletedPath(assetId)) ||
                File.Exists(Migration(assetId) + ".done") || !Directory.Exists(asset))
                return new PreferenceReadResult(PreferenceReadStatus.Missing, null, "missing", null);
            string path = Path.Combine(asset, "metadata.json"); GuardDocument(path);
            if (!File.Exists(path) || File.Exists(path + ".tmp") || File.Exists(Path.Combine(asset, ".delete.bin")))
                throw new InvalidDataException("blueprint-legacy-unpublished");
            // The library lease already excludes the legacy writer. A
            // read-only lookup must not add a .lock to an archived original.
            readingLegacy = true;
            byte[] bytes = ReadBounded(path, 65536);
            return new PreferenceReadResult(PreferenceReadStatus.Loaded, bytes, Convert.ToBase64String(Hash(bytes)), null);
        }
        public PreferenceWriteResult WriteMetadata(string expectedIdentity, byte[] contents)
        {
            Ready();
            if (metadataAsset == Guid.Empty || readingLegacy) throw new InvalidOperationException("blueprint-refresh-required");
            return Publish(expectedIdentity, contents);
        }
        public void CloseMetadata()
        {
            readingLegacy = false; metadataAsset = Guid.Empty; retireProof = null;
        }
        public void BeginStage(Guid id)
        {
            Ready(); string path = Content(id, true); Guard(path);
            if (Directory.Exists(path) || File.Exists(path) || Directory.Exists(Asset(id)) || File.Exists(Asset(id))) throw new InvalidDataException("blueprint-identity-already-exists");
            Directory.CreateDirectory(path); Guard(path);
            CloseStageWriter(); stageWriter = id;
            stageIndex = new FileStream(Path.Combine(path, "index.bin"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read); stageIndex.Flush(true);
            WriteOwner(id, new StageOwner { Id = id, Chain = new byte[32] }, true);
        }
        public void WriteStageBlock(Guid id, long number, byte[] contents, byte[] hash)
        {
            Ready(); if (contents == null || contents.Length < 1 || contents.Length > MaximumBlockBytes || hash == null || hash.Length != 32 || number < 0) throw new ArgumentException("blueprint-block-size");
            StageOwner owner = ReadOwner(id);
            if (owner.Root != null || owner.Blocks != number || stageWriter != id || stageIndex == null || stageIndex.Length != checked(number * 32L) || File.Exists(Path.Combine(Content(id, true), "root.bin"))) throw new InvalidDataException("blueprint-stage-writer-identity");
            string path = Block(id, true, number); Guard(path); Directory.CreateDirectory(Path.GetDirectoryName(path)); Guard(path);
            // A failed partial CreateNew is recovery material. Neither retry nor
            // cancellation may overwrite it and claim it was the original block.
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                stream.Write(contents, 0, contents.Length); stream.Flush(true); stream.Position = 0;
                if (!Equal(Hash(stream), hash)) throw new InvalidDataException("blueprint-block-readback");
            }
            stageIndex.Position = stageIndex.Length; stageIndex.Write(hash, 0, 32); stageIndex.Flush(true);
            owner.Blocks++; owner.Chain = Chain(owner.Chain, hash); WriteOwner(id, owner, false);
        }
        public byte[] ReadBlock(Guid id, bool stage, long number)
        {
            Ready();
            if (!stage && TryPackage(id, out var entry))
            {
                using (var file = OpenPackage(entry, out var package))
                {
#if DEBUG
                    DebugPackageBlockReads++;
#endif
                    return package.Block(file, number);
                }
            }
            return ReadBounded(Block(id, stage, number), MaximumBlockBytes);
        }
        public Stream OpenIndex(Guid id, bool stage)
        {
            Ready();
            if (!stage && TryPackage(id, out var entry))
            {
                var file = OpenPackage(entry, out var package);
                return new PackageIndex(this, id, file, package);
            }
            string path = Path.Combine(Content(id, stage), "index.bin"); Guard(path);
            if (!stage) return new PackageIndex(this, id, new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), null);
            return new FileStream(path, FileMode.Open, FileAccess.Read, stageWriter == id && stageIndex != null ? FileShare.ReadWrite : FileShare.Read);
        }
        public void SealStage(Guid id, byte[] root)
        { foreach (int ignored in SealStageSteps(id, root, 32)) { } }
        public IEnumerable<int> SealStageSteps(Guid id, byte[] root, int budget)
        {
            Ready(); if (root == null || root.Length < 1 || root.Length > 65536) throw new ArgumentException("blueprint-root-size");
            StageOwner owner = ReadOwner(id); if (owner.Root != null) throw new InvalidDataException("blueprint-stage-already-sealed");
            using (Stream index = OpenIndex(id, true)) foreach (int count in VerifyStageIndexSteps(index, owner, budget)) yield return count;
            string path = Path.Combine(Content(id, true), "root.bin"); Guard(path);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(root, 0, root.Length); stream.Flush(true); }
            if (!Equal(ReadBounded(path, 65536), root)) throw new InvalidDataException("blueprint-root-readback");
            owner.Root = Hash(root); WriteOwner(id, owner, false); if (stageWriter == id) CloseStageWriter();
        }
        public byte[] ReadRoot(Guid id, bool stage)
        {
            Ready();
            if (!stage && TryPackage(id, out var entry))
            {
                using (var file = OpenPackage(entry, out var package)) return package.Root;
            }
            byte[] bytes = ReadBounded(Path.Combine(Content(id, stage), "root.bin"), 65536);
            // External-sort roots are trusted through this process's signed
            // owner, not by hashing whichever root/index pair is found today.
            if (stage && !Equal(Hash(bytes), ReadOwner(id).Root)) throw new InvalidDataException("blueprint-stage-root-identity");
            return bytes;
        }
        public void ValidateLayout(Guid id, bool stage, long blockCount)
        {
            foreach (int ignored in ValidateLayoutSteps(id, stage, blockCount, 64)) { }
        }
        public void PromoteStage(Guid stageId, Guid assetId)
        { foreach (int ignored in PromoteStageSteps(stageId, assetId, 32)) { } }
        public IEnumerable<int> PromoteStageSteps(Guid stageId, Guid assetId, int budget)
        {
            Ready(); string source = Content(stageId, true), asset = Asset(assetId); Guard(source); Guard(asset);
            StageOwner owner = ReadOwner(stageId); if (owner.Root == null) throw new InvalidDataException("blueprint-stage-not-sealed");
            ValidateCleanupNames(stageId, true);
            VerifyFile(Path.Combine(source, "root.bin"), owner.Root, false);
            using (Stream index = OpenIndex(stageId, true)) foreach (int count in VerifyStageIndexSteps(index, owner, budget)) yield return count;
            if (HasIdentity(assetId) || File.Exists(asset)) throw new InvalidDataException("blueprint-asset-conflict");
            byte[] root = ReadRoot(stageId, true);
            // Pack only into a private recovery file. The next metadata
            // command supplies the name and commits the verified handle.
            string packing = Path.Combine(Store, Guid.NewGuid().ToString("N") + ".packing");
            byte[] digest = null;
            foreach (int n in Pack(assetId, source, root, packing, bytes => digest = bytes)) yield return n;
            // A cancelled or partial pack never reserves an import UUID.
            Guard(packing); Guard(Pending(assetId)); File.Move(packing, Pending(assetId));
            yield return -1;
            preparedAsset = assetId; preparedDigest = digest;
            try { while (!CleanupStep(stageId, true, owner.Blocks, budget)) yield return budget; }
            finally { CloseCleanup(); }
        }
        public void PrepareCleanup(Guid assetId, BlueprintCleanupProof proof)
        {
            Ready();
            if (metadataAsset != assetId || !catalog.Items.TryGetValue(assetId, out var row) || proof == null ||
                proof.SourceMetadataIdentity != row.Identity || proof.RootIdentity != row.ContentHash)
                throw new InvalidDataException("blueprint-delete-identity");
            retireProof = proof;
        }
        public void Dispose() { if (disposed) return; CloseCleanup(); CloseStageWriter(); CloseMetadata(); if (lease != null) lease.Dispose(); lease = null; Array.Clear(stageKey, 0, stageKey.Length); disposed = true; }
        private sealed class StageOwner
        {
            internal Guid Id;
            internal long Blocks;
            internal byte[] Root, Chain, OwnerIdentity;
        }
        // Private stages can be numerous external-sort runs. A fixed signed
        // record authenticates each exact owner's hashes without retaining an
        // unbounded dictionary. A new process cannot adopt old private stages.
        private StageOwner ReadOwner(Guid id)
        {
            byte[] bytes = ReadBounded(Path.Combine(Content(id, true), ".owner.bin"), 256);
            if (bytes.Length != 129) throw new InvalidDataException("blueprint-stage-owner-format");
            var body = new byte[97]; var signature = new byte[32]; Array.Copy(bytes, body, body.Length); Array.Copy(bytes, body.Length, signature, 0, signature.Length);
            using (var mac = new HMACSHA256(stageKey)) if (!Equal(mac.ComputeHash(body), signature)) throw new InvalidDataException("blueprint-stage-owner-identity");
            using (var stream = new MemoryStream(body, false)) using (var reader = new BinaryReader(stream))
            {
                if (reader.ReadInt32() != 0x4F424D4A || reader.ReadInt32() != 1) throw new InvalidDataException("blueprint-stage-owner-version");
                var result = new StageOwner { Id = new Guid(reader.ReadBytes(16)), Blocks = reader.ReadInt64() };
                byte hasRoot = reader.ReadByte(); byte[] root = reader.ReadBytes(32); result.Chain = reader.ReadBytes(32);
                if (result.Id != id || result.Blocks < 0 || result.Blocks > Int64.MaxValue / 32L || hasRoot > 1 || hasRoot == 0 && !Equal(root, new byte[32])) throw new InvalidDataException("blueprint-stage-owner-fields");
                result.Root = hasRoot == 0 ? null : root; result.OwnerIdentity = Hash(bytes); return result;
            }
        }
        private void WriteOwner(Guid id, StageOwner owner, bool create)
        {
            byte[] bytes;
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0x4F424D4A); writer.Write(1); writer.Write(id.ToByteArray()); writer.Write(owner.Blocks); writer.Write((byte)(owner.Root == null ? 0 : 1)); writer.Write(owner.Root ?? new byte[32]); writer.Write(owner.Chain); writer.Flush();
                byte[] body = stream.ToArray(); using (var mac = new HMACSHA256(stageKey)) { writer.Write(mac.ComputeHash(body)); writer.Flush(); bytes = stream.ToArray(); }
            }
            string path = Path.Combine(Content(id, true), ".owner.bin"); Guard(path);
            using (var target = new FileStream(path, create ? FileMode.CreateNew : FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (!create)
                {
                    if (target.Length != 129) throw new InvalidDataException("blueprint-stage-owner-changed");
                    var current = new byte[129]; ReadExactly(target, current); if (!Equal(Hash(current), owner.OwnerIdentity)) throw new InvalidDataException("blueprint-stage-owner-changed");
                }
                target.Position = 0; target.Write(bytes, 0, bytes.Length); target.SetLength(bytes.Length); target.Flush(true);
            }
            owner.OwnerIdentity = Hash(bytes);
        }
        private void VerifyStageIndex(Stream index, StageOwner owner)
        { foreach (int ignored in VerifyStageIndexSteps(index, owner, 32)) { } }
        private IEnumerable<int> VerifyStageIndexSteps(Stream index, StageOwner owner, int budget)
        {
            if (budget < 1 || budget > 64) throw new ArgumentOutOfRangeException(nameof(budget));
            if (index.Length != checked(owner.Blocks * 32L)) throw new InvalidDataException("blueprint-stage-index-length");
            index.Position = 0; byte[] chain = new byte[32], hash = new byte[32];
            for (long number = 0; number < owner.Blocks; number++) { ReadExactly(index, hash); chain = Chain(chain, hash); if (number % budget == budget - 1) yield return budget; }
            if (!Equal(chain, owner.Chain)) throw new InvalidDataException("blueprint-stage-index-identity");
        }
        private void ValidateCleanupNames(Guid id, bool stage)
        {
            string content = Content(id, stage); Guard(content);
            if (!stage)
            {
                string asset = Asset(id); Guard(asset);
                if (Directory.Exists(asset)) foreach (string entry in Directory.EnumerateFileSystemEntries(asset))
                {
                    Guard(entry); string name = Path.GetFileName(entry);
                    if (name == "content" && Directory.Exists(entry)) continue;
                    if (Directory.Exists(entry) || name != "metadata.json" && name != "metadata.json.bak" && name != "metadata.json.lock" && name != ".delete.bin") throw new InvalidDataException("blueprint-cleanup-unknown-asset");
                }
            }
            if (Directory.Exists(content)) foreach (string entry in Directory.EnumerateFileSystemEntries(content))
            {
                Guard(entry); string name = Path.GetFileName(entry);
                if (name == "chunks" && Directory.Exists(entry)) continue;
                if (Directory.Exists(entry) || name != "root.bin" && name != "index.bin" && !(stage && name == ".owner.bin")) throw new InvalidDataException("blueprint-cleanup-unknown-content");
            }
        }
        private static void VerifyFile(string path, byte[] expected, bool allowMissing)
        {
            Guard(path); if (Directory.Exists(path)) throw new InvalidDataException("blueprint-cleanup-file-is-directory");
            if (!File.Exists(path)) { if (allowMissing) return; throw new InvalidDataException("blueprint-cleanup-missing-file"); }
            if (expected == null) throw new InvalidDataException("blueprint-cleanup-unowned-file");
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                if (stream.Length > 65536 || !Equal(Hash(stream), expected)) throw new InvalidDataException("blueprint-cleanup-external-file");
        }
        private static void DeleteVerified(string path, byte[] expected, bool allowMissing, long maximum = 65536)
        {
            Guard(path); if (Directory.Exists(path)) throw new InvalidDataException("blueprint-cleanup-file-is-directory");
            if (!File.Exists(path)) { if (allowMissing) return; throw new InvalidDataException("blueprint-cleanup-missing-file"); }
            if (expected == null) throw new InvalidDataException("blueprint-cleanup-unowned-file");
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            { if (stream.Length > maximum || !Equal(Hash(stream), expected)) throw new InvalidDataException("blueprint-cleanup-external-file"); File.Delete(path); }
        }
        private static byte[] IdentityBytes(string identity)
        { try { byte[] hash = Convert.FromBase64String(identity ?? ""); if (hash.Length != 32) throw new InvalidDataException("blueprint-cleanup-invalid-identity"); return hash; } catch (FormatException) { throw new InvalidDataException("blueprint-cleanup-invalid-identity"); } }
        private static byte[] NewStageKey() { var key = new byte[32]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(key); return key; }

        private static byte[] Chain(byte[] previous, byte[] hash) { var bytes = new byte[64]; Array.Copy(previous, bytes, 32); Array.Copy(hash, 0, bytes, 32, 32); return Hash(bytes); }
        private static byte[] Hash(byte[] bytes) { using (var hash = SHA256.Create()) return hash.ComputeHash(bytes); }
        public void CloseStageWriter() { FileStream writer = stageIndex; stageIndex = null; stageWriter = Guid.Empty; if (writer != null) writer.Dispose(); }
        private string Asset(Guid id)
        {
            if (id == Guid.Empty) throw new ArgumentException("blueprint-empty-id");
            string original = Path.Combine(directory, id.ToString("N"));
            return File.Exists(Migration(id)) && !Directory.Exists(original) ? Backup(id) : original;
        }
        private string Content(Guid id, bool stage)
        {
            if (id == Guid.Empty) throw new ArgumentException("blueprint-empty-id");
            return stage ? Path.Combine(Store, "staging", id.ToString("N")) : Path.Combine(Asset(id), "content");
        }
        private string Block(Guid id, bool stage, long number) { if (number < 0) throw new ArgumentOutOfRangeException(nameof(number)); return Path.Combine(Content(id, stage), "chunks", number.ToString("D20", CultureInfo.InvariantCulture) + ".bin"); }
        private static bool BlockNumber(string name, out long number) { number = -1; return name.Length == 24 && name.EndsWith(".bin", StringComparison.Ordinal) && Int64.TryParse(name.Substring(0, 20), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= 0 && name == number.ToString("D20", CultureInfo.InvariantCulture) + ".bin"; }
        private static byte[] ReadBounded(string path, int maximum) { Guard(path); using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { if (stream.Length < 1 || stream.Length > maximum) throw new InvalidDataException("blueprint-file-size"); byte[] bytes = new byte[(int)stream.Length]; ReadExactly(stream, bytes); if (stream.ReadByte() != -1) throw new InvalidDataException("blueprint-file-grew"); return bytes; } }
        private static void ReadExactly(Stream stream, byte[] bytes) { int at = 0; while (at != bytes.Length) { int n = stream.Read(bytes, at, bytes.Length - at); if (n == 0) throw new EndOfStreamException(); at += n; } }
        private static byte[] Hash(Stream stream) { using (var hash = SHA256.Create()) return hash.ComputeHash(stream); }
        private static bool Equal(byte[] a, byte[] b) { if (a == null || b == null || a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }
        private static void DeleteFile(string path) { Guard(path); if (Directory.Exists(path)) throw new InvalidDataException("blueprint-cleanup-directory"); File.Delete(path); }
        private static void GuardDocument(string path) { Guard(path); Guard(path + ".lock"); Guard(path + ".tmp"); Guard(path + ".bak"); }
        private static void Guard(string path)
        {
            string current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current))
            {
                try { var attributes = File.GetAttributes(current); if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) throw new InvalidDataException("blueprint-linked-path-protected"); }
                catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
                string parent = Path.GetDirectoryName(current); if (parent == current) break; current = parent;
            }
        }
        private void Alive() { if (disposed) throw new ObjectDisposedException(nameof(FileBlueprintLibrary)); }
        private void Ready() { Alive(); if (lease == null) throw new InvalidOperationException("blueprint-library-not-open"); }
    }
}
