using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void FlatFollowCost(object context, object host, object profiles, Player human)
        {
            RunFlatFollowCost(context, host, profiles, human, 0);
            RunFlatFollowCost(context, host, profiles, human, 96);
        }

        private static void RunFlatFollowCost(object context, object host, object profiles, Player human, int gap)
        {
            const int floor = 104, warmup = 45, turn = 100, total = 270;
            var oldRandom = Main.rand;
            var oldPylons = Main.PylonSystem;
            Main.rand = new UnifiedRandom(196048);
            Main.PylonSystem = new TeleportPylonsSystem();
            try
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, "follow-flat-" + gap,
                    new Vector2(80 * 16 - gap, floor * 16), new Vector2(80 * 16, floor * 16),
                    () =>
                    {
                        Fill(12, Width - 13, floor, TileID.Stone);
                        // Two native pylons both well behind the follow route
                        // are registered but cannot beat this short runway.
                        if (gap == 0) return;
                        NativeCompanionFacilityFollowChecks.PlacePylon(22, floor - 4, TeleportPylonType.Victory);
                        NativeCompanionFacilityFollowChecks.PlacePylon(31, floor - 4, TeleportPylonType.Underground);
                    }))
                {
                    // The colocated run warms up. The out-of-band case uses
                    // its actual first task tick rather than consuming it here.
                    if (gap == 0) for (int tick = 0; tick < warmup; tick++) run.Step();
                    var navigation = Navigator(run.Actor);
                    object route = GetOptional(navigation, "persistentRoute");
                    int generation = (int)Get(navigation, "QueryGeneration");
                    float start = run.Body.Bottom.X, peak = start;
                    var samples = new List<long>(total);
                    int forward = -1, reverse = -1, forwardInput = -1, reverseInput = -1;
                    int leftBand = -1, reverseBand = -1, crossed = -1, productiveFrames = 0, activePylonCandidates = 0;
                    int opposingKey = -1, opposingMovement = -1, competingFrames = 0;
                    var allocated = (Func<long>)typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread")?.CreateDelegate(typeof(Func<long>));
                    long allocations = 0;
                    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                    using (var sideWork = new FollowSideWork(host))
                    {
                        for (int tick = 0; tick < total; tick++)
                        {
                            int direction = tick < turn ? 1 : tick < total - 30 ? -1 : 0;
                            float feet = run.Body.Bottom.X;
                            long before = allocated?.Invoke() ?? 0;
                            samples.Add(run.Step(direction));
                            if (allocated != null) allocations += allocated() - before;
                            float delta = run.Body.Bottom.X - feet;
                            peak = Math.Max(peak, run.Body.Bottom.X);
                            if (leftBand < 0 && human.Bottom.X >= run.Body.Bottom.X &&
                                !(bool)Call(navigation, "WithinOwnerFollowBand", run.Body)) leftBand = tick;
                            if (tick >= turn && crossed < 0 && human.Bottom.X < run.Body.Bottom.X) crossed = tick;
                            if (tick >= turn && reverseBand < 0 && human.Bottom.X < run.Body.Bottom.X &&
                                !(bool)Call(navigation, "WithinOwnerFollowBand", run.Body)) reverseBand = tick;
                            if (crossed >= 0 && opposingKey < 0 && run.Body.controlLeft) opposingKey = tick;
                            if (crossed >= 0 && opposingMovement < 0 && delta < -.25f && run.Body.controlLeft) opposingMovement = tick;
                            if (forwardInput < 0 && run.Body.controlRight) forwardInput = tick;
                            if (tick >= turn && reverseInput < 0 && run.Body.controlLeft) reverseInput = tick;
                            if (forward < 0 && delta > .25f && run.Body.controlRight) forward = tick;
                            if (tick >= turn && reverse < 0 && delta < -.25f && run.Body.controlLeft) reverse = tick - turn;
                            if (Math.Abs(delta) > .25f) productiveFrames++;
                            activePylonCandidates = Math.Max(activePylonCandidates, (int)Get(navigation, "PylonCandidates"));
                            route = route ?? GetOptional(navigation, "persistentRoute");
                            if (route != null && (bool)Get(route, "MayImproveDirect")) competingFrames++;
                        }
                        Console.WriteLine($"SCOPE196 FLAT seed=196048 gap={gap} frames={total} first={forward} turn={reverse} moving={productiveFrames} " +
                            $"outsideBand={leftBand}/{reverseBand} firstRightLeft={forwardInput}/{reverseInput} ownerCrossed={crossed} " +
                            $"afterForwardBandKeys={forwardInput - leftBand} movement={forward - leftBand} " +
                            $"afterOwnerCrossKeys={opposingKey - crossed} movement={opposingMovement - crossed} " +
                            $"pylonCandidates={activePylonCandidates} facilityComparisonFrames={competingFrames} " +
                            $"forwardDistance={peak - start:F2} return={peak - run.Body.Bottom.X:F2} teleports={run.NativeRelocations} " +
                            $"generations={(int)Get(navigation, "QueryGeneration") - generation} allocations={allocations} " +
                            $"gc={GC.CollectionCount(0) - gen0}/{GC.CollectionCount(1) - gen1}/{GC.CollectionCount(2) - gen2} " + NativeStepTiming(samples));
                        Console.WriteLine("SCOPE196 FLAT side work (actual method calls and total ms): " + sideWork);
                    }
                    int tail = 0, settled = 0;
                    // Tail time is separate from the fixed latency/CPU
                    // sample. Both original bodies must actually brake.
                    for (; tail < 90 && settled < 8; tail++)
                    {
                        run.Step();
                        bool stopped = Math.Abs(human.velocity.X) < .12f && Math.Abs(run.Body.velocity.X) < .12f &&
                            (bool)Call(navigation, "WithinOwnerFollowBand", run.Body) && OnFloor(run.Body, floor);
                        settled = stopped ? settled + 1 : 0;
                    }
                    Console.WriteLine($"SCOPE196 FLAT settled gap={gap} tail={tail} stable={settled} owner={human.Bottom}/{human.velocity} body={run.Body.Bottom}/{run.Body.velocity}");
                    Require(forward >= 0 && reverse >= 0 && peak - start > 90f && peak - run.Body.Bottom.X > 90f &&
                        settled == 8 && run.NativeRelocations == 0,
                        "actual ordinary same-floor Follow moves and reverses without an alternate teleport or fall");
                    // Measure after spacing calls for movement, and allow the
                    // native player time to brake when the owner crosses.
                    Require(leftBand >= 0 && forwardInput >= leftBand && forwardInput - leftBand <= 4 &&
                        forward - leftBand <= 10 && crossed >= 0 && opposingKey >= crossed &&
                        opposingKey - crossed <= 18 && opposingMovement >= opposingKey && opposingMovement - crossed <= 24,
                        "ordinary Follow reacts promptly to leaving its band and reverses after the owner crosses");
                }
            }
            finally { Main.rand = oldRandom; Main.PylonSystem = oldPylons; }
        }

        private sealed class FollowSideWork : IDisposable
        {
            private static FollowSideWork active;
            private readonly Harmony patch = new Harmony("JueMingR.Tests.FollowSideWork");
            private readonly Dictionary<MethodBase, (int Count, long Ticks)> samples =
                new Dictionary<MethodBase, (int, long)>();

            internal FollowSideWork(object host)
            {
                var companions = host.GetType();
                var world = companions.Assembly.GetType("JueMingR.TerrariaHost.World.WorldMemory", true);
                foreach (var method in new[] { AccessTools.Method(companions, "ChooseAttacks"),
                    AccessTools.Method(companions, "TaskInvestigateSite"), AccessTools.Method(world, "PumpIndex") })
                {
                    Require(method != null, "measure an actual navigation-adjacent consumer");
                    samples.Add(method, default);
                    patch.Patch(method, prefix: new HarmonyMethod(typeof(FollowSideWork), nameof(Enter)),
                        postfix: new HarmonyMethod(typeof(FollowSideWork), nameof(Exit)));
                }
                active = this;
            }

            private static void Enter(out long __state) => __state = Stopwatch.GetTimestamp();

            private static void Exit(MethodBase __originalMethod, long __state)
            {
                if (active == null) return;
                var result = active.samples[__originalMethod];
                active.samples[__originalMethod] = (result.Count + 1, result.Ticks + Stopwatch.GetTimestamp() - __state);
            }

            public override string ToString() => String.Join(", ", System.Linq.Enumerable.Select(samples, row =>
                FormattableString.Invariant($"{row.Key.Name}={row.Value.Count}/{row.Value.Ticks * 1000d / Stopwatch.Frequency:F3}")));

            public void Dispose()
            {
                active = null;
                patch.UnpatchAll(patch.Id);
            }
        }
    }
}
