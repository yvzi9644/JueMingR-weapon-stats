using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void MountedPlatformLanding(object context, object host, object profiles, Player human)
        {
            const int upper = 81, lower = 89, bottom = 97;
            int x = (int)RoomX(65);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "pixie-platform",
                new Vector2(x, upper * 16), new Vector2(x, lower * 16), () =>
                {
                    Fill(55, 83, upper, TileID.Platforms);
                    Fill(52, 98, lower, TileID.Platforms);
                    Fill(46, 104, bottom, TileID.Stone);
                }))
            {
                var body = run.Body;
                body.mount.SetMount(MountID.Pixie, body);
                Require(body.mount.CanHover(), "original Pixie hover mount can receive ordinary platforms");
                var nav = Navigator(run.Actor);
                var mobility = Get(run.Actor, "Mobility");
                int down = -1, released = -1, landed = -1, unmounted = -1, followed = -1;
                for (int t = 0; t < 260; t++)
                {
                    int direction = unmounted >= 0 ? NativeAxisTo(human, x + 100) : 0;
                    run.Step(direction);
                    if (down < 0 && body.controlDown && body.Bottom.Y > upper * 16) down = t;
                    if (down >= 0 && released < 0 && !body.controlDown && body.Bottom.Y < lower * 16 - .05f) released = t;
                    if (released >= 0 && landed < 0 && OnFloor(body, lower)) landed = t;
                    if (landed >= 0 && unmounted < 0 && !body.mount.Active) unmounted = t;
                    if (unmounted >= 0 && body.Center.X > x + 42 && OnFloor(body, lower)) { followed = t; break; }
                    if (t == landed || t == 55 || t == 259)
                    {
                        var observed = Get(mobility, "Observed");
                        Console.WriteLine($"SYSTEM REPAIR Pixie t={t} owner={human.Bottom}/{human.velocity} body={body.Bottom}/{body.velocity} " +
                            $"supported={Get(nav, "Supported")} airborneGoal={Get(nav, "targetAirborne")} goal={Get(nav, "Target")} " +
                            $"nativeDismount={body.mount.Active && body.mount.CanDismount(body)} admitted={Get(observed, "CanDismount")} " +
                            $"hands={Get(observed, "HandBusy")} native={Get(mobility, "Action")}/{Get(mobility, "Result")} {RouteStep(run.Actor)}");
                    }
                }
                Console.WriteLine($"SYSTEM REPAIR Pixie down={down} released={released} landed={landed} unmounted={unmounted} followed={followed} body={body.Bottom} step={RouteStep(run.Actor)}");
                Require(down >= 0 && released > down && landed >= released && unmounted >= landed && followed > unmounted &&
                    run.NativeRelocations == 0, "Down release catches the next real platform, dismounts safely and resumes native ground follow");
            }
        }

        private static void HoverTransitions(object host, object profiles, Player human)
        {
            var previous = Player.Settings.HoverControl;
            try
            {
                CheckHoverTransition(host, profiles, human, ButtonControlMode.Hold);
                CheckHoverTransition(host, profiles, human, ButtonControlMode.Click);
            }
            finally { Player.Settings.HoverControl = previous; }
        }

        private static void CheckHoverTransition(object host, object profiles, Player human, ButtonControlMode control)
        {
            const int ground = 86;
            Player.Settings.HoverControl = control;
            using (var run = new Scenario(host, profiles, human, "starboard-" + control, 61 * 16, ground,
                () => Fill(44, 119, ground, TileID.Stone), Starboard))
            {
                int steady = 0;
                for (int tick = 0; tick < 75 && steady < 10; tick++)
                {
                    run.StepOwner(tick < 34 ? new Vector2(0, -4.6f) : Vector2.Zero);
                    if (run.Body.controlDown && run.Body.controlJump && Math.Abs(run.Body.velocity.Y) < 1)
                        steady++;
                    else steady = 0;
                }
                bool latched = run.Body.tryKeepingHoveringDown;
                // The option controls the human input block. A managed body
                // reaches the original wing consumer with its own held keys.
                Require(steady >= 10 && !latched, "the managed body hovers through either real UI setting");
                float start = run.Body.Bottom.Y;
                var target = human.Bottom - new Vector2(0, 32);
                int firstRise = -1, firstUp = -1, stable = 0;
                for (int tick = 0; tick < 58; tick++)
                {
                    run.StepToward(target, new Vector2(0, 2));
                    if (firstUp < 0 && run.Body.controlUp) firstUp = tick;
                    if (firstRise < 0 && run.Body.velocity.Y < -.6f && run.Body.Bottom.Y < start - 2) firstRise = tick;
                    if (run.Body.controlDown && run.Body.controlJump && Math.Abs(run.Body.velocity.Y) < 1 &&
                        Math.Abs(run.Body.Bottom.Y - target.Y) < 18) stable++;
                    else stable = 0;
                }
                Console.WriteLine(FormattableString.Invariant($"FOLLOW HOVER mode={control} latched={latched} up={firstUp} climb={firstRise} gain={start - run.Body.Bottom.Y:F1} stableTail={stable} wing={run.Body.wingTime:F1}"));
                Require(firstRise >= 0 && start - run.Body.Bottom.Y > 16 && stable >= 10 && firstUp < 0,
                    "a shallow owner ascent leaves this native hover mode, climbs and settles at the new height");
            }
        }
    }
}
