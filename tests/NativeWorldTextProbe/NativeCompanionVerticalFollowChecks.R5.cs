using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using JueMingR.Platform.Companions;
using JueMingR.Testing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static CompanionTaskSnapshot R5SubmitMove(object host, object actor, Player owner)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
            var step = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "here" });
            var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "前往发送位置", new[] { step },
                Call(host, "CaptureTaskSendAnchor", owner), Guid.NewGuid());
            Require(task.State == "accepted", "the ordinary MoveTo task is accepted at the owner's observed send position");
            return task;
        }

        private static string R5MoveState(object host, object actor, CompanionTaskSnapshot task)
        {
            if (task == null) return null;
            var profile = (CompanionProfile)Get(actor, "Profile");
            return ((CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task.TaskId)).State;
        }

        private static void R5UTrap(object context, object host, object profiles, Player human, int mirror)
        {
            int Column(int x) => mirror == 1 ? x : Width - x;
            Vector2 FeetAt(int x, int y) => new Vector2(Column(x) * 16f + 8f, y * 16f);
            void Row(int a, int b, int y, ushort tile) => Fill(Math.Min(Column(a), Column(b)), Math.Max(Column(a), Column(b)), y, tile);
            float firstWall = Math.Min(Column(74), Column(86)) * 16f;
            float secondWall = Math.Max(Column(74), Column(86)) * 16f;
            var pocket = new Rectangle((int)firstWall + 16, 80 * 16, (int)(secondWall - firstWall) - 16, 12 * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "r5-u-trap-" + mirror,
                FeetAt(80, 80), FeetAt(80, 98), () =>
                {
                    Row(52, 107, 80, TileID.Platforms);
                    for (int y = 81; y <= 92; y++)
                    {
                        Row(74, 74, y, TileID.Stone);
                        Row(86, 86, y, TileID.Stone);
                    }
                    Row(74, 86, 92, TileID.Stone);
                    Row(45, 115, 98, TileID.Stone);
                }))
            {
                int firstDown = -1, firstUnsafeRelease = -1, firstPocket = -1, firstLower = -1, stable = 0;
                int crossedOutlet = -1, received = -1;
                float receivedOwner = 0f, receivedFollower = 0f;
                var body = run.Body;
                var navigator = Navigator(run.Actor);
                for (int frame = 0; frame < 1000 && stable < 12; frame++)
                {
                    Vector2 prior = body.position;
                    run.Step(received < 0 ? 0 : NativeAxisTo(human, receivedOwner + mirror * 76f));
                    if (body.controlDown && firstDown < 0) firstDown = frame;
                    if (body.controlDown && firstUnsafeRelease < 0 && body.Bottom.Y < pocket.Top + 2 &&
                        body.Right.X > pocket.Left && body.Left.X < pocket.Right) firstUnsafeRelease = frame;
                    if (firstPocket < 0 && R5SweptInto(prior, body.position, body.width, body.height, pocket)) firstPocket = frame;
                    if (crossedOutlet < 0 && Math.Abs(body.Bottom.Y - pocket.Top) < 2f &&
                        (body.Right.X < firstWall || body.Left.X > secondWall + 16)) crossedOutlet = frame;
                    if (firstLower < 0 && OnFloor(body, 98)) firstLower = frame;
                    bool movedOn = received < 0 || (human.Bottom.X - receivedOwner) * mirror >= 32f &&
                        (body.Bottom.X - receivedFollower) * mirror >= 16f;
                    bool close = firstLower >= 0 && OnFloor(body, 98) && Math.Abs(body.velocity.X) <= 1.5f &&
                        Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing && movedOn;
                    stable = close ? stable + 1 : 0;
                    if (stable == 12 && received < 0)
                    {
                        received = frame;
                        receivedOwner = human.Bottom.X;
                        receivedFollower = body.Bottom.X;
                        stable = 0;
                    }
                    if (frame == 0 || frame == firstDown || frame == firstPocket || frame == crossedOutlet || frame == firstLower || frame == 999)
                        Console.WriteLine($"R5 U axis={mirror} tick={frame} feet={body.Bottom}/{body.velocity} down={body.controlDown} query={Get(navigator, "QueryStatus")} {RouteTrace(navigator)}");
                }
                Console.WriteLine($"R5 U axis={mirror} firstDown={firstDown} unsafeDown={firstUnsafeRelease} firstPocket={firstPocket} outlet={crossedOutlet} lower={firstLower} received={received} stable={stable} relocations={run.NativeRelocations}");
                Require(firstUnsafeRelease < 0 && firstPocket < 0 && crossedOutlet >= 0 && firstDown > crossedOutlet && firstLower > firstDown && received >= firstLower &&
                    stable == 12 && run.NativeRelocations == 0,
                    "the safe initial drop is a dead end; Follow must traverse the bridge, descend beyond the pocket and continue on the owner's floor");
            }
        }

        // A frame's swept bounds catch entry by the body edges, including a
        // return in the next frame or entry above the pocket's bottom row.
        private static bool R5SweptInto(Vector2 from, Vector2 to, int width, int height, Rectangle region)
        {
            float start = 0f, end = 1f;
            bool Clip(float origin, float offset, float minimum, float maximum)
            {
                if (offset == 0f) return origin > minimum && origin < maximum;
                float first = (minimum - origin) / offset, last = (maximum - origin) / offset;
                start = Math.Max(start, Math.Min(first, last));
                end = Math.Min(end, Math.Max(first, last));
                return start < end;
            }
            return Clip(from.X, to.X - from.X, region.Left - width, region.Right) &&
                Clip(from.Y, to.Y - from.Y, region.Top - height, region.Bottom);
        }

        private static void R5ReverseWall(object context, object host, object profiles, Player human, bool fixedGoal, bool sealedPassage)
        {
            const int upper = 84, lower = 94, wall = 82;
            Vector2 start = new Vector2(74 * 16 + 8, upper * 16);
            Vector2 goal = new Vector2(91 * 16 + 8, upper * 16);
            void Terrain()
            {
                Fill(52, wall - 1, upper, TileID.Stone);
                Fill(wall + 1, 106, upper, TileID.Platforms);
                Fill(42, 118, lower, TileID.Stone);
                Fill(88, 104, 89, TileID.Platforms);
                for (int y = 46; y <= (sealedPassage ? lower : 90); y++) Fill(wall, wall, y, TileID.Stone);
            }
            if (!fixedGoal && !sealedPassage)
            {
                using (var manual = new NativeFollowWorld(context, host, profiles, human, "r5-wall-native", start, start, Terrain))
                {
                    manual.Recall();
                    int stage = 0;
                    for (int tick = 0; tick < 950 && stage < 4; tick++)
                    {
                        if (stage == 0 && OnFloor(human, lower)) stage++;
                        if (stage == 1 && human.Left.X > 90 * 16) stage++;
                        if (stage == 2 && OnFloor(human, 89)) stage++;
                        if (stage == 3 && OnFloor(human, upper) && human.Left.X < 104 * 16) stage++;
                        float aim = stage == 0 ? 49 * 16 + 8 : stage <= 2 ? 95 * 16 + 8 : goal.X;
                        manual.Step(NativeAxisTo(human, aim), jump: stage >= 2 && (human.releaseJump || human.jump > 0));
                    }
                    Console.WriteLine($"R5 wall manual stage={stage} feet={human.Bottom}/{human.velocity} relocations={manual.NativeRelocations}");
                    Require(stage == 4 && manual.NativeRelocations == 0,
                        "independent native controls prove the reverse passage and the receiving shelf with the same regular collision box");
                }
            }
            using (var run = new NativeFollowWorld(context, host, profiles, human, $"r5-w-{fixedGoal}-{sealedPassage}", start, goal, Terrain))
            {
                CompanionTaskSnapshot task = fixedGoal ? R5SubmitMove(host, run.Actor, human) : null;
                var nav = Navigator(run.Actor);
                int firstBack = -1, crossed = -1, stable = 0, traceCount = 0, firstBlocked = -1, fixedReceipt = -1;
                bool falseSuccess = false;
                int lastFailures = 0;
                long lastAction = 0;
                int firstExpansion = (int)Get(nav, "AStarWork");
                for (int frame = 0; frame < 1700 && (stable < 12 || fixedGoal && fixedReceipt < 0); frame++)
                {
                    run.Step();
                    R5TraceFailure(nav, frame, "wall", ref lastFailures);
                    if (firstBlocked < 0 && GetOptional(nav, "persistentRoute") is object route &&
                        GetOptional(route, "blockedInlets") is IList inlets && inlets.Count > 0)
                        firstBlocked = frame;
                    if (firstBack < 0 && run.Body.controlLeft && run.Body.velocity.X < -.08f && run.Body.Bottom.X < start.X - 2) firstBack = frame;
                    if (crossed < 0 && run.Body.Left.X > (wall + 1) * 16f) crossed = frame;
                    string state = R5MoveState(host, run.Actor, task);
                    bool supported = OnFloor(run.Body, upper) && run.Body.Left.X > (wall + 1) * 16f &&
                        Collision.TileCollision(run.Body.position, new Vector2(0, 1), run.Body.width, run.Body.height, false, false).Y < .5f;
                    bool fixedStand = supported && Math.Abs(run.Body.Bottom.X - goal.X) <= run.Body.width &&
                        Math.Abs(run.Body.velocity.X) <= .5f && Math.Abs(run.Body.velocity.Y) <= .5f;
                    bool arrived = fixedGoal ? fixedStand : supported &&
                        Math.Abs(run.Body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing;
                    stable = arrived ? Math.Min(12, stable + 1) : 0;
                    if (fixedGoal && state == "succeeded" && fixedReceipt < 0)
                    {
                        fixedReceipt = frame;
                        falseSuccess = stable < 12;
                    }
                    long id = (long)Get(nav, "ActionId");
                    if (frame == 0 || frame == firstBack || frame == crossed || frame == 1699 || id != lastAction && traceCount < 22)
                    {
                        Console.WriteLine($"R5 wall fixed={fixedGoal} sealed={sealedPassage} tick={frame} feet={run.Body.Bottom}/{run.Body.velocity} " +
                            $"left={run.Body.controlLeft} right={run.Body.controlRight} expansions={Get(nav, "AStarWork")} state={state} " +
                            $"action={RouteStep(run.Actor)} {PlanStatus(nav)} {RouteTrace(nav)}");
                        traceCount++;
                    }
                    lastAction = id;
                }
                int expansions = (int)Get(nav, "AStarWork");
                Console.WriteLine($"R5 wall fixed={fixedGoal} sealed={sealedPassage} observedBlockedInlet={firstBlocked} reverse={firstBack} " +
                    $"across={crossed} stable={stable} fixedReceipt={fixedReceipt} falseSuccess={falseSuccess} expansions={expansions - firstExpansion} relocations={run.NativeRelocations}");
                Require(expansions > firstExpansion && run.NativeRelocations == 0 && !falseSuccess &&
                    (sealedPassage ? crossed < 0 && stable == 0 : firstBack >= 0 && crossed > firstBack &&
                        stable == 12 && (!fixedGoal || fixedReceipt >= 0)),
                    "the real wall blocks direct motion and the independent graph delivers a legal reverse route when its passage exists");
            }
        }

        private static void R5TraceFailure(object navigator, int tick, string scene, ref int priorCount)
        {
            object route = Get(navigator, "persistentRoute");
            var failed = (IList)Get(route, "failures");
            if (failed.Count > priorCount && failed.Count <= 5)
            {
                object entry = failed[failed.Count - 1], edge = Get(entry, "Edge"), refinement = Get(navigator, "refine");
                Console.WriteLine($"R5 route failure scene={scene} tick={tick} kind={Get(edge, "Kind")} from={Get(edge, "From")} " +
                    $"to={Get(edge, "To")} contact={Get(entry, "Contact")} attachment={Get(entry, "Attachment")} " +
                    $"geometric={Get(entry, "Geometric")} predictedFrames={Get(refinement, "ticks")} " +
                    $"predictedPosition={Get(refinement, "position")} predictedVelocity={Get(refinement, "velocity")}");
            }
            priorCount = failed.Count;
        }

        private static void R5OwnerContactSection(object context, object host, object profiles, Player human)
        {
            const int floor = 95;
            Vector2 bodyStart = new Vector2(193 * 16 + 8, floor * 16), ownerStart = new Vector2(199 * 16 + 8, floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "r5-owner-section", bodyStart, ownerStart,
                () => Fill(185, 215, floor, TileID.Stone), worldWidth: 320))
            {
                run.Step();
                int formerMode = Main.netMode;
                var formerSections = Main.sectionManager;
                var assembly = host.GetType().Assembly;
                var trail = Make(NavigationType(assembly, "CompanionOwnerTrail"));
                var nav = Navigator(run.Actor);
                var behavior = Get(run.Actor, "Behavior");
                var mobility = Get(run.Actor, "Mobility");
                var follow = new CompanionBehavior { Follow = true, AttackEnabled = false };
                try
                {
                    Main.netMode = 1;
                    Main.sectionManager = new WorldSections(2, 2);
                    Main.sectionManager.SetSectionLoaded(0, 0);
                    Set(behavior, "OwnerTrail", trail);
                    void Decide(uint tick)
                    {
                        Call(trail, "Observe", human, tick);
                        Call(behavior, "DecideMobility", run.Body, human, follow, true, null, false, false, null, mobility, false, null);
                    }
                    Decide(Main.GameUpdateCount + 1);
                    var unknown = (Point)Get(nav, "AwaitingCell");
                    Require(Get(nav, "QueryStatus").ToString() == "AwaitingWorldData" && unknown.X == 200 &&
                        Main.sectionManager.TileLoaded(199, floor) && !Main.sectionManager.TileLoaded(unknown.X, unknown.Y),
                        "known owner foot tile does not hide the unloaded native contact on the other side of its shoulder");
                    Main.sectionManager.SetSectionLoaded(1, 0);
                    Decide(Main.GameUpdateCount + 2);
                    Require(GetOptional(nav, "AwaitingCell") == null && Get(nav, "QueryStatus").ToString() != "AwaitingWorldData",
                        "the actual adjacent terrain acknowledgement restores the same observed owner contact");
                    Console.WriteLine($"R5 owner missing support cell={unknown} foot=(199,{floor}) loaded=True settled={Get(nav, "QueryStatus")}");
                }
                finally
                {
                    Main.netMode = formerMode;
                    Main.sectionManager = formerSections;
                }
            }
        }

        private static void R5OriginalBase(object context, object host, object profiles, Player human)
        {
            string crop = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_R5_BASE_CROP");
            if (string.IsNullOrWhiteSpace(crop))
            {
                Console.WriteLine("R6 original base executed=0 passed=0 missing=16; original pocket executed=0 passed=0 missing=4. The authorized crop was not supplied.");
                return;
            }
            string[] rows = File.ReadAllLines(crop);
            ExceptionDispatchInfo first = null;
            int tripsPassed = 0, pocketPassed = 0;
            foreach (bool outbound in new[] { true, false })
            foreach (var trip in new[] { "rod-field", "walk", "walk-field", "move_to", "move-field", "rod", "rod-wings", "rod-mount" })
            {
                try { R5OriginalTrip(context, host, profiles, human, rows, outbound, trip); tripsPassed++; }
                catch (BusinessAssertionException failure)
                {
                    Console.WriteLine("R5 original failure " + trip + "/" + outbound + " " + failure);
                    if (first == null) first = ExceptionDispatchInfo.Capture(failure);
                }
            }
            foreach (var body in new[] { "slot-body", "slot-kit", "slot-broom", "slot-rat" })
            {
                try { R5OriginalTrip(context, host, profiles, human, rows, false, body); pocketPassed++; }
                catch (BusinessAssertionException failure)
                {
                    Console.WriteLine("R5 original pocket failure " + body + " " + failure);
                    if (first == null) first = ExceptionDispatchInfo.Capture(failure);
                }
            }
            Console.WriteLine($"R6 original base executed=16 passed={tripsPassed} missing=0; original pocket executed=4 passed={pocketPassed} missing=0.");
            first?.Throw();
        }

        private static void R5SavedKit(Player body)
        {
            body.extraAccessory = true;
            body.armor[0] = new Item(ItemID.SolarFlareHelmet);
            body.armor[1] = new Item(ItemID.SolarFlareBreastplate);
            body.armor[2] = new Item(ItemID.SolarFlareLeggings);
            body.armor[8] = new Item(ItemID.EmpressFlightBooster);
            body.armor[9] = new Item(ItemID.LongRainbowTrailWings);
            body.miscEquips[3] = new Item(ItemID.WitchBroom);
            body.miscEquips[4] = new Item(ItemID.DiamondHook);
            Require(body.IsItemSlotUnlockedAndUsable(8) && body.IsItemSlotUnlockedAndUsable(9),
                "the saved flight booster and Starboard slots are active in the native screenshot comparison");
        }

        private static void R5OriginalPocket(object context, object host, object profiles, Player human,
            string bodyCase, Vector2 center, Vector2 pocket, Rectangle mouth, Action terrain)
        {
            using (var run = new NativeFollowWorld(context, host, profiles, human, bodyCase, center, pocket, terrain, worldWidth: 320))
            {
                run.Recall();
                int priorMode = Main.GameMode;
                bool equipped = bodyCase == "slot-kit" || bodyCase == "slot-broom";
                bool rat = bodyCase == "slot-rat";
                var armor = (Item[])human.armor.Clone();
                var misc = (Item[])human.miscEquips.Clone();
                bool extra = human.extraAccessory;
                try
                {
                    if (equipped)
                    {
                        Main.GameMode = 2;
                        R5SavedKit(human);
                    }
                    if (rat || bodyCase == "slot-broom") human.mount.SetMount(rat ? MountID.Rat : MountID.WitchBroom, human);
                    human.Bottom = pocket;
                    var fit = R5PocketFit(human, mouth);
                    int escaped = -1;
                    for (int frame = 0; frame < 210 && escaped < 0; frame++)
                    {
                        // Straight walking, repeated original jumps and normal Down
                        // input are independent of the companion planner.
                        bool jump = frame >= 24 && frame < 160 && frame % 34 < 30;
                        run.Step(1, jump: jump, down: frame >= 160);
                        if (human.Left.X >= mouth.Right) escaped = frame;
                    }
                    Console.WriteLine($"R5 original pocket {bodyCase} native={human.width}x{human.height} mount={human.mount.Type} " +
                        $"fitColumns={fit.open}/{fit.columns} spanningMouthFits={fit.fullGate} minClearance={fit.minClearance:F2} " +
                        $"rightClear={escaped} feet={human.Bottom}/{human.velocity} relocations={run.NativeRelocations}");
                    Require(run.NativeRelocations == 0 && (!rat || escaped >= 0),
                        "the original compact Rat body can leave the exact saved pocket using native movement without relocation");
                }
                finally
                {
                    if (human.mount.Active) human.mount.Dismount(human);
                    Array.Copy(armor, human.armor, armor.Length);
                    Array.Copy(misc, human.miscEquips, misc.Length);
                    human.extraAccessory = extra;
                    Main.GameMode = priorMode;
                }
            }
            if (bodyCase == "slot-body")
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, "slot-body-follow", pocket, center,
                    terrain, worldWidth: 320))
                {
                    var body = run.Body;
                    var fit = R5PocketFit(body, mouth);
                    Require(body.width == 20 && body.height == 42 && fit.minClearance < body.height && fit.fullGate == 0,
                        "the actual mouth provides no continuous cross section for the original ordinary body");
                    int rightClear = -1, pressure = 0;
                    for (int frame = 0; frame < 460 && rightClear < 0; frame++)
                    {
                        run.Step();
                        if (body.controlRight || body.controlJump || body.controlUp || body.controlDown) pressure++;
                        if (body.Left.X >= mouth.Right) rightClear = frame;
                        Require(body.width == 20 && body.height == 42 && !body.mount.Active,
                            "ordinary Follow keeps the original collision body in the pocket");
                    }
                    Console.WriteLine($"R6 original pocket slot-body-follow rightClear={rightClear} inputFrames={pressure} " +
                        $"feet={body.Bottom}/{body.velocity} fitColumns={fit.open}/{fit.columns} relocations={run.NativeRelocations}");
                    Require(rightClear < 0 && run.NativeRelocations == 0,
                        "the original ordinary production body has neither a continuous mouth exit nor a false relocation");
                }
            }
            if (bodyCase != "slot-rat") return;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "slot-rat-follow", pocket, center,
                terrain, worldWidth: 320))
            {
                Player body = run.Body;
                body.inventory[24] = new Item(ItemID.RatMountItem);
                body.mount.SetMount(MountID.Rat, body);
                body.Bottom = pocket;
                Require(body.width == 14 && body.height == 14, "the production Rat Follow starts in the same original compact body");
                int escaped = -1, stable = 0, settled = -1;
                for (int frame = 0; frame < 1000 && settled < 0; frame++)
                {
                    run.Step();
                    if (escaped < 0 && body.Left.X >= mouth.Right) escaped = frame;
                    bool received = escaped >= 0 && Math.Abs(body.Bottom.Y - human.Bottom.Y) <= 3f &&
                        Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing;
                    stable = received ? stable + 1 : 0;
                    if (stable == 12) settled = frame;
                }
                Console.WriteLine($"R5 original pocket slot-rat-follow rightClear={escaped} settled={settled} " +
                    $"owner={human.Bottom} body={body.Bottom}/{body.velocity} {RouteStep(run.Actor)} relocations={run.NativeRelocations}");
                Require(escaped >= 0 && settled > escaped && run.NativeRelocations == 0,
                    "production Follow takes the compact body through the saved mouth and continues to its owner on real support");
            }
        }

        private static (int open, int columns, int fullGate, float minClearance) R5PocketFit(Player body, Rectangle mouth)
        {
            // Native point geometry includes the two real slopes. For every
            // quarter-pixel body X crossing the mouth, find the largest common
            // vertical air run across that entire native body width.
            const int samples = 4;
            float originX = mouth.Left - body.width;
            int width = (mouth.Width + 2 * body.width) * samples;
            int height = mouth.Height * samples;
            var solid = new bool[width, height];
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
                solid[x, y] = Collision.IsWorldPointSolid(new Vector2(originX + (x + .5f) / samples,
                    mouth.Top + (y + .5f) / samples), treatPlatformsAsNonSolid: true);
            int open = 0, fullGate = 0, minClearance = height;
            int bodyWidth = body.width * samples;
            for (int left = 0; left + bodyWidth <= width; left++)
            {
                int continuous = 0, best = 0;
                for (int y = 0; y < height; y++)
                {
                    bool clear = true;
                    for (int x = left; x < left + bodyWidth && clear; x++) clear = !solid[x, y];
                    continuous = clear ? continuous + 1 : 0;
                    best = Math.Max(best, continuous);
                }
                minClearance = Math.Min(minClearance, best);
                if (best < body.height * samples) continue;
                open++;
                if (left <= bodyWidth && left + bodyWidth >= (body.width + mouth.Width) * samples) fullGate++;
            }
            return (open, width - bodyWidth + 1, fullGate, minClearance / (float)samples);
        }

        private static void R5OriginalTrip(object context, object host, object profiles, Player human, string[] rows, bool outbound, string trip)
        {
            int X(int x) => x - 4110 + 36;
            int Y(int y) => y - 500 + 40;
            Vector2 Feet(float x, float y) => new Vector2((x - 4110 + 36) * 16f, (y - 500 + 40) * 16f);
            bool fixedGoal = trip == "move_to" || trip == "move-field";
            bool walking = trip == "walk" || trip == "walk-field";
            bool rod = !fixedGoal && !walking;
            bool fieldEquipment = trip == "rod-field" || trip == "walk-field" || trip == "move-field";
            bool holdAir = rod && trip != "rod";
            Vector2 centralGround = Feet(4202.5f, 563), rightGround = Feet(4252.5f, 563);
            Vector2 bodyStart = outbound ? centralGround : Feet(4253.5f, 550);
            Vector2 ownerStart = fixedGoal ? outbound ? rightGround : centralGround : outbound ? centralGround : Feet(4252f, 550);
            Vector2 target = rod ? outbound ? Feet(4249.5f, 547.5f) : Feet(4202.5f, 552) : outbound ? rightGround : centralGround;
            Vector2 ownerRodTarget = fixedGoal ? outbound ? centralGround : rightGround : target;
            var slot = new Rectangle(X(4227) * 16, Y(555) * 16, 3 * 16, 4 * 16);
            var mouth = new Rectangle(X(4230) * 16, Y(555) * 16, 16, 4 * 16);
            void Terrain()
            {
                foreach (string row in rows)
                {
                    string[] field = row.Split(',');
                    int Value(int i) => int.Parse(field[i], CultureInfo.InvariantCulture);
                    var tile = Main.tile[X(Value(0)), Y(Value(1))];
                    int type = Value(2), shape = Value(3), wire = Value(9), extra = Value(10), visual = Value(11);
                    tile.active(type >= 0);
                    if (type >= 0)
                    {
                        tile.type = (ushort)type;
                        tile.frameX = (short)Value(4);
                        tile.frameY = (short)Value(5);
                        tile.halfBrick(shape == 1);
                        if (shape > 1) tile.slope((byte)(shape - 1));
                    }
                    tile.wall = (ushort)Value(6);
                    tile.liquid = (byte)Value(7);
                    if (tile.liquid != 0)
                        tile.liquidType((extra & 128) != 0 ? LiquidID.Shimmer : (Value(8) >> 3 & 3) - 1);
                    tile.wire((wire & 2) != 0);
                    tile.wire2((wire & 4) != 0);
                    tile.wire3((wire & 8) != 0);
                    tile.wire4((extra & 32) != 0);
                    tile.actuator((extra & 2) != 0);
                    tile.inActive((extra & 4) != 0);
                    tile.invisibleBlock((visual & 2) != 0);
                    tile.invisibleWall((visual & 4) != 0);
                    tile.fullbrightBlock((visual & 8) != 0);
                    tile.fullbrightWall((visual & 16) != 0);
                    tile.color((byte)Value(12));
                    tile.wallColor((byte)Value(13));
                }
                bool PocketWood(int x, int y, int slope = 0)
                {
                    var tile = Main.tile[X(x), Y(y)];
                    return tile.active() && !tile.inActive() && !tile.actuator() && tile.type == TileID.WoodBlock &&
                        !tile.halfBrick() && tile.slope() == slope;
                }
                bool closedBoundaries = true;
                for (int x = 4226; x <= 4230; x++) closedBoundaries &= PocketWood(x, 554) && PocketWood(x, 559);
                for (int y = 555; y <= 558; y++) closedBoundaries &= PocketWood(4226, y);
                Require(Main.tile[X(4202), Y(539)].active() && Main.tile[X(4202), Y(539)].type == TileID.Platforms &&
                    closedBoundaries && PocketWood(4230, 555, 3) && PocketWood(4230, 558, 1) &&
                    !Main.tile[X(4230), Y(556)].active() && !Main.tile[X(4230), Y(557)].active(),
                    "the unmodified crop preserves the photograph's roof and pocket with three solid sides and one sloped mouth");
            }
            if (trip.StartsWith("slot-", StringComparison.Ordinal))
            {
                R5OriginalPocket(context, host, profiles, human, trip, centralGround, Feet(4228.5f, 559),
                    new Rectangle(X(4230) * 16, Y(555) * 16, 16, 4 * 16), Terrain);
                return;
            }
            if (trip == "rod" && !outbound)
            {
                using (var manual = new NativeFollowWorld(context, host, profiles, human, "r5-base-native-rise", centralGround, centralGround,
                    Terrain, worldWidth: 320))
                {
                    manual.Recall();
                    int reached = -1;
                    for (int frame = 0; frame < 300 && reached < 0; frame++)
                    {
                        manual.Step(jump: human.releaseJump || human.jump > 0);
                        if (OnFloor(human, Y(554))) reached = frame;
                    }
                    Console.WriteLine($"R5 base ordinary native central climb reached={reached} feet={human.Bottom}/{human.velocity}");
                    Require(reached >= 0 && manual.NativeRelocations == 0, "the original default body can climb the saved center platforms from ground to the receiving deck");
                }
            }
            using (var run = new NativeFollowWorld(context, host, profiles, human, $"r5-{trip}-{outbound}", bodyStart, ownerStart,
                Terrain, worldWidth: 320))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                int ownerSelected = human.selectedItem, priorGameMode = Main.GameMode;
                var savedItem = human.inventory[ownerSelected];
                int stable = 0, nativeRod = -1, firstEntry = -1, firstSlot = -1, airborneOwner = 0;
                long firstAction = 0, lastAction = 0;
                int traceCount = 0, lastFailures = 0;
                bool opposite = false, falseSuccess = false;
                int firstReceived = -1, firstMouth = -1, mouthPressure = 0, longestMouthPressure = 0;
                int stillAfterWarp = 0, longestStillAfterWarp = 0;
                Vector2 receivedOwner = default, receivedBody = default;
                int continuation = outbound ? 1 : -1;
                var slopedMouthAir = new List<Rectangle>();
                for (int y = mouth.Top; y < mouth.Bottom; y++)
                for (int x = mouth.Left; x < mouth.Right; x++)
                    if (!Collision.IsWorldPointSolid(new Vector2(x + .5f, y + .5f), treatPlatformsAsNonSolid: true))
                        slopedMouthAir.Add(new Rectangle(x, y, 1, 1));
                try
                {
                    Require(!(bool)Get(Get(run.Actor, "Preferences"), "AutoTeleportEnabled"),
                        "saved-base route must not spend an automatic Wormhole Potion");
                    if (holdAir)
                    {
                        human.mount.SetMount(MountID.WitchBroom, human);
                        human.Bottom = ownerStart;
                    }
                    if (trip == "rod-wings") body.armor[3] = new Item(ItemID.WingsSolar);
                    if (fieldEquipment)
                    {
                        Main.GameMode = 2; // Saved world's native Master mode.
                        R5SavedKit(body);
                    }
                    if (trip == "rod-mount")
                    {
                        body.inventory[24] = new Item(ItemID.WitchBroom);
                        body.mount.SetMount(MountID.WitchBroom, body);
                        body.Bottom = bodyStart;
                    }
                    if (rod || fixedGoal)
                    {
                        human.inventory[ownerSelected] = new Item(ItemID.RodOfHarmony);
                        human.itemAnimation = human.itemTime = 0;
                    }
                    var task = fixedGoal ? R5SubmitMove(host, run.Actor, human) : null;
                    Console.WriteLine($"R5 base setup trip={trip} outbound={outbound} owner={human.Bottom} body={body.Bottom}/{body.width}x{body.height} target={target}");
                    for (int frame = 0; frame < 1500 && (stable < 12 || fixedGoal && firstReceived < 0); frame++)
                    {
                        Vector2 before = body.position;
                        int direction = !fixedGoal && firstReceived >= 0
                            ? NativeAxisTo(human, receivedOwner.X + continuation * (outbound ? 88f : 64f))
                            : walking && (outbound || OnFloor(human, Y(563))) ? NativeAxisTo(human, target.X) : 0;
                        Vector2? aim = (rod || fixedGoal) && frame >= 4 && frame <= 8 && run.NativeRelocations == 0
                            ? ownerRodTarget : (Vector2?)null;
                        run.Step(direction, rodTarget: aim);
                        R5TraceFailure(nav, frame, $"base-{trip}-{outbound}", ref lastFailures);
                        if (fieldEquipment && frame == 1)
                            Require(body.empressBrooch && body.wingsLogic > 0 && body.wingsLogic == body.armor[9].wingSlot,
                                "the native equipment update activates the actual flight booster and Starboard");
                        if (nativeRod < 0 && run.NativeRelocations != 0 && Math.Abs(human.Bottom.X - ownerRodTarget.X) <= 4f) nativeRod = frame;
                        if (holdAir && nativeRod >= 0 && Math.Abs(human.Bottom.Y - target.Y) <= 16f && !OnFloor(human, Y(563))) airborneOwner++;
                        if (firstSlot < 0 && R5SweptInto(before, body.position, body.width, body.height, slot)) firstSlot = frame;
                        if (firstMouth < 0 && slopedMouthAir.Exists(cell => R5SweptInto(before, body.position, body.width, body.height, cell)))
                            firstMouth = frame;
                        // Compare the full photographed opening and the actual
                        // directed input, speed, and sweep at its exterior lip.
                        bool touchesMouthHeight = body.Bottom.Y > mouth.Top && body.Top.Y < mouth.Bottom;
                        float exteriorGap = body.Left.X - mouth.Right;
                        bool pressesMouth = touchesMouthHeight && exteriorGap >= -.1f && exteriorGap <= 3f &&
                            body.controlLeft && Math.Abs(body.position.X - before.X) <= .15f &&
                            Math.Abs(body.velocity.X) <= .15f && Math.Abs(body.velocity.Y) <= .5f;
                        mouthPressure = pressesMouth ? mouthPressure + 1 : 0;
                        longestMouthPressure = Math.Max(longestMouthPressure, mouthPressure);
                        if (trip == "rod-mount" && nativeRod >= 0 && firstReceived < 0)
                        {
                            bool waitingWithoutMovement = !body.controlLeft && !body.controlRight &&
                                !body.controlJump && !body.controlDown && Vector2.DistanceSquared(body.position, before) <= .15f * .15f;
                            stillAfterWarp = waitingWithoutMovement ? stillAfterWarp + 1 : 0;
                            longestStillAfterWarp = Math.Max(longestStillAfterWarp, stillAfterWarp);
                        }
                        bool rightSide = body.Left.X > X(4247) * 16;
                        bool inside = body.Right.X < X(4225) * 16 && body.Left.X > X(4180) * 16;
                        bool receivingSide = outbound ? rightSide : inside;
                        if (firstEntry < 0 && (outbound ? rightSide : inside)) firstEntry = frame;
                        opposite |= outbound ? body.controlLeft : body.controlRight;
                        string state = R5MoveState(host, run.Actor, task);
                        int receivingFloor = Y(rod && !outbound ? 554 : 563);
                        bool slow = Math.Abs(body.velocity.X) <= 1.5f && Math.Abs(body.velocity.Y) <= 1.5f;
                        bool bodyClear = !Collision.SolidCollision(body.position, body.width, body.height);
                        bool nativeSupport =
                            Collision.TileCollision(body.position, new Vector2(0, 1), body.width, body.height, false, false).Y < .5f;
                        bool contact = bodyClear && slow && (holdAir
                            ? nativeRod >= 0 && !nativeSupport && Math.Abs(body.Bottom.Y - human.Bottom.Y) <= 12f &&
                                Math.Abs(human.Bottom.Y - target.Y) <= 16f
                            : nativeSupport && OnFloor(body, receivingFloor) && OnFloor(human, receivingFloor) && Math.Abs(body.Bottom.Y - human.Bottom.Y) < 3f);
                        bool fixedStand = receivingSide && Math.Abs(body.Bottom.X - target.X) <= body.width &&
                            OnFloor(body, Y(563)) && Math.Abs(body.velocity.X) <= .5f && Math.Abs(body.velocity.Y) <= .5f &&
                            !Collision.SolidCollision(body.position, body.width, body.height) &&
                            Collision.TileCollision(body.position, new Vector2(0, 1), body.width, body.height, false, false).Y < .5f;
                        bool followedAfterReceipt = firstReceived < 0 ||
                            (human.Bottom.X - receivedOwner.X) * continuation >= 24f &&
                            (body.Bottom.X - receivedBody.X) * continuation >= 8f;
                        bool there = receivingSide && (fixedGoal ? fixedStand && nativeRod >= 0 :
                            contact && followedAfterReceipt && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing);
                        stable = there ? Math.Min(12, stable + 1) : 0;
                        if (fixedGoal && state == "succeeded" && firstReceived < 0)
                        {
                            firstReceived = frame;
                            falseSuccess = stable < 12;
                        }
                        if (!fixedGoal && stable == 12 && firstReceived < 0)
                        {
                            firstReceived = frame;
                            receivedOwner = human.Bottom;
                            receivedBody = body.Bottom;
                            stable = 0;
                        }
                        long id = (long)Get(nav, "ActionId");
                        bool first = firstAction == 0 && id != 0;
                        if (first) firstAction = id;
                        if (frame == 0 || first || frame == nativeRod || frame == firstEntry || frame == firstSlot ||
                            frame == 180 || frame == 500 || frame == 1499 || stable == 12 || id != lastAction && traceCount < 22)
                        {
                            Console.WriteLine($"R5 base trip={trip} outbound={outbound} tick={frame} owner={human.Bottom}/{human.velocity} " +
                                $"body={body.Bottom}/{body.velocity} LRJD={body.controlLeft}/{body.controlRight}/{body.controlJump}/{body.controlDown} " +
                                $"query={Get(nav, "QueryStatus")} generation={Get(nav, "QueryGeneration")} expansions={Get(nav, "AStarWork")} " +
                                $"act={RouteStep(run.Actor)} task={state} {RouteTrace(nav)}");
                            traceCount++;
                        }
                        lastAction = id;
                    }
                }
                finally
                {
                    if (holdAir) human.mount.Dismount(human);
                    Main.GameMode = priorGameMode;
                    human.inventory[ownerSelected] = savedItem;
                    int chaos = human.FindBuffIndex(BuffID.ChaosState);
                    if (chaos >= 0) human.DelBuff(chaos);
                }
                Console.WriteLine($"R5 base trip={trip} outbound={outbound} rod={nativeRod} airOwnerFrames={airborneOwner} entry={firstEntry} " +
                    $"slot={firstSlot} mouth={firstMouth} mouthPressureMax={longestMouthPressure} autoWormhole=false opposite={opposite} firstReceived={firstReceived} stable={stable} falseSuccess={falseSuccess} relocations={run.NativeRelocations} longestStillAfterWarp={longestStillAfterWarp}");
                Require(run.NativeRelocations == (rod || fixedGoal ? 1 : 0) && (!(rod || fixedGoal) || nativeRod >= 0) &&
                    firstEntry >= 0 && firstSlot < 0 && firstMouth < 0 && stable == 12 && !falseSuccess &&
                    (!holdAir || airborneOwner >= 12) && firstReceived >= 0,
                    $"the companion traverses the saved base on its own from the original {trip} start and reaches the requested side without entering the pocket ({outbound})");
                if (trip == "rod-mount")
                    Require(longestStillAfterWarp <= 300,
                        "ordinary mounted Follow does not pause for over 300 native frames before resuming the legal path");
            }
        }
    }
}
