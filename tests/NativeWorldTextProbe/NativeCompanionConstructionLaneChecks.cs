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
        private enum GripSurface { Stone, Hot, GripSpikes, FloorSpikes, Web }

        // A thick stone shoulder hides the nominal stand from below.
        // Mirror the approach, then obstruct only the projectile lane.
        // An alternate entry is welcome if the web is left intact.
        private static void ConstructionGrip(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following, Action tick)
        {
            var nav = Get(Get(actor, "Behavior"), "Navigator");
            var mobility = Get(actor, "Mobility");
            const int x = 100, floor = 110, top = 93;
            foreach (GripSurface surface in Enum.GetValues(typeof(GripSurface)))
            foreach (int side in new[] { 1, -1 })
            {
                bool web = surface == GripSurface.Web;
                if (web && side < 0) continue;
                // Keep the original stone pair. Mirror the owner's ledge
                // too for hazards so both sides have the same drop.
                bool mirror = surface != GripSurface.Stone && side < 0;
                Call(host, "ClearProjection");
                for (int i = 42; i < 155; i++)
                for (int j = 45; j < 119; j++)
                {
                    Main.tile[i,j] = new Tile();
                    int c = (i - x) * side;
                    if (i == x + (mirror ? -2 : 2) && j == floor - 1 || j >= floor ||
                        j == top + 1 && (c == -1 || c == 0) || j == top && (c == -1 || c == -2) ||
                        j == top - 1 && c <= -1 && c >= -3 || j == top - 2 && c <= -2 && c >= -4)
                        NativeToolsChecks.Tile(i, j, TileID.Stone);
                }
                if (web) NativeToolsChecks.Tile(x + 2, 101, TileID.Cobweb);
                foreach (var item in body.inventory) item.TurnToAir();
                foreach (var item in body.armor) item.TurnToAir();
                if (surface == GripSurface.GripSpikes) Main.tile[x, top + 1].type = TileID.Spikes;
                if (surface == GripSurface.FloorSpikes) Main.tile[x - side, floor].type = TileID.Spikes;
                if (surface == GripSurface.Hot)
                {
                    Main.tile[x, top + 1].type = TileID.HellstoneBrick;
                    body.armor[3].SetDefaults(ItemID.ObsidianSkull);
                }
                var tool = body.miscEquips[4] = new Item(ItemID.SpookyHook);
                bool enabled = Main.projHook[tool.shoot];
                Main.projHook[tool.shoot] = true;
                try
                {
                    var block = body.inventory[11];
                    block.SetDefaults(ItemID.DirtBlock);
                    block.stack = 2;
                    owner.Bottom = new Vector2((x + (mirror ? -1 : 2)) * 16, (floor - 1) * 16);
                    other.Bottom = new Vector2(55 * 16, floor * 16);
                    var start = body.Bottom = new Vector2((x + .5f + 4 * side) * 16, floor * 16);
                    foreach (var p in new[] { owner, body, other })
                    {
                        p.velocity = Vector2.Zero;
                        p.fallStart = p.fallStart2 = (int)(p.position.Y / 16);
                    }
                    Call(nav, "ResetPosition");
                    Call(mobility, "Reset", Get(actor, "Generation"));
                    Place(context, host, input, Asset(host,
                        new CaptureCell { X = mirror ? 2 : 0, Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                        new CaptureCell { X = mirror ? 0 : 2, Y = floor - 1 - top, Layers = CaptureLayer.Tile, TileType = TileID.Stone }),
                        mirror ? x - 2 : x, top);
                    var memory = Get(Get(context, "Companions"), "SharedWorldMemory");
                    Until(context, input, () => (bool)Get(memory, "Ready"));
                    var order = dispatch();
                    var job = Get(actor, "TaskWork");
                    int shots = 0, ticks = 0, life = body.statLife;
                    bool attached = false, live = false, used = false;
                    int overhead = 0, cells = 0;
                    while (GetOptional(actor, "TaskWork") != null && ticks++ < 900)
                    {
                        long before = (long)(GetOptional(order, "Inspected") ?? 0L);
                        tick();
                        Require((long)(GetOptional(order, "Inspected") ?? 0L) - before <= 16,
                            "checking the underside shares the blueprint inspection budget");
                        overhead = Math.Max(overhead, (int)Get(Get(nav, "probe"), "OverheadSteps"));
                        cells = Math.Max(cells, (int)Get(nav, "AgilityCells"));
                        Require(body.statLife >= life && !body.dead, "avoid contact damage during the pull and use");
                        var hook = GetOptional(mobility, "Hook") as Projectile;
                        bool active = hook?.active == true;
                        if (active && hook.ai[0] == 2 && !web)
                            Require(hook.owner == body.whoAmI && hook.Center.ToTileCoordinates() == new Point(x, top + 1) &&
                                (surface != GripSurface.Hot || body.fireWalk), "real equipped grip and fire protection");
                        if (active && !live)
                        {
                            Require(!web || Vector2.DistanceSquared(body.Bottom, start) > 16 * 16,
                                "never shoot across the web from the original approach");
                            shots++;
                        }
                        live = active;
                        attached |= body.grapCount > 0;
                        used |= attached && !live && block.stack == 1 && body.Bottom.Y < floor * 16;
                    }
                    Console.WriteLine($"COMPANION underside side={side} surface={surface} shots={shots} used={used} ticks={ticks} overhead={overhead} cells={cells}");
                    Require(overhead <= 512 && cells <= 1024, "the release preview shares the ascent and terrain budgets");
                    Require(body.statLife == life && !live && !(bool)Get(nav, "RequiresReceiver") &&
                        (!(GetOptional(nav, "ReservedHook") is Point held) || held.Y >= floor - 1) &&
                        GetOptional(actor, "TaskWork") == null && GetOptional(actor, "TaskWorldHand") == null && following(),
                        "release the approach safely and resume following");
                    // Job completion can precede the first landing. A
                    // neutral drop can reserve its floor until then.
                    bool landed = false;
                    for (int i = 0; i < 65; i++)
                    {
                        tick();
                        Require(body.statLife >= life && !body.dead, "avoid damage on the way down and at contact");
                        landed |= (bool)Get(nav, "Supported");
                    }
                    Require(landed && GetOptional(nav, "ReservedHook") == null, "land and retire the floor reservation");
                    if (web)
                        Require(Main.tile[x + 2,101].active() && Main.tile[x + 2,101].type == TileID.Cobweb,
                            "the actual projectile sweep preserves the web");
                    else
                        Require(overhead > 0 && cells > 0 && shots == 1 && used && block.stack == 1 && (string)Get(job, "State") == "succeeded" &&
                            Main.tile[x,top].active() && Main.tile[x,top].type == TileID.Dirt,
                            "one grip, actual detachment and a paid airborne placement");
                }
                finally
                {
                    Main.projHook[tool.shoot] = enabled;
                    body.RemoveAllGrapplingHooks();
                }
            }
        }

        // A cobweb catches the worker on the first step. The original
        // dispatch was on the floor below it. Keep the order, inventory
        // and native controls live while changing only the terrain.
        private static void ConstructionLane(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following)
        {
            const int x = 96, floor = 106, top = floor - 14;
            Call(host, "ClearProjection");
            body.RemoveAllGrapplingHooks();
            for (int i = 42; i < 155; i++)
            for (int j = 45; j < 119; j++)
            {
                Main.tile[i,j] = new Tile();
                if (j >= floor || i == x - 4 && j == floor - 1 || i == x - 3 && j >= floor - 3 ||
                    j == top && i >= x - 4 && i <= x - 2 || j == top + 1 && i >= x && i <= x + 5)
                    NativeToolsChecks.Tile(i, j, TileID.Stone);
            }
            NativeToolsChecks.Tile(x - 5, floor - 5, TileID.Cobweb);
            NativeToolsChecks.Tile(x + 2, floor - 1, TileID.Stone);
            foreach (var item in body.inventory) item.TurnToAir();
            // The previous support case used wings with its hook. This
            // entrance exercises an ordinary jump with neither equipped.
            body.armor[3].TurnToAir();
            body.miscEquips[4] = new Item();
            var blocks = body.inventory[12];
            blocks.SetDefaults(ItemID.DirtBlock);
            blocks.stack = 4;
            owner.Bottom = new Vector2((x + 2) * 16, (floor - 1) * 16);
            other.Bottom = new Vector2(55 * 16, floor * 16);
            body.Bottom = new Vector2((x - 5.375f) * 16, floor * 16);
            foreach (var p in new[] { owner, body, other })
            {
                p.velocity = Vector2.Zero;
                p.fallStart = p.fallStart2 = (int)(p.position.Y / 16);
            }
            Call(Get(Get(actor, "Behavior"), "Navigator"), "ResetPosition");
            Call(Get(actor, "Mobility"), "Reset", Get(actor, "Generation"));
            Place(context, host, input, Asset(host,
                new CaptureCell { Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                new CaptureCell { X = 1, Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                new CaptureCell { X = 2, Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                new CaptureCell { X = 3, Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                new CaptureCell { X = 2, Y = floor - top - 1, Layers = CaptureLayer.Tile, TileType = TileID.Stone }),
                x, top);
            // Earlier hook cases swap Main.tile. Terrain notifications
            // are meaningful only after the active world has been bound.
            var memory = Get(Get(context, "Companions"), "SharedWorldMemory");
            Until(context, input, () => (bool)Get(memory, "Ready"));
            var order = dispatch();
            var job = Get(actor, "TaskWork");
            var state = Get(Get(job, "Current"), "State");
            bool opened = false, jumping = false;
            int ticks = 0, jumps = 0;
            while (GetOptional(actor, "TaskWork") != null && ticks++ < 1200)
            {
                var travel = GetOptional(actor, "TaskTravel");
                var work = GetOptional(state, "Work");
                long before = (long)(GetOptional(order, "Inspected") ?? 0L);
                Step(context, input);
                Require((long)(GetOptional(order, "Inspected") ?? 0L) - before <= 16,
                    "retry shares the blueprint inspection budget");
                if (!opened && travel != null && work != null && travel != GetOptional(actor, "TaskTravel"))
                {
                    var stand = Get(travel, "Feet");
                    bool Repeated() => (bool)Call(order, "RepeatsApproach", actor, work, stand, false);
                    Require(jumps > 0 && body.Bottom.Y == (floor - 1) * 16 && blocks.stack == 4 && Repeated(),
                        $"remember the failed jump on the step reached, jumps={jumps} feet={body.Bottom} stand={stand}");
                    NativeToolsChecks.Tile(50, 70, TileID.Stone);
                    Call(memory, "Mark", new Rectangle(50, 70, 1, 1), true);
                    Require(Repeated(), "a remote change cannot grant another identical approach");
                    Main.tile[x - 5,floor - 5].ClearEverything();
                    Call(memory, "Mark", new Rectangle(x - 5, floor - 5, 1, 1), true);
                    Require(!Repeated(), "removing the obstruction reopens the real approach");
                    opened = true;
                }
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                // A remote edit while airborne must not erase an
                // unfinished observation of the local entrance either.
                if (!opened && !jumping && body.controlJump && body.velocity.Y < 0)
                {
                    int remote = 50 + jumps++;
                    Require(remote < x - 10, "bounded attempts at the obstructed step");
                    NativeToolsChecks.Tile(remote, 75, TileID.Stone);
                    Call(memory, "Mark", new Rectangle(remote, 75, 1, 1), true);
                }
                jumping = body.controlJump;
            }
            for (int i = x; i < x + 4; i++)
                Require(Main.tile[i,top].active() && Main.tile[i,top].type == TileID.Dirt,
                    "worker completes every reopened cell");
            Require(opened && blocks.stack == 0 && (string)Get(job, "State") == "succeeded" &&
                GetOptional(actor, "TaskWork") == null && GetOptional(actor, "TaskTravel") == null &&
                GetOptional(actor, "TaskWorldHand") == null && following(),
                "same order builds all four cells, pays for them and resumes following");
            Console.WriteLine($"COMPANION step reopened, four native placements, ticks={ticks}");
        }
    }
}
