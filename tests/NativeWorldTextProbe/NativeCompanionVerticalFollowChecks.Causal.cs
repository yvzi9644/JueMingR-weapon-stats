using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private enum BaseTrip { Outbound, Inbound, Walking, WalkOut, InTrap, Fixed }
        private enum BaseEquipment { Ordinary, Wings, FlyingMount }

        private static void CausalNarrowDescent(object context, object host, object profiles, Player human)
        {
            const int seam = 70, upper = 81, floor = 96;
            foreach (int direction in new[] { 1, -1 })
            {
                Vector2 upperFeet = new Vector2(seam * 16 - direction * .5f, upper * 16);
                Vector2 lowerFeet = new Vector2(seam * 16 + 64 * direction, floor * 16);
                using (var run = new NativeFollowWorld(context, host, profiles, human, "causal-shaft-" + direction,
                    upperFeet, lowerFeet, () =>
                    {
                        Fill(62, 83, floor, TileID.Stone);
                        Fill(64, seam - 2, upper, TileID.Stone);
                        Fill(seam + 1, 81, upper, TileID.Stone);
                        Fill(seam - 1, seam, upper, TileID.Platforms);
                        for (int y = upper - 3; y <= floor - 5; y++)
                        {
                            PlaceFixtureTile(seam - 2, y, TileID.Stone);
                            PlaceFixtureTile(seam + 1, y, TileID.Stone);
                        }
                        for (int y = upper + 2; y < floor - 3; y += 2)
                            PlaceFixtureTile(seam - 1 + ((y - upper) / 2 % 2 == 0 ? 0 : 1), y, TileID.Platforms);
                    }))
                {
                    var control = ContactProbe(run.Body, run.Body.position);
                    for (int frame = 0; frame < 120 && !OnFloor(control, floor); frame++)
                        NativeContactStep(control, true, false);
                    Require(OnFloor(control, floor), "the same native dimensions can descend staggered supports within the two-column shaft");
                    int down = -1, released = -1, landed = -1, followed = -1;
                    for (int frame = 0; frame < 430 && followed < 0; frame++)
                    {
                        run.Step();
                        if (down < 0 && run.Body.controlDown) down = frame;
                        if (released < 0 && run.Body.Bottom.Y > upper * 16 + 6) released = frame;
                        if (landed < 0 && OnFloor(run.Body, floor)) landed = frame;
                        if (landed >= 0 && Math.Abs(run.Body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing) followed = frame;
                        if (frame == 0 || frame == down || frame == released || frame == landed || frame == 160)
                            Console.WriteLine($"R2 N-A mirror={direction} frame={frame} feet={run.Body.Bottom}/{run.Body.velocity} down={run.Body.controlDown} route={RouteStep(run.Actor)} {RouteTrace(Navigator(run.Actor))}");
                    }
                    Console.WriteLine($"R2 N-A mirror={direction} down={down} release={released} landing={landed} followed={followed} relocations={run.NativeRelocations}");
                    Require(down >= 0 && released > down && landed > released && followed >= landed && run.NativeRelocations == 0,
                        "ordinary Follow releases the original support, receives the lower real support and follows horizontally");
                }
            }
        }

        private static void CausalBaseRoom()
        {
            const int roof = 72, deck = 88, floor = 98, center = 79, trap = 101;
            Fill(39, 118, floor, TileID.Stone);
            Fill(42, center - 2, roof, TileID.Stone);
            Fill(center + 1, 115, roof, TileID.Stone);
            Fill(center - 1, center, roof, TileID.Platforms);
            Fill(58, center - 2, deck, TileID.Stone);
            Fill(center + 1, 99, deck, TileID.Stone);
            for (int y = roof + 1; y < deck; y++)
            {
                int slope = y - roof;
                PlaceFixtureTile(42 + slope, y, TileID.Stone);
                Main.tile[42 + slope, y].slope(2);
                PlaceFixtureTile(115 - slope, y, TileID.Stone);
                Main.tile[115 - slope, y].slope(1);
            }
            for (int y = deck; y < floor; y += 2)
                Fill(center - 1, center, y, TileID.Platforms);
            foreach (int side in new[] { 59, trap })
            {
                Fill(side, side + 4, floor - 4, TileID.Stone);
                for (int y = deck; y < floor - 4; y++)
                    PlaceFixtureTile(side, y, TileID.Stone);
                PlaceFixtureTile(side + 4, floor - 5, TileID.Stone);
                Main.tile[side + 4, floor - 5].slope(1);
            }
        }

        private static void CausalBase(object context, object host, object profiles, Player human, BaseTrip trip,
            BaseEquipment equipment = BaseEquipment.Ordinary)
        {
            const int deck = 88, floor = 98, center = 79, trap = 101;
            Vector2 inside = new Vector2(RoomX(96), deck * 16);
            Vector2 outside = new Vector2(RoomX(113), floor * 16);
            Vector2 inSlot = new Vector2(RoomX(trap + 2), (floor - 4) * 16);
            float entrance = center * 16f;
            bool exitTrip = trip == BaseTrip.Outbound || trip == BaseTrip.WalkOut;
            bool walking = trip == BaseTrip.Walking || trip == BaseTrip.WalkOut;
            using (var run = new NativeFollowWorld(context, host, profiles, human, $"base-{(int)trip}-{(int)equipment}",
                exitTrip ? inside : trip == BaseTrip.InTrap ? inSlot : outside,
                trip == BaseTrip.InTrap || trip == BaseTrip.Fixed || exitTrip ? inside : outside, CausalBaseRoom))
            {
                bool rod = trip == BaseTrip.Outbound || trip == BaseTrip.Inbound;
                int selected = human.selectedItem;
                Item prior = human.inventory[selected];
                int ownerWarp = -1, crossed = -1, settled = -1, ownerStage = 0, trapped = 0;
                int firstMove = -1, firstCommitted = -1;
                Vector2 beforeMove = run.Body.Bottom, firstDestination = default;
                int observations = 0;
                CompanionTaskSnapshot task = null;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                try
                {
                    if (equipment == BaseEquipment.Wings) run.Body.armor[3] = new Item(ItemID.CreativeWings);
                    if (equipment == BaseEquipment.FlyingMount)
                    {
                        run.Body.inventory[24] = new Item(ItemID.CosmicCarKey);
                        run.Body.mount.SetMount(MountID.UFO, run.Body);
                        run.Body.Bottom -= new Vector2(0f, 20f);
                        Require(run.Body.mount.Active && run.Body.mount.Type == MountID.UFO,
                            "the original flying mount starts already equipped and off the floor");
                    }
                    if (rod)
                    {
                        human.inventory[selected] = new Item(ItemID.RodofDiscord);
                        human.itemAnimation = human.itemTime = 0;
                    }
                    if (trip == BaseTrip.Fixed)
                    {
                        var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                            (long)Get(run.Actor, "Generation"), profile.DataEpoch);
                        var request = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "here" });
                        var anchor = Call(host, "CaptureTaskSendAnchor", human);
                        task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "前往基地内并待命",
                            new[] { request }, anchor, Guid.NewGuid());
                        Require(task.State == "accepted", "the ordinary fixed movement task is accepted");
                    }
                    Vector2 goal = exitTrip ? outside : inside;
                for (int frame = 0; frame < 1000 && settled < 0; frame++)
                    {
                        int move = 0;
                        bool jump = false;
                        if (walking)
                        {
                            if (ownerStage == 0 && Math.Abs(human.Bottom.X - entrance) < 6) ownerStage++;
                            if (ownerStage == 1 && OnFloor(human, exitTrip ? floor : deck)) ownerStage++;
                            move = NativeAxisTo(human, ownerStage < 2 ? entrance : goal.X);
                            jump = !exitTrip && ownerStage == 1 && (human.releaseJump || human.jump > 0);
                        }
                        run.Step(move, jump, down: exitTrip && walking && ownerStage == 1,
                            rodTarget: rod && frame < 3 && ownerWarp < 0 ? goal : (Vector2?)null);
                        observations++;
                        if (firstMove < 0 && Vector2.DistanceSquared(beforeMove, run.Body.Bottom) > 1f)
                            firstMove = frame;
                        var activeNavigator = Navigator(run.Actor);
                        if (firstCommitted < 0 && (bool)Get(activeNavigator, "ActionCommitted"))
                        {
                            firstCommitted = frame;
                            firstDestination = (Vector2)Get(Get(activeNavigator, "program"), "Goal");
                        }
                        if (task != null)
                            task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task.TaskId);
                        if (rod && ownerWarp < 0 && run.NativeRelocations == 1 && Vector2.DistanceSquared(human.Bottom, goal) < 9)
                            ownerWarp = frame;
                        if (crossed < 0 && Math.Abs(run.Body.Bottom.X - entrance) <= 18 &&
                            Math.Abs(run.Body.Bottom.Y - deck * 16) <= 14 && !OnFloor(run.Body, floor))
                            crossed = frame;
                        if (run.Body.Bottom.X > RoomX(trap) && run.Body.Bottom.X < RoomX(trap + 4) &&
                            Math.Abs(run.Body.Bottom.Y - inSlot.Y) < 2) trapped++;
                        int row = exitTrip ? floor : deck;
                        if (crossed >= 0 && OnFloor(human, row) && OnFloor(run.Body, row) &&
                            Math.Abs(run.Body.Bottom.X - human.Bottom.X) <= (task != null ? 40 : OrdinaryFollowSpacing) &&
                            (task == null || task.State == "succeeded")) settled = frame;
                        if (frame == 0 || frame == 180 || frame == crossed || frame == 540 ||
                            trip == BaseTrip.Outbound && Math.Abs(run.Body.Bottom.X - entrance) < 24f && frame % 6 == 0)
                        {
                            var nav = Navigator(run.Actor);
                            Console.WriteLine($"R2 N-base {trip} frame={frame} owner={human.Bottom} body={run.Body.Bottom}/{run.Body.velocity} routing={RouteStep(run.Actor)} {RouteTrace(nav)} {PlanStatus(nav)} down={run.Body.controlDown}");
                        }
                    }
                }
                finally
                {
                    human.inventory[selected] = prior;
                    int chaos = human.FindBuffIndex(BuffID.ChaosState);
                    if (chaos >= 0) human.DelBuff(chaos);
                }
                Console.WriteLine($"R4 N-base {trip}/{equipment} movement={firstMove} firstCommit={firstCommitted}:{firstDestination} ownerRod={ownerWarp} ownerWalkStage={ownerStage} crossed={crossed} settled={settled} trapFrames={trapped} relocations={run.NativeRelocations} nativeSteps={observations} task={task?.State}/{task?.Detail}");
                Require(!rod || ownerWarp >= 0, "the human Rod uses original ItemCheck and teleports to the requested side");
                Require(!walking || ownerStage == 2, "the real owner crosses the center using original movement");
                Require(trip == BaseTrip.InTrap || trapped == 0, "from outside the companion never takes the side slot as an inlet");
                Require(crossed >= 0 && settled > crossed && run.NativeRelocations == (rod ? 1 : 0) && trapped < 100,
                    "the real follower crosses the connected center, settles by the owner, and does not stay in the side slot");
            }
        }

        private static void CausalEvictedPassage(object host, object profiles, Player human)
        {
            // #203 replaced the shared chunk cache with immutable snapshots.
            // Capture a second window, edit the first, and query the old copy
            // again. Only a new capture may see the removed front tile.
            const int row = 80, x = 64;
            using (var run = new Scenario(host, profiles, human, "snapshot-gate", RoomX(60), row, () =>
            {
                Fill(45, 120, row, TileID.Stone);
                PlaceFixtureTile(x, row - 1, TileID.Stone);
            }))
            {
                var capture = NavigationType(host.GetType().Assembly, "CompanionRouteGrid").GetMethod("Capture", ReflectionMembers);
                var observed = Get(Get(run.Actor, "Mobility"), "Observed");
                object Read(float left) => capture.Invoke(null, new object[] { run.Body, observed,
                    new Vector2(left, row * 16), new Vector2(RoomX(76), row * 16), false });
                byte Cell(object grid) => (byte)Call(grid, "Cell", x, row - 1);
                var before = Read(run.Body.Bottom.X);
                var frozen = (byte[])((byte[])Get(before, "Cells")).Clone();
                var other = Read(RoomX(116));
                Require((Cell(before) & 2) != 0 && !ReferenceEquals(Get(before, "Cells"), Get(other, "Cells")),
                    "a second request cannot overwrite the captured blocking tile");
                WorldGen.KillTile(x, row - 1, noItem: true);
                var after = Read(run.Body.Bottom.X);
                Require(!Main.tile[x, row - 1].active() && (Cell(before) & 2) != 0 && (Cell(after) & 1) != 0 &&
                    System.Linq.Enumerable.SequenceEqual(frozen, (byte[])Get(before, "Cells")) &&
                    !System.Linq.Enumerable.SequenceEqual(frozen, (byte[])Get(after, "Cells")),
                    "the first snapshot retains every cell while a fresh capture reflects the native edit");
            }
        }

        private static void CausalEvictedRoute(object context, object host, object profiles, Player human)
        {
            const int left = 65, right = 82, roof = 74, deck = 81, floor = 91, gate = 77;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "evicted-real-route",
                new Vector2(RoomX(73), deck * 16), new Vector2(RoomX(80), floor * 16), () =>
                {
                    Fill(left, right, roof, TileID.Stone);
                    Fill(left, right, deck, TileID.Stone);
                    Fill(left, right, floor, TileID.Stone);
                    for (int row = roof + 1; row < floor; row++)
                    {
                        PlaceFixtureTile(left, row, TileID.Stone);
                        PlaceFixtureTile(right, row, TileID.Stone);
                    }
                }))
            {
                run.JoinPeer("stationary-peer", new Vector2(RoomX(70), deck * 16));
                var peerProfile = (CompanionProfile)Get(run.PeerActor, "Profile");
                Require((bool)Call(host, "SetBehavior", peerProfile.Id, new CompanionBehavior { Follow = false, AttackEnabled = false }),
                    "the second original companion uses the ordinary standby setting");
                run.Step();
                var nav = Navigator(run.Actor);
                for (int frame = 0; frame < 380 && Get(nav, "QueryStatus").ToString() != "NoRouteInKnownGraph"; frame++) run.Step();
                Require(Get(nav, "QueryStatus").ToString() == "NoRouteInKnownGraph",
                    "the sealed original deck reaches a real no-route disposition");
                int generation = (int)Get(nav, "revision");
                for (int column = gate - 1; column <= gate + 1; column++)
                    WorldGen.KillTile(column, deck, fail: false, effectOnly: false, noItem: true);
                int crossed = -1, landed = -1;
                var peerNav = Navigator(run.PeerActor);
                int idleRequests = (int)Get(peerNav, "revision");
                for (int frame = 0; frame < 530 && landed < 0; frame++)
                {
                    run.Step();
                    if (crossed < 0 && run.Body.Bottom.Y > deck * 16 + 12 && Math.Abs(run.Body.Bottom.X - RoomX(gate)) < 25f) crossed = frame;
                    if (crossed >= 0 && OnFloor(run.Body, floor)) landed = frame;
                }
                Console.WriteLine($"R2 edit requests={generation}->{Get(nav, "revision")} crossed={crossed} landed={landed} feet={run.Body.Bottom}");
                Require(crossed >= 0 && landed > crossed && OnFloor(run.Body, floor) &&
                    run.NativeRelocations == 0, "the parked follower wakes and takes the physically edited opening");
                Require((int)Get(peerNav, "revision") == idleRequests && OnFloor(run.Peer, deck) && !run.Peer.dead,
                    "the standby peer starts no route searches and remains on its own support");
            }
        }

        private static void CausalAttachmentRecovery(object context, object host, object profiles, Player human)
        {
            ConveyorAttachment(context, host, profiles, human, false);
            ConveyorAttachment(context, host, profiles, human, true);
        }

        private static void ConveyorAttachment(object context, object host, object profiles, Player human, bool slow)
        {
            const int first = 66, second = 85, start = 74, upper = 82, lower = 96;
            var departure = new Vector2(RoomX(start), upper * 16);
            var destination = new Vector2(RoomX(start), lower * 16);
            ushort belt = TileID.Sets.ConveyorDirection[421] > 0 ? (ushort)421 : (ushort)422;
            using (var run = new NativeFollowWorld(context, host, profiles, human, slow ? "attach-drift" : "attach-two-inlets",
                departure, destination, () =>
                {
                    Fill(48, first - 2, upper, TileID.Stone);
                    Fill(first + 1, second - 2, upper, TileID.Stone);
                    Fill(second + 1, 103, upper, TileID.Stone);
                    Fill(48, 103, lower, TileID.Stone);
                    Fill(start - 1, start + 6, upper, belt);
                }))
            {
                var nav = Navigator(run.Actor);
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                    (long)Get(run.Actor, "Generation"), profile.DataEpoch);
                var command = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "here" });
                var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "经实际开口到下层",
                    new[] { command }, Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
                Require(task.State == "accepted", "the genuine fixed task enters the route owner");
                // The ordinary body can counter-steer against the belt. A
                // real Slow debuff prevents that until the same body has
                // drifted outside the first route's attachment corridor.
                if (slow) run.Body.AddBuff(BuffID.Slow, 120);
                // The conveyor moves the actual body right while its first
                // reply still describes an entrance to the left. Delaying
                // collection exercises the worker, not a synthetic budget.
                int initial = -1, released = -1, crossed = -1, request = -1;
                Vector2 crossingFeet = default, firstEntrance = default;
                using (var reply = new LateEdgeReply(run.Actor))
                {
                    for (int frame = 0; frame < 1100 && task.IsActive; frame++)
                    {
                        if (request > 0 && released < 0 && (slow ? run.Body.Left.X >= (start + 6) * 16 : frame >= 9))
                        {
                            reply.WatchFirstResult();
                            reply.Release();
                            released = frame;
                        }
                        run.Step();
                        int pending = (int)Get(nav, "routeJobId");
                        if (request < 0 && pending > 0)
                        {
                            request = pending;
                            initial = frame;
                        }
                        if (frame == released)
                        {
                            var result = reply.Collected;
                            Require(result != null && (int)Get(result, "JobId") == request &&
                                Get(result, "Status").ToString() == "Reached", "the original conveyor request returned an actual route");
                            var points = (Vector2[])Get(result, "FootPoints");
                            int drop = Array.FindIndex(points, point => point.Y == lower * 16);
                            Require(drop > 0 && Math.Abs(points[drop].X - RoomX(first)) < 48f &&
                                (!slow || run.Body.Bottom.X - points[0].X > 40f), $"conveyor slow={slow} first reply from {points[0]} targets the left inlet before drift to {run.Body.Bottom}");
                            firstEntrance = points[drop];
                            Require((GetOptional(nav, "route") == null) == slow,
                                $"conveyor slow={slow} accepts the nearby route and rejects the distant one at {run.Body.Bottom}");
                        }
                        if (slow && released >= 0 && crossed < 0 && GetOptional(nav, "route") is object route)
                        {
                            var vertices = (Vector2[])Get(route, "Points");
                            Require(!Array.Exists(vertices, v => v == firstEntrance),
                                "the unchanged rejected entrance is not reissued while the body is beside the other opening");
                        }
                        if (crossed < 0 && run.Body.Bottom.Y > upper * 16 + 8 && run.Body.Bottom.Y < lower * 16)
                        {
                            crossingFeet = run.Body.Bottom;
                            crossed = frame;
                        }
                        task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task.TaskId);
                        if (frame < 3 || frame == released || frame == crossed || frame % 60 == 0)
                            Console.WriteLine($"R4 conveyor frame={frame} feet={run.Body.Bottom}/{run.Body.velocity} " +
                                $"request={request}/{pending} release={released} {PlanStatus(nav)} {RouteTrace(nav)}");
                    }
                }
                Console.WriteLine($"R4 attachment slow={slow} first={initial} released={released} firstEntrance={firstEntrance} " +
                    $"crossed={crossed}:{crossingFeet} arrived={task.State} feet={run.Body.Bottom} relocations={run.NativeRelocations}");
                Require(initial >= 0 && released > initial && crossed > released && Math.Abs(crossingFeet.X - RoomX(slow ? second : first)) < 48f &&
                    task.State == "succeeded" && OnFloor(run.Body, lower) && run.NativeRelocations == 0,
                    "native conveyor drift breaks the first attachment and the real fixed task consumes the second inlet");
            }
        }

        private static void CausalActualBase(object context, object host, object profiles, Player human)
        {
            string crop = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_BASE_CROP");
            if (string.IsNullOrWhiteSpace(crop)) return;
            string[] rows = File.ReadAllLines(crop);
            ExceptionDispatchInfo first = null;
            foreach (bool diagramRoof in new[] { false, true })
                foreach (BaseTrip trip in new[] { BaseTrip.Outbound, BaseTrip.Inbound, BaseTrip.Walking, BaseTrip.WalkOut, BaseTrip.InTrap })
                    try { RunActualBase(context, host, profiles, human, rows, trip, diagramRoof); }
                    catch (JueMingR.Testing.BusinessAssertionException ex)
                    {
                        Console.WriteLine(ex.Message);
                        if (first == null) first = ExceptionDispatchInfo.Capture(ex);
                    }
            try { RunActualBase(context, host, profiles, human, rows, BaseTrip.Walking, true, withoutWitnesses: true); }
            catch (JueMingR.Testing.BusinessAssertionException ex)
            {
                Console.WriteLine(ex.Message);
                if (first == null) first = ExceptionDispatchInfo.Capture(ex);
            }
            try { RunActualBase(context, host, profiles, human, rows, BaseTrip.Walking, true, hostile: true); }
            catch (JueMingR.Testing.BusinessAssertionException ex)
            {
                Console.WriteLine(ex.Message);
                if (first == null) first = ExceptionDispatchInfo.Capture(ex);
            }
            first?.Throw();
        }

        private static void RunActualBase(object context, object host, object profiles, Player human, string[] rows,
            BaseTrip trip, bool diagramRoof, bool hostile = false, bool withoutWitnesses = false)
        {
            int X(int x) => x - 4148 + 22;
            int Y(int y) => y - 532 + 72;
            Vector2 Feet(float x, int y) => new Vector2((x - 4148 + 22) * 16, Y(y) * 16);
            Vector2 inside = Feet(4206.5f, 554), outside = Feet(4238.5f, 563), slot = Feet(4228.5f, 559);
            if (trip == BaseTrip.Outbound)
            {
                inside = Feet(4238.2f, 546);
                outside = Feet(4248.5f, 563);
            }
            void Terrain()
            {
                foreach (string row in rows)
                {
                        string[] field = row.Split(',');
                        int Value(int i) => int.Parse(field[i], System.Globalization.CultureInfo.InvariantCulture);
                        var tile = Main.tile[X(Value(0)), Y(Value(1))];
                        int type = Value(2), shape = Value(3), flags = Value(9), extra = Value(10);
                        tile.active(type >= 0);
                        if (type >= 0)
                        {
                            tile.type = (ushort)type;
                            tile.frameX = (short)Value(4);
                            tile.frameY = (short)Value(5);
                        }
                        tile.halfBrick(shape == 1);
                        if (shape > 1) tile.slope((byte)(shape - 1));
                        tile.inActive((extra & 4) != 0);
                        tile.actuator((extra & 2) != 0);
                        tile.wire((flags & 2) != 0);
                        tile.wire2((flags & 4) != 0);
                        tile.wire3((flags & 8) != 0);
                        tile.wall = (ushort)Value(6);
                        tile.liquid = (byte)Value(7);
                        if (tile.liquid != 0) tile.liquidType((Value(8) >> 3 & 3) - 1);
                }
                if (diagramRoof)
                {
                    Fill(X(4158), X(4200), Y(539), TileID.WoodBlock);
                    Fill(X(4204), X(4246), Y(539), TileID.WoodBlock);
                    Fill(X(4201), X(4203), Y(539), TileID.Platforms);
                    PlaceFixtureTile(X(4159), Y(540), TileID.WoodBlock);
                    Main.tile[X(4159), Y(540)].slope(2);
                    PlaceFixtureTile(X(4245), Y(540), TileID.WoodBlock);
                    Main.tile[X(4245), Y(540)].slope(1);
                }
            }
            if (trip == BaseTrip.InTrap)
            {
                using (var manual = new NativeFollowWorld(context, host, profiles, human,
                    diagramRoof ? "real-slot-normal-r" : "real-slot-normal", outside, slot, Terrain, worldWidth: 240))
                {
                    Require(human.width == manual.Body.width && human.height == manual.Body.height,
                        "the native exit witness uses the same original dimensions as Follow");
                    int freed = -1;
                    for (int frame = 0; frame < 140 && freed < 0; frame++)
                    {
                        manual.Step(1, jump: frame >= 24 && frame % 34 < 30);
                        if (human.Bottom.X > Feet(4232.5f, 559).X) freed = frame;
                    }
                    Console.WriteLine($"R2 WORLD manual exit roof={diagramRoof} freed={freed} human={human.Bottom}/{human.velocity} relocations={manual.NativeRelocations}");
                }
                using (var manual = new NativeFollowWorld(context, host, profiles, human,
                    diagramRoof ? "real-slot-rat-r" : "real-slot-rat", outside, slot, Terrain, worldWidth: 240))
                {
                    human.mount.SetMount(MountID.Rat, human);
                    int freed = -1;
                    try
                    {
                        Require(human.width == 14 && human.height == 14, "the original Rat enters its compact geometry");
                        for (int frame = 0; frame < 140 && freed < 0; frame++)
                        {
                            manual.Step(1, jump: frame >= 24 && frame % 34 < 30);
                            if (human.Bottom.X > Feet(4232.5f, 559).X) freed = frame;
                        }
                        Console.WriteLine($"R2 WORLD manual rat exit roof={diagramRoof} freed={freed} human={human.Bottom}/{human.velocity} relocations={manual.NativeRelocations}");
                        Require(freed >= 0 && manual.NativeRelocations == 0, "the exact slot permits a real compact-body exit");
                    }
                    finally { human.mount.Dismount(human); }
                }
            }
            string name = hostile ? "base-hostile" : withoutWitnesses ? "base-walk-no-witness" : $"base-{trip}-{diagramRoof}";
            bool walking = trip == BaseTrip.Walking || trip == BaseTrip.WalkOut;
            bool exiting = trip == BaseTrip.Outbound || trip == BaseTrip.WalkOut;
            using (var run = new NativeFollowWorld(context, host, profiles, human, name,
                exiting ? inside : trip == BaseTrip.InTrap ? slot : outside,
                exiting || trip == BaseTrip.InTrap ? inside : outside, Terrain, worldWidth: 240))
            {
                bool rod = trip == BaseTrip.Outbound || trip == BaseTrip.Inbound;
                var goal = exiting ? outside : inside;
                var prior = human.inventory[human.selectedItem];
                int stable = 0, ownerStage = 0, crossed = -1, settled = -1, trapped = 0;
                int firstCommit = -1, firstSlotTouch = -1;
                Vector2 commitmentExit = default;
                bool ownerOpenedDoor = false;
                NPC oldEnemy = Main.npc[0];
                int temporaryTicks = 0, attackTicks = 0, afterTemporaryFollow = 0;
                int entranceWitnesses = 0, retainedWitnesses = 0, observedFramesWithoutHistory = 0, attachedFrames = 0;
                object trail = null;
                var journey = Get(Navigator(run.Actor), "journey");
                Action discardWitnesses = withoutWitnesses ? (Action)(() =>
                {
                    // Keep the actual live owner pose and segment. Empty only
                    // the historical connection samples after native movement.
                    trail = Call(host, "ObserveFollowOwner");
                    AccessTools.Field(trail.GetType(), "witnessCount").SetValue(trail, 0);
                    observedFramesWithoutHistory++;
                }) : null;
                NPC enemy = null;
                try
                {
                    if (trip == BaseTrip.InTrap)
                    {
                        run.Body.inventory[24] = new Item(ItemID.RatMountItem);
                        run.Body.mount.SetMount(MountID.Rat, run.Body);
                        Require(run.Body.width == 14 && run.Body.height == 14, "Follow starts from the witnessed original compact pose");
                    }
                    if (hostile)
                    {
                        enemy = new NPC();
                        enemy.SetDefaults(NPCID.Zombie);
                        enemy.whoAmI = 0;
                        enemy.active = true;
                        enemy.damage = 1;
                        enemy.life = enemy.lifeMax = 10000;
                        enemy.Bottom = outside - new Vector2(20f, 0f);
                        Main.npc[0] = enemy;
                        run.Body.inventory[0] = new Item(ItemID.Flamethrower);
                        run.Body.inventory[54] = new Item(ItemID.Gel) { stack = 100 };
                        var profile = (CompanionProfile)Get(run.Actor, "Profile");
                        Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior
                        {
                            Follow = true, AttackEnabled = true, HealthRecoveryEnabled = false,
                            MainWeapons = new[] { new CompanionWeaponPreference(ItemID.Flamethrower, 0, 0) }
                        }), "the same actual base enables an ordinary combat preference");
                    }
                    if (rod)
                    {
                        human.inventory[human.selectedItem] = new Item(ItemID.RodofDiscord);
                        human.itemAnimation = human.itemTime = 0;
                    }
                    for (int frame = 0; frame < 1000 && settled < 0; frame++)
                    {
                        // A short real native contact risk forces temporary
                        // control before the enemy moves to the combat site.
                        if (hostile && frame == 8)
                        {
                            enemy.damage = 0;
                            enemy.Bottom = slot;
                        }
                        float centralX = Feet(4202.5f, 554).X;
                        if (walking)
                        {
                            // One normal door interaction on approach. The
                            // human's timing does not observe the follower.
                            int doorX = X(4230), doorY = Y(561);
                            if (!ownerOpenedDoor && Math.Abs(human.Bottom.X - doorX * 16) < 44f &&
                                Main.tile[doorX, doorY].type == TileID.ClosedDoor)
                                ownerOpenedDoor = WorldGen.OpenDoor(doorX, doorY, -1) || WorldGen.OpenDoor(doorX, doorY, 1);
                            if (ownerStage == 0 && Math.Abs(human.Bottom.X - centralX) < 5f) ownerStage++;
                            if (ownerStage == 1 && OnFloor(human, Y(exiting ? 563 : 554))) ownerStage++;
                        }
                        int walk = walking ? NativeAxisTo(human, ownerStage == 2 ? goal.X : centralX) : 0;
                        run.Step(walk, jump: !exiting && ownerStage == 1 && human.releaseJump,
                            down: exiting && walking && ownerStage == 1,
                            betweenFollowers: hostile ? (Action)(() => NativeCompanionNavigationChecks.UpdateOwnedShots(run.Body)) : null,
                            rodTarget: rod && frame < 3 && run.NativeRelocations == 0 ? goal : (Vector2?)null,
                            beforeFollowers: discardWitnesses);
                        if (walking)
                        {
                            trail = trail ?? Get(host, "ownerTrail");
                            int count = (int)Get(trail, "witnessCount");
                            if (count > retainedWitnesses) retainedWitnesses = count;
                            if ((long)Get(journey, "ActiveWitness") != 0 || (long)Get(journey, "PassedWitness") != 0) attachedFrames++;
                            if (count > 0 && entranceWitnesses == 0)
                            {
                                var witnesses = (Array)Get(trail, "witnesses");
                                int start = (int)Get(trail, "witnessStart");
                                for (int i = 0; i < count; i++)
                                {
                                    object point = witnesses.GetValue((start + i) % witnesses.Length);
                                    if ((bool)Get(point, "Landmark") && Get(point, "Mode").ToString().Contains("Door")) entranceWitnesses++;
                                }
                            }
                        }
                        if (hostile)
                        {
                            if ((bool)Get(Navigator(run.Actor), "TemporaryControl")) temporaryTicks++;
                            else if (temporaryTicks > 0 && Math.Abs(run.Body.velocity.X) > .4f) afterTemporaryFollow++;
                            if (run.Body.controlUseItem) attackTicks++;
                        }
                        var activeNavigator = Navigator(run.Actor);
                        if (firstCommit < 0 && (bool)Get(activeNavigator, "ActionCommitted"))
                        {
                            firstCommit = frame;
                            commitmentExit = (Vector2)Get(Get(activeNavigator, "program"), "Goal");
                        }
                        if (Vector2.DistanceSquared(run.Body.Bottom, slot) < 28f * 28f)
                        {
                            if (firstSlotTouch < 0) firstSlotTouch = frame;
                            trapped++;
                        }
                        float deck = Y(554) * 16;
                        if (crossed < 0 && (exiting ? run.Body.Bottom.Y > deck + 12f :
                            run.Body.Bottom.Y <= deck && run.Body.Bottom.X > Feet(4179, 554).X && run.Body.Bottom.X < Feet(4226, 554).X))
                            crossed = frame;
                        bool close = crossed >= 0 && Math.Abs(human.Bottom.Y - run.Body.Bottom.Y) < 3f &&
                            Math.Abs(human.Bottom.X - run.Body.Bottom.X) <= OrdinaryFollowSpacing;
                        stable = close ? stable + 1 : 0;
                        if (stable >= 12) settled = frame;
                        if (frame == 0 || frame == 180 || frame == 420 || frame == 800 || frame == 999 || frame == crossed)
                            Console.WriteLine($"R2 WORLD {trip} roof={diagramRoof} frame={frame} owner={human.Bottom} body={run.Body.Bottom}/{run.Body.velocity} route={RouteStep(run.Actor)} {RouteTrace(Navigator(run.Actor))}");
                    }
                }
                finally
                {
                    if (hostile) Main.npc[0] = oldEnemy;
                    human.inventory[human.selectedItem] = prior;
                    int chaos = human.FindBuffIndex(BuffID.ChaosState);
                    if (chaos >= 0) human.DelBuff(chaos);
                }
                Console.WriteLine($"R2 WORLD {trip} roof={diagramRoof} hostile={hostile} crossed={crossed} settled={settled} ownerDoor={ownerOpenedDoor} ownerWalkStage={ownerStage} trapFrames={trapped} relocations={run.NativeRelocations} temporary={temporaryTicks} followingAfterTemporary={afterTemporaryFollow} attackTicks={attackTicks} enemyLife={enemy?.life} firstCommit={firstCommit}:{commitmentExit} firstSlotTouch={firstSlotTouch}");
                if (trip == BaseTrip.Walking)
                    Console.WriteLine($"R2 N-D owner walking withoutWitnesses={withoutWitnesses} roof={diagramRoof} hostile={hostile} entranceWitnesses={entranceWitnesses} retainedWitnesses={retainedWitnesses} observedFramesWithoutHistory={observedFramesWithoutHistory} attachedFrames={attachedFrames} settled={settled}");
                Require(settled > crossed && crossed >= 0 && run.NativeRelocations == (rod ? 1 : 0) &&
                    (!walking || ownerStage == 2) && trapped < 180,
                    $"the world crop {trip} reaches the owner's actual floor, including exit from the slot (roof={diagramRoof})");
                Require(trip == BaseTrip.InTrap || firstSlotTouch < 0, "the original crop never uses the dead slot as an inlet");
                Require(!walking || ownerOpenedDoor && (withoutWitnesses ? retainedWitnesses == 0 &&
                    attachedFrames == 0 && observedFramesWithoutHistory == settled + 1 : entranceWitnesses > 0),
                    "the native walking comparison records a real door landmark or completes with current owner observations only");
                Require(!hostile || temporaryTicks > 0 && afterTemporaryFollow > 0 && attackTicks > 0 && enemy.life < enemy.lifeMax,
                    "real combat temporarily owns movement, deals actual damage and returns ordinary walking to the same goal");
            }
        }
    }
}
