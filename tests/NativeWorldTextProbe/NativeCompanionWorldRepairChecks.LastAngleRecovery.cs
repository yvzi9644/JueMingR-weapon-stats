using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionWorldRepairChecks
    {
        private sealed partial class RankedFishingProbe
        {
            internal void CheckLastRejectedAngle()
            {
                Pool(new Rectangle(224, surface, 4, 40));
                for (int x = 205; x <= 213; x++) NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                var anchor = PlaceStart(225, 208);
                body.Bottom = new Vector2(208 * 16 + 8, (surface - 4) * 16);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                var task = Start("最后一次原版错列后复核短水面", anchor, new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 25 });
                var line = Get(actor, "FishingLine");
                var nativePrior = NativeCompanionFishingLineChecks.BeforeProjectileUpdates;
                int issued = 0, proved = 0, observedWrong = 0, observedExact = 0;
                var traces = new Dictionary<Point, List<(Point Extra, object Cast, int IssueRevision)>>();
                var retired = new HashSet<Point>();
                Projectile active = null;
                int activeKey = -1;
                object job = null, work = null;
                bool movedWet = false, originalWet = false;
                NativeCompanionFishingLineChecks.BeforeProjectileUpdates = () =>
                {
                    nativePrior?.Invoke();
                    if (!(NativeCompanionFishingLineChecks.OwnedBobber(body) is Projectile bobber) ||
                        !(GetOptional(line, "IssuedCast") is object cast) || !(bool)Get(cast, "Ranked")) return;
                    if ((int)bobber.key != activeKey)
                    {
                        activeKey = (int)bobber.key;
                        active = bobber;
                        movedWet = false;
                        ++issued;
                        var expected = (Point)Get(cast, "WetCell");
                        var stance = ((Vector2)Get(Get(line, "CastActivity"), "FeetGoal")).ToTileCoordinates();
                        if (!traces.TryGetValue(stance, out var attempts))
                            traces.Add(stance, attempts = new List<(Point, object, int)>());
                        var flightRead = new Point(expected.X, Math.Max(45, surface - 28 - attempts.Count * 3));
                        attempts.Add((flightRead, cast, (int)Get(line, "CastTerrainRevision")));
                        if (stance == new Point(212, 136))
                        {
                            // Change unrelated terrain after this real native
                            // birth, before the observed wrong wet cell. The
                            // number of legal angles can vary with approach.
                            int unrelatedY = 78 + attempts.Count;
                            NativeToolsChecks.Tile(68, unrelatedY, TileID.Stone);
                            Call(memory, "Mark", new Rectangle(68, unrelatedY, 1, 1), true);
                        }
                        active.Center = flightRead.ToWorldCoordinates();
                        active.velocity = Vector2.Zero;
                        return;
                    }
                    if (movedWet) { originalWet |= bobber.wet; return; }
                    var wet = (Point)Get(cast, "WetCell");
                    int displaced = wet.X == 225 ? 226 : 225;
                    active.Center = new Vector2(displaced * 16 + 8, wet.Y * 16 + 9);
                    active.velocity = Vector2.Zero;
                    movedWet = true;
                };
                var lost = AccessTools.Method(host.GetType(), "FishingCastUnconfirmed");
                var hook = new Harmony("JueMingR.Tests.LastAngleTerrainEvidence");
                afterUnconfirmedReceipt = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor)) return;
                    bool wrong = (bool)Get(line, "RankedWetMismatch"), exact = (bool)Get(line, "CastExactPose");
                    if (wrong) ++observedWrong;
                    if (exact) ++observedExact;

                };
                hook.Patch(lost, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(ObserveUnconfirmedReceipt)));
                try
                {
                    for (int frame = 0; frame < 25000 && Read(host, id, task.TaskId).IsActive; frame++)
                    {
                        tick();
                        job = GetOptional(actor, "TaskWork");
                        var execution = job == null ? null : GetOptional(job, "Current");
                        work = execution == null ? null : GetOptional(execution, "State");
                        if (work == null) continue;
                        var angles = (IDictionary)Get(Get(work, "ArcRejections"), "Angles");
                        proved = angles.Count;
                        object old = null;
                        object goalReads = null;
                        Point flightRead = default;
                        int oldStamp = -1, issuedStamp = -1, parentStamp = -1;
                        bool parentStamped = false;
                        foreach (var key in ((IDictionary)Get(work, "RejectedCasts")).Keys.Cast<object>())
                        {
                            var stand = (Point)Get(key, "Item2");
                            if (!retired.Add(stand) || !traces.TryGetValue(stand, out var attempts)) continue;
                            var latest = attempts[attempts.Count - 1];
                            var considered = (Rectangle)Get(latest.Cast, "ReadBounds");
                            var exactStance = ((Vector2)Get(latest.Cast, "feet")).ToTileCoordinates();
                            var last = angles.Keys.Cast<object>().Where(entry =>
                                ((Vector2)Get(entry, "Item4")).ToTileCoordinates() == exactStance &&
                                ((Rectangle)Get(angles[entry], "Item1")).Contains(latest.Extra)).ToArray();
                            Console.WriteLine($"SCOPE196 LAST-ARC native={issued}/{proved} wrong={observedWrong} last={latest.Extra} " +
                                $"bounds={considered} owns={last.Length} stand={stand} physical={exactStance}");
                            if (last.Length != 1 || considered.Contains(latest.Extra)) continue;
                            old = key;
                            flightRead = latest.Extra;
                            oldStamp = (int)Get(angles[last[0]], "Item2");
                            issuedStamp = latest.IssueRevision;
                            parentStamp = (int)Get(memory, "SiteTerrainStamp");
                            var parentReads = Get(((IDictionary)Get(work, "RejectedCasts"))[key], "Item1") as IEnumerable;
                            parentStamped = parentReads != null && parentReads.Cast<object>().Any(read =>
                                ((Rectangle)Get(read, "Item1")).Contains(flightRead) && (int)Get(read, "Item2") == issuedStamp);
                            if (parentStamped) goalReads = parentReads;
                            break;
                        }
                        if (old == null) continue;
                        Require(originalWet && oldStamp >= 0, "the terminal test edit is from a real rejected native flight");
                        // The failed-goal consumer has a separate catalogue
                        // cursor. Feed it this actual native read evidence for
                        // a fish_at job without running a second long cast sweep.
                        object revisionGoal = null, revisionJob = null;
                        if (goalReads != null)
                        {
                            var hostType = host.GetType();
                            const System.Reflection.BindingFlags nested = System.Reflection.BindingFlags.NonPublic;
                            revisionGoal = Activator.CreateInstance(hostType.GetNestedType("ChatGoal", nested), nonPublic: true);
                            revisionJob = Activator.CreateInstance(hostType.GetNestedType("TaskJob", nested), nonPublic: true);
                            Set(revisionGoal, "SiteCursor", (long)Get(memory, "SitePageVersion") - 1);
                            Set(revisionJob, "Steps", new List<CompanionTaskStep> { new CompanionTaskStep("fish_at", new Dictionary<string, object>()) });
                            Set(revisionJob, "SiteReadEvidence", goalReads);
                            Set(revisionJob, "SiteEvidenceRevision", parentStamp);
                        }
                        NativeToolsChecks.Tile(69, 78, TileID.Stone);
                        Call(memory, "Mark", new Rectangle(69, 78, 1, 1), true);
                        long distantRevision = revisionGoal == null ? -1 : (long)Call(host, "GoalWorldRevision", revisionGoal, revisionJob, actor);
                        for (int observe = 0; observe < 5; observe++) tick();
                        bool unrelated = !((IDictionary)Get(work, "RejectedCasts")).Contains(old);
                        Require(!unrelated,
                            "an unrelated edit does not spend the stored rejection");
                        NativeToolsChecks.Tile(flightRead.X, flightRead.Y, TileID.Stone);
                        Call(memory, "Mark", new Rectangle(flightRead.X, flightRead.Y, 1, 1), true);
                        long relevantRevision = revisionGoal == null ? -1 : (long)Call(host, "GoalWorldRevision", revisionGoal, revisionJob, actor);
                        NativeCompanionFishingLineChecks.BeforeProjectileUpdates = nativePrior;
                        bool gone = false;
                        for (int observe = 0; observe < 1600 && Read(host, id, task.TaskId).IsActive; observe++)
                        {
                            tick();
                            gone = !((IDictionary)Get(work, "RejectedCasts")).Contains(old);
                            if (gone) break;
                        }
                        Console.WriteLine($"SCOPE196 LAST-ARC reopened={gone} unrelated={unrelated} originalRevision={oldStamp} issued={issuedStamp} parent={parentStamp}/{parentStamped}");
                        Require(gone && parentStamped && oldStamp == issuedStamp && oldStamp < parentStamp,
                            "the last native flight reopens its stand with its original read stamp after a newer unrelated edit");
                        Require(distantRevision == 0 && relevantRevision == 1,
                            "the real fish_at failed-goal consumer wakes once only for the related last-angle edit with a stale catalogue cursor");
                        Console.WriteLine($"SCOPE196 FISH-AT GOAL irrelevant={distantRevision} relevant={relevantRevision}");
                        Call(host, "StopTask", id.OwnerId, id.ProfileId, task.TaskId);
                        return;
                    }
                    throw new InvalidOperationException($"native attempts={issued}, native proofs={proved}, mismatch={observedWrong}, exact={observedExact}, feet={body.Bottom}, " +
                        $"task={Read(host, id, task.TaskId).Detail}");
                }
                finally
                {
                    NativeCompanionFishingLineChecks.BeforeProjectileUpdates = nativePrior;
                    afterUnconfirmedReceipt = null;
                    hook.Unpatch(lost, HarmonyPatchType.Postfix, hook.Id);
                }
            }

        }
    }
}
