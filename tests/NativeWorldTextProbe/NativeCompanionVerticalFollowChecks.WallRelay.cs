using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private enum RelayLane { Open, StepStart, LowerLip, HigherLip, HangingVine, LowWeb, ShaftWeb, ShortClear, ShortWeb, OpenPit }

        // The only input after warm-up is a new owner position. The first
        // jump stalls below a two-tile step. Beyond it there is no floor
        // under the tangent and the bank is taller than a single hook.
        private static void WallRelayRegression(object host, object profiles, Player human)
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
                {
                    CheckRelay(host, profiles, human, side, RelayLane.Open);
                    CheckRelay(host, profiles, human, side, RelayLane.StepStart);
                    CheckRelay(host, profiles, human, side, RelayLane.HigherLip);
                    CheckRelay(host, profiles, human, side, RelayLane.ShortClear);
                    CheckRelay(host, profiles, human, side, RelayLane.ShortWeb);
                    CheckRelay(host, profiles, human, side, RelayLane.OpenPit);
                }
                CheckRelay(host, profiles, human, 1, RelayLane.LowerLip);
                CheckRelay(host, profiles, human, 1, RelayLane.HangingVine);
                CheckRelay(host, profiles, human, -1, RelayLane.LowWeb);
                CheckRelay(host, profiles, human, 1, RelayLane.ShaftWeb);
            }
            finally { Main.projHook[type] = prior; field.SetValue(null, saved); }
        }

        private static void CheckRelay(object host, object profiles, Player human, int side, RelayLane lane)
        {
            const int top = 61;
            bool shortWall = lane == RelayLane.ShortClear || lane == RelayLane.ShortWeb;
            bool pit = lane == RelayLane.OpenPit;
            int floor = top + (shortWall ? 30 : 45), lip = floor - 10;
            int X(int column) => 80 + side * column;
            int end = lip + (lane == RelayLane.LowerLip || pit ? 1 : lane == RelayLane.HigherLip ? -1 : 0);
            bool onStep = lane == RelayLane.StepStart || shortWall;
            using (var run = new Scenario(host, profiles, human, $"relay-{side}-{(int)lane}",
                onStep ? RoomX(80) : RoomX(80) - side * 18, onStep ? floor - 2 : floor, () =>
            {
                // Without the rear stop, pushing towards the goal through
                // the whole first release carries the actor over the step.
                if (pit)
                {
                    Fill(side == 1 ? 28 : 80, side == 1 ? 80 : 132, floor, TileID.Stone);
                    Fill(18, 142, 139, TileID.Stone);
                }
                else Fill(28, 132, floor, TileID.Stone);
                for (int y = floor - 2; y < floor; y++) Fill(80, 80, y, TileID.Stone);
                Fill(X(-2), X(-2), floor - 4, TileID.Cobweb);
                if (!pit) Fill(X(-2), X(-2), floor - 6, TileID.Stone);
                // With support under the tangent, a direct shot fits. The
                // upper web forces the approach around the opposite side.
                if (shortWall) Fill(X(1), X(1), floor - 2, TileID.Stone);
                if (lane == RelayLane.ShortWeb) Fill(X(1), X(1), top + 9, TileID.Cobweb);
                for (int y = top; y <= end; y++)
                    Fill(Math.Min(X(-1), 80), Math.Max(X(-1), 80), y, TileID.Stone);
                Fill(80, 80, top - 4, TileID.Stone);
                if (lane == RelayLane.ShaftWeb) Fill(X(1), X(1), top + 20, TileID.Cobweb);
                if (lane == RelayLane.HangingVine) Fill(80, 80, lip + 1, TileID.Vines);
                if (lane == RelayLane.LowWeb) Fill(X(-1), X(-1), lip + 3, TileID.Cobweb);
            }))
            {
                var body = run.Body;
                var mobility = Get(run.Actor, "Mobility");
                var nav = Navigator(run.Actor);
                body.miscEquips[4] = new Item(ItemID.SpookyHook);
                for (int i = 0; i < 3; i++) run.StepOwner(Vector2.Zero);
                Require(!body.mount.Active && body.wingTimeMax == 0, "no mount or wing substitutes for a relay");
                int life = body.statLife;
                bool caughtStep = false;
                int required = onStep ? 2 : 3, protectedFrames = 0;
                human.Bottom = new Vector2(RoomX(80), top * 16);
                int shots = 0, attaches = 0, drops = 0, peak = 0, settled = 0, ticks = 0;
                for (; ticks < 640 && settled < 8; ticks++)
                {
                    var before = body.Bottom;
                    run.StepOwner(Vector2.Zero);
                    Require(!body.dead && body.statLife >= life && Vector2.Distance(before, body.Bottom) < 32,
                        "no warp or fall damage in the hook relay");
                    if (GetOptional(mobility, "Hook") is Projectile hook && hook.active)
                    {
                        Require(hook.owner == body.whoAmI, "relay uses the actor's hook");
                        bool attached = hook.ai[0] == 2;
                        int previous = Main.ProjectileUpdateLoopIndex;
                        try { Main.ProjectileUpdateLoopIndex = hook.whoAmI; hook.Update(hook.whoAmI); }
                        finally { Main.ProjectileUpdateLoopIndex = previous; }
                        if (!attached && hook.ai[0] == 2) attaches++;
                    }
                    if ((uint)Get(mobility, "Started") == Main.GameUpdateCount && Get(mobility, "Action").ToString() == "Hook") shots++;
                    if (NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility)) drops++;
                    // This is the same receiver guard the construction hand
                    // checks before claiming the airborne body for a local job.
                    bool supported = (bool)Get(nav, "Supported");
                    if (pit)
                    {
                        Require(body.Bottom.Y <= floor * 16 + 1, "brake onto the step above the pit");
                        if (drops == 1 && supported && OnFloor(body, floor - 2)) caughtStep = true;
                        if (drops == 1 && !caughtStep && !supported)
                            Require((bool)Get(nav, "RequiresReceiver"), "keep steering through the step descent");
                    }
                    if (!shortWall && drops == required && !supported)
                    {
                        Require((bool)Get(nav, "RequiresReceiver"), "keep lateral steering after the last detachment");
                        protectedFrames++;
                    }
                    peak = Math.Max(peak, Convert.ToInt32(Get(nav, "AgilityCells")));
                    if ((int)Get(nav, "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                    settled = supported && OnFloor(body, top) ? settled + 1 : 0;
                }
                Console.WriteLine($"AGILITY relay side={side} lane={lane} hooks={shots}/{attaches}/{drops} settled={settled} ticks={ticks} peak={peak} protected={protectedFrames}");
                Require(peak > 0 && peak <= 1024, "bounded hook relay survey");
                Require(Main.tile[X(-2), floor - 4].active() &&
                    (lane != RelayLane.ShortWeb || Main.tile[X(1), top + 9].active()) &&
                    (lane != RelayLane.ShaftWeb || Main.tile[X(1), top + 20].active()) &&
                    (lane != RelayLane.HangingVine || Main.tile[80, lip + 1].active()) &&
                    (lane != RelayLane.LowWeb || Main.tile[X(-1), lip + 3].active()), "relay preserves cuttable terrain");
                if (shortWall)
                    Require(settled == 8 && shots >= 2 && shots <= 3 && attaches == shots && drops == shots &&
                        !(bool)Get(nav, "RequiresReceiver"), "reach a clear crest without repeatedly firing into a blocked lane");
                else if (onStep || pit || lane == RelayLane.Open || lane == RelayLane.LowerLip || lane == RelayLane.HigherLip)
                    Require((!pit || caughtStep) && settled == 8 && protectedFrames > 1 && shots == required && attaches == shots && drops == shots &&
                        !(bool)Get(nav, "RequiresReceiver"),
                        "real catches reserve and then release the crest approach");
                else
                    Require(settled == 0 && shots == (lane == RelayLane.ShaftWeb ? 1 : 0),
                        "blocked leg never spends a shot on an obstructed hook lane");
            }
        }
    }
}
