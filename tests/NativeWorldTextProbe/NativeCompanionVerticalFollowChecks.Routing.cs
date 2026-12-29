using System;
using System.Runtime.ExceptionServices;
using JueMingR.Testing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void RoutingRegression(object context, object host, object profiles, Player human)
        {
            ExceptionDispatchInfo failure = null;
            void Check(string name, Action run)
            {
                try { run(); }
                catch (BusinessAssertionException error)
                {
                    Console.WriteLine("NAV ROUTING FAILURE " + name + ": " + error);
                    if (failure == null) failure = ExceptionDispatchInfo.Capture(error);
                }
            }
            Check(nameof(NearbyWallReturn), () => NearbyWallReturn(host, profiles, human));
            Check(nameof(RouteGraphContracts), () => RouteGraphContracts(host, profiles, human));
            Check(nameof(AcceptanceFollowsGoalKind), () => AcceptanceFollowsGoalKind(host, profiles, human));
            Check(nameof(RetainRealOpenAcrossPages), () => RetainRealOpenAcrossPages(host, profiles, human));
            Check(nameof(SlicedLongHookProof), () => SlicedLongHookProof(context, host, profiles, human));
            Check(nameof(NativeMovedActionRetires), () => NativeMovedActionRetires(context, host, profiles, human));
            Check(nameof(NativePendingRunway), () => NativePendingRunway(context, host, profiles, human));
            failure?.Throw();
            Console.WriteLine("PASS NAV ROUTING: close return, inverted support, witnessed turn, detour, hook, relocation and runway.");
        }

        private static void NearbyWallReturn(object host, object profiles, Player human)
        {
            const int floor = 80;
            using (var run = new Scenario(host, profiles, human, "close-wall", RoomX(60), floor, () =>
            {
                Fill(43, 87, floor, TileID.Stone);
                Fill(58, 62, floor - 4, TileID.Stone);
                for (int y = floor - 3; y < floor; y++) Fill(58, 58, y, TileID.Stone);
            }, checkBlocked: true))
            {
                var nav = Navigator(run.Actor);
                var observer = Get(run.Actor, "AutoTeleport");
                for (int i = 0; i < 65; i++) run.StepOwner(Vector2.Zero);
                Require((bool)Call(nav, "WithinOwnerFollowBand", run.Body) && (long)Get(observer, "blockedUpdates") == 0,
                    "waiting next to the real owner never spends the blocked timer");
                human.Bottom = new Vector2(RoomX(64), floor * 16);
                for (int y = floor - 3; y < floor; y++) Fill(62, 62, y, TileID.Stone);
                int maximum = 0;
                int admissions = (int)Get(host, "AutoTeleportAdmissions");
                for (int i = 0; i < 235 && (int)Get(host, "AutoTeleportAdmissions") == admissions; i++)
                {
                    run.StepOwner(Vector2.Zero);
                    maximum = Math.Max(maximum, (int)(long)Get(observer, "blockedUpdates"));
                }
                Require(maximum >= 59 && (int)Get(host, "AutoTeleportAdmissions") > admissions,
                    $"a 64px dead end admits a return after real stalled updates, observed={maximum}, feet={run.Body.Bottom}");
            }
        }

        // Exercise the production snapshot and pure search synchronously. No job
        // is injected into an actor. Native steering is covered by the live cases.
        private static object SearchRun(Scenario run, Vector2 feet, Vector2 goal, object trail = null)
        {
            return SearchNative(run.Actor, run.Body, feet, goal, trail);
        }

        internal static int CapturedCells(object actor) =>
            (int)NavigationType(actor.GetType().Assembly, "CompanionRoutePlanner").GetProperty("CellsThisTick", ReflectionMembers).GetValue(null);

        private static object SearchNative(object actor, Player body, Vector2 feet, Vector2 goal, object trail = null)
        {
            var assembly = actor.GetType().Assembly;
            var observed = Get(Get(actor, "Mobility"), "Observed");
            var grid = NavigationType(assembly, "CompanionRouteGrid").GetMethod("Capture", ReflectionMembers)
                .Invoke(null, new object[] { body, observed, feet, goal, Main.GameUpdateCount, false });
            if (trail != null) Call(trail, "CopyEntrances", grid, feet, 0L);
            var result = NavigationType(assembly, "CompanionRoutePlanner").GetMethod("Search", ReflectionMembers)
                .Invoke(null, new[] { grid });
            Require(((byte[])Get(grid, "Cells")).Length <= 96 * 64 &&
                (int)Get(result, "Expanded") <= ((byte[])Get(grid, "Cells")).Length,
                "one bounded capture and at most one expansion per cell, including owner history");
            return result;
        }

        private static void EnsureNavigationWorld(object host)
        {
            // Run() changed the world's dimensions. Wait for the replacement
            // lease, as ordinary navigation does before authorizing a capture.
            var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetProperty("Current", ReflectionMembers);
            NativeQuickItemChecks.Until(() =>
            {
                Call(host, "Update", (ulong)Main.GameUpdateCount);
                return (bool)Get(zones.GetValue(null), "Ready");
            });
        }

        private static void CurrentGraphContracts(object host, object profiles, Player human)
        {
            const int floor = 80, ceiling = 58;
            EnsureNavigationWorld(host);
            using (var run = new Scenario(host, profiles, human, "route-cells", RoomX(60), floor, () =>
            {
                Fill(23, 107, floor, TileID.Stone);
                Fill(23, 107, ceiling, TileID.Stone);
                Fill(23, 107, ceiling + 6, TileID.Platforms);
            }))
            {
                var start = run.Body.Bottom;
                var goal = new Vector2(RoomX(72), floor * 16);
                var trail = Make(NavigationType(host.GetType().Assembly, "CompanionOwnerTrail"));
                // A real same-segment walk with a turn west of the follower.
                uint tick = 1;
                for (int x = 56; x <= 72; x++)
                {
                    human.Bottom = new Vector2(RoomX(x), floor * 16);
                    human.velocity = new Vector2(x == 56 ? -3 : 3, 0);
                    Call(trail, "Observe", human, tick++);
                }
                human.velocity = Vector2.Zero;
                var clear = SearchRun(run, start, goal, trail);
                Require(Get(clear, "Status").ToString() == "Reached" && (long)Get(clear, "EntranceSequence") == 0,
                    $"a known walk takes precedence over an old turn, status={Get(clear, "Status")} entrance={Get(clear, "EntranceSequence")} start={start} goal={goal}");
                for (int y = ceiling + 1; y < floor; y++) Fill(65, 65, y, TileID.Stone);
                var turn = SearchRun(run, start, goal, trail);
                var points = (Vector2[])GetOptional(turn, "FootPoints");
                Require(Get(turn, "Status").ToString() == "Partial" && (long)Get(turn, "EntranceSequence") > 0 &&
                    (Vector2)Get(turn, "RequestGoal") == goal && points != null && points.Length > 1 && points[points.Length - 1].X < start.X - 32,
                    "only a reachable earlier turn can guide a blocked follower, without replacing its real goal");
                Call(trail, "BreakSegment");
                var separated = SearchRun(run, start, goal, trail);
                Require((long)Get(separated, "EntranceSequence") == 0 && Get(separated, "Status").ToString() != "Reached",
                    "a warp invalidates every old entrance, a wall still separates the goal");
                for (int y = ceiling + 1; y < floor; y++) Main.tile[65, y].active(false);
                Require(Get(SearchRun(run, start, goal), "Status").ToString() == "Reached",
                    "reopening the passage is visible in a fresh snapshot");
                run.Body.gravDir = -1f;
                try
                {
                    start.Y = goal.Y = (ceiling + 1) * 16;
                    var reflected = SearchRun(run, start, goal);
                    var worldFeet = (Vector2[])GetOptional(reflected, "FootPoints");
                    Require(Get(reflected, "Status").ToString() == "Reached" && (int)Get(reflected, "StartY") == ceiling &&
                        worldFeet != null && worldFeet.Length > 1 && worldFeet[0].Y == start.Y && worldFeet[worldFeet.Length - 1] == goal,
                        "an inverted route uses the ceiling's lower contact plane and returns world coordinates");
                    for (int x = 23; x <= 107; x++) Main.tile[x, ceiling].active(false);
                    Require(Get(SearchRun(run, start, goal), "Status").ToString() == "NoStart",
                        "a platform on the wrong side cannot support the inverted body");
                    InvertedOpening(run, start, ceiling);
                }
                finally { run.Body.gravDir = 1f; }
            }
        }

        private static void InvertedOpening(Scenario run, Vector2 feet, int ceiling)
        {
            Fill(46, 60, ceiling, TileID.Stone);
            Fill(61, 75, ceiling, TileID.Platforms);
            Fill(58, 76, ceiling - 6, TileID.Stone);
            var result = SearchRun(run, feet, new Vector2(RoomX(65), (ceiling - 5) * 16));
            var assembly = run.Actor.GetType().Assembly;
            var path = NavigationType(assembly, "CompanionRoutePath").GetMethod("From", ReflectionMembers)
                .Invoke(null, new[] { result });
            Require(path != null && ((Array)Get(path, "Moves")).GetValue(0).ToString() == "EdgeDrop",
                $"the inverted path descends through the adjacent platform, status={Get(result, "Status")}");
            var nav = Make(NavigationType(assembly, "CompanionNavigator"));
            Set(nav, "route", path);
            Set(nav, "gravityDirection", -1f);
            Set(nav, "bodyWidth", run.Body.width);
            Call(nav, "CheckNearbyOpening", feet);
            Require(ReferenceEquals(GetOptional(nav, "route"), path), "the live inverted lip preserves the passable platform");
            Fill(61, 61, ceiling, TileID.Stone);
            Call(nav, "CheckNearbyOpening", feet);
            Require(GetOptional(nav, "route") == null, "a live solid closes the same inverted opening");
            Set(nav, "route", path);
            Main.tile[61, ceiling] = null;
            Call(nav, "CheckNearbyOpening", feet);
            Require(GetOptional(nav, "route") == null && (Point)Get(nav, "AwaitingCell") == new Point(61, ceiling),
                "unknown inverted openings require the actual world cell");
            Main.tile[61, ceiling] = new Tile();
        }
    }
}
