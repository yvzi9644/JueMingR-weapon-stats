using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void NativeHoverZones(object context, object host, object profiles, Player human)
        {
            var current = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var original = current.GetValue(null);
            try
            {
                foreach (string mode in new[] { "down", "up", "left", "right", "diagonal", "launch" })
                {
                    bool horizontal = mode == "left" || mode == "right";
                    bool launch = mode == "launch", up = mode == "up" || launch;
                    bool diagonal = mode == "diagonal";
                    int side = mode == "left" ? -1 : 1;
                    int floor = horizontal ? 75 : up ? 60 : 94;
                    int flight = horizontal ? floor : up ? 85 : 70;
                    var start = new Vector2(RoomX(horizontal ? 87 - side * 13 : diagonal ? 62 : 75), flight * 16);
                    var target = new Vector2(RoomX(horizontal ? 87 + side * 10 : diagonal ? 95 : 75), floor * 16);
                    // The owner's floor, the forbidden strip and the body
                    // are distinct. Only the real controls can bridge the gap.
                    int left = horizontal ? 86 : 47, right = horizontal ? 88 : 121;
                    int top = horizontal ? 55 : launch ? flight - 6 : up ? 70 : 83;
                    int bottom = horizontal ? 100 : top + 2;
                    using (var run = new NativeFollowWorld(context, host, profiles, human, "zone-broom-" + mode, start, target, () =>
                    {
                        PlaceFixtureStrip(43, 129, floor, up || horizontal ? TileID.Platforms : TileID.Stone);
                        if (launch) PlaceFixtureStrip(65, 85, flight, TileID.Stone);
                    }))
                    {
                        var body = run.Body;
                        var nav = Navigator(run.Actor);
                        body.miscEquips[3] = new Item(ItemID.WitchBroom);
                        body.mount.SetMount(MountID.WitchBroom, body);
                        body.Bottom = start;
                        PublishZone(host, left, top, right, bottom, "Move");
                        var map = current.GetValue(null);
                        int entered = -1, brakes = 0, peak = 0, reached = -1, inactive = 0;
                        float approach = 0;
                        bool combined = false;
                        const int clearAt = 180;
                        for (int tick = 0; tick < 540 && !body.dead; tick++)
                        {
                            if (tick == clearAt) PublishZone(host, 0, 0, 0, 0, "None");
                            var speed = body.velocity;
                            run.Step();
                            int work = (int)Get(nav, "HoverZoneSweeps");
                            if (tick < clearAt)
                            {
                                Require(ReferenceEquals(current.GetValue(null), map), "keep the pre-existing restriction active");
                                peak = Math.Max(peak, work);
                                if (body.Left.X < (right + 1) * 16 && body.Right.X > left * 16 &&
                                    body.Top.Y < (bottom + 1) * 16 && body.Bottom.Y > top * 16 && entered < 0) entered = tick;
                                int dx = (body.controlRight ? 1 : 0) - (body.controlLeft ? 1 : 0);
                                int dy = (body.controlDown ? 1 : 0) - (body.controlUp ? 1 : 0);
                                if (horizontal ? dx * speed.X < -.1f : dy * speed.Y < -.1f) brakes++;
                                approach = Math.Max(approach, horizontal ? side * (body.Bottom.X - start.X) :
                                    (up ? -1 : 1) * (body.Bottom.Y - start.Y));
                                combined |= dx != 0 && dy != 0;
                            }
                            else
                            {
                                inactive += work;
                                if (Math.Abs(body.Bottom.X - target.X) < 36 && Math.Abs(body.Bottom.Y - target.Y) < 16)
                                {
                                    reached = tick;
                                    break;
                                }
                            }
                        }
                        Console.WriteLine($"NAV broom zone {mode} entered={entered} approach={approach:F1} brakes={brakes} " +
                            $"combined={combined} resumed={reached} peak={peak} disabled={inactive} feet={body.Bottom}");
                        Require(entered < 0 && !body.dead && run.NativeRelocations == 0 && reached >= clearAt &&
                            (launch || approach > 80 && brakes > 0) && (!diagonal || combined) && peak > 0 && peak <= 3 && inactive == 0,
                            "broom brakes outside the marked body strip, then follows without zone work after clearing: " + mode);
                    }
                }
            }
            finally { current.SetValue(null, original); }
        }
    }
}
