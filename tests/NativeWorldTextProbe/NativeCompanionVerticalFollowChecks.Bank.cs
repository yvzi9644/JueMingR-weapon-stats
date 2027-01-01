using System;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void BankRegression(object host, object profiles, Player human)
        {
            var field = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(field.GetValue(null), "Ready"); });
            var saved = field.GetValue(null);
            int type = new Item(ItemID.SpookyHook).shoot;
            bool prior = Main.projHook[type];
            try
            {
                Main.projHook[type] = ContentSamples.ProjectilesByType[type].aiStyle == 7;
                PublishZone(host, 0, 0, 0, 0, "None");
                foreach (int side in new[] { 1, -1 })
                    ProbeBank(host, profiles, human, side);
            }
            finally { Main.projHook[type] = prior; field.SetValue(null, saved); }
        }

        private static void ProbeBank(object host, object profiles, Player human, int side)
        {
            const int start = 80, top = 53, edge = 109, floor = 116;
            int X(int n) => start + side * n;
            using (var run = new Scenario(host, profiles, human, $"bank-jump{side}", RoomX(start), top, () =>
            {
                Fill(start, start, top, TileID.Stone);
                Fill(29, 131, floor, TileID.Stone);
                Fill(X(32), X(32), edge, TileID.Stone);
            }))
            {
                var body = run.Body;
                var hook = body.miscEquips[4] = new Item(ItemID.SpookyHook);
                for (int i = 0; i < 3; i++) run.StepOwner(Vector2.Zero);
                var state = Get(Get(run.Actor, "Mobility"), "Observed");
                int loss = 0;
                bool Forecast(int spent = 0, bool rise = false)
                {
                    var nav = Make(Navigator(run.Actor).GetType());
                    var probe = Get(nav, "probe");
                    Set(probe, "AgilityCells", spent);
                    Set(nav, "probe", probe);
                    var drop = Get(nav, "bankDrop");
                    Set(drop, "Side", side);
                    Set(drop, "Rising", rise);
                    Set(drop, "Target", new Vector2(RoomX(X(rise ? 9 : 32)), (rise ? top - 21 : edge) * 16 + 8));
                    Set(nav, "bankDrop", drop);
                    Set(nav, "supported", true);
                    bool admitted = (bool)Call(nav, "ForecastBank", body, state, hook.shootSpeed);
                    int steps = (int)Get(nav, "OverheadSteps"), cells = (int)Get(nav, "AgilityCells");
                    int ray = (int)Get(Get(nav, "probe"), "HookSteps");
                    loss = (int)Get(Get(nav, "bankDrop"), "Loss");
                    Console.WriteLine($"BANK side={side} admitted={admitted} steps={steps} cells={cells} ray={ray} hp={body.statLife} loss={loss}");
                    Require(steps > 0 && steps <= 512 && cells <= 1024 && ray <= 512, "bounded hook descent survey");
                    if (spent > 0) Require(cells == 1024 && steps == 1 && ray == 0,
                        "the first body footprint shares the remaining agility allowance");
                    return admitted;
                }
                int life = body.statLife;
                bool immune = body.fireWalk;
                var anchor = Main.tile[X(32), edge];
                try
                {
                    body.statLife = 500;
                    Fill(X(9), X(9), top - 21, TileID.Stone);
                    Require(Forecast(rise: true) && loss == 0, "lateral jump pull can return to its own floor on a miss");
                    // Both sides of a deeper lip need a different first
                    // contact. The landing still belongs to its top brick.
                    bool Takeoff()
                    {
                        var nav = Make(Navigator(run.Actor).GetType());
                        var assembly = host.GetType().Assembly;
                        var travel = Make(NavigationType(assembly, "HostCompanions+TaskTravel"));
                        var ledge = new Vector2(RoomX(X(9)), (top - 21) * 16 + 8);
                        Set(travel, "BankAnchor", ledge.ToTileCoordinates());
                        Set(nav, "workTravel", travel);
                        Set(nav, "lastGoal", ledge - Vector2.UnitY * 8);
                        Set(nav, "supported", true);
                        Set(nav, "equipmentTravel", true);
                        var frame = Make(NavigationType(assembly, "CompanionMobilityFrame"));
                        bool launch = (bool)Call(nav, "ApproachBank", body, Get(run.Actor, "Mobility"), Main.GameUpdateCount, frame);
                        var planned = Get(nav, "bankDrop");
                        Require((int)Get(nav, "AgilityCells") <= 1024 && (int)Get(nav, "OverheadSteps") <= 512,
                            "the lower face keeps the same launch budget");
                        return launch && (Vector2)Get(planned, "Target") == ledge + Vector2.UnitY * 16 &&
                            (Vector2)Get(planned, "Ledge") == ledge;
                    }
                    Fill(X(9), X(9), top - 20, TileID.Stone);
                    Require(Takeoff(), "accept the first exposed catch without lowering the landing");
                    Fill(X(9), X(9), top - 20, TileID.Spikes);
                    Require(!Takeoff(), "the upper surface cannot disguise a sharp catch");
                    Main.tile[X(9), top - 20] = new Tile();
                    Fill(X(9), X(9), top - 21, TileID.Spikes);
                    Require(!Forecast(rise: true), "an exposed sharp corner cannot receive a jump pull");
                    Fill(X(9), X(9), top - 21, TileID.Stone);
                    Fill(start, start, top - 5, TileID.Stone);
                    Require(!Forecast(rise: true), "a ceiling blocks the jumping launcher");
                    Main.tile[start, top - 5] = new Tile();
                    Main.tile[X(9), top - 21] = new Tile();
                    Require(!Forecast(1023), "no new survey allowance after an earlier proposal");
                    Require(Forecast(), "dry survivable lower bank should admit a hook survey");
                    Require(loss > 0 && body.statDefense == 0, "native unarmored body has no unobserved fall protection");
                    body.statLife = loss;
                    Require(!Forecast(), "never credit a future hook for lethal fall protection");
                    body.statLife = 500;
                    Fill(29, 131, floor, TileID.Spikes);
                    Require(!Forecast(), "never count a spike floor as the protection on a miss");
                    Fill(29, 131, floor, TileID.Hellstone);
                    Require(!Forecast(), "reject hot contact on the backup floor");
                    body.fireWalk = true;
                    Require(Forecast(), "actual fire-walk protection is usable on the lower floor");
                    Fill(29, 131, floor, TileID.Stone);
                    Fill(X(32), X(32), edge, TileID.Hellstone);
                    Require(Forecast(), "fire protection also covers the catch");
                    body.fireWalk = false;
                    Require(!Forecast(), "reject unprotected hot contact at the catch");
                    Fill(X(32), X(32), edge, TileID.Spikes);
                    Require(!Forecast(), "do not pull onto spikes");
                    Fill(X(32), X(32), edge, TileID.Stone);
                    Fill(X(28), X(28), edge, TileID.JungleThorns);
                    Require(!Forecast() && Main.tile[X(28), edge].active(), "the pull crosses a thorn away from the projectile");
                    Main.tile[X(28), edge] = new Tile();
                    PublishZone(host, 25, top + 15, 135, top + 18, "Move");
                    Require(!Forecast(), "no drop through a movement exclusion");
                    PublishZone(host, 0, 0, 0, 0, "None");
                    // The actual approach must stay dry all the way to the landing.
                    for (int x = 29; x <= 131; x++)
                    {
                        Main.tile[x, edge - 1].liquid = 255;
                        Main.tile[x, edge - 1].lava(true);
                    }
                    Require(!Forecast(), "do not plan a body sweep into lava");
                    for (int x = 29; x <= 131; x++) Main.tile[x, edge - 1] = new Tile();
                    Fill(X(31), X(31), edge - 1, TileID.Cobweb);
                    Require(!Forecast() && Main.tile[X(31), edge - 1].active(), "no cuttable hook path");
                    Main.tile[X(31), edge - 1] = new Tile();
                    Main.tile[X(32), edge] = null;
                    Require(!Forecast() && Main.tile[X(32), edge] == null, "missing anchor remains unknown");
                }
                finally { body.statLife = life; body.fireWalk = immune; Main.tile[X(32), edge] = anchor; }
                CrestBudget(host, run, human, side, start, top);
            }
        }

        // A completed hand may run before the next planning turn. Use
        // the real frame and capture gates on a level bank, then block it.
        private static void CrestBudget(object host, Scenario run, Player human, int side, int x, int floor)
        {
            var assembly = host.GetType().Assembly;
            var planner = NavigationType(assembly, "CompanionRoutePlanner");
            var reserve = planner.GetMethod("TryReserveCapture", ReflectionMembers);
            var local = planner.GetProperty("RefreshCellsThisTick", ReflectionMembers);
            var cells = planner.GetProperty("CellsThisTick", ReflectionMembers);
            bool Book() => (bool)reserve.Invoke(null, new object[] { Main.GameUpdateCount });
            Type Part(string name) => NavigationType(assembly, "HostCompanions+" + name);
            var step = Make(Part("TaskExecution"), (object)null);
            Set(step, "Actor", run.Actor);
            var state = Make(Part("BlueprintWork"));
            var order = Make(Part("ConstructionOrder"));
            Set(state, "Order", order);
            Set(state, "X", x - 18);
            Set(state, "Moves", 1);
            Set(state, "View", new BlueprintProjectionView(new CaptureSummary { Width = 36, Height = 21 }, false, null));
            bool Offer() => (bool)Call(host, "TryCrestExit", step, state);
            bool Dispatched() => GetOptional(order, "Exit") != null || GetOptional(run.Actor, "TaskTravel") != null;

            Fill(x - 36, x + 36, floor, TileID.Stone);
            var start = human.Bottom;
            human.Bottom = new Vector2(RoomX(x - 32 * side), floor * 16);
            NativeQuickItemChecks.BeginWorldStep();
            Require(!(bool)Call(host, "HasTaskSearchGrant", run.Actor) && Offer() && !Dispatched() && Book(),
                "no planning grant retains the order without taking a snapshot");
            Call(host, "EnsureTaskSearchFrame");
            Require(!Offer() && !Dispatched(), "an open floor requires no retreat even with a busy slot");
            order = Make(Part("ConstructionOrder"));
            Set(state, "Order", order);
            int wall = x - 6 * side;
            for (int y = floor - 18; y < floor; y++) Fill(wall, wall, y, TileID.Stone);
            int before = (int?)local?.GetValue(null) ?? 0;
            Require(Offer() && !Dispatched(), "a blocked floor must wait for a real survey");
            int reads = ((int?)local?.GetValue(null) ?? 0) - before;
            if (local != null) Require(reads > 0 && reads <= 101, "bounded entrance check without a full slot");
            NativeQuickItemChecks.BeginWorldStep();
            Call(host, "EnsureTaskSearchFrame");
            Require(Book() && Offer() && !Dispatched() && (local == null || (int)local.GetValue(null) == 0),
                "a busy slot on the next turn does not repeat the wall scan");
            NativeQuickItemChecks.BeginWorldStep();
            Call(host, "EnsureTaskSearchFrame");
            Require(Offer() && GetOptional(order, "Exit") != null && GetOptional(run.Actor, "TaskTravel") != null && !Book(),
                "the same order dispatches only after a full snapshot");
            int full = (int?)cells?.GetValue(null) ?? 0;
            Console.WriteLine($"BANK-CREST side={side} local={reads} full={full}");
            if (cells != null) Require(full > reads && full <= 256, "one bounded survey for the actual crossing");
            Call(host, "SetTaskTravel", run.Actor, null);

            // Remove the two outer takeoffs and leave the nearer floor.
            // Only the jump-assisted shoulder approach now has support.
            order = Make(Part("ConstructionOrder"));
            Set(state, "Order", order);
            Main.tile[x + 5 * side, floor] = new Tile();
            Main.tile[x + 6 * side, floor] = new Tile();
            NativeQuickItemChecks.BeginWorldStep();
            Call(host, "EnsureTaskSearchFrame");
            Require(Offer() && GetOptional(run.Actor, "TaskTravel") != null, "recover the closer supported launch");
            Vector2 near = (Vector2)Get(Get(run.Actor, "TaskTravel"), "Feet");
            Require((near.X - RoomX(wall)) * side > run.Body.width &&
                (near.X - RoomX(x)) * side < 5 * 16 && near.Y == floor * 16,
                "the launch must be on the surviving strip");
            if (cells != null) Require((int)cells.GetValue(null) > full && (int)cells.GetValue(null) <= 256,
                "the fallback checks the original columns first in one survey");
            Call(host, "SetTaskTravel", run.Actor, null);
            human.Bottom = start;
        }
    }
}
