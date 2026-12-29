using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JueMingR.Features.Fishing;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Settings;

namespace JueMingR.Infrastructure.Companions
{
    public sealed partial class FileCompanionArchive : ICompanionArchive
    {
        // Full native character data has its own bound; the preference-only
        // 64 KiB limit does not apply to banks, loadouts and Journey research.
        private const int MaximumBytes = 16 * 1024 * 1024;
        private const int OrdinaryVersion = 8, CraftEvidenceVersion = 9, PathLineVersion = 10, AutomationVersion = 11;
        private static readonly byte[] DefaultFishingBytes = new FishingCodec().Encode(CompanionBehavior.DefaultFishing);
        private readonly string root;
        private readonly Dictionary<string, Document> documents = new Dictionary<string, Document>(StringComparer.OrdinalIgnoreCase);
        private sealed class Document
        {
            internal AtomicFileDocument Storage;
            internal string Path, Identity, BackupIdentity;
            internal byte[] Contents;
            internal Document Display;
            internal bool PathLine = true, DisplayProtected;
        }

        public FileCompanionArchive(string gameDirectory)
        {
            if (String.IsNullOrWhiteSpace(gameDirectory) || !Path.IsPathRooted(gameDirectory))
                throw new ArgumentException("A host-resolved game directory is required.", nameof(gameDirectory));
            string fullRoot = Path.GetFullPath(gameDirectory);
            if (!String.Equals(Path.GetPathRoot(gameDirectory), Path.GetPathRoot(fullRoot), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A fully qualified game directory is required.", nameof(gameDirectory));
            root = Path.Combine(fullRoot, "JueMingRData", "companions");
        }

        public void Create(CompanionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!creationRosterComplete || profile.OwnerId != ConfirmDefaultOwner())
                throw new InvalidOperationException("共享名单尚未完整读取，无法新建队友。");
            CreateAtPath(profile, CharacterPath(profile.OwnerId, profile.Id));
        }

        private void CreateAtPath(CompanionProfile profile, string path)
        {
            RequireUnambiguous(profile.Id);
            CheckCharacterPaths(path, createDirectory: true);
            if (HasOrdinaryFile(path + ".delete")) throw new InvalidOperationException("该人物正在删除，未建立新档案。");
            bool alreadyHeld = documents.TryGetValue(path, out var document);
            if (!alreadyHeld) document = OpenCharacter(path);
            if (document.Contents != null)
            {
                if (!alreadyHeld) Release(document);
                throw new IOException("该队友档案已存在，未覆盖原档。");
            }
            Write(document, Encode(profile), ValidateBackup(document, null));
            SaveDisplay(document, profile);
        }

        public void SaveExisting(CompanionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            RequireUnambiguous(profile.Id);
            if (!documents.TryGetValue(CharacterPath(profile.OwnerId, profile.Id), out var document) || document.Contents == null)
                throw new IOException("没有已确认的队友档案，未重新建立文件。");
            CheckCharacterPaths(document.Path);
            if (HasOrdinaryFile(document.Path + ".delete")) throw new InvalidOperationException("该人物正在删除，未写回旧档案。");
            var previous = Decode(document.Contents);
            if (previous.Id != profile.Id || previous.OwnerId != profile.OwnerId || previous.Name != profile.Name ||
                previous.Revision > profile.Revision || previous.DataEpoch > profile.DataEpoch)
                throw new InvalidDataException("旧修订或不同身份不能覆盖当前队友档案。");
            byte[] candidate = Encode(profile);
            if (previous.Revision == profile.Revision)
            {
                // A retry of an identical old encoding is not a migration. Check
                // actual bytes as well; a cached revision is not a disk receipt.
                if (!EqualBytes(candidate, Encode(previous)) || document.PathLine != profile.Behavior.PathLineEnabled)
                    throw new InvalidDataException("同一队友修订包含不同资源。");
                using (var source = new FileStream(document.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    if (!EqualBytes(ReadExact(source, MaximumBytes), document.Contents))
                        throw new IOException("队友档案内容已变化，未确认保存。");
                if (PathLineUnconfirmed(profile.Id) && !HasEmbeddedDisplay(document.Contents)) SaveDisplay(document, profile);
                return;
            }
            PrepareRollback(document, previous);
            Write(document, candidate, ValidateBackup(document, previous));
            // Reset and a subsequent toggle can be coalesced. Equal values
            // across data epochs still refer to different bodies on reload.
            SaveDisplay(document, profile, rebind: previous.DataEpoch != profile.DataEpoch);
        }

        // The old name can survive a restart in .bak. Reproduce the *only*
        // permitted transition from those exact native bytes, including both
        // names, consecutive revisions, epoch, preferences and pending evidence.
        private static bool IsRename(CompanionProfile previous, CompanionProfile candidate)
        {
            return previous.Name != candidate.Name && previous.Revision == candidate.Revision - 1 &&
                EqualBytes(Encode(previous.Rename(candidate.Name)), Encode(candidate));
        }

        public CompanionRenameResult Rename(CompanionProfile expected, CompanionProfile candidate)
        {
            RequireUnambiguous(expected.Id);
            if (!creationRosterComplete || !documents.TryGetValue(CharacterPath(expected.OwnerId, expected.Id), out var document) ||
                document.Contents == null) throw new IOException("队友名单尚未完整读取。");
            ConfirmDefaultOwner();
            CheckCharacterPaths(document.Path);
            if (HasOrdinaryFile(document.Path + ".delete")) throw new IOException("这名队友正在删除。");
            var previous = Decode(document.Contents);
            if (!EqualBytes(Encode(expected), Encode(previous)) || !IsRename(previous, candidate) ||
                document.PathLine != expected.Behavior.PathLineEnabled || document.PathLine != candidate.Behavior.PathLineEnabled)
                throw new InvalidDataException("队友档案已变化，未改名。");

            PrepareRollback(document, previous);
            var bytes = Encode(candidate);
            var result = document.Storage.WriteWithVerifiedBackup(document.Identity, bytes, ValidateBackup(document, previous));
            if (result.Status == PreferenceWriteStatus.Saved)
            {
                document.BackupIdentity = document.Identity;
                document.Identity = result.Identity;
                document.Contents = bytes;
                return CompanionRenameResult.Saved;
            }
            if (result.CommitUnconfirmed)
            {
                // Read() caches the initial snapshot. Check both live files under
                // the original lease without clearing the storage protection.
                try
                {
                    CheckCharacterPaths(document.Path);
                    using (var source = new FileStream(document.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        var backup = document.Storage.ReadBackup();
                        if (backup.Status == PreferenceReadStatus.Loaded && EqualBytes(backup.Contents, document.Contents) &&
                            EqualBytes(ReadExact(source, MaximumBytes), bytes)) return CompanionRenameResult.SavedProtected;
                    }
                }
                catch (Exception) { return CompanionRenameResult.Unconfirmed; }
                return CompanionRenameResult.Unconfirmed;
            }
            if (result.IsProtected) return CompanionRenameResult.Protected;
            throw new IOException("改名保存失败，请重试。");
        }

        private static string ValidateBackup(Document document, CompanionProfile previous)
        {
            if (document.BackupIdentity != null) return document.BackupIdentity;
            var backup = document.Storage.ReadBackup();
            if (backup.Status == PreferenceReadStatus.Loaded)
            {
                var body = Decode(backup.Contents);
                if (previous == null || body.Id != previous.Id || body.OwnerId != previous.OwnerId ||
                    (body.Name != previous.Name && (!IsRename(body, previous) ||
                        HasEmbeddedDisplay(backup.Contents) && HasEmbeddedDisplay(document.Contents) &&
                        body.Behavior.PathLineEnabled != previous.Behavior.PathLineEnabled)) ||
                    body.Revision > previous.Revision || body.DataEpoch > previous.DataEpoch ||
                    (body.Revision == previous.Revision && !EqualBytes(backup.Contents, document.Contents)))
                    throw new InvalidDataException("无法确认队友档案的备份，已保留原件和备份。");
            }
            else if (backup.Status != PreferenceReadStatus.Missing)
                throw new IOException("无法读取队友档案的备份，未写入这名队友。");
            // Decode a found backup only on first use. A confirmed replacement
            // makes the old primary the next known backup; storage rechecks its
            // exact byte identity before each rotation, not its decoded body.
            return document.BackupIdentity = backup.Identity;
        }

        // Temporary concrete fixture entry point; production has no upsert on
        // the port. Even old fixture setup cannot first-create a retired path.
        public void Save(CompanionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            string path = CharacterPath(profile.OwnerId, profile.Id);
            if (documents.ContainsKey(path) || profile.Revision != 1) { SaveExisting(profile); return; }
            CheckCharacterPaths(path, createDirectory: true);
            if (HasOrdinaryFile(path + ".lock")) throw new IOException("已有队友档案租约记录，未建立新档案。");
            CreateAtPath(profile, path);
        }

        private static bool EqualBytes(byte[] first, byte[] second)
        {
            if (first.Length != second.Length) return false;
            for (int i = 0; i < first.Length; i++)
                if (first[i] != second[i]) return false;
            return true;
        }

        private string CharacterPath(Guid owner, Guid profile) => Path.Combine(CharactersPath, owner.ToString("N"), profile.ToString("N") + ".bin");
        private string CharactersPath => Path.Combine(root, "characters");

        private static void CheckCharacterPaths(string path, bool createDirectory = false)
        {
            if (!OrdinaryDirectory(Path.GetDirectoryName(path), createDirectory))
                throw new IOException("找不到原队友档案目录。");
            CheckDocumentFiles(path);
            CheckDocumentFiles(path + ".delete");
        }

        private static void CheckDocumentFiles(string path)
        {
            HasOrdinaryFile(path);
            HasOrdinaryFile(path + ".bak");
            HasOrdinaryFile(path + ".tmp");
            HasOrdinaryFile(path + ".lock");
        }

        private static bool OrdinaryDirectory(string path, bool create = false)
        {
            // Validate from the volume down, including the host's game path,
            // before listing a directory or allowing AtomicFileDocument to open
            // its lock. Do not ask CreateDirectory to traverse a rejected parent.
            string parent = Path.GetDirectoryName(path);
            if (parent != null && !OrdinaryDirectory(parent, create)) return false;
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) when (!create) { return false; }
            catch (DirectoryNotFoundException) when (!create) { return false; }
            catch (IOException error) when (create && (error is FileNotFoundException || error is DirectoryNotFoundException))
            {
                Directory.CreateDirectory(path);
                attributes = File.GetAttributes(path);
            }
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != FileAttributes.Directory)
                throw new IOException("队友档案目录包含链接或非普通目录，未读取或修改该位置。");
            return true;
        }

        private Document OpenCharacter(string path)
        {
            if (documents.TryGetValue(path, out var document)) return document;
            document = ReadDocument(path, MaximumBytes);
            documents.Add(path, document);
            return document;
        }

        // Caller checks ancestry and every sidecar before opening the stable lease.
        private static Document ReadDocument(string path, int maximumBytes)
        {
            var storage = new AtomicFileDocument(path, maximumBytes, protectRecovery: true);
            var result = storage.Read();
            if (result.Status != PreferenceReadStatus.Loaded && result.Status != PreferenceReadStatus.Missing)
            { storage.Dispose(); throw new IOException("队友档案读取失败：" + result.Error); }
            return new Document { Storage = storage, Path = path, Identity = result.Identity, Contents = result.Contents };
        }

        private static void Write(Document document, byte[] bytes, string expectedBackup = null)
        {
            string previousIdentity = document.Identity;
            var result = expectedBackup == null ? document.Storage.Write(previousIdentity, bytes) :
                document.Storage.WriteWithVerifiedBackup(previousIdentity, bytes, expectedBackup);
            // A failed capture does not retire its live lease or accept new disk
            // bytes. The unchanged atomic document allows safe precommit retries,
            // but latches conflicts and unconfirmed commits until process exit.
            if (result.Status != PreferenceWriteStatus.Saved)
                throw new IOException("队友档案保存失败：" + result.Error + (result.CommitUnconfirmed ? "（提交结果未确认）" : ""));
            if (expectedBackup != null) document.BackupIdentity = previousIdentity;
            document.Identity = result.Identity;
            document.Contents = bytes;
        }

        private void Release(Document document)
        { document.Display?.Storage.Dispose(); document.Storage.Dispose(); documents.Remove(document.Path); }

        private static byte[] Encode(CompanionProfile profile)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                // Do not raise the minimum reader for profiles that keep
                // both automations off. v11 extends v9, not the historical
                // v10 embedded display format. Chum lives in FishingCodec.
                writer.Write("JueMingR.Companion");
                var behavior = profile.Behavior;
                int version = OrdinaryVersion;
                if (profile.CraftResultUnconfirmed) version = CraftEvidenceVersion;
                if (behavior.AutoCaptureEnabled || behavior.Fishing.Chum) version = AutomationVersion;
                writer.Write(version);
                writer.Write(profile.Id.ToByteArray()); writer.Write(profile.OwnerId.ToByteArray());
                writer.Write(profile.Name); writer.Write(profile.Revision); writer.Write(profile.DataEpoch);
                writer.Write(behavior.Follow); writer.Write(behavior.AttackEnabled); writer.Write(behavior.AutoRespawn); writer.Write(profile.PermanentlyDead);
                writer.Write((byte)behavior.MainWeapons.Length);
                foreach (var weapon in behavior.MainWeapons)
                {
                    writer.Write(weapon.Type); writer.Write((byte)weapon.Prefix); writer.Write((byte)weapon.SlotHint);
                }
                writer.Write(behavior.HealthRecoveryEnabled); writer.Write((byte)behavior.HealthRecoveryMode);
                writer.Write(behavior.ManaRecoveryEnabled); writer.Write(behavior.AllowNurse);
                writer.Write(behavior.BuffEnabled); writer.Write(behavior.GrowthEnabled); writer.Write(behavior.FurnitureEnabled);
                WriteTypes(writer, behavior.ExcludedHealingTypes);
                WriteTypes(writer, behavior.ExcludedManaTypes);
                WriteTypes(writer, behavior.AllowedGrowthTypes);
                WriteTypes(writer, behavior.AllowedBuffTypes);
                // This embedded document uses the shared filter/list format.
                // Its preferences and the real inventory commit in one revision.
                writer.Write(behavior.TeleportStopsFishing);
                writer.Write(behavior.FishingDepositUnconfirmedSlots);
                byte[] fishing = ReferenceEquals(behavior.Fishing, CompanionBehavior.DefaultFishing) ?
                    DefaultFishingBytes : new FishingCodec().Encode(behavior.Fishing);
                writer.Write(fishing.Length); writer.Write(fishing);
                writer.Write(behavior.AutoTeleportEnabled);
                writer.Write(behavior.AutoTeleportBlockedEnabled);
                writer.Write(behavior.AutoTeleportBlockedSeconds);
                writer.Write(behavior.AutoTeleportDistanceEnabled);
                writer.Write(behavior.AutoTeleportDistanceTiles);
                if (version >= CraftEvidenceVersion) writer.Write(profile.CraftResultUnconfirmed);
                if (version >= AutomationVersion) writer.Write(behavior.AutoCaptureEnabled);
                byte[] data = profile.NativeData; writer.Write(data.Length); writer.Write(data); writer.Flush();
                using (var sha = SHA256.Create()) writer.Write(sha.ComputeHash(stream.ToArray()));
                writer.Flush();
                return stream.ToArray();
            }
        }
        private static CompanionProfile Decode(byte[] bytes)
        {
            if (bytes == null) throw new InvalidDataException("队友档案缺失，未自动补发初始物品。");
            if (bytes.Length < 32) throw new InvalidDataException("队友档案内容不完整。");
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes, 0, bytes.Length - 32);
                for (int i = 0; i < digest.Length; i++) if (digest[i] != bytes[bytes.Length - 32 + i])
                    throw new InvalidDataException("队友档案完整性校验失败，未自动重建人物。");
            }
            using (var stream = new MemoryStream(bytes, 0, bytes.Length - 32, false))
            using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                if (reader.ReadString() != "JueMingR.Companion") throw new InvalidDataException("不支持的队友档案格式。");
                int version = reader.ReadInt32();
                if (version < 1 || version > AutomationVersion) throw new InvalidDataException("不支持的队友档案格式。");
                Guid id = new Guid(reader.ReadBytes(16)), owner = new Guid(reader.ReadBytes(16));
                string name = reader.ReadString(); long revision = reader.ReadInt64(), epoch = reader.ReadInt64();
                var behavior = new CompanionBehavior { Follow = ReadBoolean(reader), AttackEnabled = ReadBoolean(reader) };
                bool permanentlyDead = version >= 4 ? ReadSupplyPreferences(reader, version, behavior) : ReadLegacy(reader, version, behavior);
                if (version >= 7)
                {
                    behavior.TeleportStopsFishing = ReadBoolean(reader);
                    behavior.FishingDepositUnconfirmedSlots = reader.ReadUInt64();
                    int fishingLength = reader.ReadInt32();
                    if (fishingLength <= 0 || fishingLength > FishingCodec.MaximumBytes ||
                        fishingLength > stream.Length - stream.Position - sizeof(int))
                        throw new InvalidDataException("队友钓鱼设置长度不符。");
                    byte[] fishing = reader.ReadBytes(fishingLength);
                    if (!EqualBytes(fishing, DefaultFishingBytes))
                    {
                        try { behavior.Fishing = new FishingCodec().Decode(fishing); }
                        catch (PreferenceFormatException e) { throw new InvalidDataException("无法读取队友钓鱼设置。", e); }
                    }
                }
                // Older layouts go straight from the existing preferences to
                // native data and keep the behavior's auto-teleport defaults.
                if (version >= 8)
                {
                    behavior.AutoTeleportEnabled = ReadBoolean(reader);
                    behavior.AutoTeleportBlockedEnabled = ReadBoolean(reader);
                    behavior.AutoTeleportBlockedSeconds = reader.ReadInt32();
                    behavior.AutoTeleportDistanceEnabled = ReadBoolean(reader);
                    behavior.AutoTeleportDistanceTiles = reader.ReadInt32();
                }
                if (version == PathLineVersion) behavior.PathLineEnabled = ReadBoolean(reader);
                bool craftResultUnconfirmed = version >= CraftEvidenceVersion && ReadBoolean(reader);
                if (version >= AutomationVersion) behavior.AutoCaptureEnabled = ReadBoolean(reader);
                int length = reader.ReadInt32();
                if (length <= 0 || length > MaximumBytes || length != stream.Length - stream.Position)
                    throw new InvalidDataException("队友人物数据长度不符。");
                return new CompanionProfile(id, owner, name, revision, epoch, behavior, reader.ReadBytes(length), permanentlyDead, craftResultUnconfirmed);
            }
        }

        private static bool ReadLegacy(BinaryReader reader, int version, CompanionBehavior behavior)
        {
            // Consume retired fields in their original positions. The default
            // constructor supplies all settings absent from older versions.
            ReadBoolean(reader); // SelfDefense
            ReadBoolean(reader); // PreferOwner
            bool permanentlyDead = version >= 2 && ReadBoolean(reader);
            if (version < 3) return permanentlyDead;
            behavior.AutoRespawn = ReadBoolean(reader);
            int slot = reader.ReadInt32(), type = reader.ReadInt32(), prefix = reader.ReadByte();
            if (slot == -1 && (type != 0 || prefix != 0))
                throw new InvalidDataException("无效的旧队友武器设置。");
            if (slot != -1) behavior.MainWeapons = new[] { new CompanionWeaponPreference(type, prefix, slot) };
            return permanentlyDead;
        }

        private static bool ReadSupplyPreferences(BinaryReader reader, int version, CompanionBehavior behavior)
        {
            behavior.AutoRespawn = ReadBoolean(reader);
            bool permanentlyDead = ReadBoolean(reader);
            int count = reader.ReadByte();
            if (count > CompanionBehavior.MaxMainWeapons) throw new InvalidDataException("无效的队友主要武器数量。");
            if (count != 0)
            {
                var weapons = new CompanionWeaponPreference[count];
                for (int i = 0; i < weapons.Length; i++)
                    weapons[i] = new CompanionWeaponPreference(reader.ReadInt32(), reader.ReadByte(), reader.ReadByte());
                behavior.MainWeapons = weapons;
            }
            behavior.HealthRecoveryEnabled = ReadBoolean(reader);
            behavior.HealthRecoveryMode = (CompanionHealthRecoveryMode)reader.ReadByte();
            behavior.ManaRecoveryEnabled = ReadBoolean(reader);
            behavior.AllowNurse = ReadBoolean(reader);
            // Until v6 the healing switch also gated paid nurse visits. Preserve
            // the effective old permission when the two controls separate.
            if (version < 6) behavior.AllowNurse &= behavior.HealthRecoveryEnabled;
            // v4's shared permission must consume just one byte before the type lists.
            behavior.BuffEnabled = ReadBoolean(reader);
            behavior.GrowthEnabled = version >= 5 ? ReadBoolean(reader) : behavior.BuffEnabled;
            if (version >= 6) behavior.FurnitureEnabled = ReadBoolean(reader);
            behavior.ExcludedHealingTypes = ReadTypes(reader);
            behavior.ExcludedManaTypes = ReadTypes(reader);
            behavior.AllowedGrowthTypes = ReadTypes(reader);
            behavior.AllowedBuffTypes = ReadTypes(reader);
            return permanentlyDead;
        }

        private static int[] ReadTypes(BinaryReader reader)
        {
            int count = reader.ReadUInt16();
            if (count > CompanionBehavior.MaxSupplyTypes) throw new InvalidDataException("无效的队友补给列表。");
            if (count == 0) return Array.Empty<int>();
            var types = new int[count];
            for (int i = 0; i < types.Length; i++) types[i] = reader.ReadInt32();
            return types;
        }

        private static void WriteTypes(BinaryWriter writer, int[] types)
        {
            writer.Write((ushort)types.Length);
            foreach (int type in types) writer.Write(type);
        }
        private static bool ReadBoolean(BinaryReader reader)
        { byte value = reader.ReadByte(); if (value > 1) throw new InvalidDataException("无效的队友设置。"); return value == 1; }
        public void Dispose()
        {
            foreach (var document in documents.Values)
            { document.Display?.Storage.Dispose(); document.Storage.Dispose(); }
            documents.Clear();
            creationRosterComplete = false;
            defaultOwnerDocument?.Storage.Dispose();
            defaultOwnerDocument = null;
        }
    }
}
