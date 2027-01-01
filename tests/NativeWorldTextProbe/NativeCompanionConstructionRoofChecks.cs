using System;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // A straight lift into an intact roof is still blocked when the
        // receiver changes. Open just that roof during the same order.
        private static void ConstructionRoof(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following, Action tick)
        {
            var nav = Get(Get(actor, "Behavior"), "Navigator");
            var mobility = Get(actor, "Mobility");
            var memory = Get(Get(context, "Companions"), "SharedWorldMemory");
            const int x = 100, floor = 110, top = 88;
            foreach (int side in new[] { 1, -1 })
            {
                int roof = floor - (side > 0 ? 11 : 9);
                Call(host, "ClearProjection");
                for (int i = 42; i < 155; i++)
                for (int j = 45; j < 119; j++)
                {
                    Main.tile[i,j] = new Tile();
                    int c = (i - x) * side;
                    if (j >= floor || j == top + 1 && c > 0 && c < 16 ||
                        j > top + 1 && (c == 1 || c == -2) || j == roof && (c == 0 || c == -1))
                        NativeToolsChecks.Tile(i, j, TileID.Stone);
                }
                foreach (var item in body.inventory) item.TurnToAir();
                foreach (var item in body.armor) item.TurnToAir();
                body.miscEquips[4] = new Item();
                body.armor[3].SetDefaults(ItemID.LongRainbowTrailWings);
                var block = body.inventory[11];
                block.SetDefaults(ItemID.DirtBlock);
                block.stack = 12;
                owner.Bottom = new Vector2((x + .5f - 2 * side) * 16, (floor - 1) * 16);
                other.Bottom = new Vector2(55 * 16, floor * 16);
                var start = body.Bottom = new Vector2((x + .5f) * 16 - side * 2, floor * 16);
                foreach (var p in new[] { owner, body, other })
                {
                    p.velocity = Vector2.Zero;
                    p.fallStart = p.fallStart2 = (int)(p.position.Y / 16);
                }
                Call(nav, "ResetPosition");
                Call(mobility, "Reset", Get(actor, "Generation"));
                int left = x - (side > 0 ? 2 : 14);
                CaptureCell Cell(int n) => new CaptureCell
                    { X = x + n * side - left, Layers = CaptureLayer.Tile, TileType = TileID.Dirt };
                // The existing stone next to the shaft keeps dispatch local.
                Place(context, host, input, Asset(host, Cell(2), Cell(4), Cell(6), Cell(8), Cell(10), Cell(12), Cell(14),
                    new CaptureCell { X = x - 2 * side - left, Y = floor - 1 - top,
                        Layers = CaptureLayer.Tile, TileType = TileID.Stone }), left, top);
                Until(context, input, () => (bool)Get(memory, "Ready"));
                dispatch();
                var job = Get(actor, "TaskWork");
                int ticks = 0, closed = 0, life = body.statLife;
                bool struck = false, landed = false, opened = false;
                Vector2? first = null;
                while (GetOptional(actor, "TaskWork") != null && ticks++ < 900)
                {
                    tick();
                    if (opened) continue;
                    var travel = GetOptional(actor, "TaskTravel");
                    if (!struck && (bool)Get(nav, "FlightBlocked") && body.Top.Y <= (roof + 1) * 16 + 1)
                    {
                        struck = true;
                        first = (Vector2)Get(travel, "Feet");
                    }
                    if (!struck) continue;
                    landed |= body.Bottom == start;
                    if (!landed) continue;
                    Require(body.Bottom.Y == start.Y && block.stack == 12,
                        "no repeated launch into the same closed shaft after landing");
                    // Allow a new destination to offer a real ascent before
                    // changing terrain. Do not reset the worker or its goal.
                    if (travel == null || (Vector2)Get(travel, "Feet") == first || ++closed < 8) continue;
                    Main.tile[x,roof].ClearEverything();
                    Main.tile[x-side,roof].ClearEverything();
                    opened = true;
                }
                Console.WriteLine($"COMPANION roof side={side} opened={opened} ticks={ticks} blocks={block.stack}");
                Require(opened && body.statLife == life && block.stack == 5 && (string)Get(job, "State") == "succeeded" &&
                    GetOptional(actor, "TaskWork") == null && GetOptional(actor, "TaskWorldHand") == null && following(),
                    "the new opening restores flight and the worker completes all seven placements");
                for (int n = 2; n <= 14; n += 2)
                    Require(Main.tile[x+n*side,top].active() && Main.tile[x+n*side,top].type == TileID.Dirt,
                        "the scheduled foreground tile was placed on the ledge");
            }
            body.armor[3].TurnToAir();
        }
    }
}
