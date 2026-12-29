using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void NativeRunStop(object context, object host, object profiles, Player human)
        {
            const int edge = 109, top = 64, floor = 109;
            foreach (int distance in new[] { 40, 60 })
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, "run-stop-" + distance,
                    new Vector2(RoomX(edge - distance), top * 16), new Vector2(RoomX(edge), top * 16), () =>
                    {
                        PlaceFixtureStrip(43, edge, top, TileID.Stone);
                        PlaceFixtureStrip(43, 132, floor, TileID.Stone);
                    }))
                {
                    Player body = run.Body;
                    body.armor[3] = new Item(ItemID.HermesBoots);
                    int life = body.statLife, stable = 0;
                    float peak = 0, deepest = 0;
                    for (int tick = 0; tick < 370 && !body.dead; ++tick)
                    {
                        run.Step();
                        peak = Math.Max(peak, body.velocity.X);
                        deepest = Math.Max(deepest, body.Bottom.Y - top * 16);
                        stable = OnFloor(body, top) && Math.Abs(body.velocity.X) < .01f &&
                            Math.Abs(body.Bottom.X - human.Bottom.X) <= 36f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"NAV run stop distance={distance} peak={peak:F2} drop={deepest} stable={stable} hp={body.statLife}");
                    Require(peak > 4.8f && stable >= 60 && deepest < .1f && !body.dead &&
                        body.statLife == life && run.NativeRelocations == 0,
                        "Hermes pursuit keeps running speed and comes to rest beside a stationary owner on the last stone");
                }
            }
        }

        private enum LandingPool { Lava, Charm, Dry, Immune, Covered, Diagonal, DiagonalLava }

        private static void NativeHoverStop(object context, object host, object profiles, Player human)
        {
            const int x = 75, flight = 70, pool = 83, bottom = 86, floor = 94;
            foreach (LandingPool mode in Enum.GetValues(typeof(LandingPool)))
            {
                bool stop = mode == LandingPool.Lava || mode == LandingPool.Charm;
                bool covered = mode == LandingPool.Covered;
                bool diagonal = mode == LandingPool.Diagonal || mode == LandingPool.DiagonalLava;
                var start = new Vector2(RoomX(diagonal ? x - 26 : x), flight * 16);
                int target = diagonal ? x + 30 : mode == LandingPool.Charm ? x + 2 : x;
                var owner = new Vector2(RoomX(target), (covered ? pool - 1 : floor) * 16);
                void SetLava(bool present)
                {
                    for (int y = pool; y < bottom; ++y)
                        for (int column = x - 7; column <= x + 7; ++column)
                        {
                            Main.tile[column, y].liquid = present ? byte.MaxValue : (byte)0;
                            Main.tile[column, y].lava(present);
                        }
                }
                using (var run = new NativeFollowWorld(context, host, profiles, human, "hover-" + mode, start, owner, () =>
                {
                    PlaceFixtureStrip(43, 129, floor, TileID.Stone);
                    if (mode == LandingPool.Diagonal) return;
                    PlaceFixtureStrip(x - 8, x + 8, bottom, TileID.Stone);
                    if (covered) PlaceFixtureStrip(x - 8, x + 8, pool - 1, TileID.Stone);
                    for (int y = pool; y < bottom; ++y)
                    {
                        PlaceFixtureTile(x - 8, y, TileID.Stone);
                        PlaceFixtureTile(x + 8, y, TileID.Stone);
                    }
                    SetLava(mode != LandingPool.Dry);
                }))
                {
                    Player body = run.Body;
                    var navigator = Navigator(run.Actor);
                    body.miscEquips[3] = new Item(ItemID.WitchBroom);
                    if (mode == LandingPool.Charm) body.armor[3] = new Item(ItemID.LavaCharm);
                    if (mode == LandingPool.Immune) body.AddBuff(BuffID.ObsidianSkin, 1200);
                    body.mount.SetMount(MountID.WitchBroom, body);
                    body.Bottom = start;
                    int life = body.statLife, lowest = life, peakCells = 0, stable = 0;
                    bool timer = false, wet = false, protectedEntry = false, crossed = false;
                    float brake = 0, deepest = start.Y, horizontal = 0;
                    for (int tick = 0; tick < 360 && !body.dead; ++tick)
                    {
                        run.Step();
                        peakCells = Math.Max(peakCells, (int)Get(navigator, "TransportCells"));
                        lowest = Math.Min(lowest, body.statLife);
                        timer |= body.lavaTime > 0 && !body.lavaImmune;
                        wet |= body.lavaWet;
                        protectedEntry |= body.lavaImmune && body.lavaWet;
                        deepest = Math.Max(deepest, body.Bottom.Y);
                        horizontal = Math.Max(horizontal, body.velocity.X);
                        if (body.Bottom.X >= RoomX(x) && body.Left.X <= (x + 8) * 16 && body.Bottom.Y < pool * 16 &&
                            body.velocity.X > 6f && body.mount.Active) crossed = true;
                        if (!body.controlDown && body.velocity.Y > 4f) brake = Math.Max(brake, pool * 16 - body.Bottom.Y);
                        stable = body.mount.Active && Math.Abs(body.velocity.Y) < .01f && !body.controlDown ? stable + 1 : 0;
                        if (protectedEntry) break;
                    }
                    Console.WriteLine($"NAV hover stop pool={mode} brake={brake:F1} deepest={deepest:F1} stable={stable} " +
                        $"wet={wet} immuneEntry={protectedEntry} crossed={crossed} minHp={lowest} cells={peakCells} vx={horizontal:F2}");
                    Require(!body.dead && lowest == life && run.NativeRelocations == 0 && peakCells > 0 && peakCells <= 320,
                        "hover descent preserves life within a local transport check");
                    if (mode == LandingPool.DiagonalLava)
                        Require(crossed && !wet, "a fast horizontal pursuit can release Down and cross the pool without touching lava");
                    if (mode == LandingPool.Immune)
                        Require(protectedEntry, "native lava immunity permits actual entry");
                    else if (stop)
                    {
                        Require(!wet && deepest < pool * 16 && stable > 60 && brake > 48f && (mode != LandingPool.Charm || timer),
                            "release Down with braking room and stay above lava even while the charm is charged");
                        SetLava(false);
                        for (int tick = 0; tick < 600 && !body.dead && !OnFloor(body, floor); ++tick) run.Step();
                    }
                    if (mode != LandingPool.Immune)
                        Require(!body.dead && body.statLife == life && run.NativeRelocations == 0 &&
                            (!diagonal || horizontal > 6f && Math.Abs(body.Bottom.X - owner.X) < 48f) &&
                            OnFloor(body, covered ? pool - 1 : floor), "dry, covered or drained descent reaches its actual floor");
                }
            }
        }
    }
}
