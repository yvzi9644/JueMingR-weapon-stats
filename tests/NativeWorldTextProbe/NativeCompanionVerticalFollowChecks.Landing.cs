using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // The proposed lower landing must be evaluated against the SAME
        // room and budget as the pending walk. A gap is not proof of a path,
        // but it invalidates the claim that a solid wall closes the room.
        private static void PartitionLandings(object host, object profiles, Player human)
        {
            var selector = NavigationType(host.GetType().Assembly, "CompanionStepSelector");
            var disconnected = selector.GetMethod("DisconnectedLanding", ReflectionMembers);
            int limit = (int)selector.GetField("LandingReadLimit", ReflectionMembers).GetRawConstantValue();
            using (var run = new Scenario(host, profiles, human, "room-drop", RoomX(60), RoomUpper, BuildMovingRoom))
            {
                Player body = run.Body;
                var start = new Vector2(RoomX(60), RoomUpper * 16);
                var end = body.position + new Vector2(0, (RoomLower - RoomUpper) * 16);
                var across = new Vector2(RoomX(66), RoomLower * 16);
                var below = new Vector2(RoomX(61), (RoomLower + 10) * 16);
                void Check(string scene, Vector2 goal, bool expected, int used = 0)
                {
                    var choices = Activator.CreateInstance(selector, true);
                    Set(choices, "landingReads", used);
                    bool denied = (bool)disconnected.Invoke(choices, new object[] { body, start, goal, end, 14f });
                    int reads = (int)Get(choices, "LandingReads");
                    Console.WriteLine($"LANDING partition={scene} denied={denied} reads={reads}/{limit}");
                    Require(denied == expected && (scene == "direct" ? reads == 0 : reads > 0) && reads <= limit && limit <= 160 &&
                        (used < limit || reads == used), "only established barriers can reject a lower landing " + scene);
                }

                Check("wall", across, true);
                Check("direct", new Vector2(RoomX(61), RoomLower * 16), false);
                Check("limit", across, false, limit);
                Check("side-open", below, false);
                const int row = RoomLower - 3;
                Tile stone = Main.tile[RoomPartition, row];
                try
                {
                    Main.tile[RoomPartition, row] = new Tile();
                    Check("opening", across, false);
                    Main.tile[RoomPartition, row] = null;
                    Check("unknown", across, false);
                    Main.tile[RoomPartition, row] = new Tile();
                    BroomDoorTile(RoomPartition, row, TileID.ClosedDoor, 0);
                    Check("door", across, false);
                }
                finally { Main.tile[RoomPartition, row] = stone; }
                for (int y = RoomUpper + 1; y < RoomLower; ++y) PlaceFixtureTile(57, y, TileID.Stone);
                Check("basin", below, true);
                Main.tile[62, RoomLower] = new Tile();
                Check("floor-open", below, false);
            }
        }

        // Forecast controls on a real joined actor. Physical delivery and
        // hand receipts are covered by EscapeMemory and construction runs.
        private static void DepartureChoices(object host, object profiles, Player human)
        {
            var assembly = host.GetType().Assembly;
            var nav = Make(NavigationType(assembly, "CompanionNavigator"));
            var request = host.GetType().GetNestedType("TaskTravel", ReflectionMembers);
            var control = Guid.NewGuid();
            var workSite = new Vector2(1104f, 1584f);
            object Trip()
            {
                var trip = Make(request);
                Set(trip, "Control", control);
                Set(trip, "Feet", workSite);
                return trip;
            }
            bool Receipt(object trip, out object progress)
            {
                object[] args = { trip, null };
                bool read = (bool)nav.GetType().GetMethod("ReadWorkTravel", ReflectionMembers).Invoke(nav, args);
                progress = args[1];
                return read;
            }
            var current = Trip();
            Set(nav, "lastGoal", workSite);
            Set(nav, "hasGoal", true);
            Set(nav, "workTravel", current);
            Set(nav, "workControl", control);
            Set(nav, "progressSequence", 37L);
            Set(nav, "workStart", 37L);
            Require(!Receipt(current, out _), "an offer alone cannot manufacture a delivery");
            Set(nav, "workObserved", (uint?)Main.GameUpdateCount);
            Require(!Receipt(Trip(), out _) && Receipt(current, out var first) && (long)Get(first, "ProgressSequence") == 0,
                "a replacement at identical feet cannot spend the previous request's credit");
            Call(nav, "RecordTravelProgress", workSite, true);
            Call(nav, "RecordTravelProgress", workSite, false);
            Require(Receipt(current, out var next) && (long)Get(next, "ProgressSequence") == 1,
                "only a delivered advance can renew this request");
            Set(current, "Control", Guid.NewGuid());
            Require(!Receipt(current, out _), "a replaced hand owner invalidates the receipt");
            var selector = NavigationType(assembly, "CompanionStepSelector");
            var choose = selector.GetMethod("Choose", ReflectionMembers);
            var route = NavigationType(assembly, "CompanionRoutePath");
            var move = NavigationType(assembly, "CompanionRouteMove");
            object Path(Vector2[] points, params string[] actions)
            {
                var moves = Array.CreateInstance(move, actions.Length);
                for (int i = 0; i < actions.Length; ++i) moves.SetValue(Enum.Parse(move, actions[i]), i);
                return route.GetMethod("Create", ReflectionMembers).Invoke(null,
                    new object[] { new Point[points.Length], points, moves, points[points.Length-1], false });
            }
            // Replay actual landing pairs against successive local projections.
            // The caller reports a decrease on each new arc. Returning to an
            // already paid support must not repeatedly renew the same trip.
            var repeated = Make(nav.GetType());
            var origin = new Vector2(60.975f, 77f) * 16;
            var outside = new Vector2(61.5875f, 77f) * 16;
            var deck = new Vector2(58.5f, 73f) * 16;
            Set(repeated, "workTravel", Trip());
            Set(repeated, "progressFeet", origin);
            Set(repeated, "hasProgressFeet", true);
            for (int lap = 0; lap < 4; lap++)
            {
                Set(repeated, "route", Path(new[] { origin, outside, deck }, "Walk", "Jump"));
                Call(repeated, "RecordTravelProgress", outside, true);
                Call(repeated, "DiscardRoute");
                Call(repeated, "RecordTravelProgress", origin + Vector2.UnitX, true);
            }
            Require((long)Get(repeated, "progressSequence") == 1L,
                "an actual step away may open a jump, its reissues and return walks do not renew it");
            bool Spent(Vector2 from, Vector2 to, bool partial)
            {
                var prefix = Path(new[] { from, to }, "Walk");
                Set(prefix, "Partial", partial);
                return (bool)repeated.GetType().GetMethod("SpentPrefix", ReflectionMembers)
                    .Invoke(repeated, new object[] { prefix, from, deck });
            }
            Require(Spent(origin, outside, true) && !Spent(origin, outside, false) &&
                !Spent(outside + Vector2.UnitX * 16f, origin, true) && !Spent(outside, outside + Vector2.UnitX * 16f, true),
                "only a spent partial frontier without a closer exit can be dropped");
            Call(repeated, "RecordTravelProgress", outside + Vector2.UnitX * 16f, true);
            Call(repeated, "RecordTravelProgress", deck, true);
            Require((long)Get(repeated, "progressSequence") == 3L,
                "a continued detour away from the destination and its upper landing are new progress");
            Call(repeated, "ResetPosition");
            Require(!Spent(origin, outside, true), "a new travel intent does not inherit previously visited supports");
            const int floor = 102;
            using (var run = new Scenario(host, profiles, human, "launch-sites", 1072, floor,
                () => Fill(32, 127, floor, TileID.Stone)))
            {
                var body = run.Body;
                var mobility = Get(Get(run.Actor, "Mobility"), "Observed");
                int tested = 0, peak = 0;
                object Pick(string kind, Vector2 goal, object path, bool pending = false)
                {
                    var accept = Make(NavigationType(assembly, "NavigationAcceptance"),
                        Enum.Parse(NavigationType(assembly, "NavigationGoalKind"), kind), 8f, 10f);
                    var choices = Make(selector);
                    var args = new object[] { body, mobility, body.Bottom, goal, path, true, accept, false, false, null, 0, pending, default(Rectangle), default(Rectangle) };
                    selector.GetMethod("BeginTick", ReflectionMembers)?.Invoke(null, null);
                    choose.Invoke(choices, args);
                    int steps = (int?)selector.GetProperty("StepsThisTick", ReflectionMembers)?.GetValue(null) ?? 0;
                    int scores = (int?)selector.GetProperty("ScoresThisTick", ReflectionMembers)?.GetValue(null) ?? 0;
                    peak = Math.Max(steps, peak);
                    Require(steps <= 1440 && scores <= 2440 && (int)Get(choices, "LandingReads") <= 160,
                        "motion decisions retain their shared forecast and landing budgets");
                    tested++;
                    return args[9];
                }
                foreach (int side in new[] { -1, 1 })
                {
                    int wall = side > 0 ? 68 : 65;
                    body.Bottom = new Vector2(side > 0 ? wall * 16 - 10 : (wall + 1) * 16 + 10, floor * 16);
                    body.velocity = Vector2.Zero;
                    var start = body.Bottom;
                    var goal = start + new Vector2(side * 96, -64);
                    var lift = Path(new[] { start, goal }, "Jump");
                    for (int y = floor - 4; y < floor; y++) Fill(wall, wall, y, TileID.Stone);
                    Fill(48, 84, floor - 4, TileID.Stone);
                    Require(body.Top.Y - (floor - 3) * 16 == 6, "six pixels of native clearance");
                    foreach (string kind in new[] { "Follow", "FixedStand", "FishingStand" })
                        for (int i = 0; i < 3; i++)
                        {
                            object choice = Pick(kind, goal, i == 2 ? lift : null, i == 1);
                            Require((int)Get(choice, "JumpHold") == 0, "a low eave cannot reward a bump " + kind + "/" + i);
                        }
                    for (int x = 48; x <= 84; x++) Main.tile[x, floor - 4] = new Tile();
                    Fill(wall, wall, floor - 4, TileID.Stone);
                    object clear = Pick("FixedStand", goal, lift);
                    Require((int)Get(clear, "JumpHold") > 0, "a real wall crossing stays eligible");
                    for (int y = floor - 4; y < floor; y++) Main.tile[wall, y] = new Tile();
                    body.velocity = new Vector2(side * 1.93f, 0);
                    object coast = Pick("FixedStand", start + new Vector2(7.3f * side, 0), null);
                    Require(Get(coast, "Kind").ToString() == "Walk" && (int)Get(coast, "Hold") == 0 &&
                        (bool)Get(coast, "Landed"), "neutral braking can settle without a one-frame reversal");
                    body.velocity = Vector2.Zero;
                    Fill(66, 67, floor - 2, TileID.Cobweb);
                    object sticky = Pick("FixedStand", start + new Vector2(side * 96, 0), null);
                    Require(Get(sticky, "Kind").ToString() == "Walk" && (bool)Get(sticky, "SlowContact") &&
                        (int)Get(sticky, "Direction") == side && Main.tile[66, floor - 2].active(),
                        "a web permits slow walking without assuming a local player's random web break");
                    Main.tile[66, floor - 2] = new Tile();
                    Main.tile[67, floor - 2] = new Tile();
                    var entry = start + new Vector2(side * 96, 0);
                    var end = entry + new Vector2(side * 96, 0);
                    var open = Path(new[] { start, entry, end }, "Walk", "Jump");
                    var rising = Path(new[] { start, entry, end - new Vector2(0, 48) }, "Walk", "Jump");
                    var turn = Path(new[] { start, entry, start }, "Walk", "Walk");
                    var gate = route.GetMethod("DashBoundary", ReflectionMembers);
                    var axis = new object[] { side };
                    Require(gate.Invoke(open, axis) == null && (float)gate.Invoke(rising, axis) == entry.X &&
                        (float)gate.Invoke(turn, axis) == entry.X && (int)Get(rising, "Cursor") == 0,
                        "dash braking uses the next rise or turn and never advances the route");
                }
                CheckLandingEdges(assembly, body, selector, floor);
                // Replay the floor beside a vertical platform stack. A
                // neutral Down would lose one level; a short jump would
                // close the loop at exactly the same horizontal position.
                for (int column = 62; column <= 67; column += 5)
                    for (int y = floor - 6; y < floor; y++)
                        PlaceFixtureTile(column, y, TileID.Platforms);
                body.Bottom = new Vector2(66.46953f, floor - 2) * 16f;
                body.velocity = Vector2.Zero;
                var beside = new Vector2(62.5f, floor - 2) * 16f;
                var flat = Path(new[] { new Vector2(67.5f, floor - 2) * 16f, beside }, "Walk");
                foreach (var path in new[] { null, flat })
                    Require(Get(Pick("FixedStand", beside, path, path == null), "Kind").ToString() != "Drop",
                        "losing a platform to jump back cannot supply horizontal approach");
                var below = body.Bottom + Vector2.UnitY * 32;
                var downward = Path(new[] { body.Bottom, below }, "PlatformDrop");
                Require(Get(Pick("FixedStand", below, downward), "Kind").ToString() == "Drop",
                    "the same neutral descent can deliver a lower receiver");
                for (int column = 62; column <= 67; column += 5)
                    for (int y = floor - 6; y < floor; y++) Main.tile[column, y] = new Tile();

                // Use the real worker id. The result can already be
                // published while the actor is between two sloping faces.
                // A moving fall still owns its pending route. An actual
                // stationary obstruction cannot settle or keep waiting.
                var planner = NavigationType(assembly, "CompanionRoutePlanner");
                var grid = NavigationType(assembly, "CompanionRouteGrid");
                var snapshot = grid.GetMethod("Capture", ReflectionMembers).Invoke(null,
                    new[] { body, mobility, body.Bottom, workSite, false });
                int id = (int)planner.GetMethod("Submit", ReflectionMembers).Invoke(null, new[] { snapshot });
                var native = Get(run.Actor, "Mobility");
                Set(nav, "generation", Get(native, "Generation"));
                Set(current, "Control", control);
                Set(nav, "routeJobId", id);
                Set(nav, "delivered", true);
                body.velocity = Vector2.UnitY;
                Call(nav, "Observe", body, native);
                Require(Receipt(current, out var waiting) && Get(waiting, "Waiting").ToString() == "Planning" &&
                    (int)Get(nav, "routeJobId") == id, "an in-flight reply waits through real descent");
                Fill(66, 66, floor - 4, TileID.Stone);
                Main.tile[66, floor - 4].slope(3);
                Fill(66, 66, floor - 1, TileID.Stone);
                Main.tile[66, floor - 1].slope(1);
                body.Bottom = new Vector2(66.4213f, floor - 1) * 16f;
                body.velocity = Vector2.Zero;
                Set(nav, "delivered", true);
                Call(nav, "Observe", body, native);
                Require(Receipt(current, out var blocked) && Get(blocked, "Waiting").ToString() == "None" &&
                    Get(blocked, "Scope").ToString() == "Standpoint" && !(bool)Get(nav, "Supported") &&
                    (int)Get(nav, "routeJobId") == -1 && (long)Get(blocked, "ProgressSequence") == 1,
                    "a blocked post-update pose retires only the stale request with no landing credit");
                var tail = Get(nav, "program");
                Set(tail, "Kind", Enum.Parse(Get(tail, "Kind").GetType(), "Walk"));
                Set(tail, "Length", 1);
                Set(nav, "program", tail);
                Set(nav, "committed", true);
                Set(nav, "programFrame", 1);
                Set(nav, "delivered", true);
                body.velocity = Vector2.UnitY;
                Call(nav, "Observe", body, native);
                Require((bool)Get(nav, "ActionCommitted"), "an unfinished fall keeps native steering");
                Set(nav, "delivered", true);
                body.velocity = Vector2.Zero;
                Call(nav, "Observe", body, native);
                Require(!(bool)Get(nav, "ActionCommitted") && Receipt(current, out var spent) &&
                    Get(spent, "Scope").ToString() == "Standpoint" && !(bool)Get(nav, "Supported"),
                    "spent neutral steering cannot turn a known obstruction into an unending flight");
                Main.tile[66, floor - 4] = new Tile();
                Main.tile[66, floor - 1] = new Tile();
                CheckReturnBank(assembly, nav, run.Actor, body, floor);
                // A sloping lip under low headroom. Holding walks off
                // the edge and reversing pinches the body against the
                // ceiling. A shorter stride can stop on the same slope.
                body.runAcceleration = .092f;
                body.maxRunSpeed = 3.45f;
                body.runSlowdown = .2f;
                const int edge = 70, ramp = floor - 8;
                foreach (int side in new[] { 1, -1 })
                {
                    for (int x = -8; x <= 14; x++)
                    for (int y = -6; y <= 8; y++)
                    {
                        int col = side > 0 ? edge + x : edge - 1 - x;
                        Main.tile[col, ramp + y] = new Tile();
                        if (x == -1 && (y >= 0 || y <= -4) || x == -2 && (y >= -1 || y <= -3) || x <= -3 ||
                            y == 8 && x <= 3)
                        {
                            Fill(col, col, ramp + y, TileID.Stone);
                            if (x == -1 && y == 0 || x == -2 && y == -1)
                                Main.tile[col, ramp + y].slope((byte)(side > 0 ? 1 : 2));
                            if (x == -2 && y == -3) Main.tile[col, ramp + y].slope((byte)(side > 0 ? 3 : 4));
                        }
                    }
                    body.Bottom = new Vector2(edge - side * .051f, ramp + .324f) * 16f;
                    body.velocity = Vector2.Zero;
                    body.fallStart = (int)(body.position.Y / 16);
                    body.releaseJump = true;
                    foreach (int rise in new[] { 0, 20 })
                    {
                        var goal = new Vector2(edge + side * 46.5f, ramp - rise) * 16f;
                        var walk = Pick("FixedStand", goal, null, true);
                        Require(Get(walk, "Kind").ToString() == "Walk" && (int)Get(walk, "Direction") == side &&
                            (bool)Get(walk, "Landed"), "an uphill destination still admits a stop on the approach slope");
                        int length = (int)Get(walk, "Length");
                        var delta = ((Vector2[])Get(walk, "Predicted"))[length] - body.position;
                        Require((int)Get(walk, "Hold") < length && delta.X * side > 2 && delta.Y > 0 &&
                            body.Bottom.Y + delta.Y < (ramp + 1) * 16f, "release before leaving the slope or dropping into the pit");
                    }
                }
                // A backward stride is useful only when the original
                // release can jump around the lip onto the next support.
                // The final receiver is still another full jump above it.
                foreach (int side in new[] { 1, -1 })
                {
                    int col = side > 0 ? edge : edge - 1;
                    for (int x = 42; x <= 101; x++)
                    {
                        for (int y = floor - 17; y < floor; y++) Main.tile[x, y] = new Tile();
                        Fill(x, x, floor, TileID.Stone);
                    }
                    void Span(int a, int b, int row)
                    {
                        Fill(col + (side > 0 ? a : -b), col + (side > 0 ? b : -a), floor - row, TileID.Stone);
                    }
                    Span(0, 2, 4);
                    Span(1, 6, 5);
                    Span(2, 6, 9);
                    Span(2, 6, 10);
                    foreach (bool sealedLip in new[] { false, true })
                    {
                        if (sealedLip) Span(-5, -1, 4);
                        body.Bottom = new Vector2(edge * 16f - side * 9.55f, floor * 16f);
                        body.velocity = Vector2.Zero;
                        body.fallStart = (int)(body.position.Y / 16);
                        body.releaseJump = true;
                        var originLip = new Vector2(edge * 16f - side * 10, floor * 16f);
                        var upper = originLip + new Vector2(side * 32f, -80f);
                        var goal = originLip + new Vector2(side * 66f, -160f);
                        var rise = Path(new[] { originLip, upper, goal }, "Jump", "Jump");
                        var takeoff = Pick("FixedStand", goal, rise);
                        bool runUp = Get(takeoff, "Kind").ToString() == "JumpApproach";
                        Require(runUp != sealedLip, "only the open lip can receive a backed-up takeoff");
                        if (runUp)
                        {
                            var trail = (Vector2[])Get(takeoff, "Predicted");
                            int release = (int)Get(takeoff, "ReleasePrefix");
                            var stop = trail[(int)Get(takeoff, "Length")] + body.Size * new Vector2(.5f, 1f);
                            Require(release > 0 && (trail[release].X - body.position.X) * side < 0 &&
                                (int)Get(takeoff, "Direction") == side && (bool)Get(takeoff, "Landed") &&
                                Math.Abs(stop.Y - upper.Y) <= 1f && Math.Abs(stop.X - upper.X) <= body.width,
                                "an outward run-up must land on the actual intermediate receiver");
                        }
                    }
                }

                // Replay the last supported stride above a shallow pool.
                // A rejected coast must not be sent as a truncated walk
                // ending on that very release frame.
                for (int x = 42; x <= 101; x++)
                    for (int y = floor - 12; y < floor + 13; y++) Main.tile[x, y] = new Tile();
                Fill(42, edge - 1, floor, TileID.Stone);
                for (int y = floor + 1; y <= floor + 7; y++) Fill(42, edge - 2, y, TileID.Stone);
                Fill(edge - 1, edge + 3, floor + 7, TileID.Stone);
                Fill(edge + 2, edge + 3, floor + 6, TileID.Stone);
                Main.tile[edge + 2, floor + 6].slope(2);
                Fill(edge + 4, edge + 14, floor + 5, TileID.Stone);
                Main.tile[edge + 4, floor + 5].halfBrick(true);
                Fill(edge + 6, edge + 14, floor + 4, TileID.Stone);
                Main.tile[edge + 6, floor + 4].slope(2);
                for (int row = 5; row <= 6; row++)
                    for (int x = edge - 1; x <= edge + (row == 5 ? 3 : 1); x++)
                    {
                        Main.tile[x, floor + row].lava(true);
                        Main.tile[x, floor + row].liquid = (byte)(row == 5 ? 51 : 255);
                    }
                body.Bottom = new Vector2(edge - .404f, floor) * 16f;
                body.velocity = new Vector2(1.052f, 0);
                body.fallStart = (int)(body.position.Y / 16);
                body.releaseJump = true;
                body.jump = 0;
                bool immune = body.lavaImmune;
                try
                {
                    foreach (bool immuneToLava in new[] { false, true })
                    {
                        body.lavaImmune = immuneToLava;
                        var moveOut = Pick("FixedStand", new Vector2(edge + 5.5f, floor - 40) * 16f, null);
                        var end = ((Vector2[])Get(moveOut, "Predicted"))[(int)Get(moveOut, "Length")];
                        Require((int)Get(moveOut, "Direction") == 1 && (immuneToLava ?
                            Get(moveOut, "Kind").ToString() == "Walk" :
                            (int)Get(moveOut, "JumpHold") > 0 && (bool)Get(moveOut, "Landed") &&
                            end.X + body.width >= (edge + 4) * 16f),
                            "cross to the far bank unless actual immunity permits the lower walk");
                    }
                }
                finally { body.lavaImmune = immune; }
                Console.WriteLine($"LANDING launch-sites choices={tested} peakSteps={peak} mirrors=2");
            }
        }

        // A stationary hook high over a shaft. Pure left/right overshoot
        // the original one-tile floor and neutral falls past it. The rise
        // and actual projectile receipt are exercised by the rescue group.
        private static void CheckReturnBank(System.Reflection.Assembly assembly, object nav, object actor, Player body, int floor)
        {
            var native = Get(actor, "Mobility");
            var mobility = Get(native, "Observed");
            var probe = NavigationType(assembly, "CompanionMotionProbe");
            var safe = probe.GetMethod("SafeRelease", ReflectionMembers);
            var returnX = nav.GetType().GetField("releaseSupportX", ReflectionMembers);
            for (int x = 38; x <= 106; x++) Main.tile[x, floor] = new Tile();
            const int lip = 68;
            // As in the shaft, all three straight falls have a known,
            // damaging floor about 36 tiles below the suspended body.
            Fill(38, 106, floor + 15, TileID.Stone);
            Fill(lip, lip, floor - 25, TileID.Stone);
            body.Bottom = new Vector2((lip + .5f) * 16, (floor - 24) * 16 + body.height + .01f);
            body.velocity = Vector2.Zero;
            foreach (int side in new[] { -1, 1 })
            {
                int bank = lip + 2 * side;
                float origin = body.Bottom.X + side * 14.252f;
                var trial = Make(probe);
                var leg = Get(trial, "leg");
                Set(leg, "lastSupportedFeetY", floor * 16f);
                Set(trial, "leg", leg);
                bool CanReturn(float? previous) => (bool)safe.Invoke(trial, new object[]
                    { body, mobility, new Vector2(0, -11), true, false, true, previous });
                Require(!CanReturn(origin), "an absent former support cannot release a hanging actor");
                Fill(bank, bank, floor, TileID.Stone);
                bool straight = CanReturn(null);
                bool steered = CanReturn(origin);
                Console.WriteLine($"LANDING return side={side} straight={straight} steered={steered} origin={origin}");
                Require(!straight && steered, "a narrow confirmed return needs steering and braking");
                Call(trial, "AcceptRelease");
                int held = (int)Get(trial, "releaseHold"), frames = (int)Get(trial, "releaseLength");
                Require((int)Get(trial, "releaseDirection") == side && held > 0 && held < frames && frames <= 120,
                    "the admitted release must replay only the proved part of the held direction");
                // The next task can be a hand at the same hook, then an
                // unreachable hand. Only the observed support crosses both
                // changes. Neither a path nor a release is inherited.
                var attached = Get(native, "Observed");
                Set(attached, "GrappleAttached", true);
                Set(native, "Observed", attached);
                Set(nav, "releaseSupportX", body.Bottom.X + side * 16f);
                Set(nav, "lastSupportedFeetY", floor * 16f);
                Set(nav, "hasSupportedFeetY", true);
                Call(nav, "IntentChanged", native);
                Call(nav, "IntentChanged", native);
                float? retained = (float?)returnX.GetValue(nav);
                Require((bool)Get(nav, "hasSupportedFeetY") && (float)Get(nav, "lastSupportedFeetY") == floor * 16f &&
                    CanReturn(retained), "an attached change of intent still needs a checked return to the original support");
                Main.tile[bank, floor] = new Tile();
                Require(!CanReturn(retained), "work removing the bank vetoes a previously safe return");
                Set(native, "Observed", mobility);
                Call(nav, "IntentChanged", native);
                Require(returnX.GetValue(nav) == null, "an unrelated trip cannot retain a former hook return");
            }
        }

        // Reapply measured contacts to the native body and the same collision
        // forecast used in selection. Flip the geometry, then change just the
        // release speed, the opposing ceiling or the occupied slope triangle.
        private static void CheckLandingEdges(System.Reflection.Assembly assembly, Player body, Type selector, int floor)
        {
            var capture = NavigationType(assembly, "CompanionMotionBody").GetMethod("Capture", ReflectionMembers);
            var shape = capture.Invoke(null, new object[] { body });
            var state = NavigationType(assembly, "CompanionMotionState");
            var probe = NavigationType(assembly, "CompanionMotionProbe");
            var sweep = probe.GetMethod("ExitStrip", ReflectionMembers);
            var release = selector.GetMethod("UnsafeRunout", ReflectionMembers);
            var pocket = selector.GetMethod("EntersClosedPocket", ReflectionMembers);
            foreach (int side in new[] { -1, 1 })
            {
                int x = side < 0 ? 61 : 72;
                float edge = (side < 0 ? x + 1 : x) * 16;
                var choices = Make(selector);
                var pose = Make(state);
                Vector2 At(float overlap, float feet) =>
                    new Vector2(edge + side * (overlap - body.width * .5f), feet) - new Vector2(body.width * .5f, body.height);
                for (int i = 0; i < 2; i++) Main.tile[x + side * i, floor] = new Tile();
                Set(pose, "Position", At(body.width * .5f + .488f * 16, floor * 16));
                Set(pose, "Velocity", new Vector2(side * 3.492f, 0));
                bool Unsafe(bool needShelf) => (bool)release.Invoke(choices, new[] { body, shape, pose, needShelf });
                Require(Unsafe(true) && !Unsafe(false), "one trailing foot cannot receive a second jump over a shaft");
                Set(pose, "Velocity", new Vector2(side * .4f, 0));
                Require(!Unsafe(true), "the same lip can hold a slower approach");
                for (int i = 0; i < 2; i++) Fill(x + side * i, x + side * i, floor, TileID.Stone);
                Fill(x, x, floor - 1, TileID.Stone);
                Main.tile[x, floor - 1].slope((byte)(side < 0 ? 1 : 2));
                var trial = Make(probe);
                bool Exit(float overlap)
                {
                    var from = At(overlap, (floor - 1) * 16 + .08f);
                    return (bool)sweep.Invoke(trial, new object[] { body, from, from - new Vector2(side * 16, 0), true });
                }
                Require(Exit(15.92f) && !Exit(16f) && (int)Get(trial, "ExitCells") <= 512,
                    "a supported reverse stride can leave the clear triangle, never a solid one");
                Fill(x, x, floor - 3, TileID.Stone);
                Main.tile[x, floor - 3].slope((byte)(side < 0 ? 3 : 4));
                Set(pose, "Position", At(6f, (floor - 3) * 16 + body.height + .01f));
                Set(pose, "Velocity", Vector2.Zero);
                bool Wedge() => (bool)pocket.Invoke(choices, new[] { body, body.Bottom, pose, shape, 0 });
                Require(Wedge(), "the leading edge of a retreat must not lodge between opposing slopes");
                Main.tile[x - side, floor].slope((byte)(side < 0 ? 1 : 2));
                Main.tile[x - 2 * side, floor] = new Tile();
                Set(pose, "Position", At(-2.096f, floor * 16 + 2.096f));
                Set(pose, "Velocity", new Vector2(side * 2.3f, 0));
                Require(Unsafe(false), "touching the approach slope is not enough if coasting wedges the head");
                Set(pose, "Position", At(-13.984f, floor * 16 + 13.984f));
                Set(pose, "Velocity", new Vector2(side * 3.272f, 0));
                Require(Unsafe(false), "a faster landing can raise the head across a whole row before the same pinch");
                Main.tile[x, floor - 3] = new Tile();
                Require(!Unsafe(false) && !Wedge() && (int)Get(choices, "LandingReads") <= 160 && (int)Get(choices, "landingSteps") <= 120,
                    "keep the open ramp and bound the combined work");
                Main.tile[x, floor - 1] = new Tile();
                Main.tile[x - side, floor].slope(0);
                Fill(x - 2 * side, x - 2 * side, floor, TileID.Stone);
            }
        }

        // Feed the landing measured at the sloping lip of the timber room
        // into the production evaluator. This is a controlled forecast,
        // separate from the full build/demolition and native movement runs.
        private static void LandingChoices(object host, object profiles, Player human)
        {
            DepartureChoices(host, profiles, human);
            LiquidEscape(host, profiles, human);
            var assembly = host.GetType().Assembly;
            var selector = NavigationType(assembly, "CompanionStepSelector");
            var evaluate = selector.GetMethod("EntersClosedPocket", ReflectionMembers);
            int limit = (int)selector.GetField("LandingReadLimit", ReflectionMembers).GetRawConstantValue();
            var capture = NavigationType(assembly, "CompanionMotionBody").GetMethod("Capture", ReflectionMembers);
            var state = NavigationType(assembly, "CompanionMotionState");
            using (var run = new Scenario(host, profiles, human, "room-landing", 1072, 102,
                () => Fill(32, 127, 102, TileID.Stone)))
            {
                var body = run.Body;
                int height = body.height;
                var start = body.Bottom;
                Require(height == 42 && body.width == 20 && body.runSlowdown > 0 && body.maxRunSpeed > 0,
                    "the real unmounted actor must supply a standing movement model");
                try
                {
                    var walk = new Vector2[38];
                    foreach (string scene in new[] { "closed", "mirror", "door", "roof", "inside", "unknown", "short", "limit" })
                    {
                        bool mirror = scene == "mirror";
                        int X(int x) => mirror ? Width - 1 - x : x;
                        float World(float x) => mirror ? Width * 16 - x : x;
                        for (int x = 66; x <= 75; ++x)
                            for (int y = 85; y <= 96; ++y) Main.tile[X(x), y] = new Tile();
                        void Board(int x, int y)
                        {
                            Fill(X(x), X(x), y, TileID.WoodBlock);
                        }
                        Board(68, 86); Board(69, 86); Board(69, 87);
                        Main.tile[X(68), 86].slope((byte)(mirror ? 3 : 4));
                        Main.tile[X(69), 87].slope((byte)(mirror ? 3 : 4));
                        for (int x = 70; x <= 74; ++x) { Board(x, 87); Board(x, 92); }
                        for (int y = 88; y < 92; ++y) Board(74, y);
                        Board(70, 88); Board(70, 91);
                        Main.tile[X(70), 88].slope((byte)(mirror ? 3 : 4));
                        Main.tile[X(70), 91].slope((byte)(mirror ? 1 : 2));
                        for (int y = 0; y < 3; ++y) BroomDoorTile(X(70), 93 + y, TileID.ClosedDoor, y * 18);
                        if (scene == "door")
                            for (int y = 0; y < 3; ++y) BroomDoorTile(X(74), 89 + y, TileID.ClosedDoor, y * 18);
                        if (scene == "roof") { Main.tile[71, 87].active(false); Main.tile[72, 87].active(false); }
                        if (scene == "unknown") Main.tile[74, 90] = null;
                        body.height = scene == "short" ? 32 : height;
                        var offset = new Vector2(body.width * .5f, body.height);
                        if (scene == "closed")
                        {
                            // Replay the measured approach from rest. By the
                            // last forecast frame the mouth is behind the body.
                            // Keep this sweep fixed when varying only the exit.
                            walk[0] = new Vector2(1120.367f, 1461.633f);
                            body.Bottom = walk[0];
                            var step = NavigationType(assembly, "CompanionMotionForecast").GetMethod("Step", ReflectionMembers);
                            var initial = Make(state);
                            Set(initial, "Position", body.position);
                            Set(initial, "ReleaseJump", true);
                            var right = Make(NavigationType(assembly, "CompanionMotionInput"), false, true, false, false, false);
                            var args = new object[] { capture.Invoke(null, new[] { body }), right, initial, false, false };
                            for (int i = 1; i < walk.Length; ++i)
                            {
                                Require((bool)step.Invoke(null, args), "the ordinary forecast can replay this walk");
                                walk[i] = (Vector2)Get(args[2], "Position") + offset;
                            }
                            var velocity = (Vector2)Get(args[2], "Velocity");
                            Require(Vector2.Distance(walk[25], new Vector2(1146.367f, 1472)) < .1f &&
                                Vector2.Distance(walk[37], new Vector2(1174, 1472)) < .1f &&
                                Math.Abs(velocity.X - .3530273f) < .01f,
                                $"replay the slow entrance and the landing beyond it: {walk[25]} {walk[37]} v={velocity}");
                        }
                        foreach (bool crossing in new[] { false, true })
                        {
                            body.Bottom = crossing ? new Vector2(World(walk[0].X), walk[0].Y) : new Vector2(World(1072), 1412);
                            var goal = new Vector2(World(scene == "inside" ? 1160 : crossing ? 1560 : 2016), scene == "inside" ? 1472 : crossing ? 1168 : 1392);
                            var pose = Activator.CreateInstance(state);
                            Set(pose, "Position", crossing ? new Vector2(World(walk[37].X), walk[37].Y) - offset :
                                new Vector2(World(1114.28f), 1467.72f) - offset);
                            Set(pose, "Velocity", new Vector2((mirror ? -1 : 1) * (crossing ? .3530273f : 2.92f), 0));
                            var choices = Activator.CreateInstance(selector, true);
                            if (crossing)
                            {
                                var trail = (Vector2[])Get(choices, "trialTrail");
                                for (int i = 0; i < walk.Length; ++i)
                                    trail[i] = new Vector2(World(walk[i].X), walk[i].Y) - offset;
                            }
                            if (scene == "limit") Set(choices, "landingReads", limit);
                            bool refused = (bool)evaluate.Invoke(choices, new object[] { body, goal, pose, capture.Invoke(null, new[] { body }), crossing ? 37 : 0 });
                            int reads = (int)Get(choices, "LandingReads"), steps = (int)Get(choices, "landingSteps");
                            Console.WriteLine($"LANDING {scene} crossing={crossing} refused={refused} reads={reads}/{limit} steps={steps}");
                            // In the slow walk the inside goal is already behind
                            // the final foot. No forward obstacle query is needed.
                            Require((crossing && scene == "inside" ? reads == 0 && steps == 0 : reads > 0) &&
                                reads <= limit && limit <= 160 && steps <= 120 &&
                                (scene != "limit" || steps == 0 && reads == limit), "bound landing work even when the decision is incomplete");
                            Require(!refused || steps > 1, "braking to rest at the far wall does not disprove a return from rest");
                            Require(refused == (scene == "closed" || mirror), "only a verified one-way landing blocks this approach: " + scene);
                        }
                    }
                }
                finally { body.height = height; body.Bottom = start; }
            }
        }
    }
}
