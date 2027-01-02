using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace JueMingR.Infrastructure.Blueprint
{
    public sealed partial class FileBlueprintLibrary
    {
        // v2 keeps the v1 root, index and length-prefixed blocks, replacing
        // the title with a UUID and appending an absolute Int64 offset table
        // before the envelope SHA-256. A block offset points at its length.
        private sealed class Package
        {
            internal Guid Id;
            internal byte[] Root, Digest;
            internal long IndexAt, Count, Table, Length;
            internal static Package Read(Stream input)
            {
                checked
                {
                    input.Position = 0;
                    var reader = new BinaryReader(input, Encoding.UTF8, true);
                    if (reader.ReadUInt64() != 0x0050424D4A524D4AUL) throw new InvalidDataException("blueprint-package-signature");
                    int version = reader.ReadInt32();
                    if (version != 2) throw new InvalidDataException(version == 1 ? "blueprint-import-v1" : "blueprint-package-version");
                    var p = new Package { Id = new Guid(reader.ReadBytes(16)), Length = input.Length };
                    int rootLength = reader.ReadInt32();
                    if (p.Id == Guid.Empty || rootLength < 64 || rootLength > 65536) throw new InvalidDataException("blueprint-package-root");
                    p.Root = reader.ReadBytes(rootLength);
                    long indexLength = reader.ReadInt64();
                    p.IndexAt = input.Position; p.Count = indexLength / 32;
                    if (p.Count < 1 || indexLength % 32 != 0 || p.Count != BitConverter.ToInt64(p.Root, 24))
                        throw new InvalidDataException("blueprint-package-index");
                    p.Table = p.Length - 32 - p.Count * 8;
                    if (p.IndexAt + indexLength + p.Count * 20 > p.Table) throw new InvalidDataException("blueprint-package-size");
                    input.Position = p.Length - 32; p.Digest = reader.ReadBytes(32);
                    return p;
                }
            }

            internal byte[] Block(Stream input, long number)
            {
                if (number < 0 || number >= Count) throw new InvalidDataException("blueprint-package-block-number");
                var reader = new BinaryReader(input, Encoding.UTF8, true);
                input.Position = checked(Table + number * 8);
                long at = reader.ReadInt64(), next = number + 1 == Count ? Table : reader.ReadInt64();
                if (at < IndexAt + Count * 32 || next > Table || next - at < 20 || next - at > MaximumBlockBytes + 4L ||
                    number == 0 && at != IndexAt + Count * 32) throw new InvalidDataException("blueprint-package-offset");
                input.Position = at;
                int length = reader.ReadInt32();
                if (length != next - at - 4) throw new InvalidDataException("blueprint-package-block-size");
                byte[] data = reader.ReadBytes(length);
                if (data.Length != length) throw new EndOfStreamException();
                return data;
            }

            internal IEnumerable<int> Verify(Stream input)
            {
                using (var sha = SHA256.Create())
                {
                    foreach (int n in DigestSteps(input, Length - 32, sha)) yield return n;
                    if (!Equal(sha.Hash, Digest)) throw new InvalidDataException("blueprint-package-digest");
                }
            }
        }

        private static IEnumerable<int> DigestSteps(Stream source, long length, SHA256 hash)
        {
            byte[] buffer = new byte[65536];
            source.Position = 0;
            while (length > 0)
            {
                int n = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
                if (n == 0) throw new EndOfStreamException();
                hash.TransformBlock(buffer, 0, n, null, 0); length -= n;
                yield return n;
            }
            hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        }

        // Cancel while producing a candidate only retires the handle this
        // worker created. Never delete by path after releasing ownership.
        private sealed class PackingFile : IDisposable
        {
            internal readonly FileStream Stream;
            internal bool Complete;
            internal PackingFile(string path)
            {
                var handle = OpenForRename(path, 0xC0010000, 0, IntPtr.Zero, 1, 0x00200000, IntPtr.Zero);
                try { Stream = new FileStream(handle, FileAccess.ReadWrite); }
                catch { handle.Dispose(); throw; }
            }
            public void Dispose()
            {
                // FILE_DISPOSITION_INFO. A failed retirement leaves only
                // private recovery material, never a reserved public UUID.
                try { if (!Complete) SetFileInformationByHandle(Stream.SafeFileHandle, 4, BitConverter.GetBytes(1), 4); }
                finally { Stream.Dispose(); }
            }
        }

        // The side stream is only a bounded-memory spool for offsets. The
        // published package contains the complete table and stands alone.
        private static IEnumerable<int> Pack(Guid id, string content, byte[] root, string target, Action<byte[]> sealedDigest = null)
        {
            string indexPath = Path.Combine(content, "index.bin");
            Guard(indexPath); Guard(target);
            using (var candidate = new PackingFile(target))
            using (var writer = new BinaryWriter(candidate.Stream, Encoding.UTF8, true))
            using (var offsets = new FileStream(target + ".offsets", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose))
            using (var table = new BinaryWriter(offsets, Encoding.UTF8, true))
            using (var index = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var file = candidate.Stream;
                long count = index.Length / 32;
                if (root.Length < 64 || root.Length > 65536 || count == 0 || index.Length != count * 32 ||
                    BitConverter.ToInt64(root, 24) != count) throw new InvalidDataException("blueprint-package-root-index");
                writer.Write(0x0050424D4A524D4AUL); writer.Write(2); writer.Write(id.ToByteArray());
                writer.Write(root.Length); writer.Write(root); writer.Write(index.Length);
                byte[] expected = new byte[32], buffer = new byte[65536];
                using (var sha = SHA256.Create())
                {
                    int n;
                    while ((n = index.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        file.Write(buffer, 0, n); sha.TransformBlock(buffer, 0, n, null, 0); yield return n;
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    Array.Copy(root, 32, expected, 0, 32);
                    if (!Equal(expected, sha.Hash)) throw new InvalidDataException("blueprint-package-index-hash");
                }
                index.Position = 0;
                for (long number = 0; number < count; number++)
                {
                    var path = Path.Combine(content, "chunks", number.ToString("D20", System.Globalization.CultureInfo.InvariantCulture) + ".bin");
                    byte[] block = ReadBounded(path, MaximumBlockBytes);
                    ReadExactly(index, expected);
                    if (block.Length < 16 || !Equal(Hash(block), expected)) throw new InvalidDataException("blueprint-package-source-block");
                    table.Write(file.Position); writer.Write(block.Length); writer.Write(block);
                    yield return block.Length;
                }
                table.Flush(); offsets.Position = 0;
                int read;
                while ((read = offsets.Read(buffer, 0, buffer.Length)) > 0) { file.Write(buffer, 0, read); yield return read; }
                writer.Flush();
                using (var sha = SHA256.Create())
                {
                    foreach (int n in DigestSteps(file, file.Length, sha)) yield return n;
                    file.Write(sha.Hash, 0, 32);
                }
                file.Flush(true);
                var check = Package.Read(file);
                if (check.Id != id || !Equal(root, check.Root)) throw new InvalidDataException("blueprint-package-readback");
                foreach (int n in check.Verify(file)) yield return n;
                sealedDigest?.Invoke(check.Digest);
                candidate.Complete = true;
            }
        }

        // The pinned index is a window, not a materialized copy. Its one
        // handle can survive a same-file rename; immutable chunks remain
        // checked by the existing Features reader against this exact index.
        private sealed class PackageIndex : Stream
        {
            private readonly FileBlueprintLibrary owner;
            private readonly Guid id;
            private FileStream file;
            private long start;
            private readonly long length;
            private byte[] digest;
            internal PackageIndex(FileBlueprintLibrary owner, Guid id, FileStream file, Package package)
            {
                this.owner = owner; this.id = id;
                this.file = file; start = package?.IndexAt ?? 0; length = package == null ? file.Length : package.Count * 32;
                file.Position = start;
                if (package != null) digest = package.Digest;
                owner.liveIndexes.Add(this);
            }
            // Windows can refuse an ancestor directory move even when the
            // old index.bin was opened with delete sharing. Transfer that
            // cursor to the already validated byte-identical index first.
            internal void TransferLegacyIndex(Entry entry)
            {
                if (digest != null || entry.Id != id) return;
                var next = OpenPackageAt(entry.Path, entry, out var package);
                try
                {
                    if (length != package.Count * 32) throw new InvalidDataException("blueprint-migration-index-length");
                    next.Position = package.IndexAt + Position;
                }
                catch { next.Dispose(); throw; }
                var previous = file;
                file = next; start = package.IndexAt; digest = package.Digest;
                previous.Dispose();
            }
            // Readers created in the archive-to-publication interval need
            // the same pin when the batch becomes visible.
            internal void AttachMigratedPackage(Catalog catalog)
            {
                if (digest != null || !catalog.Items.TryGetValue(id, out Entry entry)) return;
                try { TransferLegacyIndex(entry); }
                catch (Exception e) when (Recoverable(e)) { }
            }
            internal string CurrentPackagePath(Entry entry)
            {
                if (digest == null || entry.Id != id || !Equal(digest, entry.Digest)) return null;
                var buffer = new StringBuilder(512);
                uint count = FinalPackagePath(file.SafeFileHandle, buffer, (uint)buffer.Capacity, 0);
                if (count == 0 || count >= buffer.Capacity) return null;
                string path = buffer.ToString();
                if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path.Substring(8);
                else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
                if (!String.Equals(Path.GetDirectoryName(path), owner.directory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(Path.GetExtension(path), ".jmbp", StringComparison.OrdinalIgnoreCase)) return null;
                string safe = owner.PackagePath(Path.GetFileNameWithoutExtension(path));
                return String.Equals(safe, path, StringComparison.OrdinalIgnoreCase) ? path : null;
            }
            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => false;
            public override long Length => length;
            public override long Position
            {
                get => file.Position - start;
                set { if (value < 0 || value > length) throw new ArgumentOutOfRangeException(nameof(value)); file.Position = start + value; }
            }
            public override int Read(byte[] buffer, int offset, int count) => file.Read(buffer, offset, (int)Math.Min(count, length - Position));
            public override long Seek(long offset, SeekOrigin origin)
            {
                Position = checked(offset + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? Position : Length));
                return Position;
            }
            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                if (disposing && owner.liveIndexes.Remove(this)) file.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
