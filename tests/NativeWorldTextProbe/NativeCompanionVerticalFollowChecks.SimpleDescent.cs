using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private sealed class DescentWork
        {
            internal object Budget;
            internal int ShapeAtStart, TilesAtStart;
        }

        private static Action<int, int> preserveDescentWork;
        private static void DescentWorkBefore(object __3, out DescentWork __state)
        {
            __state = new DescentWork
            {
                Budget = __3,
                ShapeAtStart = (int)Get(__3, "ShapeReads"),
                TilesAtStart = (int)Get(__3, "Tiles")
            };
        }

        private static void DescentWorkAfter(DescentWork __state) =>
            preserveDescentWork?.Invoke((int)Get(__state.Budget, "ShapeReads") - __state.ShapeAtStart,
                (int)Get(__state.Budget, "Tiles") - __state.TilesAtStart);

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
                bool slicesReach = !bent || MeasureSlicedDrop(host, start, arrival);
                var route = NavigationType(host.GetType().Assembly, "NavigationRoute");
                var advance = AccessTools.Method(route, "Advance");
                var hooks = new Harmony("JueMingR.Tests.SafeSimpleDescent");
                bool countWork = Environment.GetEnvironmentVariable("JUEMINGR_SIMPLE_DESCENT_COUNT") == "1";
                var ticks = new List<long>();
                int firstDown = -1, passage = -1, landed = -1, continued = -1;
                int shape = 0, tiles = 0, peak = 0, calls = 0;
                preserveDescentWork = (s, t) => { ++calls; shape += s; tiles += t; peak = Math.Max(peak, s); };
                if (countWork) hooks.Patch(advance,
                    prefix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(DescentWorkBefore)),
                    postfix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(DescentWorkAfter)));
                try
                {
                    Vector2 firstBodyLanding = default;
                    for (int f = 0; f < 400; f++)
                    {
                        ticks.Add(run.Step(landed < 0 ? 0 : NativeAxisTo(owner, arrival.X + 80)));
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
                                $"Down={body.controlDown} route={RouteStep(run.Actor)} shape={shape}");
                    }
                    Console.WriteLine($"NAV196 SIMPLE bent={bent} down={firstDown} pass={passage} landed={landed} follow={continued} " +
                        $"teleports={run.NativeRelocations} calls={calls} reads={shape}/{tiles} peakShapes={peak} " + NativeStepTiming(ticks));
                    Require(firstDown >= 0 && passage >= firstDown && landed > passage && continued > landed &&
                        run.NativeRelocations == 0 && slicesReach, "the original body drops cleanly through the higher platform and keeps following");
                }
                finally
                {
                    preserveDescentWork = null;
                    if (countWork) hooks.UnpatchAll(hooks.Id);
                }
            }
        }
        private static bool MeasureSlicedDrop(object host, Vector2 start, Vector2 arrival)
        {
            var asm = host.GetType().Assembly;
            var world = Make(NavigationType(asm, "NavigationWorld"));
            var traversal = Make(NavigationType(asm, "NavigationTraversal"), world);
            var budgetType = NavigationType(asm, "NavigationBudget");
            var capability = Make(NavigationType(asm, "NavigationCapabilities"), 20, 42, 1, 80f, 112f,
                0, 0, 0f, 0f, Enum.ToObject(NavigationType(asm, "NavigationModes"), 0), true, false);
            var warm = Make(budgetType, 16000, 48, 24);
            for (int y = 76; y <= 102; y++)
                for (int x = 109; x <= 117; x++)
                    Call(world, "Read", new object[] { new Point(x, y), warm, Activator.CreateInstance(NavigationType(asm, "NavigationCell")) });
            Call(traversal, "Begin", capability, warm, null);
            var from = Call(traversal, "Anchor", start, true, true);
            var drop = Array.FindAll(traversal.GetType().GetMethods(ReflectionMembers), method =>
                method.Name == "Drop" && method.GetParameters().Length == 7)[0];
            var stop = Activator.CreateInstance(NavigationType(asm, "NavigationNode"));
            var kind = Activator.CreateInstance(NavigationType(asm, "NavigationAction"));
            var shapeLimit = budgetType.GetField("shapeLimit", ReflectionMembers);
            int total = 0, steps = 0, repeated = 0, prevCount = -1;
            bool ready = false, steering = false;
            Vector2? contact = null;
            var first = traversal.GetType().GetField("FirstBranch", ReflectionMembers).GetValue(null);
            var args = new[] { from, (object)2, first, stop, kind, start, false };
            for (; steps < 40; steps++)
            {
                var relief = Make(budgetType, 200, 48, 24);
                // Isolate the shape slice from first chunk allocation.
                // The full native scenario above keeps its production budget.
                shapeLimit.SetValue(relief, 85);
                Call(traversal, "Begin", capability, relief, null);
                ready = (bool)drop.Invoke(traversal, args);
                int count = (int)Get(relief, "ShapeReads");
                if (prevCount == count) repeated++;
                prevCount = count;
                total += count;
                if (ready)
                {
                    contact = (Vector2)Call(traversal, "Feet", args[3]);
                    steering = (bool)Get(traversal, "delayedDropSteering");
                    break;
                }
                if (!(bool)Get(traversal, "Pending")) break;
            }
            Console.WriteLine($"NAV196 SLICED BEND ready={ready} steers={steering} slices={steps + 1} repeatedCount={repeated} " +
                $"shape={total} target={arrival} contact={contact}");
            return ready && steps < 10 && steering && contact.HasValue && Vector2.Distance(contact.Value, arrival) <= .5f;
        }
    }
}
