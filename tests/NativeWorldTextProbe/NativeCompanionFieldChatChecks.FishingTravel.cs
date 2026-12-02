using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionFieldChatChecks
    {
        internal static void CheckFishingTravel(object context)
        {
            const int source = 46, exit = 65, bank = 77, pool = 82, floor = 73, pylonRow = floor - 4;
            NativeCompanionGoalSemanticsChecks.PrepareWorld();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            var human = Main.LocalPlayer;
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
            Main.maxTilesX = Main.maxTilesY = 160;
            Main.rightWorld = Main.bottomWorld = 160 * 16;
            Main.Map = new Terraria.Map.WorldMap(160, 160);
            var savedTiles = Main.tile;
            var savedPylons = Main.PylonSystem;
            var savedGuide = Main.npc[0];
            var savedMerchant = Main.npc[1];
            var savedFeet = human.Bottom;
            var savedVelocity = human.velocity;
            int savedSpawnX = Main.spawnTileX, savedSpawnY = Main.spawnTileY;
            double savedSurface = Main.worldSurface;
            if (Main.FishDropsDB == null)
            {
                Main.FishDropsDB = new Terraria.GameContent.FishDropRules.FishDropRuleList();
                new Terraria.GameContent.FishDropRules.GameContentFishDropPopulator(Main.FishDropsDB).Populate();
            }
            try
            {
                Main.worldSurface = pylonRow - 12;
                if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null)
                    NetManager.Instance.Register<NetTeleportPylonModule>();
                TestTrip("required_pylon", "RequirePylon", local: false);
                TestTrip("forbidden_pylon", "ForbidPylon", local: false);
                TestTrip(null, "Automatic", local: true);
                TestTrip("required_pylon", "RequirePylon", local: true);
            }
            finally
            {
                Main.tile = savedTiles;
                Main.PylonSystem = savedPylons;
                Main.npc[0] = savedGuide;
                Main.npc[1] = savedMerchant;
                Main.worldSurface = savedSurface;
                Main.spawnTileX = savedSpawnX;
                Main.spawnTileY = savedSpawnY;
                human.Bottom = savedFeet;
                human.velocity = savedVelocity;
            }

            void TestTrip(string mode, string expected, bool local)
            {
                bool required = mode == "required_pylon";
                Main.PylonSystem = new TeleportPylonsSystem();
                using (var scene = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human,
                    "发送点钓鱼" + expected + (local ? "本地" : "远程"), (local ? bank : source) * 16 + 8, floor, () =>
                    {
                        for (int x = 40; x <= 106; x++) NativeToolsChecks.Tile(x, floor, TileID.Stone);
                        for (int x = pool; x < 101; x++)
                            for (int y = floor - 5; y < floor; y++) Main.tile[x, y].liquid = 255;
                    }))
                {
                    NativeCompanionFacilityFollowChecks.PlacePylon(source, pylonRow, TeleportPylonType.Victory);
                    NativeCompanionFacilityFollowChecks.PlacePylon(exit, pylonRow, TeleportPylonType.Underground);
                    Main.npc[0] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Guide, 0, exit + 3, floor);
                    Main.npc[1] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Merchant, 1, exit + 4, floor);
                    string from = Lang.GetItemNameValue(ItemID.TeleportationPylonVictory);
                    string to = Lang.GetItemNameValue(ItemID.TeleportationPylonUnderground);
                    var body = scene.Body;
                    body.inventory[44] = new Item(ItemID.WoodFishingPole);
                    body.inventory[45] = new Item(ItemID.Worm) { stack = 20 };
                    body.armor[4] = new Item(ItemID.HighTestFishingLine);
                    void Tick()
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        NativeCompanionFishingLineChecks.UpdateActorsAndProjectiles(body);
                        Call(host, "Update", (ulong)Main.GameUpdateCount);
                    }

                    using (var chat = new FieldChat(host, body, Tick))
                    {
                        Vector2 sent = new Vector2(bank * 16 + 8, floor * 16);
                        human.Bottom = sent;
                        string raw = required
                            ? "从" + from + "坐晶塔到" + to + "，再到我发消息的这里钓两条鱼。"
                            : local ? "就在我现在这个岸边钓鱼。" : "别坐晶塔，到我发消息的这里钓两条鱼。";
                        object quantity = local && !required ? null : (object)2;
                        var scope = Tool("scope", ("destination", "here"), ("quantity", quantity)).Arguments;
                        var grant = Tool("grant", ("effect", "fish_at"), ("scope", scope)).Arguments;
                        var fish = quantity == null ? Execute("fish_at", ("destination", "here")) :
                            Execute("fish_at", ("destination", "here"), ("quantity", quantity));
                        chat.Replay(raw, null, (_, request, round) =>
                        {
                            if (required && round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null,
                                Wire("actual-towers", Tool("find_game", ("kind", "observe"), ("operation", "observe_travel"))));
                            if (round == (required ? 2 : 1))
                            {
                                if (required) Require(Result(request, "actual-towers").Output.Contains(from) &&
                                    Result(request, "actual-towers").Output.Contains(to),
                                    "both specified original towers are observed before admission: " + Result(request, "actual-towers").Output);
                                return NativeCompanionContinuityChecks.ProtocolReply(null, Wire("at-send-point", fish));
                            }
                            var admitted = Result(request, "at-send-point");
                            Require(!admitted.IsError, "native fishing admission: " + admitted.Output);
                            return new LlmTurn("按实际回执继续。", Array.Empty<LlmToolCall>(), "{}");
                        }, meaning: Meaning(raw, "commission", mode, new[] { grant }, required ? from : null, required ? to : null));
                        var initial = chat.Current;
                        Guid taskId = initial.TaskId;
                        Require(initial.GoalId != Guid.Empty && initial.State == "accepted", "the production conversation admitted the fishing commission");
                        var job = Get(chat.Actor, "TaskWork");
                        if (required)
                            Require((Point)Get(job, "SourcePylon") == new Point(source, pylonRow) &&
                                (Point)Get(job, "DestinationPylon") == new Point(exit, pylonRow),
                                "the accepted task binds the two observed native pylon identities");
                        var navigator = Get(Get(chat.Actor, "Behavior"), "Navigator");
                        var departure = body.Bottom;
                        bool sawTravel = false, sawActualWalk = false;
                        bool paused = false;
                        int jumps = 0;
                        Vector2 pylonExit = default;
                        Projectile bobber = null;
                        if (!local || !required) human.Bottom = new Vector2(42 * 16 + 8, floor * 16);
                        for (int tick = 0; tick < 1300 && bobber == null; tick++)
                        {
                            Vector2 before = body.Bottom;
                            Tick();
                            float displacement = Vector2.Distance(before, body.Bottom);
                            if (displacement > 100f) jumps++;
                            if (body.controlRight && body.velocity.X > 1 && displacement < 16)
                                sawActualWalk |= !required || pylonExit != default;
                            if (pylonExit == default && (bool)Get(navigator, "PylonConfirmed")) pylonExit = body.Bottom;
                            var activeTravel = GetOptional(chat.Actor, "TaskTravel");
                            if (activeTravel != null && GetOptional(chat.Actor, "Fishing") == null)
                            {
                                sawTravel = true;
                                Require(Get(activeTravel, "Method").ToString() == expected,
                                    "the active task hands its admitted movement policy to the body");
                                if (!required && !local && !paused)
                                {
                                    var identity = (CompanionTaskIdentity)Get(job, "Identity");
                                    Require(((CompanionTaskSnapshot)Call(host, "PauseTask", identity, taskId, true)).State == "paused",
                                        "the original send-point route can be paused before fishing");
                                    for (int wait = 0; wait < 12; wait++) Tick();
                                    Require(GetOptional(chat.Actor, "Fishing") == null &&
                                        ((CompanionTaskSnapshot)Call(host, "PauseTask", identity, taskId, false)).State == "running" &&
                                        ReferenceEquals(activeTravel, Get(chat.Actor, "TaskTravel")) &&
                                        Get(activeTravel, "Method").ToString() == expected,
                                        "resume returns the same frozen route and forbidden-pylon policy to the body");
                                    paused = true;
                                }
                            }
                            var currentActivity = GetOptional(chat.Actor, "Fishing");
                            if (currentActivity != null && (bool)Get(currentActivity, "CastConfirmed"))
                                bobber = NativeCompanionFishingLineChecks.WetBobber(body);
                            if (local && required && !chat.Current.IsActive) break;
                        }

                        var activity = GetOptional(chat.Actor, "Fishing");
                        if (local && required)
                        {
                            Require(chat.Current.TaskId == taskId && chat.Current.State == "failed" &&
                                chat.Current.Attempts.Any(attempt => attempt.Reason == "travel_finished" && attempt.Detail.Contains("晶塔")) &&
                                activity == null && !Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI) && !sawTravel &&
                                pylonExit == default && jumps == 0 && Vector2.DistanceSquared(departure, body.Bottom) < 16 * 16,
                                "mandatory transport from the exact fishing stand receives its own failure and leaves no cast or pylon receipt: " + chat.Current.Detail);
                            Console.WriteLine($"PASS mandatory pylon at the fixed original fishing stand: feet={body.Bottom}, transfers={jumps}, casts=0, attempt=travel_finished.");
                            return;
                        }
                        Console.WriteLine($"FISH HERE mode={expected} start={departure} send={sent} liveOwner={human.Bottom} feet={body.Bottom} " +
                            $"request={GetOptional(activity, "RequestedFeet")} confirmed={GetOptional(activity, "CastConfirmed")} " +
                            $"travel={sawTravel} walk={sawActualWalk} resumed={paused} nativeExit={pylonExit} relocations={jumps} wet={bobber?.Center} task={chat.Current.Detail}");
                        Require(activity != null && (bool)Get(activity, "CastConfirmed") && bobber != null &&
                            (Vector2)Get(activity, "RequestedFeet") == sent && Math.Abs(body.Bottom.X - sent.X) <= 32 &&
                            bobber.Center.X >= pool * 16 && bobber.Center.X < 101 * 16 && chat.Current.TaskId == taskId,
                            "the original wet float belongs to the same body and frozen bank after its sender moved elsewhere");
                        if (local)
                        {
                            for (int tick = 0; tick < 16; tick++) Tick();
                            Require(!sawTravel && jumps == 0 && Vector2.DistanceSquared(departure, body.Bottom) <= 16 * 16 &&
                                chat.Current.State == "succeeded" && ReferenceEquals(GetOptional(chat.Actor, "Fishing"), activity) &&
                                NativeCompanionFishingLineChecks.WetBobber(body) != null,
                                "already local native fishing uses the actual current bank and retains its line");
                            return;
                        }
                        Require(sawTravel && sawActualWalk && jumps == (required ? 1 : 0) &&
                            (required ? Math.Abs(pylonExit.X - (exit * 16 + 18)) <= 3f && body.Bottom.X > pylonExit.X + 72f :
                                pylonExit == default && paused), "the fixed send-point task consumes its requested transport before ordinary local fishing");
                        if (!required) return;

                        var work = Get(Get(job, "Current"), "State");
                        NativeCompanionFishingLineChecks.DefineBite(bobber, ItemID.Bass);
                        for (int tick = 0; tick < 260 && (int)Get(work, "Caught") < 1; tick++) Tick();
                        Require((int)Get(work, "Caught") == 1 && chat.Current.IsActive &&
                            body.inventory.Any(item => item.type == ItemID.Bass), "one original fish counts towards the still-active two-fish commission");
                        const string late = "这次改一下，不要坐晶塔，剩下的走过去。";
                        chat.Replay(late, null, (_, request, round) =>
                        {
                            if (round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null,
                                Wire("too-late", Tool("revise_goal_travel", ("goal_id", initial.GoalId.ToString("N")), ("mode", "walk"))));
                            var refused = Result(request, "too-late");
                            Require(refused.IsError && refused.Output.Contains("travel_finished"),
                                "the actual conversation reports that this fishing stage has no remaining trip: " + refused.Output);
                            return new LlmTurn("留在当前钓位继续。", Array.Empty<LlmToolCall>(), "{}");
                        }, meaning: Meaning(late, "revise", "walk"));
                        Vector2 after = body.Bottom;
                        for (int tick = 0; tick < 36; tick++) Tick();
                        Require(chat.Current.GoalId == initial.GoalId && chat.Current.TaskId == taskId && chat.Current.IsActive &&
                            ReferenceEquals(GetOptional(chat.Actor, "Fishing"), activity) && (int)Get(work, "Caught") == 1 &&
                            Get(job, "TravelMethod").ToString() == expected && Vector2.DistanceSquared(after, body.Bottom) < 16 * 16 &&
                            !chat.ActionReceipt("已受理当前目标的交通改法"),
                            "past wet fishing keeps the same activity, real catch count and settled method without another transfer");
                        Console.WriteLine($"PASS fixed send-point fishing: native Bass 1/2, late travel_finished, original goal/task and dry footing {body.Bottom} retained.");
                    }
                }
            }

            LlmToolResult Result(LlmRequest request, string id) => request.Messages
                .Where(message => message.Kind == LlmMessageKind.ToolResults).SelectMany(message => message.Results).Last(result => result.Id == id);
            LlmTurn Meaning(string raw, string act, string mode, object[] effects = null, string from = null, string to = null) =>
                NativeCompanionContinuityChecks.ProtocolReply(null,
                    Wire("meaning", Tool("interpret_player_request", ("act", act), ("evidence", raw), ("effects", effects ?? Array.Empty<object>()),
                        ("travel", mode), ("source_pylon_name", from), ("destination_pylon_name", to))));
        }
    }
}
