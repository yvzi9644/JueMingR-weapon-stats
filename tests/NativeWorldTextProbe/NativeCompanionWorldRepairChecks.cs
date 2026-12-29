using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Map;
using Terraria.Net;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionWorldRepairChecks
    {
        private static Action<object> beforeNativeSiteAim;
        private static Func<object, bool> allowNativeSiteAim;

        private static void NativeSiteAimBefore(object __0) => beforeNativeSiteAim?.Invoke(__0);
        private static bool NativeSiteAimGate(object __0) => allowNativeSiteAim?.Invoke(__0) != false;

        internal static void Run(object context, object host, Player human, Player first, Player second, Action tick, string only = null)
        {
            if (only == null || only == "budget") CheckBudget(context, host, human, first, second);
            if (only == null || only == "extraction" || only == "pylon" || only == "death" || only == "products") CheckExtraction(context, host, human, first, tick, only);
            if (only == null || only == "nearest" || only == "nearest-companion" || only == "separated") CheckWater(host, human, first, tick, only);
            if (only == null || only == "nearest-long") CheckWater(host, human, first, tick, "nearest-long");
            if (only == null || only == "reopen-ranked-water") CheckWater(host, human, first, tick, "reopen-ranked-water");
            if (only == null || only == "middle-bank-water") CheckWater(host, human, first, tick, "middle-bank-water");
            if (only == null || only == "rod-ranking") CheckWater(host, human, first, tick, "rod-ranking");
            if (only == null || only == "bank-angles") CheckWater(host, human, first, tick, "bank-angles");
            if (only == null || only == "bank-unconfirmed") CheckWater(host, human, first, tick, "bank-unconfirmed");
            if (only == null || only == "bank-continuous") CheckWater(host, human, first, tick, "bank-continuous");
            if (only == null || only == "bank-retry-order") CheckWater(host, human, first, tick, "bank-retry-order");
            if (only == null || only == "bank-retry-ineligible") CheckWater(host, human, first, tick, "bank-retry-ineligible");
            if (only == null || only == "bank-retry-route") CheckWater(host, human, first, tick, "bank-retry-route");
            if (only == null || only == "bank-last-angle") CheckWater(host, human, first, tick, "bank-last-angle");
            if (only == null || only == "ranked-automatic-gear") CheckWater(host, human, first, tick, "ranked-automatic-gear");
        }

        private static CompanionTaskIdentity Identity(object host, object actor)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            return new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
        }

        private static CompanionTaskSnapshot Read(object host, CompanionTaskIdentity id, Guid task) =>
            (CompanionTaskSnapshot)Call(host, "GetTask", id.OwnerId, id.ProfileId, task);

        private static void CheckBudget(object context, object host, Player human, Player first, Player second)
        {
            var roles = new[] { first, second }.Select(body => Call(host, "Owned", body)).ToArray();
            var bodies = new[] { first, second };
            var ids = roles.Select(a => Identity(host, a)).ToArray();
            var tasks = new CompanionTaskSnapshot[2];
            var prior = bodies.Select(body => body.frozen).ToArray();
            var action = new CompanionTaskStep("investigate_site", new Dictionary<string, object>
            {
                ["liquid"] = "water", ["purpose"] = "observe", ["relative_to"] = "here", ["radius"] = 75, ["finish"] = "arrive"
            });
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    tasks[i] = (CompanionTaskSnapshot)Call(host, "SubmitTask", ids[i], "现场搜索预算", new[] { action },
                        Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
                    Require(tasks[i].IsActive, "independent field work entered the real queue " + tasks[i].Detail);
                    bodies[i].frozen = true;
                }
                void Pump()
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(context, "UpdateRuntime");
                }
                bool ReadSites(object actor)
                {
                    var current = Get(Get(actor, "TaskWork"), "Current");
                    return (bool)Get(Get(current, "State"), "CandidatesSeeded");
                }
                Pump();
                Require(GetOptional(host, "planningActor") == null, "this exact shared tick has zero eligible bodies");
                int initial = roles.Count(ReadSites);
                Console.WriteLine("R6 BUDGET workers=2 cc=2 seeded=" + initial + " active=" + ids.Where((id, i) => Read(host, id, tasks[i].TaskId).IsActive).Count());
                Require(initial == 0, "zero actor grants start zero scouting slices and both tasks remain active");
                first.frozen = false;
                Pump();
                Require(ReadSites(roles[0]) && !ReadSites(roles[1]), "only the recovered body's real scouting starts");
                second.frozen = false;
                for (int turn = 0; turn < 4 && !ReadSites(roles[1]); turn++) Pump();
                Require(ReadSites(roles[1]), "the second active task resumes under round-robin allocation");
                Console.WriteLine("R6 BUDGET independent roles progress after recovery 1/1");
            }
            finally
            {
                for (int i = 0; i < 2; i++)
                {
                    bodies[i].frozen = prior[i];
                    if (tasks[i] != null) Call(host, "StopTask", ids[i].OwnerId, ids[i].ProfileId, null);
                }
            }
        }

        private static int extractionFixtureRolls;

        private static void SeedNativeExtraction(out UnifiedRandom __state)
        {
            __state = Main.rand;
            // Two native rolls yield distinct stackable ores. Vanilla excludes
            // all four coin types from passive world-item combining.
            Main.rand = new UnifiedRandom(extractionFixtureRolls++ == 0 ? 6 : 8);
        }

        private static Exception RestoreNativeExtractionRandom(UnifiedRandom __state, Exception __exception)
        {
            Main.rand = __state;
            return __exception;
        }

        private static void CheckExtraction(object context, object host, Player human, Player body, Action tick, string only)
        {
            var actor = Call(host, "Owned", body);
            var id = Identity(host, actor);
            var profile = (CompanionProfile)Get(actor, "Profile");
            var originalBehavior = profile.Behavior.Clone();
            var oldFeet = body.Bottom;
            var oldHuman = human.Bottom;
            var oldVelocity = body.velocity;
            var inventory = body.inventory.ToArray();
            var pylons = Main.PylonSystem;
            var worldSurface = Main.worldSurface;
            var spawnX = Main.spawnTileX;
            var spawnY = Main.spawnTileY;
            var nearbyNpcs = Main.npc.Take(2).ToArray();
            const int x = 52, floor = 73;
            var saved = new Dictionary<Point, Tile>();
            try
            {
                for (int column = 39; column <= 79; column++)
                    for (int row = floor - 5; row <= floor; row++)
                    {
                        saved.Add(new Point(column, row), Main.tile[column, row]);
                        Main.tile[column, row] = new Tile();
                        if (row == floor) NativeToolsChecks.Tile(column, row, TileID.Stone);
                    }
                for (int column = 0; column < 3; column++)
                    for (int row = 0; row < 3; row++)
                    {
                        var tile = Main.tile[x + column - 1, floor - 3 + row];
                        tile.active(true);
                        tile.type = TileID.Extractinator;
                        tile.frameX = (short)(column * 18);
                        tile.frameY = (short)(row * 18);
                    }
                Vector2 stand = new Vector2((x - 3) * 16 + 8, floor * 16);
                Main.spawnTileX = x - 3;
                Main.spawnTileY = floor;
                body.Bottom = human.Bottom = stand;
                body.fallStart = body.fallStart2 = (int)(body.position.Y / 16f);
                body.velocity = Vector2.Zero;
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                for (int slot = 0; slot < body.inventory.Length; slot++) body.inventory[slot] = new Item();
                body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 7 };
                body.releaseUseItem = true;
                var follow = originalBehavior.Clone();
                follow.Follow = true;
                Call(host, "SetBehavior", id.ProfileId, follow);
                tick();
                object anchor = Call(host, "CaptureTaskSendAnchor", human);
                string ObserveStation()
                {
                    var witness = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", Identity(host, actor), "observe_tiles",
                        new Dictionary<string, object> { ["around"] = "here", ["radius"] = 6, ["tile_type"] = (int)TileID.Extractinator }, anchor);
                    var rowText = witness.Detail.Split('；').FirstOrDefault(row => row.StartsWith("(" + x + "," + (floor - 2) + ")", StringComparison.Ordinal));
                    Require(rowText != null, "the consumable uses a native observed extraction station: " + witness.Detail);
                    return rowText.Substring(rowText.LastIndexOf("· ", StringComparison.Ordinal) + 2).Split(' ')[0];
                }
                string reference = ObserveStation();
                CompanionTaskStep Extract(int amount) => new CompanionTaskStep("extract_item", new Dictionary<string, object>
                { ["target"] = reference, ["item_type"] = (int)ItemID.SiltBlock, ["amount"] = amount });
                var methodType = host.GetType().GetMethod("SubmitGoalTask", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).GetParameters()[15].ParameterType;
                var source = new Point(46, floor - 4);
                var destination = new Point(65, floor - 4);
                CompanionTaskSnapshot StartWork(string method, CompanionTaskStep operation) => (CompanionTaskSnapshot)Call(host, "SubmitGoalTask", id,
                    "按原任务真实作业", new[] { operation }, anchor, Guid.NewGuid(), Guid.NewGuid(), true, null, null, 0, null,
                    null, 0L, false, false, Enum.Parse(methodType, method), source, destination, null);
                CompanionTaskSnapshot Start(string method, int amount = 2) => StartWork(method, Extract(amount));
                int Silt() => body.inventory.Where(item => item.type == ItemID.SiltBlock).Sum(item => item.stack);
                void RecoverAtStation()
                {
                    body.Bottom = stand;
                    body.fallStart = body.fallStart2 = (int)(body.position.Y / 16f);
                    body.velocity = Vector2.Zero;
                    Call(Get(actor, "Behavior"), "PositionChanged", body);
                }
                if (only == "death")
                {
                    NativeCompanionFieldChatChecks.CheckExtractionContinuation(host, body, ObserveStation, tick);
                    return;
                }
                if (only == null || only == "pylon")
                {
                    Main.PylonSystem = new TeleportPylonsSystem();
                    var mandatory = Start("RequirePylon");
                    for (int frame = 0; frame < 100; frame++) tick();
                    Console.WriteLine("R6 WORK required-pylon-without-match debit=" + (7 - Silt()));
                    Require(Silt() == 7, "being in native range never substitutes for the required authoritative two-pylon trip");
                    Call(host, "StopTask", id.OwnerId, id.ProfileId, null);
                    CheckChestBeforeTravel();
                    CheckMiningBeforeTravel();
                    Main.worldSurface = floor - 16;
                    if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null) NetManager.Instance.Register<NetTeleportPylonModule>();
                    NativeCompanionFacilityFollowChecks.PlacePylon(source.X, source.Y, TeleportPylonType.Victory);
                    NativeCompanionFacilityFollowChecks.PlacePylon(destination.X, destination.Y, TeleportPylonType.Underground);
                    Main.npc[0] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Guide, 0, destination.X + 2, floor);
                    Main.npc[1] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Merchant, 1, destination.X + 3, floor);
                    RecoverAtStation();
                    var actual = Start("RequirePylon", 1);
                    var navigator = Get(Get(actor, "Behavior"), "Navigator");
                    bool receipt = false, physicalHop = false;
                    float previous = body.Bottom.X;
                    for (int frame = 0; frame < 760 && Read(host, id, actual.TaskId).IsActive; frame++)
                    {
                        tick();
                        physicalHop |= body.Bottom.X - previous >= 10 * 16 && Math.Abs(body.Bottom.X / 16f - destination.X) < 4f;
                        previous = body.Bottom.X;
                        receipt |= (bool)Call(navigator, "HasTaskPylonReceipt", actual.TaskId, source, destination);
                        if (frame % 120 == 0)
                            Console.WriteLine("R6 WORK TRANSIT frame=" + frame + " feet=" + body.Bottom +
                                " pylons=" + Get(navigator, "PylonCandidates") + " query=" + Get(navigator, "QueryStatus") +
                                " mobility=" + Get(Get(actor, "Mobility"), "Action") + "/" + Get(Get(actor, "Mobility"), "Result"));
                        Require(Silt() == 7 || receipt && physicalHop, "any actual debit after a mandatory route must follow a native physical hop and matched receipt");
                    }
                    Require(receipt && physicalHop && Silt() == 6 && Read(host, id, actual.TaskId).State == "succeeded",
                        "actual native tower travel then the original reachable station debits once: " + Read(host, id, actual.TaskId).Detail +
                        " receipt=" + receipt + " physical=" + physicalHop + " feet=" + body.Bottom);
                    Console.WriteLine("R6 WORK matched-pylon-receipt=True native-jump=True one-debit=True");
                    body.inventory[0] = new Item(ItemID.SiltBlock) { stack = 7 };
                    if (only == "pylon") return;
                }
                bool compareProducts = only == null || only == "products";
                var normal = Start("Walk");
                var job = Get(actor, "TaskWork");
                var rolls = new Harmony("JueMingR.Tests.ExtractionStackableProduct");
                extractionFixtureRolls = 0;
                try
                {
                    if (compareProducts)
                        rolls.Patch(AccessTools.Method(typeof(ExtractinatorHelper), nameof(ExtractinatorHelper.RollExtractinatorDrop)),
                            prefix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(SeedNativeExtraction)),
                            finalizer: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(RestoreNativeExtractionRandom)));
                    for (int frame = 0; frame < 240 && (Silt() > 5 || GetOptional(actor, "TaskWorldHand") != null); frame++) tick();
                }
                finally
                {
                    if (compareProducts) rolls.UnpatchAll(rolls.Id);
                }
                Require(Silt() == 5 && GetOptional(actor, "TaskWorldHand") == null && Read(host, id, normal.TaskId).IsActive,
                    "two native extraction debits released their hand, before the observation tail: " + Read(host, id, normal.TaskId).Detail);
                var cancelled = (CompanionTaskSnapshot)Call(host, "StopTask", id.OwnerId, id.ProfileId, normal.TaskId);
                bool pending = (bool)Call(host, "HasUnsettledResource", job);
                Console.WriteLine("R6 WORK stopped debit=2 amount=" + cancelled.Attempts.Last().Completed + " pending=" + pending);
                Require(cancelled.State == "cancelled" && cancelled.Attempts.Last().Completed == 2 && !pending,
                    "settled inputs remain on the original stopped execution and cannot lock a later attempt");
                if (compareProducts)
                {
                    var drops = (IDictionary)Get(host, "extractionDrops");
                    var native = drops.Values.Cast<object>().Where(drop => ReferenceEquals(Get(Get(drop, "Owner"), "Job"), job))
                        .Select(drop => (WorldItem)Get(drop, "Item")).Where(drop => drop.active && !drop.IsAir).OrderBy(drop => drop.whoAmI).ToArray();
                    Require(native.Length >= 2, "both actual extraction products retain individual native birth identities");
                    var mixed = native[0];
                    var pure = native[1];
                    Require(extractionFixtureRolls == 2 && mixed.type != pure.type &&
                        mixed.inner.CanPassivelyStackInWorld() && mixed.stack <= mixed.maxStack - 3,
                        $"the two original rolls supply distinct outputs and a legally stackable original: {mixed.type}/{pure.type}");
                    pure.position += new Vector2(96, 0);
                    int originalCount = mixed.stack;
                    var hooks = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks", true);
                    var enter = hooks.GetMethod("Enter", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                    using ((IDisposable)enter.Invoke(null, new[] { actor, mixed.Center, (object)true, false }))
                    {
                        int foreignSlot = Item.NewItem(new EntitySource_WorldEvent(), mixed.Center, mixed.type,
                            3, mixed.prefix, NewItemOwnership.ReserveForLocalPlayer);
                        Require(foreignSlot > mixed.whoAmI, "the unrelated like-kind world drop is eligible to merge into the original earlier slot");
                        var foreign = Main.item[foreignSlot];
                        Console.WriteLine($"R6 WORK COMBINE original={mixed.type}@{mixed.whoAmI} foreign={foreign.type}@{foreignSlot} " +
                            $"reserved={mixed.playerIndexTheItemIsReservedFor}/{foreign.playerIndexTheItemIsReservedFor} actor={Main.myPlayer}");
                        mixed.TryCombiningIntoNearbyItems();
                        Require(mixed.stack >= originalCount + 3 && foreign.IsAir,
                            "the original native world operation really merged foreign items into the tracked world entity");
                        Call(body, "PickupItem", mixed);
                    }
                    Require(!Read(host, id, normal.TaskId).Attempts.Last().Detail.Contains("确认入包"),
                        "the real mixed stack cannot claim extraction inventory credit, even after this body's native pickup");
                    var beforeRevival = id;
                    body.KillMe(PlayerDeathReason.ByCustomReason("验证原提炼产物复活后归账"), 999, 0);
                    Require(body.dead && pure.active && ReferenceEquals(Main.item[pure.whoAmI], pure),
                        "actual softcore death preserves the same pure original world item");
                    body.respawnTimer = 1;
                    NativeQuickItemChecks.Until(() => { tick(); return !body.dead; });
                    id = Identity(host, actor);
                    Require(id.Activation != beforeRevival.Activation && id.WorldSession == beforeRevival.WorldSession,
                        "the pure original item's actual recipient has a renewed body activation in this world");
                    using ((IDisposable)enter.Invoke(null, new[] { actor, pure.Center, (object)true, false }))
                    {
                        Require(pure.active && !pure.IsAir, "a second exact extraction result remains separate from the mixed item");
                        Call(body, "PickupItem", pure);
                    }
                    var credited = Read(host, id, normal.TaskId);
                    Require(credited.State == "cancelled" && credited.Attempts.Last().AttemptId == cancelled.Attempts.Last().AttemptId &&
                        credited.Attempts.Last().Completed == 2 && credited.Attempts.Last().Detail.Contains("确认入包"),
                        "actual unmerged late pickup credits the original stopped attempt without executing a tail");
                    Console.WriteLine("R6 WORK PRODUCTS native-mixed-credit=0 pure-late-credit=old-attempt");
                    Console.WriteLine($"PASS FOLLOWUP extraction same pure item={pure.whoAmI} old-activation={beforeRevival.Activation} " +
                        $"new-activation={id.Activation} credit=original-attempt");
                    RecoverAtStation();
                    anchor = Call(host, "CaptureTaskSendAnchor", human);
                    reference = ObserveStation();
                }
                var replacement = Start("Walk");
                for (int frame = 0; frame < 270 && Read(host, id, replacement.TaskId).IsActive; frame++) tick();
                Require(Read(host, id, replacement.TaskId).State == "succeeded" && Silt() == 3 &&
                    (Guid)Get(actor, "TaskControlId") == Guid.Empty,
                    "next legitimate native attempt debits exactly its own two inputs and releases the job's work stance");
                var bodyAtFinish = body.Bottom;
                var ownerAtFinish = human.Bottom;
                bool ownerStair = human.stairFall;
                bool ownerLeft = human.controlLeft, ownerRight = human.controlRight;
                var input = Get(context, "Input");
                // The native route may reach the machine from the far side.
                // Walk away from that actual body so the player creates a
                // real separation instead of walking back into Follow range.
                int direction = ownerAtFinish.X <= bodyAtFinish.X ? -1 : 1;
                float OwnerWalk() => (human.Bottom.X - ownerAtFinish.X) * direction;
                float FollowWalk() => (body.Bottom.X - bodyAtFinish.X) * direction;
                try
                {
                    for (int frame = 0; frame < 240 && (OwnerWalk() < 100 || FollowWalk() < 56); frame++)
                    {
                        NativeToolExecutionChecks.Sample(context, input, human.Center, false, OwnerWalk() < 140 ? direction : 0);
                        human.Update(human.whoAmI);
                        tick();
                    }
                    int effectiveFollow = (int)Call(host, "EffectiveFollow", (CompanionProfile)Get(actor, "Profile"));
                    Require(effectiveFollow == 1 && OwnerWalk() >= 100 && FollowWalk() >= 56,
                        $"old ordinary Follow walks the body toward the owner after work: owner={ownerAtFinish}->{human.Bottom} " +
                        $"body={bodyAtFinish}->{body.Bottom} forward={FollowWalk()} effective={effectiveFollow}");
                    Console.WriteLine($"R6 WORK replacement debit=2 native total=4 held=false follow-real=True " +
                        $"owner={ownerAtFinish}->{human.Bottom} body={bodyAtFinish}->{body.Bottom}");
                }
                finally
                {
                    human.Bottom = ownerAtFinish;
                    human.velocity = Vector2.Zero;
                    human.stairFall = ownerStair;
                    human.controlLeft = ownerLeft;
                    human.controlRight = ownerRight;
                    NativeToolExecutionChecks.Sample(context, input, human.Center, false);
                }
                if (only == null)
                {
                    RecoverAtStation();
                    NativeCompanionFieldChatChecks.CheckExtractionContinuation(host, body, ObserveStation, tick);
                }

                void CheckMiningBeforeTravel()
                {
                    RecoverAtStation();
                    var ore = new Point(x - 4, floor - 1);
                    NativeToolsChecks.Tile(ore.X, ore.Y, TileID.Copper);
                    var originalPickSlot = body.inventory[1];
                    body.inventory[1] = new Item(ItemID.CopperPickaxe);
                    try
                    {
                        var mining = new CompanionTaskStep("mine_area", new Dictionary<string, object>
                        { ["destination"] = "companion", ["tile_type"] = (int)TileID.Copper,
                            ["amount"] = 1, ["mode"] = "break", ["radius"] = 4 });
                        var blocked = StartWork("RequirePylon", mining);
                        for (int frame = 0; frame < 80 && Read(host, id, blocked.TaskId).IsActive; frame++) tick();
                        Require(Main.tile[ore.X, ore.Y].active() && Main.tile[ore.X, ore.Y].type == TileID.Copper &&
                            Read(host, id, blocked.TaskId).Attempts.All(row => row.Completed == 0),
                            "a real in-range ore block remains intact without a required pylon arrival");
                        Call(host, "StopTask", id.OwnerId, id.ProfileId, null);

                        var normalMining = StartWork("Walk", mining);
                        for (int frame = 0; frame < 130 && Read(host, id, normalMining.TaskId).IsActive; frame++) tick();
                        var finished = Read(host, id, normalMining.TaskId);
                        Require(!Main.tile[ore.X, ore.Y].active() && finished.State == "succeeded" &&
                            finished.Attempts.Any(row => row.Operation == "mine_area" && row.Completed == 1),
                            "the same real near ore can be broken through native mining when walking is authorized: " + finished.Detail);
                        Console.WriteLine("R6 WORK near-ore missing-required-pylon=0 normal-native-break=1");
                    }
                    finally { body.inventory[1] = originalPickSlot; }
                }

                void CheckChestBeforeTravel()
                {
                    int index = Array.FindIndex(Main.chest, entry => entry == null);
                    var spot = new Point(46, floor - 2);
                    for (int column = 0; column < 2; column++)
                        for (int row = 0; row < 2; row++)
                        {
                            var tile = Main.tile[spot.X + column, spot.Y + row];
                            tile.active(true); tile.type = TileID.Containers;
                            tile.frameX = (short)(column * 18); tile.frameY = (short)(row * 18);
                        }
                    var chest = Chest.CreateWorldChest(index, spot.X, spot.Y);
                    try
                    {
                        chest.item[0] = new Item(ItemID.Gel) { stack = 2 };
                        var visible = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", id, "resource_sources",
                            new Dictionary<string, object> { ["item_type"] = (int)ItemID.Gel }, anchor);
                        string prefix = "chest:" + index + ":" + spot.X + ":" + spot.Y + ":";
                        string chestToken = visible.Detail.Split('，').FirstOrDefault(row => row.StartsWith(prefix, StringComparison.Ordinal))?.Split(' ')[0];
                        Require(chestToken != null && (bool)Call(host, "TaskChestReachable", actor, chest, true),
                            "the real registered chest is natively reachable before any travel: " + visible.Detail);
                        var withdrawal = new CompanionTaskStep("transfer_item", new Dictionary<string, object>
                        { ["source"] = chestToken, ["destination"] = "self_inventory", ["item_type"] = (int)ItemID.Gel, ["amount"] = 1 });
                        int Bag() => body.inventory.Where(slot => slot.type == ItemID.Gel).Sum(slot => slot.stack);
                        var blocked = StartWork("RequirePylon", withdrawal);
                        for (int frame = 0; frame < 24 && Read(host, id, blocked.TaskId).IsActive; frame++) tick();
                        Require(chest.item[0].stack == 2 && Bag() == 0, "without the required route the two real transfer endpoints remain unchanged");
                        Call(host, "StopTask", id.OwnerId, id.ProfileId, null);
                        var normalChest = StartWork("Walk", withdrawal);
                        for (int frame = 0; frame < 120 && Read(host, id, normalChest.TaskId).IsActive; frame++) tick();
                        Require(chest.item[0].stack == 1 && Bag() == 1, "a normal near world chest moves only the one authorized unit between real slots");
                        Console.WriteLine("R6 WORK world-chest near-missing-required-transfer=0 normal-transfer=1");
                    }
                    finally
                    {
                        Chest.RemoveChest(index);
                        for (int column = 0; column < 2; column++)
                            for (int row = 0; row < 2; row++) Main.tile[spot.X + column, spot.Y + row] = new Tile();
                    }
                }
            }
            finally
            {
                Call(host, "StopTask", id.OwnerId, id.ProfileId, null);
                Main.PylonSystem = pylons;
                Main.worldSurface = worldSurface;
                Main.spawnTileX = spawnX;
                Main.spawnTileY = spawnY;
                Call(host, "SetBehavior", id.ProfileId, originalBehavior);
                for (int i = 0; i < nearbyNpcs.Length; i++) Main.npc[i] = nearbyNpcs[i];
                foreach (var pair in saved) Main.tile[pair.Key.X, pair.Key.Y] = pair.Value;
                Array.Copy(inventory, body.inventory, inventory.Length);
                body.Bottom = oldFeet;
                human.Bottom = oldHuman;
                body.velocity = oldVelocity;
                Call(Get(actor, "Behavior"), "PositionChanged", body);
            }
        }

        private static void CheckWater(object host, Player human, Player body, Action tick, string only)
        {
            const int width = 340, height = 200, surface = 130, baseline = 136;
            var actor = Call(host, "Owned", body);
            var id = Identity(host, actor);
            var memory = Get(host, "SharedWorldMemory");
            var priorTiles = Main.tile;
            var priorWorld = Main.ActiveWorldFileData;
            var priorMap = Main.Map;
            var priorId = priorWorld.UniqueId;
            var priorWidth = Main.maxTilesX;
            var priorHeight = Main.maxTilesY;
            var priorRight = Main.rightWorld;
            var priorBottom = Main.bottomWorld;
            var bodyFeet = body.Bottom;
            var humanFeet = human.Bottom;
            var velocity = body.velocity;
            var items = body.inventory.ToArray();
            uint memoryTick = 22000;
            try
            {
                priorWorld.UniqueId = Guid.NewGuid();
                Main.maxTilesX = width; Main.maxTilesY = height;
                Main.rightWorld = width * 16; Main.bottomWorld = height * 16;
                Main.Map = new WorldMap(width, height);
                Main.tile = new Tile[width, height];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        Main.tile[x, y] = new Tile();
                        if (y >= baseline) NativeToolsChecks.Tile(x, y, TileID.Stone);
                    }
                void Pool(Rectangle area)
                {
                    for (int x = area.Left; x < area.Right; x++)
                        for (int y = area.Top; y < area.Bottom; y++)
                            if (x < area.Left + 1 || x >= area.Right - 1) NativeToolsChecks.Tile(x, y, TileID.Stone);
                            else Main.tile[x, y] = new Tile { liquid = 255 };
                }
                void Index() => NativeQuickItemChecks.Until(() =>
                {
                    Call(memory, "Update", (ulong)++memoryTick);
                    return (bool)Get(memory, "DocumentsLoaded") && ((string)Get(memory, "SiteCoverage")).Contains("68000/68000");
                });
                object PlaceStart(int humanColumn, int bodyColumn)
                {
                    human.Bottom = new Vector2(humanColumn * 16 + 8, baseline * 16);
                    body.Bottom = new Vector2(bodyColumn * 16 + 8, baseline * 16);
                    body.fallStart = body.fallStart2 = (int)(body.position.Y / 16f);
                    body.velocity = Vector2.Zero;
                    Call(Get(actor, "Behavior"), "PositionChanged", body);
                    for (int i = 0; i < body.inventory.Length; i++) body.inventory[i] = new Item();
                    body.inventory[0] = new Item(ItemID.WoodFishingPole);
                    body.inventory[1] = new Item(ItemID.MasterBait) { stack = 40 };
                    return Call(host, "CaptureTaskSendAnchor", human);
                }
                CompanionTaskSnapshot Start(string title, object anchor, Dictionary<string, object> scope)
                {
                    var args = new Dictionary<string, object>(scope) { ["finish"] = "fish" };
                    return (CompanionTaskSnapshot)Call(host, "SubmitTask", id, title,
                        new[] { new CompanionTaskStep("investigate_site", args) }, anchor, Guid.NewGuid());
                }
                void RetireMeasuredLine(CompanionTaskSnapshot task, Projectile witnessed)
                {
                    var key = witnessed.key;
                    var stopped = (CompanionTaskSnapshot)Call(host, "StopTask", id.OwnerId, id.ProfileId, task.TaskId);
                    bool OldLineRemains() => Main.projectile.Any(shot => shot.active && shot.bobber &&
                        shot.owner == body.whoAmI && shot.key == key);
                    int frames = 0;
                    while (OldLineRemains() && frames < 160)
                    {
                        tick();
                        frames++;
                    }
                    Require(stopped.TaskId == task.TaskId && stopped.State == "cancelled" && !OldLineRemains() &&
                        NativeCompanionFishingLineChecks.OwnedBobber(body) == null,
                        "the previous real cast finishes its original native stop before the next pond task");
                    Console.WriteLine($"R6 WATER retired previous native float={key} frames={frames} task={stopped.State}");
                }
                if (only == "ranked-automatic-gear")
                {
                    Pool(new Rectangle(210, surface, 27, 6));
                    var anchor = PlaceStart(245, 245);
                    Index();
                    CheckRankedAutomaticGear(host, actor, body, id, tick, anchor, Start, RetireMeasuredLine);
                    return;
                }
                if (only == "rod-ranking" || only == "bank-angles" || only == "bank-unconfirmed" ||
                    only == "bank-continuous" || only == "bank-retry-order" || only == "bank-retry-ineligible" || only == "bank-retry-route" ||
                    only == "bank-last-angle")
                {
                    var probe = new RankedFishingProbe(host, human, body, actor, id, memory, surface, baseline,
                        tick, Pool, PlaceStart, Index, Start, RetireMeasuredLine);
                    if (only == "rod-ranking") probe.CheckFishingRodRank();
                    else if (only == "bank-unconfirmed") probe.CheckUnconfirmedBankYield();
                    else if (only == "bank-continuous") probe.CheckContinuousBankHandoff();
                    else if (only == "bank-retry-order" || only == "bank-retry-ineligible" || only == "bank-retry-route")
                        probe.CheckRetryAcrossPools(ineligibleRival: only == "bank-retry-ineligible", routeTerrain: only == "bank-retry-route");
                    else if (only == "bank-last-angle") probe.CheckLastRejectedAngle();
                    else probe.CheckFishingBankAngles();
                    return;
                }
                if (only == "reopen-ranked-water")
                {
                    Pool(new Rectangle(210, surface, 27, 6));
                    Pool(new Rectangle(256, surface, 14, 7));
                    var opening = new Rectangle(210, surface - 1, 27, 1);
                    for (int x = opening.Left; x < opening.Right; x++)
                        NativeToolsChecks.Tile(x, opening.Y, TileID.Stone);
                    var anchor = PlaceStart(245, 278);
                    Index();
                    var scope = new Dictionary<string, object>
                    { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 70 };
                    var task = Start("优先比较实际可抛水面", anchor, scope);
                    object work = null;
                    object castB = null;
                    for (int frame = 0; frame < 4200 && castB == null && Read(host, id, task.TaskId).IsActive; frame++)
                    {
                        tick();
                        if (GetOptional(GetOptional(actor, "TaskWork") ?? actor, "Current") is object execution)
                            work = GetOptional(execution, "State");
                        if (GetOptional(actor, "Fishing") is object activity &&
                            GetOptional(activity, "RequiredSiteWater") is Point pool && pool.X >= 257 &&
                            GetOptional(activity, "Cast") is object && (bool)Get(activity, "CompareSiteCast"))
                            castB = activity;
                    }
                    var rejects = GetOptional(work, "RecheckCandidates") as System.Collections.IDictionary;
                    bool ARejected() => rejects != null && rejects.Keys.Cast<(Point Point, bool Clue)>()
                        .Any(key => key.Point.X >= 211 && key.Point.X <= 235);
                    var before = NativeCompanionFishingLineChecks.OwnedBobber(body);
                    Console.WriteLine($"CONT2 REOPEN before edit ARejected={ARejected()} preparingB={castB != null} float={before?.key} " +
                        $"feet={body.Bottom} task={Read(host, id, task.TaskId).Detail}");
                    Require(ARejected() && castB != null && before == null,
                        "same active task rejected enclosed A and prepared B before any original cast");

                    NativeToolsChecks.Tile(72, 84, TileID.Stone);
                    Call(memory, "Mark", new Rectangle(72, 84, 1, 1), true);
                    tick();
                    Require(ARejected() && ReferenceEquals(GetOptional(actor, "Fishing"), castB) &&
                        NativeCompanionFishingLineChecks.OwnedBobber(body) == null,
                        "unrelated edited terrain does not reopen A or restart B's current pre-cast evidence");

                    var outlet = AccessTools.Method(host.GetType(), "TryFishingAim");
                    var editHook = new Harmony("JueMingR.Tests.RankedSiteAimEdit");
                    int bProof = -1;
                    beforeNativeSiteAim = owner =>
                    {
                        if (bProof >= 0 || !ReferenceEquals(owner, actor) ||
                            !(GetOptional(actor, "Fishing") is object current) ||
                            !(GetOptional(current, "RequiredSiteWater") is Point pool) || pool.X < 257 ||
                            !(GetOptional(current, "Cast") is object arc) || !(bool)Get(arc, "Found") ||
                            (bool)Get(current, "CompareSiteCast")) return;
                        Require(ARejected() && NativeCompanionFishingLineChecks.OwnedBobber(body) == null,
                            "the chosen B arc is about to issue its first original fishing use with A still rejected");
                        bProof = ((Point)Get(arc, "WetCell")).X;
                        for (int x = opening.Left; x < opening.Right; x++) Main.tile[x, opening.Y] = new Tile();
                        Call(memory, "Mark", opening, true);
                        Console.WriteLine($"CONT2 REOPEN before native aim B={bProof}, original A's roof opened");
                    };
                    Projectile wet = null;
                    editHook.Patch(outlet, prefix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeSiteAimBefore)));
                    try
                    {
                        for (int i = 0; i < 6700 && wet == null && Read(host, id, task.TaskId).IsActive; i++)
                        { tick(); wet = NativeCompanionFishingLineChecks.WetBobber(body); }
                    }
                    finally
                    {
                        beforeNativeSiteAim = null;
                        editHook.Unpatch(outlet, HarmonyPatchType.Prefix, editHook.Id);
                    }
                    int xWet = wet?.Center.ToTileCoordinates().X ?? -1;
                    Console.WriteLine($"CONT2 REOPEN sameTask={Read(host, id, task.TaskId).TaskId == task.TaskId} " +
                        $"ARejected={ARejected()} executableB={bProof} firstWet={xWet} feet={body.Bottom}");
                    Require(bProof >= 257 && bProof <= 268 && wet != null && xWet >= 211 && xWet <= 235 && !ARejected(),
                        "a related opening during B's native cast check reranks the same task before its first wet bobber");
                    var held = wet.key;
                    for (int i = 0; i < 3; i++) tick();
                    NativeToolsChecks.Tile(268, surface - 1, TileID.Stone);
                    Call(memory, "Mark", new Rectangle(268, surface - 1, 1, 1), true);
                    for (int i = 0; i < 24; i++) tick();
                    Require(NativeCompanionFishingLineChecks.WetBobber(body)?.key.Equals(held) == true,
                        "later terrain change at B leaves the already confirmed A line in place");
                    RetireMeasuredLine(task, wet);
                    return;
                }
                if (only == "middle-bank-water")
                {
                    Pool(new Rectangle(154, surface, 83, 6));
                    Pool(new Rectangle(284, surface, 14, 7));
                    for (int x = 158; x <= 200; x++)
                        NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                    // The reference end of this pool is under high, solid
                    // terrain. The traversable platform stops before the
                    // old end-of-row stand window.
                    for (int x = 218; x <= 257; x++)
                        for (int y = 104; y < surface; y++)
                            NativeToolsChecks.Tile(x, y, TileID.Stone);
                    var anchor = PlaceStart(245, 150);
                    Index();
                    var scope = new Dictionary<string, object>
                    { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 112 };
                    var task = Start("比较长水池中段和另一可抛水面", anchor, scope);
                    Projectile wetA = null;
                    int frames = 0;
                    for (; frames < 6700 && wetA == null && Read(host, id, task.TaskId).IsActive; frames++)
                    {
                        tick();
                        wetA = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (frames % 1200 == 0)
                        {
                            var execution = GetOptional(GetOptional(actor, "TaskWork") ?? actor, "Current");
                            var work = execution == null ? null : GetOptional(execution, "State");
                            var bank = work == null ? null : GetOptional(work, "BankFootings");
                            var upper = work == null ? null : GetOptional(work, "EarlierFishingBank");
                            var travel = GetOptional(actor, "TaskTravel");
                            Console.WriteLine($"CONT2 MIDDLE step={frames} feet={body.Bottom} state={Read(host, id, task.TaskId).Detail} " +
                                $"travel={(travel == null ? null : GetOptional(travel, "Feet"))} cursor={(bank == null ? null : GetOptional(bank, "Next"))} best={upper}");
                        }
                    }
                    int xA = wetA?.Center.ToTileCoordinates().X ?? -1;
                    int stance = body.Bottom.ToTileCoordinates().X;
                    Console.WriteLine($"CONT2 MIDDLE owner=245 start=150 stance={stance} wetA={xA} frames={frames}");
                    Require(wetA != null && xA >= 206 && xA <= 217 && stance >= 185 && stance <= 201,
                        "the first actual self-owned wet float uses the middle platform outside the old end window");
                    RetireMeasuredLine(task, wetA);

                    anchor = PlaceStart(283, 277);
                    scope["radius"] = 22;
                    task = Start("独立核对另一池可实际投竿", anchor, scope);
                    Projectile wetB = null;
                    for (int i = 0; i < 3200 && wetB == null && Read(host, id, task.TaskId).IsActive; i++)
                    { tick(); wetB = NativeCompanionFishingLineChecks.WetBobber(body); }
                    int xB = wetB?.Center.ToTileCoordinates().X ?? -1;
                    Console.WriteLine($"CONT2 MIDDLE independent B wet={xB} with earlier A={xA}");
                    Require(wetB != null && xB >= 285 && xB <= 296 &&
                        Math.Abs(xA - 245) < Math.Abs(xB - 245) && Math.Abs(xB - 245) < 245 - 155,
                        "the middle A cast beats a physically fishable independent B that beats A's initial shore");
                    RetireMeasuredLine(task, wetB);
                    return;
                }
                if (only == "nearest-long")
                {
                    Pool(new Rectangle(154, surface, 83, 6)); // A x=155..235.
                    Pool(new Rectangle(256, surface, 14, 7)); // B x=257..268: 84 wet cells, above the native 75 minimum.
                    for (int x = 158; x <= 232; x++)
                        NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                    var anchor = PlaceStart(245, 150);
                    Index();
                    var scope = new Dictionary<string, object>
                    { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 112 };
                    var ordered = Start("从发话点比较长水池两岸和另一独立水池", anchor, scope);
                    Require(ordered.IsActive, "long water comparison entered the ordinary production investigation");
                    var occupied = new HashSet<int>();
                    bool consideredAnotherShore = false;
                    Point? predictedEntry = null;
                    Projectile floatA = null;
                    int frames = 0;
                    for (; frames < 6200 && floatA == null && Read(host, id, ordered.TaskId).IsActive; frames++)
                    {
                        tick();
                        var task = Read(host, id, ordered.TaskId);
                        var current = GetOptional(GetOptional(actor, "TaskWork") ?? actor, "Current");
                        var comparison = current == null ? null : GetOptional(current, "State");
                        consideredAnotherShore |= comparison != null && GetOptional(comparison, "EarlierFishingBank") != null;
                        if (GetOptional(actor, "Fishing") is object fish && GetOptional(fish, "Cast") is object arc &&
                            (bool)Get(arc, "Found")) predictedEntry = (Point)Get(arc, "WetCell");
                        var position = body.Bottom.ToTileCoordinates().X;
                        occupied.Add(position);
                        floatA = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (frames % 900 == 0) Console.WriteLine($"FOLLOWUP WATER frame={frames} feet={body.Bottom} task={task.Detail}");
                    }
                    int wetA = floatA?.Center.ToTileCoordinates().X ?? -1;
                    Console.WriteLine($"FOLLOWUP WATER selection owner=245 start=150 predicted={predictedEntry} wet={wetA} feet={body.Bottom} visited={occupied.Count} " +
                        $"samePond={consideredAnotherShore} frames={frames} status={Read(host, id, ordered.TaskId).Detail}");
                    if (floatA != null) RetireMeasuredLine(ordered, floatA);
                    else Call(host, "StopTask", id.OwnerId, id.ProfileId, ordered.TaskId);

                    // Keep the original reference, body and B. Seal A at
                    // the height of its existing banks so the positive
                    // comparison does not also raise a wall on the route.
                    for (int x = 155; x <= 235; x++)
                    {
                        Main.tile[x, surface] = new Tile();
                        NativeToolsChecks.Tile(x, surface, TileID.Stone);
                    }
                    Call(memory, "Mark", new Rectangle(155, surface, 81, 1), true);
                    anchor = PlaceStart(245, 150);
                    Index();
                    var onlyB = Start("封住原近池后核对另一处可钓水面", anchor, scope);
                    Projectile floatB = null;
                    int sealedFrames = 0;
                    for (; sealedFrames < 6200 && floatB == null && Read(host, id, onlyB.TaskId).IsActive; sealedFrames++)
                    { tick(); floatB = NativeCompanionFishingLineChecks.WetBobber(body); }
                    int wetB = floatB?.Center.ToTileCoordinates().X ?? -1;
                    Console.WriteLine($"FOLLOWUP WATER sealed A owner=245 start=150 wetB={wetB} frames={sealedFrames} " +
                        $"status={Read(host, id, onlyB.TaskId).Detail}");
                    Require(wetA >= 234 && wetA <= 235 && consideredAnotherShore && occupied.Count >= 25 &&
                        predictedEntry?.X == wetA,
                        "the far legal shore on A beats B and the nearer body's already proved shore is not the chosen cast");
                    Require(wetB >= 257 && wetB <= 268 && Math.Abs(wetA - 245) < Math.Abs(wetB - 245),
                        "sealing only A makes independently reachable B win under the same frozen reference and start");
                    Console.WriteLine($"PASS FOLLOWUP WATER distanceA={Math.Abs(wetA - 245)} distanceB={Math.Abs(wetB - 245)} nativeB={wetB}");
                    RetireMeasuredLine(onlyB, floatB);
                    return;
                }
                if (only == null || only == "nearest" || only == "nearest-companion")
                {
                    Pool(new Rectangle(210, surface, 27, 4));
                    Pool(new Rectangle(256, surface, 14, 7));
                    // Reachable dry sides are bespoke solid ledges at the
                    // actual lake edges, not only nearest water tile marks.
                    var anchor = PlaceStart(245, 278);
                    Index();
                    var criteria = new Dictionary<string, object>
                    { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 70 };
                    var measured = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", id, "query_sites", criteria, anchor);
                    Require(measured.Detail.Contains("当前地形确认液体"), "both pages are known and contain actual indexed waterline evidence: " + measured.Detail);
                    var nearest = Start("按原参照处找最近可钓水面", anchor, criteria);
                    Require(nearest.IsActive, "nearest input is normally admitted: " + nearest.Detail);
                    Projectile wet = null;
                    for (int i = 0; i < 2900 && wet == null && Read(host, id, nearest.TaskId).IsActive; i++)
                    { tick(); wet = NativeCompanionFishingLineChecks.WetBobber(body); }
                    int wetX = wet == null ? -1 : wet.Center.ToTileCoordinates().X;
                    Console.WriteLine("R6 NEAREST origin=245 old-seed=34/12 actual-row=10/12 wet=" + wetX + " body=" + body.Bottom +
                        " work=" + Read(host, id, nearest.TaskId).Detail);
                    Require(wetX >= 211 && wetX <= 235, "the first real bobber is in the nearest originally authorized surface, not the farther seed");
                    RetireMeasuredLine(nearest, wet);
                    if (only != "nearest")
                    {
                        for (int column = 210; column <= 236; column++) NativeToolsChecks.Tile(column, surface - 1, TileID.Stone);
                        Call(memory, "Mark", new Rectangle(210, surface - 1, 27, 1), true);
                        anchor = PlaceStart(245, 245);
                        Index();
                        criteria["relative_to"] = "companion";
                        var grounded = Start("从队友原站位找最近可钓水面", anchor, criteria);
                        Require(grounded.IsActive, "nearest search with default companion origin enters the normal task owner");
                        wet = null;
                        for (int i = 0; i < 4200 && wet == null && Read(host, id, grounded.TaskId).IsActive; i++)
                        { tick(); wet = NativeCompanionFishingLineChecks.WetBobber(body); }
                        wetX = wet == null ? -1 : wet.Center.ToTileCoordinates().X;
                        Console.WriteLine("R6 NEAREST companion=245 nearer-wet-row-sealed=True legal-wet=" + wetX +
                            " work=" + Read(host, id, grounded.TaskId).Detail);
                        Require(wetX >= 257 && wetX <= 268,
                            "a nearer indexed wet row with no legal cast cannot beat the actual farther open water surface");
                        RetireMeasuredLine(grounded, wet);
                    }
                }
                if (only == null || only == "separated")
                {
                    Pool(new Rectangle(99, surface, 50, 7));
                    Call(memory, "Mark", new Rectangle(99, surface, 50, 7), true);
                    var anchor = PlaceStart(104, 174);
                    Index();
                    var criteria = new Dictionary<string, object>
                    { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 58 };
                    var observed = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", id, "query_sites", criteria, anchor);
                    Require(observed.Value != null, "native known lake has an observed location token: " + observed.Detail);
                    var scoped = new Dictionary<string, object> { ["destination"] = "site", ["reference"] = observed.Value };
                    var fixedTask = (CompanionTaskSnapshot)Call(host, "SubmitTask", id, "指定原池", new[] { new CompanionTaskStep("fish_at", scoped) },
                        anchor, Guid.NewGuid());
                    Require(fixedTask.IsActive, "the exact original water target was accepted: " + fixedTask.Detail);
                    object SiteWork() => GetOptional(GetOptional(actor, "TaskWork") ?? actor, "Current") is object execution ? GetOptional(execution, "State") : null;
                    bool measured = false;
                    for (int frame = 0; frame < 250 && fixedTask.IsActive; frame++)
                    {
                        tick();
                        var work = SiteWork();
                        if (work == null || !(GetOptional(work, "PondMeasured") is bool done) || !done || GetOptional(actor, "TaskTravel") == null) continue;
                        measured = true;
                        break;
                    }
                    var beforeSplit = NativeCompanionFishingLineChecks.OwnedBobber(body);
                    Console.WriteLine($"R6 WATER pre-split measured={measured} nativeFloat={beforeSplit?.key} " +
                        $"task={Read(host, id, fixedTask.TaskId).State} feet={body.Bottom}");
                    Require(measured && beforeSplit == null,
                        "the native parent measured the old lake and set a travel goal while no cast existed");
                    const int divider = 124;
                    for (int y = surface; y < surface + 7; y++)
                    {
                        Main.tile[divider, y] = new Tile();
                        NativeToolsChecks.Tile(divider, y, TileID.Stone);
                    }
                    Call(memory, "Mark", new Rectangle(divider, surface, 1, 7), true);
                    Require(Main.tile[104, surface].liquid > 0 && Main.tile[140, surface].liquid > 0 &&
                        Enumerable.Range(surface, 7).All(y => WorldGen.SolidTile(Main.tile[divider, y])),
                        "both native wet components remain above the formula minimum behind the continuous divider");
                    int wetX = -1;
                    for (int i = 0; i < 2600; i++)
                    {
                        tick();
                        var bobber = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (bobber != null) { wetX = bobber.Center.ToTileCoordinates().X; break; }
                        if (!Read(host, id, fixedTask.TaskId).IsActive) break;
                    }
                    Console.WriteLine("R6 POND observed-before-edit=True A=100..123 B=125..147 first-wet=" + wetX +
                        " work=" + Read(host, id, fixedTask.TaskId).Detail);
                    Require(wetX < divider, "the old assigned A can neither create a B cast nor count a real independently wet B float");
                    Call(host, "StopTask", id.OwnerId, id.ProfileId, fixedTask.TaskId);
                    for (int i = 0; i < 20; i++) tick();
                    anchor = PlaceStart(150, 153);
                    criteria["radius"] = 18;
                    var open = Start("重新授权右侧候选范围", anchor, criteria);
                    wetX = -1;
                    for (int i = 0; i < 1700 && Read(host, id, open.TaskId).IsActive; i++)
                    {
                        tick();
                        var bobber = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (bobber != null) { wetX = bobber.Center.ToTileCoordinates().X; break; }
                    }
                    Require(wetX > divider && wetX <= 147, "the now independent B still supports a real cast after separate native authorization: " + wetX);
                    Console.WriteLine("R6 POND separately-authorized-B wet=" + wetX);
                }
            }
            finally
            {
                Call(host, "StopTask", id.OwnerId, id.ProfileId, null);
                priorWorld.UniqueId = priorId;
                Main.tile = priorTiles;
                Main.Map = priorMap;
                Main.maxTilesX = priorWidth; Main.maxTilesY = priorHeight;
                Main.rightWorld = priorRight; Main.bottomWorld = priorBottom;
                body.Bottom = bodyFeet; human.Bottom = humanFeet; body.velocity = velocity;
                Array.Copy(items, body.inventory, items.Length);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
            }
        }
    }
}
