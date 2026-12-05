using System;
using System.IO;
using HarmonyLib;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;
using QuitCase = NativeWorldTextProbe.NativeCompanionCraftWireChecks.QuitCase;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionCraftQuitChecks
    {
        private static Action afterSeal;

        internal static int Run(string output)
        {
            string candidate = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_CRAFT_QUIT_COMPARISON");
            if (candidate != null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                throw new InvalidOperationException("An explicit craft exit comparison cannot qualify the formal scope.");
            Directory.CreateDirectory(output);
            Terraria.Program.SavePath = Path.Combine(Program.Repository, ".local", "jcq", Guid.NewGuid().ToString("N").Substring(0, 16));
            Directory.CreateDirectory(Terraria.Program.SavePath);
            Console.WriteLine("COMPANION-CRAFT-QUIT isolated-save-root=" + Terraria.Program.SavePath);
            NativeTestAudio.Install(typeof(Main).Assembly);
            NativeQuickItemChecks.Run(Exercise, processing: true, shortFeedback: true, candidateAssembly: candidate);
            return 0;
        }

        private static void Exercise(object context)
        {
            NativeJourneyChecks.Prepare(context);
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            Main.leftWorld = Main.topWorld = 0;
            Main.worldSurface = 60;
            Main.rockLayer = 90;
            Main.spawnTileX = 60;
            Main.spawnTileY = 58;
            for (int x = 2; x < 118; x++)
            {
                Main.tile[x, 60].active(true);
                Main.tile[x, 60].type = TileID.Stone;
            }
            for (int i = 0; i < Main.maxRain; i++) if (Main.rain[i] == null) Main.rain[i] = new Rain();
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            var quitProbe = new Harmony("JueMingR.Tests.NativeCompanionCraftQuit");
            // Keep the actual exit, worker, archive, and deferred callback.
            // Only the menu's cleanup of graphics absent from this CPU host is skipped.
            quitProbe.Patch(AccessTools.Method(typeof(Main), nameof(Main.ClearVisualPostProcessEffects)),
                prefix: new HarmonyMethod(typeof(NativeCompanionCraftQuitChecks), nameof(SkipVisualCleanup)));
            quitProbe.Patch(AccessTools.Method(host.GetType(), "BeginArchiveRetirement"),
                prefix: new HarmonyMethod(typeof(NativeCompanionCraftQuitChecks), nameof(DeliverAfterSeal)));
            try
            {
                foreach (QuitCase scenario in Enum.GetValues(typeof(QuitCase)))
                {
                    NativeJourneyChecks.ConfigureFiles(0, 0, "quit-" + scenario);
                    Netplay.Disconnect = false;
                    NativeQuickItemChecks.Until(() =>
                    {
                        Call(context, "UpdateRuntime");
                        return (bool)Get(archive, "Ready") && (bool)Call(host, "ArchiveIdentityCurrent");
                    });
                    Require((bool)Call(host, "Create", "退出制作角色 " + (int)scenario),
                        "a new isolated profile is created for " + scenario + ": " + Get(host, "Feedback"));
                    var id = (Guid)Get(host, "LastCreatedId");
                    NativeQuickItemChecks.Until(() =>
                    {
                        Call(host, "Update", 0UL);
                        return (bool)Call(archive, "IsSaved", id);
                    });
                    Require((bool)Call(host, "Join", id), "the original classic body is deployed for " + scenario);
                    var body = (Player)Call(host, "GetBody", id);
                    NativeCompanionCraftWireChecks.RunCraftQuit(host, Main.LocalPlayer, body, scenario, lateReply =>
                    {
                        string playerPath = Main.ActivePlayerFileData.Path;
                        Require(Main.netMode == 1 && !Main.gameMenu && !File.Exists(playerPath),
                            "the original exit starts from a fresh isolated multiplayer client state");
                        // IngameOptions sets these before the player's Save and Quit call.
                        Main.menuMode = 10;
                        Main.gameMenu = true;
                        afterSeal = lateReply;
                        NativeCompanionExitChecks.SaveAndQuit(context, updateShell: false);
                        Require(afterSeal == null && Main.gameMenu && Netplay.Disconnect && !(bool)Call(host, "ArchiveIdentityCurrent") &&
                            File.Exists(playerPath), "real multiplayer SaveAndQuit reaches the menu and writes its isolated human file");
                    });
                }
            }
            finally
            {
                afterSeal = null;
                quitProbe.UnpatchAll(quitProbe.Id);
                ((IDisposable)host).Dispose();
            }
        }

        private static bool SkipVisualCleanup() => false;

        private static void DeliverAfterSeal()
        {
            var delivery = afterSeal;
            afterSeal = null;
            delivery?.Invoke();
        }
    }
}
