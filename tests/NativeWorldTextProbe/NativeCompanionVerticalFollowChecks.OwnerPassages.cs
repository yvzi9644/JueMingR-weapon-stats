using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // The owner uses only ordinary direction keys, including both
        // reversals through zero velocity. Then close the recorded route
        // before the delayed body can walk it. No copied trajectory is safe.
        private static void OwnerPassages(object context, object host, object profiles, Player human)
        {
            const int top = 76, middle = 88, bottom = 100, wall = 85;
            var start = new Vector2(RoomX(54), top * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "owner-turns", start, start, () =>
            {
                Fill(41, 91, top, TileID.Stone);
                Fill(58, 116, middle, TileID.Stone);
                Fill(41, 116, bottom, TileID.Stone);
                for (int y = top - 16; y < top; y++) Fill(46, 46, y, TileID.Stone);
            }))
            {
                var nav = Navigator(run.Actor);
                run.Body.AddBuff(BuffID.Frozen, 1800);
                run.Step();
                var trail = Get(host, "ownerTrail");
                int peak = 0;
                long previous = 0;
                void Walk(int column, int floor)
                {
                    float x = RoomX(column);
                    for (int tick = 0; tick < 360; tick++)
                    {
                        run.Step(NativeAxisTo(human, x));
                        long current = (long)Get(trail, "Latest");
                        if (previous > 0) peak = Math.Max(peak, (int)(current - previous));
                        previous = current;
                        if (OnFloor(human, floor) && human.velocity.X == 0 && Math.Abs(human.Center.X - x) <= 3f) return;
                    }
                    Require(false, $"the native owner walks to {column}/{floor} before testing the follower: {human.Bottom}");
                }
                Walk(82, top);
                Walk(63, top);
                Walk(96, middle);
                Walk(53, bottom);
                Walk(68, bottom);
                int segment = (int)Get(trail, "Segment");
                long first = 0, second = 0;
                int lips = 0, count = (int)Get(trail, "witnessCount");
                foreach (object sample in (Array)Get(trail, "witnesses"))
                {
                    if (!(bool)Get(sample, "Landmark")) continue;
                    var feet = (Vector2)Get(sample, "Feet");
                    long sequence = (long)Get(sample, "Sequence");
                    if (Get(sample, "Mode").ToString().Contains("Ledge")) lips++;
                    if (Math.Abs(feet.Y - top * 16) > 1f) continue;
                    if (Math.Abs(feet.X - RoomX(82)) < 6f) first = sequence;
                    if (Math.Abs(feet.X - RoomX(63)) < 6f) second = sequence;
                }
                for (int y = top - 16; y < top; y++) Fill(wall, wall, y, TileID.Stone);
                run.Body.ClearBuff(BuffID.Frozen);
                long accepted = 0;
                for (int tick = 0; tick < 160; tick++)
                {
                    run.Step();
                    accepted = Math.Max(accepted, (long)Get(nav, "attemptedEntrance"));
                    Require(run.Body.Right.X <= wall * 16 && OnFloor(run.Body, top),
                        "an old owner entrance cannot bypass a new real wall");
                }
                for (int y = top - 16; y < top; y++) Main.tile[wall, y] = new Tile();
                int right = -1, left = -1, stable = 0;
                for (int tick = 0; tick < 1050 && stable < 20; tick++)
                {
                    run.Step();
                    if (right < 0 && run.Body.Left.X >= 92 * 16 && run.Body.Bottom.Y > top * 16 + 2) right = tick;
                    if (left < 0 && run.Body.Right.X <= 58 * 16 && run.Body.Bottom.Y > middle * 16 + 2) left = tick;
                    stable = OnFloor(run.Body, bottom) && Math.Abs(run.Body.Center.X - human.Center.X) < 32 ? stable + 1 : 0;
                }
                Console.WriteLine($"TRAIL turns first={first} second={second} lips={lips} count={count} peak={peak} accepted={accepted} right={right} left={left} stable={stable} body={run.Body.Bottom}");
                Require(first > 0 && second > first && lips >= 2 && count <= 128 && peak <= 2 &&
                    accepted == second && right >= 0 && left > right && stable >= 20 && run.NativeRelocations == 0,
                    "only a reachable supported turn is usable while sealed, then both native drops resume after the edit");
                Vector2 before = run.Body.position;
                WarpOwnerTo(human, new Vector2(RoomX(88), bottom * 16));
                run.Step();
                Require((int)Get(trail, "Segment") != segment && (long)Get(nav, "attemptedEntrance") == 0 &&
                    (int)Get(trail, "witnessCount") <= 2 && Vector2.DistanceSquared(before, run.Body.position) < 16 * 16,
                    "an owner teleport drops the whole former chain without moving the companion");
            }
        }
    }
}
