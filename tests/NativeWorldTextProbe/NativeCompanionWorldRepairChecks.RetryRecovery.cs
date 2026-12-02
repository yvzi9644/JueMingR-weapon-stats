using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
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
        private static Action<Point> retryTerrainRequest;

        private static bool ObserveRetryTerrainRequest(int __0, int __4, float __5)
        {
            if (__0 == MessageID.SpawnTileData) retryTerrainRequest?.Invoke(new Point(__4, (int)__5));
            return false;
        }

        private sealed partial class RankedFishingProbe
        {
            internal void CheckRetryAcrossPools(bool ineligibleRival = false, bool routeTerrain = false)
            {
                var poolA = new Rectangle(175, surface, 16, 6);
                var poolB = new Rectangle(234, surface, 16, 6);
                Pool(poolA);
                for (int x = 170; x <= 253; x++) NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                // In the negative case any actual B entry is nearer than
                // even A's nearest edge. Nearest-Unknown cannot explain a block.
                var anchor = PlaceStart(ineligibleRival ? 224 : 212, 195);
                body.Bottom = new Vector2(195 * 16 + 8, (surface - 4) * 16);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                var task = Start("两处原版水池未见浮漂时复核早先钓位", anchor, new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 74 });
                var use = AccessTools.Method(host.GetType(), "PrepareFishingUse");
                var confirmation = AccessTools.Method(host.GetType(), "FishingCastUnconfirmed");
                var hook = new Harmony("JueMingR.Tests.OrderedFishingRetry");
                var line = Get(actor, "FishingLine");
                int frame = 0, initialA = -1, initialB = -1, earlyA = -1, retryB = -1, backA = -1, wetAt = -1, countA = 0, countB = 0;
                bool publishedB = false, dueUnavailableA = false, blockedByRival = false, parkedBank = false, resumedBank = false;
                object bSite = null, bCursor = null, firstBActivity = null;
                Point? firstBStand = null, nextBStand = null;
                Projectile wet = null;
                uint issued = uint.MaxValue;
                afterNativeFishingUse = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor) || Get(line, "Issued").ToString() != "Cast" ||
                        issued == (uint)Get(line, "IssuedAt") || !(GetOptional(actor, "Fishing") is object activity) ||
                        !(GetOptional(activity, "RequiredSiteWater") is Point pool)) return;
                    issued = (uint)Get(line, "IssuedAt");
                    bool sourceA = poolA.Contains(pool), sourceB = poolB.Contains(pool);
                    if (!sourceA && !sourceB) return;
                    var job = GetOptional(actor, "TaskWork");
                    var current = job == null ? null : GetOptional(job, "Current");
                    var siteWork = current == null ? null : GetOptional(current, "State");
                    var retry = siteWork == null ? null : GetOptional(siteWork, "RetryingUnconfirmed");
                    if (sourceB)
                    {
                        ++countB;
                        var stand = ((Vector2)Get(activity, "FeetGoal")).ToTileCoordinates();
                        if (initialB < 0) { initialB = frame; firstBStand = stand; }
                        if (ineligibleRival && dueUnavailableA && stand != firstBStand)
                        {
                            nextBStand = stand;
                            return; // Only the first stance is suppressed; the alternate goes through native ItemCheck.
                        }
                        if (retryB < 0 && retry != null && poolB.Contains((Point)Get(retry, "Item1")))
                        {
                            retryB = frame;
                            resumedBank = bCursor != null && ReferenceEquals(Get(siteWork, "Arrival"), bCursor);
                        }
                    }
                    if (sourceA)
                    {
                        ++countA;
                        if (initialA < 0) initialA = frame;
                        if (initialB >= 0 && retry != null && poolA.Contains((Point)Get(retry, "Item1")))
                        {
                            if (earlyA < 0)
                            {
                                earlyA = frame;
                                var saved = bSite == null ? null : ((IDictionary)Get(siteWork, "Resumable"))[bSite];
                                parkedBank = bCursor != null && saved != null && ReferenceEquals(Get(saved, "Arrival"), bCursor);
                            }
                            if (!ineligibleRival && retryB >= 0)
                            {
                                if (backA < 0)
                                {
                                    backA = frame;
                                    Console.WriteLine($"SCOPE196 RETRY-A actual={body.Bottom} foot={Get(activity, "FeetGoal")} selected={Get(retry, "Item2")}");
                                }
                                return;
                            }
                        }
                    }
                    body.controlUseItem = false;
                };
                // Pool B becomes visible in the same physical world only
                // after the first real no-birth at A, and can then rank closer.
                afterUnconfirmedReceipt = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor) || initialA < 0) return;
                    if (!publishedB)
                    {
                        Pool(poolB);
                        Call(memory, "Mark", poolB, true);
                        publishedB = true;
                        return;
                    }
                    if (bSite != null || initialB < 0 || !(GetOptional(actor, "Fishing") is object activity) ||
                        !(GetOptional(activity, "RequiredSiteWater") is Point point) || !poolB.Contains(point) ||
                        (uint)Get(activity, "RetryUnconfirmedAt") == 0) return;
                    var work = Get(Get(Get(actor, "TaskWork"), "Current"), "State");
                    bSite = Get(work, "Chosen");
                    bCursor = GetOptional(work, "BankFootings") ?? Get(work, "Arrival");
                    firstBActivity = activity;
                    if (!ineligibleRival) return;

                    // Model the output of a route search without a proved
                    // prefix at A. Leave the real native no-birth receipt and
                    // its due time intact; B's supported stands aren't edited.
                    var unavailable = (ISet<(Point, Point)>)Get(work, "UnprovedRetryRoutes");
                    var used = (ISet<(Point, Point)>)Get(work, "RetriedUnconfirmed");
                    var rows = (IDictionary)Get(work, "UnconfirmedRows");
                    foreach (DictionaryEntry receipt in (IDictionary)Get(work, "UnconfirmedCasts"))
                    {
                        var key = (ValueTuple<Point, Point>)receipt.Key;
                        if (!poolA.Contains(key.Item1)) continue;
                        unavailable.Add(key);
                        dueUnavailableA |= rows.Contains(key.Item1) && !used.Contains(key) &&
                            unchecked((int)(Main.GameUpdateCount - (uint)Get(receipt.Value, "Item4"))) >= 0;
                    }
                    Require(dueUnavailableA, "the fixture has a genuine, due A receipt that cannot currently own a retry");
                };
                hook.Patch(use, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeFishingUseAfter)));
                hook.Patch(confirmation, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(ObserveUnconfirmedReceipt)));
                try
                {
                    for (; frame < 32000 && Read(host, id, task.TaskId).IsActive; frame++)
                    {
                        tick();
                        if (routeTerrain && bCursor != null && CheckExactRetryRoute(task, poolA, bSite, bCursor)) return;
                        var state = Read(host, id, task.TaskId);
                        blockedByRival |= dueUnavailableA && ReferenceEquals(GetOptional(actor, "Fishing"), firstBActivity) &&
                            state.State == "blocked" && state.Attempts.Count > 0 && state.Attempts[state.Attempts.Count - 1].Reason == "site_cast_unconfirmed";
                        var current = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (current != null && (bool)Get(line, "Confirmed"))
                        { wetAt = frame; wet = current; break; }
                    }
                    Require(!routeTerrain, "the exact retry must actually start travel after both native no-births");
                    Console.WriteLine($"SCOPE196 RETRY-ORDER A={initialA}/{countA} B={initialB}/{countB} first-A-retry={earlyA} B-retry={retryB} A-retry={backA} " +
                        $"body={body.Bottom} wet={wet?.Center.ToTileCoordinates()}@{wetAt} state={Read(host, id, task.TaskId).State}");
                    if (ineligibleRival)
                    {
                        Console.WriteLine($"FISHING rival-unavailable={dueUnavailableA} blocked={blockedByRival} B-stands={firstBStand}/{nextBStand}");
                        Require(initialA >= 0 && initialB > initialA && dueUnavailableA && !blockedByRival && earlyA < 0 &&
                            firstBStand.HasValue && nextBStand.HasValue && nextBStand != firstBStand && wetAt > initialB &&
                            wet.owner == body.whoAmI && poolB.Contains(wet.Center.ToTileCoordinates()),
                            "a due but unproved rival cannot prevent a different native stand in the current pool from producing a real wet bobber");
                    }
                    else
                    {
                        Require(initialA >= 0 && initialB > initialA && earlyA > initialB && retryB > earlyA && backA > retryB && wetAt > backA &&
                            wet.owner == body.whoAmI && poolA.Contains(wet.Center.ToTileCoordinates()),
                            "when both native opportunities miss a birth, a retained earlier pool can receive one real delayed attempt");
                        Require(parkedBank && resumedBank, "an actual swap retains the original pool's ordinary progress rather than using the retry as its search cursor");
                    }
                    RetireMeasuredLine(task, wet);
                }
                finally
                {
                    afterNativeFishingUse = afterUnconfirmedReceipt = null;
                    hook.Unpatch(use, HarmonyPatchType.Postfix, hook.Id);
                    hook.Unpatch(confirmation, HarmonyPatchType.Postfix, hook.Id);
                }
            }

            private bool CheckExactRetryRoute(CompanionTaskSnapshot task, Rectangle retryPool, object ordinarySite, object ordinaryCursor)
            {
                var job = GetOptional(actor, "TaskWork");
                var current = job == null ? null : GetOptional(job, "Current");
                var work = current == null ? null : GetOptional(current, "State");
                if (work == null || !(GetOptional(work, "RetryingUnconfirmed") is ValueTuple<Point, Point> exact) ||
                    !retryPool.Contains(exact.Item1) || !(GetOptional(actor, "TaskTravel") is object travel) ||
                    (bool)Get(travel, "Arrived") || (bool)Get(travel, "Temporary")) return false;
                var navigator = Get(Get(actor, "Behavior"), "Navigator");
                var feet = (Vector2)Get(travel, "Feet");
                if (feet.ToTileCoordinates() != exact.Item2 || !(bool)Get(navigator, "hasPersistentGoal") ||
                    feet != (Vector2)Get(navigator, "persistentGoal") || !(GetOptional(navigator, "persistentRoute") is object route) ||
                    !ReferenceEquals(GetOptional(navigator, "route"), route)) return false;
                var travelling = Call(navigator, "ReadTaskProgress", feet);
                string wait = Get(travelling, "Waiting").ToString();
                if (Get(travelling, "Scope").ToString() != "None" || wait == "NativeAction" || wait == "TemporaryControl") return false;
                var chosen = Get(work, "Chosen");
                var resumable = (IDictionary)Get(work, "Resumable");
                Require(resumable[ordinarySite] is object bank && ReferenceEquals(Get(bank, "Arrival"), ordinaryCursor),
                    "the genuine cross-pool exact retry already owns travel and has parked the ordinary cursor");
                var proofs = (IDictionary)Get(work, "UnconfirmedCasts");
                var issued = (ISet<(Point, Point)>)Get(work, "RetriedUnconfirmed");
                int bait = body.inventory[1].stack;
                var formerSections = Main.sectionManager;
                var formerConnection = GetOptional(actor, "Connection");
                var formerGap = GetOptional(route, "AwaitingCell");
                int formerMode = Main.netMode, formerClientState = Netplay.Connection.State, sends = 0;
                // The missing route uses the first lower section, which the
                // body can also request from the start. Receiving the other
                // lower section won't create a new independent scene claim here.
                var missing = new Point(Main.sectionWidth - 7, Main.sectionHeight + 1);
                var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
                var hook = new Harmony("JueMingR.Tests.ExactRetryRouteTerrain");
                var send = AccessTools.Method(typeof(NetMessage), nameof(NetMessage.SendData));
                using (var connection = (IDisposable)Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { (Action<byte[]>)(_ => { }), (Action)(() => { }) }, null))
                {
                    try
                    {
                        var sections = Main.sectionManager = new WorldSections(2, 2);
                        sections.SetSectionLoaded(0, 0);
                        sections.SetSectionLoaded(1, 0);
                        Main.netMode = 1;
                        // The primary has finished joining; a secondary link
                        // alone does not keep the human file identity current.
                        Netplay.Connection.State = 10;
                        Set(actor, "Connection", connection);
                        Require((bool)Call(host, "ArchiveIdentityCurrent"), "the simulated guest still owns the same native world and player file");
                        // Supply only the navigator's missing frontier. Keep the real
                        // TaskTravel, world-section authority, request clock and task consumer.
                        Set(route, "AwaitingCell", missing);
                        var routeWait = Call(navigator, "ReadTaskProgress", feet);
                        Require(Get(routeWait, "Waiting").ToString() == "WorldData" && Get(routeWait, "Scope").ToString() == "None",
                            "unknown route data is not a proved rejection of the stand or of a cast");
                        retryTerrainRequest = point =>
                        {
                            if (Netplay.GetSectionX(point.X) == Netplay.GetSectionX(missing.X) &&
                                Netplay.GetSectionY(point.Y) == Netplay.GetSectionY(missing.Y)) sends++;
                        };
                        hook.Patch(send, prefix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(ObserveRetryTerrainRequest))
                        { priority = Priority.First });

                        Pump(requestTerrain: false);
                        var state = Read(host, id, task.TaskId);
                        Require(state != null && state.TaskId == task.TaskId && state.State == "waiting" && state.Attempts.Count != 0 &&
                            state.Attempts[state.Attempts.Count - 1].Reason == "waiting_for_world" &&
                            ReferenceEquals(GetOptional(actor, "TaskTravel"), travel) && Equals(GetOptional(work, "RetryingUnconfirmed"), exact),
                            "a still-pending section preserves the original exact reservation and walk");
                        for (int step = 0; step < 1100 && ReferenceEquals(GetOptional(actor, "TaskTravel"), travel); step++) Pump();
                        var deferred = (IList)Get(work, "Deferred");
                        object waiting = null;
                        foreach (var entry in deferred)
                            if (Equals(GetOptional(entry, "FishingRetry"), exact)) waiting = entry;
                        Require(waiting != null && (Point)Get(waiting, "Missing") == missing && GetOptional(actor, "TaskTravel") == null &&
                            GetOptional(work, "RetryingUnconfirmed") == null && proofs.Contains(exact) && !issued.Contains(exact) && sends == 3,
                            "the actual route budget retires only its exact reservation, retaining the real unknown without a fourth send or an issued cast");

                        sections.SetSectionLoaded(1, 1);
                        for (int step = 0; step < 80 && !ReferenceEquals(GetOptional(work, "Chosen"), ordinarySite); step++) Pump();
                        Pump(); // A mis-scoped new parent claim would now reach the native send outlet.
                        bool ordinaryResumed = ReferenceEquals(GetOptional(work, "Chosen"), ordinarySite) &&
                            ReferenceEquals(GetOptional(work, "Arrival"), ordinaryCursor);
                        Require(ordinaryResumed && deferred.Contains(waiting) && sends == 3 && body.inventory[1].stack == bait && !issued.Contains(exact),
                            $"the previous ordinary bank resumes while the exact missing route stays parked, without restarting B or spending bait: " +
                            $"resumed={ordinaryResumed}, parked={deferred.Contains(waiting)}, sends={sends}, bait={body.inventory[1].stack}/{bait}, issued={issued.Contains(exact)}");

                        // Give the selector another turn at the point where an
                        // ordinary candidate would naturally release its site.
                        Call(host, "YieldSiteForOtherWater", actor, work, true);
                        sections.SetSectionLoaded(0, 1);
                        Pump();
                        Require(!deferred.Contains(waiting) && (ReferenceEquals(resumable[chosen], waiting) ||
                            Equals(GetOptional(work, "RetryingUnconfirmed"), exact)) && sends == 3 && body.inventory[1].stack == bait,
                            "receipt for the exact section makes the saved retry selectable again without issuing another cast");
                    }
                    finally
                    {
                        hook.Unpatch(send, HarmonyPatchType.Prefix, hook.Id);
                        retryTerrainRequest = null;
                        Set(route, "AwaitingCell", formerGap);
                        Set(actor, "Connection", formerConnection);
                        Netplay.Connection.State = formerClientState;
                        Main.sectionManager = formerSections;
                        Main.netMode = formerMode;
                    }
                }
                return true;

                void Pump(bool requestTerrain = true)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "EnsureTaskSearchFrame");
                    if (requestTerrain) Call(host, "RequestSharedTerrain");
                    Call(host, "PumpTask", actor);
                }
            }
        }
    }
}
