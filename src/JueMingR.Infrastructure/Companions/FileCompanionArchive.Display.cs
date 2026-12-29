using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Settings;

namespace JueMingR.Infrastructure.Companions
{
    public sealed partial class FileCompanionArchive
    {
        private const string DisplaySuffix = ".pathline", RetainedV10 = ".v10";
        private const string DisplayFormat = "JueMingR.CompanionPathLine.v1";
        private const int DisplayLimit = 128;
        // The UI may read this warning while the archive worker is saving.
        // No mutable document or worker-owned data crosses that boundary.
        private readonly ConcurrentDictionary<Guid, byte> displayWarnings = new ConcurrentDictionary<Guid, byte>();
        public bool PathLineUnconfirmed(Guid profileId) => displayWarnings.ContainsKey(profileId);

        // Only called on a body already validated by Decode.
        private static bool HasEmbeddedDisplay(byte[] bytes)
        {
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
                return reader.ReadString() == "JueMingR.Companion" && reader.ReadInt32() == PathLineVersion;
        }

        private static byte[] DisplayBytes(CompanionProfile profile)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(DisplayFormat);
                writer.Write(profile.OwnerId.ToByteArray());
                writer.Write(profile.Id.ToByteArray());
                writer.Write(profile.DataEpoch);
                writer.Write(profile.Behavior.PathLineEnabled);
                writer.Flush();
                writer.Write(Hash(stream.ToArray()));
                writer.Flush();
                return stream.ToArray();
            }
        }

        private static bool ReadDisplay(byte[] bytes, Guid owner, Guid id, long epoch)
        {
            if (bytes == null) throw new InvalidDataException("路径线设置正文缺失。");
            int length = bytes.Length - 32;
            if (length <= 0 || bytes.Length > DisplayLimit || !EqualBytes(Hash(bytes, length), Slice(bytes, length, 32)))
                throw new InvalidDataException("路径线设置校验失败。");
            using (var stream = new MemoryStream(bytes, 0, length, false))
            using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                if (reader.ReadString() != DisplayFormat || new Guid(reader.ReadBytes(16)) != owner ||
                    new Guid(reader.ReadBytes(16)) != id) throw new InvalidDataException("路径线设置身份不符。");
                long saved = reader.ReadInt64();
                bool enabled = ReadBoolean(reader);
                if (saved <= 0 || saved > epoch || stream.Position != length)
                    throw new InvalidDataException("路径线设置版本不符。");
                return saved != epoch || enabled;
            }
        }

        private CompanionProfile LoadDisplay(Document body, CompanionProfile profile, bool fresh)
        {
            bool embedded = HasEmbeddedDisplay(body.Contents);
            if (fresh)
            {
                string path = body.Path + DisplaySuffix;
                try
                {
                    CheckDocumentFiles(path);
                    if (HasOrdinaryFile(path) || HasOrdinaryFile(path + ".bak") || HasOrdinaryFile(path + ".tmp"))
                    {
                        body.Display = ReadDocument(path, DisplayLimit);
                        body.PathLine = ReadDisplay(body.Display.Contents, profile.OwnerId, profile.Id, profile.DataEpoch);
                    }
                }
                catch (Exception e) when (ArchiveError(e) || e is FormatException || e is System.Security.SecurityException)
                {
                    body.DisplayProtected = true;
                    displayWarnings[profile.Id] = 1;
                }
                if (embedded) body.PathLine = profile.Behavior.PathLineEnabled;
            }
            if (embedded || body.PathLine) return profile;
            var behavior = profile.Behavior;
            behavior.PathLineEnabled = false;
            return new CompanionProfile(profile.Id, profile.OwnerId, profile.Name, profile.Revision, profile.DataEpoch,
                behavior, profile.NativeData, profile.PermanentlyDead, profile.CraftResultUnconfirmed);
        }

        private void SaveDisplay(Document body, CompanionProfile profile, bool rebind = false)
        {
            bool enabled = profile.Behavior.PathLineEnabled;
            bool changed = enabled != body.PathLine;
            body.PathLine = enabled;
            if (body.DisplayProtected || !rebind && !changed && !PathLineUnconfirmed(profile.Id)) return;
            if (body.Display == null && enabled && !PathLineUnconfirmed(profile.Id)) return;
            try
            {
                string path = body.Path + DisplaySuffix;
                CheckDocumentFiles(path);
                if (body.Display == null)
                {
                    var opened = ReadDocument(path, DisplayLimit);
                    if (opened.Contents != null)
                    {
                        opened.Storage.Dispose();
                        throw new IOException("路径线设置已被外部修改。");
                    }
                    body.Display = opened;
                }
                var display = body.Display;
                if (display.BackupIdentity == null)
                {
                    var backup = display.Storage.ReadBackup();
                    if (backup.Status == PreferenceReadStatus.Loaded)
                        ReadDisplay(backup.Contents, profile.OwnerId, profile.Id, profile.DataEpoch);
                    else if (backup.Status != PreferenceReadStatus.Missing) throw new IOException("路径线备份不可用。");
                    display.BackupIdentity = backup.Identity;
                }
                Write(display, DisplayBytes(profile), display.BackupIdentity);
                displayWarnings.TryRemove(profile.Id, out _);
            }
            catch (Exception e) when (ArchiveError(e) || e is FormatException || e is System.Security.SecurityException)
            {
                // The inventory receipt is independent. A protected document
                // retains its own lease and cannot be rebased by a later save.
                displayWarnings[profile.Id] = 1;
            }
        }

        private void PrepareRollback(Document body, CompanionProfile previous)
        {
            if (!HasEmbeddedDisplay(body.Contents)) return;
            string backup = ValidateBackup(body, previous);
            SaveDisplay(body, previous, rebind: true);
            // An ordinary rotation straight from v10 leaves an unreadable
            // .bak for the previous program. First convert the SAME revision
            // under the original lease and retain its exact, bounded source.
            byte[] compatible = Encode(previous);
            body.Storage.RetainLoadedSource(RetainedV10);
            var result = body.Storage.WriteKeepingBackup(body.Identity, compatible, backup);
            if (result.Status != PreferenceWriteStatus.Saved)
                throw new IOException(result.CommitUnconfirmed ? "队友档案兼容转换结果未确认。" : "队友档案兼容转换失败。");
            body.Contents = compatible;
            body.Identity = result.Identity;
        }
    }
}
