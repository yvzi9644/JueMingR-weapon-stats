using System;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // Native contact counters are cumulative on this simulation thread.
        // Take differences across the whole actor update, never the timing
        // of the background route worker.
        private sealed class PassageWork
        {
            private readonly System.Reflection.PropertyInfo reads, predictions;
            private int lastReads, lastPredictions, samples, maxReads, maxPredictions;
            internal PassageWork(object host)
            {
                var type = NavigationType(host.GetType().Assembly, "CompanionNativeContact");
                reads = type.GetProperty("Reads", ReflectionMembers);
                predictions = type.GetProperty("Predictions", ReflectionMembers);
                Sample(false);
            }
            internal void Sample(bool active)
            {
                int current = (int)reads.GetValue(null), count = (int)predictions.GetValue(null);
                if (active)
                {
                    samples++;
                    maxReads = Math.Max(maxReads, current - lastReads);
                    maxPredictions = Math.Max(maxPredictions, count - lastPredictions);
                }
                lastReads = current;
                lastPredictions = count;
            }
            public override string ToString() => $"{samples} active ticks, peak reads={maxReads} predictions={maxPredictions}";
            internal void Check(int minimum)
            {
                // These short, fully loaded passages should need support,
                // clearance and at most a few sweeps, not a full step search.
                Require(samples >= minimum && maxReads > 0 && maxReads <= 512 &&
                    maxPredictions > 0 && maxPredictions <= 8,
                    $"active passage work stays bounded in the native fixture ({this})");
            }
        }

        // With both native bodies flush against opposite sides of a closed
        // door, the first two pixels of motion are enough to enter the usual
        // follow band. The passage must continue until the aperture clears.
        private static void CloseDoorFollow(object context, object host, object profiles, Player human, bool missing, bool reverse = false)
        {
            // The native helper retains coordinates of doors the owner opens.
            // Even a failed assertion must not carry column 200 into the next
            // 160-column world. Keep vanilla opening enabled inside this room.
            var prior = human.doorHelper;
            try
            {
                human.doorHelper = new Terraria.GameContent.DoorOpeningHelper();
                RunCloseDoorFollow(context, host, profiles, human, missing, reverse);
            }
            finally { human.doorHelper = prior; }
        }

        private static void RunCloseDoorFollow(object context, object host, object profiles, Player human, bool missing, bool reverse)
        {
            const int floor = 84, door = 200;
            using (var run = new NativeFollowWorld(context, host, profiles, human, reverse ? "door-return" : missing ? "missing-door" : "near-door",
                new Vector2(door * 16 - 10, floor * 16), new Vector2((door + 1) * 16 + (missing ? 100 : 10), floor * 16),
                () =>
                {
                    PlaceFixtureStrip(175, 243, floor, TileID.Stone);
                    PlaceFixtureStrip(182, 224, floor - 4, TileID.Stone);
                    Require(TileObject.CanPlace(door, floor - 3, TileID.ClosedDoor, 0, 1, out var choice) && TileObject.Place(choice),
                        "a closed native side door fits under the lintel");
                    WorldGen.SquareTileFrame(door, floor - 2);
                }, worldWidth: 320))
            {
                var body = run.Body;
                var mobility = Get(run.Actor, "Mobility");
                if (missing)
                {
                    // Suspend the network. Only the decision runs with the door
                    // cell outside the loaded section. Real updates resume on
                    // the same instance once the terrain becomes available.
                    var sections = Main.sectionManager;
                    int mode = Main.netMode;
                    try
                    {
                        Main.netMode = 1;
                        Main.sectionManager = new WorldSections(2, 2);
                        Main.sectionManager.SetSectionLoaded(0, 0);
                        Call(mobility, "ObserveBody", body, false);
                        var frame = Call(Get(run.Actor, "Behavior"), "DecideMobility", body, human,
                            new CompanionBehavior { Follow = true, AttackEnabled = false }, true, null, false, false, null, mobility, false, null);
                        Require(Get(frame, "Activation").ToString() != "Door" && (int)Get(frame, "Move") == 0 &&
                            GetOptional(Navigator(run.Actor), "AwaitingCell") is Point cell && cell.X == door &&
                            Main.tile[door, floor - 2].type == TileID.ClosedDoor, "missing door terrain is requested before use");
                    }
                    finally { Main.sectionManager = sections; Main.netMode = mode; }
                }

                int opened = -1, crossed = -1, closed = -1, restored = -1;
                var work = new PassageWork(host);
                var nav = Navigator(run.Actor);
                int waits = 0, released = -1;
                bool occupied = false, wasOpen = false;
                int starts = 0, finishes = 0;
                for (int tick = 0; tick < 230; tick++)
                {
                    int start = reverse ? 15 : 90;
                    run.Step(tick >= start && tick < start + 61 ? reverse ? -1 : 1 : 0);
                    bool passing = GetOptional(MotionProbe(nav), "passage") is int pass && pass != 0;
                    bool waiting = (bool)Get(nav, "HasBoundedFollowWait");
                    work.Sample(passing);
                    if (passing && waiting) waits++;
                    if (!passing && !waiting && waits > 0 && released < 0) released = tick;
                    bool open = Main.tile[door, floor - 2].type == TileID.OpenDoor;
                    if (!wasOpen && open)
                    {
                        opened = tick;
                        starts++;
                        Require(Get(mobility, "Action").ToString() == "Door" && Get(mobility, "Result").ToString() == "Completed" &&
                            (bool)Get(mobility, "DoorNeedsClose"), "the follower owns the confirmed door action");
                    }
                    if (crossed < 0 && body.Left.X >= (door + 1) * 16) crossed = tick;
                    if (human.Left.X < (door + 1) * 16 && human.Right.X > door * 16)
                    {
                        occupied = true;
                        Require(open, "the actual owner occupying the opening prevents premature closure");
                    }
                    if (wasOpen && !open)
                    {
                        finishes++;
                        // The owner has already turned before the first pass
                        // completes. Reuse this aperture on the return trip.
                        bool sameSide = reverse ? body.Right.X <= door * 16 && human.Right.X <= door * 16 :
                            body.Left.X >= (door + 1) * 16 && human.Left.X >= (door + 1) * 16;
                        Require(sameSide && finishes == starts && Main.tile[door, floor - 2].type == TileID.ClosedDoor &&
                            !(bool)Get(mobility, "DoorNeedsClose"),
                            $"both bodies clear the same side before closing, reverse={reverse} tick={tick} owner={human.Bottom.X} body={body.Bottom.X}");
                        closed = tick;
                    }
                    wasOpen = open;
                    if (closed >= 0 && body.Left.X > (door + 6) * 16 && body.controlRight) restored = tick;
                }
                Console.WriteLine($"DOOR FOLLOW missing={missing} reverse={reverse} opened={opened} crossed={crossed} closed={closed} resumed={restored} wait={waits} released={released} occupied={occupied} actor={body.Bottom} owner={human.Bottom} work={work}");
                if (reverse)
                    Require(occupied && opened >= 0 && closed > opened && closed - opened <= 120 &&
                        body.Right.X < (door - 4) * 16 && human.Right.X < (door - 4) * 16,
                        "the owner turns through the opening and both clear it before this follower restores its own door");
                else
                    Require(opened >= 0 && crossed > opened && crossed < 90 && closed >= crossed && restored > closed,
                        "the native follower fully crosses while its owner waits, restores the door and follows again");
                Require(starts == 1 && finishes == 1 && !wasOpen && !(bool)Get(mobility, "DoorNeedsClose") &&
                    waits > 0 && released > opened && released <= opened + 120 && !(bool)Get(nav, "HasBoundedFollowWait") &&
                    Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing && OnFloor(body, floor) &&
                    run.NativeRelocations == 0, "the crossing wait ends and the grounded follower catches up with no relocation");
                work.Check(10);
            }
        }

        private static void WingWalkOff(object host, object profiles, Player human, bool breakFloor)
        {
            const int upper = 72, bottom = 108;
            using (var run = new Scenario(host, profiles, human, breakFloor ? "wing-fall" : "wing-gap",
                RoomX(58), upper, () =>
                {
                    Fill(38, breakFloor ? 95 : 64, upper, TileID.Stone);
                    Fill(36, 126, bottom, TileID.Stone);
                }, Starboard))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                int off = -1, firstKey = -1, flight = -1, landed = -1, tracking = 0;
                float low = body.Bottom.Y, leading = body.Bottom.X, retreat = 0;
                bool walked = false;
                for (int tick = 0; tick < 225; tick++)
                {
                    // Only the floor changes. The actor has already received
                    // a walking program, and its owner rises only after the
                    // native body actually leaves support. In the static case
                    // the owner remains level over the shaft throughout.
                    if (breakFloor && tick == 59)
                        for (int x = 62; x <= 95; x++) Main.tile[x, upper].active(false);
                    float fuel = body.wingTime;
                    int height = breakFloor && off >= 0 ? upper - 11 : upper;
                    run.StepToward(new Vector2(RoomX(93), height * 16), new Vector2(3.1f, 5f));
                    if (firstKey < 0 && body.controlJump) firstKey = tick;
                    if (off < 0 && body.Left.X >= (breakFloor ? 62 : 65) * 16 && !OnFloor(body, upper))
                    {
                        off = tick;
                        walked = Get(Get(nav, "program"), "Kind").ToString() == "Walk" &&
                            (bool)Get(nav, "ActionCommitted") && body.velocity.Y > 0;
                    }
                    if (flight < 0 && body.controlJump && body.wingTime < fuel &&
                        GetOptional(nav, "FlightDelivered") is true) flight = tick;
                    if (landed < 0 && OnFloor(body, bottom)) landed = tick;
                    if (off < 0)
                    {
                        leading = Math.Max(leading, body.Bottom.X);
                        retreat = Math.Max(retreat, leading - body.Bottom.X);
                    }
                    low = Math.Max(low, body.Bottom.Y);
                    tracking = off >= 0 && Vector2.Distance(body.Bottom, human.Bottom) <= 40 ? tracking + 1 : 0;
                }
                Console.WriteLine($"WING EDGE break={breakFloor} off={off} walk={walked} jump={firstKey} flight={flight} low={low} bottom={landed} retreat={retreat} followed={tracking} body={body.Bottom} owner={human.Bottom}");
                if (breakFloor)
                    Require(walked && off >= 59 && firstKey > off && flight > off,
                        "native ground movement becomes an unsupported walk before the rising owner calls for flight");
                Require(off > 0 && flight > 0 && landed < 0 && low < (upper + 8) * 16 && retreat < 16 &&
                    tracking >= 12 && !body.dead && !body.mount.Active,
                    "the actual wing sustains pursuit across a deep shaft without retreating or falling to the bottom");
            }
        }

        private static void UnlimitedWing(object host, object profiles, Player human)
        {
            const int ground = 98;
            using (var run = new Scenario(host, profiles, human, "wing-insignia", RoomX(66), ground,
                () => Fill(35, 120, ground, TileID.Stone), Starboard))
            {
                var body = run.Body;
                body.armor[4] = new Item(ItemID.EmpressFlightBooster);
                int hover = 0, touched = -1, settled = 0;
                for (int i = 0; i < 600; i++)
                {
                    run.StepToward(new Vector2(RoomX(74), (i < 480 ? ground - 14 : ground) * 16), new Vector2(1.2f, 4f));
                    if (i < 90) continue;
                    Require(body.empressBrooch && body.wingsLogic == 45 && !body.mount.Active,
                        "the equipped insignia and native Starboard remain the source of sustained flight");
                    if (OnFloor(body, ground) && touched < 0) touched = i;
                    if (i < 480 && body.controlJump && body.controlDown && Math.Abs(body.Bottom.Y - human.Bottom.Y) < 18) hover++;
                    settled = OnFloor(body, ground) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) < .1f ? settled + 1 : 0;
                }
                Console.WriteLine($"WING INSIGNIA hover={hover} touched={touched} settled={settled} owner={human.Bottom} body={body.Bottom}");
                Require(hover > 360 && touched > 480 && settled >= 12,
                    "the actual insignia sustains hover beyond two normal reserves, then releases to ground with its owner");
            }
        }

        private static void ExhaustedWing(object host, object profiles, Player human)
        {
            const int ground = 112;
            using (var run = new Scenario(host, profiles, human, "wing-reserve", RoomX(66), ground,
                () => Fill(35, 120, ground, TileID.Stone), ItemID.AngelWings))
            {
                var body = run.Body;
                float full = body.wingTime;
                Require(full > 0 && full == body.wingTimeMax && !body.empressBrooch && !body.mount.Active,
                    "the only lift source is a finite pair of native wings");
                int used = -1, empty = -1, landed = -1, refilled = -1, relaunched = -1, aloft = 0;
                float highest = body.Bottom.Y;
                var selector = NavigationType(host.GetType().Assembly, "CompanionStepSelector");
                var steps = selector.GetProperty("StepsThisTick", ReflectionMembers);
                var scores = selector.GetProperty("ScoresThisTick", ReflectionMembers);
                int peakSteps = 0, peakScores = 0;
                var work = new PassageWork(host);
                for (int i = 0; i < 650; i++)
                {
                    float before = body.wingTime;
                    run.StepToward(new Vector2(RoomX(74), (ground - 24) * 16), new Vector2(1.2f, 5f));
                    work.Sample(GetOptional(Navigator(run.Actor), "FlightDelivered") is true);
                    highest = Math.Min(highest, body.Bottom.Y);
                    bool support = OnFloor(body, ground);
                    if (body.wingTime < before && used < 0) used = i;
                    if (body.wingTime <= 0 && !support && empty < 0) empty = i;
                    if (empty >= 0 && support && landed < 0) landed = i;
                    if (body.wingTime > before)
                    {
                        Require(support || landed >= 0 && i == landed + 1, "ordinary wing reserve never refills in flight");
                        if (landed >= 0 && body.wingTime == full && refilled < 0) refilled = i;
                    }
                    if (refilled >= 0 && body.wingTime < before && body.Bottom.Y < (ground - 5) * 16 && body.velocity.Y < 0)
                    {
                        relaunched = i;
                        break;
                    }
                    if (!support && body.wingTime < before) aloft++;
                    peakSteps = Math.Max(peakSteps, (int)steps.GetValue(null));
                    peakScores = Math.Max(peakScores, (int)scores.GetValue(null));
                }
                Console.WriteLine($"WING RESERVE full={full} used={used} spent={aloft} high={highest} empty={empty} landed={landed} refill={refilled} again={relaunched} work={peakSteps}/{peakScores} {work}");
                Require(used >= 0 && empty > used && landed > empty && refilled >= landed && relaunched > refilled &&
                    aloft >= full - 1 && highest < (ground - 10) * 16 && !body.dead && !body.mount.Active &&
                    peakSteps <= 1440 && peakScores <= 2440,
                    "native fuel runs out, real ground restores the wings and the follower lifts again within ordinary decision work");
                work.Check(80);
            }
        }
    }
}
