using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using JueMingR.Platform.Information;
using Terraria;

namespace NativeWorldTextProbe
{
    internal static class NativeInformationChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        internal static void RunCpu()
        {
            string root = Path.Combine(Terraria.Program.SavePath, "information-composition"); Directory.CreateDirectory(root);
            Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(Path.Combine(root, "fixture.wld"), false) { UniqueId = new Guid("00000000-0000-0000-0000-000000000071") };
            var assembly = Assembly.LoadFrom(Path.Combine(Program.Repository, "artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll"));
            var worker = assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker", true);
            string[] oldActions = NativeInformationConfigurationChecks.SeedOldBindings(worker, root);
            object context = Activator.CreateInstance(worker.GetNestedType("PostfixContext", Flags), Flags, null,
                new object[] { "information-summary-" + new string('7', 40), Path.Combine(root, "evidence.txt"), root }, null);
            var previousPlayerFile = Main.ActivePlayerFileData;
            bool previousSavedAngler = NPC.savedAngler;
            try
            {
                // The complete profile derives its human session identity from the active
                // player file. Publish the dispatcher-owned player before running updates.
                Main.ActivePlayerFileData = new Terraria.IO.PlayerFileData(Path.Combine(root, "fixture.plr"), false)
                { Player = Main.LocalPlayer };
                Call(context, "InstallInformationSources");
                object readiness = Get(context, "InformationReadiness");
                Require((bool)Get(readiness, "Installed"), "native success observer must install: " + GetOptional(readiness, "Failure"));
                CheckReceipts(readiness);
                Call(context, "InitializeRuntime", true);
                object information = Get(context, "Information");
                Require(information != null, "full package must compose real Information Host");
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (!(bool)Get(Get(information, "Preferences"), "IsLoaded"))
                { if (DateTime.UtcNow > deadline) throw new Exception("information preferences did not load"); Call(context, "UpdateRuntime"); Thread.Sleep(5); }
                var shell = Get(context, "Shell"); var renderer = Get(shell, "renderer");
                var registry = (JueMingR.Platform.Hotkeys.HotkeyRegistry)Get(Get(shell, "hotkeys"), "Registry");
                Require(registry.Actions.Count == oldActions.Length + 6, "complete profile must preserve the actual previous catalog and register six information actions");
                foreach (string id in new[] { "biome-display.toggle", "information.infection.toggle", "information.luck.toggle", "information.angler.toggle", "information.full-fish.toggle", "information.filtered-fish.toggle", "information-window.adjust" })
                    Require(registry.Find(id) != null, "full frozen registry missing " + id);
                Require(Get(renderer, "InformationControls") != null, "real shell must route information commands");
                var controls = Get(renderer, "InformationControls");
                var command = assembly.GetType("JueMingR.TerrariaHost.F5.F5Command", true);
                Require(Call(controls, "Hint", Enum.Parse(command, "ConfigureInfection")) == null, "actual configuration button does not repeat infection help");
                var description = Call(controls, "Description", InformationKind.Infection);
                string help = (string)Get(description, "Text");
                Require(help == "显示世界感染比例。需要当前世界存在树妖。",
                    "actual infection name metadata uses the owner sample and retains the current-NPC condition");
                Call(controls, "Execute", Enum.Parse(command, "EnableLuck"));
                Require((bool)Call(information, "Enabled", InformationKind.Luck), "actual F5 command must update the owning document");
                NativeInformationConfigurationChecks.Run(context, information, root, oldActions);
                Require((bool)Get(Call(readiness, "Snapshot"), "Infection"), "initial successful native data survives later Session composition");
                CheckInfectionWire(context, information, readiness);
                WithReadOnlyGuards(() => CheckObservationAndHud(context, information, readiness));
                NativeInformationBiomeChecks.Run(context, information);
                NativeInformationInputChecks.Run(context, information);
                NativeInformationFailureChecks.Run(context, information);
                Console.WriteLine("PASS: built full Host composes independent information controls and preference command.");
            }
            finally
            {
                try { StopContext(context); }
                finally
                {
                    Main.ActivePlayerFileData = previousPlayerFile; NPC.savedAngler = previousSavedAngler;
                    Main.netMode = 0; Main.gameMenu = false;
                }
            }
        }
        internal static void StopContext(object context)
        {
                var experiments = GetOptional(context, "CombatExperiments"); if (experiments != null) Call(experiments, "Dispose");
                var blueprint = GetOptional(context, "Blueprint"); if (blueprint != null) Call(blueprint, "ExitProcess", null, EventArgs.Empty);
                var fishing=GetOptional(context,"Fishing");if(fishing!=null)Call(fishing,"Exit",null,EventArgs.Empty);
                var hooks = GetOptional(context, "informationHooks"); if (hooks != null) Call(hooks, "Dispose");
                foreach (string name in new[] { "InstrumentLibrary", "Guide", "Movement", "Footprints", "MapFeatures", "DeathRecords", "Guidance", "Information", "Labels", "WorldTargets", "WorldObjects", "items", "notes", "preferences" })
                {
                    var owner = GetOptional(context, name);
                    (owner?.GetType().GetMethod("OnExit", Flags) ?? owner?.GetType().GetMethod("OnProcessExit", Flags))?.Invoke(owner, new object[] { null, EventArgs.Empty });
                }
                var shell = GetOptional(context, "Shell"); if (shell != null) { var hotkeys = GetOptional(shell, "hotkeys"); if (hotkeys != null) Call(hotkeys, "OnExit", null, EventArgs.Empty); }
        }
        internal static object Get(object value, string name) { return GetOptional(value, name) ?? throw new InvalidOperationException("Required consumer missing: " + name); }
        internal static object GetOptional(object value, string name) { var type = value.GetType(); return type.GetProperty(name, Flags)?.GetValue(value) ?? type.GetField(name, Flags)?.GetValue(value); }
        internal static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, Flags).Invoke(value, args); }
        internal static void Set(object value, string name, object data)
        { var field = value.GetType().GetField(name, Flags); if (field != null) field.SetValue(value, data); else value.GetType().GetProperty(name, Flags).SetValue(value, data); }
        internal static void Require(bool value, string reason) { if (!value) throw new JueMingR.Testing.BusinessAssertionException(reason); }
        private static bool SkipMessage() { return false; }
        private static int forbiddenCalls;
        private static bool RejectUnexpectedOperation() { forbiddenCalls++; return false; }
        private static void WithReadOnlyGuards(Action check)
        {
            var guard = new Harmony("JueMingR.NativeInformation.ReadOnlyGuard");
            var methods = new[] { typeof(WorldGen).GetMethod("CountTiles", Flags, null, new[] { typeof(int) }, null),
                typeof(Player).GetMethod("UpdateLuck", Flags), typeof(Player).GetMethod("UpdateLuckFactors", Flags), typeof(Player).GetMethod("RecalculateLuck", Flags),
                typeof(Player).GetMethod("RollLuck", Flags), typeof(Lang).GetMethod("AnglerQuestChat", Flags), typeof(NPC).GetMethod("GetFirstNPCNameOrNull", Flags) };
            var random = new Terraria.Utilities.UnifiedRandom(711); var expected = new Terraria.Utilities.UnifiedRandom(711); var priorRandom = Main.rand;
            forbiddenCalls = 0;
            try
            {
                foreach (var method in methods)
                {
                    Require(method != null, "fixed native read-only guard target exists");
                    guard.Patch(method, new HarmonyMethod(typeof(NativeInformationChecks).GetMethod(nameof(RejectUnexpectedOperation), Flags)));
                    Require(Harmony.GetPatchInfo(method).Owners.Contains(guard.Id), "guard is installed on actual native method");
                }
                Main.rand = random; check();
                Require(forbiddenCalls == 0 && ReferenceEquals(Main.rand, random) && random.Next() == expected.Next() && Main.LocalPlayer.luck == .2f && Main.LocalPlayer.torchLuck == 1,
                    "real source path cannot recalculate, use chat/NPC fallback, write luck or consume native RNG");
            }
            finally { foreach (var method in methods) if (method != null) guard.Unpatch(method, HarmonyPatchType.All, guard.Id); Main.rand = priorRandom; }
        }
        private static void CheckObservationAndHud(object context, object host, object readiness)
        {
            CheckDemandStates(context, host);
            var reader = Get(host, "source"); var hud = Get(host, "Hud");
            typeof(Main).GetField("_uiScaleMatrix", Flags).SetValue(null, Microsoft.Xna.Framework.Matrix.Identity);
            Main.netMode = 1; NPC.savedWizard = NPC.savedAngler = true;
            Main.npc = new NPC[200]; Main.npc[0] = new NPC { active = true, type = Terraria.ID.NPCID.Dryad };
            Main.LocalPlayer.anglerQuestsFinished = 12; Main.LocalPlayer.luck = .2f; Main.LocalPlayer.torchLuck = 1;
            foreach (InformationKind kind in new[] { InformationKind.Infection, InformationKind.Luck, InformationKind.Angler }) Call(host, "SetEnabled", kind, true);
            Call(context, "UpdateRuntime"); Call(host, "PrepareHud");
            Require((bool)Get(hud, "Visible") && ((JueMingR.Features.Information.LuckSummary)Get(host, "Luck")).Content.Text.Contains("+0.2"), "workload must exercise visible populated real HUD before counting stable work");
            int reads = (int)Get(reader, "LocalizationReads"), queries = (int)Get(reader, "NpcQueries"), visits = (int)Get(reader, "NpcVisits");
            int measures = (int)Get(hud, "Measurements"), layouts = (int)Get(hud, "LayoutBuilds");
            int luckBuilds = ((JueMingR.Features.Information.LuckSummary)Get(host, "Luck")).TextBuilds;
            for (int i = 0; i < 100; i++) { Call(context, "UpdateRuntime"); Call(host, "PrepareHud"); }
            Require((int)Get(reader, "NpcQueries") - queries == 100 && (int)Get(reader, "NpcVisits") - visits == 100, "three enabled summaries share one demand-limited NPC traversal per update");
            Require((int)Get(reader, "LocalizationReads") == reads && (int)Get(hud, "Measurements") == measures && (int)Get(hud, "LayoutBuilds") == layouts &&
                ((JueMingR.Features.Information.LuckSummary)Get(host, "Luck")).TextBuilds == luckBuilds, "stable real Host reader/content/HUD does no localization, format or measurement rebuild");
            Call(host, "SetColor", InformationKind.Luck, 0x112233); Call(host, "SetPosition", new JueMingR.Platform.Settings.WindowPosition(40, 50)); Call(host, "PrepareHud");
            Require((int)Get(hud, "Measurements") == measures, "color and position must reuse real HUD glyph layout");
            Call(host, "StepSize", InformationKind.Luck, 1); Call(host, "PrepareHud");
            Require((int)Get(hud, "LayoutBuilds") == layouts + 1 && (int)Get(hud, "Measurements") > measures, "only resized block rebuilds");
            Call(hud, "Prepare", Terraria.GameContent.FontAssets.MouseText.Value, 240f, 48f, false, null);
            foreach (object block in (Array)Get(hud, "blocks"))
                if ((int)Get(block, "VisibleLines") > 0) Require((float)Get(block, "OffsetY") + (int)Get(block, "VisibleLines") * (float)Get(block, "LineHeight") <= 48,
                    "actual tiny-viewport packet cannot paint below its hit/projection rectangle");
            Call(host, "PrepareHud");
            Set(readiness, "Installed", false); Call(context, "UpdateRuntime");
            string angler = ((JueMingR.Features.Information.AnglerSummary)Get(host, "Angler")).Content.Text;
            Require(angler.Contains("累计完成：12") && angler.Contains("不可用"), "real reader keeps local count when source observer unavailable");
            Set(readiness, "Installed", true);
            NativeInformationLocalizationChecks.Run(context, host);
            foreach (InformationKind kind in new[] { InformationKind.Biome, InformationKind.Infection, InformationKind.Luck, InformationKind.Angler }) Call(host, "SetEnabled", kind, false);
            Call(context, "UpdateRuntime"); Call(host, "PrepareHud");
            reads = (int)Get(reader, "LocalizationReads"); queries = (int)Get(reader, "NpcQueries"); int scalars = (int)Get(reader, "ScalarSamples"); measures = (int)Get(hud, "Measurements");
            for (int i = 0; i < 100; i++) { Call(context, "UpdateRuntime"); Call(host, "PrepareHud"); }
            Require(!(bool)Get(hud, "Visible") && (int)Get(reader, "LocalizationReads") == reads && (int)Get(reader, "NpcQueries") == queries &&
                (int)Get(reader, "ScalarSamples") == scalars && (int)Get(hud, "Measurements") == measures, "all-off actual consumer performs zero summary queries, sampling and glyph measurement");
            Console.WriteLine("PASS: real Host demand traversal, stable/dirty/off work, partial facts and all native en-US/zh-Hans quest locations; no GPU or game loop.");
        }
        private static void CheckDemandStates(object context, object host)
        {
            var reader = Get(host, "source"); Main.netMode = 0; NPC.savedWizard = NPC.savedAngler = false; Main.npc = new NPC[200];
            foreach (InformationKind kind in new[] { InformationKind.Infection, InformationKind.Luck, InformationKind.Angler }) Call(host, "SetEnabled", kind, false);
            foreach (InformationKind kind in new[] { InformationKind.Infection, InformationKind.Luck, InformationKind.Angler })
            {
                Call(host, "SetEnabled", kind, true);
                int queries = (int)Get(reader, "NpcQueries"), samples = (int)Get(reader, "ScalarSamples"), localizations = (int)Get(reader, "LocalizationReads");
                Call(context, "UpdateRuntime");
                Require(((string)Call(host, "Text", kind)).Contains("需要") && (int)Get(reader, "NpcQueries") == queries + 1 &&
                    (int)Get(reader, "ScalarSamples") == samples && (int)Get(reader, "LocalizationReads") == localizations, "single enabled row with proven absent NPC samples no unrelated business: " + kind);
                Main.netMode = 1; Call(context, "UpdateRuntime");
                string prompt = kind == InformationKind.Infection ? "需要树妖" : kind == InformationKind.Luck ? "需要巫师" : "需要渔夫";
                if (kind == InformationKind.Angler) Main.LocalPlayer.anglerQuestsFinished = 0;
                Call(context, "UpdateRuntime");
                string absent = (string)Call(host, "Text", kind);
                Require(absent.Contains(prompt) && (kind != InformationKind.Angler || absent.Contains("累计完成：0")),
                    "readable client NPC table with no positive evidence shows the short prompt without erasing personal zero: " + kind);
                Main.netMode = 0; Main.npc = null; Call(context, "UpdateRuntime");
                Require(((string)Call(host, "Text", kind)).Contains("不可用"), "missing native NPC table cannot certify absence: " + kind);
                Main.npc = new NPC[200]; Call(host, "SetEnabled", kind, false);
            }
            NPC.savedWizard = true; Call(host, "SetEnabled", InformationKind.Luck, true);
            int before = (int)Get(reader, "NpcQueries"); Call(context, "UpdateRuntime");
            Require((int)Get(reader, "NpcQueries") == before, "saved Wizard independently satisfies single luck display without scanning NPCs");
            Call(host, "SetEnabled", InformationKind.Luck, false);
        }
        private static void CheckReceipts(object readiness)
        {
            Main.netMode = 1;
            Netplay.Connection.State = 10;
            var buffer = new MessageBuffer { whoAmI = 256 }; NetMessage.buffer[256] = buffer;
            Action reset = () => { Call(readiness, "BeginClear"); Call(readiness, "EndClear"); };
            Action<int, int> receive = (id, length) => { buffer.readBuffer[0] = (byte)id; buffer.readBuffer[1] = buffer.readBuffer[2] = buffer.readBuffer[3] = 0; int type; buffer.GetData(0, length, out type); };
            reset(); receive(57, 3);
            Require(!(bool)Get(Call(readiness, "Snapshot"), "Infection"), "truncated declared payload must not certify zero from residual buffer bytes");
            var skip = new Harmony("JueMingR.NativeInformation.TestSkip");
            var original = typeof(MessageBuffer).GetMethod("GetData");
            skip.Patch(original, new HarmonyMethod(typeof(NativeInformationChecks).GetMethod(nameof(SkipMessage), Flags)));
            try { receive(57, 4); Require(!(bool)Get(Call(readiness, "Snapshot"), "Infection"), "another prefix skipping the original cannot publish readiness"); }
            finally { skip.Unpatch(original, HarmonyPatchType.All, skip.Id); }
            buffer.reader = new BinaryReader(new MemoryStream(new byte[0]));
            try { receive(57, 4); throw new Exception("expected native truncated-reader failure"); }
            catch (EndOfStreamException) { Require(!(bool)Get(Call(readiness, "Snapshot"), "Infection"), "throwing native read is not a successful receipt"); }
            finally { buffer.reader.Dispose(); buffer.reader = null; }
            Main.netMode = 0; receive(57, 4);
            Require(!(bool)Get(Call(readiness, "Snapshot"), "Infection"), "native non-client early return does not publish readiness");
            Main.netMode = 1; reset();
            buffer.readBuffer[0] = 57; var oldReceipt = Call(readiness, "BeginMessage", buffer, 0, 4); reset();
            WorldGen.tGood = 1; Call(readiness, "AppliedMessage", oldReceipt, 57);
            Require(!(bool)Get(Call(readiness, "Snapshot"), "Infection"), "even nonzero from an old world receipt cannot repopulate a cleared epoch");
            receive(74, 3);
            Require((bool)Get(Call(readiness, "Snapshot"), "Quest") && (bool)Get(Call(readiness, "Snapshot"), "Today") && Main.anglerQuest == 0 && !Main.anglerQuestFinished,
                "real native 74 makes index zero and false meaningful");
            // Local real publication can prove a zero even before composition.
            Main.netMode = 0;
            using (new CountWorld()) { WorldGen.CountTiles(0); }
            Require((bool)Get(Call(readiness, "Snapshot"), "Infection") && WorldGen.tGood == 0 && WorldGen.tEvil == 0 && WorldGen.tBlood == 0,
                "actual local CountTiles(0) proves zero before an enabled display or R Session");
            Console.WriteLine("PASS: actual GetData and CountTiles hooks cover early return, skipped body, throw, malformed length, old epoch and pre-session local zero.");
        }

        private static void CheckInfectionWire(object context, object host, object readiness)
        {
            var connection = Netplay.Connection;
            var clients = Netplay.Clients;
            var buffers = NetMessage.buffer;
            var npcs = Main.npc;
            var items = Main.item;
            var projectiles = Main.projectile;
            var bestiary = Main.BestiaryTracker;
            var pylons = Main.PylonSystem;
            int mode = Main.netMode;
            bool dedicated = Main.dedServ;
            byte good = WorldGen.tGood, evil = WorldGen.tEvil, blood = WorldGen.tBlood;
            const string waiting = "世界感染：等待同步";
            const string zero = "世界感染：神圣 0%，腐化 0%，猩红 0%";
            bool enabled = (bool)Call(host, "Enabled", InformationKind.Infection);
            using (var world = new CountWorld())
            try
            {
                var toServer = new CombatSocket(); var toClient = new CombatSocket();
                // Isolate the main connection and the authority. Only the socket
                // is replaced; native SendData and both GetData paths run.
                Netplay.Connection = new RemoteServer { Socket = toServer, State = 10 };
                Netplay.Clients = Enumerable.Range(0, 256).Select(i => new RemoteClient { Id = i }).ToArray();
                Netplay.Clients[0] = Program.CreateRemoteClient(0, 10, toClient);
                NetMessage.buffer = Enumerable.Range(0, 257).Select(i => new MessageBuffer { whoAmI = i }).ToArray();
                NetMessage.buffer[0].broadcast = true;
                Netplay.Clients[0].TileSections[0, 0] = true;
                Main.BestiaryTracker = new Terraria.GameContent.Bestiary.BestiaryUnlocksTracker();
                Main.PylonSystem = new Terraria.GameContent.TeleportPylonsSystem();
                Main.netMode = 1; Main.dedServ = false;
                WorldGen.tGood = WorldGen.tEvil = WorldGen.tBlood = 0; // clearWorld's cold authority defaults
                Call(host, "SetEnabled", InformationKind.Infection, true);
                string Text() { Call(context, "UpdateRuntime"); return (string)Call(host, "Text", InformationKind.Infection); }
                var observer = AccessTools.Field(Get(context, "informationHooks").GetType(), "current");
                Require(observer != null, "the isolated server can suspend the installed client observer");
                byte[] Server57(Action authority)
                {
                    toClient.Packets.Clear();
                    byte cg = WorldGen.tGood, ce = WorldGen.tEvil, cb = WorldGen.tBlood;
                    var clientObserver = observer.GetValue(null);
                    try
                    {
                        // Both peers run in this process only in the fixture.
                        // Native server scans must not retire the client's receipt epoch.
                        observer.SetValue(null, null);
                        WorldGen.tGood = world.ServerGood; WorldGen.tEvil = world.ServerEvil; WorldGen.tBlood = world.ServerBlood;
                        Main.netMode = 2; Main.dedServ = true;
                        authority();
                    }
                    finally
                    {
                        world.ServerGood = WorldGen.tGood; world.ServerEvil = WorldGen.tEvil; world.ServerBlood = WorldGen.tBlood;
                        WorldGen.tGood = cg; WorldGen.tEvil = ce; WorldGen.tBlood = cb;
                        Main.netMode = 1; Main.dedServ = false;
                        observer.SetValue(null, clientObserver);
                    }
                    return toClient.Packets.Single(packet => packet[2] == 57);
                }
                byte[] RequestSnapshot()
                {
                    toServer.Packets.Clear(); NetMessage.SendData(8, number: 80, number2: 60);
                    var request = toServer.Packets.Single(packet => packet[2] == 8);
                    var counts = Server57(() => DecodeFrame(0, request));
                    var postEntry = toClient.Packets.Single(packet => packet[2] == 49);
                    Require(toClient.Packets.IndexOf(counts) < toClient.Packets.IndexOf(postEntry), "native 8 emits 57 before 49 at server state " + Netplay.Clients[0].State);
                    // 49 is already a no-op in state 10. It is not a counts receipt.
                    DecodeFrame(256, counts); DecodeFrame(256, postEntry);
                    return counts;
                }
                byte[] Publish(int infected)
                {
                    // Scan a small independent terrain with native CountTiles.
                    // Reproduce the full accumulation/publication boundary X=0.
                    world.Seed(infected);
                    return Server57(() =>
                    {
                        WorldGen.AddUpAlignmentCounts(clearCounts: true);
                        for (int x = 1; x <= 2; x++) WorldGen.CountTiles(x);
                        WorldGen.CountTiles(0);
                    });
                }

                // Native message 8 scans portal projectiles and world items before
                // sending 57/49. The CPU fixture skips Initialize_Entities, so
                // empty slots need real inactive instances rather than nulls.
                Main.item = items.Select((_, slot) => new WorldItem { whoAmI = slot }).ToArray();
                Main.projectile = projectiles.Select((_, slot) => new Projectile { whoAmI = slot }).ToArray();
                Main.npc = new NPC[200];
                for (int i = 0; i < Main.npc.Length; i++) Main.npc[i] = new NPC();
                var dryad = Main.npc[0]; dryad.type = Terraria.ID.NPCID.Dryad;
                var initialZero = RequestSnapshot();
                Require(Text() == "世界感染：需要树妖", "cold relay cannot supply the missing current Dryad");
                dryad.active = true;
                Require(Text() == waiting && !(bool)Get(Call(readiness, "Snapshot"), "Infection"),
                    "post-entry native 8 -> initialization 57 + 49 must not display false zeros");
                Console.WriteLine("PASS: native client 8 -> server MessageBuffer at state 10 -> 57/49 -> client HUD remains waiting with active Dryad.");
                dryad.active = false; // The CountTiles oracle only needs terrain.
                var firstRealZero = Publish(0);
                Require(initialZero.SequenceEqual(firstRealZero), "true initial CountTiles zero and cold relay are byte-identical on the wire");
                DecodeFrame(256, firstRealZero); dryad.active = true;
                Require(Text() == waiting, "even a genuine first zero cannot be identified from ordinary client bytes");
                dryad.active = false;
                var publishedNonzero = Publish(1); DecodeFrame(256, publishedNonzero); dryad.active = true;
                Require(Text() == "世界感染：神圣 50%，腐化 0%，猩红 0%", "native CountTiles nonzero proves publication and displays legitimate component zeros");
                dryad.active = false;
                DecodeFrame(256, Publish(0)); dryad.active = true;
                Require(Text() == zero, "proved publication in the same epoch preserves a later genuine all-zero result");
                dryad.active = false;
                Require(Text() == "世界感染：需要树妖", "Dryad departure removes qualified zero display");
                dryad.active = true;
                Require(Text() == zero, "Dryad reappearance restores data already proved in this epoch");
                Netplay.Connection = new RemoteServer { Socket = toServer, State = 10 };
                DecodeFrame(256, firstRealZero);
                Require(Text() == waiting, "cold reconnect does not inherit the previous connection's publication evidence");
                Console.WriteLine("PASS: native server CountTiles -> 57: first zero indistinguishable, nonzero proves publication, later all-zero displays, qualification and reconnect still gate it.");
            }
            finally
            {
                Netplay.Connection = connection; Netplay.Clients = clients; NetMessage.buffer = buffers;
                Main.item = items; Main.projectile = projectiles;
                Main.npc = npcs; Main.BestiaryTracker = bestiary; Main.PylonSystem = pylons;
                Main.netMode = mode; Main.dedServ = dedicated;
                WorldGen.tGood = good; WorldGen.tEvil = evil; WorldGen.tBlood = blood;
                Call(host, "SetEnabled", InformationKind.Infection, enabled);
            }
        }

        private static void DecodeFrame(int receiver, byte[] frame)
        {
            var buffer = NetMessage.buffer[receiver];
            Buffer.BlockCopy(frame, 2, buffer.readBuffer, 0, frame.Length - 2);
            buffer.GetData(0, frame.Length - 2, out int id);
            Require(id == frame[2], "native dispatch applied captured frame " + frame[2]);
        }

        private sealed class CountWorld : IDisposable
        {
            private readonly Tile[,] tiles = Main.tile;
            private readonly int width = Main.maxTilesX, height = Main.maxTilesY, sx = Main.maxSectionsX, sy = Main.maxSectionsY;
            private readonly int spawnX = Main.spawnTileX, spawnY = Main.spawnTileY;
            private readonly double surface = Main.worldSurface;
            private readonly int[] counts = WorldGen.tileCounts;
            private readonly int good = WorldGen.totalGood, evil = WorldGen.totalEvil, blood = WorldGen.totalBlood, solid = WorldGen.totalSolid;
            private readonly int good2 = WorldGen.totalGood2, evil2 = WorldGen.totalEvil2, blood2 = WorldGen.totalBlood2, solid2 = WorldGen.totalSolid2;
            private readonly bool[] hasTile = WorldGen.Skyblock.hasTile, hasWall = WorldGen.Skyblock.hasWall;
            private readonly int activeTiles = WorldGen.Skyblock.currentActiveTiles;
            internal byte ServerGood, ServerEvil, ServerBlood;

            internal CountWorld()
            {
                Main.maxTilesX = 200; Main.maxTilesY = 150; Main.maxSectionsX = Main.maxSectionsY = 1;
                Main.spawnTileX = 80; Main.spawnTileY = 60; Main.worldSurface = 50;
                Main.tile = new Tile[200, 150];
                WorldGen.tileCounts = new int[counts.Length];
                WorldGen.Skyblock.hasTile = new bool[hasTile.Length]; WorldGen.Skyblock.hasWall = new bool[hasWall.Length];
                WorldGen.AddUpAlignmentCounts(clearCounts: true);
                Seed(0); WorldGen.CountTiles(1); WorldGen.CountTiles(2);
            }

            internal void Seed(int infected)
            {
                for (int x = 1; x <= 2; x++)
                {
                    var tile = Main.tile[x, 61] = new Tile { type = x <= infected ? Terraria.ID.TileID.Pearlstone : Terraria.ID.TileID.Stone };
                    tile.active(true);
                }
            }

            public void Dispose()
            {
                Main.tile = tiles; Main.maxTilesX = width; Main.maxTilesY = height; Main.maxSectionsX = sx; Main.maxSectionsY = sy;
                Main.spawnTileX = spawnX; Main.spawnTileY = spawnY; Main.worldSurface = surface;
                WorldGen.tileCounts = counts;
                WorldGen.totalGood = good; WorldGen.totalEvil = evil; WorldGen.totalBlood = blood; WorldGen.totalSolid = solid;
                WorldGen.totalGood2 = good2; WorldGen.totalEvil2 = evil2; WorldGen.totalBlood2 = blood2; WorldGen.totalSolid2 = solid2;
                WorldGen.Skyblock.hasTile = hasTile; WorldGen.Skyblock.hasWall = hasWall; WorldGen.Skyblock.currentActiveTiles = activeTiles;
            }
        }
    }
}
