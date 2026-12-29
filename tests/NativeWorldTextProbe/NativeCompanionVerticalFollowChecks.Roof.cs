using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // Same solid roofs, target and body for the wingless control and
        // the equipped companion. No door, teleport or manual AI input.
        private static void RoofDetours(object host, object profiles, Player human)
        {
            var type = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones");
            var field = type?.GetField("current", ReflectionMembers);
            if (field != null)
                NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(field.GetValue(null), "Ready"); });
            var saved = field?.GetValue(null);
            bool all = true;
            try
            {
                foreach (bool balcony in new[] { false, true })
                    for (int variant = 0; variant < (field == null ? 2 : 4); variant++)
                    {
                        if (field != null)
                        {
                            int x = variant == 2 ? 140 : 48;
                            PublishZone(host, x, 85, x + 1, 87, variant > 1 ? "Move" : "None");
                        }
                        all &= FollowRoof(host, profiles, human, balcony, variant);
                    }
                if (field != null) PublishZone(host, 0, 0, 0, 0, "None");
                all &= ReturnAroundWall(host, profiles, human, false);
                all &= ReturnAroundWall(host, profiles, human, true);
                all &= FollowRoof(host, profiles, human, false, 4);
                all &= FollowRoof(host, profiles, human, false, 5);
            }
            finally { field?.SetValue(null, saved); }
            Require(all, "both roof detours must reach the same side with and without wings or unrelated marks");
        }

        private static bool FollowRoof(object host, object profiles, Player human, bool balcony, int variant)
        {
            const int ground = 94;
            int start = balcony ? 83 : ground;
            int ridge = balcony ? 75 : 67;
            int high = balcony ? 67 : 71;
            int end = ridge + (ground - 4 - high);
            var target = new Vector2(RoomX(balcony ? 90 : 60), (balcony ? 82 : high) * 16);
            using (var run = new Scenario(host, profiles, human, $"roof-{(balcony ? 1 : 0)}-{variant}",
                RoomX(59), start, () =>
                {
                    Fill(26, 130, ground, TileID.Stone);
                    if (balcony)
                    {
                        Fill(26, 61, start - 5, TileID.Stone);
                        Fill(53, 61, start, TileID.Stone);
                        for (int y = start - 4; y < ground - 6; y++) Fill(61, 61, y, TileID.Stone);
                        for (int x = 62; x < ridge; x++)
                        {
                            int y = high + ridge - x;
                            Fill(x, x, y, TileID.Stone);
                            Main.tile[x, y].slope(2);
                        }
                    }
                    else Fill(25, ridge, high, TileID.Stone);
                    for (int x = ridge; x <= end; x++)
                    {
                        int y = high + x - ridge;
                        Fill(x, x, y, TileID.Stone);
                        if (x != ridge) Main.tile[x, y].slope(1);
                    }
                }, variant == 0 ? 0 : Starboard))
            {
                human.Bottom = target;
                var body = run.Body;
                var nav = Navigator(run.Actor);
                int landed = -1, exit = -1, settled = 0, launches = 0, blocked = 0, plans = 0, lost = 0, changed = -1;
                int invaded = 0, relaunched = -1, maxScan = 0;
                var liftCells = nav.GetType().GetProperty("LiftCells", ReflectionMembers);
                bool flying = false, rejected = false;
                object route = null;
                float maxX = 0;
                for (int t = 0; t < 1100 && settled < 16; t++)
                {
                    var before = body.Bottom;
                    if (variant == 4 && changed < 0 && route != null && OnFloor(body, ground))
                    {
                        // A real build edit has opened the original shaft.
                        // Neither a timer nor finishing the detour is necessary.
                        Fill(52, 66, high, TileID.Platforms);
                        changed = t;
                    }
                    if (variant == 5 && changed < 0 && relaunched >= 0)
                    {
                        // Move the owner down three tiles during the actual
                        // climb. The detour's turn is above this new ledge.
                        for (int x = 55; x <= 63; x++) Main.tile[x, high].active(false);
                        Fill(55, 63, high + 3, TileID.Stone);
                        target.Y += 48;
                        changed = t;
                    }
                    run.StepOwner(new Vector2(0, MathHelper.Clamp(target.Y - human.Bottom.Y, 0f, 3f)));
                    if (liftCells != null) maxScan = Math.Max(maxScan, (int)liftCells.GetValue(nav));
                    var after = body.Bottom;
                    if (variant == 3 && body.Hitbox.Intersects(new Rectangle(48 * 16, 85 * 16, 32, 48))) invaded++;
                    var next = GetOptional(nav, "route");
                    bool flight = (bool)Get(nav, "Flying"), stop = (bool)Get(nav, "FlightBlocked");
                    if (flight && !flying) launches++;
                    if (flight && !flying && plans > 0) relaunched = t;
                    if (stop && !rejected) blocked++;
                    if (next != null && !ReferenceEquals(next, route)) plans++;
                    if (route != null && next == null && flight) lost++;
                    if ((variant <= 1 || variant == 3 && balcony) && (flight != flying || rejected != stop || !ReferenceEquals(next, route) || t % 150 == 0) &&
                        launches + plans < 12)
                    {
                        var program = Get(nav, "program");
                        var points = next == null ? null : (Vector2[])Get(next, "Points");
                        Console.WriteLine($"ROOF step {balcony}/{variant} t={t} pos={before}->{after} " +
                            $"route={(points == null ? "-" : Get(next, "Cursor") + "/" + points.Length)} " +
                            $"plan={Get(program, "Kind")}/{Get(program, "Direction")} flight={flight}/{stop} " +
                            $"keys={body.controlLeft}/{body.controlRight}/{body.controlJump} v={body.velocity}");
                    }
                    route = next; flying = flight; rejected = stop;
                    maxX = Math.Max(maxX, after.X);
                    if (landed < 0 && OnFloor(body, ground)) landed = t;
                    if (exit < 0 && after.X >= end * 16) exit = t;
                    if (Math.Abs(after.X - target.X) < 64 && Math.Abs(after.Y - target.Y) < 64 && (bool)Get(nav, "Supported"))
                        settled++;
                    else settled = 0;
                    if ((int)Get(nav, "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"ROOF balcony={balcony} variant={variant} feet={body.Bottom} target={target} maxX={maxX} " +
                    $"floor={landed} exit={exit} settled={settled} launches={launches} rejected={blocked} routes={plans} lost={lost} " +
                    $"changed={changed} relaunch={relaunched} markedFrames={invaded} peakColumnAndCrossingCells={maxScan}");
                int span = (body.width + 15) / 16 + 1, rows = (body.height + 15) / 16 + 1;
                Require(maxScan <= span * 65 + rows * (96 + span) && (variant != 0 || maxScan == 0),
                    "one bounded shaft and crossing per tick, no wing work for a walker");
                if (variant == 4) return changed >= 0 && relaunched >= changed && exit < 0 && settled >= 16;
                if (variant == 5) return changed > exit && exit >= 0 && launches == 2 && settled >= 16;
                if (balcony && variant == 3 && landed > 220) return false;
                return landed >= 0 && exit >= landed && settled >= 16 && invaded == 0 &&
                    (variant == 0 || relaunched >= exit && blocked <= 1);
            }
        }

        // The return path runs in the opposite direction, under a solid
        // horizontal shelf. The same stairs work for an unequipped actor.
        private static bool ReturnAroundWall(object host, object profiles, Player human, bool wings)
        {
            const int floor = 94, deck = 83, roof = 82;
            using (var run = new Scenario(host, profiles, human, wings ? "wing-U" : "walk-U", RoomX(100), deck, () =>
            {
                Fill(26, 130, floor, TileID.Stone);
                Fill(98, 130, deck - 5, TileID.Stone);
                Fill(98, 106, deck, TileID.Stone);
                for (int y = deck - 4; y < floor - 6; y++) Fill(98, 98, y, TileID.Stone);
                Fill(70, 97, roof, TileID.Stone);
                Fill(63, 68, 90, TileID.Platforms);
                Fill(65, 69, 86, TileID.Platforms);
            }, wings ? Starboard : 0))
            {
                human.Bottom = new Vector2(RoomX(85), roof * 16);
                var body = run.Body;
                var nav = Navigator(run.Actor);
                int landed = -1, exit = -1, lift = -1, settled = 0, routes = 0;
                object prior = null;
                for (int t = 0; t < 1100 && settled < 16; t++)
                {
                    run.StepOwner(Vector2.Zero);
                    var next = GetOptional(nav, "route");
                    if (next != null && !ReferenceEquals(prior, next)) routes++;
                    prior = next;
                    if (landed < 0 && OnFloor(body, floor)) landed = t;
                    if (exit < 0 && body.Right.X <= 70 * 16) exit = t;
                    if (lift < 0 && (bool)Get(nav, "FlightDelivered")) lift = t;
                    settled = OnFloor(body, roof) && Math.Abs(body.Center.X - human.Center.X) <= 48 ? settled + 1 : 0;
                    if ((int)Get(nav, "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"ROOF U wings={wings} feet={body.Bottom} floor={landed} exit={exit} settled={settled} lift={lift} routes={routes}");
                return landed >= 0 && exit > landed && settled >= 16 && (!wings || lift >= exit);
            }
        }
    }
}
