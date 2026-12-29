using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionFacilityFollowChecks
    {
        private static object delayedPylonActor;

        // Only the native action submission uses the guest transport in
        // this in-process scene. The relay holds the real module packet
        // while the ordinary body receives its next threat observations.
        private static void BeginPylonRelay(object actor, out int __state)
        {
            __state = Main.netMode;
            if (!ReferenceEquals(actor, delayedPylonActor)) return;
            var mobility = Get(actor, "Mobility");
            var action = Get(mobility, "Action").ToString();
            if ((bool)Get(mobility, "Prepared") && (action == "Pylon" || action == "Teleporter")) Main.netMode = 1;
        }

        private static void EndPylonRelay(int __state) => Main.netMode = __state;

        internal static void DelayedPylonDuringEscape(object host, object profiles, Player human)
        {
            const int source = 46, destination = 65, goal = 75, floor = 73, row = floor - 4;
            var originalPylons = Main.PylonSystem;
            var originalSections = Main.sectionManager;
            var originalBuffer = NetMessage.buffer[256];
            var originalServer = Netplay.Connection;
            var originalNpcs = new[] { Main.npc[0], Main.npc[1], Main.npc[2] };
            double originalSurface = Main.worldSurface;
            var relay = new Harmony("JueMingR.Tests.DelayedPylonReceipt");
            var patch = AccessTools.Method(host.GetType(), "SubmitMobility");
            try
            {
                var net = NetManager.Instance;
                if (net.GetModule<NetTeleportPylonModule>() == null) net.Register<NetTeleportPylonModule>();
                var module = net.GetModule<NetTeleportPylonModule>();
                Main.worldSurface = row - 12;
                NetMessage.buffer[256] = new MessageBuffer { whoAmI = 256 };
                Netplay.Connection = new RemoteServer { Socket = new CombatSocket(), State = 10 };
                Main.sectionManager = new WorldSections(1, 2);
                Main.sectionManager.SetSectionLoaded(0, 0);
                relay.Patch(patch,
                    prefix: new HarmonyMethod(typeof(NativeCompanionFacilityFollowChecks), nameof(BeginPylonRelay)),
                    postfix: new HarmonyMethod(typeof(NativeCompanionFacilityFollowChecks), nameof(EndPylonRelay)));
                foreach (string scenario in new[] { "retired", "mismatch", "received" })
                {
                    bool wrongSequence = scenario == "mismatch";
                    Main.PylonSystem = new TeleportPylonsSystem();
                    using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human,
                        "r5-pylon-" + scenario, source * 16 + 8, floor, () => Floor(40, 106, floor)))
                    {
                        PlacePylon(source, row, TeleportPylonType.Victory);
                        var exit = PlacePylon(destination, row, TeleportPylonType.Underground);
                        Main.npc[0] = PylonResident(NPCID.Guide, 0, destination + 3, floor);
                        Main.npc[1] = PylonResident(NPCID.Merchant, 1, destination + 4, floor);
                        var body = run.Body;
                        human.Bottom = new Vector2(goal * 16 + 8, floor * 16);
                        var profile = (CompanionProfile)Get(run.Actor, "Profile");
                        var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                            (long)Get(run.Actor, "Generation"), profile.DataEpoch);
                        var move = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "here" });
                        var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "前往发送位置", new[] { move },
                            Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
                        Require(task.State == "accepted", "a real fixed task owns the delayed transport");
                        var job = Get(run.Actor, "TaskWork");
                        var sourceTile = new Point(source, row);
                        var exitTile = new Point(destination, row);
                        Set(job, "TravelMethod", Enum.Parse(Get(job, "TravelMethod").GetType(), "RequirePylon"));
                        Set(job, "SourcePylon", sourceTile);
                        Set(job, "DestinationPylon", exitTile);
                        Call(host, "ApplyTaskTravelMethod", run.Actor, job);
                        var wire = new List<byte[]>();
                        bool published = false, ordered = true;
                        var packet = NetTeleportPylonModule.SerializeUseRequest(exit);
                        packet.ShrinkToFit();
                        var expected = packet.Buffer.Data.Take(packet.Length).ToArray();
                        packet.Recycle();
                        var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
                        var connection = (IDisposable)Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic,
                            null, new object[] { (Action<byte[]>)(bytes =>
                            {
                                if (bytes.SequenceEqual(expected))
                                {
                                    ordered &= published;
                                    wire.Add(bytes);
                                }
                                published = bytes.Length > 3 && bytes[2] == MessageID.PlayerControls && bytes[3] == body.whoAmI;
                            }), (Action)(() => { }) }, null);
                        var mobility = Get(run.Actor, "Mobility");
                        var navigator = Get(Get(run.Actor, "Behavior"), "Navigator");
                        try
                        {
                            delayedPylonActor = run.Actor;
                            Set(run.Actor, "Connection", connection);
                            for (int frame = 0; frame < 350 && wire.Count == 0; frame++) run.StepOwner(Vector2.Zero);
                            int sequence = (int)Get(mobility, "Sequence");
                            long action = (long)Get(mobility, "Generation");
                            Require(ordered && wire.Count == 1 && action != 0 && Get(mobility, "Result").ToString() == "Started",
                                "the original actor position immediately precedes its pylon module and keeps the action pending");
                            if (scenario == "retired")
                            {
                                CompanionTaskSnapshot Order(Point from, Point to)
                                {
                                    var next = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "前往发送位置", new[] { move },
                                        Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
                                    Require(next.State == "accepted", "an expired trip releases task control to another owner command");
                                    var nextJob = Get(run.Actor, "TaskWork");
                                    Set(nextJob, "TravelMethod", Enum.Parse(Get(nextJob, "TravelMethod").GetType(), "RequirePylon"));
                                    Set(nextJob, "SourcePylon", from);
                                    Set(nextJob, "DestinationPylon", to);
                                    Call(host, "ApplyTaskTravelMethod", run.Actor, nextJob);
                                    return next;
                                }

                                string Finish(CompanionTaskSnapshot current)
                                {
                                    for (int tick = 0; tick < 240 && current.IsActive; tick++)
                                    {
                                        run.StepOwner(Vector2.Zero);
                                        current = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, current.TaskId);
                                    }
                                    return current.State;
                                }

                                Require(Finish(task) == "failed" && wire.Count == 1, "a missing native confirmation cannot replay its operation");
                                int mirror = MirrorUse(host, run);
                                navigator = Get(Get(run.Actor, "Behavior"), "Navigator");
                                var retry = Order(sourceTile, exitTile);
                                string sameExit = Finish(retry);
                                Console.WriteLine($"R5 pylon mirror={mirror} sameExit={sameExit} sends={wire.Count}");
                                Require(sameExit == "failed" && wire.Count == 1, "a new job cannot issue a confusable request for the retired exit after mirror use");
                                using (var stream = new MemoryStream(wire[0], 5, wire[0].Length - 5))
                                using (var reader = new BinaryReader(stream))
                                    Require(module.Deserialize(reader, body.whoAmI), "the retired packet still goes through the original decoder");
                                Require(Math.Abs(body.Bottom.X - (destination * 16 + 18)) < 3f, "a late packet may physically move the original actor");
                                delayedPylonActor = null;
                                human.Bottom = new Vector2((source + 5) * 16 + 8, floor * 16);
                                var back = Order(exitTile, sourceTile);
                                var result = Finish(back);
                                Require(result == "succeeded" && wire.Count == 1 &&
                                    !(bool)Call(navigator, "HasTaskPylonReceipt", retry.TaskId, (Point?)sourceTile, (Point?)exitTile) &&
                                    (bool)Call(navigator, "HasTaskPylonReceipt", back.TaskId, (Point?)exitTile, (Point?)sourceTile),
                                    "a different destination retains its own live pylon receipt after a late arrival");
                                Console.WriteLine($"R5 pylon timeout=failed sameExit=failed sends={wire.Count} lateArrival=true reverse={result}");
                                continue;
                            }
                            var danger = new NPC { whoAmI = 2, active = true };
                            danger.SetDefaults(NPCID.Zombie);
                            danger.whoAmI = 2;
                            danger.active = true;
                            danger.damage = 1;
                            danger.Bottom = body.Bottom - new Vector2(8f, 0f);
                            Main.npc[2] = danger;
                            run.StepOwner(Vector2.Zero);
                            Require((bool)Get(navigator, "TemporaryControl") && (long)Get(mobility, "Generation") == action &&
                                (int)Get(mobility, "Sequence") == sequence && Get(mobility, "Action").ToString() == "Pylon" && wire.Count == 1,
                                "real native threat requests temporary movement while the issued transport retains its action");
                            // Test the invalid-identity contrast at the same
                            // original destination. The network decoder still
                            // performs the real native pylon interaction.
                            if (wrongSequence) Set(mobility, "Sequence", sequence + 16);
                            Vector2 before = body.Bottom;
                            using (var stream = new MemoryStream(wire[0], 5, wire[0].Length - 5))
                            using (var reader = new BinaryReader(stream))
                                Require(module.Deserialize(reader, body.whoAmI), "the retained pylon packet is understood by the original decoder");
                            Require(Get(mobility, "Result").ToString() == "Completed" && Vector2.Distance(before, body.Bottom) > 150f &&
                                Math.Abs(body.Bottom.X - (destination * 16 + 18)) < 3f,
                                "the original decoder authorizes a real arrival while temporary control is pending");
                            danger.active = false;
                            run.StepOwner(Vector2.Zero);
                            var observed = (bool)Call(navigator, "HasTaskPylonReceipt", task.TaskId, (Point?)sourceTile, (Point?)exitTile);
                            Require(observed == !wrongSequence && wire.Count == 1,
                                "only the original action sequence settles the original task, once, after a temporary movement request");
                            Require((bool)Call(mobility, "AmbiguousPylonExit", exitTile) == wrongSequence,
                                "only exact confirmation releases this exit for future commands");
                            if (!wrongSequence)
                            {
                                for (int tick = 0; tick < 300 && task.IsActive; tick++)
                                {
                                    run.StepOwner(Vector2.Zero);
                                    task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task.TaskId);
                                }
                                Require(task.State == "succeeded" && wire.Count == 1 && body.Bottom.X > destination * 16 + 72,
                                    "the original owner resumes the physical last leg after the one real received pylon");
                            }
                            Console.WriteLine($"R5 pylon sequence={sequence} mismatch={wrongSequence} receipt={observed} sends={wire.Count} end={body.Bottom} task={task.State}");
                        }
                        finally
                        {
                            delayedPylonActor = null;
                            Set(run.Actor, "Connection", null);
                            connection.Dispose();
                            Main.npc[2] = originalNpcs[2];
                        }
                    }
                }
            }
            finally
            {
                relay.UnpatchAll(relay.Id);
                NetMessage.buffer[256] = originalBuffer;
                Netplay.Connection = originalServer;
                Main.PylonSystem = originalPylons;
                Main.sectionManager = originalSections;
                Main.worldSurface = originalSurface;
                for (int i = 0; i < originalNpcs.Length; i++) Main.npc[i] = originalNpcs[i];
            }
        }

        internal static void PylonFollow(object host, object profiles, Player human)
        {
            const int source = 46, destination = 108, floor = 73, pylonY = floor - 4;
            var savedSystem = Main.PylonSystem;
            double savedSurface = Main.worldSurface;
            var guide = Main.npc[0];
            var merchant = Main.npc[1];
            try
            {
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.worldSurface = pylonY - 12;
                if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null) NetManager.Instance.Register<NetTeleportPylonModule>();
                using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human, "pylon-follow", source * 16 + 8, floor, () =>
                {
                    Floor(43, 68, floor);
                    Floor(101, 135, floor);
                    Floor(43, 135, floor + 36);
                }))
                {
                    human.Bottom = new Vector2((destination + 12) * 16, floor * 16);
                    for (int tick = 0; tick < 48; tick++) run.StepOwner(Vector2.Zero);
                    Require(run.Body.Right.X < 70 * 16 && run.Body.Bottom.Y <= floor * 16 + 1,
                        "normal Follow has no safe crossing of this deep gap with no registered facilities");

                    var entry = PlacePylon(source, pylonY, TeleportPylonType.Victory);
                    var exit = PlacePylon(destination, pylonY, TeleportPylonType.Underground);
                    Main.npc[0] = new NPC();
                    Main.npc[1] = new NPC();
                    var state = Get(run.Actor, "Mobility");
                    var navigation = Get(Get(run.Actor, "Behavior"), "Navigator");
                    bool rejected = false;
                    long lastAction = -1;
                    for (int tick = 0; tick < 240 && !rejected; tick++)
                    {
                        run.StepOwner(Vector2.Zero);
                        rejected = Get(state, "Action").ToString() == "Pylon" && Get(state, "Result").ToString() == "Rejected";
                        long actionId = (int)Get(state, "Sequence");
                        if (tick % 48 == 0 || actionId != lastAction || rejected)
                            TraceFollow(run.Actor, run.Body, "pylon-admission", tick);
                        lastAction = actionId;
                        Require(run.Body.Right.X < 70 * 16,
                            $"without its required residents a registered pylon does not move the follower " +
                            $"(frame={tick}, feet={run.Body.Bottom}, action={Get(state, "Action")}, " +
                            $"status={Get(navigation, "QueryStatus")}, native={Get(state, "Action")}/{Get(state, "Result")})");
                    }
                    Require(rejected, "the pylon request receives an original qualification refusal");
                    Main.npc[0] = PylonResident(NPCID.Guide, 0, destination + 5, floor);
                    Main.npc[1] = PylonResident(NPCID.Merchant, 1, destination + 6, floor);
                    Vector2 owner = human.Bottom;
                    int arrived = -1;
                    long previousAction = -1;
                    Vector2 actualEntry = default, actualExit = default;
                    bool footTravel = false;
                    for (int tick = 0; tick < 300; tick++)
                    {
                        Vector2 before = run.Body.position;
                        run.StepOwner(Vector2.Zero);
                        long currentActionId = (int)Get(state, "Sequence");
                        if (tick % 55 == 0 || currentActionId != previousAction || tick >= 50 && tick <= 120 && tick % 8 == 0)
                            TraceFollow(run.Actor, run.Body, "pylon", tick);
                        previousAction = currentActionId;
                        if (Vector2.DistanceSquared(before, run.Body.position) < 112 * 112) continue;
                        actualEntry = before; actualExit = run.Body.position;
                        arrived = tick; break;
                    }
                    Vector2 exitPoint = exit.PositionInTiles.ToWorldCoordinates();
                    float nativeTop = exitPoint.Y - run.Body.HeightOffsetBoost, landedTop = floor * 16 - run.Body.height;
                    string action = Get(state, "Action").ToString(), result = Get(state, "Result").ToString();
                    Require(arrived >= 0 && action == "Pylon" && result == "Completed" && human.Bottom == owner &&
                        Math.Abs(actualExit.X - exitPoint.X) < 2 &&
                        actualExit.Y >= Math.Min(nativeTop, landedTop) - 2 && actualExit.Y <= Math.Max(nativeTop, landedTop) + 2,
                        $"normal Follow receives the authentic pylon exit and its physical landing band (entry={actualEntry}, exit={actualExit}, action={action}, result={result}, status={Get(run.Actor, "Status")})");

                    int walked = -1;
                    for (int tick = 0; tick < 180; tick++)
                    {
                        run.StepOwner(Vector2.Zero);
                        footTravel |= (run.Body.controlRight || run.Body.controlLeft) && !run.Body.mount.Active &&
                            Math.Abs(run.Body.Bottom.X - (actualExit.X + run.Body.width * .5f)) > 1;
                        if (Math.Abs(run.Body.Bottom.X - owner.X) < 35f && run.Body.Bottom.Y == floor * 16)
                        { walked = tick; break; }
                    }
                    Console.WriteLine($"FOLLOW pylon source={entry.PositionInTiles} target={exit.PositionInTiles} arrived={arrived} before={actualEntry} after={actualExit} resumed={walked}");
                    Require(walked >= 0 && human.Bottom == owner && footTravel,
                        "the same actor completes the original endpoint on foot after the actual native pylon exit");
                }
            }
            finally
            {
                Main.npc[0] = guide; Main.npc[1] = merchant;
                Main.worldSurface = savedSurface;
                Main.PylonSystem = savedSystem;
            }
            ReversePylonFollow(host, profiles, human);
            PylonFollowBeyondQueryCapacity(host, profiles, human);
        }

        internal static void RequiredPylonTask(object host, object profiles, Player human) =>
            RequiredPylonTaskCore(host, profiles, human, mounted: false);

        internal static void TallMountPylonTask(object host, object profiles, Player human) =>
            RequiredPylonTaskCore(host, profiles, human, mounted: true);

        private static void RequiredPylonTaskCore(object host, object profiles, Player human, bool mounted)
        {
            const int source = 46, destination = 65, goal = 74, floor = 73, row = floor - 4;
            var savedSystem = Main.PylonSystem;
            double savedSurface = Main.worldSurface;
            var guide = Main.npc[0];
            var merchant = Main.npc[1];
            try
            {
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.worldSurface = row - 12;
                if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null) NetManager.Instance.Register<NetTeleportPylonModule>();
                using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human,
                    mounted ? "下车后晶塔" : "同一站位改乘晶塔", source * 16 + 8, floor, () => Floor(40, 104, floor)))
                {
                    human.Bottom = new Vector2(goal * 16 + 8, floor * 16);
                    if (mounted)
                    {
                        run.Body.miscEquips[3] = new Item(ItemID.BlessedApple);
                        run.Body.mount.SetMount(MountID.Unicorn, run.Body);
                        Require(run.Body.mount.Active && run.Body.HeightOffsetBoost > 0, "the live ground mount raises the pylon top-left");
                    }
                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                        (long)Get(run.Actor, "Generation"), profile.DataEpoch);
                    var move = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "here" });
                    var anchor = Call(host, "CaptureTaskSendAnchor", human);
                    var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "到原地点待命", new[] { move }, anchor, Guid.NewGuid());
                    Require(task.State == "accepted", "receive the fixed task through the ordinary task ledger");
                    for (int frame = 0; frame < 4; frame++) run.StepOwner(Vector2.Zero);
                    var travel = Get(run.Actor, "TaskTravel");
                    var feet = (Vector2)Get(travel, "Feet");
                    var job = Get(run.Actor, "TaskWork");
                    var method = Get(job, "TravelMethod").GetType();
                    PlacePylon(source, row, TeleportPylonType.Victory);
                    PlacePylon(destination, row, TeleportPylonType.Underground);
                    Main.npc[0] = PylonResident(NPCID.Guide, 0, destination + 3, floor);
                    Main.npc[1] = PylonResident(NPCID.Merchant, 1, destination + 4, floor);
                    if (mounted)
                    {
                        Floor(destination - 1, destination + 2, row - 1);
                        var nativeTopLeft = new Vector2(destination * 16, row * 16 - run.Body.HeightOffsetBoost);
                        Require(Collision.SolidCollision(nativeTopLeft, run.Body.width, run.Body.height) &&
                            !Collision.SolidCollision(new Vector2(destination * 16, row * 16), 20, 42),
                            "the original pylon exit fits the ordinary native body and clips the mounted body");
                    }
                    Set(job, "TravelMethod", Enum.Parse(method, "RequirePylon"));
                    Set(job, "SourcePylon", new Point(source, row));
                    Set(job, "DestinationPylon", new Point(destination, row));
                    Call(host, "ApplyTaskTravelMethod", run.Actor, job);
                    Require(ReferenceEquals(travel, Get(run.Actor, "TaskTravel")) && (Vector2)Get(travel, "Feet") == feet,
                        "the method update keeps the original task and its selected stand");

                    var navigation = Get(Get(run.Actor, "Behavior"), "Navigator");
                    if (!mounted) VerifyPylonExitDependency(run, navigation, new Point(destination, row));
                    bool compared = false;
                    int receipt = -1, arrivals = 0, exitMount = -1;
                    Vector2 actualExit = default;
                    for (int tick = 0; tick < 750 && task.IsActive; tick++)
                    {
                        Vector2 before = run.Body.Bottom;
                        run.StepOwner(Vector2.Zero);
                        if (mounted && exitMount < 0 && !run.Body.mount.Active) exitMount = tick;
                        compared |= (int)Get(navigation, "PylonCandidates") == 1;
                        if ((bool)Get(navigation, "PylonConfirmed") && receipt < 0)
                        {
                            receipt = tick;
                            actualExit = run.Body.Bottom;
                        }
                        if (Vector2.DistanceSquared(before, run.Body.Bottom) > 100f * 100f) arrivals++;
                        task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task.TaskId);
                    }
                    Console.WriteLine($"CONT2 fixed pylon mounted={mounted} dismount={exitMount} compared={compared} receipt={receipt} transfers={arrivals} exit={actualExit} goal={feet} actual={run.Body.Bottom} task={task.State}/{task.Detail}");
                    Require(compared && receipt >= 0 && (!mounted || exitMount >= 0 && exitMount < receipt) && arrivals == 1 && task.State == "succeeded" &&
                        Math.Abs(actualExit.X - (destination * 16 + 18)) < 3f && run.Body.Bottom.X > actualExit.X + 72f &&
                        Math.Abs(run.Body.Bottom.Y - feet.Y) < 3f,
                        "the same fixed task consumes the native pylon receipt before completing the remainder on supported ground");
                }
            }
            finally
            {
                Main.npc[0] = guide;
                Main.npc[1] = merchant;
                Main.worldSurface = savedSurface;
                Main.PylonSystem = savedSystem;
            }
        }

        private static void VerifyPylonExitDependency(NativeCompanionVerticalFollowChecks.Scenario run, object navigation, Point destination)
        {
            var missing = new Point(destination.X + 1, destination.Y + 1);
            Tile previous = Main.tile[missing.X, missing.Y];
            Main.tile[missing.X, missing.Y] = null;
            try
            {
                run.StepOwner(Vector2.Zero);
                Require((int)Get(navigation, "PylonCandidates") == 1 && !(bool)Get(navigation, "PylonConfirmed") &&
                    (GetOptional(navigation, "AwaitingCell") is Point local && local == missing ||
                     GetOptional(navigation, "AwaitingRouteCell") is Point route && route == missing),
                    "the pylon reports the actual unknown tile swept by the emerging native body");
            }
            finally { Main.tile[missing.X, missing.Y] = previous; }
            Console.WriteLine($"R4 fixed pylon dependency observed={missing} and restored for actual request");
        }

        private static void PylonFollowBeyondQueryCapacity(object host, object profiles, Player human)
        {
            const int columns = 3180, source = 63, exit = 78, goal = 3100, upper = 73, lower = 87;
            var previousSystem = Main.PylonSystem;
            double previousSurface = Main.worldSurface;
            var guide = Main.npc[0];
            var merchant = Main.npc[1];
            var tiles = Main.tile;
            var map = Main.Map;
            int width = Main.maxTilesX;
            float right = Main.rightWorld;
            try
            {
                Main.maxTilesX = columns;
                Main.rightWorld = columns * 16;
                Main.Map = new Terraria.Map.WorldMap(columns, Main.maxTilesY);
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.worldSurface = upper - 16;
                using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human,
                    "晶塔长途同伴", source * 16 + 8, upper, () =>
                    {
                        Floor(43, 74, upper);
                        Floor(43, goal + 12, lower);
                        // Reachable ledges broaden the original search past
                        // one capacity window. The direct lower lane remains
                        // available for the body to complete on foot.
                        for (int tier = 1; tier <= 3; tier++)
                            for (int x = exit + 2; x <= goal - 12; x++)
                                TileAt(x, lower - tier * 4, TileID.Platforms).frameX = 0;
                        for (int y = 42; y < upper; y++)
                        {
                            TileAt(43, y, TileID.Stone);
                            TileAt(74, y, TileID.Stone);
                        }
                    }, tileColumns: columns))
                {
                    human.Bottom = new Vector2(goal * 16 + 8, lower * 16);
                    Vector2 terminal = human.Bottom;
                    for (int tick = 0; tick < 70; tick++) run.StepOwner(Vector2.Zero);
                    Require(run.Body.Bottom.Y <= upper * 16 + 1f, "the upper chamber has no physical exit without the original facility");
                    PlacePylon(source, upper - 4, TeleportPylonType.Victory);
                    PlacePylon(exit, lower - 4, TeleportPylonType.Underground);
                    Main.npc[0] = PylonResident(NPCID.Guide, 0, exit + 4, lower);
                    Main.npc[1] = PylonResident(NPCID.Merchant, 1, exit + 5, lower);
                    var mobility = Get(run.Actor, "Mobility");
                    var navigator = Get(Get(run.Actor, "Behavior"), "Navigator");
                    bool knownPostExitFrontier = false;
                    int received = -1, reached = -1, receipts = 0;
                    int peakCaptured = 0;
                    Vector2 actualExit = default;
                    for (int tick = 0; tick < 25000; tick++)
                    {
                        Vector2 before = run.Body.Bottom;
                        run.StepOwner(Vector2.Zero);
                        peakCaptured = Math.Max(peakCaptured, NativeCompanionVerticalFollowChecks.CapturedCells(run.Actor));
                        if (received >= 0 && GetOptional(navigator, "route") is object path &&
                            (bool)Get(path, "Partial") && Array.Exists((Vector2[])Get(path, "Points"), point => point.X > (exit + 4) * 16f))
                            knownPostExitFrontier = true;
                        if (Vector2.DistanceSquared(before, run.Body.Bottom) > 120f * 120f &&
                            Get(mobility, "Action").ToString() == "Pylon" && Get(mobility, "Result").ToString() == "Completed")
                        {
                            received = tick;
                            actualExit = run.Body.Bottom;
                            receipts++;
                        }
                        if (Math.Abs(run.Body.Bottom.X - terminal.X) <= 34f &&
                            Math.Abs(run.Body.Bottom.Y - terminal.Y) <= 2f)
                        {
                            reached = tick;
                            break;
                        }
                    }
                    Require(knownPostExitFrontier && peakCaptured > 0 && peakCaptured <= 96 * 64 && receipts == 1 && received >= 0 && reached > received &&
                        Math.Abs(actualExit.X - (exit * 16 + 18f)) <= 3f && human.Bottom == terminal &&
                        run.Body.Bottom.X - actualExit.X > 3000 * 16f,
                        $"the original pylon takes a proven exit-side checkpoint when the query reaches capacity and the same body walks the remaining ground: " +
                        $"frontier={knownPostExitFrontier} received={received} receipts={receipts} reached={reached} feet={run.Body.Bottom} " +
                        $"peak captured cells={peakCaptured}");
                    Console.WriteLine($"FOLLOW pylon capacity frontier={knownPostExitFrontier} receipt={received} final={reached} " +
                        $"feet={run.Body.Bottom} peak captured cells={peakCaptured}.");
                }
            }
            finally
            {
                Main.npc[0] = guide; Main.npc[1] = merchant;
                Main.worldSurface = previousSurface;
                Main.PylonSystem = previousSystem;
                Main.tile = tiles;
                Main.Map = map;
                Main.maxTilesX = width;
                Main.rightWorld = right;
            }
        }

        private static void ReversePylonFollow(object host, object profiles, Player human)
        {
            const int source = 63, goal = 56, exit = 78, upper = 73, lower = 87;
            var previousSystem = Main.PylonSystem;
            double previousSurface = Main.worldSurface;
            var guide = Main.npc[0];
            var merchant = Main.npc[1];
            try
            {
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.worldSurface = upper - 16;
                using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human,
                    "reverse-pylon-route", source * 16 + 8, upper, () =>
                    {
                        Floor(43, 74, upper);
                        Floor(43, 110, lower);
                        for (int y = 42; y < upper; y++)
                        {
                            TileAt(43, y, TileID.Stone);
                            TileAt(74, y, TileID.Stone);
                        }
                    }))
                {
                    human.Bottom = new Vector2(goal * 16 + 8, lower * 16);
                    Vector2 terminal = human.Bottom, start = run.Body.Bottom;
                    for (int i = 0; i < 90; i++) run.StepOwner(Vector2.Zero);
                    Require(run.Body.Bottom.Y <= upper * 16 + 1,
                        "the original walking and jumping controls cannot leave the upper chamber");

                    PlacePylon(source, upper - 4, TeleportPylonType.Victory);
                    PlacePylon(exit, lower - 4, TeleportPylonType.Underground);
                    Main.npc[0] = PylonResident(NPCID.Guide, 0, exit + 4, lower);
                    Main.npc[1] = PylonResident(NPCID.Merchant, 1, exit + 5, lower);
                    var mobility = Get(run.Actor, "Mobility");
                    Vector2 receiptFeet = default;
                    int crossings = 0, reached = -1;
                    for (int tick = 0; tick < 620; tick++)
                    {
                        Vector2 before = run.Body.Bottom;
                        run.StepOwner(Vector2.Zero);
                        if (Vector2.DistanceSquared(before, run.Body.Bottom) > 120f * 120f &&
                            Get(mobility, "Action").ToString() == "Pylon" && Get(mobility, "Result").ToString() == "Completed")
                        {
                            receiptFeet = run.Body.Bottom;
                            crossings++;
                        }
                        if (crossings == 1 && Math.Abs(run.Body.Bottom.X - terminal.X) <= 34f &&
                            Math.Abs(run.Body.Bottom.Y - terminal.Y) <= 2f)
                        {
                            reached = tick;
                            break;
                        }
                    }
                    Require(crossings == 1 && reached >= 0 && human.Bottom == terminal &&
                        Vector2.DistanceSquared(receiptFeet, terminal) > Vector2.DistanceSquared(start, terminal) + 50f * 50f,
                        $"the only legal route first sends the original body away from the destination, then walks back on the lower floor: " +
                        $"receipts={crossings} exit={receiptFeet} final={run.Body.Bottom} reached={reached}");
                    Console.WriteLine($"FOLLOW reverse pylon carried the original body farther from {terminal} to {receiptFeet}, then walked back in {reached} steps.");
                }
            }
            finally
            {
                Main.npc[0] = guide;
                Main.npc[1] = merchant;
                Main.worldSurface = previousSurface;
                Main.PylonSystem = previousSystem;
            }
        }

        internal static TeleportPylonInfo PlacePylon(int x, int y, TeleportPylonType style)
        {
            var info = new TeleportPylonInfo { PositionInTiles = new Point16(x, y), TypeOfPylon = style };
            for (int column = 0; column < 3; column++)
                for (int row = 0; row < 4; row++)
                {
                    Tile tile = TileAt(x + column, y + row, TileID.TeleportationPylon);
                    tile.frameX = (short)((int)style * 54 + column * 18);
                    tile.frameY = (short)(row * 18);
                }
            Main.PylonSystem.AddForClient(info);
            return info;
        }

        internal static NPC PylonResident(int type, int slot, int x, int floor)
        {
            var npc = new NPC();
            npc.SetDefaults(type);
            npc.active = true;
            npc.whoAmI = slot;
            npc.homeless = false;
            npc.homeTileX = x;
            npc.homeTileY = floor - 1;
            npc.position = new Vector2(x * 16, floor * 16 - npc.height);
            return npc;
        }

        internal static void Run(object host, object actor, Player body, Player human, string focus = null)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            var preferences = profile.Behavior.Clone();
            var position = body.position;
            var velocity = body.velocity;
            var owner = human.position;
            var terrain = Main.tile;
            var failures = new List<Exception>();
            try
            {
                Call(host, "SetBehavior", profile.Id, new CompanionBehavior { Follow = true, AttackEnabled = false, HealthRecoveryEnabled = false });
                var trials = new List<Action<object, object, Player, Player>>();
                if (focus != "hooks" && focus != "wired") trials.AddRange(new Action<object, object, Player, Player>[]
                    { Rope, Track, TrackNearOwner });
                if (focus != "hooks") trials.Add(WiredPads);
                if (focus != "wired")
                {
                    trials.Add((h, a, p, o) => Grapple(h, a, p, o, attacking: false));
                    trials.Add((h, a, p, o) => Grapple(h, a, p, o, attacking: true));
                }
                foreach (var test in trials)
                {
                    // These cases replace the map premise between trials.
                    // Give each its own tile-array identity so cached facts from
                    // the previous geometry cannot become the next premise.
                    Main.tile = (Tile[,])terrain.Clone();
                    for (int x = 73; x <= 119; x++)
                        for (int y = 55; y <= 82; y++) Main.tile[x, y] = new Tile();
                    try { test(host, actor, body, human); }
                    catch (Exception failure) { Console.WriteLine(failure); failures.Add(failure); }
                    finally
                    {
                        if (body.mount.Active) body.mount.Dismount(body, true);
                        body.pulley = false;
                        body.RemoveAllGrapplingHooks();
                    }
                }
                if (failures.Count > 0) throw new AggregateException("Actual companion facility Follow", failures);
            }
            finally
            {
                Main.tile = terrain;
                body.position = position;
                body.velocity = velocity;
                human.position = owner;
                Call(Get(Get(actor, "Behavior"), "Navigator"), "ResetPosition");
                Call(host, "SetBehavior", profile.Id, preferences);
            }
        }

        private static void Rope(object host, object actor, Player body, Player human)
        {
            const int ropeX = 90, lower = 76, upper = 65;
            Floor(77, 109, lower);
            Floor(92, 113, upper);
            for (int y = 61; y < lower; y++) TileAt(ropeX, y, TileID.Rope);
            Place(host, actor, body, human, ropeX * 16 + 8, lower);
            human.Bottom = new Vector2(93 * 16, upper * 16);
            int attached = -1, released = -1, landed = -1, settled = 0;
            float attachY = 0, ropeRise = 0, highestY = float.MaxValue;
            for (int tick = 0; tick < 330 && settled < 12; tick++)
            {
                bool wasOnRope = body.pulley;
                float previousY = body.Bottom.Y;
                Step(host, body);
                if (body.pulley && attached < 0)
                {
                    attached = tick;
                    attachY = body.Bottom.Y;
                    human.Bottom = new Vector2(104 * 16, upper * 16);
                }
                if (body.pulley) ropeRise = Math.Max(ropeRise, attachY - body.Bottom.Y);
                if (released < 0 && wasOnRope && !body.pulley && body.controlJump && body.velocity.Y < 0 && body.Bottom.Y < previousY)
                    released = tick;
                if (released >= 0) highestY = Math.Min(highestY, body.Bottom.Y);
                bool onUpper = released >= 0 && body.Center.X > 95 * 16 && Math.Abs(body.Bottom.Y - upper * 16) < 2 && Math.Abs(body.velocity.Y) < .25f;
                if (onUpper && landed < 0) landed = tick;
                settled = onUpper ? settled + 1 : 0;
                if (tick % 55 == 0 || tick == attached || tick == released || tick == landed) TraceFollow(actor, body, "rope", tick);
            }
            Require(attached >= 0 && ropeRise >= 3 * 16 && released > attached && attachY - highestY >= 5 * 16 && landed > released && settled >= 12,
                $"Follow climbs the original rope and jumps onto the higher landing: attach={attached} ropeRise={ropeRise:F1} released={released} highest={highestY:F1} landed={landed} stable={settled} body={body.position} speed={body.velocity} status={Get(actor, "Status")}");
            Console.WriteLine($"NAV FACILITY rope attach={attached} ropeRise={ropeRise:F1} released={released} highest={highestY:F1} landed={landed} stable={settled}");
            Console.WriteLine("PASS native companion Follow rope: attachment, climbing, native jump at the top and upper platform landing.");
        }

        private static void Track(object host, object actor, Player body, Player human) =>
            FollowTrack(host, actor, body, human, nearbyOwner: false);

        private static void TrackNearOwner(object host, object actor, Player body, Player human) =>
            FollowTrack(host, actor, body, human, nearbyOwner: true);

        private static void FollowTrack(object host, object actor, Player body, Player human, bool nearbyOwner)
        {
            NativeCombatLiveContextChecks.InitializeMount();
            bool dedicated = Main.dedServ;
            try { Main.dedServ = true; Minecart.Initialize(); }
            finally { Main.dedServ = dedicated; }
            const int floor = 73;
            Floor(76, 115, floor);
            for (int x = 83; x <= 99; x++) Minecart.PlaceTrack(TileAt(x, 71, TileID.MinecartTrack), 0);
            for (int x = 83; x <= 99; x++) Minecart.FrameTrack(x, 71, pound: false, mute: true);
            Place(host, actor, body, human, 82 * 16 + 8, floor);
            human.Bottom = new Vector2(112 * 16, floor * 16);
            bool ride = false, driving = false, brake = false, dismounted = false;
            int waitingForNativeTrack = 0, retargeted = -1;
            float initialRailX = 0, topSpeed = 0;
            int stable = 0;
            float farthest = 0;
            Vector2 nearbyGoal = new Vector2(94 * 16, floor * 16);
            var mobility = Get(actor, "Mobility");
            var navigation = Get(Get(actor, "Behavior"), "Navigator");
            int priorHook = (int)Get(mobility, "HookKey");
            int railHookKey = priorHook;
            Projectile railHook = null;
            try
            {
                for (int tick = 0; tick < 450 && (nearbyOwner ? stable < 24 : !(dismounted && body.Center.X > 107 * 16)); tick++)
                {
                    var next = (Projectile)GetOptional(mobility, "Hook");
                    int key = (int)Get(mobility, "HookKey");
                    if (next != null && key != priorHook && next.owner == body.whoAmI && next.type == ProjectileID.TrackHook)
                    {
                        railHook = next;
                        railHookKey = key;
                    }
                    bool settling = body.mount.Cart && !body.onTrack && Get(mobility, "Action").ToString() == "QuickCart" &&
                        Get(mobility, "Result").ToString() == "Started";
                    int actionBefore = (int)Get(mobility, "Sequence");
                    float speedBefore = body.velocity.X;
                    Step(host, body, railHook?.active == true && (int)railHook.key == railHookKey ? railHook : null);
                    if (settling && !body.onTrack)
                    {
                        Require(Get(mobility, "Action").ToString() == "QuickCart" &&
                            (int)Get(mobility, "Sequence") == actionBefore &&
                            !body.controlLeft && !body.controlRight && !body.controlUp && !body.controlDown && !body.controlJump,
                            "an actual unsettled cart receives neutral controls with its same action identity while it attaches");
                        waitingForNativeTrack++;
                    }
                    if (body.mount.Cart && body.onTrack)
                    {
                        if (!ride) { ride = true; initialRailX = body.Center.X; }
                        topSpeed = Math.Max(topSpeed, Math.Abs(body.velocity.X));
                        if (!driving && body.Center.X > initialRailX + 48)
                        {
                            driving = true;
                            if (nearbyOwner) { human.Bottom = nearbyGoal; retargeted = tick; }
                        }
                        brake |= driving && topSpeed > 1.5f && Math.Abs(body.velocity.X) <= 1.5f;
                    }
                    dismounted |= driving && !body.mount.Active;
                    if (nearbyOwner && driving) farthest = Math.Max(farthest, body.Center.X);
                    if (nearbyOwner && dismounted && Math.Abs(body.Bottom.Y - floor * 16) < 2 &&
                        Math.Abs(body.Center.X - nearbyGoal.X) <= 36 && Math.Abs(body.velocity.X) < .5f) stable++;
                    else stable = 0;
                    if (retargeted >= 0 && tick <= retargeted + 54 && (tick <= retargeted + 12 || (tick - retargeted) % 6 == 0))
                    {
                        Console.WriteLine($"NAV FACILITY cart retarget tick={tick} age={tick - retargeted} feet={body.Bottom} speed={speedBefore:F2}→{body.velocity.X:F2} " +
                            $"accel={body.runAcceleration:F2} friction={body.runSlowdown:F2} track={body.onTrack} control={body.controlLeft}/{body.controlRight} " +
                            $"{NativeCompanionVerticalFollowChecks.PlanStatus(navigation)} {NativeCompanionVerticalFollowChecks.RouteTrace(navigation)}");
                    }
                    if (tick % 75 == 0) TraceFollow(actor, body, nearbyOwner ? "track-near" : "track", tick);
                }
            }
            finally { if (railHook?.active == true && (int)railHook.key == railHookKey) railHook.Kill(); }
            if (nearbyOwner)
            {
                Console.WriteLine($"NAV FACILITY track-near ride={ride} drive={driving} brake={brake} dismount={dismounted} stable={stable} farthest={farthest} goal={nearbyGoal.X}");
                Require(ride && driving && brake && dismounted && stable >= 24 && farthest <= nearbyGoal.X + 36,
                    "Follow brakes on the actual rail at a new nearby owner, dismounts and settles without riding through the arrival band");
                return;
            }
            Require(ride && driving && brake && dismounted && body.Center.X > 107 * 16,
                $"Follow rides the existing track, brakes and resumes on foot: ride={ride} drive={driving} speed={topSpeed} brake={brake} dismount={dismounted} body={body.position} status={Get(actor, "Status")}");
            Require(waitingForNativeTrack > 0, "the native cart really enters the unsettled contact phase");
            Console.WriteLine($"NAV FACILITY real cart settling updates={waitingForNativeTrack}");
            Console.WriteLine("PASS native companion Follow minecart: track attachment, sustained travel, native braking, dismount and continued ground Follow.");
        }

        private static void PadCircuit(int start, int end, int floor)
        {
            Floor(77, 87, floor);
            Floor(102, 122, floor);
            Wiring.Initialize();
            TileAt(start, 70, TileID.Switches).wire(true);
            for (int part = 0; part < 3; part++)
            {
                TileAt(start + part, floor, TileID.Teleporter).frameX = (short)(part * 18);
                TileAt(end + part, floor, TileID.Teleporter).frameX = (short)(part * 18);
            }
            Main.tile[start, floor].wire(true);
            Main.tile[end, floor].wire(true);
            for (int x = start; x <= end; x++) Main.tile[x, 69].wire(true);
            for (int y = 69; y < floor; y++)
            { Main.tile[start, y].wire(true); Main.tile[end, y].wire(true); }
        }

        private static void WiredPads(object host, object actor, Player body, Player human)
        {
            const int start = 83, end = 106, floor = 73;
            PadCircuit(start, end, floor);
            Place(host, actor, body, human, (start - 5) * 16, floor);
            human.Bottom = new Vector2((end + 12) * 16, floor * 16);
            var owner = human.position;
            float exit = -1;
            var work = new NativeCompanionVerticalFollowChecks.FacilityWork(actor);
            for (int tick = 0; tick < 400 && (exit < 0 || Math.Abs(body.Bottom.X - human.Bottom.X) > 34f); tick++)
            {
                float previous = body.Center.X;
                Step(host, body);
                work.Sample(tick);
                if (body.Center.X - previous > 250) exit = body.Center.X;
                if (tick % 60 == 0) TraceFollow(actor, body, "wire", tick);
            }
            work.Verify("wired", wired: true);
            Require(exit > end * 16 && Math.Abs(body.Bottom.X - human.Bottom.X) <= 34f &&
                human.position == owner && Main.tile[start, 70].frameY == 18,
                $"Follow walks to an existing safe circuit, resumes from its real arrival, and reaches the same distant owner: exit={exit} body={body.position} signal={Main.tile[start, 70].frameY} status={Get(actor, "Status")}");
            Console.WriteLine("PASS native companion Follow wired pads: own switch pulse, verified discontinuity and ordinary movement from the actual destination.");
        }

        private static void Grapple(object host, object actor, Player body, Player human, bool attacking)
        {
            const int leftWall = 108, rightWall = 111, anchorX = 110, anchorY = 66, floor = 73, weaponSlot = 41, enemySlot = 17;
            Floor(102, 115, floor);
            for (int y = 65; y < floor; y++)
            { TileAt(leftWall, y, TileID.Stone); TileAt(rightWall, y, TileID.Stone); }
            TileAt(anchorX, anchorY, TileID.Stone);
            var gear = body.miscEquips[4];
            var hookItem = new Item(ItemID.GrapplingHook);
            bool nativeHook = Main.projHook[hookItem.shoot];
            var profile = (CompanionProfile)Get(actor, "Profile");
            var preference = profile.Behavior.Clone();
            var weapon = body.inventory[weaponSlot];
            var starter = body.inventory[0];
            var enemy = Main.npc[enemySlot];
            int mana = body.statMana, maxMana = body.statManaMax, effectiveMana = body.statManaMax2, selected = body.selectedItem;
            try
            {
                Main.projHook[hookItem.shoot] = ContentSamples.ProjectilesByType[hookItem.shoot].aiStyle == 7;
                body.miscEquips[4] = hookItem;
                Place(host, actor, body, human, anchorX * 16, floor);
                var mobility = Get(actor, "Mobility");
                int held = 0, releasedHand = -1, shotAt = -1;
                if (attacking)
                {
                    // This case needs an active channel at the hook request.
                    // Even a prefix-free starter can appear as an alternate.
                    // Isolate the handoff and restore the sword below.
                    Require(starter.type == ItemID.CopperShortsword, "expected native starter before isolating the channelled weapon");
                    body.inventory[0] = new Item();
                    var target = new NPC();
                    target.SetDefaults(NPCID.Zombie);
                    target.whoAmI = enemySlot;
                    target.active = target.noGravity = target.noTileCollide = true;
                    target.life = target.lifeMax = 100000;
                    target.damage = 0;
                    target.aiStyle = -1;
                    target.Center = body.Center - new Vector2(0, 46);
                    Main.npc[enemySlot] = target;
                    body.statMana = body.statManaMax = body.statManaMax2 = 200;
                    body.inventory[weaponSlot] = new Item(ItemID.LastPrism);
                    Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior
                    {
                        Follow = true, AttackEnabled = true, HealthRecoveryEnabled = false,
                        MainWeapons = new[] { new CompanionWeaponPreference(ItemID.LastPrism, 0, weaponSlot) }
                    }), "configure actual sustained ranged attack while the hook goal is dormant");
                    for (int tick = 0; tick < 40 && held < 6; tick++)
                    {
                        Step(host, body);
                        bool busy = (bool)Get(Get(mobility, "Observed"), "HandBusy");
                        held = body.selectedItem == weaponSlot && body.controlUseItem && body.channel &&
                            busy && body.statMana < 200 ? held + 1 : 0;
                        if (tick % 8 == 0)
                        {
                            var combat = Get(actor, "Combat");
                            var brain = Get(actor, "Behavior");
                            Console.WriteLine($"NAV CHANNEL setup={tick} slot={body.selectedItem} planned={Get(Get(combat,"Choice"),"Slot")} " +
                                $"weapon={((Item)GetOptional(Get(combat,"Choice"),"Weapon"))?.type} " +
                                $"alternate={((Item)GetOptional(Get(combat,"ReadyChoice"),"Weapon"))?.type} " +
                                $"preferredTrial={((Item)GetOptional(Get(Get(combat,"LastPreferredTrial"),"Choice"),"Weapon"))?.type} " +
                                $"using={body.controlUseItem}/{body.channel}/{busy} mana={body.statMana} " +
                                $"foot={body.Bottom} target={target.Center} move={Get(Get(brain,"Navigator"),"TemporaryControl")} status={Get(actor,"Status")}");
                        }
                    }
                    Require(held >= 6, "the companion is already continuously using and paying for its real channelled weapon");
                }
                human.Bottom = new Vector2(anchorX * 16, (anchorY - 1) * 16);
                int initialKey = (int)Get(mobility, "HookKey");
                var navigation = Get(Get(actor, "Behavior"), "Navigator");
                Projectile hook = null;
                bool shot = false, attached = false, verticalRelease = false, sidewaysRelease = false, detached = false;
                float hangingY = body.position.Y;
                for (int i = 0; i < 290 && !detached; i++)
                {
                    var current = (Projectile)GetOptional(mobility, "Hook");
                    if (current != null && (int)Get(mobility, "HookKey") != initialKey && current.owner == body.whoAmI && current.type == hookItem.shoot)
                    { hook = current; if (!shot) shotAt = i; shot = true; }
                    bool channelled = attacking && body.selectedItem == weaponSlot && body.channel && body.controlUseItem;
                    Step(host, body, hook);
                    if (attacking && releasedHand < 0 && GetOptional(navigation, "retryHookAt") != null &&
                        Get(mobility, "Action").ToString() == "Hook" && !body.controlUseItem)
                    {
                        Require(channelled && !body.channel, "the hook releases the active slot 41 channel on this update");
                        releasedHand = i;
                    }
                    if (!attached && hook?.active == true && hook.ai[0] == 2 && body.position.Y < (floor - 4) * 16)
                    {
                        attached = true;
                        hangingY = body.position.Y;
                        human.Bottom = new Vector2(body.Center.X, floor * 16);
                    }
                    if (attached && NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility))
                    {
                        verticalRelease |= body.controlJump;
                        sidewaysRelease |= body.controlLeft || body.controlRight;
                    }
                    detached |= verticalRelease && hook?.active == false && body.position.Y > hangingY + 8;
                    if (i % 60 == 0) TraceFollow(actor, body, attacking ? "hook-hand" : "hook", i);
                }
                if (attacking)
                {
                    Console.WriteLine($"NAV FACILITY attack release held={held} releaseInput={releasedHand} hook={shotAt} pulled={attached} " +
                        $"body={body.Bottom} channel={body.channel} combatInput={body.controlUseItem} mana={body.statMana}");
                    Require(releasedHand >= 0 && shotAt > releasedHand && attached,
                        "a ready native hook first gets the actual combat-hand release input and then pulls the original body upward");
                }
                Require(shot && attached && verticalRelease && !sidewaysRelease && detached && !(bool)Get(actor, "Faulted"),
                    $"Follow chooses its own hook, pulls upward, then releases to the lower target: birth={shot} attached={attached} release={verticalRelease} sideways={sidewaysRelease} down={detached} body={body.position} action={Get(mobility, "Action")}/{Get(mobility, "Result")} status={Get(actor, "Status")}");
                Console.WriteLine("PASS native companion Follow grapple: autonomous own shot, attachment, vertical release after moving the owner and real descent.");
            }
            finally
            {
                body.RemoveAllGrapplingHooks();
                body.miscEquips[4] = gear;
                Main.projHook[hookItem.shoot] = nativeHook;
                if (attacking)
                {
                    Main.npc[enemySlot] = enemy;
                    Call(host, "SetBehavior", profile.Id, preference);
                    for (int tick = 0; tick < 4; tick++) Step(host, body);
                    foreach (var projectile in Main.projectile)
                        if (projectile.active && projectile.owner == body.whoAmI && projectile.type == ProjectileID.LastPrism) projectile.Kill();
                    body.inventory[0] = starter;
                    body.inventory[weaponSlot] = weapon;
                    body.selectedItemState.Select(selected);
                    body.statMana = mana;
                    body.statManaMax = maxMana;
                    body.statManaMax2 = effectiveMana;
                }
            }
        }

        private static void Place(object host, object actor, Player body, Player human, float centerX, int floor)
        {
            body.Bottom = new Vector2(centerX, floor * 16);
            body.velocity = Vector2.Zero;
            human.Center = body.Center;
            Call(Get(Get(actor, "Behavior"), "Navigator"), "ResetPosition");
            Call(Get(actor, "Mobility"), "Reset", Get(actor, "Generation"));
            Step(host, body);
        }

        private static void TraceFollow(object actor, Player body, string caseName, int tick)
        {
            var navigation = Get(Get(actor, "Behavior"), "Navigator");
            var mobility = Get(Get(actor, "Mobility"), "Observed");
            Console.WriteLine($"NAV FACILITY {caseName} tick={tick} body={body.Bottom}/{body.velocity} pulley={body.pulley} track={body.onTrack} " +
                $"up={body.controlUp} down={body.controlDown} cart={Get(mobility, "CanUseCart")}/{body.mount.Type} hook={Get(mobility, "HookRange")} " +
                $"{NativeCompanionVerticalFollowChecks.PlanStatus(navigation)} {NativeCompanionVerticalFollowChecks.RouteTrace(navigation)} status={Get(actor,"Status")}");
        }

        private static void Floor(int left, int right, int y)
        { for (int x = left; x <= right; x++) TileAt(x, y, TileID.Stone); }

        private static Tile TileAt(int x, int y, int type)
        {
            var tile = new Tile { type = (ushort)type };
            tile.active(true);
            Main.tile[x, y] = tile;
            return tile;
        }

        private static void Step(object host, Player body, Projectile projectile = null)
        {
            NativeQuickItemChecks.BeginWorldStep();
            body.Update(body.whoAmI);
            if (projectile?.active == true)
            {
                int previous = Main.ProjectileUpdateLoopIndex;
                try { Main.ProjectileUpdateLoopIndex = projectile.whoAmI; projectile.Update(projectile.whoAmI); }
                finally { Main.ProjectileUpdateLoopIndex = previous; }
            }
            Call(host, "Update", (ulong)Main.GameUpdateCount);
        }
    }
}
