using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JueMingR.Infrastructure.Blueprint;
using JueMingR.Platform.Blueprint;

namespace NativeWorldTextProbe
{
    // Wrappers that delay a read or simulate a lost receipt must still
    // forward ordinary name collision checks to the real library. Multiple
    // samples intentionally use the same proposed title.
    internal abstract class NativeBlueprintCatalogProxy : IBlueprintLibraryCatalog
    {
        protected readonly FileBlueprintLibrary inner;
        protected NativeBlueprintCatalogProxy(string path) { inner = new FileBlueprintLibrary(path); }
        public bool RefreshNeeded => inner.RefreshNeeded;
        public IEnumerable<string> Names => inner.Names;
        public string RefreshNotice => inner.RefreshNotice;
        public int IsolatedCount => inner.IsolatedCount;
        public bool NameTaken(string name, Guid exceptId) => inner.NameTaken(name, exceptId);
        public bool HasIdentity(Guid id) => inner.HasIdentity(id);
        public IEnumerable<Guid> FindByContent(string hash) => inner.FindByContent(hash);
        public IEnumerable<int> RefreshSteps(Func<Guid, string, byte[], byte[], byte[]> metadata,
            Func<Guid, byte[], IEnumerable<bool>> validate) => inner.RefreshSteps(metadata, validate);
    }

    // Only isolated probe output is inspected here. Parse the literal v2
    // envelope independently so corruption tests can change one payload byte
    // without changing the UUID, index, offset table or expected digest.
    internal sealed class NativeBlueprintPackageFixture
    {
        internal readonly string FileName;
        internal readonly byte[] Root, Index;
        internal const int RootStart = 32;
        internal int FirstBlockStart => RootStart + Root.Length + 8 + Index.Length + 4;

        internal static string Staging(string directory)
        {
            var info = new DirectoryInfo(directory);
            return Path.Combine(info.Name == "templates" && info.Parent?.Name == "blueprints"
                ? info.Parent.FullName : directory, ".templates-store", "staging");
        }

        internal NativeBlueprintPackageFixture(string directory, Guid asset)
        {
            FileName = Directory.EnumerateFiles(directory, "*.jmbp").Single(path =>
            {
                using (var reader = new BinaryReader(File.OpenRead(path)))
                    return reader.ReadUInt64() == 0x0050424D4A524D4AUL && reader.ReadInt32() == 2 &&
                        new Guid(reader.ReadBytes(16)) == asset;
            });
            using (var reader = new BinaryReader(File.OpenRead(FileName)))
            {
                reader.BaseStream.Position = RootStart - 4;
                Root = reader.ReadBytes(reader.ReadInt32());
                Index = reader.ReadBytes(checked((int)reader.ReadInt64()));
                if (Index.Length == 0 || Index.Length % 32 != 0 || BitConverter.ToInt64(Root, 24) != Index.Length / 32)
                    throw new InvalidDataException("Unexpected fixture index length.");
            }
        }

        internal IEnumerable<byte[]> Blocks()
        {
            using (var reader = new BinaryReader(File.OpenRead(FileName)))
            {
                reader.BaseStream.Position = FirstBlockStart - 4;
                for (int i = 0; i < Index.Length / 32; i++)
                    yield return reader.ReadBytes(reader.ReadInt32());
                if (reader.BaseStream.Position != reader.BaseStream.Length - (Index.Length / 32) * 8L - 32)
                    throw new InvalidDataException("Unexpected fixture block boundary.");
            }
        }

        // The worker can hold a read-only index view with delete sharing.
        // Replace the isolated file atomically, leaving that old view intact
        // while the next real block open observes the changed bytes on disk.
        internal static void Replace(string target, byte[] contents)
        {
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".fixture";
            using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write)) file.Write(contents, 0, contents.Length);
            File.Replace(temp, target, null);
        }
    }
}
