using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private enum BaseRoute { Wide, Offset, Return }

        // One actor owns the entire trip. In particular, never reseed movement,
        // wait for a route or supply an intermediate goal after the first wall.
        private static void FollowJourney(object context, object host, object profiles, Player human, BaseRoute layout)
        {
            const int wall = 47, door = 77, shaft = 126, roof = 75;
            bool offset = layout == BaseRoute.Offset, ownerReturns = layout == BaseRoute.Return;
            int width = offset ? 3 : 6, mouth = offset ? shaft - 28 : shaft, gap = offset ? 2 : width;
            int deck = offset ? roof + 4 : 85, lower = deck + 10, floor = offset ? lower + 10 : lower;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "base-" + layout,
                new Vector2(RoomX(45), roof * 16), new Vector2(RoomX(offset ? mouth - 4 : 92), floor * 16), () =>
                {
                    Fill(8, shaft - 1, roof, TileID.Stone);
                    Fill(shaft + width, Main.maxTilesX - 8, roof, TileID.Stone);
                    if (offset)
                    {
                        // Three tiles of corridor headroom, then two stacked
                        // two-tile platform openings at its other end.
                        Fill(shaft, shaft + width - 1, roof, TileID.Platforms);
                        for (int y = deck + 1; y < floor; y++)
                        {
                            Fill(mouth - 10, mouth - 10, y, TileID.Stone);
                            Fill(mouth + 2, mouth + 2, y, TileID.Stone);
                        }
                    }
                    for (int y = deck; y < floor; y += 10)
                    {
                        int end = mouth + gap;
                        Fill(8, mouth - 1, y, TileID.Stone);
                        Fill(mouth, end - 1, y, TileID.Platforms);
                        Fill(end, Main.maxTilesX - 8, y, TileID.Stone);
                    }
                    Fill(8, Main.maxTilesX - 8, floor, TileID.Stone);
                    for (int y = roof - 8; y < roof; y++) Fill(wall, wall, y, TileID.Stone);
                    for (int y = 1; y < roof - 3; y++) Fill(door, door, y, TileID.Stone);
                    for (int row = 0; row < 3; row++) BroomDoorTile(door, roof - 3 + row, TileID.ClosedDoor, row * 18);
                }, worldWidth: 208)) // Keep the shaft outside the original player edge clamp.
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                var mobility = Get(run.Actor, "Mobility");
                // The changed world width retires the previous zone map.
                // Finish that transition before installing the lintel mark.
                EnsureNavigationWorld(host);
                var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
                var previous = zones.GetValue(null);
                var hook = new Item(ItemID.GrapplingHook);
                bool enabled = Main.projHook[hook.shoot];
                try
                {
                    if (!ownerReturns)
                    {
                        body.armor[3] = new Item(Starboard);
                        body.miscEquips[3] = new Item(ItemID.WitchBroom);
                        body.miscEquips[4] = hook;
                    }
                    Main.projHook[hook.shoot] = ContentSamples.ProjectilesByType[hook.shoot].aiStyle == 7;
                    PublishZone(host, door - 1, roof - 6, door + 1, roof - 4, "Move");
                    var marked = zones.GetValue(null);
                    Require(!(bool)Get(Get(run.Actor, "Preferences"), "AutoTeleportEnabled"), "ordinary follow without automatic teleport");

                    int over = -1, opened = -1, passed = -1, entered = -1, dropped = -1, returned = -1;
                    int corridor = -1, lastDrop = -1;
                    int right = 0, left = 0, jump = 0, down = 0, stable = 0, tick = 0;
                    int captures = 0, peak = 0, exits = 0, agility = 0;
                    int destination = ownerReturns ? roof : floor;
                    const int blocked = 240;
                    int idle = 0, firstLift = -1;
                    for (; tick < (ownerReturns ? blocked + 420 : 1600) && stable < 24; tick++)
                    {
                        if (ownerReturns && tick == blocked)
                        {
                            // Only the owner's destination and available gear
                            // change. Keep the stopped actor and its old route state.
                            Require(idle >= 60 && over < 0 && body.Right.X <= wall * 16 && OnFloor(human, floor),
                                "first observe a real stall on the old underground goal");
                            human.Bottom = new Vector2(RoomX(54), roof * 16);
                            human.fallStart = (int)(human.position.Y / 16);
                            body.miscEquips[3] = new Item(ItemID.WitchBroom);
                        }
                        run.Step();
                        AdvanceFollowHook(mobility, body);
                        Require(ReferenceEquals(marked, zones.GetValue(null)), "the lintel zone remains active throughout the trip");
                        if (body.controlRight) right++;
                        if (body.controlLeft) left++;
                        if (body.controlJump) jump++;
                        if (body.controlDown) down++;
                        int work = CapturedCells(run.Actor);
                        if (work > 0) captures++;
                        peak = Math.Max(peak, work);
                        exits = Math.Max(exits, (int)Get(nav, "ExitCells"));
                        agility = Math.Max(agility, (int)Get(nav, "AgilityCells"));
                        Require(!body.dead && run.NativeRelocations == 0 &&
                            !(body.Right.X > (door - 1) * 16 && body.Left.X < (door + 2) * 16 &&
                              body.Top.Y < (roof - 3) * 16 && body.Bottom.Y > (roof - 6) * 16),
                            "base journey must stay alive, avoid relocation and keep the whole body out of the lintel zone");
                        if (over < 0 && body.Center.X >= wall * 16 && body.Bottom.Y <= (roof - 8) * 16) over = tick;
                        if (opened < 0 && Main.tile[door, roof - 2].type == TileID.OpenDoor) opened = tick;
                        if (passed < 0 && body.Left.X >= (door + 1) * 16) passed = tick;
                        if (entered < 0 && body.Bottom.Y > roof * 16) entered = CrossOpening(shaft, width);
                        if (offset && corridor < 0 && body.controlLeft && body.Right.X < shaft * 16 && OnFloor(body, deck)) corridor = tick;
                        if (dropped < 0 && body.Bottom.Y > deck * 16) dropped = CrossOpening(mouth, gap);
                        if (offset && lastDrop < 0 && body.Bottom.Y > lower * 16) lastDrop = CrossOpening(mouth, gap);
                        if (returned < 0 && (offset ? lastDrop : dropped) >= 0 && body.controlLeft && body.Right.X < mouth * 16) returned = tick;
                        if (ownerReturns && tick < blocked)
                            idle = OnFloor(body, roof) && Math.Abs(body.velocity.X) < .1f ? idle + 1 : 0;
                        if (ownerReturns && tick >= blocked && firstLift < 0 && body.mount.Active &&
                            body.mount.Type == MountID.WitchBroom && body.velocity.Y < -.1f &&
                            (body.controlUp || body.controlJump)) firstLift = tick - blocked;
                        stable = OnFloor(body, destination) && OnFloor(human, destination) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) < .65f ? stable + 1 : 0;
                    }
                    Require(peak <= 96 * 64 && exits <= 512 && agility <= 1024, "bounded capture and local terrain work through all transitions");
                    if (ownerReturns)
                    {
                        Console.WriteLine($"BASE RETURN idle={idle} firstLift={firstLift} wall={over} feet={body.Bottom} owner={human.Bottom} stable={stable} " +
                            $"ticks={tick} keys=R{right}/L{left}/J{jump}/D{down} captures={captures} peak={peak}/{exits}/{agility}");
                        Require(ReferenceEquals(nav, Navigator(run.Actor)) && firstLift >= 0 && firstLift < 60 &&
                            over > blocked && body.Left.X >= (wall + 1) * 16 && stable >= 24,
                            "after the owner returns, respond within a second with the restored broom, cross the wall and settle beside the owner");
                        return;
                    }
                    Console.WriteLine($"BASE JOURNEY layout={layout} wall/open/door/shaft/drop/return={over}/{opened}/{passed}/{entered}/{dropped}/{returned} corridor={corridor} lastDrop={lastDrop} " +
                        $"feet={body.Bottom} stable={stable} ticks={tick} keys=R{right}/L{left}/J{jump}/D{down} captures={captures} peak={peak}/{exits}/{agility}");
                    if (offset) Require(corridor > entered && dropped > corridor && lastDrop > dropped && returned > lastDrop,
                        "walk left under the low ceiling, descend through both narrow platforms and enter the lower room");
                    Require(over >= 0 && opened > over && passed > opened && entered > passed && dropped > entered &&
                        returned > dropped && stable >= 24 && right > 0 && down > 0, "one continuous journey over the wall, through the door and platform, back to the owner");

                    // Inspect the first physical crossing of each floor rather
                    // than counting a later horizontal approach below the tiles.
                    int CrossOpening(int column, int span)
                    {
                        Require(body.Left.X >= column * 16 - 1 && body.Right.X <= (column + span) * 16 + 1,
                            $"body crosses the intended opening at {column}, width={span}, feet={body.Bottom}, tick={tick}");
                        return tick;
                    }
                }
                finally
                {
                    zones.SetValue(null, previous);
                    Main.projHook[hook.shoot] = enabled;
                }
            }
        }
    }
}
