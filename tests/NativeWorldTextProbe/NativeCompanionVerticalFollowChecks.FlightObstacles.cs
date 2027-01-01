using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void FlightObstacles(object context, object host, object profiles, Player human)
        {
            bool passed = true;
            foreach (string mode in new[] { "wall", "snow", "ufo", "wing", "far", "blocked", "lava", "brake", "wing-brake" })
                passed &= FlightRidge(context, host, profiles, human, mode);
            passed &= WestboundRendezvous(context, host, profiles, human);
            passed &= InterruptedRide(context, host, profiles, human);
            // The two wider fixtures changed the active world's zone
            // lease. Let the default room acquire its own before painting.
            EnsureNavigationWorld(host);
            foreach (string mode in new[] { "same", "above", "inside", "low", "forbidden" })
                passed &= HoverUnderLintel(context, host, profiles, human, mode);
            foreach (string mode in new[] { "low", "forbidden", "sealed", "stacked", "return", "approach", "narrow-exit" })
                passed &= BypassBlockedDoor(context, host, profiles, human, mode);
            Require(passed, "real obstacle flight, legal doorway alignment and negative controls");
        }

        private static bool BypassBlockedDoor(object context, object host, object profiles, Player human, string mode)
        {
            const int door = 84, floor = 89;
            bool under = mode == "forbidden", sealedRoom = mode == "sealed", stacked = mode == "stacked";
            bool returning = mode == "return", approach = mode == "approach", narrowExit = mode == "narrow-exit";
            int side = under ? -1 : 1;
            var start = new Vector2(RoomX(door - side * (approach || stacked ? 10 : 3)), floor * 16 - 5);
            var goal = new Vector2(RoomX(door + side * 21), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "bypass-" + mode, start, goal, () =>
            {
                for (int i = 0; i < 3; i++) BroomDoorTile(door, floor - 3 + i, TileID.ClosedDoor, i * 18);
                if (under)
                {
                    // A tall wall competes for the same budget. Only the
                    // tunnel below the forbidden threshold connects the rooms.
                    for (int y = floor - 4; y >= floor - 42; y--) Fill(door, door, y, TileID.Stone);
                    Fill(door - 5, door, floor, TileID.Stone);
                    Fill(34, door - 8, floor, TileID.Stone);
                    Fill(34, 126, floor + 6, TileID.Stone);
                }
                else
                {
                    Fill(34, 126, floor, TileID.Stone);
                    Fill(stacked ? door : sealedRoom ? 34 : door - 5, door + 3, floor - 4, TileID.Stone);
                    Fill(door + 2, door + 4, floor - 3, TileID.Stone);
                    // Leaving the broom on ordinary follow at the lip of
                    // this two-tile exit lets it fly over the only way down.
                    if (narrowExit)
                    {
                        Fill(door + 4, door + 4, floor - 4, TileID.Stone);
                        Fill(door + 7, 126, floor - 4, TileID.Stone);
                    }
                    if (approach || stacked) Fill(34, door - 8, floor - 4, TileID.Stone);
                    if (stacked)
                    {
                        Fill(34, 126, floor - 8, TileID.Stone);
                        for (int i = 0; i < 3; i++) BroomDoorTile(door, floor - 7 + i, TileID.ClosedDoor, i * 18);
                    }
                }
            }))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                body.miscEquips[3] = new Item(ItemID.WitchBroom);
                body.mount.SetMount(MountID.WitchBroom, body);
                body.Bottom = start;
                var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
                var original = zones.GetValue(null);
                try
                {
                    if (under) PublishZone(host, door - 4, floor - 3, door - 1, floor - 1, "Move");
                    int turn = -1, crossed = -1, stable = 0, peak = 0, probes = 0, closed = -1;
                    bool clearedExit = false;
                    float speed = 0;
                    for (int i = 0; i < 540 && stable < 24; i++)
                    {
                        // The initial body spans three columns. Opening
                        // just two requires realigning before the ascent.
                        if (sealedRoom && i == 180)
                            for (int x = door - 7; x < door - 5; x++) Main.tile[x, floor - 4].active(false);
                        // Move the target to the approach side mid-climb.
                        // The companion must abandon the old crossing.
                        if (returning && turn >= 0 && body.Bottom.Y < (floor - 2) * 16 && human.Center.X > door * 16)
                            human.Bottom = new Vector2(RoomX(door - 23), floor * 16);
                        run.Step();
                        int work = (int)Get(nav, "ExitCells");
                        peak = Math.Max(peak, work);
                        if (sealedRoom && i < 180)
                        {
                            if (work > 0) probes++;
                            if (Vector2.DistanceSquared(start, body.Bottom) > 4 || !body.mount.Active) return false;
                        }
                        if (Main.tile[door, floor - 2].type != TileID.ClosedDoor ||
                            under && body.Left.X < door * 16 && body.Right.X > (door - 4) * 16 &&
                            body.Bottom.Y > (floor - 3) * 16 && body.Top.Y < floor * 16) return false;
                        // Ride in at native speed. A collision with the
                        // rejected leaf must not stand in for braking.
                        if ((approach || stacked) && body.Bottom.Y > (floor - 3) * 16 && crossed < 0)
                        {
                            speed = Math.Max(speed, body.velocity.X);
                            if (body.Right.X >= door * 16 || !body.mount.Active) return false;
                        }
                        if (approach)
                        {
                            if (turn < 0 && body.Bottom.Y <= (floor - 4) * 16) turn = i;
                        }
                        else if (stacked)
                        {
                            bool open = Main.tile[door, floor - 6].type == TileID.OpenDoor;
                            if (turn < 0 && open) turn = i;
                            if (closed < 0 && !open && turn >= 0) closed = i;
                        }
                        else if (turn < 0 && (under ? body.Top.Y >= (floor + 1) * 16 : body.Right.X <= (door - 5) * 16)) turn = i;
                        if (crossed < 0 && (under ? body.Right.X <= door * 16 : body.Left.X >= (door + 1) * 16))
                        {
                            if (!body.mount.Active || (under ? body.Top.Y < (floor + 1) * 16 : body.Bottom.Y > (floor - 4) * 16))
                                return false;
                            crossed = i;
                        }
                        if (narrowExit && crossed >= 0 && body.Top.Y >= (floor - 3) * 16 &&
                            body.Left.X >= (door + 5) * 16 && body.Right.X <= (door + 7) * 16) clearedExit = true;
                        stable = OnFloor(body, floor) && Math.Abs(body.Center.X - human.Center.X) <= OrdinaryFollowSpacing &&
                            !body.mount.Active && Math.Abs(body.velocity.X) < .1f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"BYPASS {mode} turn={turn} crossed={crossed} closed={closed} speed={speed} stable={stable} peak={peak} retries={probes} feet={body.Bottom} travel={run.NativeRelocations}");
                    bool reached = returning ? human.Center.X < door * 16 && crossed < 0 : crossed > turn;
                    return turn >= (sealedRoom ? 180 : 0) && reached && (!stacked || closed >= crossed) && stable == 24 && peak <= 512 &&
                        (!narrowExit || clearedExit) && (!sealedRoom || probes > 0 && probes <= 4) && (!(approach || stacked) || speed > 3f) &&
                        run.NativeRelocations == 0 && !body.dead;
                }
                finally { zones.SetValue(null, original); }
            }
        }

        private static bool FlightRidge(object context, object host, object profiles, Player human, string mode)
        {
            const int floor = 97, wall = 67;
            bool ufo = mode == "ufo", lava = mode == "lava";
            bool coast = mode == "brake" || mode == "wing-brake";
            bool far = mode == "far", wing = mode == "wing" || mode == "wing-brake";
            bool eave = mode == "snow" || lava || coast, blocked = mode == "blocked";
            // The nearest usable takeoff column clears the lip, with
            // another fourteen pixels between the body and the lava.
            int lip = lava ? 3 : coast && wing ? 4 : 2;
            int pool = wall - (coast ? lip + 4 : 4);
            int goal = far ? 650 : 105;
            int start = far ? 46 : eave ? wall - 2 : wall - 3;
            int height = eave ? 10 : 8;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "ridge-" + mode,
                new Vector2(RoomX(start), floor * 16), new Vector2(RoomX(goal), (floor + (eave ? 4 : 0)) * 16), () =>
                {
                    Fill(15, goal + 24, floor, TileID.Stone);
                    if (eave)
                    {
                        for (int x = wall + 8; x <= goal + 24; x++) Main.tile[x, floor].active(false);
                        Fill(wall + 8, goal + 24, floor + 4, TileID.Stone);
                        Fill(wall - lip, wall + 2, floor - height, TileID.SnowBlock);
                        if (lava || coast)
                            for (int y = floor - 6; y < floor; y++)
                            {
                                var tile = Main.tile[pool, y];
                                tile.liquid = 255;
                                tile.lava(true);
                            }
                        for (int y = 1; y < 7; y++) PlaceFixtureTile(wall - 2, floor - height - y, TileID.Trees);
                    }
                    for (int y = 1; y <= height; y++) Fill(wall, wall + 2, floor - y, TileID.Stone);
                    if (far)
                        for (int y = 1; y <= 21; y++) Fill(345, 353, floor - y, TileID.Stone);
                    if (blocked) Fill(15, goal + 24, floor - height - 1, TileID.Stone);
                }, worldWidth: far ? 720 : Width))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                if (!wing) body.miscEquips[3] = new Item(ufo ? ItemID.CosmicCarKey : ItemID.WitchBroom);
                if (wing || far) body.armor[3] = new Item(Starboard);
                var hook = new Item(ItemID.GrapplingHook);
                bool prior = Main.projHook[hook.shoot];
                try
                {
                    Main.projHook[hook.shoot] = ContentSamples.ProjectilesByType[hook.shoot].aiStyle == 7;
                    body.miscEquips[4] = hook;
                    int reversed = 0, last = 1, peak = 0, total = 0, ticks = 0, stalls = 0, longest = 0;
                    bool retreat = false, lifted = false, crossed = false, settled = false, used = false;
                    float high = body.Bottom.Y;
                    for (int i = 0; i < (far ? 1750 : 420); i++)
                    {
                        run.Step();
                        ticks++;
                        int work = (int)Get(nav, "ExitCells");
                        total += work;
                        peak = Math.Max(peak, work);
                        if (body.Center.X < human.Center.X - 140)
                        {
                            if (body.direction != last) reversed++;
                            last = body.direction;
                            stalls = body.velocity.LengthSquared() < .01f ? stalls + 1 : 0;
                            longest = Math.Max(longest, stalls);
                        }
                        if (body.controlLeft && body.Center.X < RoomX(start)) retreat = true;
                        if ((lava || coast) && (body.lavaWet || body.Left.X < (pool + 1) * 16))
                        {
                            Console.WriteLine($"RIDGE HAZARD {mode} tick={i} feet={body.Bottom} left={body.Left.X} edge={(pool + 1) * 16} v={body.velocity} mount={body.mount.Active} wet={body.lavaWet}");
                            return false;
                        }
                        if ((body.controlJump || body.controlUp) && body.velocity.Y < -.1f) lifted = true;
                        if ((wing || far) && body.wingTime > 0 && body.wingTime < body.wingTimeMax ||
                            body.mount.Active && body.mount.Type == (ufo ? MountID.UFO : MountID.WitchBroom)) used = true;
                        high = Math.Min(high, body.Bottom.Y);
                        if (body.Left.X > (far ? 354 : wall + 3) * 16) crossed = true;
                        if (Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing && OnFloor(body, eave ? floor + 4 : floor) &&
                            Math.Abs(body.velocity.X) < .1f && !body.mount.Active) { settled = true; break; }
                    }
                    Console.WriteLine($"FLIGHT {mode} reverse={reversed} idle={longest} retreat={retreat} up={lifted} high={high} used={used} crossed={crossed} settled={settled} feet={body.Bottom} goal={human.Bottom} cells={peak}/{total}/{ticks} travel={run.NativeRelocations}");
                    // Each isolated ridge may require one retreat and one return.
                    // A full second at rest on this open approach has no native cause.
                    return run.NativeRelocations == 0 && !body.dead && peak <= 512 &&
                        (blocked || lava ? !crossed && body.Right.X <= wall * 16 : lifted && used && crossed && settled &&
                        (!eave || retreat) && longest < 60 && reversed <= 2 * (far ? 2 : 1));
                }
                finally { Main.projHook[hook.shoot] = prior; }
            }
        }

        // Mirror the long approach. Both characters keep updating when
        // the owner takes off, passes the companion and lands on its right.
        private static bool WestboundRendezvous(object context, object host, object profiles, Player human)
        {
            const int floor = 109, west = 80, east = 3680;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "west-meet",
                new Vector2(RoomX(east), floor * 16), new Vector2(RoomX(west), floor * 16), () =>
                {
                    Fill(24, east + 32, floor, TileID.Stone);
                    for (int x = 420; x <= 3420; x += 500)
                    {
                        int height = 8 + x % 13;
                        for (int y = 1; y <= height; y++)
                            Fill(x - height + y, x + (x % 1000 == 420 ? height - y : 5), floor - y, TileID.SnowBlock);
                    }
                }, worldWidth: east + 80))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                body.armor[3] = new Item(Starboard);
                body.miscEquips[3] = new Item(ItemID.WitchBroom);
                body.miscEquips[4] = new Item(ItemID.GrapplingHook);
                var hook = body.miscEquips[4];
                bool prior = Main.projHook[hook.shoot];
                bool stair = human.stairFall;
                try
                {
                    Main.projHook[hook.shoot] = ContentSamples.ProjectilesByType[hook.shoot].aiStyle == 7;
                    int launched = -1, passed = -1, right = -1, stable = 0, peak = 0, turns = 0, last = 0;
                    int longest = 0, idle = 0, airborne = 0, broom = 0;
                    for (int tick = 0; tick < 9600 && stable < 24; tick++)
                    {
                        if (launched < 0 && body.Center.X < RoomX(245))
                        {
                            human.mount.SetMount(MountID.WitchBroom, human);
                            launched = tick;
                        }
                        if (passed >= 0 && tick == passed + 75) human.mount.Dismount(human);
                        run.Step(launched >= 0 && (passed < 0 || tick < passed + 75) ? 1 : 0,
                            jump: launched >= 0 && tick == launched, up: launched >= 0 && tick < launched + 33);
                        peak = Math.Max(peak, (int)Get(nav, "ExitCells"));
                        if (body.mount.Active && body.mount.Type == MountID.WitchBroom) broom++;
                        if (launched < 0)
                        {
                            if (last != 0 && body.direction != last) turns++;
                            last = body.direction;
                        }
                        if (launched >= 0 && human.Bottom.Y < (floor - 5) * 16) airborne++;
                        if (passed < 0 && human.Center.X > body.Center.X) passed = tick;
                        if (passed >= 0 && body.controlRight && body.velocity.X > 0 && right < 0) right = tick;
                        idle = Math.Abs(human.Center.X - body.Center.X) > 140 &&
                            body.velocity.LengthSquared() < .01f ? idle + 1 : 0;
                        longest = Math.Max(longest, idle);
                        stable = passed >= 0 && tick > passed + 75 && OnFloor(human, floor) && OnFloor(body, floor) &&
                            Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) < .1f && !body.mount.Active ? stable + 1 : 0;
                        if (idle == 180) break;
                    }
                    Console.WriteLine($"WEST launch={launched} pass={passed} resumed={right} air={airborne} broom={broom} turns={turns} idle={longest} stable={stable} cells={peak} feet={body.Bottom}/{body.velocity} goal={human.Bottom} landing={Get(MotionProbe(nav), "landingRide")} relocations={run.NativeRelocations}");
                    return launched >= 0 && passed > launched && right >= passed && airborne > 0 && broom > 0 &&
                        stable >= 24 && longest < 60 && peak <= 512 && turns <= 2 * 7 && run.NativeRelocations == 0 && !body.dead;
                }
                finally
                {
                    if (human.mount.Active) human.mount.Dismount(human);
                    human.stairFall = stair;
                    Main.projHook[hook.shoot] = prior;
                }
            }
        }

        // Trigger an actual landing attempt under a low overhang, then
        // move the airborne owner across the shaft before reaching ground.
        // A second departure starts with both players standing on the floor.
        private static bool InterruptedRide(object context, object host, object profiles, Player human)
        {
            const int floor = 107;
            var start = new Vector2(RoomX(74), (floor - 24) * 16);
            var goal = new Vector2(RoomX(70), (floor - 33) * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "ride-turn",
                start, goal, () =>
                {
                    Fill(20, 190, floor, TileID.Stone);
                    Fill(72, 76, floor - 28, TileID.Stone);
                }, worldWidth: 240))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                bool stair = human.stairFall;
                try
                {
                    human.mount.SetMount(MountID.WitchBroom, human);
                    body.miscEquips[3] = new Item(ItemID.WitchBroom);
                    body.mount.SetMount(MountID.WitchBroom, body);
                    int down = -1, resumed = -1, landed = -1, again = -1, stable = 0;
                    for (int tick = 0; tick < 780 && stable < 24; tick++)
                    {
                        bool returning = landed >= 0 && tick > landed + 12;
                        bool descent = tick >= 112 && !OnFloor(human, floor);
                        if (tick > 112 && human.mount.Active && !descent) human.mount.Dismount(human);
                        run.Step(tick < 95 ? 1 : returning && tick < landed + 145 ? -1 : 0, down: descent);
                        bool landing = (bool)Get(MotionProbe(nav), "landingRide");
                        if (landing && down < 0 && body.controlDown) down = tick;
                        if (down >= 0 && resumed < 0 && !landing && body.controlRight && body.Bottom.Y < floor * 16 - 32)
                            resumed = tick;
                        bool ground = OnFloor(body, floor) && OnFloor(human, floor) &&
                            Math.Abs(body.Center.X - human.Center.X) <= OrdinaryFollowSpacing;
                        if (landed < 0 && ground) landed = tick;
                        if (returning && body.controlLeft && again < 0) again = tick;
                        stable = returning && tick > landed + 145 && ground && Math.Abs(body.velocity.X) < .1f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"RIDE interrupted={down} resumed={resumed} landed={landed} again={again} stable={stable} feet={body.Bottom} owner={human.Bottom} relocations={run.NativeRelocations}");
                    return down >= 0 && resumed > down && resumed < 112 && resumed < landed && again > landed && stable >= 24 &&
                        run.NativeRelocations == 0 && !body.dead;
                }
                finally
                {
                    if (human.mount.Active) human.mount.Dismount(human);
                    human.stairFall = stair;
                }
            }
        }

        private static bool HoverUnderLintel(object context, object host, object profiles, Player human, string mode)
        {
            const int floor = 90, door = 87;
            bool low = mode == "low", forbidden = mode == "forbidden", inside = mode == "inside";
            var start = new Vector2((door + 2) * 16 + (inside ? 1 : 15), floor * 16 - 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "eave-" + mode,
                start, new Vector2(RoomX(62), (mode == "same" ? floor : floor - 12) * 16), () =>
                {
                    Fill(40, 126, floor, TileID.Stone);
                    Fill(40, door, floor - 4, TileID.Stone);
                    Fill(door, 126, floor - 7, TileID.Stone);
                    Fill(door, door + 1, floor - 5, TileID.Stone);
                    Fill(door, door + 2, floor - 6, TileID.Stone);
                    if (mode != "same") Fill(43, door - 9, floor - 12, TileID.Stone);
                    if (low) Fill(door - 4, door - 2, floor - 3, TileID.Stone);
                    for (int row = 0; row < 3; row++) BroomDoorTile(door, floor - 3 + row, TileID.ClosedDoor, row * 18);
                }))
            {
                var body = run.Body;
                body.miscEquips[3] = new Item(ItemID.WitchBroom);
                body.mount.SetMount(MountID.WitchBroom, body);
                body.Bottom = start;
                var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
                var original = zones.GetValue(null);
                try
                {
                    PublishZone(host, door - 4, floor - 6, forbidden ? door - 1 : door + 1, floor - (forbidden ? 1 : 4), "Move");
                    var published = zones.GetValue(null);
                    int lowered = -1, opened = -1, crossed = -1, closed = -1;
                    bool clear = !inside, reentered = false;
                    for (int i = 0; i < 200; i++)
                    {
                        run.Step();
                        Require(ReferenceEquals(zones.GetValue(null), published), "the lintel restriction stays active during the actual passage");
                        if (lowered < 0 && body.controlDown && body.Bottom.Y > start.Y) lowered = i;
                        bool overlap = body.Left.X < (forbidden ? door : door + 2) * 16 && body.Right.X > (door - 4) * 16 &&
                            body.Top.Y < (floor - (forbidden ? 0 : 3)) * 16 && body.Bottom.Y > (floor - 6) * 16;
                        if (overlap && clear) reentered = true;
                        clear |= !overlap;
                        bool open = Main.tile[door, floor - 2].type == TileID.OpenDoor;
                        if (opened < 0 && open) opened = i;
                        if (crossed < 0 && body.Right.X <= door * 16) crossed = i;
                        if (opened >= 0 && !open) { closed = i; break; }
                    }
                    Console.WriteLine($"LINTEL {mode} down={lowered} open={opened} cross={crossed} closed={closed} returned={reentered} mounted={body.mount.Active} feet={body.Bottom} travel={run.NativeRelocations}");
                    return run.NativeRelocations == 0 && !reentered && body.mount.Active &&
                        (low || forbidden ? opened < 0 && crossed < 0 :
                        lowered >= 0 && opened > lowered && crossed > opened && closed >= crossed);
                }
                finally { zones.SetValue(null, original); }
            }
        }
    }
}
