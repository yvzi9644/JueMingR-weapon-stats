using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void SimpleOriginalDescent(object context, object host, object profiles, Player owner, bool bent = false)
        {
            const int upper = 80, lower = 98;
            var start = new Vector2(112 * 16 + (bent ? 5 : 8), upper * 16);
            var arrival = new Vector2(bent ? 114 * 16 + 8 : start.X, lower * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, owner, bent ? "bent-native-down" : "simple-native-down", start, arrival, () =>
            {
                Fill(bent ? 90 : 96, bent ? 112 : 129, upper, TileID.Platforms);
                Fill(90, 150, lower, TileID.Stone);
                if (bent)
                {
                    for (int y = 72; y <= 90; y++) Fill(113, 113, y, TileID.Stone);
                    Fill(111, 112, 96, TileID.Stone);
                }
            }, worldWidth: 320))
            {
                Require(!(bool)Get(Get(run.Actor, "Preferences"), "AutoTeleportEnabled"), "automatic teleport is off");
                bool reaches = true;
                if (bent)
                {
                    var route = SearchNative(run.Actor, run.Body, start, arrival);
                    var points = (Vector2[])Get(route, "FootPoints");
                    reaches = Get(route, "Status").ToString() == "Reached" && points.Length > 0 &&
                        Vector2.Distance(points[points.Length - 1], arrival) <= .5f &&
                        System.Linq.Enumerable.Any(System.Linq.Enumerable.Cast<object>((Array)Get(route, "Moves")), move => move.ToString() == "PlatformDrop");
                }
                var ticks = new List<long>();
                int firstDown = -1, passage = -1, landed = -1, continued = -1;
                int cells = 0, peak = 0;
                Vector2 firstBodyLanding = default;
                for (int f = 0; f < 400; f++)
                {
                    ticks.Add(run.Step(landed < 0 ? 0 : NativeAxisTo(owner, arrival.X + 80)));
                    int captured = CapturedCells(run.Actor);
                    cells += captured;
                    peak = Math.Max(peak, captured);
                    var body = run.Body;
                    if (firstDown < 0 && body.controlDown) firstDown = f;
                    if (passage < 0 && body.Bottom.Y - start.Y > 8f && body.velocity.Y > 0) passage = f;
                    if (landed < 0 && OnFloor(body, lower) && Math.Abs(body.velocity.Y) <= 1f)
                    {
                        firstBodyLanding = body.Bottom;
                        landed = f;
                    }
                    if (landed >= 0 && body.Bottom.X - firstBodyLanding.X >= 32f && OnFloor(body, lower) &&
                        Math.Abs(body.Bottom.X - owner.Bottom.X) < 64f)
                    {
                        continued = f;
                        break;
                    }
                    if (f == 0 || f == firstDown || f == passage || f == landed || f == 120 || f == 399)
                        Console.WriteLine($"NAV196 SIMPLE bent={bent} f={f} body={body.Bottom}/{body.velocity} owner={owner.Bottom} " +
                            $"Down={body.controlDown} route={RouteStep(run.Actor)} cells={cells}");
                }
                Console.WriteLine($"NAV196 SIMPLE bent={bent} down={firstDown} pass={passage} landed={landed} follow={continued} " +
                    $"teleports={run.NativeRelocations} captured={cells} peak={peak} " + NativeStepTiming(ticks));
                Require(firstDown >= 0 && passage >= firstDown && landed > passage && continued > landed &&
                    run.NativeRelocations == 0 && reaches && peak <= 96 * 64, "the original body drops cleanly through the higher platform and keeps following");
            }
        }
    }
}
