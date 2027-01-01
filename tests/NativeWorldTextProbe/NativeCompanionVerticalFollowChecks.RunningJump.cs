using System;
using System.Reflection;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // A running worker can use the far face over a gap, then brake
        // onto the lower shelf. Holding through the whole jump misses it.
        // This fixture checks the selector and its actual key reader. The
        // full construction replay separately checks native hand admission.
        private static void RunningJumpRegression(object host, object profiles, Player human)
        {
            const int lip = 75, floor = 90;
            var assembly = host.GetType().Assembly;
            var selector = NavigationType(assembly, "CompanionStepSelector");
            var choose = selector.GetMethod("Choose", ReflectionMembers);
            var inputAt = selector.GetMethod("InputAt", ReflectionMembers);
            // The probe can load either build. Only the candidate's own
            // configuration determines whether debug counters are required.
            var configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
            var beginTick = selector.GetMethod("BeginTick", ReflectionMembers);
            var stepsThisTick = selector.GetProperty("StepsThisTick", ReflectionMembers);
            var scoresThisTick = selector.GetProperty("ScoresThisTick", ReflectionMembers);
            var predictions = NavigationType(assembly, "CompanionNativeContact").GetProperty("Predictions", ReflectionMembers);
            Require(configuration == "Debug" || configuration == "Release", "known running jump host configuration");
            if (configuration == "Debug")
                Require(beginTick != null && stepsThisTick != null && scoresThisTick != null && predictions != null,
                    "Debug running jump checks require the tick reset, steps, scores and contact predictions");
            else
                Require(beginTick == null && stepsThisTick == null && scoresThisTick == null && predictions == null,
                    "Release omits running jump debug counters");
            var accept = Make(NavigationType(assembly, "NavigationAcceptance"),
                Enum.Parse(NavigationType(assembly, "NavigationGoalKind"), "FixedStand"), 8f, 10f);
            using (var run = new Scenario(host, profiles, human, "run-jump", lip * 16, floor,
                () => Fill(32, 127, floor, TileID.Stone)))
            {
                var body = run.Body;
                var mobility = Get(Get(run.Actor, "Mobility"), "Observed");
                var choices = Make(selector);
                foreach (int side in new[] { 1, -1 })
                {
                    int Col(int offset) => side > 0 ? lip + offset : lip - 1 - offset;
                    void Ground(int first, int last, int depth)
                    {
                        for (int i = first; i <= last; i++) Fill(Col(i), Col(i), floor + depth, TileID.Stone);
                    }
                    for (int x = 32; x <= 127; x++)
                        for (int y = floor - 10; y <= floor + 40; y++) Main.tile[x, y] = new Tile();
                    Ground(-30, -1, 0);
                    Ground(0, 3, 2);
                    Ground(-30, 30, 37);
                    body.Bottom = new Vector2(lip * 16 + side * 9, floor * 16);
                    body.velocity = new Vector2(side * 3.1f, 0);
                    body.maxRunSpeed = body.accRunSpeed = 3.45f;
                    body.runAcceleration = .092f;
                    body.runSlowdown = .2f;
                    body.releaseJump = true;
                    var goal = body.Bottom + new Vector2(side * 310, -88);
                    var reach = new Rectangle(Col(14) * 16, (floor - 3) * 16, 16, 16);
                    reach.Inflate(5 * 16, 4 * 16);
                    Vector2 landing = default;
                    bool Crosses(string scene, Rectangle offer, bool fromShelf = false)
                    {
                        var args = new object[] { body, mobility, body.Bottom, goal, null, true, accept, false, false, null, 0, false, offer, default(Rectangle) };
                        beginTick?.Invoke(null, null);
                        choose.Invoke(choices, args);
                        string sample = "steps=not-collected(Release) scores=not-collected(Release)";
                        if (configuration == "Debug")
                        {
                            int steps = (int)stepsThisTick.GetValue(null);
                            int scores = (int)scoresThisTick.GetValue(null);
                            Require(steps > 0 && steps <= 1440 && scores > 0 && scores <= 2440,
                                "the selector must record real steps and scores within budget");
                            sample = $"steps={steps} scores={scores}";
                        }
                        Require((int)Get(choices, "LandingReads") <= 160 &&
                            (int)Get(choices, "LandingSteps") <= 120, "a hand opportunity shares the selector budget");
                        var program = args[9];
                        int length = (int)Get(program, "Length");
                        Console.WriteLine($"RUN-JUMP side={side} scene={scene} {sample} kind={Get(program, "Kind")} length={length}");
                        if (Get(program, "Kind").ToString() == "Stand") return false;
                        var trail = (Vector2[])Get(program, "Predicted");
                        for (int i = 1; i < length; i++)
                        {
                            var p = trail[i];
                            if (p.Y >= body.position.Y || p.X + body.width <= reach.Left || p.X >= reach.Right ||
                                p.Y + body.height <= reach.Top || p.Y >= reach.Bottom) continue;
                            var launch = inputAt.Invoke(null, new object[] { program, 0 });
                            landing = trail[length];
                            Require((bool)Get(program, "Landed") && (bool)Get(launch, "Jump") &&
                                Math.Abs(landing.Y + body.height - (floor + 8) * 16) < .1f,
                                "the worker must land on the shelf even without a stroke");
                            if (fromShelf)
                                Require(Vector2.DistanceSquared(body.position, landing) < 1,
                                    "the next high stroke can use the same support");
                            else
                            {
                                var brake = inputAt.Invoke(null, new object[] { program, i });
                                Require((bool)Get(launch, side > 0 ? "Right" : "Left") &&
                                    (bool)Get(brake, side > 0 ? "Left" : "Right"),
                                    "carry speed into reach, then brake before the edge");
                            }
                            return true;
                        }
                        return false;
                    }
                    Require(!Crosses("pit", reach), "a hand window cannot justify a damaging landing");
                    Ground(6, 10, 8);
                    Require(!Crosses("no-hand", default), "ordinary stand travel has no handoff");
                    var higher = reach;
                    higher.Offset(0, -4 * 16);
                    Require(!Crosses("lost-face", higher), "a deeper shelf cannot receive the next high stroke");
                    body.releaseJump = false;
                    Require(!Crosses("release", reach), "a missing jump edge cannot be borrowed after leaving the lip");
                    body.releaseJump = true;
                    Require(Crosses("shelf", reach), "enter reach in flight and release over the safe shelf");
                    var origin = body.position;
                    var velocity = body.velocity;
                    body.position = landing;
                    body.velocity = Vector2.Zero;
                    Require(Crosses("relay", reach, true), "jump for the next stroke before walking off the shelf");
                    body.position = origin;
                    body.velocity = velocity;
                    Ground(1, 9, -4);
                    Require(!Crosses("roof", reach), "a blocked rise cannot inherit the prior handoff");
                    // Neutral jump drifts through the requested solid before
                    // dropping into the gap. Countersteering reaches the same
                    // hand window without entering the future block.
                    for (int x = lip - 24; x <= lip + 24; x++)
                        for (int y = floor - 10; y <= floor + 40; y++) Main.tile[x, y] = new Tile();
                    Ground(-24, 24, 11);
                    Ground(4, 24, 0);
                    Ground(5, 24, -1);
                    for (int row = -10; row <= -4; row++) Ground(-12, -1, row);
                    body.Bottom = new Vector2(lip * 16 + side * 57, floor * 16);
                    body.velocity = new Vector2(-side * 3.396f, 0);
                    var tile = new Rectangle(Col(0) * 16, (floor - 7) * 16, 16, 16);
                    var window = tile;
                    window.Inflate(5 * 16, 3 * 16);
                    foreach (bool solid in new[] { false, true })
                    {
                        var target = new Vector2((lip - side * 4) * 16, (floor - 8) * 16);
                        var sample = new object[] { body, mobility, body.Bottom, target, null, true, accept, false, false, null, 0, false, window, solid ? tile : default };
                        beginTick?.Invoke(null, null);
                        choose.Invoke(choices, sample);
                        var selected = sample[9];
                        int length = (int)Get(selected, "Length");
                        var arc = (Vector2[])Get(selected, "Predicted");
                        var input = inputAt.Invoke(null, new object[] { selected, 0 });
                        int axis = (bool)Get(input, "Right") ? 1 : (bool)Get(input, "Left") ? -1 : 0;
                        bool conflict = false, reached = false;
                        for (int j = 1; j <= length; j++)
                        {
                            var p = arc[j];
                            reached |= p.X < window.Right && p.X + body.width > window.Left &&
                                p.Y < window.Bottom && p.Y + body.height > window.Top;
                            conflict |= p.X < tile.Right && p.X + body.width > tile.Left &&
                                p.Y < tile.Bottom && p.Y + body.height > tile.Top;
                        }
                        Console.WriteLine($"SOLID side={side} solid={solid} kind={Get(selected,"Kind")} axis={axis} reach={reached} intersects={conflict} steps={stepsThisTick?.GetValue(null)} scores={scoresThisTick?.GetValue(null)} length={length}");
                        Require(Get(selected, "Kind").ToString() == "JumpFull" && (bool)Get(input, "Jump") &&
                            reached && conflict != solid && axis == (solid ? side : 0),
                            "solid work must reject the false handoff but retain the countersteered jump");
                        Require((int)Get(choices, "LandingReads") <= 160 && (int)Get(choices, "LandingSteps") <= 120 &&
                            (configuration != "Debug" || (int)stepsThisTick.GetValue(null) <= 1440 &&
                                (int)scoresThisTick.GetValue(null) <= 2440), "the body sweep reuses the selector forecast");
                    }
                    ClearToeRegression(host, run, side, lip, floor, predictions);
                    SlopeReachRegression(host, run, side, lip, floor, predictions);
                }
            }
            WorkLavaRegression(host, profiles, human);
        }

        // A full tile would lose this support. A shorter step down the
        // slope can bring a wall into reach before the distant trip starts.
        // Only the normal trip is staged. The real work replay checks use.
        private static void SlopeReachRegression(object host, Scenario run, int side, int lip, int floor, PropertyInfo predictions)
        {
            var body = run.Body;
            for (int x = lip - 18; x <= lip + 18; x++)
                for (int y = floor - 10; y <= floor + 10; y++) Main.tile[x, y] = new Tile();
            int slope = side > 0 ? lip - 1 : lip;
            Fill(slope, slope, floor, TileID.Stone);
            Fill(slope, slope, floor + 1, TileID.Stone);
            Main.tile[slope, floor].slope((byte)(side > 0 ? 1 : 2));
            body.Bottom = new Vector2(lip * 16 - side * 4, floor * 16 + 2);
            body.velocity = Vector2.Zero;
            var tool = new Item(ItemID.WoodenHammer);
            var range = (Terraria.DataStructures.TileReachCheckSettings)Call(host, "ActorTileReach", body);
            range.GetTileRegion(body, out int left, out int top, out int right, out _, tool.tileBoost);
            var point = new Point(side > 0 ? right + 1 : left - 1, top + 1);
            var map = new RedRegionMap();
            map.Replace(new[] { new BlueprintSpan(point.Y, point.X, point.X + 1) });
            var assembly = host.GetType().Assembly;
            object New(string type) => Make(NavigationType(assembly, "HostCompanions+" + type));
            var step = Make(NavigationType(assembly, "HostCompanions+TaskExecution"), (object)null);
            Set(step, "Actor", run.Actor);
            var state = New("BlueprintWork");
            Set(state, "Order", New("ConstructionOrder"));
            var work = New("WorldUse");
            var target = Make(assembly.GetType("JueMingR.TerrariaHost.Blueprint.HostBlueprint+DemolitionTarget", true));
            Set(target, "Region", map.Regions[0]);
            Set(work, "Removal", target);
            Set(work, "Point", point);
            Set(work, "Operation", "remove_wall");
            Set(work, "Selected", tool);
            var area = New("ArrivalSearch");
            int peak = 0;
            bool Offer()
            {
                int? before = (int?)predictions?.GetValue(null);
                bool accepted = (bool)Call(host, "CheckAdjacentReach", step, state, work, area);
                if (before.HasValue)
                {
                    int spent = (int)predictions.GetValue(null) - before.Value;
                    Require(spent >= 0 && (!accepted || spent > 0), "a slope offer must spend real support probes");
                    peak = Math.Max(peak, spent);
                }
                return accepted;
            }
            int leading = slope + 2 * side;
            PublishZone(host, leading, floor - 2, leading, floor, "Move");
            try { Require(!Offer(), "do not step into a movement exclusion for an adjacent wall"); }
            finally { PublishZone(host, 0, 0, 0, 0, "None"); }
            Main.tile[leading, floor - 1].liquid = 255;
            Main.tile[leading, floor - 1].lava(true);
            Require(!Offer(), "an exposed lava tile cannot receive the next step");
            Main.tile[leading, floor - 1] = new Tile();
            Require(!body.IsInTileInteractionRange(point.X, point.Y, range, tool.tileBoost) && Offer(),
                "a wall one column outside the current reach needs a short step");
            var trip = Get(run.Actor, "TaskTravel");
            var stand = (Vector2)Get(trip, "Feet");
            Require(stand == new Vector2(lip * 16 + side * 8, floor * 16 + 14) &&
                !(bool)Get(trip, "AirWork") && ReferenceEquals(Get(trip, "Destination"), area) &&
                !Offer() && ReferenceEquals(Get(run.Actor, "TaskTravel"), trip), "offer the same slope contact once");
            Call(host, "SetTaskTravel", run.Actor, null);

            // The rear foot starts on stone. Only the new leading edge
            // reaches this half brick, six pixels below the initial feet.
            Fill(leading, leading, floor + 1, TileID.Stone);
            Fill(leading, leading, floor, TileID.HellstoneBrick);
            Require(WorldGen.CanPoundTile(leading, floor), "the receiving brick must allow a half block");
            Main.tile[leading, floor].halfBrick(true);
            var feet = new Vector2(lip * 16 + side * 8, floor * 16 + 8);
            var landing = body.position + feet - body.Bottom;
            Require(Collision.HurtTiles(body.position, body.width, body.height, body).type < 0 &&
                Collision.HurtTiles(landing, body.width, body.height, body).type == TileID.HellstoneBrick &&
                !Offer(), "a short step must not introduce contact with a hot brick");
            body.fireWalk = true;
            try
            {
                Require(Collision.HurtTiles(landing, body.width, body.height, body).type < 0 &&
                    Offer() && (Vector2)Get(Get(run.Actor, "TaskTravel"), "Feet") == feet,
                    "the same step is harmless with fire walking");
            }
            finally
            {
                body.fireWalk = false;
                Call(host, "SetTaskTravel", run.Actor, null);
            }
            string sample = predictions == null ? "not-collected(Release)" : peak.ToString();
            Console.WriteLine($"RUN-JUMP side={side} scene=slope-reach predictions={sample}");
            if (predictions != null) Require(peak > 0 && peak <= 3, "one support check and two native sweeps");
        }

        // The worker can be waiting for a hand in midair. Compare the
        // same column with a dry, covered and exposed pool. A new trip
        // can turn toward a bank, while a hold must retain its column.
        private static void WorkLavaRegression(object host, object profiles, Player human)
        {
            const int x = 78, floor = 90;
            var assembly = host.GetType().Assembly;
            var probe = NavigationType(assembly, "CompanionMotionProbe");
            var brake = probe.GetMethod("BrakeAboveLava", ReflectionMembers);
            var canFly = probe.GetMethod("CanFly", ReflectionMembers);
            using (var run = new Scenario(host, profiles, human, "work-lava", RoomX(x), floor,
                () => Fill(x - 8, x + 8, floor, TileID.Stone), ItemID.LongRainbowTrailWings))
            {
                var body = run.Body;
                var native = Get(run.Actor, "Mobility");
                Require((float)Get(Get(native, "Observed"), "WingTime") > 0 &&
                    (bool)canFly.Invoke(null, new object[] { body, native }), "live usable wings are required");
                for (int i = x - 8; i <= x + 8; i++) Main.tile[i, floor] = new Tile();
                var pool = Main.tile[x, floor - 1];
                int peak = 0;
                void Check(bool expected, bool hold = true, int axis = 0)
                {
                    var choice = Make(probe);
                    var args = new object[] { body, hold, null };
                    Require((bool)brake.Invoke(choice, args) == expected && (bool)Get(args[2], "Jump") == expected &&
                        (int)Get(args[2], "Move") == axis, "only an exposed landing requests wing braking");
                    peak = Math.Max(peak, (int)Get(choice, "TransportCells"));
                }
                body.Bottom = new Vector2(RoomX(x), (floor - 7) * 16);
                body.velocity = new Vector2(0, 10);
                Check(false);
                pool.liquid = 51;
                Check(false);
                pool.lava(true);
                Check(true);
                body.velocity.X = 4;
                Check(false);
                body.velocity.X = 0;
                Fill(x, x, floor - 2, TileID.Stone);
                Check(false);
                Main.tile[x, floor - 2] = new Tile();
                body.lavaImmune = true;
                Check(false);
                body.lavaImmune = false;
                body.velocity.Y = 1;
                body.Bottom = new Vector2(RoomX(x), (floor - 2) * 16);
                Check(false);
                pool.liquid = byte.MaxValue;
                foreach (int side in new[] { -1, 1 })
                {
                    Fill(x + side * 3, x + side * 3, floor - 1, TileID.Stone);
                    Check(true, false, side);
                    Main.tile[x + side * 3, floor - 1] = new Tile();
                }
                body.velocity.Y = -1;
                Check(false);
                Require(peak > 0 && peak <= 87, "at most nine body rows and the existing two-sided bank search");
                Console.WriteLine($"RUN-JUMP scene=work-lava peak={peak}");
            }
        }

        // One toe still rests on the target's support. The opposite
        // direction is a wall. Check the ordinary trip, its exact feet
        // and reservation without granting the hand or placing a tile.
        private static void ClearToeRegression(object host, Scenario run, int side, int lip, int floor, PropertyInfo predictions)
        {
            var body = run.Body;
            for (int x = lip - 18; x <= lip + 18; x++)
                for (int y = floor - 10; y <= floor + 10; y++) Main.tile[x, y] = new Tile();
            Fill(lip, lip, floor, TileID.Stone);
            for (int j = floor - 4; j <= floor + 2; j++)
                Fill(lip - side, lip - side, j, TileID.Stone);
            float edge = lip * 16 + 8 + side * (8 + body.width / 2);
            body.Bottom = new Vector2(edge - side * 4, floor * 16);
            body.velocity = Vector2.Zero;
            object New(string type) => Make(NavigationType(host.GetType().Assembly, "HostCompanions+" + type));
            var state = New("BlueprintWork");
            Set(state, "X", lip);
            Set(state, "Y", floor - 30);
            Set(state, "View", new BlueprintProjectionView(new CaptureSummary { Width = 1, Height = 30 }, false, null));
            Set(state, "Order", New("ConstructionOrder"));
            var work = New("WorldUse");
            Set(work, "Point", new Point(lip, floor - 1));
            Set(work, "Operation", "place_tile");
            Set(work, "Selected", new Item(ItemID.StoneBlock));
            var area = New("ArrivalSearch");
            Set(area, "X", lip);
            Set(area, "Y", floor - 1);
            Set(area, "HorizontalRadius", 6);
            Set(area, "VerticalRadius", 7);
            int peak = 0;
            bool Offer()
            {
                int? before = (int?)predictions?.GetValue(null);
                bool accepted = (bool)Call(host, "TryAirWork", run.Actor, state, work, area);
                if (before.HasValue)
                {
                    int spent = (int)predictions.GetValue(null) - before.Value;
                    Require(spent >= 0 && (!accepted || spent > 0), "the accepted landing must probe native support");
                    peak = Math.Max(peak, spent);
                }
                return accepted;
            }
            Require(!Offer(), "the open drop supplies no adjacent contact");
            Fill(lip + side, lip + side, floor + 2, TileID.Stone);
            Main.tile[lip + side, floor + 2].slope((byte)(side > 0 ? 1 : 2));
            Require(Offer(), "offer the narrow upper edge of the lower slope");
            var trip = Get(run.Actor, "TaskTravel");
            Require(!(bool)Get(trip, "AirWork") && (Vector2)Get(trip, "Feet") == new Vector2(edge, (floor + 2) * 16) &&
                !Offer() && ReferenceEquals(Get(run.Actor, "TaskTravel"), trip), "one real landing, offered only once");
            Call(host, "SetTaskTravel", run.Actor, null);
            string sample = predictions == null ? "not-collected(Release)" : peak.ToString();
            Console.WriteLine($"RUN-JUMP side={side} scene=lower-step predictions={sample}");
            if (predictions != null) Require(peak > 0 && peak <= 12, "bounded support and footprint probes at the edge");
        }
    }
}
