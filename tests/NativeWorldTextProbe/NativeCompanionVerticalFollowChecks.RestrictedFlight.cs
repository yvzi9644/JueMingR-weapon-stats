using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private enum FlightBarrier { Overhead, Side, Level }

        // Begin at rest with enough distance to stop, or to withhold an
        // irreversible launch. A solid deck also tests whether removing the
        // restriction leaves a rider under the destination with no way up.
        private static void RestrictedFlight(object context, object host, object profiles, Player human,
            int item, FlightBarrier barrier)
        {
            const int floor = 95, release = 180;
            bool overhead = barrier == FlightBarrier.Overhead, level = barrier == FlightBarrier.Level;
            int deck = level ? floor : overhead ? 76 : 81;
            int left = overhead ? 42 : level ? 80 : 71, right = overhead ? 125 : left + 2;
            int top = overhead ? 82 : 38, bottom = overhead ? 84 : 110;
            var start = new Vector2(RoomX(60), floor * 16);
            var target = new Vector2(RoomX(level ? 94 : 80), deck * 16);
            var source = new Item(item);
            int mount = source.mountType;
            string name = $"fence-{mount}-{barrier}";
            var current = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var saved = current.GetValue(null);
            try
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, start, () =>
                    {
                        PlaceFixtureStrip(40, 116, floor, TileID.Stone);
                        if (!level) PlaceFixtureStrip(69, 108, deck, TileID.Stone);
                    }))
                {
                    var body = run.Body;
                    body.miscEquips[3] = source;
                    for (int i = 0; i < 12; ++i) run.Step();
                    human.Bottom = target;
                    body.mount.SetMount(mount, body);
                    body.Bottom = start;
                    Require(body.mount.Active && body.mount.Type == mount, "start the restriction test mounted");
                    PublishZone(host, left, top, right, bottom, "Move");
                    var map = current.GetValue(null);
                    var nav = Navigator(run.Actor);
                    int entered = -1, reached = -1, stable = 0, peak = 0, inactive = 0;
                    float gap = float.MaxValue;
                    for (int tick = 0; tick < 540 && !body.dead && stable < 20; ++tick)
                    {
                        if (tick == release) PublishZone(host, 0, 0, 0, 0, "None");
                        run.Step();
                        int work = (int)Get(nav, "HoverZoneSweeps");
                        if (tick < release)
                        {
                            Require(ReferenceEquals(map, current.GetValue(null)), "keep the movement restriction active");
                            peak = Math.Max(work, peak);
                            gap = Math.Min(gap, overhead ? body.Top.Y - (bottom + 1) * 16 : left * 16 - body.Right.X);
                            if (entered < 0 && body.Left.X < (right + 1) * 16 && body.Right.X > left * 16 &&
                                body.Top.Y < (bottom + 1) * 16 && body.Bottom.Y > top * 16) entered = tick;
                        }
                        else
                        {
                            inactive += work;
                            bool near = OnFloor(body, deck) && Math.Abs(body.Bottom.X - target.X) < 36;
                            if (near && reached < 0) reached = tick;
                            stable = near && Math.Abs(body.velocity.X) <= .01f && Math.Abs(body.velocity.Y) <= .01f ? stable + 1 : 0;
                        }
                    }
                    Console.WriteLine($"NAV flight barrier mount={mount} scene={barrier} entered={entered} gap={gap:F2} " +
                        $"reached={reached} stable={stable} peak={peak} disabled={inactive} feet={body.Bottom} teleports={run.NativeRelocations}");
                    Require(!body.dead && run.NativeRelocations == 0 && entered < 0 && reached >= release &&
                        stable == 20 && peak <= 3 && inactive == 0,
                        "respect the full-body restriction and reach the deck after release: " + name);
                }
            }
            finally { current.SetValue(null, saved); }
        }
    }
}
