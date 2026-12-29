using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // Match the late native replies seen in both edge-drop failures.
        // Delay collection only, never the request, controls or physics.
        // The ordinary versions still run without a barrier.
        internal sealed class LateEdgeReply : IDisposable
        {
            private readonly object nav;
            private readonly Harmony patch;
            internal LateEdgeReply(object actor)
            {
                nav = Navigator(actor);
                patch = new Harmony("JueMingR.Tests.Navigation.EdgeReply");
                patch.Patch(AccessTools.Method(nav.GetType(), "PollRoute"),
                    prefix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(AllowCollect)));
                holdReply = true;
            }

            internal void Before(int tick, int releaseAt = 9)
            {
                if (tick == releaseAt) Release();
            }

            internal void Release()
            {
                Require((int)Get(nav, "routeJobId") > 0 && GetOptional(nav, "route") == null, "first edge reply is pending");
                var busy = NavigationType(nav.GetType().Assembly, "CompanionRoutePlanner").GetProperty("Busy", ReflectionMembers);
                NativeQuickItemChecks.Until(() => !(bool)busy.GetValue(null));
                holdReply = false;
            }

            internal void After(int tick, int releaseAt = 9)
            {
                if (tick == releaseAt) Require(GetOptional(nav, "route") != null, "the real edge direction arrives on update " + releaseAt);
            }

            // Observe the first real response on the game's consuming thread.
            // No search result, movement input or native contact is injected.
            internal void WatchFirstResult()
            {
                collectedReply = null;
                var planner = NavigationType(nav.GetType().Assembly, "CompanionRoutePlanner");
                patch.Patch(AccessTools.Method(planner, "TryTake"),
                    postfix: new HarmonyMethod(typeof(LateEdgeReply), nameof(RecordFirst)));
            }

            private static object collectedReply;
            private static void RecordFirst(bool __result, object __1)
            {
                if (__result && collectedReply == null) collectedReply = __1;
            }
            internal object Collected => collectedReply;

            public void Dispose() { holdReply = false; collectedReply = null; patch.UnpatchAll(patch.Id); }
        }

        // The native StepUp can lift through this staggered corner in one
        // update. Coming back, the ceiling blocks the same narrow geometry
        // before StepDown can release the trailing foot. Measure both.
        private static void CornerSteps(object context, object host, object profiles, Player human)
        {
            var assembly = host.GetType().Assembly;
            var capture = NavigationType(assembly, "CompanionRouteGrid").GetMethod("Capture", ReflectionMembers);
            var search = NavigationType(assembly, "CompanionRoutePlanner").GetMethod("Search", ReflectionMembers);
            bool all = true;
            foreach (int gap in new[] { 1, 2 })
            foreach (int direction in new[] { 1, -1 })
            {
                var a = new Vector2(RoomX(54), 80 * 16);
                var b = new Vector2(RoomX(67), 79 * 16);
                Vector2 start = direction > 0 ? a : b, target = direction > 0 ? b : a;
                using (var run = new NativeFollowWorld(context, host, profiles, human, $"crn{gap}_{direction}", start, start, () =>
                {
                    Fill(20, 110, 80, TileID.Stone);
                    Fill(61, 110, 79, TileID.Stone);
                    Fill(20, 60 - gap, 76, TileID.Stone);
                }))
                {
                    run.Step();
                    var grid = capture.Invoke(null, new object[] { human, Get(Get(run.Actor, "Mobility"), "Observed"), start,
                        target, (uint)Main.GameUpdateCount, true });
                    var result = search.Invoke(null, new[] { grid });
                    var state = Make(NavigationType(assembly, "CompanionMotionState"));
                    Set(state, "Position", human.position);
                    Set(state, "Velocity", human.velocity);
                    Set(state, "ReleaseJump", human.releaseJump);
                    Set(state, "StairFall", human.stairFall);
                    Set(state, "Jump", human.jump);
                    var predict = NavigationType(assembly, "CompanionMotionForecast").GetMethod("Step", ReflectionMembers);
                    var body = NavigationType(assembly, "CompanionMotionBody").GetMethod("Capture", ReflectionMembers).Invoke(null, new object[] { human });
                    var controls = Make(NavigationType(assembly, "CompanionMotionInput"), direction < 0, direction > 0, false, false, false);
                    var args = new object[] { body, controls, state, false, false };
                    float distance = 0;
                    for (int tick = 0; tick < 90; tick++)
                    {
                        Require((bool)predict.Invoke(null, args), "the ordinary step uses the production sweep");
                        run.Step(direction);
                        distance = Math.Max(distance, Vector2.Distance(human.position, (Vector2)Get(args[2], "Position")));
                    }
                    var end = (Vector2)Get(args[2], "Position") + new Vector2(10, 42);
                    Console.WriteLine($"PASSAGE STEP gap={gap} dir={direction} status={Get(result, "Status")} human={human.Bottom} prediction={end} error={distance}");
                    bool reached = (human.Bottom.X - target.X) * direction > 0 && Math.Abs(human.Bottom.Y - target.Y) < .1f;
                    all &= reached == (direction > 0 || gap == 2) && distance <= .0001f &&
                        (Get(result, "Status").ToString() == "Reached") == reached && run.NativeRelocations == 0;
                }
            }
            Require(all, "search, continuous forecast and the real player agree on both directions of each step");
        }

        // Geometry checks invoke the search on a private snapshot. The
        // real follower scenarios below use asynchronous planning as usual.
        private static void PassageWidth(object context, object host, object profiles, Player human, bool platform)
        {
            const int floor = 60, target = 69, gap = 56;
            using (var run = new NativeFollowWorld(context, host, profiles, human, platform ? "width-plat" : "width-hole",
                new Vector2(RoomX(68), floor * 16), new Vector2(RoomX(72), target * 16), () =>
                {
                    Fill(15, 141, floor, TileID.Stone);
                    Fill(15, 141, target, TileID.Stone);
                    Fill(42, 93, floor - 4, TileID.Stone);
                    for (int y = floor - 3; y < floor; y++)
                    {
                        Fill(42, 42, y, TileID.Stone);
                        Fill(93, 93, y, TileID.Stone);
                    }
                }))
            {
                var body = run.Body;
                Require(body.width == 20 && body.height == 42, "ordinary passage geometry uses a full-size body");
                var mobility = Get(run.Actor, "Mobility");
                Call(mobility, "ObserveBody", body, false);
                var assembly = host.GetType().Assembly;
                var capture = NavigationType(assembly, "CompanionRouteGrid").GetMethod("Capture", ReflectionMembers);
                var search = NavigationType(assembly, "CompanionRoutePlanner").GetMethod("Search", ReflectionMembers);
                // A smaller hitbox may use a single tile. This is a control on
                // measured dimensions only, not a test of mounting or equipping.
                var small = new Player { width = 14, height = 14, Bottom = body.Bottom };
                bool correct = true;
                for (int size = 1; size <= 2; size++)
                {
                    if (platform) Fill(gap, gap + size - 1, floor, TileID.Platforms);
                    else Main.tile[gap + size - 1, floor].active(false);
                    if (!platform && size == 1)
                    {
                        // At this centre both feet still overlap real stone.
                        // An origin based only on the centre column would
                        // begin the route nine rows below the actual player.
                        var center = new Vector2(RoomX(gap), floor * 16);
                        var ledge = capture.Invoke(null, new object[] { body, Get(mobility, "Observed"),
                            center, human.Bottom, (uint)Main.GameUpdateCount, true });
                        var start = search.Invoke(null, new[] { ledge });
                        Console.WriteLine($"PASSAGE LIP y={Get(start, "StartY")} status={Get(start, "Status")}");
                        correct &= (int)Get(start, "StartY") == floor && Get(start, "Status").ToString() == "Exhausted";
                    }
                    foreach (var sample in new[] { body, small })
                    {
                        object grid = capture.Invoke(null, new object[] { sample, Get(mobility, "Observed"),
                            body.Bottom, human.Bottom, (uint)Main.GameUpdateCount, true });
                        var result = search.Invoke(null, new[] { grid });
                        string status = Get(result, "Status").ToString();
                        int expanded = (int)Get(result, "Expanded");
                        var moves = (Array)Get(result, "Moves");
                        bool drop = false;
                        foreach (var move in moves)
                            if (move.ToString() == (platform ? "PlatformDrop" : "EdgeDrop")) drop = true;
                        Console.WriteLine($"PASSAGE GRID platform={platform} tiles={size} width={sample.width} status={status} drop={drop} expanded={expanded}");
                        correct &= sample.width <= size * 16 ? status == "Reached" && drop : status == "Exhausted" && !drop;
                        Require(expanded > 0 && expanded <= 6144, "the bounded search actually expands the approach");
                    }
                }
                if (!platform)
                {
                    // The same two-tile shaft, now behind a horizontal duct
                    // with just one tile of headroom under the flat ceiling.
                    Fill(61, 64, floor - 3, TileID.Stone);
                    Fill(61, 64, floor - 2, TileID.Stone);
                    foreach (var sample in new[] { body, small })
                    {
                        var duct = capture.Invoke(null, new object[] { sample, Get(mobility, "Observed"),
                            body.Bottom, human.Bottom, (uint)Main.GameUpdateCount, true });
                        var status = Get(search.Invoke(null, new[] { duct }), "Status").ToString();
                        Console.WriteLine($"PASSAGE DUCT height={sample.height} status={status}");
                        correct &= status == (sample.height <= 16 ? "Reached" : "Exhausted");
                    }
                }
                Require(correct, "only bodies fitting the opening can descend into the enclosed lower room");
            }
        }

        // Leave two consecutive rooms before taking a four-tile step up.
        // A locked first door removes the only exit while preserving the
        // same clearance, floor and destination. No alternate roof access.
        private static void ExitAndClimb(object context, object host, object profiles, Player human, bool locked)
        {
            const int floor = 72, high = floor - 4, first = 62, second = 71;
            using (var run = new NativeFollowWorld(context, host, profiles, human, locked ? "locked" : "two-doors",
                new Vector2(RoomX(49), floor * 16), new Vector2(RoomX(90), high * 16), () =>
                {
                    Fill(31, 118, floor, TileID.Stone);
                    Fill(31, 76, high, TileID.Stone);
                    for (int y = high; y < floor; y++)
                    {
                        Fill(31, 31, y, TileID.Stone);
                        Fill(82, 118, y, TileID.Stone);
                    }
                    foreach (int x in new[] { first, second })
                    {
                        int style = locked && x == first ? 11 : 0;
                        Require(TileObject.CanPlace(x, floor - 3, TileID.ClosedDoor, style, 1, out var choice) &&
                            TileObject.Place(choice), "a native door separates the rooms");
                        WorldGen.SquareTileFrame(x, floor - 2);
                    }
                    Require(WorldGen.IsLockedDoor(first, floor - 2) == locked, "vanilla confirms the lock condition");
                }))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                var mobility = Get(run.Actor, "Mobility");
                int opens = 0, closes = 0, walked = -1, jump = -1, stable = 0;
                bool planned = false, rejected = false;
                var prior = new bool[2];
                for (int tick = 0; tick < (locked ? 200 : 550); tick++)
                {
                    run.Step();
                    planned |= GetOptional(nav, "route") != null;
                    rejected |= Get(nav, "QueryStatus").ToString() == "NoRouteInKnownGraph";
                    if (body.controlRight && body.velocity.X > 0 && walked < 0) walked = tick;
                    if (locked) Require(body.Right.X <= first * 16 && Get(mobility, "Action").ToString() != "Door" &&
                        !(bool)Get(mobility, "DoorNeedsClose"), "the follower cannot use or claim the locked door");
                    for (int i = 0; i < prior.Length; i++)
                    {
                        int x = i == 0 ? first : second;
                        bool opened = Main.tile[x, floor - 2].type == TileID.OpenDoor;
                        if (opened == prior[i]) continue;
                        if (opened)
                        {
                            Require(!locked && opens == i && (bool)Get(mobility, "DoorNeedsClose") &&
                                Get(mobility, "Result").ToString() == "Completed", "each door opens in order on a confirmed action");
                            opens++;
                        }
                        else
                        {
                            Require(closes == i && body.Left.X >= (x + 1) * 16, "the entire body clears each restored doorway");
                            closes++;
                        }
                        prior[i] = opened;
                    }
                    if (jump < 0 && body.Left.X >= (second + 1) * 16 && body.controlJump && body.velocity.Y < 0) jump = tick;
                    stable = OnFloor(body, high) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) < .25f ? stable + 1 : 0;
                    if (stable >= 20) break;
                }
                Console.WriteLine($"PASSAGE EXIT locked={locked} plan={planned} rejected={rejected} walk={walked} opens={opens} closes={closes} " +
                    $"jump={jump} stable={stable} body={body.Bottom} owner={human.Bottom}");
                Require(run.NativeRelocations == 0 && !body.dead && !(bool)Get(mobility, "DoorNeedsClose") &&
                    (locked ? rejected && !planned && opens == 0 && WorldGen.IsLockedDoor(first, floor - 2) :
                        planned && walked >= 0 && opens == 2 && closes == 2 && jump > walked && stable >= 20),
                    "take the two real doors then climb, or reject the locked passage");
            }
        }

        // At this separation both bodies are already in the same near band.
        // The door behind us is still the only way around the partition.
        private static void NearPartitionDoor(object context, object host, object profiles, Player human)
        {
            const int upper = 65, lower = 70, door = 66;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "near-detour",
                new Vector2(RoomX(68), upper * 16), new Vector2(RoomX(72), upper * 16), () =>
                {
                    Fill(61, 69, upper, TileID.Stone);
                    Fill(71, 90, upper, TileID.Platforms);
                    Fill(30, 110, lower, TileID.Stone);
                    Fill(65, 69, upper - 4, TileID.Stone);
                    for (int row = upper - 20; row <= upper; row++) Fill(70, 70, row, TileID.Stone);
                    Require(TileObject.CanPlace(door, upper - 3, TileID.ClosedDoor, 0, 1, out var choice) &&
                        TileObject.Place(choice), "a door at the near partition's back exit");
                    WorldGen.SquareTileFrame(door, upper - 2);
                }))
            {
                var body = run.Body;
                int opened = -1, left = -1, below = -1, stable = 0;
                var nav = Navigator(run.Actor);
                bool directed = false;
                for (int tick = 0; tick < 900 && stable < 20; tick++)
                {
                    run.Step();
                    directed |= GetOptional(nav, "route") != null;
                    if (opened < 0 && Main.tile[door, upper - 2].type == TileID.OpenDoor) opened = tick;
                    if (left < 0 && body.Right.X <= door * 16) left = tick;
                    if (below < 0 && body.Bottom.Y >= lower * 16 - 2 && body.Bottom.X > 71 * 16) below = tick;
                    stable = OnFloor(body, upper) && body.Left.X >= 71 * 16 && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) < .25f ? stable + 1 : 0;
                }
                Console.WriteLine($"PASSAGE NEAR directed={directed} opened={opened} left={left} below={below} stable={stable} body={body.Bottom} owner={human.Bottom}");
                Require(directed && opened >= 0 && left > opened && below > left && stable >= 20 &&
                    Main.tile[door, upper - 2].type == TileID.ClosedDoor && run.NativeRelocations == 0,
                    "the follower leaves through the door behind it and returns to the same level across a nearby wall");
            }
        }

        // The owner's X is to the right. The only physical route first leads
        // left through a doorway, not down the one-tile rope hole in the roof.
        private static void LowerRoom(object context, object host, object profiles, Player human, bool platform, bool open,
            bool narrow = false, bool late = false, int releaseAt = 9)
        {
            const int floor = 60, lower = 69, roof = 55, door = 63, gap = 55;
            string name = late ? (narrow ? "lower-turn" : "lower-late") : narrow ? "lower-change" : open ? "lower-open" : platform ? "lower-plat" : "lower-hole";
            using (var run = new NativeFollowWorld(context, host, profiles, human, name,
                new Vector2(RoomX(80), floor * 16), new Vector2(RoomX(86), lower * 16), () =>
                {
                    Fill(15, gap - 1, floor, TileID.Stone);
                    Fill(gap + 2, 141, floor, TileID.Stone);
                    if (platform) Fill(gap, gap + 1, floor, TileID.Platforms);
                    Fill(15, 141, lower, TileID.Stone);
                    Fill(49, gap, roof, TileID.Stone);
                    Fill(gap + 1, gap + 1, roof, TileID.Rope);
                    Fill(gap + 2, door, roof, TileID.Stone);
                    foreach (int x in new[] { 49, door })
                    {
                        Fill(x, x, floor - 4, TileID.Stone);
                        Require(TileObject.CanPlace(x, floor - 3, TileID.ClosedDoor, 0, 1, out var choice) &&
                            TileObject.Place(choice), "the upper room uses native closed doors");
                        WorldGen.SquareTileFrame(x, floor - 2);
                    }
                    if (open) Require(WorldGen.OpenDoor(door, floor - 2, -1), "start with an open door");
                }))
            using (var reply = late ? new LateEdgeReply(run.Actor) : null)
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                var mobility = Get(run.Actor, "Mobility");
                int opened = -1, crossed = -1, closed = -1, dropped = -1, landed = -1, stable = 0;
                bool planned = false, prior = open, shown = false, down = false;
                bool jumped = false, overshot = false;
                var planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                var cells = planner.GetProperty("CellsThisTick", ReflectionMembers);
                int first = -1, approach = -1, peak = 0, captures = 0, wrong = 0;
                int changed = -1, retired = -1, nearDecision = -1, rises = 0;
                float dropX = 0;
                float nearest = float.MaxValue;
                float firstX = 0, extraRight = 0;
                object seen = null;
                for (int tick = 0; tick < 660; tick++)
                {
                    var previous = body.Bottom;
                    // Use the actual planned centre. The body can discard
                    // and turn away before reaching the middle of the gap.
                    if (changed >= 0 && nearDecision < 0 && Math.Abs(previous.X - dropX) <= 48 &&
                        OnFloor(body, floor) && !(bool)Get(nav, "ActionCommitted")) nearDecision = tick;
                    reply?.Before(tick, releaseAt);
                    run.Step();
                    reply?.After(tick, releaseAt);
                    int copied = (int)cells.GetValue(null);
                    peak = Math.Max(peak, copied);
                    if (copied > 0) captures++;
                    bool unlocked = Main.tile[door, floor - 2].type == TileID.OpenDoor;
                    Require(body.width == 20 && body.height == 42 && !body.dead &&
                        Vector2.Distance(previous, body.Bottom) < 20, "the original body makes every move at ordinary size");
                    Require(Main.tile[49, floor - 2].type == TileID.ClosedDoor, "the unused far door stays closed");
                    if (open) Require(unlocked && !(bool)Get(mobility, "DoorNeedsClose"), "an already open door stays unclaimed and open");
                    if (!prior && unlocked)
                    {
                        Require(opened < 0 && (bool)Get(mobility, "DoorNeedsClose") && Get(mobility, "Action").ToString() == "Door" &&
                            Get(mobility, "Result").ToString() == "Completed", "the actor opens the door exactly once");
                        opened = tick;
                    }
                    if (body.Right.X <= door * 16 && OnFloor(body, floor) && crossed < 0) crossed = tick;
                    if (prior && !unlocked)
                    {
                        Require(crossed >= 0 && body.Right.X <= door * 16 && !(bool)Get(mobility, "DoorNeedsClose"),
                            "the follower clears the door before restoring it");
                        closed = tick;
                    }
                    prior = unlocked;
                    object route = GetOptional(nav, "route");
                    if (narrow && crossed >= 0 && changed < 0 && route != null && shown)
                    {
                        // Invalidate a route that was actually received and
                        // displayed. Only the right half becomes solid.
                        Fill(gap + 1, gap + 1, floor, TileID.Stone);
                        changed = tick;
                    }
                    if (changed >= 0)
                    {
                        nearest = Math.Min(nearest, Math.Abs(body.Bottom.X - dropX));
                        if (retired < 0 && route == null) retired = tick;
                        if (retired >= 0)
                            Require(route == null && (!(bool)Call(host, "TryPreparePathLine", run.Actor) ||
                                (int)Get(Get(host, "pathView"), "RouteStart") < 0),
                                "no stale direction through the sealed opening can reappear");
                    }
                    if (route != null && route != seen)
                    {
                        seen = route;
                        var points = (Vector2[])Get(route, "Points");
                        var moves = (Array)Get(route, "Moves");
                        for (int i = 0; i < moves.Length; i++)
                        {
                            Require(points[i].Y >= floor * 16, $"a full-size route never climbs to the false rope entrance: {name} t={tick} body={body.Bottom} {RouteTrace(nav)}");
                            if (points[i].Y != floor * 16 || points[i + 1].Y != lower * 16) continue;
                            float x = points[i + 1].X;
                            dropX = x;
                            Require(x - body.width / 2 >= gap * 16 && x + body.width / 2 <= (gap + 2) * 16 &&
                                moves.GetValue(i).ToString() == (platform ? "PlatformDrop" : "EdgeDrop"),
                                $"the planned descent fits the two-tile opening at x={x}");
                            if (points[0].X > (door + 1) * 16 && points[points.Length - 1].X > points[0].X) planned = true;
                        }
                    }
                    if (planned && crossed < 0)
                    {
                        if (first < 0) { first = tick; firstX = body.Bottom.X; }
                        // A late response may meet a body still coasting to
                        // the right. Distinguish inertia from driving it there.
                        if (route != null && OnFloor(body, floor) && body.controlRight && body.velocity.X > 0) wrong++;
                        extraRight = Math.Max(extraRight, body.Bottom.X - firstX);
                        if (approach < 0 && body.controlLeft && body.velocity.X < 0) approach = tick;
                        if (!shown && route != null && (bool)Call(host, "TryPreparePathLine", run.Actor))
                        {
                            // Verify a real segment of the displayed long path,
                            // in foot coordinates, before the doorway is crossed.
                            var view = Get(host, "pathView");
                            int start = (int)Get(view, "RouteStart"), count = (int)Get(view, "Count");
                            var trail = (Vector2[])Get(view, "Points");
                            var feet = body.Bottom - trail[0];
                            for (int i = start; i >= 0 && i + 1 < count; i++)
                            {
                                Vector2 a = trail[i] + feet, b = trail[i + 1] + feet;
                                if (a.Y != floor * 16 || b.Y != lower * 16) continue;
                                Require(a.X == b.X && b.X >= gap * 16 + body.width / 2 && b.X <= (gap + 2) * 16 - body.width / 2,
                                    "the displayed path clears both solid edges at full width");
                                var wider = (Player)typeof(object).GetMethod("MemberwiseClone", ReflectionMembers).Invoke(body, null);
                                var scratch = Make(NavigationType(host.GetType().Assembly, "CompanionPathView"));
                                Require((bool)Call(nav, "CopyPathView", wider, scratch) && (int)Get(scratch, "RouteStart") >= 0,
                                    "the copy shows the same valid route before the width changes");
                                wider.width = 34;
                                wider.Bottom = body.Bottom;
                                Require(!(bool)Call(nav, "CopyPathView", wider, scratch) && (int)Get(scratch, "Count") == 0,
                                    "a wider hitbox cannot display the previous body's route through the narrow gap");
                                shown = true;
                            }
                        }
                    }
                    if (crossed >= 0 && dropped < 0)
                    {
                        // No obstacle separates the door from this platform.
                        // Catch driving across the opening to the other bank
                        // and jumping back, even if a later attempt succeeds.
                        down |= body.controlDown;
                        jumped |= body.controlJump;
                        if (previous.Y >= floor * 16 - .01f && body.Bottom.Y < floor * 16 - 1) rises++;
                        overshot |= body.Left.X < gap * 16 - 1 && body.Bottom.Y <= floor * 16;
                    }
                    if (dropped < 0 && body.Bottom.Y > floor * 16 + 1)
                    {
                        Require(crossed >= 0 && body.Left.X >= gap * 16 - 1 && body.Right.X <= (gap + 2) * 16 + 1,
                            "the native body descends between the two solid edges after entering");
                        dropped = tick;
                    }
                    if (landed < 0 && OnFloor(body, lower)) landed = tick;
                    stable = OnFloor(body, lower) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) < .25f ? stable + 1 : 0;
                    if (stable >= 20 || retired >= 0 && tick - retired >= 120) break;
                }
                Console.WriteLine($"PASSAGE LOWER platform={platform} open={open} planned={planned} shown={shown} first={first}/{firstX} " +
                    $"approach={approach} extraRight={extraRight} wrongKeys={wrong} opened={opened} crossed={crossed} closed={closed} " +
                    $"down={down} jumped={jumped} rises={rises} overshot={overshot} dropped={dropped} landed={landed} stable={stable} " +
                    (narrow ? $"changed={changed} retired={retired} decision={nearDecision} nearest={nearest} " : "") +
                    $"captures={captures}/{peak} body={body.Bottom} owner={human.Bottom}");
                Require(planned && shown && first >= 0 && wrong == 0 && approach >= first && crossed > approach &&
                    captures > 0 && peak <= 6144 && (open || opened >= 0 && crossed > opened && closed >= crossed) &&
                    run.NativeRelocations == 0 && GetOptional(nav, "route") == null && !(bool)Get(mobility, "DoorNeedsClose"),
                    "the real follower enters from the correct side and retires the passage");
                if (narrow)
                    Require(changed >= crossed && retired > changed && nearest <= 3 * 16 && dropped < 0 && landed < 0 &&
                        nearDecision >= 0 && retired <= nearDecision,
                        "a narrowed entrance must lose its route by the next grounded decision at the lip");
                else
                    Require((platform ? down && !jumped && !overshot : rises <= 1) && dropped > crossed && landed > dropped && stable >= 20,
                        "descend through the opening, follow back and settle on the lower floor");
            }
        }
    }
}
