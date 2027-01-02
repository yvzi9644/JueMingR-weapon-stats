using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Fishing;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionFishingLineChecks
    {
        private static bool isolateBiteRandom;
        private static int consumeSeed;
        private static Player skipPullOnce;
        private static int skippedPulls;

        private static bool SkipCosmetic() => false;

        private static void BaitRandomBefore(out UnifiedRandom __state)
        {
            __state = null;
            if (!isolateBiteRandom) return;
            __state = Main.rand;
            Main.rand = new UnifiedRandom(consumeSeed);
        }

        private static Exception BaitRandomAfter(UnifiedRandom __state, Exception __exception)
        {
            if (__state != null) Main.rand = __state;
            return __exception;
        }

        private static bool SkipFirstNativePull(Player __instance, Item __0, ref bool __result)
        {
            if (!ReferenceEquals(__instance, skipPullOnce) || __0.fishingPole <= 0) return true;
            skipPullOnce = null;
            skippedPulls++;
            __result = false;
            return false;
        }

        internal static void Run(object context) => Run(context, false);
        internal static void Run(object context, bool siteOnly) => RunCore(context, siteOnly, false, false);
        internal static void RunOrdinary(object context) => RunCore(context, false, true, false);
        internal static void RunEchoes(object context) => RunCore(context, false, false, true);

        private static void RunCore(object context, bool siteOnly, bool ordinary, bool echoes)
        {
            NativeFishingChecks.InitializeNativeEnvironment();
            Terraria.UI.ItemSorting.SetupWhiteLists();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            var input = Get(context, "Input");
            var hooks = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks", true);
            var failure = AccessTools.Property(hooks, "FishingUnavailable").GetValue(null);
            Require(failure == null, "AI native fishing hooks installed: " + failure);

            var audit = new Harmony("JueMingR.Tests.CompanionFishingLine");
            foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning" })
                audit.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                    prefix: new HarmonyMethod(typeof(NativeCompanionFishingLineChecks), nameof(SkipCosmetic)));
            // Headless runs do not own the camera's transition renderer.
            // Spawn, positions, equipment and subsequent body updates stay native.
            audit.Patch(AccessTools.Method(typeof(Main), nameof(Main.StartCameraTransitionForPlayerTeleport)),
                prefix: new HarmonyMethod(typeof(NativeCompanionFishingLineChecks), nameof(SkipCosmetic)));
            // The CPU fixture has no lighting renderer. Keep native hostile
            // projectile motion, terrain collision, hits and retirement.
            audit.Patch(AccessTools.Method(typeof(Lighting), nameof(Lighting.AddLight),
                new[] { typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) }),
                prefix: new HarmonyMethod(typeof(NativeCompanionFishingLineChecks), nameof(SkipCosmetic)));
            audit.Patch(AccessTools.Method(typeof(Player), "ItemCheck_CheckFishingBobber_ConsumeBait"),
                prefix: new HarmonyMethod(typeof(NativeCompanionFishingLineChecks), nameof(BaitRandomBefore)),
                finalizer: new HarmonyMethod(typeof(NativeCompanionFishingLineChecks), nameof(BaitRandomAfter)));
            audit.Patch(AccessTools.Method(typeof(Player), "ItemCheck_PullFishingBobbers"),
                prefix: new HarmonyMethod(typeof(NativeCompanionFishingLineChecks), nameof(SkipFirstNativePull)) { priority = Priority.First });
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            var previousScene = Main.PlayerSceneMetrics;
            var human = Main.LocalPlayer;
            var previousChest = Main.chest[0];
            bool questFinished = Main.anglerQuestFinished;
            var questNames = Main.anglerWhoFinishedToday.ToArray();
            try
            {
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
                Main.leftWorld = Main.topWorld = 0;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.bottomWorld = Main.maxTilesY * 16;
                Main.spawnTileX = 40;
                Main.spawnTileY = 43;
                NativeCompanionCoreLifecycleChecks.PrepareHuman();
                NativeToolExecutionChecks.Reset(context, Get(context, "Tools"), input, ItemID.WoodFishingPole, 0, 0);
                for (int x = 44; x < 74; x++)
                    for (int y = 42; y <= 60; y++)
                    {
                        var tile = Main.tile[x, y];
                        tile.ClearEverything();
                        if (y >= 44 && y < 60) tile.liquid = 255;
                        if (y == 60) NativeToolsChecks.Tile(x, y, TileID.Stone);
                    }
                var a = Create(host, context, "钓鱼原生甲", new FishingOptions(equipment: true, storeMode: echoes ? 0 : 1, filterMode: 2));
                var b = Create(host, context, "钓鱼原生乙", new FishingOptions());
                var first = (Player)Call(host, "GetBody", a.Id);
                var second = (Player)Call(host, "GetBody", b.Id);
                string worldComparison = Environment.GetEnvironmentVariable("JUEMINGR_R6_WORLD_CASE");
                if (worldComparison != null)
                {
                    Require(Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_SITE_COMPARISON") != null &&
                        Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") == null,
                        "the isolated diagnostic cannot qualify the formal whole task scope");
                    if (worldComparison == "chest-death")
                        NativeCompanionResourceTaskChecks.Run(context, host, human, first, () => Step(context, input, first, second), chestRevival: true);
                    else
                        NativeCompanionWorldRepairChecks.Run(context, host, human, first, second,
                            () => Step(context, input, first, second), worldComparison);
                    return;
                }
                first.Bottom = second.Bottom = human.Bottom;
                first.velocity = second.velocity = Vector2.Zero;
                int humanSlot = human.whoAmI;
                human.inventory[54].SetDefaults(ItemID.TruffleWorm);
                SeedRod(first);
                SeedRod(second);
                if(!echoes)
                {
                    var loanActor=Call(host,"Owned",first);
                    for(int source=48;source<=49;source++)
                    {
                        Item hat=first.inventory[source]=new Item(ItemID.AnglerHat);
                        Require(first.armor[0].IsAir,"real loan starts with empty head");
                        Call(host,"UpdateFishingGear",loanActor,true,0);
                        Require(ReferenceEquals(first.armor[0],hat) && first.inventory[source].IsAir,"borrow headgear from "+source);
                        Require(first.GetItem(new Item(ItemID.Bass),new GetItemSettings(NoText:true,NoSound:true)).IsAir &&
                            first.inventory[49].type==ItemID.Bass,"actual GetItem fills the last legal slot");
                        Item bass=first.inventory[49];
                        Require((bool)Call(host,"RestoreFishingGear",loanActor,true,false) && first.armor[0].IsAir &&
                            first.inventory.Take(50).Count(item=>ReferenceEquals(item,hat))==1 && ReferenceEquals(first.inventory[49],bass),
                            "loan "+source+" returns the actual hat beside the original catch");
                        first.inventory[49]=new Item();
                        first.inventory[Array.IndexOf(first.inventory,hat)]=new Item();
                    }
                }
                first.inventory[10].SetDefaults(ItemID.SonarPotion);
                first.inventory[10].stack = 2;
                first.inventory[11].SetDefaults(ItemID.FishingPotion);
                first.inventory[12].SetDefaults(ItemID.AnglerEarring);
                var earring = first.inventory[12];
                var oldWear = first.armor[4];
                first.armor[0].SetDefaults(ItemID.CopperHelmet);
                var oldHead = first.armor[0];
                first.armor[10].SetDefaults(ItemID.DivingHelmet);
                var vanityHat = first.armor[10];
                first.inventory[13].SetDefaults(ItemID.AnglerHat);
                var backpackHat = first.inventory[13];
                second.Loadouts[1].Armor[3].SetDefaults(ItemID.AnglerEarring);
                var loadoutEarring = second.Loadouts[1].Armor[3];
                first.inventory[14].SetDefaults(ItemID.Bass);
                first.inventory[14].stack = 3;
                first.inventory[15].SetDefaults(ItemID.Bass);
                first.inventory[15].favorited = true;
                var mouse = Main.mouseItem;
                var snapshot = Main.clientPlayer;
                Require((bool)Call(host, "TrySwitchCompanionLoadout", b.Id, 1), "manual actor II command admitted");

                var chest = MakeChest();
                for (int i = 0; i < 8; i++) Step(context, input, first, second);
                MeasureStableLines(context, input, first, second, active: false);
                if (echoes)
                {
                    NativeCompanionFishingNpcChecks.Inland(first, second,
                        () => VerifyFishingEchoes(context, host, input, first, second, a));
                    return;
                }
                if (ordinary)
                {
                    // Chum AI creates both flying and floating gore directly.
                    for (int i = 0; i < Main.gore.Length; i++)
                        if (Main.gore[i] == null) Main.gore[i] = new Gore();
                    foreach (var body in new[] { first, second })
                    {
                        var profile = (CompanionProfile)Get(Call(host,"Owned",body),"Profile");
                        body.inventory[17].SetDefaults(ItemID.ChumBucket);
                        body.inventory[17].stack = 3;
                        Require((bool)Call(host,"SetFishingControl",profile.OwnerId,profile.Id,CompanionSetting.FishingChum,1),
                            "real per-actor automatic chum preference accepted");
                    }
                }
                Require((bool)Call(host, "SetFishing", a.OwnerId, a.Id, true) &&
                    (bool)Call(host, "SetFishing", b.OwnerId, b.Id, true), "two public fishing commands admitted");
                Projectile firstBobber = null, secondBobber = null;
                for (int i = 0; i < 420 && (firstBobber == null || secondBobber == null); i++)
                {
                    if (ordinary) Main.instance.ChumBucketProjectileHelper.OnPreUpdateAllProjectiles();
                    Step(context, input, first, second);
                    firstBobber = WetBobber(first);
                    secondBobber = WetBobber(second);
                }
                Require(firstBobber != null && secondBobber != null, "two independent native rod uses each reach real liquid: " +
                    DescribeCast(host, first) + " / " + DescribeCast(host, second));
                Require(second.CurrentLoadoutIndex == 1 && ReferenceEquals(second.armor[3], loadoutEarring) &&
                    human.CurrentLoadoutIndex == 0 && ReferenceEquals(Main.clientPlayer, snapshot), "actor native loadout swap preserves human selection and clone");
                Require(first.armor.Any(item => ReferenceEquals(item, earring)) && first.inventory[10].stack == 1 &&
                    first.FindBuffIndex(BuffID.Sonar) >= 0 && first.inventory[11].type == ItemID.FishingPotion,
                    "active loadout applies the actual loan and QuickBuff alone grants actor's permitted sonar");
                Require(ReferenceEquals(first.armor[0],backpackHat) && ReferenceEquals(first.inventory[13],oldHead) &&
                    ReferenceEquals(first.armor[10],vanityHat),
                    "native fishing equips the backpack hat in the functional slot and leaves ordinary vanity unchanged. Observed armor0=" + first.armor[0].type +
                    " inventory13=" + first.inventory[13].type + " vanity=" + first.armor[10].type + " expected=" + backpackHat.type +
                    " loans=" + string.Join(",", ((IEnumerable)Get(Get(Get(Call(host,"Owned",first),"FishingLine"),"Gear"),"Loans")).Cast<object>().Select(loan => Get(loan,"BorrowedType") + "@" + Get(loan,"WearSlot"))));
                Require(first.GetFishingConditions().BaitItemType == ItemID.Worm && human.GetFishingConditions().BaitItemType == ItemID.TruffleWorm,
                    "actual native bait lookup excludes only the actor's Truffle Worm and retains earlier native bait slots");
                MeasureStableLines(context, input, first, second, active: true);
                CheckFishingPower(host, a.Id, human, first, firstBobber);
                if (ordinary)
                {
                    Main.instance.ChumBucketProjectileHelper.OnPreUpdateAllProjectiles();
                    int debit = 6 - first.inventory[17].stack - second.inventory[17].stack;
                    var chum = Main.projectile.Where(q => q.active && q.type == ProjectileID.ChumBucket).ToArray();
                    Require(debit == 1 && chum.Length == 1 && chum[0].wet &&
                        chum[0].owner == (first.inventory[17].stack == 2 ? first : second).whoAmI,
                        "two first casts at the same pond use one real bucket from its projectile owner, debit=" + debit +
                        " native projectiles=" + chum.Length + " casts " + DescribeCast(host, first) + " / " + DescribeCast(host, second));
                    firstBobber = VerifyNearbyCapture(host, first, second, () => Step(context,input,first,second), firstBobber, earring);
                    Require(first.inventory[17].stack + second.inventory[17].stack == 5, "a net recast does not spend a second bucket");
                }

                Call(host, "SetFishingPage", a.OwnerId, a.Id);
                PopupText.sonarText = 0;
                PopupText.popupText[0].sonar = PopupText.popupText[0].active = true;
                PopupText.popupText[0].lifeTime = 60;
                DefineBite(firstBobber, ItemID.Bass);
                for (int i = 0; i < 8; i++) Step(context, input, first, second);
                Require(firstBobber.ai[0] == 0 && first.inventory[55].stack == 30, "actor's fishing page pauses native pull without cancelling the live line");
                Call(host, "SetFishingPage", Guid.Empty, Guid.Empty);
                int oldKey = (int)firstBobber.key;
                int secondKey = (int)secondBobber.key;
                for (consumeSeed = 0; new UnifiedRandom(consumeSeed).NextFloat() * (1f + first.inventory[55].bait / 6f) >= 1f; consumeSeed++) { }
                isolateBiteRandom = true;
                NativeChestFavoriteInputChecks.SetMarks(context, chest, true, 0, 1);
                try
                {
                    skippedPulls = 0;
                    skipPullOnce = first;
                    for (int i = 0; i < 24 && skippedPulls == 0; i++) Step(context, input, first, second);
                    Require(skippedPulls == 1 && firstBobber.ai[0] == 0 && first.inventory[55].stack == 30 &&
                        chest.item.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) == 1,
                        "one definitively skipped native pull leaves the exact live line, bait and chest untouched");
                    for (int i = 0; i < 280 && chest.item.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) != 5; i++)
                        Step(context, input, first, second);
                }
                finally
                {
                    isolateBiteRandom = false; skipPullOnce = null;
                    NativeChestFavoriteInputChecks.SetMarks(context, chest, false, 0, 1);
                }
                Require(chest.item[0].stack == 5 && chest.item[1].IsAir,
                    "automatic storage appended the real catch to a marked stack without occupying the adjacent blank");
                Require(chest.item.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) == 5 &&
                    first.inventory[15].stack == 1 && first.inventory[14].IsAir,
                    "actual native pull grants one Bass and nearby native chest stack moves it and old unprotected stock: " +
                    "chest=" + chest.item.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) +
                    " inventory=" + String.Join(",", first.inventory.Select((x, i) => new { x, i })
                        .Where(entry => entry.x.type == ItemID.Bass).Select(entry => entry.i + "=" + entry.x.stack)) +
                    " bait=" + first.inventory[55].stack + " qualified=" + Get(Get(Call(host, "Owned", first), "FishingLine"), "Confirmed") +
                    " storage=" + (GetOptional(Get(Call(host, "Owned", first), "FishingLine"), "Storage") != null) +
                    " chestLocked=" + chest.IsLockedOrInUse() +
                    " oldActive=" + (firstBobber.active && (int)firstBobber.key == oldKey) + " " + DescribeCast(host, first));
                Require(first.inventory[55].stack == 29 && first.inventory[54].type == ItemID.TruffleWorm && first.inventory[54].stack == 2 &&
                    human.inventory[54].type == ItemID.TruffleWorm && second.inventory[55].stack == 30 &&
                    secondBobber.active && (int)secondBobber.key == secondKey, "only first actor's correct native bait stack and line were consumed");
                Require(PopupText.sonarText == 0 && PopupText.popupText[0].active, "original AI projectile retirement preserves the human sonar cursor");
                for (int i = 0; i < 240 && WetBobber(first) == null; i++) Step(context, input, first, second);
                var replacement = WetBobber(first);
                Require(replacement != null && (int)replacement.key != oldKey, "one native replacement cast reaches the retained pond");
                if (ordinary)
                {
                    VerifyWaterAndStop(context, host, input, human, first, second, a, replacement, earring, oldWear);
                    NativeCompanionFishingOpeningChecks.Run(context, host, input, first, second, a, b);
                    // Extra catches consume real simulation time and RNG. Keep
                    // them out of the fixed no-bite defense measurement.
                    Require((bool)Call(host,"Recall",a.Id),"retire first angler before independent loan fixture");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);return !(bool)Call(host,"IsJoined",a.Id);});
                    var loan = Create(host,context,"钓鱼借装",new FishingOptions(equipment:true,storeMode:1,filterMode:2));
                    var borrower = (Player)Call(host,"GetBody",loan.Id);
                    borrower.Bottom = human.Bottom;
                    borrower.velocity = Vector2.Zero;
                    SeedRod(borrower);
                    VerifyPickupLoan(host,loan,borrower,()=>Step(context,input,borrower,second));
                    return;
                }

                Main.anglerQuestFinished = true;
                Main.anglerWhoFinishedToday.Clear();
                Main.anglerWhoFinishedToday.Add(first.name);
                VerifyQuest(replacement, secondBobber);
                VerifyOtherActorKeepsPulling(context, input, host, first, second, a, replacement, secondBobber);
                VerifyStorageWire(context, input, host, first, second, replacement);
                VerifyManualQuestStock(context, input, host, first, second, a, chest);
                Require(Main.myPlayer == humanSlot && ReferenceEquals(Main.PlayerSceneMetrics, previousScene) &&
                    ReferenceEquals(Main.mouseItem, mouse), "native actor scene and input scopes restore the human's exact state");
                Require((bool)Call(host, "SetFishing", a.OwnerId, a.Id, false), "actor stop command admitted");
                for (int i = 0; i < 160 && (first.armor.Any(item => ReferenceEquals(item, earring)) || OwnedBobber(first) != null); i++)
                    Step(context, input, first, second);
                Require(OwnedBobber(first) == null && ReferenceEquals(first.inventory[12], earring) &&
                    ReferenceEquals(first.armor[4], oldWear) && ReferenceEquals(first.armor[0],oldHead) &&
                    ReferenceEquals(first.inventory[13],backpackHat) && ReferenceEquals(first.armor[10],vanityHat),
                    "ordinary stop retires the native bobber and restores exact carried gear without changing vanity");
                Console.WriteLine("PASS AI fishing: two real wet casts, pause, one native pull/bait debit/fish, chest source, recast, separate quests, sonar and exact loadout return.");
                NativeCompanionFishingOpeningChecks.Run(context, host, input, first, second, a, b);
                if (siteOnly)
                {
                    NativeCompanionFieldSiteChecks.Run(context, host, human, first, second,
                        () => Step(context, input, first, second), fieldChat: false);
                    return;
                }
                NativeCompanionTasksChecks.Run(context, host, input, human, first, second, () => Step(context, input, first, second));
                NativeCompanionDukeTaskChecks.Run(host, human, first, () => Step(context,input,first,second));
                NativeCompanionGoalChecks.Run(host, a, first, () => Step(context, input, first, second));
                NativeCompanionChatChecks.Run(host, human, first, a, () => Step(context, input, first, second));
                NativeCompanionChatBudgetChecks.Run(host, first, a, () => Step(context, input, first, second));
                NativeCompanionWorldMemoryRuntimeChecks.Run(host,human,first,a,() => Step(context,input,first,second));
                NativeCompanionCommandSemanticsChecks.Run(host,human,first,a,() => Step(context,input,first,second));
                NativeCompanionFieldSiteChecks.Run(context, host, human, first, second, () => Step(context, input, first, second));
                NativeCompanionWorldRepairChecks.Run(context, host, human, first, second, () => Step(context, input, first, second));
                // Real death changes native body controls. Keep that scenario after the other original first-body checks.
                NativeCompanionGoalChecks.Run(host, a, first, () => Step(context, input, first, second), revivalOnly: true);
                NativeCompanionResourceTaskChecks.Run(context, host, human, first, () => Step(context, input, first, second), chestRevival: true);
            }
            finally
            {
                isolateBiteRandom = false;
                skipPullOnce = null;
                Main.chest[0] = previousChest;
                Main.anglerQuestFinished = questFinished;
                Main.anglerWhoFinishedToday.Clear();
                Main.anglerWhoFinishedToday.AddRange(questNames);
                audit.UnpatchAll(audit.Id);
            }
        }
        private static Projectile VerifyNearbyCapture(object host, Player body, Player other, Action step, Projectile original, Item earring)
        {
            var actor = Call(host,"Owned",body);
            var profile = (CompanionProfile)Get(actor,"Profile");
            var activity = Get(actor,"Fishing");
            var settings = profile.Behavior;
            var human = Main.LocalPlayer;
            var previous = Main.npc[0];
            var texture = Terraria.GameContent.TextureAssets.Item[ItemID.BugNet];
            try
            {
                // The CPU fixture supplies a 24px Item.GetDrawHitbox. Use the
                // same synthetic asset readiness for the geometry cache. Both
                // the melee phases and CatchNPC are the native implementation.
                Terraria.GameContent.TextureAssets.Item[ItemID.BugNet] = NativeTargetMotionInputChecks.CpuTexture(24,24);
                var critter = Main.npc[0] = new NPC { whoAmI = 0, active = true, life = 5, lifeMax = 5,
                    type = NPCID.Bunny, friendly = true, width = 28, height = 28, catchItem = ItemID.Bunny };
                var rod = body.HeldItem;
                var feet = body.Bottom;
                body.inventory[18].SetDefaults(ItemID.BugNet);
                critter.Center = body.Center + new Vector2(12,-8);
                for (int i = 0; i < 8; i++) step();
                Require(GetOptional(actor,"Capture") == null && critter.active && ReferenceEquals(rod,body.HeldItem),
                    "disabled capture never starts discovery");
                settings.AutoCaptureEnabled = settings.AttackEnabled = true;
                settings.Fishing = settings.Fishing.Change(5,1);
                Require((bool)Call(host,"SetBehavior",profile.Id,settings),"enable nearby capture and allow combat");
                critter.Center = body.Center + new Vector2(160,0);
                for (int i = 0; i < 16; i++) step();
                var capture = Get(actor,"Capture");
                if (AccessTools.Field(capture.GetType(),"Probes") != null)
                    Require((int)Get(capture,"Probes") <= 4 && (int)Get(capture,"Visits") <= Main.maxNPCs*4,
                        "at most one bounded nearby pass in four updates");
                Require(body.Bottom == feet && critter.active && ReferenceEquals(rod,body.HeldItem) && original.active,
                    "no movement or tool switch for a distant critter");
                critter.Center = body.Center + new Vector2(-14,-10);
                critter.catchItem = ItemID.Lavafly;
                for (int i = 0; i < 8; i++) step();
                Require(critter.active && ReferenceEquals(rod,body.HeldItem) && original.active,"ordinary net cannot take lava bait");
                critter.catchItem = ItemID.Bunny;
                DefineBite(original,ItemID.Bass);
                for (int i = 0; i < 8; i++) step();
                Require(original.active && original.ai[1] < 0 && critter.active && ReferenceEquals(rod,body.HeldItem),
                    "even a rejected bite awaiting release owns the rod ahead of the net");
                original.ai[1] = original.localAI[1] = original.localAI[2] = 0;
                settings.Fishing = settings.Fishing.Change(5,2);
                Require((bool)Call(host,"SetBehavior",profile.Id,settings),"restore the live fish filter");
                bool swung = false;
                for (int i = 0; i < 120 && critter.active; i++)
                {
                    step();
                    swung |= body.HeldItem.type == ItemID.BugNet && body.itemAnimation > 0;
                }
                Require(swung && !critter.active && body.Bottom == feet,
                    "one real stationary swing catches a nearby bunny while attacks are permitted, swing=" + swung);
                for (int i = 0; i < 360 && (!ReferenceEquals(body.HeldItem,rod) || WetBobber(body) == null); i++) step();
                Require(ReferenceEquals(Get(actor,"Fishing"),activity) && ReferenceEquals(body.HeldItem,rod) &&
                    WetBobber(body) != null && body.armor.Contains(earring) && body.inventory[55].stack == 30 &&
                    ReferenceEquals(human,Main.LocalPlayer) && GetOptional(Call(host,"Owned",other),"Capture") == null,
                    "same fishing activity and gear survive the net, restoring the rod without paying bait or borrowing another actor");
                settings.AutoCaptureEnabled = settings.AttackEnabled = false;
                Require((bool)Call(host,"SetBehavior",profile.Id,settings),"disable nearby capture");
                return WetBobber(body);
            }
            finally
            {
                Main.npc[0] = previous;
                Terraria.GameContent.TextureAssets.Item[ItemID.BugNet] = texture;
            }
        }

        private static void VerifyWaterAndStop(object context, object host, object input, Player human, Player first,
            Player second, CompanionProfile profile, Projectile bobber, Item earring, Item originalWear)
        {
            var actor = Call(host, "Owned", first);
            var activity = Get(actor, "Fishing");
            var line = Get(actor, "FishingLine");
            var memory = Get(host, "SharedWorldMemory");
            int key = (int)bobber.key;
            bool Live() => bobber.active && (int)bobber.key == key;
            void StepFrame() => Step(context, input, first, second);
            var oldPond = Get(activity, "Pond");
            var proof = (Rectangle)Get(oldPond, "ProofBounds");
            void NotifyLiquid(Point cell)
            {
                using (var stream = new System.IO.MemoryStream())
                using (var writer = new System.IO.BinaryWriter(stream))
                using (var reader = new System.IO.BinaryReader(stream))
                {
                    writer.Write((cell.X << 16) | cell.Y);
                    writer.Write((ushort)Main.tile[cell.X, cell.Y].liquid);
                    stream.Position = 0;
                    Call(memory, "MarkLiquidPages", reader, 1);
                }
            }
            NotifyLiquid(new Point(proof.Left - 1, proof.Top));
            for (int i = 0; i < 10; i++) StepFrame();
            Require(Live() && first.HeldItem.fishingPole > 0, "adjacent terrain notification does not cut the wet native line");
            var source = (Point)Get(oldPond, "Start");
            Main.tile[source.X, source.Y].liquid = 240;
            NotifyLiquid(source);
            for (int i = 0; i < 30; i++) StepFrame();
            Require(Live() && first.HeldItem.fishingPole > 0 && !ReferenceEquals(oldPond, Get(activity, "Pond")),
                "local liquid change remeasures original pond and keeps exact wet float");

            // Keep the owner on the same legal runway, away from the old float.
            human.position.X -= 112f;
            first.itemAnimation = first.itemTime = 12;
            Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, false), "public stop admits a busy native hand");
            bool waited = false, moved = false;
            for (int i = 0; i < 160 && !moved; i++)
            {
                bool pending = (bool)Get(line, "Ending");
                StepFrame();
                if (pending) Require(!first.controlLeft && !first.controlRight, "ordinary follow withheld before line/gear settlement");
                waited |= Live() && first.HeldItem.fishingPole > 0;
                moved = (first.controlLeft || first.controlRight) && !Live();
            }
            Require(waited && moved && !Live() && ReferenceEquals(first.inventory[12], earring) &&
                ReferenceEquals(first.armor[4], originalWear), "busy stop waits, native selection retires exact float and gear returns before ordinary follow");
            bool active = (bool)Call(host, "IsFishing", profile.OwnerId, profile.Id);
            bool following = ((CompanionProfile)Get(actor, "Profile")).Behavior.Follow;
            Console.WriteLine($"ORDINARY FISH STOP fishing={active} follow={following} moved={moved} bobber={Live()}");
            Require(!active && following, "public fishing stop leaves the same actor following with no active fishing session");
            human.position.X += 112f;
            first.Bottom = human.Bottom;
            first.velocity = Vector2.Zero;
            Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true), "restart ordinary cast on original bank");
            Projectile draining = null;
            for (int i = 0; i < 420 && draining == null; i++) { StepFrame(); draining = WetBobber(first); }
            Require(draining != null, "restart reaches real liquid before testing consumed stop");
            var chest = Main.chest[0];
            int BassTotal() => first.inventory.Where(i => i.type == ItemID.Bass).Sum(i => i.stack) +
                chest.item.Where(i => i.type == ItemID.Bass).Sum(i => i.stack);
            int before = BassTotal();
            int consumedKey = (int)draining.key;
            DefineBite(draining, ItemID.Bass);
            bool stoppedConsumed = false;
            BeforeProjectileUpdates = () =>
            {
                if (stoppedConsumed || !(bool)Get(line, "PullReceived")) return;
                Require(draining.active && (int)draining.key == consumedKey && draining.ai[0] >= 1 && BassTotal() == before,
                    "actual original ItemCheck consumed the reel, before any original fish grant");
                Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, false), "stop accepted during the already consumed reel");
                stoppedConsumed = true;
            };
            try
            {
                for (int i = 0; i < 180 && (!stoppedConsumed || (bool)Get(line, "Ending")); i++) StepFrame();
            }
            finally { BeforeProjectileUpdates = null; }
            Require(stoppedConsumed && !draining.active && BassTotal() == before + 1,
                "already consumed reel settles the same complete key and actual product exactly once after stop");
            Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true), "restart after consumed reel retires");
            draining = null;
            for (int i = 0; i < 420 && draining == null; i++) { StepFrame(); draining = WetBobber(first); }
            Require(draining != null, "restart reaches real liquid before draining the pond");
            int drainingKey = (int)draining.key;
            for (int x = 44; x < 74; x++)
                for (int y = 44; y < 60; y++) Main.tile[x, y].liquid = 0;
            Call(memory, "Mark", new Rectangle(44, 44, 30, 16), true);
            for (int i = 0; i < 180 && draining.active && (int)draining.key == drainingKey; i++) StepFrame();
            Require((!draining.active || (int)draining.key != drainingKey) && first.HeldItem.fishingPole == 0,
                "actual drained original pond orders a legal native selection rather than replacing a live float");
            Call(host, "SetFishing", profile.OwnerId, profile.Id, false);
            for (int x = 44; x < 74; x++)
                for (int y = 44; y < 60; y++) Main.tile[x, y].liquid = 255;
            Call(memory, "Mark", new Rectangle(44, 44, 30, 16), true);
            Console.WriteLine("PASS AI fishing stop/pond: nearby invalidation, original pond re-read, real drain, busy hand, exact retirement, gear and ordinary move order.");
        }

        private static void VerifyFishingEchoes(object context, object host, object input, Player first, Player second, CompanionProfile profile)
        {
            var actor = Call(host, "Owned", first);
            var other = Call(host, "Owned", second);
            var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            var primary = new CombatSocket();
            var oldPrimary = Netplay.Connection;
            var oldArchivePrimary = GetOptional(host, "ownerArchivePrimary");
            var oldArchiveSocket = GetOptional(host, "ownerArchiveSocket");
            var previousBuffer = NetMessage.buffer[256];
            var sections = Main.sectionManager;
            var outgoing = new List<byte[]>();
            var otherWire = new List<byte[]>();
            var outlets = new Harmony("JueMingR.Tests.QuickItemOutlets");
            outlets.Unpatch(AccessTools.Method(typeof(NetMessage), "SendPacket"), HarmonyPatchType.Prefix, outlets.Id);
            IDisposable Relay(List<byte[]> packets) => (IDisposable)Activator.CreateInstance(connectionType,
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { (Action<byte[]>)packets.Add, (Action)(() => { }) }, null);
            using (var sender = Relay(outgoing))
            using (var observer = Relay(otherWire))
            try
            {
                Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true), "start real cast on selected bank");
                // Local fixture bodies use a private slot. Put them in the
                // already-established client session without a live socket.
                Set(actor, "Connection", sender);
                Set(other, "Connection", observer);
                Netplay.Connection = new RemoteServer { Socket = primary, State = 10 };
                NetMessage.buffer[256] = new MessageBuffer { whoAmI = 256 };
                Main.sectionManager = new WorldSections(5, 2);
                Main.sectionManager.SetAllSectionsLoaded();
                Main.netMode = 1;
                void StepEcho()
                {
                    NativeToolExecutionChecks.Sample(context, input, new Vector2(300, 580), false);
                    NativeQuickItemChecks.BeginWorldStep();
                    // UpdateRuntime treats the fixture's mode and socket swap
                    // as a real session change and recalls both actors. As in
                    // LateWireSeat, tick their existing host on the test wires.
                    Call(host, "Update", (ulong)Main.GameUpdateCount);
                    UpdateActorsAndProjectiles(first, second);
                }
                Projectile WaitFloat()
                {
                    for (int i = 0; i < 420; i++)
                    {
                        StepEcho();
                        if (WetBobber(first) is Projectile shot) return shot;
                    }
                    throw new InvalidOperationException("expected original wet network cast: " + DescribeCast(host, first));
                }
                int Key(byte[] f) => BitConverter.ToInt32(f, 3);
                void MainFrame(byte[] f) => CombatNetworkFixture.Receive(f);
                void SideFrame(object body, object connection, byte[] f)
                {
                    Call(connection, "ReceiveRelay", f);
                    Call(host, "PumpConnection", body);
                }
                var old = WaitFloat();
                int oldKey = (int)old.key;
                var birth = outgoing.First(f => f[2] == 27 && Key(f) == oldKey);
                DefineBite(old, ItemID.Bass);
                int Before() => first.inventory.Where(i => i.type == ItemID.Bass).Sum(i => i.stack);
                int stock = Before();
                for (int i = 0; i < 220 && !outgoing.Any(f => f[2] == 29 && Key(f) == oldKey); i++)
                    StepEcho();
                var stop = outgoing.First(f => f[2] == 29 && Key(f) == oldKey);
                Require(Before() == stock + 1 && !old.active, "native reel committed one actual fish and emitted exact 29");
                MainFrame(stop);
                MainFrame(birth);
                SideFrame(other, observer, birth);
                Require(!old.active && Before() == stock + 1, "old exact 27/29 before successor cannot revive or pay again");
                var next = WaitFloat();
                int nextKey = (int)next.key;
                Require(next.key.Spawner == ((Terraria.DataStructures.ProjectileKey)oldKey).Spawner &&
                    next.key.Index == ((Terraria.DataStructures.ProjectileKey)oldKey).Index && nextKey != oldKey,
                    "the native allocator really reused the old index with a different full key");
                MainFrame(birth);
                MainFrame(stop);
                SideFrame(other, observer, birth);
                Require(next.active && (int)next.key == nextKey && Before() == stock + 1,
                    "old exact 27/29 on either stream cannot replace the next native float");
                var ping = new byte[] { 3, 0, 154 };
                Require(outgoing.Any(f => f[2] == 154), "native 29 submitted before its originating FIFO ping");
                // Isolate the exact generation advance in ObserveDeath, with
                // both transport endpoints, body and committed stop unchanged.
                long activation=(long)Get(actor,"Generation");
                Set(actor,"Generation",activation+1);
                try {SideFrame(actor, sender, ping);}
                finally {Set(actor,"Generation",activation);}
                Call(host, "FlushSourceRequests");
                Require(primary.Packets.Any(f => f[2] == 154) && otherWire.Any(f => f[2] == 154),
                    "sender drain requests a later prefix from both original receive streams");
                MainFrame(ping);
                SideFrame(other, observer, birth);
                Require(next.active && (int)next.key == nextKey, "primary prefix alone cannot close the secondary prefix");
                SideFrame(other, observer, ping);
                var echoesMap = (IDictionary)Get(host, "fishingEchoes");
                Require(!echoesMap.Contains(oldKey) && echoesMap.Contains(nextKey), "both ordered prefixes retire only the outgoing complete key");

                var remote = (byte[])birth.Clone();
                var remoteKey = new Terraria.DataStructures.ProjectileKey(77, 321, 8);
                Buffer.BlockCopy(BitConverter.GetBytes((int)remoteKey), 0, remote, 3, 4);
                MainFrame(remote);
                Require(remoteKey.TryGetActive(out var remoteShot) && remoteShot.bobber,
                    "unrelated remote complete key reaches original MessageBuffer consumer");
                Call(host, "RetireFishingEchoReceiver", actor, sender);
                Require(echoesMap.Contains(nextKey), "retiring only the sender is not evidence that other receive queues drained");
                // Seed unresolved identities as fixture pressure, not phantom
                // native bodies. The bound must not evict the real float key.
                var unresolved = echoesMap[nextKey];
                for (int key = 1; echoesMap.Count < Main.maxProjectiles; key++)
                    if (!echoesMap.Contains(key)) echoesMap.Add(key, unresolved);
                Require(!(bool)Call(host, "FishingEchoRoom", actor) && echoesMap.Contains(nextKey),
                    "at the unresolved identity bound new automatic casts wait without evicting tracked keys");
                Call(host, "ClearWorldSources");
                Require(echoesMap.Count == 0 && (bool)Call(host, "FishingEchoRoom", actor),
                    "world receiver session boundary forgets previous local keys and restores admission");
                Console.WriteLine("PASS AI fishing echo: original 27/29, actual native reel and inventory, old/new full keys and ordinary remote admission.");
                NativeCompanionFishingNpcChecks.Run(host, first, second, next, StepEcho,
                    packet => SideFrame(actor, sender, packet));
            }
            finally
            {
                Main.netMode = 0;
                Main.sectionManager = sections;
                Netplay.Connection = oldPrimary;
                Set(host, "ownerArchivePrimary", oldArchivePrimary);
                Set(host, "ownerArchiveSocket", oldArchiveSocket);
                NetMessage.buffer[256] = previousBuffer;
                Set(actor, "Connection", null);
                Set(other, "Connection", null);
            }
        }

        private static CompanionProfile Create(object host, object context, string name, FishingOptions options)
        {
            Require((bool)Call(host, "Create", name), "create isolated actor " + name);
            CompanionProfile profile = null;
            NativeQuickItemChecks.Until(() =>
            {
                Call(context, "UpdateRuntime");
                profile = ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().FirstOrDefault(p => p.Name == name);
                return profile != null && (bool)Call(Get(host, "profiles"), "IsSaved", profile.Id);
            });
            var settings = profile.Behavior;
            settings.AttackEnabled = false;
            settings.BuffEnabled = false;
            settings.Fishing = options;
            Require((bool)Call(host, "SetBehavior", profile.Id, settings), "persist per-profile fishing policy");
            // Completion is applied by the main-thread pump, even if the
            // worker finishes immediately. Exercise the real pre-pump gap.
            var presence = AccessTools.Method(host.GetType(), "CanChangeCompanionPresence");
            object[] args = { profile.Id, false, null };
            Require(!(bool)presence.Invoke(host, args) && (string)args[2] == "正在保存，完成后可加入。" &&
                !(bool)Call(host, "Join", profile.Id) && Equals(Get(host, "Feedback"), args[2]),
                "an offline edit blocks the button and direct Join with the same explanation");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(Get(host, "profiles"), "IsSaved", profile.Id); });
            Require((bool)presence.Invoke(host, args) && args[2] == null, "the saved revision restores Join");
            Require((bool)Call(host, "Join", profile.Id), "join isolated actor " + name);
            return profile;
        }

        private static string DescribeCast(object host, Player player)
        {
            var a = Call(host, "Owned", player);
            var activity = GetOptional(a, "Fishing");
            var nav = Get(Get(a, "Behavior"), "Navigator");
            var line = Get(a, "FishingLine");
            return Get(a, "Status") + " feet=" + player.Bottom + " velocity=" + player.velocity +
                " requested=" + GetOptional(activity, "RequestedFeet") + " goal=" + GetOptional(activity, "FeetGoal") +
                " supported=" + Get(nav, "Supported") + " hold=" + GetOptional(activity, "Hold") +
                " search=" + GetOptional(activity, "Status") + " issued=" + Get(line, "Issued");
        }

        private static void VerifyPickupLoan(object host, CompanionProfile profile, Player body, Action step)
        {
            var hat = new Item(ItemID.AnglerHat);
            var chest = Main.chest[0];
            Require(body.armor[0].IsAir && body.inventory.All(i=>i.type!=ItemID.Bass) &&
                body.inventory[48].IsAir && body.inventory[49].IsAir,"fresh angler without fish or displaced headgear");
            int Count() => chest.item.Where(item => item.type == ItemID.Bass).Sum(item => item.stack);
            int before = Count();
            foreach (int source in new[]{48,49})
            {
                body.inventory[source] = hat;
                Require((bool)Call(host,"SetFishing",profile.OwnerId,profile.Id,true),"restart for loan "+source);
                for (int round = 0; round < 2; round++)
                {
                    for (int i=0; i<420 && WetBobber(body)==null; i++) step();
                    var bobber = WetBobber(body);
                    Require(bobber != null && ReferenceEquals(body.armor[0],hat) && body.inventory[49].IsAir,
                        "wet cast actually borrowed hat from "+source);
                    DefineBite(bobber,ItemID.Bass);
                    bool seen = false;
                    for (int i=0; i<280 && Count()==before; i++)
                    {
                        step();
                        seen |= body.inventory[49].type == ItemID.Bass && body.inventory[49].stack == 1;
                    }
                    Require(seen && Count()==before+1 && body.inventory[49].IsAir && ReferenceEquals(body.armor[0],hat),
                        $"each native catch fills 49 then stores while wearing hat from {source}, seen={seen} chest={Count()} before={before}");
                    before++;
                }
                if(source==49)VerifyLoanReceipts(host,profile,body,hat,step);
                else Require((bool)Call(host,"SetFishing",profile.OwnerId,profile.Id,false),"stop after stored catches");
                for (int i=0; i<200 && (OwnedBobber(body)!=null || !body.armor[0].IsAir); i++) step();
                Require(OwnedBobber(body)==null && body.armor[0].IsAir && ReferenceEquals(body.inventory[source],hat) &&
                    body.inventory.Count(item=>ReferenceEquals(item,hat))==1, "return the one real hat after storage "+source);
                if(source==48)body.inventory[source] = new Item();
            }
            Require((bool)Call(host,"Recall",profile.Id),"recall after both returns");
            NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);return !(bool)Call(host,"IsJoined",profile.Id);});
            Require((bool)Call(host,"Join",profile.Id),"join from the saved loan inventory");
            var restored=(Player)Call(host,"GetBody",profile.Id);
            Require(!ReferenceEquals(restored,body) && restored.armor[0].IsAir && restored.inventory[49].type==ItemID.AnglerHat &&
                restored.inventory.Count(item=>item.type==ItemID.AnglerHat)==1 && restored.inventory.All(i=>i.type!=ItemID.Bass) &&
                Count()==before && restored.bank.item[0].type==ItemID.Bass && restored.bank.item[0].stack==restored.bank.item[0].maxStack,
                "one restored hat, the local chest receives four catches and the private bank keeps its one extra fish");
            Console.WriteLine("PASS two real wet casts per loan at 48 and 49, native catches, storage and gear return");
        }

        private static void VerifyLoanReceipts(object host, CompanionProfile profile, Player body, Item hat, Action step)
        {
            var actor=Call(host,"Owned",body);
            var state=Get(Get(actor,"FishingLine"),"Storage");
            var queued=(IList)Get(state,"Queued");
            var profiles=Get(host,"profiles");
            int x=(int)(body.Center.X/16)-4,y=(int)(body.Center.Y/16);
            var tiles=new[]{Main.tile[x,y],Main.tile[x+1,y]};
            var original=Netplay.Connection;
            var oldSlots=GetOptional(actor,"NetworkSlotIds");
            var buffer=NetMessage.buffer[256];
            var sections=Main.sectionManager;
            int mode=Main.netMode;
            var wire=new List<byte[]>();
            var stream=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection",true);
            using(var relay=(IDisposable)Activator.CreateInstance(stream,BindingFlags.Instance|BindingFlags.NonPublic,
                null,new object[]{(Action<byte[]>)wire.Add,(Action)(()=>{})},null))
            try
            {
                for(int i=0;i<2;i++)
                {
                    Main.tile[x+i,y]=new Tile{type=TileID.PiggyBank,frameX=(short)(i*18)};
                    Main.tile[x+i,y].active(true);
                }
                var bank=body.bank.item;
                for(int i=1;i<bank.Length;i++)bank[i]=new Item(ItemID.Wood);
                bank[0]=new Item(ItemID.Bass);
                bank[0].stack=bank[0].maxStack-1;
                Require(body.GetItem(new Item(ItemID.Bass){stack=2},new GetItemSettings(NoText:true,NoSound:true)).IsAir &&
                    body.inventory[49].stack==2,"actual occupied return slot before a new native grant");
                // Keep the real actor local during flight. Connect its isolated
                // relay only for each storage interval, preserving backoff.
                var outlet=new Harmony("JueMingR.Tests.QuickItemOutlets");
                outlet.Unpatch(AccessTools.Method(typeof(NetMessage),"SendPacket"),HarmonyPatchType.Prefix,outlet.Id);
                int prior=2;
                foreach(int remainder in new[]{2,1,0})
                {
                    for(int i=0;i<420 && WetBobber(body)==null;i++)step();
                    var wet=WetBobber(body);
                    Require(wet!=null && ReferenceEquals(body.armor[0],hat),"borrowed hat remains through the receipt series");
                    var fish=body.inventory[49];
                    DefineBite(wet,ItemID.Bass);
                    for(int i=0;i<180 && queued.Count==0;i++)step();
                    Require(queued.Count==1 && ReferenceEquals(body.inventory[49],fish) && fish.stack==prior+1,
                        "confirmed pickup in loan slot can stack and join a new opportunity");
                    wire.Clear();
                    Netplay.Connection=new RemoteServer{Socket=new CombatSocket(),State=10};
                    NetMessage.buffer[256]=new MessageBuffer{whoAmI=256};
                    Main.sectionManager=new WorldSections(1,1);Main.sectionManager.SetAllSectionsLoaded();
                    Set(actor,"Connection",relay);
                    Set(actor,"NetworkSlotIds",new[]{PlayerItemSlotID.Inventory0+49});
                    Main.netMode=1;
                    Call(host,"AdvanceFishStorage",actor);
                    var prepared=(CompanionProfile)Get(actor,"Profile");
                    int expected=remainder==1?3:2;
                    Require(bank[0].stack==bank[0].maxStack && body.inventory[49].stack==expected &&
                        prepared.FishingDepositUnconfirmedSlots==1UL<<49 && wire.Count==0 && body.inventoryChestStack[49],
                        $"only private remainder staged, expected={expected} actual={body.inventory[49].stack} bank={bank[0].stack} held={body.inventoryChestStack[49]}");
                    NativeCompanionCraftWireChecks.WaitForArchive(profiles,prepared);
                    Call(host,"AdvanceFishStorage",actor);
                    Require(wire.Select(p=>p[2]).SequenceEqual(new byte[]{5,85}) &&
                        BitConverter.ToInt16(wire[0],6)==expected && body.inventoryChestStack[49],"one real remainder sent after save");
                    if(remainder==0)Require((bool)Call(host,"SetFishing",profile.OwnerId,profile.Id,false) &&
                        body.inventoryChestStack[49] && body.inventory[49].stack==2,"stop before reply leaves the protected fish in place");
                    Call(relay,"ReceiveRelay",Reply(body.whoAmI,49,remainder==0?0:ItemID.Bass,remainder));
                    Call(host,"PumpConnection",actor);
                    var settled=(CompanionProfile)Get(actor,"Profile");
                    Require(!body.inventoryChestStack[49] && !ReferenceEquals(body.inventory[49],fish) &&
                        body.inventory[49].stack==remainder && settled.FishingDepositUnconfirmedSlots==0 &&
                        ReferenceEquals(body.armor[0],hat),"case 5 replaces the exact fish without losing the hat, remainder="+remainder);
                    NativeCompanionCraftWireChecks.WaitForArchive(profiles,settled);
                    prior=remainder;
                    Main.netMode=mode; Netplay.Connection=original;
                    Set(actor,"Connection",null);
                    if(remainder==2)for(int i=0;i<121;i++)step();
                }
                Console.WriteLine("PASS loan 49 private +1, original 5/85 and native reply remainders 2/1/0, stop in flight");
            }
            finally
            {
                Main.netMode=mode;Netplay.Connection=original;NetMessage.buffer[256]=buffer;Main.sectionManager=sections;
                Set(actor,"Connection",null);
                Set(actor,"NetworkSlotIds",oldSlots);
                for(int i=0;i<2;i++)Main.tile[x+i,y]=tiles[i];
            }
        }

        private static void SeedRod(Player p)
        {
            p.inventory[0].SetDefaults(ItemID.WoodFishingPole);
            p.inventory[54].SetDefaults(ItemID.TruffleWorm);
            p.inventory[54].stack = 2;
            p.inventory[55].SetDefaults(ItemID.Worm);
            p.inventory[55].stack = 30;
            p.inventory[1].SetDefaults(ItemID.EnchantedNightcrawler);
            p.armor[3].SetDefaults(ItemID.HighTestFishingLine);
        }

        private static Chest MakeChest()
        {
            for (int x = 0; x < 2; x++)
                for (int y = 0; y < 2; y++)
                {
                    var tile = Main.tile[36 + x, 41 + y];
                    tile.active(true);
                    tile.type = TileID.Containers;
                    tile.frameX = (short)(18 * x);
                    tile.frameY = (short)(18 * y);
                }
            Main.chest[0] = null;
            Chest.CreateWorldChest(0, 36, 41);
            var chest = Main.chest[0];
            chest.item[0].SetDefaults(ItemID.Bass);
            return chest;
        }

        internal static void DefineBite(Projectile b, int type)
        {
            // Pin the test's input at the native bite boundary. Both the
            // preceding flight and all subsequent item/bait effects are real.
            b.ai[1] = -120;
            b.localAI[1] = type;
            b.localAI[2] = ItemID.Worm;
        }

        private static void VerifyQuest(Projectile first, Projectile second)
        {
            var npc = Main.npc[0];
            int quest = Main.anglerQuest;
            var method = AccessTools.Method(typeof(Projectile), "FishingCheck_ProbeForQuestFish");
            try
            {
                Main.npc[0] = new NPC { active = true, type = NPCID.Angler };
                Main.anglerQuest = 0;
                int Result(Projectile b)
                {
                    var args = new[] { Activator.CreateInstance(method.GetParameters()[0].ParameterType.GetElementType()) };
                    method.Invoke(b, args);
                    return (int)Get(args[0], "questFish");
                }
                Require(Result(first) == -1 && Result(second) == Main.anglerQuestItemNetIDs[0] && Main.anglerQuestFinished,
                    "native quest probe uses each owning actor's completion and preserves the human global");
            }
            finally { Main.npc[0] = npc; Main.anglerQuest = quest; }
        }

        private static void VerifyOtherActorKeepsPulling(object context, object input, object host, Player first, Player second,
            CompanionProfile profile, Projectile paused, Projectile other)
        {
            Call(host, "SetFishingPage", profile.OwnerId, profile.Id);
            try
            {
                // The other actor uses its own already selected loadout.
                // Equip a native anti-break accessory before its real pull.
                second.armor[4].SetDefaults(ItemID.HighTestFishingLine);
                Step(context, input, first, second);
                int firstKey = (int)paused.key;
                int oldOtherKey = (int)other.key;
                int before = second.inventory.Where(i => i.type == ItemID.Bass).Sum(i => i.stack);
                DefineBite(paused, ItemID.Bass);
                DefineBite(other, ItemID.Bass);
                for (int i = 0; i < 140 && second.inventory.Where(item => item.type == ItemID.Bass).Sum(item => item.stack) == before; i++)
                    Step(context, input, first, second);
                Require(paused.active && (int)paused.key == firstKey && paused.ai[0] == 0 &&
                    (!other.active || (int)other.key != oldOtherKey) &&
                    second.inventory.Where(i => i.type == ItemID.Bass).Sum(i => i.stack) == before + 1,
                    "while one fishing page pauses its original line, the other actor really reels and receives its own fish");
            }
            finally { Call(host, "SetFishingPage", Guid.Empty, Guid.Empty); }
        }

        private static void CheckFishingPower(object host, Guid id, Player human, Player ai, Projectile bobber)
        {
            bool oldHuman = human.accFishFinder, oldAi = ai.accFishFinder;
            try
            {
                human.accFishFinder = true;
                ai.accFishFinder = false;
                object[] pond = { (int)(bobber.Center.X/16), (int)(bobber.Center.Y/16), false, false, 0, 0 };
                AccessTools.Method(typeof(Projectile), "GetFishingPondState").Invoke(null, pond);
                int water = (int)pond[4], chum = (int)pond[5];
                int expected = ai.GetFishingConditions().FinalFishingLevel + (chum > 2 ? 20 : chum > 1 ? 17 : chum > 0 ? 11 : 0);
                float size = Main.maxTilesX/4200f;
                float atmo = (float)((bobber.position.Y/16f - (60 + 10 * (size * size))) / (Main.worldSurface/6));
                int needed = (int)(300 * Math.Max(.25f, Math.Min(1f, atmo)));
                if (water < needed) expected = (int)(expected * ((float)water / needed));
                int actual = (int)Call(host, "FishingPower", id);
                Require(actual == expected, "real wet AI line reports pre-luck power with native water and chum: " + actual + " vs " + expected);
                var catalog = Get(Get(Call(host, "Owned", ai), "FishingLine"), "Catalog");
                long tiles = (long)Get(catalog, "TileReads"), shapes = (long)Get(catalog, "ShapeReads");
                for (int i = 0; i < 16; i++)
                    Require((int)Call(host, "FishingPower", id) == expected, "stable power in repeated layout reads");
                Require(tiles == (long)Get(catalog,"TileReads") && shapes == (long)Get(catalog,"ShapeReads"),
                    "repeat reads do not rescan the pond or construct a catch list");
            }
            finally { human.accFishFinder = oldHuman; ai.accFishFinder = oldAi; }
        }

        private static void MeasureStableLines(object context, object input, Player first, Player second, bool active)
        {
            const int frames = 48;
            var allocated = GetAllocationSampler();
            long bytes = allocated?.Invoke() ?? 0;
            long total = 0, peak = 0;
            int a = active ? (int)WetBobber(first).key : -1;
            int b = active ? (int)WetBobber(second).key : -1;
            for (int i = 0; i < frames; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Step(context, input, first, second);
                long elapsed = Stopwatch.GetTimestamp() - start;
                total += elapsed;
                peak = Math.Max(peak, elapsed);
            }
            string memory = allocated == null ? "unavailable" : (allocated() - bytes).ToString();
            if (active)
                Require(WetBobber(first) is Projectile p && (int)p.key == a &&
                    WetBobber(second) is Projectile q && (int)q.key == b, "stable two-actor sample keeps both original live lines");
            else Require(OwnedBobber(first) == null && OwnedBobber(second) == null &&
                GetOptional(Get(Call(Get(context, "Companions"), "Owned", first), "FishingLine"), "Storage") == null,
                "disabled two-actor sample does not start either line or storage");
            Console.WriteLine("WORKLOAD AI fishing: mode=" + (active ? "stable-wet" : "off") + " actors=2 frames=" + frames + " elapsedMS=" +
                (1000.0 * total / Stopwatch.Frequency).ToString("F3") + " peakMS=" +
                (1000.0 * peak / Stopwatch.Frequency).ToString("F3") + " allocatedBytes=" + memory +
                " (fixture body/runtime/projectile step; no FPS claim)");
        }

        internal static Func<long> GetAllocationSampler()
        {
            var measure = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Static | BindingFlags.Public);
            return measure == null ? null : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), measure);
        }

        private static void ManualStorageWire(object host, object actor, object connection, Player player,
            List<byte[]> wire, CombatSocket primary)
        {
            // Isolate two non-fish types while preserving the real queued
            // catch and all gear identities for the automatic scenario below.
            var saved = player.inventory.ToArray();
            var favorites = saved.Select(item => item.favorited).ToArray();
            var profile = (CompanionProfile)Get(actor,"Profile");
            var ids = Get(actor,"NetworkSlotIds");
            try
            {
                for (int i = 10; i < 50; i++) if (!saved[i].IsAir) saved[i].favorited = true;
                player.inventory[20] = new Item(ItemID.Wood) { stack = 7 };
                player.inventory[21] = new Item(ItemID.StoneBlock) { stack = 9 };
                Set(actor,"NetworkSlotIds",new[]{ PlayerItemSlotID.Inventory0 + 20, PlayerItemSlotID.Inventory0 + 21 });
                Require((bool)Call(host, "NearbyStack", profile.Id), "manual stack accepts ordinary stock: " + Get(host,"Feedback"));
                var staged = (CompanionProfile)Get(actor,"Profile");
                Require(staged.FishingDepositUnconfirmedSlots == ((1UL << 20) | (1UL << 21)) &&
                    wire.Count == 0, "the mixed manual request waits for the exact saved source mask");
                NativeCompanionCraftWireChecks.WaitForArchive(Get(host,"profiles"), staged);
                Call(host,"AdvanceFishStorage",actor);
                Require(!(bool)Call(host, "NearbyStack", profile.Id) && primary.Packets.Count == 0 &&
                    wire.Select(p => p[2]).SequenceEqual(new byte[]{13,5,5,85}) &&
                    wire[0][3] == player.whoAmI && BitConverter.ToInt16(wire[1],9) == ItemID.Wood &&
                    BitConverter.ToInt16(wire[2],9) == ItemID.StoneBlock, "one manual actor 13, both types and one 85, no resubmission");
                Call(connection, "ReceiveRelay", Reply(player.whoAmI,20,ItemID.Wood,2));
                Call(connection, "ReceiveRelay", Reply(player.whoAmI,21));
                Call(host, "PumpConnection", actor);
                Require(player.inventory[20].stack == 2 && player.inventory[21].IsAir &&
                    !player.inventoryChestStack[20] && !player.inventoryChestStack[21] &&
                    ((CompanionProfile)Get(actor,"Profile")).FishingDepositUnconfirmedSlots == 0,
                    "native manual stack replies resolve both slots independently");
                Console.WriteLine("PASS manual nearby actor relay: mixed 13/5/5/85, blocked duplicate, exact 2/0 native remainders.");
            }
            finally
            {
                for (int i = 10; i < 50; i++) saved[i].favorited = favorites[i];
                player.inventory[20] = saved[20]; player.inventory[21] = saved[21];
                Set(actor,"NetworkSlotIds",ids);
                wire.Clear();
            }
        }

        private static void VerifyStorageWire(object context, object input, object host, Player first, Player second, Projectile bobber)
        {
            var actor = Call(host, "Owned", first);
            var state = Get(Get(actor, "FishingLine"), "Storage");
            var sources = (IList)Get(state, "Queued");
            first.inventory[14] = new Item(ItemID.Bass) { stack = 3 };
            first.inventory[16] = new Item(ItemID.Bass) { stack = 2 };
            DefineBite(bobber, ItemID.Bass);
            for (int i = 0; i < 180 && sources.Count == 0; i++) Step(context, input, first, second);
            Require(sources.Count == 2, "a second real native grant queues two non-favorite sources, not the favorited fish");
            var offered = sources.Cast<object>().ToArray();
            int slot = (int)Get(offered[0], "Slot"), otherSlot = (int)Get(offered[1], "Slot");
            var original = first.inventory[slot];
            var otherOriginal = first.inventory[otherSlot];
            int originalStack = original.stack, otherStack = otherOriginal.stack;
            ulong mask = (1UL << slot) | (1UL << otherSlot);
            var profiles = Get(host, "profiles");
            CompanionProfile ActorRevision() => (CompanionProfile)Get(actor, "Profile");
            var hostType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            var wire = new List<byte[]>();
            bool rejectPosition = false;
            void Relay(byte[] packet)
            {
                wire.Add(packet);
                if (rejectPosition && packet[2] == MessageID.PlayerControls)
                    throw new InvalidOperationException("isolated position send failed");
            }
            var snapshot = Main.clientPlayer;
            int mode = Main.netMode;
            var priorFailure = GetOptional(actor, "TerminalFailure");
            var oldSlots = GetOptional(actor, "NetworkSlotIds");
            var primary = new CombatSocket();
            var primaryConnection = Netplay.Connection;
            var oldArchivePrimary = GetOptional(host, "ownerArchivePrimary");
            var oldArchiveSocket = GetOptional(host, "ownerArchiveSocket");
            var primaryBuffer = NetMessage.buffer[256];
            var sections = Main.sectionManager;
            var outlets = new Harmony("JueMingR.Tests.QuickItemOutlets");
            outlets.Unpatch(AccessTools.Method(typeof(NetMessage), "SendPacket"), HarmonyPatchType.Prefix, outlets.Id);
            using (var connection = (IDisposable)Activator.CreateInstance(hostType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { (Action<byte[]>)Relay, (Action)(() => { }) }, null))
            {
                try
                {
                    Set(actor, "Connection", connection);
                    Set(actor, "NetworkSlotIds", new[] { PlayerItemSlotID.Inventory0 + slot, PlayerItemSlotID.Inventory0 + otherSlot });
                    // Original NetMessage only publishes through a connected
                    // primary client. The connected fixture never does real I/O;
                    // the actor relay below must receive the original frames.
                    Netplay.Connection = new RemoteServer { Socket = primary, State = 10 };
                    NetMessage.buffer[256] = new MessageBuffer { whoAmI = 256 };
                    Main.sectionManager = new WorldSections(1, 1);
                    Main.sectionManager.SetAllSectionsLoaded();
                    Main.netMode = 1;
                    ManualStorageWire(host, actor, connection, first, wire, primary);
                    Call(host, "AdvanceFishStorage", actor);
                    var firstPrepared = ActorRevision();
                    Require(wire.Count == 0 && firstPrepared.FishingDepositUnconfirmedSlots == mask &&
                        first.inventoryChestStack[slot] && first.inventoryChestStack[otherSlot] &&
                        !(bool)Call(host, "HasUnconfirmedStorage", firstPrepared.Id),
                        "staging reserves only the two real slots before any 5/85 and is not yet an offline uncertainty");
                    Call(connection, "ReceiveRelay", Reply(first.whoAmI, slot));
                    Call(host, "PumpConnection", actor);
                    Require(ReferenceEquals(first.inventory[slot], original), "even an otherwise matching reply cannot clear an unsent reservation");
                    // Newer archive receipts must not let an older staged transfer send.
                    Call(host, "CaptureActorState", actor, null, null);
                    var replacementRevision = ActorRevision();
                    NativeCompanionCraftWireChecks.WaitForArchive(profiles, replacementRevision);
                    Call(host, "AdvanceFishStorage", actor);
                    Call(host, "PumpConnection", actor);
                    Require(wire.Count == 0 && ActorRevision().FishingDepositUnconfirmedSlots == 0 &&
                        !first.inventoryChestStack[slot] && !first.inventoryChestStack[otherSlot] &&
                        ReferenceEquals(first.inventory[slot], original) && ReferenceEquals(first.inventory[otherSlot], otherOriginal),
                        "a superseded candidate is proven unsent; its old receipt never unlocks a send or changes real stock");

                    // Paint the last member of the nearby 2x2 chest between
                    // durable staging and the native send. No slot can remain
                    // quarantined for an operation that never left the relay.
                    var zoneField = AccessTools.Field(host.GetType().Assembly.GetType(
                        "JueMingR.TerrariaHost.Companions.CompanionZones", true), "current");
                    var oldRules = zoneField.GetValue(null);
                    try
                    {
                        foreach (var source in offered) sources.Add(source);
                        Call(host, "AdvanceFishStorage", actor);
                        var staged = ActorRevision();
                        Require(staged.FishingDepositUnconfirmedSlots == mask, "both fish sources are staged before the edit");
                        NativeCompanionCraftWireChecks.WaitForArchive(profiles, staged);
                        NativeCompanionVerticalFollowChecks.PublishZone(host, 37, 42, 37, 42, "Interact");
                        Call(host, "AdvanceFishStorage", actor);
                        Call(host, "PumpConnection", actor);
                        Require(wire.Count == 0 && GetOptional(state, "Pending") == null &&
                            ActorRevision().FishingDepositUnconfirmedSlots == 0 &&
                            !first.inventoryChestStack[slot] && !first.inventoryChestStack[otherSlot] &&
                            ReferenceEquals(first.inventory[slot], original) && ReferenceEquals(first.inventory[otherSlot], otherOriginal),
                            "newly protected destination cancels unsent 85, clears slot holds and preserves exact sources");
                        foreach (var source in offered) sources.Add(source);
                        Call(host, "AdvanceFishStorage", actor);
                        Require(wire.Count == 0 && GetOptional(state, "Pending") == null, "protected destination prevents staging");
                        // The old periodic position still reaches this chest.
                        // At 601px the current body no longer does. Only the
                        // position may be attempted if its relay throws.
                        var originalPosition = first.position;
                        try
                        {
                            var center = new Vector2(37 * 16, 42 * 16);
                            first.position = center + new Vector2(599, 0);
                            foreach (var source in offered) sources.Add(source);
                            Call(host, "AdvanceFishStorage", actor);
                            Require(GetOptional(state, "Pending") == null, "the protected chest is still in range at 599px");
                            first.position = center + new Vector2(601, 0);
                            foreach (var source in offered) sources.Add(source);
                            Call(host, "AdvanceFishStorage", actor);
                            var allowed = ActorRevision();
                            Require(allowed.FishingDepositUnconfirmedSlots == mask, "at 601px the protected chest is out of range");
                            NativeCompanionCraftWireChecks.WaitForArchive(profiles, allowed);
                            rejectPosition = true;
                            Call(host, "AdvanceFishStorage", actor);
                            Call(host, "PumpConnection", actor);
                            Require(wire.Count == 1 && wire[0][2] == MessageID.PlayerControls && wire[0][3] == first.whoAmI &&
                                BitConverter.ToSingle(wire[0], 9) == first.position.X && BitConverter.ToSingle(wire[0], 13) == first.position.Y &&
                                GetOptional(state, "Pending") == null && ActorRevision().FishingDepositUnconfirmedSlots == 0 &&
                                !first.inventoryChestStack[slot] && !first.inventoryChestStack[otherSlot] &&
                                original.stack == originalStack && otherOriginal.stack == otherStack,
                                "a failed current-position publish cannot release a source or 85 onto the old server position: " +
                                String.Join(",", wire.Select(frame => frame[2])) + " mask=" + ActorRevision().FishingDepositUnconfirmedSlots);
                            wire.Clear();
                        }
                        finally { rejectPosition = false; first.position = originalPosition; }
                        Console.WriteLine("ZONE STORAGE WIRE PASS no send and both slots unlocked after a staged edit");
                    }
                    finally { zoneField.SetValue(null, oldRules); }

                    // Re-offer the same intact stock as a separate catch opportunity.
                    foreach (var source in offered) sources.Add(source);
                    Call(host, "AdvanceFishStorage", actor);
                    var prepared = ActorRevision();
                    NativeCompanionCraftWireChecks.WaitForArchive(profiles, prepared);
                    try
                    {
                        NativeCompanionVerticalFollowChecks.PublishZone(host, 90, 42, 90, 42, "Interact");
                        Call(host, "AdvanceFishStorage", actor);
                    }
                    finally { zoneField.SetValue(null, oldRules); }
                    Require(wire.Select(x => x[2]).SequenceEqual(new byte[] { 13, 5, 5, 85 }) &&
                        wire[0][3] == first.whoAmI && BitConverter.ToSingle(wire[0], 9) == first.position.X &&
                        BitConverter.ToSingle(wire[0], 13) == first.position.Y && first.inventoryChestStack[slot] &&
                        first.inventoryChestStack[otherSlot] && primary.Packets.Count == 0 &&
                        (ulong)Call(host, "FishingDepositEvidence", actor) == mask,
                        "native quick-stack sends two exact source frames then 85 on the actor relay only after durable isolation");
                    NativeCompanionCraftWireChecks.VerifyArchiveReopen(profiles, prepared, reopened => Require(
                        reopened.inventory[slot].stack == originalStack && reopened.inventory[otherSlot].stack == otherStack,
                        "reopening after the world send preserves the real, now quarantined source bytes"), checkBackup: true);

                    byte[] correctFirst = Reply(first.whoAmI, slot, ItemID.Bass, originalStack - 1);
                    byte[] wrong = Reply(second.whoAmI, slot);
                    Call(connection, "ReceiveRelay", wrong);
                    Call(host, "PumpConnection", actor);
                    using (var wrongConnection = (IDisposable)Activator.CreateInstance(hostType, BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new object[] { (Action<byte[]>)(_ => { }), (Action)(() => { }) }, null))
                    {
                        Set(actor, "Connection", wrongConnection);
                        try
                        {
                            Call(wrongConnection, "ReceiveRelay", correctFirst);
                            Call(host, "PumpConnection", actor);
                        }
                        finally { Set(actor, "Connection", connection); }
                    }
                    Require(ReferenceEquals(first.inventory[slot], original) && first.inventoryChestStack[slot],
                        "wrong player or replacement connection cannot settle even an exact slot and quantity");
                    int beforeCount = first.inventory.Where(x => x.type == ItemID.Bass).Sum(x => x.stack);
                    Require(first.GetItem(new Item(ItemID.Bass), GetItemSettings.PickupItemFromWorld).IsAir &&
                        original.stack == originalStack && otherOriginal.stack == otherStack &&
                        first.inventory.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) == beforeCount + 1,
                        "the original occupied pickup scanner cannot merge into either held fish source");

                    Call(connection, "ReceiveRelay", correctFirst);
                    Call(host, "PumpConnection", actor);
                    var partial = ActorRevision();
                    var confirmed = first.inventory[slot];
                    Call(connection, "ReceiveRelay", correctFirst);
                    Call(host, "PumpConnection", actor);
                    Call(host, "AdvanceFishStorage", actor);
                    Require(confirmed.stack == originalStack - 1 && ReferenceEquals(first.inventory[slot], confirmed) &&
                        ReferenceEquals(first.inventory[otherSlot], otherOriginal) && !first.inventoryChestStack[slot] && first.inventoryChestStack[otherSlot] &&
                        partial.FishingDepositUnconfirmedSlots == 1UL << otherSlot &&
                        (ulong)Call(host, "FishingDepositEvidence", actor) == 1UL << otherSlot && wire.Count == 4,
                        "a partial native reply clears only its slot, including after a duplicate and another update");
                    NativeCompanionCraftWireChecks.WaitForArchive(profiles, partial);
                    NativeCompanionCraftWireChecks.VerifyArchiveReopen(profiles, partial, reopened => Require(
                        reopened.inventory[slot].stack == originalStack - 1 && reopened.inventory[otherSlot].stack == otherStack,
                        "the isolated archive restores the confirmed remainder plus only the other quarantine"));

                    NativeCompanionCraftWireChecks.QueueOrdinaryFrames(connection, 96);
                    Call(connection, "ReceiveRelay", Reply(first.whoAmI, otherSlot));
                    Call(connection, "Disconnect", "测试已接收鱼获回执后的断线");
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "Update", 0UL);
                    Require(!(bool)Get(actor, "Closing") && (bool)Call(host, "FishDepositCanStillReply", actor) &&
                        ReferenceEquals(first.inventory[otherSlot], otherOriginal) && first.inventoryChestStack[otherSlot],
                        "after normal Update at EOF an already received fish reply beyond frame 96 still owns its original slot");
                    // Exercise the next real bounded receiver directly so this
                    // shared fishing fixture can continue with the same body.
                    // CraftWire exercises both outer Update calls and detach.
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpConnection", actor);
                    Require((bool)Get(connection, "FinishedAndDrained") && first.inventory[otherSlot].IsAir && !first.inventoryChestStack[otherSlot] &&
                        ActorRevision().FishingDepositUnconfirmedSlots == 0 && GetOptional(state, "Pending") == null &&
                        ReferenceEquals(Main.clientPlayer, snapshot) && (ulong)Call(host, "FishingDepositEvidence", actor) == 0,
                        "original case 5 settles the last exact source without mutating the human snapshot");
                    Console.WriteLine("PASS AI storage relay: exact pre-send archive, wrong revision/player/connection, partial and duplicate native id5, protected backup reopen.");
                }
                finally
                {
                    Main.netMode = mode;
                    Netplay.Connection = primaryConnection;
                    // The real Host.Update also remembered this fixture socket.
                    // Restore both halves before the next local body step.
                    Set(host, "ownerArchivePrimary", oldArchivePrimary);
                    Set(host, "ownerArchiveSocket", oldArchiveSocket);
                    NetMessage.buffer[256] = primaryBuffer;
                    Main.sectionManager = sections;
                    Set(actor, "Connection", null);
                    Set(actor, "NetworkSlotIds", oldSlots);
                    Set(actor, "TerminalFailure", priorFailure);
                }
            }
        }

        private static void VerifyManualQuestStock(object context, object input, object host, Player first, Player second,
            CompanionProfile profile, Chest chest)
        {
            var a = Call(host, "Owned", first);
            var behavior = ((CompanionProfile)Get(a, "Profile")).Behavior;
            var original = behavior.Fishing;
            int previousQuest = Main.anglerQuest;
            try
            {
                Main.anglerQuest = 0;
                Main.anglerWhoFinishedToday.Remove(first.name);
                int type = Main.anglerQuestItemNetIDs[0];
                chest.item[8].SetDefaults(type);
                first.inventory[26].SetDefaults(type);
                behavior.Fishing = behavior.Fishing.Change(3, 2);
                Require((bool)Call(host, "SetBehavior", profile.Id, behavior), "quest-only storage mode is accepted through the same profile settings");
                for (int i = 0; i < 165 && first.inventory[26].type == type; i++) Step(context, input, first, second);
                int Stored() => chest.item.Where(x => x.type == type).Sum(x => x.stack);
                Require(Stored() == 2 && first.inventory[26].IsAir, "today's native quest type stores existing actor stock without a new catch");
                var human = Main.LocalPlayer;
                human.inventory[49].SetDefaults(type);
                var gesture = Enum.Parse(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true), "Shift");
                Require((bool)Call(host, "ItemGesture", profile.Id, true, CompanionInventoryArea.Inventory, 49, gesture) && human.inventory[49].IsAir,
                    "actual inventory handoff gives the same quest fish to the actor explicitly");
                for (int i = 0; i < 70; i++) Step(context, input, first, second);
                Require(first.inventory.Count(x => x.type == type) == 1 && Stored() == 2,
                    "the periodic quest scan respects the actual manual handoff while unchanged ordinary actor stock was storable");
                int bankX = (int)(first.Center.X / 16) - 4, bankY = (int)(first.Center.Y / 16);
                var previous = new[] { Main.tile[bankX, bankY], Main.tile[bankX+1, bankY] };
                try
                {
                    for (int dx = 0; dx < 2; dx++)
                    {
                        Main.tile[bankX+dx, bankY] = new Tile { type = TileID.PiggyBank, frameX = (short)(dx*18) };
                        Main.tile[bankX+dx, bankY].active(true);
                    }
                    first.bank.item[0].SetDefaults(type);
                    human.bank.item[0].SetDefaults(type);
                    second.bank.item[0].SetDefaults(type);
                    first.inventory[26].SetDefaults(type);first.inventory[26].stack=3;
                    for (int i = 0; i < 165 && !first.inventory[26].IsAir; i++) Step(context, input, first, second);
                    int BankFish(Player player) => player.bank.item.Where(item=>item.type==type).Sum(item=>item.stack);
                    Require(first.inventory[26].IsAir && BankFish(first)==4 && BankFish(human)==1 && BankFish(second)==1 &&
                        first.inventory.Count(item=>item.type==type)==1 && Stored()==2,
                        "nearby Piggy Bank stores the actor's eligible rest in its own account and leaves the owner's, the other actor's and manual fish intact");
                }
                finally
                {
                    for (int dx = 0; dx < 2; dx++) Main.tile[bankX+dx, bankY] = previous[dx];
                    foreach (var player in new[]{first, human,second})
                        foreach (var item in player.bank.item.Where(item=>item.type==type)) item.TurnToAir();
                }
            }
            finally
            {
                behavior.Fishing = original;
                Call(host, "SetBehavior", profile.Id, behavior);
                Main.anglerQuest = previousQuest;
            }
        }

        internal static byte[] Reply(int player, int slot, int type = 0, int stack = 0)
        {
            // Deterministic isolated server receiver input. The live product
            // submit is original, and the client GetData owns the mutation.
            var packet = new byte[12];
            packet[0] = 12;
            packet[2] = 5;
            packet[3] = (byte)player;
            Buffer.BlockCopy(BitConverter.GetBytes((short)(PlayerItemSlotID.Inventory0 + slot)), 0, packet, 4, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((short)stack), 0, packet, 6, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((short)type), 0, packet, 9, 2);
            return packet;
        }

        internal static Projectile OwnedBobber(Player p) =>
            Main.projectile.FirstOrDefault(x => x.active && x.bobber && x.owner == p.whoAmI);

        internal static Projectile WetBobber(Player p)
        {
            var bobber = OwnedBobber(p);
            return bobber != null && bobber.wet && bobber.ai[0] == 0 ? bobber : null;
        }

        internal static void Step(object context, object input, Player first, Player second)
        {
            NativeToolExecutionChecks.Sample(context, input, new Vector2(300, 580), false);
            NativeQuickItemChecks.BeginWorldStep();
            Call(context, "UpdateRuntime");
            UpdateActorsAndProjectiles(first, second);
        }

        internal static Action BeforeProjectileUpdates;

        internal static void UpdateActorsAndProjectiles(Player first, Player second = null)
        {
            first.Update(first.whoAmI);
            second?.Update(second.whoAmI);
            BeforeProjectileUpdates?.Invoke();
            int previous = Main.ProjectileUpdateLoopIndex;
            try
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                    if (Main.projectile[i].active)
                    {
                        Main.ProjectileUpdateLoopIndex = i;
                        Main.projectile[i].Update(i);
                    }
            }
            finally { Main.ProjectileUpdateLoopIndex = previous; }
        }
    }
}
