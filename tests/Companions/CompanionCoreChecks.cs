using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using JueMingR.Features.Companions;
using JueMingR.Features.Fishing;
using JueMingR.Infrastructure.Companions;
using JueMingR.Platform.Companions;

namespace JueMingR.ArchitectureTests
{
    // Opaque payloads test storage/lifetime semantics only. They deliberately do
    // not stand in for native Player serialization, use, death or multiplayer.
    internal static class CompanionCoreChecks
    {
        internal static void Check(IList<string> failures)
        {
            string parent = Path.GetFullPath(Path.GetTempPath());
            string root = Path.GetFullPath(Path.Combine(parent, "JueMingR-companion-checks-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            try
            {
                ArchiveRoundTrip(root); PreferenceRoundTrip(root); FailedCreation(root); CoalescedReset(root);
                CorruptIsolation(root); RetryRead(root); RetireOwner(root); MenuMigration(root); TerminalArchive(root); LegacyArchive(root);
                DeletionOrdering(root); DeletionRecovery(root); DeletionAfterArchiveConflict(root);
                SharedRoster(root); CreationLease(root); DefaultOwnerRecovery(root); CollisionIsolation(root); ReparseIsolation(root);
                BackupIdentityProtection(root);
                RenameRoundTrip(root);
                DisplayRollback(root);
#if DEBUG
                RetryBeforeCommit(root);
#endif
            }
            catch (Exception exception) { failures.Add("companion core: " + exception); }
            finally
            {
                if (!root.StartsWith(parent, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(root).IndexOf("JueMingR-companion-checks-", StringComparison.Ordinal) != 0)
                    throw new InvalidOperationException("Unsafe isolated test cleanup path.");
                Directory.Delete(root, true);
            }
        }
        private static void DisplayRollback(string root)
        {
            foreach (bool closeAgain in new[] { false, true })
            {
                string game = Path.Combine(root, closeAgain ? "display-reset-merged" : "display-reset");
                Guid id = Guid.NewGuid();
                using (var files = new FileCompanionArchive(game))
                {
                    Guid owner = files.LoadShared().OwnerId;
                    var saved = new CompanionProfile(id, owner, "重建", 1, 1,
                        new CompanionBehavior { PathLineEnabled = false }, new byte[] { 1 });
                    files.Create(saved);
                    var reset = saved.Revise(new byte[] { 2 }, new CompanionBehavior(), reset: true);
                    // The worker can coalesce the offline reset and the next
                    // preference revision before either reaches the archive.
                    var last = closeAgain ? reset.Revise(reset.NativeData, new CompanionBehavior { PathLineEnabled = false }) : reset;
                    files.SaveExisting(last);
                    string backup = ProfileFile(game, owner, id) + ".pathline.bak";
                    byte[] priorEpoch = File.Exists(backup) ? File.ReadAllBytes(backup) : null;
                    files.SaveExisting(last.Revise(new byte[] { 3 }));
                    Require(priorEpoch == null ? !File.Exists(backup) : File.ReadAllBytes(backup).SequenceEqual(priorEpoch),
                        "inventory alone must not rotate display data");
                }
                using (var files = new FileCompanionArchive(game))
                {
                    var current = files.LoadShared().Profiles.Single();
                    Require(current.DataEpoch == 2 && current.NativeData.Single() == 3 &&
                        current.Behavior.PathLineEnabled == !closeAgain && !files.PathLineUnconfirmed(id),
                        "coalesced reset and display change must survive a restart in the new epoch");
                }
            }
            foreach (bool pending in new[] { false, true })
            {
                string game = Path.Combine(root, pending ? "display-v9" : "display-v8");
                Guid id = Guid.NewGuid(), owner;
                byte[] data;
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(326); writer.Write("原名"); writer.Write((byte)91); writer.Flush(); data = stream.ToArray();
                }
                using (var files = new FileCompanionArchive(game))
                {
                    owner = files.LoadShared().OwnerId;
                    files.Create(new CompanionProfile(id, owner, "原名", 1, 1,
                        new CompanionBehavior { FishingDepositUnconfirmedSlots = 4 }, data, false, pending));
                }
                string path = ProfileFile(game, owner, id);
                int Version(string file)
                {
                    using (var reader = new BinaryReader(File.OpenRead(file)))
                    { reader.ReadString(); return reader.ReadInt32(); }
                }
                // Historical v10 inserts the display and evidence booleans
                // before native length. Populate that exact fixture on disk.
                byte[] old = File.ReadAllBytes(path);
                int beforeFlags = old.Length - 32 - data.Length - 4 - (pending ? 1 : 0);
                byte[] source;
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream))
                using (var hash = System.Security.Cryptography.SHA256.Create())
                {
                    writer.Write("JueMingR.Companion"); writer.Write(10);
                    int start = (int)stream.Position;
                    writer.Write(old, start, beforeFlags - start);
                    writer.Write(false); writer.Write(pending); writer.Write(data.Length); writer.Write(data);
                    writer.Flush(); writer.Write(hash.ComputeHash(stream.ToArray())); writer.Flush();
                    source = stream.ToArray();
                }
                File.WriteAllBytes(path, source);
                using (var files = new FileCompanionArchive(game))
                {
                    var original = files.LoadShared().Profiles.Single();
                    Require(!original.Behavior.PathLineEnabled && original.CraftResultUnconfirmed == pending, "read v10 exactly");
                    files.SaveExisting(original);
                    Require(File.ReadAllBytes(path).SequenceEqual(source) && !File.Exists(path + ".pathline"), "retry does not migrate");
                    var conflicting = new CompanionProfile(id, owner, original.Name, 1, 1,
                        new CompanionBehavior { FishingDepositUnconfirmedSlots = 4 }, data, false, pending);
                    RequireThrows<InvalidDataException>(() => files.SaveExisting(conflicting), "retry cannot replace the display choice");
                    Require(files.Rename(original, original.Rename("改名")) == CompanionRenameResult.Saved,
                        "rename can be the first write after v10");
                }
                Require(Version(path) == (pending ? 9 : 8) && Version(path + ".bak") == Version(path) &&
                    File.ReadAllBytes(path + ".v10").SequenceEqual(source), "both rollback bodies are compatible and the exact v10 survives");
                var deletion = new CompanionDeletion(owner, id, "改名");
                using (var files = new FileCompanionArchive(game))
                {
                    var renamed = files.LoadShared().Profiles.Single();
                    Require(renamed.Name == "改名" && !renamed.Behavior.PathLineEnabled && renamed.CraftResultUnconfirmed == pending &&
                        renamed.FishingDepositUnconfirmedSlots == 4 && renamed.NativeData.Last() == 91, "restart after rollback");
                    var enabled = renamed.Behavior; enabled.PathLineEnabled = true;
                    var next = renamed.Revise(renamed.NativeData, enabled);
                    files.SaveExisting(next);
                    files.DeleteFiles(deletion, next.Revision);
                }
                using (var files = new FileCompanionArchive(game))
                {
                    var restored = files.LoadShared().Deletions.Single();
                    files.DeleteFiles(restored, 0); files.FinishDeletion(restored);
                    Require(!File.Exists(path) && !File.Exists(path + ".v10") && !File.Exists(path + ".pathline") &&
                        !File.Exists(path + ".pathline.bak"), "extended deletion resumes with exactly the confirmed members");
                }
            }

            string fault = Path.Combine(root, "display-conflict");
            Guid profile = Guid.NewGuid();
            string display;
            using (var files = new FileCompanionArchive(fault))
            {
                var owner = files.LoadShared().OwnerId;
                var saved = new CompanionProfile(profile, owner, "冲突", 1, 1,
                    new CompanionBehavior { PathLineEnabled = false }, new byte[] { 8 });
                files.Create(saved);
                display = ProfileFile(fault, owner, profile) + ".pathline";
                File.WriteAllBytes(display, new byte[] { 42 });
                files.SaveExisting(saved.Revise(new byte[] { 9 }, new CompanionBehavior()));
                Require(files.PathLineUnconfirmed(profile) && File.ReadAllBytes(display).SequenceEqual(new byte[] { 42 }),
                    "external conflict protects cosmetic bytes independently of the inventory");
            }
            using (var files = new FileCompanionArchive(fault))
            {
                var current = files.LoadShared().Profiles.Single();
                Require(current.NativeData.Single() == 9 && current.Behavior.PathLineEnabled && files.PathLineUnconfirmed(profile),
                    "corrupt display data cannot hide or roll back the body");
                files.SaveExisting(current.Revise(new byte[] { 10 }));
                Require(File.ReadAllBytes(display).SequenceEqual(new byte[] { 42 }), "damaged cosmetic data remains protected");
            }
        }

        private static void RenameRoundTrip(string root)
        {
            string game = Path.Combine(root, "rename");
            Guid id = Guid.NewGuid(), owner;
            CompanionProfile Original(byte suffix)
            {
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(326); writer.Write("旧名字"); writer.Write(suffix);
                    return new CompanionProfile(id, owner, "旧名字", 1, 1, new CompanionBehavior
                    { FishingDepositUnconfirmedSlots = 4, AttackEnabled = false }, stream.ToArray(), true, true);
                }
            }
            using (var files = new FileCompanionArchive(game))
            {
                owner = files.LoadShared().OwnerId;
                files.Create(Original(23));
                files.Create(Fixture(Guid.NewGuid(), owner, "TAKEN", 3));
            }
            var gate = new GatedArchive(new FileCompanionArchive(game));
            using (var manager = new CompanionProfileManager(gate))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.CanCreate);
                var old = manager.Find(id);
                int reads = 0;
                Require(manager.RequestRename(old, " 旧名字 ", _ => reads++) == null, "trimmed identical name is a no-op");
                RequireThrows<InvalidOperationException>(() => manager.RequestRename(old, "taken", _ => reads++), "case-insensitive collision");
                RequireThrows<ArgumentException>(() => manager.RequestRename(old, "\ud800", _ => reads++), "incomplete UTF-16");
                var command = manager.RequestRename(old, "  新名字  ", _ => reads++);
                try
                {
                    Require(gate.Entered.Wait(5000) && manager.NameInUse("旧名字") && manager.NameInUse("新名字") &&
                        manager.Find(id) == old && !manager.RequestDeletion(owner, id), "pending rename reserves both names and excludes delete");
                    RequireThrows<InvalidOperationException>(() => manager.Update(old.Revise(old.NativeData)), "pending rename excludes ordinary save");
                    RequireThrows<InvalidOperationException>(() => manager.Add(Fixture(Guid.NewGuid(), owner, "新名字", 1)), "pending rename excludes creation");
                    manager.SetPublicationAllowed(false);
                }
                finally { gate.Allow.Set(); }
                Wait(manager, () => command.Completed);
                Require(command.Error == null && manager.Profiles.Count == 0 && gate.Writes == 1 && reads == 2,
                    "one rename, one write, no stale session publication or redundant validation");
            }
            string path = ProfileFile(game, owner, id);
            var backup = File.ReadAllBytes(path + ".bak");
            using (var foreign = new FileCompanionArchive(Path.Combine(root, "rename-foreign")))
                foreign.Save(Original(24));
            File.Copy(ProfileFile(Path.Combine(root, "rename-foreign"), owner, id), path + ".bak", true);
            using (var files = new FileCompanionArchive(game))
            {
                var current = files.LoadShared().Profiles.Single(p => p.Id == id);
                Require(current.Name == "新名字" && current.Revision == 2 && current.DataEpoch == 1 && current.PermanentlyDead &&
                    current.CraftResultUnconfirmed && current.FishingDepositUnconfirmedSlots == 4 && !current.Behavior.AttackEnabled &&
                    current.NativeData.Last() == 23, "rename preserves terminal, inventory, behavior and v9 pending evidence");
                RequireThrows<InvalidDataException>(() => files.SaveExisting(current.Revise(current.NativeData)), "reject matching identity but foreign old-name backup");
                CheckRenameDeletionRetry(root, current, File.ReadAllBytes(path), File.ReadAllBytes(path + ".bak"), backup);
                File.WriteAllBytes(path + ".bak", backup);
                files.SaveExisting(current.Revise(current.NativeData));
            }
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.CanCreate);
                foreach (string name in new[] { "第三名", "第四名" })
                {
                    var command = manager.RequestRename(manager.Find(id), name, _ => { });
                    Wait(manager, () => command.Completed);
                    Require(command.Error == null && manager.Find(id).Name == name, "consecutive rename");
                }
                Require(manager.RequestDeletion(owner, id), "delete after consecutive renames");
                Wait(manager, () => manager.Deletions.Single().FilesRemoved);
                Require(!File.Exists(path) && !File.Exists(path + ".bak"), "retire the recognized older-name backup too");
            }
        }

        private static void CheckRenameDeletionRetry(string root, CompanionProfile profile, byte[] primary, byte[] unrelated, byte[] previous)
        {
            string game = Path.Combine(root, "rename-delete");
            string path = ProfileFile(game, profile.OwnerId, profile.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, primary);
            File.WriteAllBytes(path + ".bak", unrelated);
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.CanCreate);
                Require(manager.RequestDeletion(profile.OwnerId, profile.Id), "request deletion with a valid primary");
                Wait(manager, () => manager.Deletions.Single().Error != null);
                Require(File.ReadAllBytes(path).SequenceEqual(primary) && File.ReadAllBytes(path + ".bak").SequenceEqual(unrelated) &&
                    !File.Exists(path + ".delete") && !File.Exists(path + ".delete.tmp"),
                    "same IDs and adjacent revision cannot authorize deletion of an old name with a different native tail");
                File.WriteAllBytes(path + ".bak", previous);
                Require(manager.RetryDeletion(profile.OwnerId, profile.Id), "retry after restoring the exact previous name");
                Wait(manager, () => manager.Deletions.Single().FilesRemoved);
                Require(!File.Exists(path) && !File.Exists(path + ".bak") && File.Exists(path + ".delete"),
                    "a verified renamed pair is deleted under the normal cleanup intent");
            }
        }

        private static void DeletionOrdering(string root)
        {
            string game = Path.Combine(root, "deletion-order"), ownerKey = "deletion-order-owner";
            Guid id = Guid.NewGuid();
            using (var files = new FileCompanionArchive(game))
            {
                Guid owner = files.LoadOwner(ownerKey).OwnerId;
                files.Save(new CompanionProfile(id, owner, "排序目标", 1, 1, new CompanionBehavior(), new byte[] { 1 }));
            }
            var gate = new GatedArchive(new FileCompanionArchive(game));
            using (var manager = new CompanionProfileManager(gate))
            {
                manager.SetOwner(ownerKey);
                Wait(manager, () => manager.Profiles.Count == 1);
                var original = manager.Find(id);
                manager.Update(original.Revise(new byte[] { 2 }));
                try
                {
                    Require(gate.Entered.Wait(5000) && manager.RequestDeletion(original.OwnerId, id), "confirm while an original write is inside the real archive worker");
                    manager.RetrySave(id);
                    Require(manager.Profiles.Count == 0 && manager.Find(id) == null, "accepted deletion retires immediately before in-flight settlement");
                }
                finally { gate.Allow.Set(); }
                Wait(manager, () => manager.Deletions.Single().FilesRemoved);
                Require(manager.Profiles.Count == 0 && manager.Find(id) == null && gate.Writes == 1,
                    "earlier original write finishes without publishing the retired character or scheduling a second write");
                manager.FinishDeletion(original.OwnerId, id);
                Wait(manager, () => manager.IsDeletionComplete(id));
            }
            using (var files = new FileCompanionArchive(game))
            {
                Require(files.LoadShared().Profiles.Count == 0, "a new archive load has neither the old character nor a new recovery candidate");
                Guid owner = files.LoadOwner(ownerKey).OwnerId;
                RequireThrows<IOException>(() => files.SaveExisting(Fixture(id, owner, "排序目标", 3).Revise(new byte[] { 3 })),
                    "the ordinary capture path cannot recreate a retired identity, even after marker cleanup and restart");
                Require(!File.Exists(ProfileFile(game, owner, id)) && !File.Exists(ProfileFile(game, owner, id) + ".tmp"),
                    "stale capture leaves the retired primary and candidate absent");
            }
        }

        private static void DeletionRecovery(string root)
        {
            string game = Path.Combine(root, "deletion"), key = "delete-owner";
            Guid id = Guid.NewGuid(), neighbor = Guid.NewGuid(), owner;
            string path;
            byte[] primary, backup;
            using (var archive = new FileCompanionArchive(game))
            {
                owner = archive.LoadOwner(key).OwnerId;
                var first = new CompanionProfile(id, owner, "删除对象", 1, 1, new CompanionBehavior(), new byte[] { 1 });
                archive.Save(first);
                archive.Save(first.Revise(new byte[] { 2 }));
                archive.Save(new CompanionProfile(neighbor, owner, "保留对象", 1, 1, new CompanionBehavior(), new byte[] { 31 }));
                path = Path.Combine(game, "JueMingRData", "companions", "characters", owner.ToString("N"), id.ToString("N") + ".bin");
                primary = File.ReadAllBytes(path);
                backup = File.ReadAllBytes(path + ".bak");
                File.Copy(path, path + ".tmp");
            }
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetOwner(key);
                Wait(manager, () => manager.Profiles.Count == 2);
                Require(manager.TryReserve(id, out long generation), "deletion has an active original generation");
                var latest = manager.Find(id).Revise(new byte[] { 3 });
                using (var backupReader = new FileStream(path + ".bak", FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Require(manager.RequestDeletion(owner, id) && manager.Find(id) == null && !manager.OwnsActivation(id, generation) &&
                        !manager.TryReserve(id, out _), "acceptance fences the exact actor and old UI immediately");
                    bool stale = false;
                    try { manager.Update(latest, generation); } catch (InvalidOperationException) { stale = true; }
                    Require(stale, "stale activation cannot enqueue a save after acceptance");
                    Wait(manager, () => manager.Deletions.Single().Error != null);
                    Require(!File.Exists(path) && File.Exists(path + ".bak") && File.Exists(path + ".tmp") && File.Exists(path + ".delete"),
                        "a real sharing failure leaves protected recovery material and a durable receipt after primary removal");
                    manager.SetPublicationAllowed(false);
                    Require(!manager.RetryDeletion(owner, id) && manager.Profiles.Count == 0,
                        "no current player can request a retry while publication is revoked");
                    manager.SetOwner("another-delete-player");
                    Require(!manager.RetryDeletion(manager.OwnerId, id) && manager.Profiles.Single().Id == neighbor,
                        "a different player can see the shared roster but the default ID cannot authorize another archive's deletion");
                }
            }
            // Reconstruct the exact pre-Move cut with the real candidate bytes;
            // an uncommitted marker must neither hide nor remove the live archive.
            byte[] intent = File.ReadAllBytes(path + ".delete");
            File.Move(path + ".delete", path + ".delete.tmp");
            File.WriteAllBytes(path, primary);
            // Remove the fixture's other staged file so the normal archive
            // writer can create its own candidate during this gameplay save.
            File.Delete(path + ".tmp");
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetOwner(key);
                Wait(manager, () => manager.Ready);
                Require(manager.LoadError == null && manager.Profiles.Count == 2 && manager.Deletions.Count == 0,
                    "a fresh load at the actual pre-commit cut leaves both legitimate characters published");
                var changed = manager.Find(id).Revise(new byte[] { 42 }, new CompanionBehavior { Follow = false });
                manager.Update(changed);
                Wait(manager, () => manager.IsSaved(id));
                byte[] latest = File.ReadAllBytes(path);
                backup = File.ReadAllBytes(path + ".bak");
                Require(!latest.SequenceEqual(primary) && backup.SequenceEqual(primary) &&
                    File.ReadAllBytes(path + ".delete.tmp").SequenceEqual(intent),
                    "an ordinary post-restart save changes the body and backup without consuming an uncommitted deletion");
                File.Copy(path, path + ".tmp");

                File.WriteAllBytes(path + ".delete.tmp", new byte[] { 88 });
                Require(manager.RequestDeletion(owner, id), "new explicit confirmation encounters a staged journal");
                Wait(manager, () => manager.Deletions.Single().Error != null);
                Require(File.ReadAllBytes(path + ".delete.tmp").SequenceEqual(new byte[] { 88 }) && File.ReadAllBytes(path).SequenceEqual(latest),
                    "an unconfirmed changed journal cannot delete or hide the live disk profile");
                foreach (byte[] foreign in new[] { ReplaceDeletionOwner(intent, Guid.NewGuid(), id), ReplaceDeletionOwner(intent, owner, neighbor) })
                {
                    File.WriteAllBytes(path + ".delete.tmp", foreign);
                    Require(manager.RetryDeletion(owner, id), "retry verifies any staged record against its actual owner and profile");
                    Wait(manager, () => manager.Deletions.Single().Error != null);
                    Require(File.ReadAllBytes(path + ".delete.tmp").SequenceEqual(foreign) && File.ReadAllBytes(path).SequenceEqual(latest) &&
                        !File.Exists(path + ".delete"), "a valid record for a different owner or profile preserves itself and the newer live archive");
                }
                File.WriteAllBytes(path + ".delete.tmp", intent);
                using (var backupReader = new FileStream(path + ".bak", FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Require(manager.RetryDeletion(owner, id), "a confirmed older staged journal for the exact character can safely recommit");
                    Wait(manager, () => manager.Deletions.Single().Error != null);
                    Require(!File.Exists(path) && !File.Exists(path + ".delete.tmp") && File.Exists(path + ".delete"),
                        "recommit retires the older verified journal and leaves a usable committed receipt at the later cut");
                }
            }
            File.WriteAllBytes(path + ".bak", new byte[] { 57 });
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetOwner(key);
                Wait(manager, () => manager.Ready && manager.Deletions.Single().Error != null);
                Require(manager.Profiles.Single().Id == neighbor && !manager.Deletions.Single().FilesRemoved &&
                    File.ReadAllBytes(path + ".bak").SequenceEqual(new byte[] { 57 }) && File.Exists(path + ".tmp"),
                    "fresh owner load hides the interrupted deletion and refuses external replacement before deleting another file");
                File.WriteAllBytes(path + ".bak", backup);
                Require(manager.RetryDeletion(owner, id), "the original owner can retry the exact failed deletion");
                Wait(manager, () => manager.Deletions.Single().FilesRemoved);
                Require(!File.Exists(path + ".bak") && !File.Exists(path + ".tmp") && File.Exists(path + ".delete") && File.Exists(path + ".lock"),
                    "retry cleans both recovery variants and retains intent until shortcuts acknowledge");
                manager.FailDeletionBindings(owner, id);
                Require(manager.Deletions.Single().Error.Contains("快捷键") && manager.NameInUse("删除对象"),
                    "shortcut failure has its own stage and reserves the original name while pending");
            }
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetOwner(key);
                Wait(manager, () => manager.Ready && manager.Deletions.Single().FilesRemoved);
                manager.FinishDeletion(owner, id);
                Wait(manager, () => manager.Deletions.Count == 0);
                Require(!File.Exists(path + ".delete") && manager.Profiles.Single().Id == neighbor && !manager.NameInUse("删除对象"),
                    "confirmed persistent cleanup preserves the neighbor and releases the exact name");
                var replacement = new CompanionProfile(Guid.NewGuid(), manager.OwnerId, "删除对象", 1, 1, new CompanionBehavior(), new byte[] { 55 });
                manager.Add(replacement);
                Wait(manager, () => manager.Profiles.Count == 2);
                Require(manager.Find(id) == null && manager.Find(replacement.Id) != null, "same-name reconstruction owns a new identity");
            }
        }

        private static byte[] ReplaceDeletionOwner(byte[] intent, Guid owner, Guid profile)
        {
            // Keep a trustworthy checksum so the fixture exercises identity,
            // not the earlier rejection of corrupt or truncated bytes.
            byte[] bytes = (byte[])intent.Clone();
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
            {
                reader.ReadString();
                int ownerOffset = checked((int)reader.BaseStream.Position);
                Buffer.BlockCopy(owner.ToByteArray(), 0, bytes, ownerOffset, 16);
                Buffer.BlockCopy(profile.ToByteArray(), 0, bytes, ownerOffset + 16, 16);
            }
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                int checksumOffset = bytes.Length - 32;
                Buffer.BlockCopy(sha.ComputeHash(bytes, 0, checksumOffset), 0, bytes, checksumOffset, 32);
            }
            return bytes;
        }

        private static void DeletionAfterArchiveConflict(string root)
        {
            const string key = "replace-owner", name = "同身份的外部替换";
            string game = Path.Combine(root, "delete-after-replace"), alternateGame = Path.Combine(root, "delete-replacement-source");
            Guid id = Guid.NewGuid(), owner;
            using (var archive = new FileCompanionArchive(game))
            {
                owner = archive.LoadOwner(key).OwnerId;
                archive.Save(new CompanionProfile(id, owner, name, 1, 1, new CompanionBehavior(), new byte[] { 51 }));
            }
            using (var alternate = new FileCompanionArchive(alternateGame))
                alternate.Save(new CompanionProfile(id, owner, name, 1, 1, new CompanionBehavior(), new byte[] { 99 }));
            string leaf = Path.Combine("JueMingRData", "companions", "characters", owner.ToString("N"), id.ToString("N") + ".bin");
            string path = Path.Combine(game, leaf), external = path + ".external-test";
            byte[] original = File.ReadAllBytes(path), replacement = File.ReadAllBytes(Path.Combine(alternateGame, leaf));
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetOwner(key);
                Wait(manager, () => manager.Profiles.Count == 1);
                var current = manager.Find(id);
                Require(manager.TryReserve(id, out long activation), "the original body is active before external replacement");
                File.WriteAllBytes(external, replacement);
                File.Replace(external, path, null);
                var latest = current.Revise(new byte[] { 52 });
                manager.Update(latest, activation);
                Wait(manager, () => manager.SaveFailed(id));
                Require(manager.SaveError(id).Contains("external-document-change") && File.ReadAllBytes(path).SequenceEqual(replacement) &&
                    ReferenceEquals(manager.FindActivated(id, activation), latest),
                    "the real atomic save rejects the replacement while keeping the latest live body and original baseline");
                using (var second = new CompanionProfileManager(new FileCompanionArchive(game)))
                {
                    second.SetPublicationAllowed(true);
                    Wait(second, () => second.Ready);
                    Require(second.LoadError.Contains(id.ToString("N")) && second.Find(id) == null && !second.TryReserve(id, out _),
                        "another instance cannot activate the replaced disk body through the still-held operating-system lease");
                }
                manager.RetryActivatedSave(id, activation);
                manager.Release(id, activation);
                Require(!manager.TryReserve(id, out _), "releasing the actor cannot authorize joining with an unconfirmed capture");
                Require(manager.RequestDeletion(owner, id), "the exact owned character can request deletion after its failed save");
                Wait(manager, () => manager.Deletions.Single().Error != null);
                Require(!manager.Deletions.Single().FilesRemoved && !File.Exists(path + ".delete") && File.ReadAllBytes(path).SequenceEqual(replacement),
                    "deletion preserves the previously rejected replacement even with a legitimate owner, profile, and revision");

                File.WriteAllBytes(external, original);
                File.Replace(external, path, null);
                Require(manager.RetryDeletion(owner, id), "the same operation may retry once the trusted source is restored");
                Wait(manager, () => manager.Deletions.Single().FilesRemoved);
                manager.FinishDeletion(owner, id);
                Wait(manager, () => manager.IsDeletionComplete(id));
                Require(!File.Exists(path), "the original trusted archive becomes deletable after repair");
            }
        }
        private static void ArchiveRoundTrip(string root)
        {
            string game = Path.Combine(root, "roundtrip"); Guid owner, id = Guid.NewGuid();
            byte[] bytes = Enumerable.Range(0, 131072).Select(n => (byte)(n % 251)).ToArray();
            using (var archive = new FileCompanionArchive(game))
            {
                owner = archive.LoadOwner("local-file-before-display-rename").OwnerId;
                archive.LinkOwner("cloud-file-after-native-move", owner);
                var original = new CompanionProfile(id, owner, "旅伴", 1, 1, new CompanionBehavior(), bytes);
                archive.Save(original);
                bytes[0] = 255;
                var changed = original.Revise(new byte[] { 150 }, new CompanionBehavior { Follow = false });
                archive.Save(changed);
                bool stale = false;
                try { archive.Save(original); } catch (InvalidDataException) { stale = true; }
                Require(stale, "older resource revision is rejected");
            }
            using (var archive = new FileCompanionArchive(game))
            {
                var local = archive.LoadOwner("local-file-before-display-rename");
                var cloud = archive.LoadOwner("cloud-file-after-native-move");
                Require(local.OwnerId == owner && cloud.OwnerId == owner && local.Profiles.Count == 1 && cloud.Profiles.Count == 1, "explicit native-file migration preserves one owner and profile");
                Require(local.Profiles[0].Id == id && local.Profiles[0].NativeData.SequenceEqual(new byte[] { 150 }) && !local.Profiles[0].Behavior.Follow, "new archive instance loads the one latest resource revision with matching preferences");
                RequireAutoTeleportDefaults(local.Profiles[0].Behavior);
                Require(archive.LoadOwner("different-real-character-file").Profiles.Count == 0, "a different file cannot claim companions by display name");
            }
        }
        private static void LegacyArchive(string root)
        {
            foreach(var fixture in new[]{new[]{1,1},new[]{2,1},new[]{3,1},new[]{4,0},new[]{4,1},new[]{5,0},new[]{5,1},new[]{6,0},new[]{6,1},new[]{7,1}})
            {
            int version=fixture[0];bool enabled=fixture[1]!=0, terminal=version==2||version>=4;
            string game=Path.Combine(root,"v"+version+"-"+enabled);Guid owner,id=Guid.NewGuid();
            using(var archive=new FileCompanionArchive(game)){owner=archive.LoadOwner("legacy").OwnerId;}
            string folder=Path.Combine(game,"JueMingRData","companions","characters",owner.ToString("N"));Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,id.ToString("N")+".bin");
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream,new System.Text.UTF8Encoding(false,true)))
            {
                // Independently encode the historical formats rather than use
                // the current encoder to pretend it emitted a legacy file.
                writer.Write("JueMingR.Companion");writer.Write(version);writer.Write(id.ToByteArray());writer.Write(owner.ToByteArray());
                writer.Write("旧人物");writer.Write(7L);writer.Write(3L);writer.Write(false);writer.Write(true);
                if(version<4)
                {
                    writer.Write(true);writer.Write(false);
                    if(version>=2)writer.Write(terminal);
                    if(version==3){writer.Write(false);writer.Write(48);writer.Write(39);writer.Write((byte)60);}
                }
                else
                {
                    writer.Write(false);writer.Write(terminal);writer.Write((byte)1);
                    writer.Write(39);writer.Write((byte)60);writer.Write((byte)48);
                    writer.Write(version>=5 && enabled);writer.Write((byte)1);writer.Write(true);writer.Write(version>=5);writer.Write(enabled);
                    if(version>=5)writer.Write(!enabled);
                    if(version>=6)writer.Write(true);
                    foreach (int type in new[]{28,110,29,292}) {writer.Write((ushort)1);writer.Write(type);}
                }
                if (version == 7)
                {
                    // The v7 record contains a real embedded fishing document
                    // and no auto-teleport fields before the native payload.
                    writer.Write(false);
                    writer.Write(1UL << 49);
                    byte[] fishing = new FishingCodec().Encode(new FishingOptions(equipment: true, cut: true, storeMode: 2));
                    writer.Write(fishing.Length);
                    writer.Write(fishing);
                }
                writer.Write(2);writer.Write(new byte[]{44,55});writer.Flush();
                using(var sha=System.Security.Cryptography.SHA256.Create())writer.Write(sha.ComputeHash(stream.ToArray()));writer.Flush();File.WriteAllBytes(path,stream.ToArray());
            }
            byte[] original = File.ReadAllBytes(path);
            using(var archive=new FileCompanionArchive(game))
            {
                var old=archive.LoadOwner("legacy").Profiles.Single();
                var behavior = old.Behavior;
                Require(old.Id==id && old.OwnerId==owner && old.Revision==7 && old.DataEpoch==3 && old.PermanentlyDead==terminal &&
                    old.NativeData.SequenceEqual(new byte[]{44,55}) && !behavior.Follow && behavior.AttackEnabled && behavior.AutoRespawn==(version<3),
                    "legacy archive preserves native bytes, ownership, terminal identity, and retained behavior fields");
                Require(behavior.BuffEnabled==enabled && behavior.GrowthEnabled==(version>=5?!enabled:enabled) && behavior.ManaRecoveryEnabled && behavior.FurnitureEnabled==(version>=6),
                    "v1–v3 defaults, v4 common permission and v5 separate permissions retain their actual meanings");
                Require(behavior.HealthRecoveryEnabled==(version<4 || version>=5&&enabled) && behavior.AllowNurse==(version<4 || version==5&&enabled || version>=6) &&
                    behavior.HealthRecoveryMode==(version<4?CompanionHealthRecoveryMode.Smart:CompanionHealthRecoveryMode.Fast) &&
                    behavior.ExcludedHealingTypes.SequenceEqual(version<4?Array.Empty<int>():new[]{28}) &&
                    behavior.ExcludedManaTypes.SequenceEqual(version<4?Array.Empty<int>():new[]{110}) &&
                    behavior.AllowedGrowthTypes.SequenceEqual(version<4?Array.Empty<int>():new[]{29}) &&
                    behavior.AllowedBuffTypes.SequenceEqual(version<4?Array.Empty<int>():new[]{292}),
                    "older recovery defaults and v4's four source lists retain their real fields");
                Require(behavior.TeleportStopsFishing == (version < 7) &&
                    behavior.FishingDepositUnconfirmedSlots == (version == 7 ? 1UL << 49 : 0UL) &&
                    behavior.Fishing.Equipment == (version == 7) && !behavior.Fishing.Loadout &&
                    behavior.Fishing.Cut == (version == 7) && behavior.Fishing.StoreMode == (version == 7 ? 2 : 0) &&
                    behavior.Fishing.FilterMode == 0,
                    "legacy reads retain actual v7 fishing settings and supply defaults for earlier versions");
                RequireAutoTeleportDefaults(behavior);
                Require(behavior.MainWeapons.Length==(version>=3?1:0),"v3 and v4 preserve a manual selection");
                if(version>=3) Require(behavior.MainWeapons[0].SlotHint==48&&behavior.MainWeapons[0].Type==39&&behavior.MainWeapons[0].Prefix==60,
                    "the historical actual-slot preference is retained");
                archive.Save(old);
                Require(original.SequenceEqual(File.ReadAllBytes(path)),"loading and reaccepting an identical old revision leaves the original format untouched");
                behavior.GrowthEnabled=!enabled;behavior.HealthRecoveryEnabled=false;behavior.AllowNurse=true;behavior.FurnitureEnabled=true;
                archive.Save(old.Revise(old.NativeData,behavior));
            }
            using(var stream=File.OpenRead(path))using(var reader=new BinaryReader(stream))
            { Require(reader.ReadString()=="JueMingR.Companion"&&reader.ReadInt32()==8,"the next complete revision writes one v8 record"); }
            Require(original.SequenceEqual(File.ReadAllBytes(path + ".bak")),
                "the original legacy bytes remain as the atomic migration backup");
            using(var archive=new FileCompanionArchive(game))
            {
                var saved=archive.LoadOwner("legacy").Profiles.Single();
                Require(saved.PermanentlyDead==terminal && saved.Behavior.BuffEnabled==enabled && saved.Behavior.GrowthEnabled!=enabled && saved.Behavior.FurnitureEnabled && saved.Behavior.AllowNurse && !saved.Behavior.HealthRecoveryEnabled &&
                    saved.NativeData.SequenceEqual(new byte[]{44,55}) && saved.Revision==8 && saved.DataEpoch==3,
                    "nurse and furniture controls survive v8 with the same terminal identity and native bytes");
                if (version == 7)
                    Require(!saved.Behavior.TeleportStopsFishing && saved.Behavior.Fishing.Equipment &&
                        saved.Behavior.Fishing.Cut && saved.Behavior.Fishing.StoreMode == 2 &&
                        saved.FishingDepositUnconfirmedSlots == 1UL << 49,
                        "a fresh v8 revision retains the v7 fishing preferences and unsatisfied receipt");
                RequireAutoTeleportDefaults(saved.Behavior);
            }
            }
        }
        private static void RequireAutoTeleportDefaults(CompanionBehavior behavior)
        {
            Require(!behavior.AutoTeleportEnabled &&
                behavior.AutoTeleportBlockedEnabled && behavior.AutoTeleportBlockedSeconds == 5 &&
                behavior.AutoTeleportDistanceEnabled && behavior.AutoTeleportDistanceTiles == 150,
                "auto-teleport defaults off while both conditions retain their independent defaults");
        }

        private static void PreferenceRoundTrip(string root)
        {
            string game=Path.Combine(root,"preferences");Guid owner,id=Guid.NewGuid();
            var behavior=new CompanionBehavior
            {
                AutoRespawn=false,HealthRecoveryEnabled=false,HealthRecoveryMode=CompanionHealthRecoveryMode.Fast,
                ManaRecoveryEnabled=false,AllowNurse=false,BuffEnabled=false,GrowthEnabled=true,FurnitureEnabled=true,
                TeleportStopsFishing=false,
                AutoTeleportEnabled=true,AutoTeleportBlockedEnabled=false,AutoTeleportBlockedSeconds=17,
                AutoTeleportDistanceEnabled=false,AutoTeleportDistanceTiles=Int32.MaxValue,
                FishingDepositUnconfirmedSlots=(1UL << 9) | (1UL << 49),
                Fishing=new FishingOptions(equipment:true,cut:true,storeMode:2,filterMode:1,match:1)
                    .WithList(1,1,new FishList(keywords:new[]{"鲈鱼"})).SavePreset(1,1).Change(3,0),
                MainWeapons=new[]{new CompanionWeaponPreference(39,60,12),new CompanionWeaponPreference(3507,0,49)},
                ExcludedHealingTypes=new[]{28},ExcludedManaTypes=new[]{110},AllowedGrowthTypes=new[]{29,109},AllowedBuffTypes=new[]{292}
            };
            var clone=behavior.Clone();clone.Follow=false;behavior.AutoTeleportBlockedSeconds=1;
            behavior.MainWeapons[0]=default(CompanionWeaponPreference);behavior.ExcludedHealingTypes[0]=1;behavior.ExcludedManaTypes[0]=2;
            behavior.AllowedGrowthTypes[0]=3;behavior.AllowedBuffTypes[0]=4;
            Require(clone.MainWeapons[0].Type==39 && clone.ExcludedHealingTypes[0]==28 && clone.ExcludedManaTypes[0]==110 &&
                clone.AllowedGrowthTypes[0]==29 && clone.AllowedBuffTypes[0]==292,"each cloned preference array is independent");
            using(var archive=new FileCompanionArchive(game))
            {owner=archive.LoadOwner("creator").OwnerId;archive.Save(new CompanionProfile(id,owner,"偏好保存",1,1,clone,new byte[]{7,9},true));}
            using(var archive=new FileCompanionArchive(game))
            {
                var profile=archive.LoadOwner("creator").Profiles.Single();var saved=profile.Behavior;
                Require(profile.OwnerId==owner && profile.Id==id && profile.PermanentlyDead && profile.NativeData.SequenceEqual(new byte[]{7,9}) &&
                    !saved.Follow && !saved.AutoRespawn && saved.MainWeapons.Length==2 && saved.MainWeapons[0].Prefix==60 && saved.MainWeapons[1].SlotHint==49 &&
                    !saved.HealthRecoveryEnabled && saved.HealthRecoveryMode==CompanionHealthRecoveryMode.Fast && !saved.ManaRecoveryEnabled &&
                    !saved.AllowNurse && !saved.BuffEnabled && saved.GrowthEnabled && saved.FurnitureEnabled && saved.ExcludedHealingTypes.SequenceEqual(new[]{28}) && saved.ExcludedManaTypes.SequenceEqual(new[]{110}) &&
                    saved.AllowedGrowthTypes.SequenceEqual(new[]{29,109}) && saved.AllowedBuffTypes.SequenceEqual(new[]{292}),
                    "one v8 record reopens the full settings with native, owner and terminal data intact");
                Require(saved.AutoTeleportEnabled && !saved.AutoTeleportBlockedEnabled && saved.AutoTeleportBlockedSeconds == 17 &&
                    !saved.AutoTeleportDistanceEnabled && saved.AutoTeleportDistanceTiles == Int32.MaxValue,
                    "disabled conditions keep their distinct saved thresholds and the total switch remains independent");
                Require(!saved.TeleportStopsFishing && profile.FishingDepositUnconfirmedSlots == ((1UL << 9) | (1UL << 49)) &&
                    saved.Fishing.Equipment && !saved.Fishing.Loadout && saved.Fishing.Cut &&
                    saved.Fishing.StoreMode == 0 && saved.Fishing.LastStoreMode == 2 && saved.Fishing.FilterMode == 1 && saved.Fishing.Match == 1 &&
                    saved.Fishing.List(1,1).Keywords.SequenceEqual(new[]{"鲈鱼"}) &&
                    saved.Fishing.Presets.Single().Content.Keywords.SequenceEqual(new[]{"鲈鱼"}),
                    "fishing modes, last enabled storage mode, scoped list and matching preset migrate as one profile revision");
                Require(profile.Revise(profile.NativeData,new CompanionBehavior()).FishingDepositUnconfirmedSlots == profile.FishingDepositUnconfirmedSlots &&
                    profile.Revise(new byte[]{8},new CompanionBehavior(),reset:true).FishingDepositUnconfirmedSlots == 0,
                    "ordinary changes preserve quarantined storage evidence; only the established full reset clears it");
                saved.AutoRespawn=true;saved.MainWeapons[0]=default(CompanionWeaponPreference);saved.ExcludedHealingTypes[0]=1;
                saved.AutoTeleportDistanceTiles=150;
                Require(!profile.Behavior.AutoRespawn&&profile.Behavior.MainWeapons[0].Type==39&&profile.Behavior.ExcludedHealingTypes[0]==28 &&
                    profile.SettingValue(CompanionSetting.AutoTeleportDistanceTiles)==Int32.MaxValue,
                    "caller's edits cannot mutate the stored profile or its arrays");
                var preferences=profile.Behavior;
                Require(!preferences.AutoCaptureEnabled && !preferences.Fishing.Chum, "v8 has neither new automation enabled");
                preferences.AutoCaptureEnabled=true;
                preferences.Fishing=preferences.Fishing.Change(11,1);
                preferences.PathLineEnabled=false;
                archive.SaveExisting(profile.Revise(profile.NativeData,preferences,craftResultUnconfirmed:true));
            }
            using(var archive=new FileCompanionArchive(game))
            {
                var profile=archive.LoadOwner("creator").Profiles.Single();
                Require(profile.SettingValue(CompanionSetting.AutoCapture)==1 && profile.SettingValue(CompanionSetting.FishingChum)==1 &&
                    profile.Fishing.List(1,1).Keywords.SequenceEqual(new[]{"鲈鱼"}) && !profile.Behavior.PathLineEnabled &&
                    profile.NativeData.SequenceEqual(new byte[]{7,9}) && profile.CraftResultUnconfirmed &&
                    profile.FishingDepositUnconfirmedSlots==((1UL<<9)|(1UL<<49)),
                    "v11 round trip keeps both automations, sidecar display, filters, native data and quarantined slots");
                var preferences=profile.Behavior;
                preferences.AutoCaptureEnabled=false;
                archive.SaveExisting(profile.Revise(profile.NativeData,preferences));
            }
            using(var archive=new FileCompanionArchive(game))
            {
                var profile=archive.LoadOwner("creator").Profiles.Single();
                Require(!profile.Behavior.AutoCaptureEnabled && profile.Fishing.Chum &&
                    profile.CraftResultUnconfirmed && !profile.Behavior.PathLineEnabled,
                    "turning off nearby capture leaves chum, crafting evidence and path-line choices untouched");
            }
        }
        private static void TerminalArchive(string root)
        {
            string game = Path.Combine(root,"terminal"); Guid id = Guid.NewGuid();
            using (var archive = new FileCompanionArchive(game))
            using (var manager = new CompanionProfileManager(archive))
            {
                manager.SetOwner("creator"); Wait(manager,()=>manager.Ready);
                var profile = new CompanionProfile(id,manager.OwnerId,"硬核终局",1,1,new CompanionBehavior(),new byte[]{2});
                manager.Add(profile); Wait(manager,()=>manager.IsSaved(id)); long generation;
                Require(manager.TryReserve(id,out generation),"living hardcore archive can activate");
                profile=profile.Revise(new byte[]{0},permanentlyDead:true); manager.Update(profile); manager.Release(id,generation);
                Require(!manager.TryReserve(id,out generation),"terminal marker immediately blocks activation before disk completion");
                Wait(manager,()=>manager.IsSaved(id));
            }
            using(var archive = new FileCompanionArchive(game))
            {
                var profile=archive.LoadShared().Profiles.Single();
                Require(profile.PermanentlyDead && profile.NativeData[0]==0,"terminal marker and final resources survive a fresh archive reader");
                var behavior=profile.Revise(profile.NativeData,new CompanionBehavior());
                Require(behavior.PermanentlyDead,"behavior restoration cannot revive terminal character");
                var reset=behavior.Revise(new byte[]{100},reset:true);
                Require(!reset.PermanentlyDead && reset.DataEpoch==profile.DataEpoch+1,"only explicit reset creates a fresh lifecycle epoch");
                archive.Save(reset);
            }
        }
        private static void FailedCreation(string root)
        {
            using (var archive = new FailOnceArchive(new FileCompanionArchive(Path.Combine(root, "failure"))))
            using (var manager = new CompanionProfileManager(archive))
            {
                manager.SetOwner("creator"); Wait(manager, () => manager.Ready);
                var profile = new CompanionProfile(Guid.NewGuid(), manager.OwnerId, "重试", 1, 1, new CompanionBehavior(), new byte[] { 41, 42, 43 });
                manager.Add(profile);
                long generation;
                Require(!manager.TryReserve(profile.Id, out generation), "first commit must finish before activation");
                Wait(manager, () => manager.SaveFailed(profile.Id));
                Require(manager.Profiles.Count == 1 && manager.Find(profile.Id).NativeData.SequenceEqual(new byte[] { 41, 42, 43 }) && !manager.TryReserve(profile.Id, out generation), "failed first commit retains one retryable draft without an activatable body");
                manager.RetrySave(profile.Id); Wait(manager, () => manager.IsSaved(profile.Id));
                Require(!manager.SaveFailed(profile.Id) && manager.TryReserve(profile.Id, out generation), "same draft can commit and activate after explicit retry");
                long duplicate; Require(!manager.TryReserve(profile.Id, out duplicate), "same profile has one active body");
                manager.Release(profile.Id, generation); Require(manager.TryReserve(profile.Id, out duplicate) && duplicate != generation, "new activation has a new generation");
                manager.Release(profile.Id, generation);
                Require(manager.OwnsActivation(profile.Id, duplicate), "old release cannot revoke a successor");
                manager.Release(profile.Id, duplicate);
            }
        }
        private static void CoalescedReset(string root)
        {
            var gated = new GatedArchive(new FileCompanionArchive(Path.Combine(root, "coalesced")));
            using (var manager = new CompanionProfileManager(gated))
            {
                manager.SetOwner("creator"); Wait(manager, () => manager.Ready);
                var preferences = new CompanionBehavior
                {
                    AutoTeleportEnabled = true, AutoTeleportBlockedEnabled = false, AutoTeleportBlockedSeconds = 1,
                    AutoTeleportDistanceEnabled = false, AutoTeleportDistanceTiles = 1
                };
                var profile = new CompanionProfile(Guid.NewGuid(), manager.OwnerId, "合并写", 1, 1, preferences, new byte[] { 200 });
                manager.Add(profile);
                Require(gated.Entered.Wait(5000), "worker reached the actual archive write");
                for (int n = 0; n < 100; n++) { profile = profile.Revise(new byte[] { (byte)(199 - n) }); manager.Update(profile); }
                profile = profile.Revise(new byte[] { 7 }, new CompanionBehavior(), reset: true); manager.Update(profile);
                gated.Allow.Set(); Wait(manager, () => manager.IsSaved(profile.Id));
                Require(gated.Writes == 2 && manager.Find(profile.Id).DataEpoch == 2 && manager.Find(profile.Id).NativeData[0] == 7, "one pending snapshot per character; older completion never overwrites reset data in memory");
            }
            using (var archive = new FileCompanionArchive(Path.Combine(root, "coalesced")))
            {
                var latest = archive.LoadShared().Profiles.Single();
                Require(latest.DataEpoch == 2 && latest.NativeData[0] == 7 && latest.Revision == 102, "ordered final commit survives reopening after reset");
                RequireAutoTeleportDefaults(latest.Behavior);
            }
        }
        private static void CorruptIsolation(string root)
        {
            string game = Path.Combine(root, "corruption"); Guid owner, bad = Guid.NewGuid(), good = Guid.NewGuid();
            using (var archive = new FileCompanionArchive(game))
            {
                owner = archive.LoadOwner("creator").OwnerId;
                archive.Save(new CompanionProfile(bad, owner, "损坏", 1, 1, new CompanionBehavior(), new byte[] { 1 }));
                archive.Save(new CompanionProfile(good, owner, "可用", 1, 1, new CompanionBehavior(), new byte[] { 2 }));
            }
            string path = Path.Combine(game, "JueMingRData", "companions", "characters", owner.ToString("N"), bad.ToString("N") + ".bin");
            File.WriteAllBytes(path, new byte[] { 255, 255 });
            using (var archive = new FileCompanionArchive(game))
            {
                var loaded = archive.LoadOwner("creator");
                Require(loaded.Profiles.Count == 1 && loaded.Profiles[0].Id == good && loaded.Error != null, "one corrupt character reports its error without disabling another");
                Require(File.ReadAllBytes(path).SequenceEqual(new byte[] { 255, 255 }), "corrupt source is not silently replaced by a starter character");
            }
        }
        private static void MenuMigration(string root)
        {
            const string local = "real-local-character-file", cloud = "real-cloud-character-file", other = "mapped-other-file";
            string game = Path.Combine(root, "menu-migration");
            Guid owner, good = Guid.NewGuid(), bad = Guid.NewGuid(), otherOwner;
            using (var archive = new FileCompanionArchive(game))
            {
                owner = archive.LoadOwner(local).OwnerId;
                otherOwner = archive.LoadOwner(other).OwnerId;
                archive.Save(Fixture(good, owner, "跨菜单迁移", 200));
                archive.Save(Fixture(bad, owner, "坏档", 1));
            }
            string corrupt = ProfileFile(game, owner, bad), cloudMapping = OwnerFile(game, cloud);
            File.WriteAllBytes(corrupt, new byte[] { 255, 255 });
            var archiveGate = new GatedArchive(new FileCompanionArchive(game));
            archiveGate.Allow.Set();
            using (var manager = new CompanionProfileManager(archiveGate))
            {
                manager.MigrateOwner(local, cloud);
                Wait(manager, () => File.Exists(cloudMapping));
                Require(!manager.Ready && archiveGate.Loads == 0 && File.ReadAllBytes(cloudMapping).SequenceEqual(owner.ToByteArray()) &&
                    !File.Exists(Path.Combine(ArchiveRoot(game), "shared-owner.bin")),
                    "a native menu move can add a legacy alias without publishing or allocating a shared roster");
                manager.MigrateOwner("unmapped-file", "untouched-target");
                manager.SetOwner(cloud);
                Wait(manager, () => manager.Ready);
                Require(!File.Exists(OwnerFile(game, "unmapped-file")) &&
                    !File.Exists(OwnerFile(game, "untouched-target")) && manager.Profiles.Single().Id == good &&
                    manager.Profiles[0].NativeData[0] == 200 && manager.LoadError.Contains(bad.ToString("N")),
                    "unmapped role moves do not create mappings; an actual roster read reports the corrupt member beside the healthy one");

                manager.MigrateOwner(local, other);
                var updated = manager.Find(good).Revise(new byte[] { 150 });
                manager.Update(updated);
                manager.SetOwner(local);
                Wait(manager, () => manager.IsSaved(good) && manager.Error.Contains("未覆盖人物关联"));
                Require(archiveGate.Loads == 1 && manager.Find(good).NativeData[0] == 150 &&
                    manager.LoadError.Contains(bad.ToString("N")) && File.ReadAllBytes(OwnerFile(game, other)).SequenceEqual(otherOwner.ToByteArray()),
                    "alias conflicts preserve the other mapping; alias completion cannot rescan or overwrite the current resource revision");
            }
            Require(File.ReadAllBytes(corrupt).SequenceEqual(new byte[] { 255, 255 }), "migration and healthy saves preserve the corrupt source bytes");
        }
        private static void RetryRead(string root)
        {
            const string key="retry-local-owner";
            string game=Path.Combine(root,"retry-read");
            string archiveRoot=Path.Combine(game,"JueMingRData","companions");
            Guid owner, healthy=Guid.NewGuid(), blocked=Guid.NewGuid();
            using(var archive=new FileCompanionArchive(game))
            {
                owner=archive.LoadOwner(key).OwnerId;
                archive.Save(new CompanionProfile(healthy,owner,"可用",1,1,new CompanionBehavior(),new byte[]{1}));
                archive.Save(new CompanionProfile(blocked,owner,"暂时占用",1,1,new CompanionBehavior(),new byte[]{2}));
            }
            string defaultFile=Path.Combine(archiveRoot,"shared-owner.bin"), memberFile=ProfileFile(game,owner,blocked);
            byte[] memberBytes=File.ReadAllBytes(memberFile);
            File.WriteAllBytes(memberFile,new byte[]{255});
            using(var manager=new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                using(var locked=new FileStream(defaultFile+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                {
                    manager.SetOwner(key);Wait(manager,()=>manager.Ready);
                    Require(!manager.Loading && !manager.CanCreate && manager.OwnerId==Guid.Empty && !File.Exists(defaultFile) &&
                        manager.Profiles.Single().Id==healthy && manager.LoadError.Contains(blocked.ToString("N")),
                        "busy default identity and bad content are distinct from empty success, and neither hides the healthy member");
                }
                var newer=manager.Find(healthy).Revise(new byte[]{9});manager.Update(newer);Wait(manager,()=>manager.IsSaved(healthy));
                // A failed semantic read had acquired the exact document lease.
                // Repairing its source must become visible to explicit retry.
                File.WriteAllBytes(memberFile,memberBytes);
                using(var locked=new FileStream(memberFile+".lock",FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    manager.RetryLoad();Wait(manager,()=>!manager.Loading);
                    Require(manager.OwnerId!=Guid.Empty && manager.OwnerId!=owner && !manager.CanCreate && manager.LoadError.Contains(blocked.ToString("N")) &&
                        manager.Profiles.Single().Id==healthy,"sharing failure after default first commit keeps the exact error and healthy roster");
                }
                // The previous partial read exposes RetryLoad. Replace its
                // leased healthy primary with a valid same-ID, same-length,
                // same-revision body so existence or metadata is no proof.
                string primary=ProfileFile(game,owner,healthy), outside=primary+".outside-retry";
                byte[] original=File.ReadAllBytes(primary), changed=(byte[])original.Clone();
                int digest=changed.Length-32;
                Require(changed[digest-1]==9,"one-byte fixture body ends immediately before its digest");
                changed[digest-1]=10;
                using(var sha=System.Security.Cryptography.SHA256.Create())
                    Buffer.BlockCopy(sha.ComputeHash(changed,0,digest),0,changed,digest,32);
                File.WriteAllBytes(outside,changed); File.Replace(outside,primary,null);
                manager.RetryLoad();Wait(manager,()=>!manager.Loading);
                Require(!manager.CanCreate && manager.LoadError?.Contains(healthy.ToString("N"))==true &&
                    manager.Profiles.Single().Id==blocked && manager.Find(healthy)==null && !manager.TryReserve(healthy,out _),
                    "retry quarantines the changed primary instead of publishing the stale cached body, without hiding the repaired member");
                using(var other=new FileCompanionArchive(game))
                {
                    var competing=other.LoadShared();
                    Require(competing.UnavailableProfileIds.Contains(healthy) && !competing.Profiles.Any(profile=>profile.Id==healthy) &&
                        File.ReadAllBytes(primary).SequenceEqual(changed), "quarantine retains the live document lease and does not alter the outside replacement");
                }
                File.WriteAllBytes(outside,original); File.Replace(outside,primary,null);
                manager.RetryLoad();Wait(manager,()=>manager.CanCreate);
                Require(manager.Profiles.Count==2 && manager.Find(blocked).NativeData[0]==2 &&
                    ReferenceEquals(manager.Find(healthy),newer) && manager.Find(healthy).NativeData[0]==9,
                    "restoring the actual accepted primary permits an explicit retry without adopting the replacement as a new baseline");
            }
        }
        private static void RetireOwner(string root)
        {
            var gated=new GatedArchive(new FileCompanionArchive(Path.Combine(root,"retire-owner")));
            using(var manager=new CompanionProfileManager(gated))
            {
                manager.SetOwner("first");Wait(manager,()=>manager.Ready);
                Guid owner=manager.OwnerId,id=Guid.NewGuid();
                manager.Add(new CompanionProfile(id,owner,"在途创建",1,1,new CompanionBehavior(),new byte[]{3}));
                Require(gated.Entered.Wait(5000),"worker obtained first creation before the player leaves");
                manager.SetPublicationAllowed(false);
                Require(!manager.Ready && manager.Profiles.Count==0 && manager.Find(id)==null,"leaving revokes publication even for a previously accepted creation");
                manager.SetOwner("second");
                Require(!manager.TryReserve(id,out _),"a different player cannot take a first creation before its save");
                gated.Allow.Set();Wait(manager,()=>manager.IsSaved(id));
                Require(manager.OwnerId==owner && manager.Profiles.Single().Id==id && manager.Find(id).OwnerId==owner && gated.Loads==1,
                    "only the actual committed creation publishes in the shared roster, without reopening it for the second player");
                Require(manager.TryReserve(id,out long generation),"the shared roster admits a saved profile");
                manager.SetPublicationAllowed(false);
                var before=manager.FindActivated(id,generation);
                var captured=before.Revise(new byte[]{4});
                manager.Update(captured,generation);
                Require(!manager.IsSaved(id) && !manager.TryRenewActivation(before,generation,out _),"renewal rejects a stale body snapshot");
                Require(manager.TryRenewActivation(captured,generation,out long renewed) && renewed!=generation,
                    "same-body renewal uses its exact pending capture without requiring a published player or opening a fresh body");
                manager.Release(id,generation);
                Require(!manager.OwnsActivation(id,generation) && manager.OwnsActivation(id,renewed),"the old generation cannot release its continuation");
                manager.SetOwner("first");
                Require(!manager.TryReserve(id,out _),"the next player cannot reserve before the old body has retired");
                Wait(manager,()=>manager.IsSaved(id));
                manager.Release(id,renewed);
                Require(manager.CanManage(owner,id) && manager.FindActivated(id,renewed)==null && manager.Find(id).NativeData[0]==4 && gated.Loads==1,
                    "the original activation settled its latest bytes and released only its identity to the shared roster");
            }
        }
        private static void SharedRoster(string root)
        {
            const string local = "legacy-local-a", alias = "legacy-cloud-a", second = "legacy-local-b", name = "重名旅伴";
            string game = Path.Combine(root, "shared-roster");
            Guid a, b, creationOwner, one = Guid.NewGuid(), two = Guid.NewGuid(), created = Guid.NewGuid();
            using (var files = new FileCompanionArchive(game))
            {
                a = files.LoadOwner(local).OwnerId;
                b = files.LoadOwner(second).OwnerId;
                files.LinkOwner(alias, a);
                files.Save(Fixture(one, a, name, 11));
                files.Save(Fixture(two, b, name, 22));
            }
            string firstPath = ProfileFile(game, a, one), secondPath = ProfileFile(game, b, two);
            byte[] original = File.ReadAllBytes(firstPath), other = File.ReadAllBytes(secondPath);
            var gate = new GatedArchive(new FileCompanionArchive(game));
            gate.Allow.Set();
            using (var manager = new CompanionProfileManager(gate))
            {
                manager.SetOwner(local); Wait(manager, () => manager.CanCreate);
                creationOwner = manager.OwnerId;
                Require(creationOwner != a && creationOwner != b && manager.Profiles.Count == 2 && manager.FindName(name) == null &&
                    manager.NameInUse(name) && manager.CanManage(a, one) && manager.CanManage(b, two) && !manager.CanManage(b, one),
                    "two real legacy archives share one roster, an alias is not a copy, and a name cannot authorize either target");
                Require(File.ReadAllBytes(firstPath).SequenceEqual(original) && File.ReadAllBytes(secondPath).SequenceEqual(other),
                    "initial publication leaves both legacy bodies untouched");
                RequireThrows<InvalidOperationException>(() => manager.Add(Fixture(Guid.NewGuid(), creationOwner, name, 33)),
                    "ambiguous names still prevent a first commit with that name");
                Require(manager.TryReserve(one, out long activation), "the first player can reserve one exact legacy profile");
                var captured = manager.FindActivated(one, activation).Revise(new byte[] { 31, 32, 33 },
                    new CompanionBehavior { GrowthEnabled = false }, craftResultUnconfirmed: true);
                manager.SetPublicationAllowed(false);
                manager.Update(captured, activation);
                manager.SetOwner(second);
                Require(ReferenceEquals(manager.Find(one), captured) && !manager.TryReserve(one, out _) && manager.Find(two).NativeData[0] == 22,
                    "another player sees the same resource snapshot but cannot join before the original lease closes");
                Wait(manager, () => manager.IsSaved(one));
                manager.Release(one, activation);
                manager.Add(Fixture(created, creationOwner, "新旅伴", 44));
                Wait(manager, () => manager.IsSaved(created));
                for (int n = 0; n < 16; n++)
                {
                    manager.SetPublicationAllowed(false); manager.SetOwner(n % 2 == 0 ? local : alias);
                    manager.RetryLoad();
                }
            }
            Require(gate.Loads == 1 && gate.Writes == 2, "switching or polling a healthy roster does not schedule disk discovery or duplicate captures");
            using (var reopened = new FileCompanionArchive(game))
            {
                var saved = reopened.LoadShared();
                var first = saved.Profiles.Single(profile => profile.Id == one);
                Require(saved.Error == null && saved.OwnerId == creationOwner && saved.Profiles.Count == 3 && first.OwnerId == a && first.Revision == 2 &&
                    first.NativeData.SequenceEqual(new byte[] { 31, 32, 33 }) && first.CraftResultUnconfirmed && !first.Behavior.GrowthEnabled &&
                    saved.Profiles.Single(profile => profile.Id == created).OwnerId == creationOwner,
                    "restart returns one latest legacy body with its evidence and the single new installation-scoped archive");
            }
            Require(File.ReadAllBytes(firstPath + ".bak").SequenceEqual(original) && File.ReadAllBytes(secondPath).SequenceEqual(other) &&
                File.ReadAllBytes(OwnerFile(game, local)).SequenceEqual(a.ToByteArray()) && File.ReadAllBytes(OwnerFile(game, alias)).SequenceEqual(a.ToByteArray()) &&
                File.ReadAllBytes(OwnerFile(game, second)).SequenceEqual(b.ToByteArray()),
                "only the changed file rotates its backup and no legacy owner association is remapped");
        }

        private static void CreationLease(string root)
        {
            string game = Path.Combine(root, "shared-creation-lease");
            var gate = new GatedArchive(new FileCompanionArchive(game));
            Guid owner, id = Guid.NewGuid();
            using (var second = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                using (var first = new CompanionProfileManager(gate))
                {
                    first.SetPublicationAllowed(true); Wait(first, () => first.CanCreate);
                    owner = first.OwnerId;
                    first.Add(Fixture(id, owner, "并发取名", 61));
                    try
                    {
                        Require(gate.Entered.Wait(5000), "first worker pauses before its actual Create");
                        // A separate archive instance uses the same real .lock
                        // file, not a process dictionary or a mocked Busy result.
                        second.SetPublicationAllowed(true); Wait(second, () => second.Ready);
                        Require(!second.CanCreate && second.LoadError != null && second.Profiles.Count == 0,
                            "while the first name is reserved but not committed, a second writer does not acquire stale creation authority");
                        RequireThrows<InvalidOperationException>(() => second.Add(Fixture(Guid.NewGuid(), owner, "并发取名", 62)),
                            "the second worker cannot admit a duplicate draft from its empty snapshot");
                    }
                    finally { gate.Allow.Set(); }
                    Wait(first, () => first.IsSaved(id));
                }
                second.SetPublicationAllowed(false); second.SetPublicationAllowed(true);
                Require(!second.CanCreate, "releasing the first writer does not silently authorize stale publication");
                second.RetryLoad(); Wait(second, () => second.CanCreate);
                Require(second.OwnerId == owner && second.Profiles.Single().Id == id && second.Find(id).NativeData[0] == 61,
                    "explicit fresh read under the lease learns the sole first commit and the same persistent default ID");
                RequireThrows<InvalidOperationException>(() => second.Add(Fixture(Guid.NewGuid(), owner, "并发取名", 62)),
                    "the full newly read roster still rejects the now-committed duplicate");
            }
        }

        private static void DefaultOwnerRecovery(string root)
        {
            string game = Path.Combine(root, "shared-owner-recovery"), document = Path.Combine(ArchiveRoot(game), "shared-owner.bin");
            Guid owner, healthy = Guid.NewGuid();
            using (var files = new FileCompanionArchive(game))
            {
                owner = files.LoadOwner("recovery-local-file").OwnerId;
                files.Save(Fixture(healthy, owner, "原有队友", 40));
            }
            byte[] interrupted = Guid.NewGuid().ToByteArray();
            File.WriteAllBytes(document + ".tmp", interrupted);
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.Ready);
                Require(!manager.CanCreate && manager.LoadError.Contains("missing-document-with-recovery-material") &&
                    manager.CanManage(owner, healthy) && !File.Exists(document) && File.ReadAllBytes(document + ".tmp").SequenceEqual(interrupted),
                    "an interrupted default first commit preserves the candidate and only blocks new creation");
                File.Move(document + ".tmp", document + ".preserved-fixture");
                manager.RetryLoad(); Wait(manager, () => manager.CanCreate);
                Require(manager.OwnerId != owner && File.ReadAllBytes(document).SequenceEqual(manager.OwnerId.ToByteArray()) && manager.CanManage(owner, healthy),
                    "only explicit retry after removing the interrupted material confirms a default without changing the legacy profile's owner");
            }
        }

        private static void CollisionIsolation(string root)
        {
            string game = Path.Combine(root, "shared-collision");
            Guid a, b, duplicate = Guid.NewGuid(), healthy = Guid.NewGuid(), wrongContents = Guid.NewGuid();
            using (var files = new FileCompanionArchive(game))
            {
                a = files.LoadOwner("collision-local-a").OwnerId;
                b = files.LoadOwner("collision-local-b").OwnerId;
                files.Save(Fixture(duplicate, a, "档案甲", 71));
                files.Save(Fixture(duplicate, b, "档案乙", 72));
                files.Save(Fixture(healthy, a, "正常档案", 73));
            }
            string one = ProfileFile(game, a, duplicate), two = ProfileFile(game, b, duplicate), mismatch = ProfileFile(game, a, wrongContents);
            byte[] originalA = File.ReadAllBytes(one), originalB = File.ReadAllBytes(two);
            File.Copy(ProfileFile(game, a, healthy), mismatch); // Valid digest, wrong ProfileId for this path.
            var copied = File.ReadAllBytes(mismatch);
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.Ready);
                Require(!manager.CanCreate && manager.LoadError.Contains(duplicate.ToString("N")) && manager.LoadError.Contains(wrongContents.ToString("N")) &&
                    manager.Profiles.Single().Id == healthy && manager.Find(duplicate) == null && manager.Deletions.Count == 0 &&
                    !manager.TryReserve(duplicate, out _) && !manager.RequestDeletion(a, duplicate) && !manager.RequestDeletion(b, duplicate),
                    "both physical claims and the misfiled payload are quarantined before the healthy member is published");
                manager.Update(manager.Find(healthy).Revise(new byte[] { 74 }));
                Wait(manager, () => manager.IsSaved(healthy));
            }
            Require(File.ReadAllBytes(one).SequenceEqual(originalA) && File.ReadAllBytes(two).SequenceEqual(originalB) && File.ReadAllBytes(mismatch).SequenceEqual(copied),
                "neither conflict nor invalid identity was migrated, deleted, or overwritten");
        }

        private static void ReparseIsolation(string root)
        {
            string outside = Path.Combine(root, "archive-junction-target"), linkedGame = Path.Combine(root, "linked-game-parent");
            Directory.CreateDirectory(outside);
            Junction(linkedGame, outside);
            try
            {
                using (var archive = new FileCompanionArchive(Path.Combine(linkedGame, "game")))
                    RequireThrows<IOException>(() => archive.LoadShared(), "a junction above the game directory is not traversed");
                Require(Directory.GetFileSystemEntries(outside).Length == 0, "the rejected ancestor did not create a data root or stable lock in its target");
            }
            finally { Directory.Delete(linkedGame); }

            string game = Path.Combine(root, "reparse-members");
            Guid diverted, regular, externalId = Guid.NewGuid(), auxiliary = Guid.NewGuid(), healthy = Guid.NewGuid();
            using (var archive = new FileCompanionArchive(game))
            {
                diverted = archive.LoadOwner("redirected-owner").OwnerId;
                regular = archive.LoadOwner("regular-owner").OwnerId;
                archive.Save(Fixture(externalId, diverted, "外部队友", 81));
                archive.Save(Fixture(auxiliary, regular, "链接副件", 82));
                archive.Save(Fixture(healthy, regular, "普通队友", 83));
            }
            string externalMember = ProfileFile(game, diverted, externalId), ownerJunction = Path.GetDirectoryName(externalMember);
            string target = Path.Combine(outside, "other-owner"), sidecar = ProfileFile(game, regular, auxiliary) + ".bak";
            Directory.Move(ownerJunction, target);
            File.Delete(Path.Combine(target, Path.GetFileName(externalMember) + ".lock"));
            Junction(ownerJunction, target);
            try
            {
                Junction(sidecar, outside);
                try
                {
                    using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
                    {
                        manager.SetPublicationAllowed(true); Wait(manager, () => manager.Ready);
                        Require(manager.Profiles.Single().Id == healthy && manager.LoadError.Contains(diverted.ToString("N")) &&
                            manager.LoadError.Contains(auxiliary.ToString("N")) && !manager.RequestDeletion(regular, auxiliary),
                            "a valid-looking redirected owner and a reparse recovery path are rejected without hiding the regular body");
                    }
                    Require(Directory.GetFileSystemEntries(target).Length == 1 && Directory.GetFileSystemEntries(outside).Length == 1,
                        "neither junction target received a write, lock, or recovery file");
                }
                finally { Directory.Delete(sidecar); }
            }
            finally { Directory.Delete(ownerJunction); }
        }

        private static void Junction(string path, string target)
        {
            Require((path + target).IndexOfAny(new[] { '%', '"' }) < 0, "fixture paths must be safe literal cmd arguments");
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /v:off /c mklink /J \"" + path + "\" \"" + target + "\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var process = Process.Start(info))
            {
                process.WaitForExit();
                Require(process.ExitCode == 0 && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0, "create an actual isolated NTFS junction");
            }
        }

        private static void BackupIdentityProtection(string root)
        {
            string game = Path.Combine(root, "backup-identity");
            Guid owner, id = Guid.NewGuid(), healthy = Guid.NewGuid();
            using (var seed = new FileCompanionArchive(game))
            {
                owner = seed.LoadOwner("backup-key").OwnerId;
                seed.Save(Fixture(id, owner, "待保存", 51));
                seed.Save(Fixture(healthy, owner, "可保存", 52));
            }
            string path = ProfileFile(game, owner, id), backup = path + ".bak";
            byte[] original = File.ReadAllBytes(path), foreign = File.ReadAllBytes(ProfileFile(game, owner, healthy));
            File.WriteAllBytes(backup, foreign); // A real supported format and digest, but the wrong profile.
            using (var manager = new CompanionProfileManager(new FileCompanionArchive(game)))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.Ready);
                manager.Update(manager.Find(id).Revise(new byte[] { 53 }));
                Wait(manager, () => manager.SaveFailed(id));
                Require(File.ReadAllBytes(path).SequenceEqual(original) && File.ReadAllBytes(backup).SequenceEqual(foreign) && !File.Exists(path + ".tmp"),
                    "first write must verify the existing backup's physical identity before rotating it");
                manager.Update(manager.Find(healthy).Revise(new byte[] { 54 }));
                Wait(manager, () => manager.IsSaved(healthy));
                File.WriteAllBytes(backup, original);
                manager.RetrySave(id); Wait(manager, () => manager.IsSaved(id));
                byte[] confirmed = File.ReadAllBytes(path);
                Require(!confirmed.SequenceEqual(original) && File.ReadAllBytes(backup).SequenceEqual(original),
                    "repair permits the same in-memory capture to commit against the unchanged primary baseline");
                File.WriteAllBytes(backup, foreign);
                manager.Update(manager.Find(id).Revise(new byte[] { 55 }));
                Wait(manager, () => manager.SaveFailed(id));
                Require(manager.SaveError(id).Contains("external-backup-change") && File.ReadAllBytes(path).SequenceEqual(confirmed) && File.ReadAllBytes(backup).SequenceEqual(foreign),
                    "subsequent saves check the previously confirmed backup identity without accepting replacement recovery material");
            }
        }

#if DEBUG
        private static void RetryBeforeCommit(string root)
        {
            string game = Path.Combine(root, "retry-precommit");
            Guid owner, id = Guid.NewGuid();
            using (var seed = new FileCompanionArchive(game))
            {
                owner = seed.LoadOwner("retry-precommit-key").OwnerId;
                seed.Save(Fixture(id, owner, "重试原档", 91));
            }
            string path = ProfileFile(game, owner, id);
            byte[] previous = File.ReadAllBytes(path);
            var archive = new FileCompanionArchive(game);
            using (var manager = new CompanionProfileManager(archive))
            {
                manager.SetPublicationAllowed(true); Wait(manager, () => manager.Ready);
                const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
                var documents = (System.Collections.IDictionary)typeof(FileCompanionArchive).GetField("documents", fields).GetValue(archive);
                var document = documents[path];
                var storage = document.GetType().GetField("Storage", fields).GetValue(document);
                var fault = storage.GetType().GetProperty("DebugCandidateWriteFailure", fields);
                fault.SetValue(storage, true, null);
                manager.Update(manager.Find(id).Revise(new byte[] { 92 }));
                Wait(manager, () => manager.SaveFailed(id));
                Require(File.ReadAllBytes(path).SequenceEqual(previous) && !File.Exists(path + ".tmp") && !File.Exists(path + ".bak"),
                    "a real failure while writing this worker's candidate leaves the original and safely retires only its temporary");
                using (var second = new FileCompanionArchive(game))
                    Require(second.LoadShared().Profiles.Count == 0, "the original lease remains held even across a known precommit failure");
                fault.SetValue(storage, false, null);
                manager.RetrySave(id); Wait(manager, () => manager.IsSaved(id));
                Require(!manager.SaveFailed(id) && File.ReadAllBytes(path + ".bak").SequenceEqual(previous),
                    "an explicit retry against the same accepted baseline can commit once without reopening the document");
            }
        }
#endif

        private static CompanionProfile Fixture(Guid id, Guid owner, string name, byte marker) =>
            new CompanionProfile(id, owner, name, 1, 1, new CompanionBehavior(), new[] { marker });
        private static string ArchiveRoot(string game) => Path.Combine(game, "JueMingRData", "companions");
        private static string ProfileFile(string game, Guid owner, Guid id) => Path.Combine(ArchiveRoot(game), "characters", owner.ToString("N"), id.ToString("N") + ".bin");
        private static string OwnerFile(string game, string key)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return Path.Combine(ArchiveRoot(game), "owners", BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key))).Replace("-", "").ToLowerInvariant() + ".bin");
        }
        private static void RequireThrows<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException(message);
        }
        private static void Wait(CompanionProfileManager manager, Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline) { manager.Pump(); if (ready()) return; Thread.Sleep(1); }
            throw new InvalidOperationException("Companion worker did not reach the expected observable state: " + manager.Error);
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private sealed class FailOnceArchive : ICompanionArchive
        {
            private readonly ICompanionArchive inner; private bool failed;
            internal FailOnceArchive(ICompanionArchive inner) { this.inner = inner; }
            public bool PathLineUnconfirmed(Guid id) => inner.PathLineUnconfirmed(id);
            public CompanionOwnerArchive LoadShared() => inner.LoadShared();
            public void LinkExistingOwner(string oldKey, string newKey) => inner.LinkExistingOwner(oldKey, newKey);
            public void DeleteFiles(CompanionDeletion deletion, long revision) => inner.DeleteFiles(deletion, revision);
            public void FinishDeletion(CompanionDeletion deletion) => inner.FinishDeletion(deletion);
            public void Create(CompanionProfile profile) { if (!failed) { failed = true; throw new IOException("isolated first save failure"); } inner.Create(profile); }
            public void SaveExisting(CompanionProfile profile) => inner.SaveExisting(profile);
            public CompanionRenameResult Rename(CompanionProfile expected, CompanionProfile candidate) => inner.Rename(expected, candidate);
            public void Dispose() => inner.Dispose();
        }
        private sealed class GatedArchive : ICompanionArchive
        {
            private readonly ICompanionArchive inner;
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim(), Allow = new ManualResetEventSlim();
            internal int Writes, Loads;
            internal GatedArchive(ICompanionArchive inner) { this.inner = inner; }
            public bool PathLineUnconfirmed(Guid id) => inner.PathLineUnconfirmed(id);
            public CompanionOwnerArchive LoadShared() { Interlocked.Increment(ref Loads); return inner.LoadShared(); }
            public void LinkExistingOwner(string oldKey, string newKey) => inner.LinkExistingOwner(oldKey, newKey);
            public void DeleteFiles(CompanionDeletion deletion, long revision) => inner.DeleteFiles(deletion, revision);
            public void FinishDeletion(CompanionDeletion deletion) => inner.FinishDeletion(deletion);
            public void Create(CompanionProfile profile) { BeforeWrite(); inner.Create(profile); }
            public void SaveExisting(CompanionProfile profile) { BeforeWrite(); inner.SaveExisting(profile); }
            public CompanionRenameResult Rename(CompanionProfile expected, CompanionProfile candidate)
            { BeforeWrite(); return inner.Rename(expected, candidate); }
            private void BeforeWrite()
            { if (Interlocked.Increment(ref Writes) == 1) { Entered.Set(); if (!Allow.Wait(5000)) throw new IOException("isolated write gate timed out"); } }
            public void Dispose() { Allow.Set(); inner.Dispose(); Entered.Dispose(); Allow.Dispose(); }
        }
    }
}
