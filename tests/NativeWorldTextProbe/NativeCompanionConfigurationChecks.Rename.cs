using System;
using System.IO;
using HarmonyLib;
using JueMingR.Features.Companions;
using JueMingR.Platform.Companions;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionConfigurationChecks
    {
        private const string TeleportSettings = "config-AutoTeleportEnabled/配置/";
        private const string RejectedName = "测试写前失败";
        private const string Rejection = "改名写入失败，请重试。";
        private const string UnknownName = "测试结果未确认";

        // The caller holds the real archive queue while this same window
        // retires the submitting editor, switches profiles and opens again.
        private static void CheckPendingRenameNavigation(object context, object window, object host, Guid id, Guid neighbor,
            Action<string> click, Action rest)
        {
            void Blocked()
            {
                click("configuration-general/");
                Require(!(bool)Get(Control(window, "config-Attack/关闭/"), "Enabled"), "rename still blocks general settings");
                click("configuration-action/");
                click(TeleportSettings); rest();
                Require((bool)Call(host, "Renaming", id) && !(bool)Get(Control(window, TeleportSettings), "Enabled") &&
                    !(bool)Get(Control(window, "config-Follow/关闭/"), "Enabled") &&
                    !(bool)Get(Get(window, "autoTeleportPopup"), "Visible") && GetOptional(window, "Editor") == null,
                    "a detached rename bars settings and text input on the same profile");
            }
            click("configuration-general/"); Blocked();
            click("profile:" + neighbor + "/");
            Require((bool)Get(Control(window, TeleportSettings), "Enabled"), "a neighbor remains configurable");
            click("profile:" + id + "/"); Blocked();
            click("inventory/");
            Require(!(bool)Get(Control(window, "team:1/"), "Enabled") && !(bool)Get(Control(window, "actor-state/"), "Enabled"),
                "offline team writes and joining are unavailable during the same command");
            click("configuration-general/");
            Call(window, "CancelForFocusLoss");
            var shell = Get(context, "Shell");
            Call(shell, "OpenCompanions", Get(Get(Get(shell, "State"), "Layout"), "Viewport")); rest();
            Blocked();
            click("configuration-fishing/"); rest();
        }

        // Inject only the archive interface outcomes. The queue, session,
        // publication, receipt consumption and physical input are real.
        private static bool RenameOutcome(CompanionProfile candidate, ref CompanionRenameResult __result)
        {
            if (candidate.Name == RejectedName) throw new IOException(Rejection);
            if (candidate.Name != UnknownName) return true;
            __result = CompanionRenameResult.Unconfirmed;
            return false;
        }

        private static void WithRenameOutcomes(object manager, Action run)
        {
            var patch = new Harmony("JueMingR.Tests.CompanionRenameOutcome");
            var archive = Get(manager, "archive");
            patch.Patch(AccessTools.Method(archive.GetType(), "Rename"),
                prefix: new HarmonyMethod(typeof(NativeCompanionConfigurationChecks), nameof(RenameOutcome)));
            try { run(); }
            finally { patch.UnpatchAll(patch.Id); }
        }

        private static void CheckRenameRejection(object window, object host, Guid id, Guid neighbor, Action<string> click, Action rest)
        {
            var manager = Get(Get(host, "profiles"), "manager");
            var original = Profile(host, id);
            WithRenameOutcomes(manager, () =>
            {
                click("rename/");
                Queue(RejectedName); rest();
                var draft = Get(window, "Editor");
                click("rename-confirm/");
                NativeQuickItemChecks.Until(() => { rest(); return GetOptional(window, "Editor") != null; });
                Require(ReferenceEquals(Get(window, "Editor"), draft) && (string)Get(draft, "Text") == RejectedName &&
                    (bool)Get(window, "OwnsTextToken") && (string)Get(window, "notice") == Rejection,
                    "a retryable rejection restores only the active draft");
                lock (Get(manager, "gate"))
                {
                    click("rename-confirm/");
                    click("profile:" + neighbor + "/");
                }
                NativeQuickItemChecks.Until(() => { rest(); return !(bool)Call(host, "Renaming", id); });
                rest();
                Require((Guid)Get(window, "selected") == neighbor && (string)GetOptional(window, "notice") != Rejection &&
                    GetOptional(window, "Editor") == null, "a late rejection does not surface on the neighbor");
                click("profile:" + id + "/"); rest();
                Require((string)Get(window, "notice") == Rejection && GetOptional(window, "Editor") == null &&
                    !(bool)Get(window, "OwnsTextToken") && ReferenceEquals(original, Profile(host, id)) &&
                    (bool)Get(Control(window, "config-Attack/关闭/"), "Enabled"), "the original character receives its failure without a focus grab");
                click("profile:" + neighbor + "/"); click("profile:" + id + "/"); rest();
                Require((string)GetOptional(window, "notice") != Rejection, "a detached failure is shown once");
            });
            Console.WriteLine("PASS pending rename across pages, profiles and reopening, active retry and detached rejection.");
        }

        private static void CheckUnconfirmedRename(object window, object host, Action<string> click, Action rest)
        {
            // Run after deletion checks. An uncertain command intentionally
            // keeps this isolated character locked for the rest of the session.
            var manager = (CompanionProfileManager)Get(Get(host, "profiles"), "manager");
            Require((bool)Call(host, "Create", "待核对队友"), "create an isolated character after the previous roster empties");
            var id = (Guid)Get(host, "LastCreatedId");
            NativeQuickItemChecks.Until(() => { rest(); return manager.IsSaved(id); });
            rest();
            if ((int)Get(window, "page") != 1) click("configuration-general/");
            WithRenameOutcomes(manager, () =>
            {
                var command = (CompanionRename)Call(host, "Rename", manager.Find(id), Get(host, "CreationSessionToken"), UnknownName);
                NativeQuickItemChecks.Until(() => { rest(); return command.Completed; });
                rest();
                click("configuration-fishing/"); click("configuration-action/"); click(TeleportSettings);
                Require(command.Error != null && manager.RenameLock(id) == command.Error && manager.Find(id).Name == "待核对队友" &&
                    manager.NameInUse(UnknownName) && !(bool)Get(Control(window, TeleportSettings), "Enabled") &&
                    !(bool)Get(Get(window, "autoTeleportPopup"), "Visible") && !(bool)Call(host, "CanUseFishingPreferences", id) &&
                    !manager.RequestDeletion(manager.Find(id).OwnerId, id), "an unconfirmed result retains both names and the cross-page lock");
            });
            Console.WriteLine("PASS unconfirmed rename remains protected across page changes.");
        }
    }
}
