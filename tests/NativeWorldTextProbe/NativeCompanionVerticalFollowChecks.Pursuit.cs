using System;
using System.Reflection;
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
        // First leave through a platform toward a safe 25-tile landing. The
        // owner then moves off that ledge. A re-selection made after only one
        // tile of descent must still count it against the adjacent 26-tile fall.
        internal static void ReplanDuringDrop(object host, object profiles, Player human)
        {
            const int upper = 80, lower = upper + 25;
            float x = RoomX(60);
            using (var run = new Scenario(host, profiles, human, "fall-replan", x, upper, () =>
            {
                Fill(35, 100, upper, TileID.Platforms);
                Fill(35, 61, lower, TileID.Stone);
                Fill(62, 100, lower + 1, TileID.Stone);
            }))
            {
                var body = run.Body;
                for (int wait = 0; body.immune && wait < 150; wait++) run.StepOwner(Vector2.Zero);
                Require(!body.immune && !body.noFallDmg && !body.hasWings && !body.mount.Active && body.extraFall == 0,
                    "fall comparison starts without spawn protection, extra fall tolerance or flight");
                int start = body.fallStart, life = body.statLife, drop = -1, landed = -1, right = 0;
                human.Bottom = new Vector2(x, lower * 16);
                for (int tick = 0; tick < 220; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (drop < 0 && body.Bottom.Y > upper * 16 + 1f && body.velocity.Y > 0) drop = tick;
                    if (drop < 0) continue;
                    // Change only the scripted target before the rider clears
                    // the source. The falling follower keeps its full velocity.
                    if (tick == drop) human.Bottom = new Vector2(RoomX(75), (lower + 1) * 16);
                    if (body.controlRight) right++;
                    if (body.Bottom.Y >= lower * 16 - 1f && Math.Abs(body.velocity.Y) < .1f) { landed = tick; break; }
                    Require(body.fallStart == start, "the same native fall-start remains in force during airborne re-selection");
                }
                var contact = body.Bottom;
                bool safeSupport = OnFloor(body, lower);
                // Vanilla settles the preceding collision on the next update.
                if (landed >= 0) run.StepOwner(Vector2.Zero);
                Console.WriteLine($"NAV cumulative fall start={start} drop={drop} landing={landed} right={right} feet={contact} life={life}/{body.statLife}");
                Require(drop >= 0 && landed > drop && safeSupport && body.statLife == life && !body.dead,
                    "a lower adjacent floor cannot replace the safe direct landing by forgetting already fallen height");
            }
        }

        // Delay only collection of a real worker result. The game controls, route
        // calculation, movement and landing are untouched. The barrier happens
        // once per jump, independently of the free-running climbs.
        private static bool holdReply;
        private static bool AllowCollect() => !holdReply;

        // Section fixtures widen the world to 320 columns, and the two-body
        // pursuit restores 160. Let the real worker bind the changed world
        // before simulating partial sections or counting pursuit frames.
        // Pumping the document alone advances neither the actors nor the planner.
        private static void AwaitSectionWorld(object host)
        {
            var zones = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones");
            if (zones == null) return; // Historical hosts before world restrictions.
            var pump = AccessTools.Method(zones, "Pump");
            var root = new[] { Get(host, "zoneGameDirectory") };
            NativeQuickItemChecks.Until(() =>
            {
                pump.Invoke(null, root);
                var map = AccessTools.Property(zones, "Current").GetValue(null);
                return (bool)AccessTools.Property(zones, "CanEdit").GetValue(null) && (bool)Get(map, "Ready") &&
                    (int)Get(map, "Width") == Main.maxTilesX && (int)Get(map, "Height") == Main.maxTilesY;
            });
        }

        // No network client is started. Only the observation and decision run
        // under a partial client section map, never Player.Update or a send.
        internal static void SectionBoundary(object context, object host, object profiles, Player human, bool wet, bool ahead)
        {
            const int floor = 95;
            int column = ahead ? 197 : 207;
            using (var run = new NativeFollowWorld(context, host, profiles, human, $"edge-{wet}-{ahead}",
                new Vector2(RoomX(column), floor * 16), new Vector2(RoomX(220), floor * 16),
                () => Fill(170, 245, floor, TileID.Stone), worldWidth: 320))
            {
                run.Step();
                AwaitSectionWorld(host);
                var behavior = Get(run.Actor, "Behavior");
                var mobility = Get(run.Actor, "Mobility");
                var nav = Navigator(run.Actor);
                var prefs = new CompanionBehavior { Follow = true, AttackEnabled = false };
                var previousSections = Main.sectionManager;
                int previousMode = Main.netMode;
                bool previousWet = run.Body.wet;
                object Decide() => Call(behavior, "DecideMobility", run.Body, human, prefs, true, null, false, false, null,
                    mobility, false, null);
                try
                {
                    Main.netMode = 1;
                    Main.sectionManager = new WorldSections(2, 2);
                    Main.sectionManager.SetSectionLoaded(ahead ? 0 : 1, 0);
                    run.Body.wet = wet;
                    Call(mobility, "ObserveBody", run.Body, false);
                    var frame = Decide();
                    var missing = GetOptional(nav, "AwaitingCell");
                    Console.WriteLine($"NAV sections wet={wet} ahead={ahead} move={Get(frame, "Move")} missing={missing}");
                    if (ahead)
                    {
                        Require((int)Get(frame, "Move") == 0 && !(bool)Get(frame, "Jump") && !(bool)Get(frame, "Drop") &&
                            missing is Point cell && cell.X == 200, "a missing swept footprint halts dry/wet travel and names the unloaded section");
                        CheckPathDependency(run.Actor, run.Body, frame, (Point)missing);
                        Main.sectionManager.SetSectionLoaded(1, 0);
                        frame = Decide();
                    }
                    CheckPathDependency(run.Actor, run.Body, frame, null);
                    Require((int)Get(frame, "Move") > 0 && GetOptional(nav, "AwaitingCell") == null,
                        "a loaded forward lane allows movement after section receipt and with missing terrain behind");
                }
                finally
                {
                    Main.netMode = previousMode;
                    Main.sectionManager = previousSections;
                    run.Body.wet = previousWet;
                }
            }
        }

        // An unloaded destination lies beyond the local collision window. Test
        // the request/acknowledgement path independently of any real client.
        internal static void MissingDestination(object context, object host, object profiles, Player human)
        {
            const int floor = 95;
            var start = new Vector2(RoomX(180), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "missing-destination", start, start, () =>
            {
                Fill(150, 245, floor, TileID.Stone);
                for (int y = floor - 3; y < floor; y++) Fill(191, 191, y, TileID.Stone);
            }, worldWidth: 320))
            {
                run.Step();
                AwaitSectionWorld(host);
                var behavior = Get(run.Actor, "Behavior");
                var mobility = Get(run.Actor, "Mobility");
                var nav = Navigator(run.Actor);
                var travel = Make(host.GetType().GetNestedType("TaskTravel", ReflectionMembers));
                var previous = GetOptional(behavior, "TaskTravel");
                var prefs = new CompanionBehavior { Follow = false, AttackEnabled = false };
                var planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                var requests = planner.GetProperty("Requests", ReflectionMembers);
                var previousSections = Main.sectionManager;
                int previousMode = Main.netMode;
                object Decide()
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    return Call(behavior, "DecideMobility", run.Body, null, prefs, true, null, false, false, null,
                        mobility, false, null);
                }
                try
                {
                    Set(behavior, "TaskTravel", travel);
                    var near = run.Body.Bottom + new Vector2(12, 0);
                    Set(travel, "Feet", near);
                    var frame = Decide();
                    Require(!(bool)Call(nav, "TaskArrived", run.Body, near) && (int)Get(frame, "Move") == 1,
                        "a 12px gap lies outside the fixed task radius and receives an approach input");
                    Set(travel, "Feet", new Vector2(RoomX(210), floor * 16));
                    Main.netMode = 1;
                    Main.sectionManager = new WorldSections(2, 2);
                    Main.sectionManager.SetSectionLoaded(0, 0);
                    int before = (int)requests.GetValue(null);
                    Decide();
                    Require((int)requests.GetValue(null) == before + 1, "the fixed destination caused a real search");
                    // Synchronize a single result to isolate its missing-cell receipt.
                    NativeQuickItemChecks.Until(() => !(bool)planner.GetProperty("Busy", ReflectionMembers).GetValue(null));
                    frame = Decide();
                    var missing = GetOptional(nav, "AwaitingRouteCell");
                    Require(missing is Point point && point.X >= 200 && GetOptional(nav, "AwaitingCell") == null &&
                        Get(nav, "QueryStatus").ToString() == "AwaitingWorldData",
                        "a missing distant goal survives the reply even when the next physical stride is clear");
                    CheckPathDependency(run.Actor, run.Body, frame, (Point)missing);
                    for (int tick = 0; tick < 60; tick++) Decide();
                    Require((int)requests.GetValue(null) == before + 1, "waiting for a section does not burn the replan allowance");
                    Main.sectionManager.SetSectionLoaded(1, 0);
                    frame = Decide();
                    Require(GetOptional(nav, "AwaitingRouteCell") == null && (int)requests.GetValue(null) == before + 2,
                        "the same destination starts a fresh search immediately after the section loads");
                    CheckPathDependency(run.Actor, run.Body, frame, null);
                    Console.WriteLine($"NAV fixed approach=12 missing={missing} resumed after receipt");
                }
                finally
                {
                    Main.netMode = previousMode;
                    Main.sectionManager = previousSections;
                    Set(behavior, "TaskTravel", previous);
                }
            }
        }

        internal static void LateJumpRoute(object host, object profiles, Player human)
        {
            const int ground = 85, ledge = ground - 4;
            using (var run = new Scenario(host, profiles, human, "route-jump", RoomX(60), ground, () =>
            {
                Fill(2, 118, ground, TileID.Stone);
                for (int y = ledge; y < ground; y++) Fill(70, 83, y, TileID.Stone);
            }))
            {
                object nav = Navigator(run.Actor);
                var planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                var busy = planner.GetProperty("Busy", ReflectionMembers);
                var test = new Harmony("JueMingR.Tests.Navigation.LateCollection");
                human.Bottom = new Vector2(RoomX(76), ledge * 16);
                int takeoff = -1, held = 0, interrupted = 0, landed = -1, plannedHold = 0;
                holdReply = true;
                try
                {
                    test.Patch(AccessTools.Method(nav.GetType(), "PollRoute"),
                        prefix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(AllowCollect)));
                    for (int tick = 0; tick < 240; tick++)
                    {
                        run.StepOwner(takeoff >= 0 && tick <= takeoff + 4 ? new Vector2(2, 0) : Vector2.Zero);
                        if (takeoff < 0 && run.Body.jump > 0 && run.Body.velocity.Y < 0)
                        {
                            takeoff = tick;
                            var program = Get(nav, "program");
                            Console.WriteLine($"NAV launch kind={Get(program, "Kind")} hold={Get(program, "JumpHold")} jump={run.Body.jump}");
                            plannedHold = (int)Get(program, "JumpHold");
                            Require(plannedHold > 1, "the delayed reply is exercised during a planned sustained jump");
                            int job = (int)Get(nav, "routeJobId");
                            Require(job > 0, "jump starts with an outstanding planner request");
                            NativeQuickItemChecks.Until(() => !(bool)busy.GetValue(null));
                            Require(!(bool)planner.GetMethod("Superseded", ReflectionMembers).Invoke(null, new object[] { job }),
                                "the awaiting jump result is still available for its owner");
                            holdReply = false;
                        }
                        // JumpHold includes the takeoff press. The native jump
                        // counter can still be positive on a planned release.
                        else if (takeoff >= 0 && tick - takeoff < plannedHold)
                        {
                            if (run.Body.controlJump) held++;
                            else interrupted++;
                        }
                        if (takeoff >= 0 && landed < 0 && OnFloor(run.Body, ledge)) landed = tick;
                    }
                    Console.WriteLine($"NAV jump reply takeoff={takeoff} held={held} interruptions={interrupted} landed={landed} feet={run.Body.Bottom}");
                    Require(takeoff >= 0 && held > 1 && interrupted == 0 && landed > takeoff &&
                        OnFloor(run.Body, ledge) && Math.Abs(run.Body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing,
                        "a real route reply and small owner motion leave the committed ascent intact until the upper landing");
                }
                finally { holdReply = false; test.UnpatchAll(test.Id); }
            }
        }

        // The first follower can reserve a snapshot before the second in every
        // world step. Both must get service and move under actual contention.
        internal static void TeamPursuit(object context, object host, object profiles, Player human)
        {
            const int floor = 85;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "team-plain",
                new Vector2(RoomX(41), floor * 16), new Vector2(RoomX(86), floor * 16),
                () => PlaceFixtureStrip(25, 141, floor, TileID.Stone)))
            {
                run.JoinPeer("team-jump", new Vector2(RoomX(42), floor * 16));
                run.Peer.armor[3] = new Item(ItemID.FrogLeg);
                AwaitSectionWorld(host);
                var assembly = host.GetType().Assembly;
                var planner = NavigationType(assembly, "CompanionRoutePlanner");
                var selector = NavigationType(assembly, "CompanionStepSelector");
                var cells = planner.GetProperty("CellsThisTick", ReflectionMembers);
                var requests = planner.GetProperty("Requests", ReflectionMembers);
                var steps = selector.GetProperty("StepsThisTick", ReflectionMembers);
                var scores = selector.GetProperty("ScoresThisTick", ReflectionMembers);
                Require(cells != null && requests != null && steps != null && scores != null,
                    "production Debug counters for per-world capture and individual decision work must be present");
                int first = -1, second = -1, peakCells = 0, peakSteps = 0, peakScores = 0;
                int prior = (int)requests.GetValue(null);
                int strideA = -1, strideB = -1;
                int deliveriesA = 0, deliveriesB = 0;
                for (int tick = 0; tick < 420; tick++)
                {
                    int middle = 0, work = 0, evaluations = 0;
                    run.Step(tick < 80 ? 1 : 0, betweenFollowers: () =>
                    {
                        middle = (int)requests.GetValue(null);
                        work = (int)steps.GetValue(null);
                        evaluations = (int)scores.GetValue(null);
                    });
                    int after = (int)requests.GetValue(null);
                    if (middle > prior && first < 0) first = tick;
                    if (after > middle && second < 0) second = tick;
                    int copied = (int)cells.GetValue(null);
                    peakCells = Math.Max(peakCells, copied);
                    Require(after - prior <= 1 && copied <= 96 * 64 && (after > prior) == (copied > 0),
                        "one capture at most across both real updates, including ticks when both request a route");
                    prior = after;
                    peakSteps = Math.Max(peakSteps, Math.Max(work, (int)steps.GetValue(null)));
                    peakScores = Math.Max(peakScores, Math.Max(evaluations, (int)scores.GetValue(null)));
                    if (run.Body.controlRight) deliveriesA++;
                    if (run.Peer.controlRight) deliveriesB++;
                    if (strideA < 0 && run.Body.Bottom.X > RoomX(41) + 24) strideA = tick;
                    if (strideB < 0 && run.Peer.Bottom.X > RoomX(42) + 24) strideB = tick;
                    if (tick == 20) CheckIndividualJump(assembly, run);
                }
                Console.WriteLine($"NAV team requests={first}/{second} strides={strideA}/{strideB} keys={deliveriesA}/{deliveriesB} " +
                    $"peakCells={peakCells} forecast={peakSteps} scores={peakScores} end={run.Body.Bottom}/{run.Peer.Bottom} owner={human.Bottom}");
                Require(first >= 0 && second >= 0 && Math.Abs(second - first) <= 4 && peakCells > 0,
                    "both navigators receive the shared snapshot opportunity without starving a peer");
                Require(peakSteps > 0 && peakSteps <= 1200 && peakScores > 0 && peakScores <= 2440,
                    "ground pursuit keeps individual forecast and scoring work bounded");
                Require(strideA >= 0 && strideA <= 27 && strideB >= 0 && strideB <= 27 &&
                    deliveriesA > 30 && deliveriesB > 30 && run.NativeRelocations == 0,
                    "both native followers consume sustained inputs and make an early stride under contention");
                foreach (var body in new[] { run.Body, run.Peer })
                    Require(!body.dead && OnFloor(body, floor) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) < .1f, "both followers reach the moving owner's final position and settle");
            }
        }

        private static void CheckIndividualJump(Assembly assembly, NativeFollowWorld run)
        {
            var capture = NavigationType(assembly, "CompanionMotionBody").GetMethod("ForNavigator", ReflectionMembers);
            var plain = Get(Get(run.Actor, "Mobility"), "Observed");
            var boosted = Get(Get(run.PeerActor, "Mobility"), "Observed");
            Require(capture != null && (float)Get(plain, "JumpSpeed") < (float)Get(boosted, "JumpSpeed"),
                "real dissimilar equipment must produce distinct observed jump capability");
            // The static fields currently belong to the peer that updated last.
            // Do not change them: the first actor still needs its own forecast.
            var predicted = capture.Invoke(null, new[] { run.Body, plain });
            Require((float)Get(predicted, "JumpSpeed") == (float)Get(plain, "JumpSpeed") &&
                (int)Get(predicted, "JumpHeight") == (int)Get(plain, "JumpHeight") &&
                (float)Get(predicted, "JumpSpeed") != Player.jumpSpeed,
                "the preceding actor's static jump values cannot leak into a different follower's forecast");
        }
    }
}
