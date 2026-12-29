using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // A previously opened hatch belongs to someone else. The standing
        // approach can still be cancelled when its landing changes.
        private static void OpenedHatch(object context, object host, object profiles, Player human, string scene)
        {
            const int door = 80, floor = 80, lower = floor + 5;
            const float center = (door + 1) * 16;
            var start = new Vector2(center - 44, floor * 16);
            var destination = new Vector2(center + 80, lower * 16);
            void Flood(bool hot)
            {
                for (int x = door; x <= door + 1; x++)
                {
                    var t = Main.tile[x, lower - 1];
                    t.lava(hot);
                    t.liquid = (byte)(hot ? 255 : 0);
                }
            }
            void Build()
            {
                Fill(24, 135, floor, TileID.Stone);
                Fill(24, 135, lower, TileID.Stone);
                BroomDoorTile(door, floor, TileID.TrapdoorClosed);
                BroomDoorTile(door + 1, floor, TileID.TrapdoorClosed);
                Main.tile[door + 1, floor].frameX = 18;
                Require(WorldGen.ShiftTrapdoor(door, floor, true, 1) && Main.tile[door, floor + 1].type == TileID.TrapdoorOpen,
                    "prepare a down opening with native ShiftTrapdoor");
                if (scene == "lava") Flood(true);
            }
            using (var run = new NativeFollowWorld(context, host, profiles, human, "hatch-" + scene, start, destination, Build))
            {
                var body = run.Body;
                var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
                var oldZones = zones.GetValue(null);
                try
                {
                    if (scene == "zone") PublishZone(host, door, lower - 1, door + 1, lower - 1, "Move");
                    var task = R5SubmitMove(host, run.Actor, human);
                    int changed = -1, restored = -1, crossed = -1, arrived = -1;
                    bool unsafeDrop = false;
                    int steady = 0;
                    for (int tick = 0; tick < 460; ++tick)
                    {
                        if (scene == "changed" && changed < 0 && body.controlRight && body.Bottom.X > start.X + 3)
                        {
                            Require(body.Bottom.Y <= floor * 16 && body.Right.X < door * 16, "landing changes before reaching the opening");
                            Flood(true);
                            changed = tick;
                        }
                        if (tick == 100 && scene != "safe")
                        {
                            Flood(false);
                            if (scene == "zone") PublishZone(host, door, lower - 1, door + 1, lower - 1, "None");
                            restored = tick;
                        }
                        run.Step();
                        if (scene != "safe" && restored < 0 && body.Bottom.Y > floor * 16 + 1) unsafeDrop = true;
                        if (crossed < 0 && body.Top.Y > (floor + 1) * 16) crossed = tick;
                        if (tick == changed || tick == 95 || tick == crossed)
                            Console.WriteLine($"OPEN HATCH {scene} tick={tick} feet={body.Bottom}/{body.velocity} unsafe={unsafeDrop}");
                        Require(Main.tile[door, floor].type == TileID.TrapdoorOpen && !body.lavaWet && !body.dead,
                            "respect borrowed hatch ownership and avoid lava on the whole trip: " + scene);
                        // MoveTo on this broad floor admits an 8 px horizontal
                        // offset. The requested column must remain under a
                        // motionless, supported, unobstructed body.
                        steady = OnFloor(body, lower) && Math.Abs(body.Bottom.X - destination.X) <= 8 &&
                            Math.Abs(body.velocity.X) <= .5f && body.Left.X < destination.X && body.Right.X > destination.X &&
                            !Collision.SolidCollision(body.position, body.width, body.height) &&
                            Collision.TileCollision(body.position, Vector2.UnitY, body.width, body.height).Y < .5f ?
                            steady + 1 : 0;
                        if (R5MoveState(host, run.Actor, task) == "succeeded") { arrived = tick; break; }
                    }
                    Console.WriteLine($"OPEN HATCH {scene} changed={changed} restored={restored} crossed={crossed} arrived={arrived} " +
                        $"unsafe={unsafeDrop} feet={body.Bottom} within6={Math.Abs(body.Bottom.X - destination.X) <= 6} steady={steady} relocations={run.NativeRelocations}");
                    Require(!unsafeDrop && (scene != "changed" || changed >= 0 && changed < restored) &&
                        crossed > restored && arrived >= crossed && OnFloor(body, lower) &&
                        steady >= 12 && run.NativeRelocations == 0,
                        "the same MoveTo may cross a borrowed hatch only while the lower support is safe: " + scene);
                }
                finally { zones.SetValue(null, oldZones); }
            }
        }
    }
}
