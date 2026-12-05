using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using JueMingR.Platform.Settings;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionChatClearChecks
    {
        internal static void Run(object context)
        {
            Terraria.GameContent.Creative.CreativePowerManager.Initialize();
            var host = Get(context, "Companions");
            string root = Path.Combine(Terraria.Program.SavePath, "composition");
            using (var store = new LlmFileStore(root))
            {
                var transport = new NativeCompanionChatChecks.Transport();
                var connections = new JueMingR.Features.Llm.LlmConnections(Array.Empty<LlmPreset>(), store, transport);
                Action restore = NativeCompanionChatChecks.AttachForFixture(host, connections, transport, store);
                try { CheckClear(context, host, root, store); }
                finally { restore(); }
            }
        }

        private static void CheckClear(object context, object host, string root, LlmFileStore store)
        {
            var profiles = Get(host, "profiles");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });

            CompanionProfile Create(string name)
            {
                Require((bool)Call(host, "Create", name), "chat fixture created a real saved companion: " + GetOptional(host, "Feedback"));
                var id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(profiles, "IsSaved", id); });
                return ((IEnumerable<CompanionProfile>)Get(host, "Profiles")).Single(item => item.Id == id);
            }
            object View(CompanionProfile profile) => Call(host, "GetChat", profile.OwnerId, profile.Id);
            object Session(CompanionProfile profile) => ((IDictionary)Get(host, "chats"))[(profile.OwnerId, profile.Id)];
            string PathFor(CompanionProfile profile) => Path.Combine(root, "JueMingRData", "Llm", "history",
                profile.OwnerId.ToString("N"), profile.Id.ToString("N") + ".json");
            Task WriteOf(CompanionProfile profile) => (Task)GetOptional(Get(Session(profile), "Writer"), "Work");
            Task ClearOf(CompanionProfile profile)
            {
                object lease = Get(Session(profile), "Clearing");
                return lease as Task ?? (Task)Get(lease, "Work");
            }
            void Load(CompanionProfile profile)
            {
                View(profile);
                Finish((Task)Get(Session(profile), "Loading"));
                Call(host, "PumpChat");
            }
            void Notice(CompanionProfile profile, string text) => Call(host, "NotifyTaskFishing", profile.OwnerId, profile.Id, text);
            void Clear(CompanionProfile profile) => Require((bool)Call(host, "ClearChat", profile.OwnerId, profile.Id),
                "clear admitted by the real chat owner");

            var first = Create("清空竞态甲");
            var other = Create("清空竞态乙");
            const string oldText = "old-history-clear-sentinel";
            const string oldBackup = "old-backup-clear-sentinel";
            const string oldQueued = "old-pending-activity-sentinel";
            const string fresh = "post-clear-accepted-activity";
            const string otherText = "other-profile-history";
            const string otherNotice = "other-profile-activity";
            const int oldTokens = 987654321;
            var now = DateTimeOffset.UtcNow;
            var connection = new LlmConnectionUsage(Guid.NewGuid(), "fixture", "fixture-model",
                new LlmUsageTotals(requests: 1, input: oldTokens, output: 1, total: oldTokens + 1));
            var usage = new LlmChatUsage(now, connection, new[] { connection });
            LlmHistoryEntry Entry(string text) => new LlmHistoryEntry(Guid.NewGuid(), "user", text, now);
            Finish(store.SaveChatArchiveAsync(first.OwnerId, first.Id, new LlmChatArchive(new[] { Entry(oldBackup) }, usage)));
            Finish(store.SaveChatArchiveAsync(first.OwnerId, first.Id, new LlmChatArchive(new[] { Entry(oldText) }, usage)));
            Finish(store.SaveHistoryAsync(other.OwnerId, other.Id, new[] { Entry(otherText) }));
            Load(first);
            Load(other);
            string path = PathFor(first);
            byte[] before = File.ReadAllBytes(path);
            byte[] backupBefore = File.ReadAllBytes(path + ".bak");
            Require(((LlmChatUsage)Get(View(first), "Usage")).Total.Input == oldTokens,
                "the real chat view began with persisted old usage");

            // An actual temporary writer lock blocks clear before either file
            // can be changed. Retrying must not require replacing the store.
            using (new FileStream(path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Clear(first);
                var failed = ClearOf(first);
                Wait(failed);
                Require(failed.IsFaulted, "the held file lease actually prevented the clear");
                Call(host, "PumpChat");
                var firstReadBack = (Task)Get(Session(first), "Loading");
                Wait(firstReadBack);
                Require(firstReadBack.IsFaulted, "the temporary lease also outlasts the immediate failure reread");
                Call(host, "PumpChat");
                Require(((string)Get(View(first), "Status")).Contains("未能清空") &&
                    ((IEnumerable<LlmHistoryEntry>)Get(View(first), "Entries")).Single().Text == oldText &&
                    before.SequenceEqual(File.ReadAllBytes(path)) && backupBefore.SequenceEqual(File.ReadAllBytes(path + ".bak")),
                    "failed clear does not claim success or replace either old file");
            }
            Notice(first, "normal-save-after-unlocking");
            Finish((Task)Get(Session(first), "Loading"));
            Call(host, "PumpChat");
            Finish(WriteOf(first));
            Require(File.ReadAllText(path).Contains("normal-save-after-unlocking"),
                "new activity can save after a safe identity reread without requiring another clear");

            Notice(first, oldQueued);
            var io = new Harmony("JueMingR.Tests.ChatClearBackup");
            var document = typeof(LlmFileStore).Assembly.GetType("JueMingR.Infrastructure.Storage.AtomicFileDocument", true);
            io.Patch(AccessTools.Method(document, "WriteWithVerifiedBackup"), prefix:
                new HarmonyMethod(AccessTools.Method(typeof(NativeCompanionChatClearChecks), nameof(FailBackupCommit))));
            try
            {
                blockedBackup = path;
                Clear(first);
                var partial = ClearOf(first);
                Wait(partial);
                Require(partial.IsFaulted && !File.ReadAllText(path).Contains(oldText) && File.ReadAllText(path + ".bak").Contains(oldText),
                    "a proven pre-commit failure of the backup leaves the first real replacement intact, but cannot report success");
                Call(host, "PumpChat");
                Wait((Task)Get(Session(first), "Loading"));
                Call(host, "PumpChat");
                Require(((string)Get(View(first), "Status")).Contains("未能清空"),
                    "an incomplete backup clear cannot re-open the previous visible snapshot for writes");
            }
            finally { blockedBackup = null; io.UnpatchAll(io.Id); }

            Clear(first);
            // Await the actual store, not the game-thread publication. A
            // notice entering here used to start a later write of old entries.
            Finish(ClearOf(first));
            Notice(first, fresh);
            Notice(other, otherNotice);
            Finish(WriteOf(first));
            Finish(WriteOf(other));
            string cleared = File.ReadAllText(path), clearedBackup = File.ReadAllText(path + ".bak");
            Require(new[] { oldText, oldBackup, oldQueued, oldTokens.ToString() }.All(marker =>
                !cleared.Contains(marker) && !clearedBackup.Contains(marker)),
                "both files exclude the old transcript and usage before acknowledgement or any new snapshot can rotate the backup");
            Call(host, "PumpChat");
            var view = View(first);
            Require(((string)Get(view, "Status")).Contains("已清空") &&
                ((IEnumerable<LlmHistoryEntry>)Get(view, "Entries")).Single().Text == fresh &&
                ((LlmChatUsage)Get(view, "Usage")).Total.Requests == 0,
                "success publishes a blank accounting generation plus only the new activity");
            Finish(WriteOf(first));
            const string later = "ordinary-following-activity";
            Notice(first, later);
            Finish(WriteOf(first));

            using (var reopened = new LlmFileStore(root))
            {
                var saved = reopened.LoadChatArchiveAsync(first.OwnerId, first.Id).GetAwaiter().GetResult();
                var unaffected = reopened.LoadChatArchiveAsync(other.OwnerId, other.Id).GetAwaiter().GetResult();
                string backup = File.ReadAllText(path + ".bak");
                Require(saved.Entries.Select(entry => entry.Text).SequenceEqual(new[] { fresh, later }) &&
                    saved.Usage.TrackingStartedAt == null && saved.Usage.Total.Requests == 0 && !saved.Usage.PriorUsageUnknown &&
                    new[] { oldText, oldBackup, oldQueued, oldTokens.ToString() }.All(text => !backup.Contains(text)),
                    "independent reader and actual recovery copy retain neither old messages nor old usage");
                Require(unaffected.Entries.Select(entry => entry.Text).SequenceEqual(new[] { otherText, otherNotice }),
                    "another physical profile writes normally throughout the clear");
            }
            string otherPath = PathFor(other);
            byte[] originalOther = File.ReadAllBytes(otherPath);
            const string foreignBackup = "isolated external backup replacement";
            File.WriteAllText(otherPath + ".bak", foreignBackup);
            Clear(other);
            var conflict = ClearOf(other);
            Wait(conflict);
            Require(conflict.IsFaulted && originalOther.SequenceEqual(File.ReadAllBytes(otherPath)) &&
                File.ReadAllText(otherPath + ".bak") == foreignBackup,
                "a backup-only external replacement cannot be overwritten by the initial clear commit");
            Call(host, "PumpChat");
            Wait((Task)Get(Session(other), "Loading"));
            Call(host, "PumpChat");
            Console.WriteLine("PASS real chat history clear: storage lock/retry, same-store late activity, backup, usage and independent profile.");
        }

        private static string blockedBackup;
        private static bool FailBackupCommit(object __instance, string expectedIdentity, byte[] contents, ref PreferenceWriteResult __result)
        {
            if (blockedBackup == null || (string)Get(__instance, "path") != blockedBackup) return true;
            // The second replacement alone starts with the verified empty
            // primary and replaces it with exactly the same empty bytes.
            using (var sha = System.Security.Cryptography.SHA256.Create())
                if (expectedIdentity != Convert.ToBase64String(sha.ComputeHash(contents))) return true;
            __result = new PreferenceWriteResult(PreferenceWriteStatus.IoFailure, null, "isolated failure before backup replacement");
            return false;
        }

        private static void Wait(Task work) =>
            Require(Task.WaitAny(new[] { work }, 5000) == 0, "accepted file work completes without a timing-dependent game update");

        private static void Finish(Task work)
        {
            if (work == null) return;
            Wait(work);
            work.GetAwaiter().GetResult();
        }
    }
}
