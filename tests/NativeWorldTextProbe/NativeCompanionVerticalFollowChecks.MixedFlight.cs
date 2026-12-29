using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private const int TowerWall = 70, TowerRoof = 75;

        private enum TowerAction { Follow, Recall, Move, Cancel, Seal, Restrict, Terrace, LongRise, HookLift, Window }

        private static void MixedFlight(object context, object host, object profiles, Player human)
        {
            var failures = new List<Exception>();
            var hook = new Item(ItemID.SpookyHook);
            bool original = Main.projHook[hook.shoot], fall = human.stairFall;
            var current = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var zones = current.GetValue(null);
            void Check(string name, int inset, bool upper, TowerAction action = TowerAction.Follow,
                bool grapple = true, int mount = ItemID.WitchBroom, int wings = Starboard, bool boots = true)
            {
                try
                {
                    CrossTower(context, host, profiles, human, name, inset, upper, action, grapple, mount, wings, boots);
                }
                catch (Exception error) when (CaseFailure(error)) { failures.Add(error); }
                finally { human.stairFall = fall; current.SetValue(null, zones); }
            }

            try
            {
                Main.projHook[hook.shoot] = ContentSamples.ProjectilesByType[hook.shoot].aiStyle == 7;
                Check("tower-low", 23, false);
                Check("tower-high", 10, true);
                Check("tower-centre", 16, true, TowerAction.Recall);
                Check("tower-edge", 10, false);
                Check("tower-nohook", 23, false, grapple: false);
                Check("tower-noride", 10, true, mount: 0);
                Check("tower-wings", 16, false, grapple: false, mount: 0);
                // A single short-wing charge cannot cover both decks.
                // Carrying a taller UFO must not suppress the second launch.
                Check("tower-short", 16, false, grapple: false, mount: 0, wings: ItemID.CreativeWings, boots: false);
                Check("tower-short-ufo", 16, false, grapple: false, mount: ItemID.CosmicCarKey, wings: ItemID.CreativeWings, boots: false);
                Check("tower-long", 16, false, TowerAction.LongRise, mount: 0, wings: ItemID.CreativeWings, boots: false);
                Check("tower-pull", 23, false, TowerAction.HookLift, mount: 0, wings: ItemID.CreativeWings, boots: false);
                Check("tower-window", 16, false, TowerAction.Window, grapple: false, mount: 0, wings: ItemID.AngelWings, boots: false);
                Check("tower-angel", 10, true, wings: ItemID.AngelWings);
                Check("tower-nowings", 23, false, wings: 0);
                Check("tower-noboots", 23, false, boots: false);
                Check("tower-move", 10, true, TowerAction.Move);
                Check("tower-stop", 23, false, TowerAction.Cancel);
                Check("tower-open", 16, true, TowerAction.Seal);
                Check("tower-fence", 23, false, TowerAction.Restrict);
                Check("tower-terrace", 85, false, TowerAction.Terrace);
                try { BareShaft(context, host, profiles, human); }
                catch (Exception error) when (CaseFailure(error)) { failures.Add(error); }
            }
            finally { Main.projHook[hook.shoot] = original; }
            if (failures.Count > 0) throw new AggregateException(failures);
        }

        // There is no intermediate platform route in this two-tile shaft.
        // Waiting indefinitely for one would suppress the legal direct lift.
        private static void BareShaft(object context, object host, object profiles, Player human)
        {
            const int floor = 87, wall = 70;
            var goal = new Vector2((wall + 20) * 16, (floor - 4) * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "bare-shaft",
                new Vector2(wall * 16 - 10, floor * 16), goal, () =>
                {
                    Fill(20, 150, floor, TileID.Stone);
                    for (int y = floor - 12; y < floor; ++y)
                    {
                        Fill(wall - 3, wall - 3, y, TileID.Stone);
                        Fill(wall, wall + 1, y, TileID.Stone);
                        if (y >= floor - 4) Fill(wall + 10, wall + 50, y, TileID.Stone);
                    }
                }))
            {
                var body = run.Body;
                body.armor[4] = new Item(ItemID.AngelWings);
                int clear = -1, used = 0, peak = 0, stable = 0;
                for (int tick = 0; tick < 590 && !body.dead && stable < 20; ++tick)
                {
                    run.Step();
                    peak = Math.Max(peak, (int)Get(Navigator(run.Actor), "ExitCells"));
                    if (body.wingsLogic != 0 && body.wingTime < body.wingTimeMax && body.controlJump) used++;
                    if (clear < 0 && body.Bottom.Y <= (floor - 12) * 16) clear = tick;
                    stable = OnFloor(body, floor - 4) && Math.Abs(body.Bottom.X - goal.X) <= 36 &&
                        body.velocity.LengthSquared() < .0001f ? stable + 1 : 0;
                }
                Console.WriteLine($"NAV bare shaft wing={used} clear={clear} stable={stable} peak={peak} feet={body.Bottom}");
                Require(!body.dead && peak <= 512 && used > 0 && clear >= 0 && stable == 20 && run.NativeRelocations == 0,
                    "clear a bare shaft by direct wing flight when no platform route exists");
            }
        }

        private static void CrossTower(object context, object host, object profiles, Player human,
            string name, int inset, bool upper, TowerAction action, bool grapple, int mount, int wings, bool boots)
        {
            const int wall = TowerWall * 16, roof = TowerRoof * 16, gate = TowerWall + 6;
            bool terrace = action == TowerAction.Terrace, move = action == TowerAction.Move;
            bool cancel = action == TowerAction.Cancel, seal = action == TowerAction.Seal;
            bool restrict = action == TowerAction.Restrict;
            bool pull = action == TowerAction.HookLift, window = action == TowerAction.Window;
            bool longRise = action == TowerAction.LongRise || pull || window;
            int span = window ? 18 : longRise ? 14 : 10;
            // A 19-tile first rise needs the hook. The 18+18 case has
            // two wing landings but the roof starts outside the snapshot.
            int middle = pull ? 9 : span;
            var start = new Vector2(wall - inset, roof + (terrace ? 19 : 2 * span) * 16);
            var goal = new Vector2(wall + (upper || terrace || longRise ? 24.55f : 33f) * 16,
                roof + (terrace || longRise ? 2 * span : upper ? 16 : 24) * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, goal, () =>
            {
                BuildTower(span, middle);
                if (seal)
                    for (int y = TowerRoof - 3; y < TowerRoof; ++y) Fill(gate, gate, y, TileID.Stone);
            }, worldWidth: 215))
            {
                var body = run.Body;
                var actor = run.Actor;
                var profile = (CompanionProfile)Get(actor, "Profile");
                var mobility = Get(actor, "Mobility");
                var nav = Navigator(actor);
                body.armor[0] = new Item(ItemID.SolarFlareHelmet);
                body.armor[1] = new Item(ItemID.SolarFlareBreastplate);
                body.armor[2] = new Item(ItemID.SolarFlareLeggings);
                if (boots) { body.armor[3] = new Item(ItemID.TerrasparkBoots); body.armor[3].Prefix(68); }
                if (wings != 0) { body.armor[4] = new Item(wings); body.armor[4].Prefix(68); }
                if (grapple) body.miscEquips[4] = new Item(ItemID.SpookyHook);
                if (mount != 0) body.miscEquips[3] = new Item(mount);
                if (!(bool)Get(Get(actor, "Preferences"), "PathLineEnabled")) ToggleLine(host, actor);
                if (action == TowerAction.Recall)
                {
                    var settings = NativeCompanionAutoTeleportChecks.Preferences();
                    settings.AutoTeleportBlockedSeconds = 5;
                    Require((bool)Call(host, "SetBehavior", profile.Id, settings), name + " enable blocked recall");
                }

                int first = -1, top = -1, cross = -1, stable = 0, caught = 0, released = 0, mounted = 0;
                int captures = 0, exits = 0, local = 0, visible = 0, dotted = 0, frames = 0;
                int climbed = 0, currentLine = 0, longestLine = 0, transport = 0, stopped = -1;
                int snapshots = 0;
                bool onDeck = false, recharged = false, usedAgain = false;
                if (restrict) PublishZone(host, gate, TowerRoof - 3, gate, TowerRoof - 1, "Move");
                Vector2 stop = Vector2.Zero;
                // The owner's only movement is a native platform drop. No
                // actor position, flight time or grapple state is injected.
                for (int t = 0; t < 1000 && !body.dead; ++t)
                {
                    if (cancel && stopped < 0 && currentLine >= 6)
                    {
                        stopped = t;
                        stop = body.Center;
                        Require((bool)Call(host, "SetManualFollow", profile.OwnerId, profile.Id, false), name + " cancel");
                    }
                    if (restrict && t == 200) PublishZone(host, 0, 0, 0, 0, "None");
                    if (seal && t == 200)
                        for (int y = TowerRoof - 3; y < TowerRoof; ++y) Main.tile[gate, y] = new Tile();
                    run.Step(down: move && t >= 55 && human.Bottom.Y < roof + 24 * 16 - 42);
                    frames++;
                    if (AdvanceFollowHook(mobility, body)) caught++;
                    if (NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility)) released++;
                    if (body.mount.Active) mounted++;
                    if (wings == ItemID.CreativeWings && top < 0)
                    {
                        if (first >= 0 && OnFloor(body, TowerRoof + middle) && body.wingTime == body.wingTimeMax)
                            recharged = true;
                        if (recharged && body.Bottom.Y < roof + middle * 16 && body.wingTime < body.wingTimeMax) usedAgain = true;
                    }
                    if (terrace && first < 0)
                    {
                        Require(body.Bottom.Y <= roof + 321, name + " sank through the starting platform");
                        if (mounted > 0 && !body.mount.Active && OnFloor(body, TowerRoof + 20)) onDeck = true;
                    }
                    if (first < 0 && body.Bottom.Y <= roof + middle * 16) first = t;
                    if (top < 0 && body.Bottom.Y <= roof) top = t;
                    if (cross < 0 && body.Left.X >= wall + 14 * 16) cross = t;
                    if ((seal || restrict) && t < 200)
                        Require(body.Right.X <= gate * 16, $"{name} closed passage at {t} feet={body.Bottom}");
                    Require(!body.lavaWet && !body.honeyWet && run.NativeRelocations == 0,
                        $"{name} unsafe crossing at {t} feet={body.Bottom} teleports={run.NativeRelocations}");
                    int copied = CapturedCells(actor);
                    if (copied > 0) snapshots++;
                    captures = Math.Max(captures, copied);
                    exits = Math.Max(exits, (int)Get(nav, "ExitCells"));
                    local = Math.Max(local, (int)Get(nav, "AgilityCells"));
                    transport = Math.Max(transport, (int)Get(nav, "TransportCells"));
                    bool shown = (bool)Call(host, "TryPreparePathLine", actor);
                    bool rising = stopped < 0 && top < 0 && body.velocity.Y < -1 &&
                        body.Bottom.Y < start.Y - 20 && body.Bottom.Y > roof + 16;
                    if (rising) climbed++;
                    bool connected = false;
                    if (shown)
                    {
                        var view = Get(host, "pathView");
                        int count = (int)Get(view, "Count"), forecast = (int)Get(view, "ShortCount");
                        Require(forecast >= 1 && forecast <= 121 && count >= forecast && count - forecast <= 128 &&
                            (int)Get(view, "RouteReads") <= 224, name + " path work");
                        if (top < 0 && count > 1) visible++;
                        if (top < 0 && (int)Get(view, "RouteStart") >= 0) dotted++;
                        if (rising && (int)Get(view, "RouteStart") == 0)
                            connected = TowerAscentLine(body, (Vector2[])Get(view, "Points"), count);
                    }
                    currentLine = connected ? currentLine + 1 : 0;
                    longestLine = Math.Max(longestLine, currentLine);
                    // Standby can brake and display a new local forecast. Its
                    // anchor and route must no longer lead across the tower.
                    if (stopped >= 0)
                    {
                        var anchor = (Vector2)Get(Get(actor, "Behavior"), "anchor");
                        var kind = Get(Get(nav, "acceptance"), "Kind");
                        var aim = (Vector2)Get(nav, "lastGoal");
                        if (t == stopped || t == stopped + 30 || t == stopped + 99)
                            Console.WriteLine($"NAV standby {t} stop={stop} anchor={anchor} kind={kind} aim={aim} feet={body.Bottom} " +
                                $"move={body.controlLeft}/{body.controlRight}/{body.controlJump}/{body.controlHook} line={shown}");
                        Require(kind.ToString() == "Standby" && anchor == stop && aim == stop + new Vector2(0, body.height / 2f) &&
                            body.Right.X <= wall, name + " stale Follow goal or crossing");
                        if (t == stopped + 99) break;
                    }
                    stable = Math.Abs(body.Bottom.X - human.Bottom.X) <= 36 && Math.Abs(body.Bottom.Y - human.Bottom.Y) <= 1 &&
                        body.velocity.LengthSquared() < .0001f ? stable + 1 : 0;
                    if (!cancel && stable >= 20) break;
                }
                Console.WriteLine($"NAV mixed {name} t={frames} first={first} roof={top} cross={cross} stable={stable} " +
                    $"caught={caught} released={released} ride={mounted} recharge={recharged}/{usedAgain} line={visible}/{dotted} climb={longestLine}/{climbed} " +
                    $"work={captures}/{exits}/{local}/{transport} snapshots={snapshots} " +
                    $"feet={body.Bottom} goal={human.Bottom} teleports={run.NativeRelocations}");
                Require(!body.dead && captures <= 96 * 64 && exits <= 512 && local <= 1024 && transport <= 320, name + " navigation budget");
                if (cancel)
                {
                    Require(stopped >= 0 && frames == stopped + 100 && cross < 0 &&
                        (int)Call(host, "EffectiveFollow", profile) == 0, name + " stop");
                    return;
                }
                Require(first >= 0 && top > first && cross > top && stable >= 20 &&
                    Math.Abs(human.Bottom.Y - (move ? roof + 24 * 16 : goal.Y)) <= 1, name + " two decks, passage and arrival");
                Require(visible > 0 && dotted > 0, name + " rising route missing");
                if (terrace) Require(onDeck, name + " missing mounted descent and actual dismount");
                // A hook can replace a short wing's second launch. Either
                // legal handoff must still carry the body to the far side.
                if (window) Require(snapshots >= 2, name + " missing follow-up capture");
                else if (pull) Require(caught > 0 && released > 0 && caught <= 3, name + " hook did not carry through");
                else if (longRise) Require(usedAgain || caught > 0 && released > 0, name + " no wing or grapple handoff");
                else if (wings == ItemID.CreativeWings) Require(usedAgain, name + " no intermediate recharge and second launch");
                // Require guidance for at least half of a normal uninterrupted
                // two-storey flight (48 rising updates with both wing types).
                else if (wings != 0 && !move && !seal && !restrict)
                    Require(longestLine >= 24, name + " no continuous route during actual ascent");
            }
        }

        private static bool TowerAscentLine(Player body, Vector2[] points, int count)
        {
            // A path flashed before takeoff, a stale ground leg or a line
            // across the glass cannot count as guidance through the opening.
            if (points[0] != body.Center + body.netOffset) return false;
            for (int i = 1; i < count; ++i)
            {
                var feet = points[i] - points[0] + body.Bottom;
                if (feet.X < (TowerWall - 2) * 16 || feet.X > TowerWall * 16 || feet.Y > body.Bottom.Y + 2)
                    return false;
                if (feet.Y <= body.Bottom.Y - 16) return true;
            }
            return false;
        }

        // Two aligned two-tile openings, a three-tile passage and a
        // different stack of one-way landings on the far side.
        private static void BuildTower(int span, int middle)
        {
            void Row(int left, int right, int y, ushort type) => Fill(TowerWall + left, TowerWall + right, TowerRoof + y, type);
            void Unit(int x, int y, ushort type, int fx = 0, int fy = 0, int slope = 0)
            {
                Row(x, x, y, type);
                var tile = Main.tile[TowerWall + x, TowerRoof + y];
                tile.frameX = (short)fx; tile.frameY = (short)fy;
                if (slope != 0) tile.slope((byte)slope);
            }
            Row(-50, 125, 44, TileID.Stone);
            Row(-40, 13, -4, TileID.Glass);
            for (int y = 0; y < 44; y++)
            {
                foreach (int x in new[] { -12, 0, 4, 8, 12, 13 }) Unit(x, y, TileID.Glass);
                if (y > 0)
                    for (int x = 1; x < 12; x++)
                    {
                        if (x % 4 == 0) continue;
                        var tile = Main.tile[TowerWall + x, TowerRoof + y];
                        tile.liquid = 255; tile.liquidType(x < 4 ? 2 : x < 8 ? 1 : 0);
                    }
                if (y >= 11) Unit(15, y, TileID.Rope);
            }
            int previous = 0;
            for (int level = 0; level * span <= 40; ++level)
            {
                int y = level == 1 ? middle : level * span;
                Row(-12, -3, y, TileID.Glass);
                Unit(-2, y, TileID.Platforms, 54, 252);
                Unit(-1, y, TileID.Platforms, 72, 252);
                if (y == 0) continue;
                Row(-7, -5, y - 1, TileID.Glass);
                Unit(-8, y - 1, TileID.Platforms, 0, 252, 2);
                Unit(-4, y - 1, TileID.Platforms, 0, 252, 1);
                for (int x = -3; x <= -2; x++)
                    for (int j = 1; j <= 3; j++) Unit(x, y - j, TileID.DisplayDoll, (x + 3) * 18, (3 - j) * 18);
                for (int x = -3; x <= -1; x++)
                    for (int j = 1; j <= 3; j++) Unit(x, previous + j, TileID.Painting3X3, (x + 3) * 18, (j - 1) * 18);
                previous = y;
            }
            for (int x = 1; x <= 9; x += 4) Row(x, x + 2, 0, TileID.Platforms);
            int bottom = Math.Max(24, 2 * span);
            for (int y = 0; y <= bottom; y += 4)
            {
                Row(y == 0 ? 14 : y == 8 ? 16 : 17, 18, y, TileID.Platforms);
                Row(19, 95, y, TileID.PlanterBox);
            }
            Row(17, 95, bottom + 1, TileID.Glass);
            for (int y = bottom + 2; y < 44; y++) Row(17, 95, y, TileID.Stone);
        }
    }
}
