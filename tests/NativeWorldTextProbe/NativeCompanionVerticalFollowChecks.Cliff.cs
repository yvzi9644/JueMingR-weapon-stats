using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // A narrow shelf below a high bank. There is no staircase or
        // standable route: a steep climb has to use the open air outside.
        private static void CliffFlights(object host, object profiles, Player human)
        {
            var field = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(field.GetValue(null), "Ready"); });
            var saved = field.GetValue(null);
            bool all = true;
            try
            {
                PublishZone(host, 0, 0, 0, 0, "None");
                foreach (int sign in new[] { 1, -1 })
                {
                    all &= FlightPastCliff(host, profiles, human, sign, 1, Starboard);
                    all &= FlightPastCliff(host, profiles, human, sign, 3, ItemID.AngelWings);
                    all &= FlightPastCliff(host, profiles, human, sign, 6, Starboard);
                }
                all &= FlightPastCliff(host, profiles, human, 1, 0, ItemID.AngelWings);
                all &= FlightPastCliff(host, profiles, human, 1, 4, Starboard);
                all &= FlightPastCliff(host, profiles, human, -1, 5, Starboard);
                all &= FlightPastCliff(host, profiles, human, 1, 2, Starboard);
                all &= FlightPastCliff(host, profiles, human, -1, 7, Starboard);
                all &= FlightPastCliff(host, profiles, human, 1, 6, Starboard, fenced: true);
                all &= FlightPastCliff(host, profiles, human, -1, 6, Starboard, changeOwner: true);
                all &= FlightPastCliff(host, profiles, human, 1, 6, ItemID.CreativeWings, refill: true);
                all &= FlightPastCliff(host, profiles, human, 1, 4, ItemID.CreativeWings, refill: true);
                all &= FlightPastCliff(host, profiles, human, 1, 4, Starboard, fenced: true);
                all &= CliffNearExit(host, profiles, human, 1);
                all &= CliffNearExit(host, profiles, human, -1);
            }
            finally { field.SetValue(null, saved); }
            Require(all, "finite wings detour outside the bank, clear the lip and settle near the owner");
        }

        // The preferred direction has many open-looking columns whose caps
        // are far above the shelf. The opposite opening is only two tiles
        // away and must be considered under the same per-tick work limit.
        private static bool CliffNearExit(object host, object profiles, Player human, int sign)
        {
            const int floor = 91, destination = 68;
            int X(int offset) => 80 + sign * offset;
            using (var run = new Scenario(host, profiles, human, $"near-exit-{sign}", RoomX(80), floor, () =>
            {
                Fill(30, 130, 114, TileID.Stone);
                Fill(80, 80, floor, TileID.Stone);
                Fill(80, 80, 87, TileID.Stone);
                for (int x = 2; x <= 15; x++) Fill(X(x), X(x), 70, TileID.Stone);
                for (int x = 16; x <= 34; x++) Fill(X(x), X(x), destination, TileID.Stone);
            }, Starboard))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                human.Bottom = new Vector2(RoomX(X(24)), destination * 16);
                int outward = -1, peak = 0, drop = -1, settled = 0;
                for (int frame = 0; frame < 400 && settled < 16; frame++)
                {
                    var before = body.Bottom;
                    run.StepOwner(Vector2.Zero);
                    Require(!body.dead && Vector2.Distance(before, body.Bottom) < 32, "no relocation around a low obstruction");
                    peak = Math.Max(peak, Convert.ToInt32(GetOptional(nav, "ExitCells")));
                    if (outward < 0 && (bool)Get(nav, "FlightDelivered") && body.velocity.X * sign < 0 &&
                        (sign > 0 ? body.controlLeft : body.controlRight)) outward = frame;
                    if (drop < 0 && body.Bottom.Y > (floor + 1) * 16) drop = frame;
                    settled = OnFloor(body, destination) && Math.Abs(body.Center.X - human.Center.X) <= 48 ? settled + 1 : 0;
                    if ((int)Get(nav, "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"CLIFF nearest sign={sign} peak={peak} outward={outward} drop={drop} settled={settled} feet={body.Bottom}");
                return peak <= 512 && outward == 0 && drop < 0 && settled == 16;
            }
        }

        private static bool FlightPastCliff(object host, object profiles, Player human, int sign, int width, int wings,
            bool fenced = false, bool changeOwner = false, bool refill = false)
        {
            const int floor = 91, high = 76, outside = 114;
            int X(int x) => 80 + x * sign;
            void Strip(int x, int end, int y) => Fill(Math.Min(X(x), X(end)), Math.Max(X(x), X(end)), y, TileID.Stone);
            string name = fenced ? $"cliff-mark-{width}" : changeOwner ? "cliff-return" : refill ? $"cliff-fuel-{width}" : $"cliff-{sign}-{width}";
            using (var run = new Scenario(host, profiles, human, name, RoomX(X(-2)), floor, () =>
            {
                Fill(30, 130, outside, TileID.Stone);
                for (int y = floor; y < outside; y++) Strip(-2, 36, y);
                if (width == 7) Strip(-28, -3, floor);
                for (int y = high; y < floor; y++) Strip(0, 36, y);
                if (width == 1) Strip(-1, -1, high + 4);
                if (width == 4) Strip(-width, -1, floor - 4);
                else if (width > 1)
                    for (int y = high; y <= high + 6; y++)
                        Strip(-width + (high + 6 - y) / 3, -1, y);
                if (width == 5)
                    for (int y = high - 4; y < high; y++) Strip(-3, 3, y);
                if (width == 2)
                {
                    // A higher overhang closes the first shaft just over
                    // the target height. Only a farther shaft can crest it.
                    for (int y = high - 4; y < high; y++) Strip(0, 2, y);
                    Strip(-5, -1, high - 4);
                }
            }, wings))
            {
                var body = run.Body;
                var nav = Navigator(run.Actor);
                if (fenced) PublishZone(host, 75, 70, 75, floor - 1, "Move");
                Require(body.wingTimeMax > 0 && !body.empressBrooch && !body.mount.Active, "native finite wings equipped");
                human.Bottom = new Vector2(RoomX(X(24)), high * 16);
                int lifts = 0, hits = 0, reverse = -1, cleared = -1, settled = 0, low = 0;
                int frames = 0, routes = 0;
                int peak = 0, searches = 0;
                var cellCount = nav.GetType().GetProperty("ExitCells", ReflectionMembers);
                bool flying = false, rejected = false;
                object route = null;
                float start = body.Center.X;
                float outward = 0;
                int redirected = -1, replaced = -1;
                // With only six pixels of overhead space a native lift never
                // begins. Keep the restriction for multiple complete ground
                // plans, then require this same body to recover at once.
                bool lowRestriction = width == 4 && (refill || fenced);
                int release = lowRestriction ? 150 : 80;
                int firstFall = -1;
                for (; frames < 590 && settled < 16; frames++)
                {
                    var previous = body.Bottom;
                    if (fenced && frames == release) PublishZone(host, 0, 0, 0, 0, "None");
                    if (changeOwner && frames == reverse + 3 && reverse >= 0)
                    {
                        redirected = frames;
                        human.Bottom = new Vector2(RoomX(X(-2)), floor * 16);
                    }
                    if (refill && replaced < 0 && (lowRestriction ? frames == release : hits > 0 && OnFloor(body, floor)))
                    {
                        replaced = frames;
                        body.armor[3] = new Item(Starboard);
                    }
                    run.StepOwner(Vector2.Zero);
                    int cells = cellCount == null ? 0 : (int)cellCount.GetValue(nav);
                    peak = Math.Max(peak, cells);
                    if (cells > 32) searches++;
                    if (lowRestriction && frames < release && firstFall < 0 && body.Bottom.Y > floor * 16 + 8)
                        firstFall = frames;
                    if (fenced && frames < release)
                        Require(body.Left.X >= 76 * 16 || body.Top.Y >= floor * 16, "a marked shaft blocks the outward manoeuvre");
                    Require(!body.dead && Vector2.Distance(previous, body.Bottom) < 32, "climb uses the real native body, no recall");
                    bool flight = (bool)Get(nav, "Flying"), blocked = (bool)Get(nav, "FlightBlocked");
                    var next = GetOptional(nav, "route");
                    if (flight && !flying) lifts++;
                    if (blocked && !rejected) hits++;
                    if (next != null && !ReferenceEquals(route, next)) routes++;
                    if (OnFloor(body, outside)) low++;
                    if (reverse < 0 && flight && (sign > 0 ? body.controlLeft : body.controlRight) && body.velocity.X * sign < 0) reverse = frames;
                    if (refill && replaced < 0) Require(reverse < 0, "insufficient real wing reserve cannot start an outward lift");
                    if (redirected >= 0)
                    {
                        Require(!flight && (body.Center.X - start) * sign >= -16, "changed destination revokes outward steering");
                        if (OnFloor(body, floor))
                        {
                            Console.WriteLine($"CLIFF owner change t={redirected} settled={frames} feet={body.Bottom}");
                            return true;
                        }
                    }
                    outward = Math.Max(outward, (start - body.Center.X) * sign);
                    if (cleared < 0 && body.Bottom.Y <= high * 16 && (body.Center.X - RoomX(X(0))) * sign > 0) cleared = frames;
                    settled = OnFloor(body, high) && Math.Abs(body.Center.X - human.Center.X) <= 48 ? settled + 1 : 0;
                    if (sign == 1 && frames < 180 && (flight != flying || blocked != rejected || next != route ||
                        frames % 30 == 0 || frames == reverse || frames == cleared))
                        Console.WriteLine($"CLIFF step width={width} t={frames} feet={previous}->{body.Bottom} v={body.velocity} " +
                            $"keys={body.controlLeft}/{body.controlRight}/{body.controlJump} flight={flight}/{blocked} fuel={body.wingTime} " +
                            $"plan={Get(Get(nav, "program"), "Kind")} route={next != null} stall={Get(nav, "NoProgressFrames")}");
                    flying = flight; rejected = blocked; route = next;
                    if ((int)Get(nav, "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"CLIFF result sign={sign} width={width} wings={wings} lifts={lifts} hits={hits} " +
                    $"reverse={reverse} outward={outward} low={low} routes={routes} cleared={cleared} settled={settled} frames={frames} " +
                    $"fenced={fenced} firstFall={firstFall} peak={peak} searches={searches} feet={body.Bottom}");
                Require(peak <= 512 && (width != 0 || peak == 0), "bounded local exit work and no search on an open lift");
                if (width == 7) return settled == 16 && cleared >= 0 && hits <= 1 && outward >= 7 * 16 - 24;
                if (lowRestriction && (firstFall >= 0 || reverse < release || hits != 0)) return false;
                return !changeOwner && (!refill || replaced > 0) && settled == 16 && cleared >= 0 && low == 0 &&
                    (width == 0 || reverse >= 0 && reverse < cleared && hits <= (fenced || refill ? 2 : 1));
            }
        }
    }
}
