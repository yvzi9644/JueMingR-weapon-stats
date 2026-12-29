using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static bool AdvanceFollowHook(object mobility, Player body)
        {
            if (!(GetOptional(mobility, "Hook") is Projectile projectile) || !projectile.active) return false;
            Require(projectile.owner == body.whoAmI, "climb advances only the companion's own native projectile");
            bool attached = projectile.ai[0] == 2;
            int prior = Main.ProjectileUpdateLoopIndex;
            try { Main.ProjectileUpdateLoopIndex = projectile.whoAmI; projectile.Update(projectile.whoAmI); }
            finally { Main.ProjectileUpdateLoopIndex = prior; }
            return !attached && projectile.ai[0] == 2;
        }

        private static void FollowDetours(object context, object host, object profiles, Player human)
        {
            // This real reply catches the actor accelerating away from
            // the doorway. A jump onto its roof cannot reach the inlet.
            LowerRoom(context, host, profiles, human, true, false, narrow: true, late: true, releaseAt: 7);
            BorderOpenings(context, host, profiles, human);
            var hook = new Item(ItemID.GrapplingHook);
            bool previous = Main.projHook[hook.shoot];
            try
            {
                Main.projHook[hook.shoot] = ContentSamples.ProjectilesByType[hook.shoot].aiStyle == 7;
                bool success = Run("outer-drop", false, false, false);
                success &= Run("upper-shaft", true, false, false);
                success &= Run("missing-deck", true, false, true);
                success &= Run("new-hook", false, true, false);
                success &= Run("broom-shaft", true, false, false, broom: true);
                success &= Run("restore-broom", true, false, false, broom: true, keepHook: true);
                success &= OffsetRooms(context, host, profiles, human);
                success &= HookApproach(context, host, profiles, human, false);
                success &= HookApproach(context, host, profiles, human, true);
                success &= HookApproach(context, host, profiles, human, true, alternate: true);
                Require(success, "ordinary Follow turns at the distant entrance, climbs intermediate decks and re-evaluates new equipment");
            }
            finally
            {
                Main.projHook[hook.shoot] = previous;
                // The larger native worlds changed the zone lease. Restore
                // the default world's lease before the next fixture captures.
                EnsureNavigationWorld(host);
            }

            bool Run(string name, bool climbing, bool wall, bool missing, bool broom = false, bool keepHook = false)
            {
                const int roof = 75, middle = 85, lower = 95, mouth = 130;
                int start = climbing ? 88 : 44;
                int goal = climbing ? 67 : wall ? 77 : 96;
                int level = climbing || wall ? roof : middle;
                int first = climbing ? lower : roof;
                using (var run = new NativeFollowWorld(context, host, profiles, human, name,
                    new Vector2(RoomX(start), first * 16), new Vector2(RoomX(goal), level * 16), () =>
                    {
                        if (wall)
                        {
                            Fill(12, 146, roof, TileID.Stone);
                            for (int y = roof - 8; y < roof; y++) Fill(46, 46, y, TileID.Stone);
                            return;
                        }
                        Fill(10, mouth - 1, roof, TileID.Stone);
                        Fill(mouth + 6, 155, roof, TileID.Stone);
                        Fill(10, mouth - 1, middle, TileID.Stone);
                        Fill(mouth + 6, 155, middle, TileID.Stone);
                        if (climbing && !missing)
                        {
                            Fill(mouth, mouth + 5, roof, TileID.Platforms);
                            Fill(mouth, mouth + 5, middle, TileID.Platforms);
                        }
                        else if (!climbing) Fill(mouth, mouth + 5, middle, TileID.Stone);
                        Fill(10, 155, lower, TileID.Stone);
                    }, worldWidth: 215))
                {
                    Require(!(bool)Get(Get(run.Actor, "Preferences"), "AutoTeleportEnabled"), "automatic teleport is off");
                    var body = run.Body;
                    var mobility = Get(run.Actor, "Mobility");
                    var nav = Navigator(run.Actor);
                    int life = body.statLife;
                    int firstTurn = -1, secondTurn = -1, stable = 0, catches = 0, releases = 0, jumps = 0;
                    int peak = 0, captures = 0, local = 0, tick = 0, priorCapture = -45;
                    bool jumping = false, rode = false;
                    for (; tick < 1280 && stable < 24; tick++)
                    {
                        if (climbing && (!broom || keepHook) && tick == 0 || wall && tick == 150)
                            body.miscEquips[4] = new Item(ItemID.GrapplingHook);
                        if (broom && tick == 150) body.miscEquips[3] = new Item(ItemID.WitchBroom);
                        var before = body.Bottom;
                        run.Step();
                        if (AdvanceFollowHook(mobility, body)) catches++;
                        if (NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility)) releases++;
                        int cells = CapturedCells(run.Actor);
                        if (cells > 0)
                        {
                            // Neither the two shifted views nor a stationary
                            // failed search may bypass the ordinary cooldown.
                            if (!broom && !wall) Require(tick - priorCapture >= 45, "shared route capture cooldown");
                            priorCapture = tick;
                            captures++;
                        }
                        peak = Math.Max(peak, cells);
                        local = Math.Max(local, (int)Get(nav, "AgilityCells"));
                        rode |= body.mount.Active && body.mount.Type == MountID.WitchBroom && body.velocity.Y < 0;
                        Require(!body.dead && Vector2.Distance(before, body.Bottom) < 32 && body.statLife == life &&
                            run.NativeRelocations == 0 && (broom || !body.mount.Active) && body.wingsLogic == 0, "native body and safe displacement");
                        if (body.controlJump && !jumping && body.velocity.Y < 0) jumps++;
                        jumping = body.controlJump;
                        if (wall)
                        {
                            if (firstTurn < 0 && body.Bottom.Y <= (roof - 8) * 16) firstTurn = tick;
                            if (firstTurn >= 0 && secondTurn < 0 && body.position.X >= 47 * 16) secondTurn = tick;
                        }
                        else
                        {
                            if (firstTurn < 0 && body.Bottom.X >= mouth * 16 && (climbing ? body.velocity.Y < 0 : body.velocity.Y > 0)) firstTurn = tick;
                            if (firstTurn >= 0 && secondTurn < 0 && (broom ? body.Bottom.Y <= level * 16 + 1 : OnFloor(body, level)) &&
                                body.controlLeft) secondTurn = tick;
                        }
                        stable = OnFloor(body, level) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) < .65f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"DETOUR {name} turns={firstTurn}/{secondTurn} body={body.Bottom} settled={stable} ticks={tick} hooks={catches}/{releases} broom={rode} jumps={jumps} captures={captures} peak={peak}/{local}");
                    Require(peak <= 96 * 64 && local <= 1024, "follow capture and agility work stay bounded");
                    if (missing) return catches == 0 && stable == 0 && OnFloor(body, lower) && jumps == 0 &&
                        captures > 0 && captures <= 3 * (1 + tick / 300);
                    return firstTurn >= 0 && secondTurn > firstTurn && stable >= 24 &&
                        (!climbing || (broom ? rode && catches == 0 : catches >= 2 && releases >= 2)) &&
                        (!wall || firstTurn >= 150 && catches > 0);
                }
            }
        }

        private static void BorderOpenings(object context, object host, object profiles, Player human)
        {
            const int floor = 80, below = 90;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "border-openings",
                new Vector2(RoomX(76), floor * 16), new Vector2(RoomX(84), below * 16), () =>
                {
                    Fill(10, Width - 11, floor, TileID.Stone);
                    Fill(10, Width - 11, below, TileID.Stone);
                }))
            {
                run.Step();
                run.Step();
                Check(36, false);
                Check(Width - 38, false);
                Check(40, true);
                Check(Width - 42, true);

                void Check(int opening, bool possible)
                {
                    Fill(opening, opening + 1, floor, TileID.Platforms);
                    var result = SearchNative(run.Actor, run.Body, run.Body.Bottom, human.Bottom);
                    var status = Get(result, "Status").ToString();
                    Console.WriteLine($"DETOUR border x={opening} status={status}");
                    Require((status == "Reached") == possible, "route honours both native horizontal movement limits");
                    if (possible)
                    {
                        foreach (var p in (Vector2[])Get(result, "FootPoints"))
                            Require(p.X - run.Body.width * .5f >= Main.leftWorld + 640f &&
                                p.X + run.Body.width * .5f <= Main.rightWorld - 640f, "the entire body fits at a border");
                    }
                    Fill(opening, opening + 1, floor, TileID.Stone);
                }
            }
        }

        // Four pixels between the actor and the lava. The snapshot can
        // suggest a shaft, but only the live alignment can authorize a key.
        private static bool HookApproach(object context, object host, object profiles, Player human, bool lava, bool alternate = false)
        {
            const int floor = 105, deck = 95, edge = 91 * 16, reopen = 360;
            string name = alternate ? "shaft-bypass" : lava ? "hook-lava" : "hook-dry";
            using (var run = new NativeFollowWorld(context, host, profiles, human, name,
                new Vector2(edge - 14, floor * 16), new Vector2(edge, deck * 16), () =>
                {
                    Fill(10, 149, floor, TileID.Stone);
                    Fill(10, 89, deck, TileID.Stone);
                    Fill(90, 91, deck, TileID.Platforms);
                    Fill(92, 149, deck, TileID.Stone);
                    if (alternate) Fill(82, 84, deck, TileID.Platforms);
                    if (lava)
                    {
                        var tile = Main.tile[91, floor - 1];
                        tile.liquid = 255;
                        tile.lava(true);
                    }
                }))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                var mobility = Get(run.Actor, "Mobility");
                body.miscEquips[4] = new Item(ItemID.GrapplingHook);
                int life = body.statLife, keys = 0, delivered = 0, caught = 0, peak = 0, local = 0;
                int jumps = 0, turns = 0, facing = 0, before = 0, captured = 0, tick = 0;
                bool routed = false, crossed = false, jumping = false, other = false;
                bool sealedMouth = lava && !alternate;
                for (; tick < (sealedMouth ? reopen + 200 : 360); tick++)
                {
                    if (sealedMouth && tick == reopen)
                    {
                        Main.tile[91, floor - 1].liquid = 0;
                        Main.tile[91, floor - 1].lava(false);
                    }
                    run.Step();
                    if (AdvanceFollowHook(mobility, body)) caught++;
                    routed |= GetOptional(nav, "route") != null;
                    if (sealedMouth && tick < reopen)
                    {
                        if (body.controlJump && !jumping) jumps++;
                        if (facing != 0 && body.direction != facing) turns++;
                        jumping = body.controlJump;
                        facing = body.direction;
                        before = caught;
                        if (CapturedCells(run.Actor) > 0) captured++;
                    }
                    other |= body.Center.X < 85 * 16 && body.Bottom.Y <= deck * 16;
                    if (routed && OnFloor(body, floor) && body.controlRight)
                    {
                        keys++;
                        if (Equals(GetOptional(nav, "movementDeliveredAt"), Main.GameUpdateCount)) delivered++;
                    }
                    peak = Math.Max(peak, (int)Get(nav, "ExitCells"));
                    local = Math.Max(local, (int)Get(nav, "AgilityCells"));
                    if (lava && (alternate || tick < reopen) && (body.lavaWet ||
                        body.Right.X > edge && body.Bottom.Y > (floor - 1) * 16)) { crossed = true; break; }
                    if (OnFloor(body, deck) && Math.Abs(body.Center.X - edge) <= OrdinaryFollowSpacing) break;
                }
                Console.WriteLine($"HOOK APPROACH {name} route={routed} delivered={delivered}/{keys} " +
                    $"crossed={crossed} body={body.Bottom} hook={before}/{caught} peak={peak}/{local} waiting={jumps}/{turns}/{captured} tick={tick}");
                return routed && !crossed && run.NativeRelocations == 0 && body.statLife == life && peak <= 512 && local <= 1024 &&
                    caught == 1 && OnFloor(body, deck) && Math.Abs(body.Center.X - edge) <= OrdinaryFollowSpacing &&
                    (!sealedMouth || tick >= reopen && jumps <= 1 && turns <= 2 && before == 0 && captured > 0 && captured <= 6) &&
                    (alternate ? other : keys > 0 && delivered == keys);
            }
        }

        private static bool OffsetRooms(object context, object host, object profiles, Player human)
        {
            bool all = Run("offset-broom", 2, false, true);
            all &= Run("offset-return", 2, true, true);
            all &= Run("offset-hook", 3, true, false);
            all &= Run("offset-narrow", 2, true, false);
            return all;

            bool Run(string name, int width, bool hook, bool broom)
            {
                const int start = 105, middle = 95, hall = 85, roof = 81, first = 90, exit = 118;
                using (var run = new NativeFollowWorld(context, host, profiles, human, name,
                    new Vector2(RoomX(60), start * 16), new Vector2(RoomX(55), roof * 16), () =>
                    {
                        Fill(10, 205, start, TileID.Stone);
                        Deck(middle, first, width);
                        Deck(hall, first, width);
                        Deck(roof, exit, 3);
                    }, worldWidth: 215))
                {
                    var body = run.Body;
                    var nav = Navigator(run.Actor);
                    var mobility = Get(run.Actor, "Mobility");
                    if (hook) body.miscEquips[4] = new Item(ItemID.GrapplingHook);
                    Require(!(bool)Get(Get(run.Actor, "Preferences"), "AutoTeleportEnabled"), "automatic teleport is off");
                    int caught = 0, released = 0, up = -1, across = -1, outside = -1, left = -1, stable = 0;
                    int life = body.statLife, peak = 0, local = 0, tick = 0;
                    bool rode = false;
                    for (; tick < 1400 && stable < 24; tick++)
                    {
                        if (broom && tick == 150) body.miscEquips[3] = new Item(ItemID.WitchBroom);
                        var before = body.Bottom;
                        run.Step();
                        if (AdvanceFollowHook(mobility, body)) caught++;
                        if (NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility)) released++;
                        rode |= body.mount.Active && body.mount.Type == MountID.WitchBroom && body.velocity.Y < 0;
                        Require(body.statLife == life && !body.dead && run.NativeRelocations == 0 &&
                            Vector2.Distance(before, body.Bottom) < 32 && body.wingsLogic == 0, "native corridor travel without relocation");
                        peak = Math.Max(peak, CapturedCells(run.Actor));
                        local = Math.Max(local, (int)Get(nav, "AgilityCells"));
                        if (up < 0 && body.Bottom.Y <= middle * 16 && body.Center.X >= first * 16) up = tick;
                        if (across < 0 && body.Left.X >= (first + width) * 16 && body.Bottom.Y <= hall * 16 + 1 &&
                            body.Top.Y >= (roof + 1) * 16 && body.controlRight) across = tick;
                        if (outside < 0 && body.Center.X >= exit * 16 && body.Bottom.Y <= roof * 16) outside = tick;
                        if (outside >= 0 && left < 0 && body.Right.X < exit * 16 && body.controlLeft) left = tick;
                        stable = OnFloor(body, roof) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) < .65f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"OFFSET {name} up/hall/out/left={up}/{across}/{outside}/{left} " +
                        $"feet={body.Bottom} ticks={tick} stable={stable} hook={caught}/{released} broom={rode} peak={peak}/{local}");
                    return up >= 0 && across > up && outside > across && left > outside && stable >= 24 &&
                        (broom ? rode && caught == 0 : !rode && caught == 2 && released == 2) &&
                        peak <= 6144 && local <= 1024;
                }
            }

            void Deck(int y, int x, int width)
            {
                Fill(10, x - 1, y, TileID.Stone);
                Fill(x, x + width - 1, y, TileID.Platforms);
                Fill(x + width, 205, y, TileID.Stone);
            }
        }
    }
}
