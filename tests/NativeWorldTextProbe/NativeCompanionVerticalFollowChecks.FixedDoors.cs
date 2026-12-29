using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // Real MoveTo owns the fixed arrival point. A controller that works
        // only in Follow, or an arrival on the wrong floor, fails this trial.
        private static void FixedDoor(object context, object host, object profiles, Player human,
            int direction, int height, bool borrowed = false)
        {
            const int door = 80, floor = 80;
            bool hatch = height == 0;
            int lower = floor + 5, destinationFloor = hatch && direction > 0 ? lower : floor;
            float center = hatch ? (door + 1) * 16 : RoomX(door);
            var start = hatch ? new Vector2(center, (direction > 0 ? floor : lower) * 16) :
                new Vector2(center - direction * 9 * 16, floor * 16);
            var destination = new Vector2(center + (hatch ? 5 : direction * 10) * 16, destinationFloor * 16);
            ushort closed = hatch ? TileID.TrapdoorClosed : height == 3 ? TileID.ClosedDoor : TileID.TallGateClosed;
            ushort open = hatch ? TileID.TrapdoorOpen : height == 3 ? TileID.OpenDoor : TileID.TallGateOpen;
            string name = $"task-door-{height}-{direction}-{borrowed}";
            void Build()
            {
                Fill(24, 135, floor, TileID.Stone);
                if (hatch)
                {
                    Fill(24, 135, lower, TileID.Stone);
                    BroomDoorTile(door, floor, closed);
                    BroomDoorTile(door + 1, floor, closed);
                    Main.tile[door + 1, floor].frameX = 18;
                    return;
                }
                Fill(24, 135, floor - height - 1, TileID.Stone);
                var data = height == 5 ? TileObjectData.GetTileData(closed, 0) : null;
                int frameY = 0;
                for (int y = floor - height; y < floor; y++)
                {
                    BroomDoorTile(door, y, closed, frameY);
                    frameY += data == null ? 18 : data.CoordinateHeights[y - floor + height] + data.CoordinatePadding;
                }
                if (borrowed) Require(WorldGen.OpenDoor(door, floor - 2, direction), "prepare an already open native doorway");
            }

            using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, destination, Build))
            {
                var body = run.Body;
                var task = R5SubmitMove(host, run.Actor, human);
                var nav = Navigator(run.Actor);
                int opened = borrowed ? 0 : -1, crossed = -1, closedAt = -1, arrived = -1;
                string state = null;
                for (int tick = 0; tick < 360; tick++)
                {
                    run.Step();
                    state = R5MoveState(host, run.Actor, task);
                    var hinge = Main.tile[door, hatch ? floor : floor - 2];
                    if (hinge.active() && hinge.type == open)
                    {
                        if (opened < 0) opened = tick;
                        if (hatch)
                        {
                            var leaf = Main.tile[door, floor + direction];
                            Require(leaf.active() && leaf.type == open && Main.tile[door + 1, floor + direction].frameX % 36 == 18,
                                "MoveTo must use the correct side of the native two-tile hatch");
                        }
                    }
                    bool clear = hatch ? (direction > 0 ? body.Top.Y > (floor + 1) * 16 : body.Bottom.Y <= floor * 16) :
                        (direction > 0 ? body.Left.X >= (door + 1) * 16 : body.Right.X <= door * 16);
                    if (crossed < 0 && clear) crossed = tick;
                    if (opened >= 0 && closedAt < 0 && hinge.type == closed)
                    {
                        Require(!borrowed && clear, "never take ownership of a borrowed door or close on the follower");
                        closedAt = tick;
                    }
                    if (tick == 0 || tick == opened || tick == crossed || tick == closedAt || tick % 90 == 0)
                        Console.WriteLine($"TASK DOOR {name} t={tick} state={state} feet={body.Bottom}/{body.velocity} tile={hinge.type} {PlanStatus(nav)}");
                    if (state == "succeeded") { arrived = tick; break; }
                }
                Console.WriteLine($"TASK DOOR {name} opened={opened} crossed={crossed} closed={closedAt} arrived={arrived} " +
                    $"state={state} goal={destination} feet={body.Bottom} relocations={run.NativeRelocations}");
                Require(opened >= 0 && crossed > opened && arrived >= crossed && (borrowed ? closedAt < 0 : closedAt >= crossed) &&
                    Main.tile[door, hatch ? floor : floor - 2].type == (borrowed ? open : closed) &&
                    OnFloor(body, destinationFloor) && Math.Abs(body.Bottom.X - destination.X) <= 6f &&
                    run.NativeRelocations == 0 && !body.dead && !(bool)Get(run.Actor, "Faulted"),
                    $"fixed task {name} crosses and settles on the requested support, restoring only its own door");
            }
        }
    }
}
