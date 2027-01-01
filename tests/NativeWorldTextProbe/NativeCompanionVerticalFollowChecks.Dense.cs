using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void FollowDense(object context, object host, object profiles, Player human)
        {
            const int x = 58, y = 60;
            var hook = new Item(ItemID.SpookyHook);
            // A previous journey may have used a wider world. Finish its
            // retirement before saving or painting this world's zone map.
            EnsureNavigationWorld(host);
            var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var previous = zones.GetValue(null);
            bool enabled = Main.projHook[hook.shoot];
            try
            {
                Main.projHook[hook.shoot] = ContentSamples.ProjectilesByType[hook.shoot].aiStyle == 7;
                Trip("mixed", wings: true, broom: true);
                Trip("ride", wings: false, broom: true);
                Trip("wings", wings: true, broom: false);
                Trip("walk", wings: false, broom: false);
                Trip("shelf", wings: true, broom: true, shelf: true);
            }
            finally
            {
                Main.projHook[hook.shoot] = enabled;
                zones.SetValue(null, previous);
            }

            // The owner's slope is separated from the floor. Go left
            // underneath the solid diagonal, then back right through the
            // low door. A shelf adds real contact during the last drop.
            void Trip(string gear, bool wings, bool broom, bool shelf = false)
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, "dense-" + gear,
                    new Vector2(RoomX(x + 21), (y + 7) * 16), new Vector2((x + 47) * 16, (y + 15) * 16), () =>
                    {
                        Fill(x - 2, x + 30, y, TileID.WoodBlock);
                        for (int i = 1; i <= 15; i++)
                        {
                            Fill(x + 29 - i, x + 30 - i, y + i, TileID.WoodBlock);
                            Main.tile[x + 30 - i, y + i].slope(3);
                        }
                        for (int i = 0; i <= 21; i++)
                        {
                            if (i > 16 && i < 19) continue;
                            Fill(x + 31 + i, x + 31 + i, y + i, TileID.Platforms);
                            Main.tile[x + 31 + i, y + i].slope(1);
                        }
                        for (int i = 1; i < 24; i++) Fill(x - 2, x - 2, y + i, TileID.WoodBlock);
                        Fill(x, x + 13, y + 9, TileID.Platforms);
                        Fill(x, x + 13, y + 12, TileID.Platforms);
                        foreach (int i in new[] { 8, 11, 13 })
                        {
                            Fill(x + 4, x + 4, y + i, TileID.Platforms);
                            Fill(x + 13, x + 13, y + i, TileID.Platforms);
                        }
                        Fill(x, x + 9, y + 15, TileID.Platforms);
                        Fill(x + 10, x + 14, y + 15, TileID.WoodBlock);
                        for (int i = 16; i < 24; i++)
                        {
                            Fill(x + 2, x + 2, y + i, TileID.Platforms);
                            Fill(x + 7, x + 7, y + i, TileID.Platforms);
                            if (i < 20)
                            {
                                Fill(x + 9, x + 9, y + i, TileID.Platforms);
                                Main.tile[x + 9, y + i].slope(2);
                                Fill(x + 10, x + 10, y + i, TileID.WoodBlock);
                            }
                        }
                        if (shelf) Fill(x - 1, x + 7, y + 17, TileID.Platforms);
                        Fill(x + 8, x + 14, y + 20, TileID.WoodBlock);
                        for (int i = 0; i < 3; i++) BroomDoorTile(x + 14, y + 21 + i, TileID.ClosedDoor, i * 18);
                        Fill(8, Width - 8, y + 24, TileID.Stone);
                    }))
                {
                    // Avoid the marked roof, leaving the full doorway free.
                    PublishZone(host, x + 10, y + 15, x + 19, y + 20, "Move");
                    var published = zones.GetValue(null);
                    var body = run.Body;
                    var nav = Navigator(run.Actor);
                    var mobility = Get(run.Actor, "Mobility");
                    if (wings) body.armor[3] = new Item(Starboard);
                    if (broom) body.miscEquips[3] = new Item(ItemID.WitchBroom);
                    if (wings && broom)
                    {
                        body.armor[4] = new Item(ItemID.TerrasparkBoots);
                        body.miscEquips[4] = new Item(ItemID.SpookyHook);
                    }
                    int stable = 0, tick = 0;
                    int dropped = -1, touched = -1, floor = -1, passed = -1, mounted = -1, peak = 0;
                    bool returned = false;
                    for (; tick < 900 && stable < 24; tick++)
                    {
                        run.Step();
                        Require(ReferenceEquals(published, zones.GetValue(null)), "the dense roof restriction must remain published throughout the trip");
                        AdvanceFollowHook(mobility, body);
                        var feet = body.Bottom;
                        if (body.mount.Active && mounted < 0) mounted = tick;
                        if (body.controlDown && feet.Y > (y + 15) * 16 && dropped < 0) dropped = tick;
                        if (OnFloor(body, y + 17) && touched < 0) touched = tick;
                        if (OnFloor(body, y + 24) && floor < 0) floor = tick;
                        if (floor >= 0 && body.Left.X >= (x + 15) * 16 && passed < 0) passed = tick;
                        if (dropped >= 0 && passed < 0 && feet.Y < (y + 15) * 16 - 1) returned = true;
                        peak = Math.Max(peak, CapturedCells(run.Actor));
                        Require(!body.dead && run.NativeRelocations == 0 &&
                            !(body.Right.X > (x + 10) * 16 && body.Left.X < (x + 20) * 16 &&
                              feet.Y > (y + 15) * 16 && body.Top.Y < (y + 21) * 16),
                            "follow the open passage without entering the marked roof or teleporting");
                        stable = Vector2.Distance(feet, human.Bottom) <= OrdinaryFollowSpacing &&
                            body.velocity.Length() < .65f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"DENSE {gear} down/shelf/floor/door/ride={dropped}/{touched}/{floor}/{passed}/{mounted} " +
                        $"ticks={tick} stable={stable} returned={returned} peak={peak} feet={body.Bottom} owner={human.Bottom} {RouteTrace(nav)}");
                    Require(dropped >= 0 && floor > dropped && passed > floor && !returned &&
                        (!shelf || touched > dropped && touched < floor) && (mounted < 0 || mounted > passed) &&
                        stable >= 24 && peak <= 96 * 64, "keep the detour through platform contact and settle beside the owner");
                }
            }
        }
    }
}
