using System;
using System.Reflection;
using System.Collections.Generic;
using JueMingR.Features.MapMarkers;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static CompanionTaskSnapshot SubmitDestination(object host, object actor, Player human, string destination, string marker = null)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
            var args = new Dictionary<string, object> { ["destination"] = destination };
            if (marker != null) args["reference"] = "marker:" + marker;
            var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "前往原版落脚点",
                new[] { new CompanionTaskStep("move_to", args) }, Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
            Require(task.State == "accepted", "use the normal fixed destination request: " + task.Detail);
            return task;
        }

        private static bool NativeStanding(Player body, Vector2 feet, float xTolerance) =>
            Math.Abs(body.Bottom.X - feet.X) <= xTolerance && Math.Abs(body.Bottom.Y - feet.Y) < .15f &&
            Math.Abs(body.velocity.X) <= .55f && Math.Abs(body.velocity.Y) <= .55f &&
            !Collision.SolidCollision(body.position, body.width, body.height) &&
            Collision.TileCollision(body.position, new Vector2(0, 1), body.width, body.height, false, false).Y < .1f;

        private static void GroundAndCompactDestination(object context, object host, object profiles, Player human, bool compact)
        {
            const int floor = 91, entrance = 74;
            var start = new Vector2(69 * 16 + 8, floor * 16);
            var end = new Vector2(79 * 16 + 5, floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human,
                compact ? "real-compact" : "real-ground-exit", start, start, () =>
                {
                    Fill(62, 92, floor, TileID.Stone);
                    Fill(entrance, 90, floor - (compact ? 2 : 4), TileID.Stone);
                }))
            {
                var body = run.Body;
                if (compact) body.miscEquips[3] = new Item(ItemID.RatMountItem);
                else
                {
                    body.miscEquips[3] = new Item(ItemID.BlessedApple);
                    body.mount.SetMount(MountID.Unicorn, body);
                }
                Require(compact ? !body.mount.Active && body.height == 42 : body.mount.Active && body.height > 48,
                    "the actor starts in the larger live shape");
                // The owner stays outside the narrow area. The world marker
                // is a coordinate, so no owner collision box is borrowed.
                var marker = new MarkerRecord(Guid.NewGuid().ToString("N"), end.X / 16f, end.Y / 16f, 8, "真实窄站位");
                var before = Get(host, "TaskMarkers");
                Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { marker }));
                try
                {
                    run.Step();
                    var task = SubmitDestination(host, run.Actor, human, "marker", marker.Id);
                    int change = -1, entered = -1, received = -1, stable = 0;
                    string state = task.State;
                    for (int frame = 0; frame < 850; frame++)
                    {
                        run.Step();
                        if (change < 0 && (compact ? body.mount.Active && body.mount.Type == MountID.Rat &&
                            body.width == 14 && body.height == 14 : !body.mount.Active && body.height == 42))
                            change = frame;
                        if (entered < 0 && body.Left.X >= entrance * 16) entered = frame;
                        bool physical = NativeStanding(body, end, body.width * .5f) && body.Left.X >= entrance * 16 &&
                            (compact ? body.mount.Active && body.mount.Type == MountID.Rat : !body.mount.Active);
                        stable = physical ? stable + 1 : 0;
                        state = R5MoveState(host, run.Actor, task);
                        if (frame == 0 || frame == change || frame == entered || frame % 180 == 179)
                            Console.WriteLine($"CONT2 SHAPE compact={compact} frame={frame} feet={body.Bottom}/{body.velocity} shape={body.width}x{body.height} actualMount={body.mount.Type} state={state} act={RouteStep(run.Actor)}");
                        if (state == "succeeded") { received = frame; break; }
                        if (state == "failed" || state == "cancelled") break;
                    }
                    Console.WriteLine($"CONT2 SHAPE compact={compact} nativeChange={change} entered={entered} received={received} standing={stable} relocate={run.NativeRelocations} state={state}");
                    Require(change >= 0 && entered > change && received > entered && stable >= 12 && run.NativeRelocations == 0,
                        "the preflight destination is reached with the real changed native box and no relocation");
                }
                finally { Set(host, "TaskMarkers", before); }
            }
        }

        private static void RepeatVerifiedMarker(object context, object host, object profiles, Player human)
        {
            const int floor = 91;
            var end = new Vector2(76 * 16 + 5.25f, floor * 16);
            var start = new Vector2(67 * 16 + 8, floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "repeat-marker", start, start,
                () => Fill(59, 100, floor, TileID.Stone)))
            {
                var marker = new MarkerRecord(Guid.NewGuid().ToString("N"), end.X / 16f, (end.Y + 4.375f) / 16f, 8, "地表下地点");
                var before = Get(host, "TaskMarkers");
                Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { marker }));
                try
                {
                    var first = SubmitDestination(host, run.Actor, human, "marker", marker.Id);
                    string Wait(CompanionTaskSnapshot task, int frames = 480)
                    {
                        string state = task.State;
                        for (int i = 0; i < frames && (state == "accepted" || state == "running" || state == "waiting"); i++)
                        {
                            run.Step();
                            state = R5MoveState(host, run.Actor, task);
                        }
                        return state;
                    }
                    Require(Wait(first) == "succeeded" && NativeStanding(run.Body, end, 10),
                        "the continuous marker first delivers real support in its original column");
                    var remembered = (Vector2)Get(run.Actor, "TaskLastFeet");
                    Require(Math.Abs(remembered.X - end.X) <= 9 && remembered.Y == end.Y,
                        "store the confirmed support position rather than the embedded marker");
                    var againHere = SubmitDestination(host, run.Actor, human, "task_target");
                    Require(Wait(againHere) == "succeeded" && NativeStanding(run.Body, remembered, run.Body.width * .5f),
                        "a repeat issued from the actual marker succeeds through native support");
                    int stepsAway = 0;
                    while (Math.Abs(run.Body.Bottom.X - end.X) <= 65 && stepsAway++ < 400) run.Step();
                    Require(stepsAway < 400, "normal Follow really departs the saved marker");
                    var returning = SubmitDestination(host, run.Actor, human, "task_target");
                    Require(Wait(returning) == "succeeded" && NativeStanding(run.Body, remembered, run.Body.width * .5f),
                        "the new task physically returns to the verified column and floor");
                    while (Math.Abs(run.Body.Bottom.X - end.X) <= 65 && stepsAway++ < 800) run.Step();
                    Require(stepsAway < 800, "the ordinary body really vacates the stand before the floor edit");
                    for (int x = 74; x <= 78; x++) WorldGen.KillTile(x, floor, noItem: true);
                    var invalid = SubmitDestination(host, run.Actor, human, "task_target");
                    string after = Wait(invalid);
                    Console.WriteLine($"CONT2 SAVED markY={end.Y + 4.375f} savedFeet={remembered} afterRemoval={after} body={run.Body.Bottom} relocate={run.NativeRelocations}");
                    Require(after == "failed" && run.NativeRelocations == 0,
                        "reusing a coordinate cannot certify the removed support or silently select another floor");
                }
                finally { Set(host, "TaskMarkers", before); }
            }
        }

        private static void OwnerAcrossOneWall(object context, object host, object profiles, Player human, bool airborne = false)
        {
            const int floor = 90, wall = 80;
            float boundary = wall * 16;
            var first = new Vector2(boundary - 11, floor * 16);
            var second = new Vector2(boundary + 27, floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, airborne ? "owner-wall-air" : "owner-wall", second + new Vector2(3, 0), first, () =>
            {
                Fill(60, 110, floor, TileID.Stone);
                for (int y = 42; y < floor; y++) Fill(wall, wall, y, TileID.Stone);
            }))
            {
                int slot = human.selectedItem;
                var old = human.inventory[slot];
                try
                {
                    run.Step();
                    run.Step();
                    if (airborne) run.Step(jump: true);
                    Vector2 dispatched = human.Bottom;
                    bool genuinelyAirborne = dispatched.Y < floor * 16 - 2f && human.velocity.Y < -.5f;
                    Require(!airborne || genuinelyAirborne, "the request is issued from a real native rising jump");
                    var task = SubmitDestination(host, run.Actor, human, "owner");
                    for (int i = 0; i < 3; i++) run.Step();
                    Require(run.Body.Left.X >= boundary + 16 && R5MoveState(host, run.Actor, task) != "succeeded",
                        "the body is already on the other side and cannot receive the predecessor through stone");
                    bool trailAbsent = GetOptional(host, "ownerTrail") == null;
                    var initial = Get(run.Actor, "TaskTravel");
                    float originalX = ((Vector2)Get(initial, "Feet")).X;
                    var destination = Get(initial, "Destination");
                    int originalY = (int)Get(destination, "Y");
                    bool capturedAir = GetOptional(GetOptional(destination, "StandAnchor"), "Grounded") is bool grounded && !grounded;
                    Require(originalX < boundary && (!airborne || trailAbsent && capturedAir),
                        "a fixed-only route holds the original airborne anchor and left stand while no Follow trail exists");
                    human.inventory[slot] = new Item(ItemID.RodOfHarmony);
                    human.itemAnimation = human.itemTime = 0;
                    int warp = -1, rebound = -1, success = -1;
                    string state = task.State;
                    for (int frame = 0; frame < 200; frame++)
                    {
                        run.Step(rodTarget: run.NativeRelocations == 0 && frame < 5 ? second : (Vector2?)null);
                        if (warp < 0 && run.NativeRelocations == 1) warp = frame;
                        if (rebound < 0 && GetOptional(run.Actor, "TaskTravel") is object travel &&
                            ((Vector2)Get(travel, "Feet")).X >= boundary + 16)
                            rebound = frame;
                        state = R5MoveState(host, run.Actor, task);
                        if (state == "succeeded") { success = frame; break; }
                        if (state == "failed" || state == "cancelled") break;
                    }
                    Vector2 ownerAtReceipt = human.Bottom, receiverAtReceipt = run.Body.Bottom;
                    var ownerSideFloor = new Vector2(ownerAtReceipt.X, floor * 16);
                    bool receivingSupport = run.Body.Left.X >= boundary + 16 && NativeStanding(run.Body, ownerSideFloor, 20);
                    int landed = -1, stable = 0;
                    for (int frame = 0; success >= 0 && frame < 90 && stable < 12; frame++)
                    {
                        run.Step();
                        bool ownerSupported = NativeStanding(human, second, 1);
                        if (ownerSupported && landed < 0) landed = frame;
                        bool nativeSameSide = run.Body.Left.X >= boundary + 16 &&
                            NativeStanding(run.Body, human.Bottom, 20);
                        stable = ownerSupported && nativeSameSide ? stable + 1 : 0;
                    }
                    Console.WriteLine($"CONT2 OWNER airborne={airborne} genuineAir={genuinelyAirborne} noTrail={trailAbsent} " +
                        $"capturedAir={capturedAir} oldRow={originalY} send={dispatched} initialX={originalX} " +
                        $"ownerAtReceipt={ownerAtReceipt} deltaTile={ownerAtReceipt.ToTileCoordinates().X - first.ToTileCoordinates().X} " +
                        $"warp={warp} newRoute={rebound} success={success} receiver={receiverAtReceipt} supported={receivingSupport} " +
                        $"landedAfterReceipt={landed} stable={stable} relocate={run.NativeRelocations}");
                    Require(warp >= 0 && ownerAtReceipt.ToTileCoordinates().X - first.ToTileCoordinates().X == 2 &&
                        Math.Abs(ownerAtReceipt.ToTileCoordinates().Y - originalY) <= 2 &&
                        success >= warp && (rebound >= warp || success == warp) &&
                        receivingSupport && landed >= 0 && stable == 12 && run.NativeRelocations == 1,
                        "a native owner warp across two columns invalidates the old destination and only the live receiver can complete");
                }
                finally { human.inventory[slot] = old; }
            }
        }

        private static void MovingOwnerDestination(object context, object host, object profiles, Player human)
        {
            const int floor = 90;
            var ownerStart = new Vector2(74 * 16 + 8, floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "owner-walking-goal",
                new Vector2(62 * 16 + 8, floor * 16), ownerStart,
                () => Fill(56, 126, floor, TileID.Stone)))
            {
                run.Step();
                var task = SubmitDestination(host, run.Actor, human, "owner");
                Vector2? prior = null;
                int distinct = 0, reached = -1;
                string state = task.State;
                for (int frame = 0; frame < 500; frame++)
                {
                    run.Step(frame < 100 ? 1 : 0);
                    if (GetOptional(run.Actor, "TaskTravel") is object travel)
                    {
                        var feet = (Vector2)Get(travel, "Feet");
                        if (prior != feet) { prior = feet; distinct++; }
                    }
                    state = R5MoveState(host, run.Actor, task);
                    if (state == "succeeded") { reached = frame; break; }
                    if (state == "failed" || state == "cancelled") break;
                }
                Console.WriteLine($"CONT2 OWNER walking delta={human.Bottom.X - ownerStart.X} routes={distinct} reached={reached} owner={human.Bottom} body={run.Body.Bottom} relocations={run.NativeRelocations}");
                Require(reached >= 100 && human.Bottom.X - ownerStart.X >= 100f && distinct > 1 && distinct < 20 &&
                    NativeStanding(run.Body, human.Bottom, 20) && run.NativeRelocations == 0,
                    "a walking owner's real position converges without recreating a route every frame");
            }
        }

        private static void FixedPlatformAfterNativeDismount(object context, object host, object profiles, Player human,
            bool startsMounted = true, bool upperPlatform = true)
        {
            const int deck = 88;
            var start = new Vector2(69 * 16 + 8, deck * 16);
            var target = new Vector2(83 * 16 + 5, deck * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, $"deck-{startsMounted}-{upperPlatform}", start, start, () =>
            {
                Fill(62, 75, deck, TileID.Stone);
                Fill(76, 95, deck, upperPlatform ? TileID.Platforms : TileID.Stone);
                Fill(62, 96, deck + 1, TileID.Stone);
            }))
            {
                var body = run.Body;
                if (startsMounted)
                {
                    body.miscEquips[3] = new Item(ItemID.CosmicCarKey);
                    body.mount.SetMount(MountID.UFO, body);
                }
                run.Step();
                Require(body.mount.Active == startsMounted && (!startsMounted || body.mount.Type == MountID.UFO) &&
                    NativeStanding(body, start, 2), "the original starting body stands on the known solid approach");
                bool requiresDismount = startsMounted && upperPlatform;
                // The worker stores the requested feet, not a hypothetical mount pose.
                // Verify the marker on the actual body after native height changes.
                var graph = SearchNative(run.Actor, body, body.Bottom, target);
                bool graphCorrect = (Vector2)Get(graph, "RequestGoal") == target &&
                    ((Point)Get(graph, "Goal")).Y == deck;
                var marker = new MarkerRecord(Guid.NewGuid().ToString("N"), target.X / 16f, target.Y / 16f, 8, "指定平台上表面");
                var before = Get(host, "TaskMarkers");
                Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { marker }));
                try
                {
                    var task = SubmitDestination(host, run.Actor, human, "marker", marker.Id);
                    string state = task.State;
                    int dismount = -1, below = -1, done = -1, stable = 0;
                    Vector2? offered = null;
                    for (int frame = 0; frame < 700; frame++)
                    {
                        run.Step();
                        if (GetOptional(run.Actor, "TaskTravel") is object travel) offered = (Vector2)Get(travel, "Feet");
                        if (startsMounted && dismount < 0 && !body.mount.Active) dismount = frame;
                        if (below < 0 && body.Left.X >= 76 * 16 && Math.Abs(body.Bottom.Y - (deck + 1) * 16) < .2f) below = frame;
                        stable = (!requiresDismount || !body.mount.Active) && NativeStanding(body, target, body.width * .5f) ? stable + 1 : 0;
                        state = R5MoveState(host, run.Actor, task);
                        if (frame % 120 == 0 || frame == dismount || frame == below || state == "succeeded")
                            Console.WriteLine($"DEEP196 PLATFORM f={frame} receivedGoal={offered} feet={body.Bottom}/{body.velocity} mounted={body.mount.Type} state={state} act={RouteStep(run.Actor)}");
                        if (state == "succeeded") { done = frame; break; }
                        if (state == "failed" || state == "cancelled") break;
                    }
                    Console.WriteLine($"DEEP196 PLATFORM control={startsMounted}/{upperPlatform} offered={offered} dismount={dismount} lowerContact={below} done={done} stable={stable} nativeWarps={run.NativeRelocations}");
                    Require(graphCorrect && offered?.Y == target.Y && body.mount.Active == (startsMounted && !upperPlatform) && (!requiresDismount || dismount >= 0 && done > dismount) &&
                        done >= 0 && stable >= 12 &&
                        run.NativeRelocations == 0, "turn the preflight platform into the delivered native standing contact after a legal dismount");
                }
                finally { Set(host, "TaskMarkers", before); }
            }
        }

        private static void OwnerLandsAcrossSolidLip(object context, object host, object profiles, Player human)
        {
            const int floor = 90, wall = 80;
            float boundary = wall * 16f;
            var first = new Vector2(boundary - 11, floor * 16f);
            var second = new Vector2(boundary + 25, floor * 16f);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "owner-natural-side", second + new Vector2(3, 0), first, () =>
            {
                Fill(60, 108, floor, TileID.Stone);
                Fill(wall, wall, floor - 1, TileID.Stone);
                Fill(wall, wall, floor - 2, TileID.Stone);
            }))
            {
                run.Step();
                for (int rising = 0; rising < 5; rising++) run.Step(jump: true);
                Vector2 offeredFrom = human.Bottom;
                Require(offeredFrom.X < boundary && human.velocity.Y < -.5f && offeredFrom.Y < first.Y - 5f,
                    "the owner sends the destination while rising on the old side");
                var task = SubmitDestination(host, run.Actor, human, "owner");
                Point origin = offeredFrom.ToTileCoordinates();
                int onRight = -1, reroute = -1, receipt = -1, changedX = 0, changedY = 0;
                bool received = false, oldWasAirborne = false;
                for (int frame = 0; frame < 150; frame++)
                {
                    run.Step(NativeAxisTo(human, second.X), jump: frame < 3);
                    var ownerCell = human.Bottom.ToTileCoordinates();
                    changedX = Math.Max(changedX, Math.Abs(ownerCell.X - origin.X));
                    changedY = Math.Max(changedY, Math.Abs(ownerCell.Y - origin.Y));
                    bool ground = human.Left.X >= boundary + 16 && Math.Abs(human.Bottom.Y - second.Y) < .15f &&
                        Collision.TileCollision(human.position, new Vector2(0, 1), human.width, human.height, false, false).Y < .1f;
                    if (ground && onRight < 0) onRight = frame;
                    object travel = GetOptional(run.Actor, "TaskTravel");
                    Vector2? travelGoal = travel == null ? (Vector2?)null : (Vector2)Get(travel, "Feet");
                    if (frame == 0 && travel != null && GetOptional(travel, "Destination") is object previous &&
                        GetOptional(previous, "StandAnchor") is object stand)
                        oldWasAirborne = GetOptional(stand, "Grounded") is bool grounded && !grounded;
                    if (reroute < 0 && travelGoal?.X >= boundary + 16 && Math.Abs(travelGoal.Value.Y - second.Y) < .1f) reroute = frame;
                    var state = R5MoveState(host, run.Actor, task);
                    if (frame % 20 == 0 || frame == onRight || frame == reroute || state == "succeeded")
                        Console.WriteLine($"DEEP196 OWNER NATURAL f={frame} player={human.Bottom}/{human.velocity} body={run.Body.Bottom}/{run.Body.velocity} travel={travelGoal} state={state}");
                    if (state == "succeeded")
                    {
                        receipt = frame;
                        received = ground && run.Body.Left.X >= boundary + 16 && NativeStanding(run.Body, human.Bottom, 20);
                        break;
                    }
                    if (state == "failed" || state == "cancelled") break;
                }
                Console.WriteLine($"DEEP196 OWNER NATURAL issued={offeredFrom} genuineOldAir={oldWasAirborne} changedCols={changedX} changedRows={changedY} planted={onRight} rerouted={reroute} receipt={receipt} sameSide={received} warps={run.NativeRelocations}");
                Require(oldWasAirborne && onRight >= 0 && reroute >= onRight && reroute <= onRight + 2 && receipt >= reroute &&
                    changedX <= 2 && changedY <= 2 && received && run.NativeRelocations == 0,
                    "a genuine small natural jump to the other support chooses the new side on time without a warp");
            }
            OwnerStaysAboveStand(context, host, profiles, human);
        }

        private static void OwnerStaysAboveStand(object context, object host, object profiles, Player human)
        {
            const int floor = 90, wall = 80;
            var ownerFeet = new Vector2(wall * 16 - 14, floor * 16 - 44);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "owner-hover-stand",
                new Vector2(wall * 16 + 28, floor * 16), ownerFeet, () =>
                {
                    Fill(60, 108, floor, TileID.Stone);
                    Fill(wall, wall, floor - 1, TileID.Stone);
                    Fill(wall, wall, floor - 2, TileID.Stone);
                }))
            {
                try
                {
                    human.mount.SetMount(MountID.WitchBroom, human);
                    human.Bottom = ownerFeet;
                    run.Step();
                    var task = SubmitDestination(host, run.Actor, human, "owner");
                    int crossed = -1, settled = -1;
                    bool hovering = true;
                    for (int frame = 0; frame < 320; frame++)
                    {
                        run.Step();
                        hovering &= human.mount.Active && human.Bottom.Y < floor * 16 - 20;
                        if (crossed < 0 && run.Body.Right.X <= wall * 16) crossed = frame;
                        string state = R5MoveState(host, run.Actor, task);
                        if (state == "succeeded") { settled = frame; break; }
                        if (state == "failed" || state == "cancelled") break;
                    }
                    Console.WriteLine($"FIXED OWNER HOVER air={hovering} cross={crossed} arrived={settled} feet={run.Body.Bottom} owner={human.Bottom}");
                    Require(hovering && crossed >= 0 && settled >= crossed && run.NativeRelocations == 0 &&
                        run.Body.Right.X <= wall * 16 && NativeStanding(run.Body, new Vector2(ownerFeet.X, floor * 16), 12),
                        "a sustained native hover releases the bounded wait and receives the actual stand across the lip");
                }
                finally { if (human.mount.Active) human.mount.Dismount(human); }
            }
        }
    }
}
