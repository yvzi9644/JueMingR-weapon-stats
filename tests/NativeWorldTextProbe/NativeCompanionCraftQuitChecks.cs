using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Companions;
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
                    if (scenario == QuitCase.Approval) body = RejoinHistoricalProfile(host, archive, id, body);
                    NativeCompanionCraftWireChecks.RunCraftQuit(host, Main.LocalPlayer, body, scenario, lateReply =>
                    {
                        string playerPath = Main.ActivePlayerFileData.Path;
                        Require(Main.netMode == 1 && !Main.gameMenu && !File.Exists(playerPath),
                            "the original exit starts from a fresh isolated multiplayer client state");
                        // IngameOptions sets these before the player's Save and Quit call.
                        Main.menuMode = 10;
                        Main.gameMenu = true;
                        afterSeal = lateReply;
                        if (scenario == QuitCase.ReplacedPrimary)
                        {
                            Netplay.Connection.Socket = new CombatSocket();
                            Call(host, "EndNativeWorld", false);
                            return;
                        }
                        if (scenario == QuitCase.SessionEnd || scenario == QuitCase.UpdateAfterEof)
                        {
                            Netplay.Connection.State = 0;
                            Netplay.Connection.PendingTermination = true;
                            if (scenario == QuitCase.UpdateAfterEof)
                            {
                                Main.gameMenu = false;
                                Call(host, "Update", 0UL);
                                Require(!(bool)Call(host, "ArchiveIdentityCurrent") && (bool)Get(Call(host, "Owned", body), "RetiringForOwner"),
                                    "EOF blocks new work while the original queued prefix outlives the first 96 frames");
                                Main.gameMenu = true;
                            }
                            Call(host, "OnSessionEnded");
                            Require(!(bool)Call(host, "ArchiveIdentityCurrent"), "direct session end retires the original archive");
                            return;
                        }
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

        private static Player RejoinHistoricalProfile(object host, object archive, Guid id, Player body)
        {
            var actor = Call(host, "Owned", body);
            body.inventory[45] = new Item(ItemID.Damselfish) { stack = 19 };
            body.armor[0] = new Item(ItemID.IronHelmet);
            body.statLifeMax = body.statLifeMax2 = 180;
            Call(host, "CaptureActorState", actor, null, 1UL << 45);
            Require((bool)Call(host, "Recall", id), "close the source activation with its pre-existing deposit evidence");
            NativeQuickItemChecks.Until(() =>
            {
                Call(host, "Update", 0UL);
                return !(bool)Call(host, "IsJoined", id);
            });
            var old = (CompanionProfile)Call(host, "Find", id);
            void Check(Player p) => Require(p.inventory[45].type == ItemID.Damselfish && p.inventory[45].stack == 19 &&
                p.armor[0].type == ItemID.IronHelmet && p.statLifeMax == 180, "stored fish, equipment and permanent life survive");
            Require(old.FishingDepositUnconfirmedSlots == 1UL << 45 && !old.CraftResultUnconfirmed &&
                (bool)Call(host, "HasUnconfirmedStorage", id), "ordinary v8 body has only slot 45 outstanding");
            Check((Player)Call(host, "GetBody", id));
            NativeCompanionCraftWireChecks.VerifyArchiveReopen(archive, old, Check, reopenRoot: Terraria.Program.SavePath);
            Require(ReferenceEquals(old, Call(host, "Find", id)) && (bool)Call(host, "Join", id) &&
                (bool)Call(host, "CanTransfer", id), "read-only preview leaves the original revision joinable");
            body = (Player)Call(host, "GetBody", id);
            Check(body);
            actor = Call(host, "Owned", body);
            body.inventory[45].stack++;
            Require(!(bool)Call(host, "CanStoreFishSource", actor, 45), "a new same-type catch cannot automatically resend the old stack");
            body.inventory[45].stack--;
            var gesture = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true);
            bool Click(int slot, string button = "Left") =>
                (bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, slot, Enum.Parse(gesture, button));
            Item oldFish = body.inventory[45];
            bool OwnerClick(int slot)=>(bool)Call(host,"ItemGesture",id,true,CompanionInventoryArea.Inventory,slot,Enum.Parse(gesture,"Left"));
            Require(Click(45),"start reversible old fish cursor");
            Call(host,"CancelItemGesture");
            Require(ReferenceEquals(body.inventory[45],oldFish) && !(bool)Call(host,"CanStoreFishSource",actor,45),
                "cancellation does not mutate either the old stack or its veto");
            var owner=Main.ActivePlayerFileData.Player;
            Require(owner.inventory[38].IsAir && owner.inventory[39].IsAir && Click(45) && OwnerClick(38) &&
                OwnerClick(38) && OwnerClick(39) && OwnerClick(39) && Click(45) && owner.inventory[39].IsAir &&
                !(bool)Call(host,"CanStoreFishSource",actor,45),"owner-only middle edit preserves the old stack across both handoffs");
            oldFish=body.inventory[45];
            Require(Click(45) && Click(44) && body.inventory[45].IsAir && body.inventory[44].stack == 19 &&
                !ReferenceEquals(body.inventory[44], oldFish), "active inventory draft really commits a new object");
            body.inventory[44].stack++;
            body.inventory[43] = new Item(ItemID.Damselfish);
            Require(!(bool)Call(host, "CanStoreFishSource", actor, 44) && (bool)Call(host, "CanStoreFishSource", actor, 43),
                "only the mixed 19+1 stack remains ineligible after the draft commits");
            body.inventory[44].stack--;
            Require(Click(44, "Right") && Click(43) && body.inventory[44].stack == 18 && body.inventory[43].stack == 2 &&
                !(bool)Call(host, "CanStoreFishSource", actor, 44) && !(bool)Call(host, "CanStoreFishSource", actor, 43),
                "split and merge retain the actual two receivers");
            body.inventory[43].stack--;
            Require(Click(43) && Click(44) && Click(44) && Click(45) && !(bool)Call(host, "CanStoreFishSource", actor, 45),
                "recombined old quantity stays excluded back in its original slot");
            Check(body);
            Call(host, "CaptureActorState", actor, null, null);
            var recovered = (CompanionProfile)Get(actor, "Profile");
            Require(recovered.FishingDepositUnconfirmedSlots == 0 && recovered.DataEpoch == old.DataEpoch &&
                recovered.OwnerId == old.OwnerId && recovered.Id == old.Id, "only the ready activation retires the old evidence");
            NativeCompanionCraftWireChecks.WaitForArchive(archive, recovered);
            NativeCompanionCraftWireChecks.VerifyArchiveReopen(archive, recovered, Check, reopenRoot: Terraria.Program.SavePath);
            // The original equal-value second cell is not written. It
            // stays independent while the old 19 ends in the first cell.
            Terraria.UI.ItemSorting.SetupWhiteLists();
            for(int i=0;i<58;i++)if(i!=45)body.inventory[i]=new Item();
            body.selectedItemState.Select(8);
            int cap=body.inventory[45].maxStack;
            body.inventory[0]=new Item(ItemID.Damselfish){stack=cap-19};
            var untouched=body.inventory[1]=new Item(ItemID.Damselfish){stack=19};
            var operation=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionBulkOperation",true);
            Require((bool)Call(host,"BulkItems",id,CompanionInventoryArea.Inventory,Enum.Parse(operation,"Sort")) &&
                body.selectedItem!=0 && ReferenceEquals(untouched,body.inventory[1]) && body.inventory[0].stack==cap && body.inventory[45].IsAir &&
                !(bool)Call(host,"CanStoreFishSource",actor,0) && (bool)Call(host,"CanStoreFishSource",actor,1),
                "real bulk sort folds the equal unwritten alias into the actual receiver only");
            Console.WriteLine("PASS offline storage recovery v8 slot 45 Damselfish x19, preview, join, re-save and reopen.");
            return body;
        }

        internal static byte[] StageFish(object host, object actor, Player body)
        {
            // Isolate receiver ordering by injecting the post-send boundary.
            // VerifyStorageWire separately exercises the real 5/85 writer.
            var line = Get(actor, "FishingLine");
            var state = GetOptional(line, "Storage") ?? Activator.CreateInstance(
                host.GetType().GetNestedType("CompanionFishStorage", BindingFlags.NonPublic), true);
            Set(line, "Storage", state);
            var type = host.GetType().GetNestedType("FishSource", BindingFlags.NonPublic);
            var source = Activator.CreateInstance(type, true);
            Item fish = body.inventory[45] = new Item(ItemID.Damselfish) { stack = 19 };
            Set(source, "Item", fish);
            Set(source, "Slot", 45);
            Set(source, "Type", fish.type);
            Set(source, "Stack", 19);
            var sources = Array.CreateInstance(type, 1);
            sources.SetValue(source, 0);
            Call(host, "PrepareFishDeposit", actor, state, sources);
            var staged = (CompanionProfile)Get(actor, "Profile");
            NativeCompanionCraftWireChecks.WaitForArchive(Get(host, "profiles"), staged);
            Require(staged.FishingDepositUnconfirmedSlots == 1UL << 45 && body.inventoryChestStack[45],
                "the isolated original source is durably held before admitting a reply");
            Set(state, "Sent", true);
            return NativeCompanionFishingLineChecks.Reply(body.whoAmI, 45, ItemID.Damselfish, 7);
        }

        internal static void CheckFishTimeout(object host, object actor, Player body, object connection)
        {
            var reply = StageFish(host, actor, body);
            var storage = Get(Get(actor, "FishingLine"), "Storage");
            Set(storage, "RequestedAt", unchecked(Main.GameUpdateCount - 600u));
            NativeCompanionCraftWireChecks.QueueOrdinaryFrames(connection, 97);
            Call(host, "PumpConnection", actor);
            Require(body.inventoryChestStack[45] && (int)Get(connection, "BufferedReceiveCount") == 1,
                "the normal deadline freezes the original prefix and spends at most 96 frames");
            var moved = body.inventory[44] = body.inventory[45];
            var replacement = body.inventory[45] = new Item(ItemID.Damselfish) { stack = 19 };
            Call(connection, "ReceiveRelay", reply);
            Call(host, "PumpConnection", actor);
            var profile = (CompanionProfile)Get(actor, "Profile");
            Require(body.inventory[45].stack == 19 && !body.inventoryChestStack[45] && !body.IsStackingItems() &&
                (ulong)Get(storage, "ExpiredSlots") == 1UL << 45 && profile.FishingDepositUnconfirmedSlots == 0 &&
                (bool)Call(host, "CanTransfer", profile.Id) && ReferenceEquals(body.inventory[44], moved) && moved.stack == 19 &&
                !(bool)Call(host, "CanStoreFishSource", actor, 44) && (bool)Call(host, "CanStoreFishSource", actor, 45),
                "the sealed prefix unlocks the bag and excludes only the moved original from automatic storage");
            Call(connection, "ReceiveRelay", reply);
            Call(host, "PumpConnection", actor);
            Require(ReferenceEquals(body.inventory[45], replacement) && replacement.stack == 19,
                "a delayed id5 cannot overwrite a replacement with identical net state");
            var notice=Call(host,"PendingFishNotice");
            Require(notice!=null && (Guid)Get(notice,"Profile")==profile.Id && (string)Get(notice,"Name")==profile.Name &&
                ((string)Get(notice,"Message")).Contains("核对背包和箱子"),"archive mark cleared without consuming the offline notice");
            Call(host,"NotifyFishUnconfirmed",actor);
            Call(host,"FishNoticeDisplayed",notice);
            var refreshed=Call(host,"PendingFishNotice");
            Require(!ReferenceEquals(notice,refreshed) && (int)Get(refreshed,"Count")==2,
                "a stale draw cannot consume the newer equal-text event");
            Call(host,"FishNoticeDisplayed",refreshed);
            Require(Call(host,"PendingFishNotice")==null && ReferenceEquals(body.inventory[45],replacement) &&
                !(bool)Call(host,"CanStoreFishSource",actor,44),"consuming a notice does not settle the deposit");
            Console.WriteLine("PASS fish storage live timeout with frozen receive prefix and identical replacement.");
        }

        private static int spawnPackets;
        private static bool declineSpawn;
        private static void ObserveSpawnPacket(object __instance,byte[] __0)
        {
            if(__0[2]!=MessageID.PlayerSpawn)return;
            spawnPackets++;
            if(declineSpawn)Call(__instance,"Disconnect","隔离复活拒发");
        }

        internal static void CheckRevive(object host,object actor,object connection,Player body,QuitCase scenario,
            System.Collections.Generic.List<byte[]> sent,Harmony wire)
        {
            var profile=(CompanionProfile)Get(actor,"Profile");
            var settings=profile.Behavior;
            settings.AutoRespawn=false;
            Require((bool)Call(host,"SetBehavior",profile.Id,settings),"turn off automatic revival before death");
            body.KillMe(Terraria.DataStructures.PlayerDeathReason.ByCustomReason("隔离复活回包"),999,0);
            body.respawnTimer=0;
            Require(body.dead && (bool)Get(actor,"DeathObserved"),"actual death opens the original manual action");
            bool ended=scenario==QuitCase.ReviveEnded;
            bool accepted=scenario==QuitCase.ReviveAccepted;
            if(ended)
            {
                NativeCompanionCraftWireChecks.QueueOrdinaryFrames(connection,193);
                Call(connection,"Disconnect","隔离复活前断线");
            }
            spawnPackets=0;
            declineSpawn=scenario==QuitCase.ReviveRefused;
            wire.Patch(AccessTools.Method(connection.GetType(),"TrySend"),
                prefix:new HarmonyMethod(typeof(NativeCompanionCraftQuitChecks),nameof(ObserveSpawnPacket)));
            var state=new object[]{profile.Id,null,null};
            Require((bool)Call(host,"ManualReviveState",state) && (bool)state[1]==!ended,
                "button admission agrees with transport before spawn");
            sent.Clear();
            bool Revive()=>(bool)Call(host,"TryManualRevive",profile.Id,(long)Get(host,"CreationSessionToken"),
                (long)Get(actor,"Generation"),profile.DataEpoch,body);
            Require(Revive()==accepted && body.dead==ended && (bool)Get(actor,"DeathObserved")==ended &&
                !Revive() && spawnPackets==(ended?0:1) && sent.FindAll(p=>p[2]==MessageID.PlayerSpawn).Count==(accepted?1:0),
                "one 12 at most, accepted only by this actor transport, no automatic local replay "+scenario);
            Console.WriteLine("PASS revive "+scenario+" dead="+body.dead+" attempts="+spawnPackets);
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
