using System;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Guidance;
using JueMingR.Platform.Guidance;
using JueMingR.Platform.Operations;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeGuidanceChecks
    {
        internal const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static int forbidden;
        private static bool RejectSpawn() { forbidden++; throw new InvalidOperationException("Real world generation forbidden in probe"); }
        internal static void RunCpu()
        {
            string root = Path.Combine(Terraria.Program.SavePath, "guidance-composition"); Directory.CreateDirectory(root);
            // The shared session probe follows the published human file,
            // even when a native AI phase temporarily borrows LocalPlayer.
            Main.ActivePlayerFileData = new Terraria.IO.PlayerFileData(Path.Combine(root, "isolated.plr"), false) { Player=Main.LocalPlayer };
            Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(Path.Combine(root, "isolated.wld"), false) { UniqueId=Guid.NewGuid() };
            var assembly = Assembly.LoadFrom(Path.Combine(Program.Repository, "artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll"));
            var worker = assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker", true);
            string[] old = NativeInformationConfigurationChecks.SeedOldBindings(worker, root);
            NativeGuidanceStyleChecks.Codec(); NativeGuidanceStyleChecks.Seed(root);
            object context = Activator.CreateInstance(worker.GetNestedType("PostfixContext", Flags), Flags, null,
                new object[] { "direction-equipment-" + new string('8', 40), Path.Combine(root, "evidence.txt"), root }, null);
            var guard = new Harmony("JueMingR.Guidance.NoWorldGeneration");
            var spawnMethod = typeof(WorldGen).GetMethod("SpawnTravelNPC", Flags, null, Type.EmptyTypes, null);
            guard.Patch(spawnMethod, prefix: new HarmonyMethod(typeof(NativeGuidanceChecks).GetMethod(nameof(RejectSpawn), Flags)));
            try
            {
                Main.npc = new NPC[Main.maxNPCs]; Main.dayTime = true; Main.bloodMoon = Main.eclipse = Main.slimeRain = Main.pumpkinMoon = Main.snowMoon = false; Main.invasionType = 0;
                Call(context, "InstallInformationSources"); Require((bool)Get(Get(context, "InformationReadiness"), "Installed"), "new complete profile preserves real information observers");
                Call(context, "InitializeRuntime", true); var host = Get(context, "Guidance"); var npcs = Get(context, "nativeNpcs");
                Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(host, "ControlsEnabled"); });
                Require(((JueMingR.Platform.Settings.PreferenceSnapshot<GuidancePreferences>)Get(host,"Preferences")).Status==JueMingR.Platform.Settings.PreferenceStatus.Saved &&
                    File.ReadAllText(Path.Combine(root,"JueMingRData/config/features/guidance.json"))==NativeGuidanceStyleChecks.Legacy &&
                    !File.Exists(Path.Combine(root,"JueMingRData/config/features/guidance.json.schema1-original")),"loading schema1 preserves exact original without writing or archiving");
                Require(Get(context, "Labels") != null && Get(context, "WorldObjects") != null && Get(context, "Information") != null && Get(context, "items") != null, "new profile retains prior complete feature chain");
                var registry = (HotkeyRegistry)Get(Get(Get(context, "Shell"), "hotkeys"), "Registry");
                Require(registry.Actions.Count == old.Length + 10 && registry.Find("merchant-test.once") == null, "six information and four guidance actions added; summon has no hotkey action");
                foreach (string id in new[] { "rare-direction.toggle", "treasure-direction.toggle", "merchant-direction.toggle", "equipment-warning.toggle", "information.full-fish.toggle", "information.filtered-fish.toggle" })
                    Require(registry.Find(id) != null, "complete guidance/information action identity: " + id);
                int reads = (int)Get(npcs, "BasicReads"); for (int i = 0; i < 120; i++) Call(context, "UpdateRuntime");
                Require((int)Get(npcs, "BasicReads") == reads, "all closed and never clicked: zero NPC source reads");
                NativeGuidanceStyleChecks.Migration(host,root);
                Treasure(context,host);
                NativeGuidanceEquipmentChecks.Run(assembly);
                NativeGuidanceInputChecks.Run(context, host, root, old);
                CheckDisplays(context, host, npcs);
                NativeGuidanceCostChecks.Run(context, host);
                CheckOperations(context, host);
                Require(forbidden == 0, "probe never called actual generation entry");
                Console.WriteLine("PASS: built complete Guidance Host, actual F5/shortcut/preferences, 0/1 observation, independent warning and protected single attempt.");
            }
            finally { StopContext(context); guard.Unpatch(spawnMethod, HarmonyPatchType.All, guard.Id); Main.netMode = 0; Main.gameMenu = Main.dedServ = false; }
        }
        internal static void Until(Func<bool> ready)
        { var timer = System.Diagnostics.Stopwatch.StartNew(); while (!ready()) { if (timer.ElapsedMilliseconds > 5000) throw new TimeoutException("guidance readiness/save"); Thread.Sleep(5); } }
        internal static NPC Npc(int slot, int type, int rarity, float x)
        { return new NPC { active = true, whoAmI = slot, type = type, netID = type, rarity = rarity, life = 100, width = 20, height = 40, position = new Vector2(x, 450) }; }
        internal static void CheckLocked(object context, object host)
        {
            object access = Get(context, "hiddenAccess");
            Require(!(bool)Get(access, "IsUnlocked"), "complete fresh root begins Locked");
            var feature = (MerchantTestFeature)Get(host, "MerchantTest"); object port = Get(feature, "port");
            int calls = 0; Set(port, "spawn", (Action)(() => calls++));
            Call(host, "RequestMerchant"); Require(!feature.Pending, "Locked direct Host request cannot queue");
            Require((string)Get(host, "SummonReason") == "当前暂不可用。", "Locked rejection does not reveal hidden gesture");
            long session = (long)Get(host, "Session");
            var result = (MerchantTestReceipt)Call(port, "Execute", new MerchantTestRequest(session));
            Require(result.Outcome == GameOperationOutcome.Rejected && calls == 0, "Locked final port refuses before native spawn");
            feature.Request(session); Call(host, "Update", (ulong)0);
            Require(!feature.Pending && feature.Result.Outcome == GameOperationOutcome.Cancelled && calls == 0, "Locked stale pending consumed rather than retained for unlock");
            var missing = Activator.CreateInstance(port.GetType(), Flags, null,
                new object[] { (Func<long>)(() => session), (Func<bool>)(() => true), (Action)(() => calls++), null }, null);
            result = (MerchantTestReceipt)Call(missing, "Execute", new MerchantTestRequest(session));
            Require(result.Outcome == GameOperationOutcome.Rejected && calls == 0, "omitted eligibility dependency fails closed");
            Console.WriteLine("PASS: Locked direct Host, stale pending, final native port and omitted dependency cannot spawn.");
        }
        private static void Treasure(object context,object host)
        {
            var world=Get(host,"World");var source=Get(host,"source");
            var p=Main.LocalPlayer;var position=p.position;var zoom=Main.GameViewMatrix.Zoom;var camera=Main.screenPosition;
            bool ability=p.accOreFinder,hidden=p.hideInfo[10];float gravity=p.gravDir;
            var field=typeof(Main).GetField("_playerSceneMetrics",Flags);
            var separate=typeof(Main).GetField("_usingSeparateCameraSceneMetrics",Flags);
            var previous=field.GetValue(null);var separateWas=separate.GetValue(null);
            var tiles=Main.tile;int width=Main.maxTilesX,height=Main.maxTilesY;
            var sections=Main.sectionManager;var priority=Main.tileOreFinderPriority;
            var oldStatus=Get(host,"LayerStatus");
            var input=Get(context,"Input");var focus=Get(input,"IsFocused");var ui=Main.UIScaleMatrix;
            try
            {
                Set(host,"LayerStatus",Enum.Parse(oldStatus.GetType(),"Ready"));
                Set(input,"IsFocused",true);
                Terraria.Map.MapHelper.Initialize();
                typeof(Main).GetField("_uiScaleMatrix",Flags).SetValue(null,Matrix.Identity);
                Main.maxTilesX=Main.maxTilesY=128;Main.tile=new Tile[128,128];
                Main.tileOreFinderPriority=(short[])priority.Clone();Main.tileOreFinderPriority[7]=200;Main.tileOreFinderPriority[6]=220;
                var metrics=new SceneMetrics();field.SetValue(null,metrics);separate.SetValue(null,true);
                p.Center=new Vector2(600,600);p.accOreFinder=true;p.hideInfo[10]=true;
                Set(metrics,"LastScanTime",Main.GameUpdateCount);Set(metrics,"TileCenter",new Point(37,37));
                void Offer(int x,int y,ushort type)
                {
                    var tile=Main.tile[x,y]=new Tile{type=type};tile.active(true);
                    Call(metrics,"UpdateOreFinder",new Point(x,y),tile);
                }
                void Update(){Call(host,"Update",(ulong)Main.GameUpdateCount);Call(world,"Prepare");}
                int Reads()=>(int)Get(source,"TreasureReads");
                bool Visible()=>(bool)Get(world,"treasureVisible");
                bool Label()=>(bool)Get(world,"treasureTextVisible");
                var text=Get(world,"TreasureText");
                int layouts=(int)Get(text,"Layouts");
                Offer(38,37,7);Offer(52,42,6);Offer(45,41,6);
                int start=Reads();Update();Require(Reads()==start && !Visible() && !Label(),"closed detector does not read the ranked tile");
                Call(host,"SetEnabled",GuidanceKind.Treasure,true);p.accOreFinder=false;Update();
                Require(Reads()==start && !Visible() && !Label() && (int)Get(text,"Layouts")==layouts,"no shared or equipped ability skips tile and label layout");
                p.accOreFinder=true;var selected=new Vector2(728,664);long revision=(long)Get(Get(host,"Preferences"),"Revision");
                foreach(float g in new[]{1f,-1f})foreach(var scale in new[]{Vector2.One,new Vector2(1.5f),new Vector2(.8f,1.4f)})
                {
                    Main.GameViewMatrix.Zoom=scale;Main.screenPosition=new Vector2(190,260);p.gravDir=g;
                    for(int i=0;i<20;i++)
                    {
                        p.Center=new Vector2(600+i*.3f,600);Update();
                        Require(Visible() && (Vector2)Get(host,"Treasure")==selected && Main.SceneMetrics!=metrics,"detector-only uses real native priority/tie winner with separate camera and text hidden");
                        var matrix=Main.GameViewMatrix.ZoomMatrix;
                        Vector2 Project(Vector2 v)=>(Vector2)world.GetType().GetMethod("Project",Flags).Invoke(null,new object[]{v,matrix});
                        var centre=Project(p.Center);var actual=Vector2.Transform((Vector2)Get(world,"treasurePoint"),matrix)-centre;
                        var axis=((float)Get(world,"treasureRotation")).ToRotationVector2()*new Vector2(matrix.M11,matrix.M22);
                        Require(actual.Length()>77.99f && Vector2.Dot(Vector2.Normalize(axis),Vector2.Normalize(Project(selected)-centre))>.99999f,
                            "continuous final-pixel bearing survives camera, zoom and gravity");
                    }
                }
                Require(Reads()-start==120 && revision==(long)Get(Get(host,"Preferences"),"Revision"),"120 updates read 120 ranked cells and save nothing");
                Require(Label() && (int)Get(text,"Layouts")==layouts+1 &&
                    (string)Get(text,"content")==Terraria.Localization.Language.GetTextValue("MapObject.Iron")+"\n约9格",
                    "120 projections reuse one measured native iron name and rounded distance");
                Main.netMode=1;Main.sectionManager=new WorldSections(1,1);Update();Require(!Visible() && !Label(),"unreceived section hidden");
                Main.sectionManager.SetAllSectionsLoaded();Update();Require(Visible(),"client with received section can display the shared detector");
                Main.netMode=0;Main.tile[45,41].active(false);Update();Require(!Visible() && !Label() && GetOptional(host,"TreasureName")==null,"mined tile retires both arrow and name before native reranking");
                Main.tile[45,41].active(true);Main.tile[45,41].type=7;Update();Require(!Visible() && !Label(),"replacement type cannot inherit detector target");
                Main.tile[45,41].type=6;NativeQuickItemChecks.BeginWorldStep();p.Center=selected-Vector2.UnitX;Update();
                Require(!Visible() && !Label(),"teleport retires the earlier ranked sample");
                Set(metrics,"LastScanTime",Main.GameUpdateCount);Update();Require(!Visible() && Label(),"one-pixel target keeps its label only");
                p.Center=selected;Update();Require(!Visible() && Label() && (int)Get(world,"treasureDistance")==0,"coincident target keeps its name and zero distance");
                foreach(float distance in new[]{79.99f,80f,80.01f})
                {
                    p.Center=selected-Vector2.UnitY*distance;Update();
                    Require(Visible()==(distance>=80) && Label() && (int)Get(world,"treasureDistance")==5,"only the arrow respects the unrounded five-tile boundary");
                }
                p.accOreFinder=false;Update();Require(!Visible() && !Label(),"loss of ability clears arrow and label");
                Console.WriteLine("PASS treasure native rank and localized name, 120 single-cell reads/one layout, disabled/no ability=0, camera, gravity, client reception, mining, teleport and exact arrow threshold.");
            }
            finally
            {
                Main.netMode=0;Main.sectionManager=sections;Main.tile=tiles;Main.maxTilesX=width;Main.maxTilesY=height;Main.tileOreFinderPriority=priority;
                field.SetValue(null,previous);separate.SetValue(null,separateWas);
                p.position=position;p.gravDir=gravity;p.accOreFinder=ability;p.hideInfo[10]=hidden;Main.GameViewMatrix.Zoom=zoom;Main.screenPosition=camera;
                Call(host,"SetEnabled",GuidanceKind.Treasure,false);Set(host,"LayerStatus",oldStatus);Set(input,"IsFocused",focus);
                typeof(Main).GetField("_uiScaleMatrix",Flags).SetValue(null,ui);
            }
        }
        private static void CheckDisplays(object context, object host, object npcs)
        {
            var rare = (RareCreatureDirection)Get(host, "Rare"); var merchant = (TravellingMerchantDirection)Get(host, "Merchant"); var warning = (EquipmentWarning)Get(host, "Equipment");
            var p = Main.LocalPlayer; p.accCritterGuide = true; p.hideInfo[11] = false;
            Main.npc[1] = Npc(1, NPCID.Tim, 4, 1300); Main.npc[2] = Npc(2, NPCID.TravellingMerchant, 0, 2200); Main.npc[3] = Npc(3, 4, 0, 200); Main.npc[3].boss = true;
            p.armor[3] = NativeGuidanceEquipmentChecks.Accessory(ItemID.Toolbelt);
            foreach (GuidanceKind kind in Enum.GetValues(typeof(GuidanceKind))) Call(host, "SetEnabled", kind, true);
            var world = Get(host, "World"); Set(host, "LayerStatus", Enum.Parse(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Rendering.WorldLayerStatus"), "Ready"));
            for (int mode = 0; mode <= 1; mode++)
            {
                Main.netMode = mode; Call(context, "UpdateRuntime"); Call(world, "Prepare");
                Require(rare.Visible && merchant.Visible && warning.Alpha == 1, "ordinary local client mode " + mode + " consumes real new observations");
                int before = (int)Get(npcs, "BasicReads"), show = warning.Notifications, layouts = (int)Get(Get(world, "MerchantText"), "Layouts");
                long revision = (long)Get(Get(host, "Preferences"), "Revision");
                // Advance the existing adapter world clock, not the outer callback.
                // This does not claim to execute native NPC AI or a whole world.
                for (int i = 0; i < 60; i++) { NativeQuickItemChecks.BeginWorldStep(); Call(context, "UpdateRuntime"); Call(world, "Prepare"); }
                Require((int)Get(npcs, "BasicReads") - before == 60 * Main.maxNPCs, "three consumers share one native slot read per real world sample at full capacity");
                Require(warning.Notifications == show && (int)Get(Get(world, "MerchantText"), "Layouts") == layouts && (long)Get(Get(host, "Preferences"), "Revision") == revision,
                    "stable state does not re-Show/re-layout/re-save");
                int sameSampleReads = (int)Get(npcs, "BasicReads");
                for (int i = 0; i < 16; i++) { Call(context, "UpdateRuntime"); Call(world, "Prepare"); }
                Require((int)Get(npcs, "BasicReads") == sameSampleReads, "same world sample outer repeats reuse native guidance facts");
                p.armor[3] = NativeGuidanceEquipmentChecks.Accessory(ItemID.TreasureMagnet); Call(context, "UpdateRuntime"); Require(warning.Notifications == show + 1, "same danger still detects changed effective equipment");
                p.armor[3].TurnToAir(); Call(context, "UpdateRuntime"); Require(warning.Alpha == 0, "correction immediately removes warning");
                p.armor[3] = NativeGuidanceEquipmentChecks.Accessory(ItemID.Toolbelt);
                p.hideInfo[11] = true; Call(context, "UpdateRuntime"); Require(!rare.Visible, "independent native information hidden gate"); p.hideInfo[11] = false;
            }
            Main.netMode = 0;
            Call(context, "UpdateRuntime"); NativeGuidanceCadenceChecks.Displays(context, host);
            NativeGuidancePresentationChecks.Run(context, host, npcs);
            Main.npc[3].active = false; Main.bloodMoon = true; Call(context, "UpdateRuntime"); Require(warning.Alpha == 0, "single blood moon does not trigger");
            Main.npc[3].active = true; Call(context, "UpdateRuntime"); Require(warning.Alpha == 1, "blood moon does not veto boss");
            Main.npc[3].active = false; Main.invasionType = 1; Call(context, "UpdateRuntime"); int notifications = warning.Notifications;
            Main.invasionType = 3; Call(context, "UpdateRuntime"); Require(warning.Notifications == notifications + 1, "different invasion identity is meaningful danger change"); Main.invasionType = 0;
            Main.npc[1].life = 0; Call(context, "UpdateRuntime"); Require(!rare.Visible, "dead rare clears before next full discovery");
            Main.gameMenu = true; Call(context, "UpdateRuntime"); Require(!rare.Visible && !merchant.Visible && warning.Alpha == 0, "session end clears all views"); Main.gameMenu = false;
            Require((bool)Get(Get(context, "hiddenAccess"), "IsUnlocked"), "successful unlock survives session end in the same process");
            Call(context, "UpdateRuntime"); Main.dedServ = true; Call(context, "UpdateRuntime"); Require(!merchant.Visible, "server cannot display client guidance"); Main.dedServ = false; Call(context, "UpdateRuntime");
            Console.WriteLine("Guidance Host stable 60 updates/mode at N=200: basic reads=12000 shared; repeated Show/layout/save=0; modes=0,1 are isolated adapters, not live multiplayer.");
        }
        private static void CheckOperations(object context, object host)
        {
            var feature = (MerchantTestFeature)Get(host, "MerchantTest"); var port = Get(feature, "port"); int calls = 0;
            Set(port, "spawn", (Action)(() => { calls++; Main.npc[8] = Npc(8, 368, 0, 2500); }));
            Action update = () => Call(context, "UpdateRuntime");
            Main.npc[2].active = false; Main.npc[8] = null; Main.dayTime = true; Main.eclipse = false; Main.invasionType = 0;
            object shell = Get(context, "Shell"); Call(Get(shell, "State"), "RestoreVisible");
            Require((bool)Get(shell, "CanExecuteMerchantInput"), "final world-gate tests start with an actual valid F5 input owner");
            // Full F5 pointer chain submitted by the input check; here final
            // native adapter receives explicit requests against changed facts.
            long session = (long)Get(host, "Session");
            foreach (Action invalid in new Action[] { () => Main.dayTime = false, () => Main.eclipse = true,
                () => { Main.invasionType = 1; Main.invasionDelay = 0; Main.invasionSize = 100; }, () => { Main.npc[8] = Npc(8,368,0,200); Main.npc[8].hide = true; }, () => Main.npc = null })
            {
                var table = Main.npc; invalid();
                var result = (MerchantTestReceipt)Call(port, "Execute", new MerchantTestRequest(session));
                Require(result.Outcome != GameOperationOutcome.Succeeded && calls == 0, "final native gate rejects invalid world before invocation");
                Main.npc = table; Main.netMode = 0; Main.dayTime = true; Main.eclipse = false; Main.invasionType = 0; Main.npc[8] = null;
            }
            Call(host, "RequestMerchant"); update(); for (int i = 0; i < 20; i++) update();
            Require(calls == 1 && feature.Result.Outcome == GameOperationOutcome.Succeeded && ((TravellingMerchantDirection)Get(host, "Merchant")).Visible, "one operation result enters ordinary NPC observation, no injected render target");
            Require(feature.Result.Message == "旅商已到访。", "confirmed native result contains only the arrival message");
            Call(host, "RequestMerchant"); update(); Require(calls == 1 && feature.Result.Outcome == GameOperationOutcome.Rejected, "existing active target never refreshes shop");
            Main.npc[8] = null; Set(port, "spawn", (Action)(() => calls++)); Call(host, "RequestMerchant"); update(); update(); Require(calls == 2 && feature.Result.Outcome == GameOperationOutcome.Unconfirmed, "empty result is unconfirmed without retry");
            Require(feature.Result.Message == "已尝试召唤，无法确认旅商是否到访；不会自动重试。", "unconfirmed native result never uses the confirmed arrival message");
            Set(port, "spawn", (Action)(() => { calls++; throw new InvalidOperationException(); })); Call(host, "RequestMerchant"); update(); update(); Require(calls == 3 && feature.Result.Outcome == GameOperationOutcome.Failed, "exception is terminal with possible partial native side effects");
            Require(feature.Result.Message == "召唤出错，结果未确认；不会自动重试。", "thrown operation preserves uncertainty about partial results");
            int previousMode = Main.netMode, previousConnection = Netplay.Connection.State;
            try
            {
                Main.netMode = 1; Netplay.Connection.State = 10; update();
                Call(Get(shell, "State"), "RestoreVisible");
                Require(GetOptional(host, "SummonReason") == null && (bool)Get(shell, "CanExecuteMerchantInput"), "connected client has no mode-only UI or final input refusal");
                Set(port, "spawn", (Action)(() => { calls++; Main.npc[8] = Npc(8, 368, 0, 2500); }));
                Call(host, "RequestMerchant"); Call(host, "RequestMerchant"); update();
                for (int i = 0; i < 20; i++) update();
                Require(calls == 4 && feature.Result.Outcome == GameOperationOutcome.Unconfirmed &&
                    feature.Result.Message == "已尝试召唤，无法确认旅商是否到访；不会自动重试。",
                    "two pending clicks invoke vanilla once; a client-local merchant cannot confirm server arrival or trigger retry");
                Call(host, "RequestMerchant"); update();
                Require(calls == 4 && feature.Result.Outcome == GameOperationOutcome.Rejected, "connected existing merchant still prevents shop refresh");
                Main.npc[8] = null;
                foreach (Action invalid in new Action[] { () => Main.dayTime = false, () => Main.eclipse = true,
                    () => { Main.invasionType = 1; Main.invasionDelay = 0; Main.invasionSize = 100; } })
                {
                    invalid();
                    var result = (MerchantTestReceipt)Call(port, "Execute", new MerchantTestRequest((long)Get(host, "Session")));
                    Require(result.Outcome == GameOperationOutcome.Rejected && calls == 4, "connected client preserves concrete native world gates");
                    Main.dayTime = true; Main.eclipse = false; Main.invasionType = 0;
                }
            }
            finally { Main.netMode = previousMode; Netplay.Connection.State = previousConnection; Main.npc[8] = null; update(); }
        }
    }
}
