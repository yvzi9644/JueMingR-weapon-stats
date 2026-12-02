using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private sealed class FishingBankKnowledge
        {
            internal ArrivalSearch Footings;
            internal Vector2? Winner;
            internal readonly Dictionary<Vector2, long> Confirmed = new Dictionary<Vector2, long>();
            internal readonly Dictionary<Vector2, long> Pruned = new Dictionary<Vector2, long>();
            internal HashSet<(Rectangle Bounds, int Revision)> ComparedRejections;
        }

        private sealed class SiteContinuation
        {
            internal SiteCandidate Candidate, Scout;
            internal Point Missing;
            internal ArrivalSearch Arrival;
            internal CompanionFishingWater.Pond Pond;
            internal bool PondMeasured, BiomeRejected;
            internal bool RouteBudgetSpent;
            internal int ProbeOffset, ScoutOffset;
            internal Point? ProbeWater;
            internal Dictionary<Point, Queue<Point>> ProbeGaps;
            internal TaskTravel Travel;
            internal (Point Pool, Point Stand)? FishingRetry;
            internal (Vector2 Feet, long Distance)? EarlierFishingBank;
            internal bool ReturningToFishingBank;
            internal ArrivalSearch BankFootings, RetryFootings;
            internal Rectangle? ParkedStandTerrain;
            internal int ParkedStandRevision;
        }

        private sealed class SiteWork
        {
            internal readonly SiteSpec Spec;
            internal readonly Queue<SiteCandidate> Choices = new Queue<SiteCandidate>();
            internal readonly SortedSet<SiteCandidate> Observed;
            internal int CandidateCount => Choices.Count + Observed.Count;
            internal readonly HashSet<Point> Tried = new HashSet<Point>();
            internal readonly Dictionary<(Point, bool), long> CandidateVersions = new Dictionary<(Point, bool), long>();
            internal readonly WorldMemory.SiteSearchCursor Index = new WorldMemory.SiteSearchCursor();
            internal readonly List<SiteContinuation> Deferred = new List<SiteContinuation>();
            internal readonly Dictionary<SiteCandidate, SiteContinuation> Resumable = new Dictionary<SiteCandidate, SiteContinuation>();
            internal SiteCandidate Chosen;
            internal SiteCandidate Suggested;
            internal Queue<SiteCandidate> LocalFishingCandidates;
            internal SiteCandidate Scout;
            internal ArrivalSearch Arrival;
            internal TaskFish Fish;
            internal CompanionFishingWater.Pond Pond;
            internal Point? ProbeWater;
            internal Dictionary<Point, Queue<Point>> ProbeGaps;
            internal Point? Awaiting;
            internal int ProbeOffset;
            internal int ScoutOffset;
            internal readonly List<(Rectangle Surface, Rectangle Terrain, int Revision, bool CastDependent)> RejectedPonds =
                new List<(Rectangle, Rectangle, int, bool)>();
            internal readonly Dictionary<(Point Point, bool Clue), (SiteCandidate Site, Rectangle Terrain, int Revision, Point? CastPool,
                bool CastDependent, (Rectangle Bounds, int Revision)[] CastReads)> RecheckCandidates =
                new Dictionary<(Point, bool), (SiteCandidate, Rectangle, int, Point?, bool, (Rectangle, int)[])>();
            internal int RecheckRevision;
            internal int BankTerrainRead;
            internal readonly Dictionary<(Point Pool, Point Stand), ((Rectangle Bounds, int Revision)[] Reads, FishingCastCapability Capability)>
                RejectedCasts = new Dictionary<(Point, Point), ((Rectangle, int)[], FishingCastCapability)>();
            internal readonly FishingArcRejections ArcRejections = new FishingArcRejections();
            internal readonly Dictionary<(Point Pool, Point Stand), ((Rectangle Bounds, int Revision)[] Reads, FishingCastCapability Capability, long Lower, uint RetryAt)>
                UnconfirmedCasts = new Dictionary<(Point, Point), ((Rectangle, int)[], FishingCastCapability, long, uint)>();
            internal readonly HashSet<(Point Pool, Point Stand)> RetriedUnconfirmed = new HashSet<(Point, Point)>();
            internal readonly HashSet<(Point Pool, Point Stand)> UnprovedRetryRoutes = new HashSet<(Point, Point)>();
            internal (Point Pool, Point Stand)? RetryingUnconfirmed;
            internal ((Point Pool, Point Stand) Key, FishingActivity Activity)? ActiveUnconfirmedRetry;
            internal readonly Dictionary<Point, (SiteCandidate Site, CompanionFishingWater.Pond Pond, bool Exhausted)> UnconfirmedRows =
                new Dictionary<Point, (SiteCandidate, CompanionFishingWater.Pond, bool)>();
            internal int Caught;
            internal int ReadCastRevision = -1;
            internal FishingCastCapability? ReadCastCapability, RankCapability;
            internal string LastFailure, Finish;
            internal long MemoryEpoch;
            internal FishingSurfaceClosure Closure;
            internal FishingSurfaceAccess SurfaceAccess;
            internal bool SurveyDeparted, PondMeasured, BiomeRejected;
            internal bool FixedOption;
            internal bool CompareFishingBanks;
            internal (Vector2 Feet, long Distance)? EarlierFishingBank;
            internal bool ReturningToFishingBank;
            internal ArrivalSearch BankFootings, RetryFootings;
            internal bool CandidatesSeeded, LocalWaterTried;
            internal bool ReferenceWaterRead;
            internal CompanionFishingWater ReferenceWater;
            internal bool ContinuousStarted;
            internal string ContinuousStatus;
            internal CompanionFishingWater LocalWater;
            internal TaskJob SurveyJob;
            internal HashSet<string> SurveyChanges;
            internal uint? SurveySaveStarted;
            internal uint NextSurveySave;

            internal SiteWork(SiteSpec spec)
            {
                Spec = spec;
                Observed = new SortedSet<SiteCandidate>(Comparer<SiteCandidate>.Create((left, right) =>
                {
                    int distance = SiteSearchRank(spec, left).CompareTo(SiteSearchRank(spec, right));
                    if (distance != 0) return distance;
                    int available = right.ProvenCastDistance.HasValue.CompareTo(left.ProvenCastDistance.HasValue);
                    if (available != 0) return available;
                    int biome = right.BiomeClue.CompareTo(left.BiomeClue);
                    if (biome != 0) return biome;
                    int row = left.Point.Y.CompareTo(right.Point.Y);
                    if (row != 0) return row;
                    int column = left.Point.X.CompareTo(right.Point.X);
                    return column != 0 ? column : right.ObservedAt.CompareTo(left.ObservedAt);
                }));
            }

            internal void Add(SiteCandidate site)
            {
                if (site.Clue) Choices.Enqueue(site); else Observed.Add(site);
            }

            internal SiteCandidate Peek() => Observed.Count == 0 ? Choices.Peek() : Observed.Min;

            internal void Take(SiteCandidate site)
            {
                if (Observed.Count == 0) Choices.Dequeue(); else Observed.Remove(site);
            }
        }

        private CompanionTaskOutcome TaskInvestigateSite(TaskExecution execution)
        {
            string finish = execution.Operation == "investigate_site" ? execution.Text("finish") :
                execution.Operation == "fish_at" ? "fish" : "arrive";
            var actor = execution.Actor;
            if (!(execution.State is SiteWork work))
            {
                string reference = execution.Text(execution.Operation == "investigate_site" ? "site" : "reference");
                SiteWitness witness = null;
                if (reference != null && !TryResolveSite(reference, actor, out witness))
                    return TaskOutcome("failed", "这条现场地点引用已过期或不属于该队友。");
                SiteSpec spec;
                if (witness != null)
                {
                    // A replaceable shoreline hint cannot replace the native
                    // task's selectors, even when both use the same actor.
                    if (execution.Operation == "investigate_site" && !TryChatSite(reference, actor, execution.Anchor,
                        execution.Text("biome"), execution.Text("liquid"), execution.Text("purpose", finish == "fish" ? "fish" : "observe"),
                        execution.Text("relative_to"), execution.Text("reference"), execution.Number("radius"), execution.Number("ore_type", -1)))
                        return TaskOutcome("failed", "地点凭据与所需群系、水域、范围或用途不符。", reason: "evidence_changed");
                    spec = witness.Spec;
                }
                else if (!TrySiteSpec(actor, execution.Anchor, execution.Text("biome"), execution.Text("liquid"),
                    execution.Text("purpose", finish == "fish" ? "fish" : "observe"), execution.Text("relative_to"),
                    execution.Text("reference"), execution.Number("radius"), out spec, execution.Number("ore_type", -1)))
                    return TaskOutcome("failed", "地点条件或参照点当前不可核实。");
                if (finish == "observe") return QuerySiteEvidence(actor, spec, 4);
                if (finish == "fish" && (spec.Purpose != "fish" || spec.Liquid < 0 || spec.Liquid == 3))
                    return TaskOutcome("failed", "此地点未以实际钓鱼用途查询。");
                if (finish == "fish" && !SiteFishingReady(actor, spec.Liquid, out string equipment, out bool noBait))
                    return SiteFishingBlocked(execution, equipment, noBait, 0);
                work = new SiteWork(spec) { Finish = finish, MemoryEpoch = SharedWorldMemory?.Epoch ?? 0,
                    SurveyJob = finish == "survey" ? execution.Job : null,
                    FixedOption = witness != null && (witness.FixedOption || execution.Operation != "investigate_site" ||
                        execution.Job.FixedSiteReferences?.Contains(reference) == true),
                    Suggested = witness?.Candidate.ForTask(), LocalWaterTried = !execution.Job.PreferObservedShore };
                work.CompareFishingBanks = finish == "fish" && !work.FixedOption && !execution.Job.PreferObservedShore;
                if (work.FixedOption) work.Add(work.Suggested);
                if (actor.Fishing != null) EndFishingActivity(actor);
                SetTaskTravel(actor, null);
                actor.TaskControlId = execution.Job.Id;
                execution.State = work;
            }
            if (work.MemoryEpoch != (SharedWorldMemory?.Epoch ?? 0))
                return TaskOutcome("failed", "世界地形来源已变化，已停止原地点调查。", reason: "evidence_changed");
            RefreshFishingBankCapability(actor, work);
            if (work.Fish != null) return ReadSiteFishing(execution, work);
            // The same actor turn bounds the expensive page, native support
            // and resource measures. Existing body controls remain live.
            // Existing body control continues while the team grants the
            // expensive in-transit scouting slice to a different actor.
            if (!TaskSearchTurn(actor))
                return actor.TaskTravel is TaskTravel travelling && !travelling.Arrived
                    ? SiteTravelProgress(actor, work, "正在前往已知候选地点。")
                    : TaskOutcome("running", "正在分批核对已知资源和站位。", work.Caught, reason: "search_budget");
            ReopenChangedSiteCandidates(work);
            RefreshFishingBankTerrain(actor, work);
            if (finish == "fish" && actor.TaskTravel == null) ReopenChangedSiteStands(actor, work);
            if (work.FixedOption && work.ContinuousStarted && work.Chosen != null &&
                work.RecheckCandidates.ContainsKey((work.Chosen.Point, work.Chosen.Clue)))
                return TaskOutcome("waiting", work.LastFailure, work.Caught);
            if (finish == "fish" && !work.FixedOption && !work.LocalWaterTried)
            {
                var local = ProbeLocalFishingCandidate(actor, work);
                if (local != null) return local;
            }
            if (work.CompareFishingBanks && !work.ReferenceWaterRead)
            {
                var reference = ReadReferenceFishingWater(actor, work);
                if (reference != null) return reference;
            }
            if (work.Chosen == null && !work.RetryingUnconfirmed.HasValue)
            {
                while (work.LocalFishingCandidates?.Count > 0 && work.Chosen == null)
                {
                    var candidate = work.LocalFishingCandidates.Dequeue();
                    if (work.RecheckCandidates.ContainsKey((candidate.Point, candidate.Clue)) ||
                        SitePoolRejected(work, candidate.Point) || SharesDeferredNativeRow(work, candidate) ||
                        !work.Tried.Add(candidate.Point)) continue;
                    work.Chosen = candidate;
                    work.CandidateVersions[(candidate.Point, false)] = candidate.ObservedAt;
                }
            }
            if (work.Chosen?.Clue == true && work.Spec.NeedsResource && !work.FixedOption &&
                SharedWorldMemory?.HasSiteSearchWork(work.Index) == true)
            {
                foreach (var candidate in ReadSiteCandidates(actor, work.Spec, work.Index, local: false))
                    work.Add(candidate);
                if (work.Observed.Count != 0 && !actor.Behavior.Navigator.ActionCommitted && work.ProbeOffset == 0)
                {
                    // A cue can begin useful movement while its page is cold.
                    // Swap to actual resource evidence before spending more
                    // of that route, while keeping it as an available lead.
                    work.Choices.Enqueue(work.Chosen);
                    work.CandidateVersions.Remove((work.Chosen.Point, true));
                    work.Chosen = null;
                    work.Arrival = null;
                    SetTaskTravel(actor, null);
                }
            }
            if (work.Chosen == null)
            {
                if (!work.FixedOption && !work.CandidatesSeeded) SeedSiteSearch(actor, work, work.Suggested);
                if (!work.FixedOption && SharedWorldMemory?.HasSiteSearchWork(work.Index) == true &&
                    (work.Observed.Count < 4 || NeedsCloserSitePages(work, work.Observed.Min)))
                {
                    foreach (var candidate in ReadSiteCandidates(actor, work.Spec, work.Index, local: false))
                        work.Add(candidate);
                }
                for (int i = work.Deferred.Count - 1; i >= 0; i--)
                {
                    var deferred = work.Deferred[i];
                    if (!DeferredSiteTerrainReceived(deferred))
                    {
                        if (!deferred.RouteBudgetSpent) RegisterSharedTerrainDependency(actor, deferred.Missing);
                        continue;
                    }
                    work.Deferred.RemoveAt(i);
                    work.CandidateVersions.Remove((deferred.Candidate.Point, deferred.Candidate.Clue));
                    work.Resumable[deferred.Candidate] = deferred;
                    work.Add(deferred.Candidate);
                }
                for (int budget = 24; budget > 0 && work.CandidateCount != 0 && work.Chosen == null; budget--)
                {
                    var next = work.RetryingUnconfirmed.HasValue &&
                        work.UnconfirmedRows.TryGetValue(work.RetryingUnconfirmed.Value.Pool, out var reserved) &&
                        work.Observed.Contains(reserved.Site) ? reserved.Site : work.Peek();
                    var key = (next.Point, next.Clue);
                    if (work.CandidateVersions.TryGetValue(key, out long tried) && tried >= next.ObservedAt ||
                        work.RecheckCandidates.ContainsKey(key) ||
                        SharesDeferredNativeRow(work, next) ||
                        SitePoolRejected(work, next.Point))
                    {
                        work.Take(next);
                        work.Resumable.Remove(next);
                        if (ReservedUnconfirmedSite(work, next)) ClearSiteFishingRetry(work);
                        continue;
                    }
                    if (!ReservedUnconfirmedSite(work, next) && NeedsCloserSitePages(work, next))
                        return ScheduleUnconfirmedSiteCast(actor, work, work.Caught, out _) ??
                            TaskOutcome("running", "正在分批比较更近的已知地点。", reason: "search_budget");
                    work.Take(next);
                    work.CandidateVersions[key] = next.ObservedAt;
                    work.Tried.Add(next.Point);
                    work.Chosen = next;
                    if (work.Resumable.TryGetValue(next, out var resume))
                    {
                        work.Resumable.Remove(next);
                        RestoreSiteContinuation(actor, work, resume);
                    }
                }
                if (work.Chosen == null)
                {
                    work.Awaiting = work.Deferred.Count == 0 ? (Point?)null : work.Deferred[0].Missing;
                    if (work.Index.Scanning || work.Index.Catalog != null || work.CandidateCount != 0)
                        return TaskOutcome("running", "继续分批核查其他区域。", reason: "search_budget");
                    // Missing evidence can still prevent a nearest claim.
                    // It does not own the hand at an independent known stance.
                    var retry = ScheduleUnconfirmedSiteCast(actor, work, work.Caught, out _);
                    if (retry != null) return retry;
                    if (work.Awaiting.HasValue || SharedWorldMemory != null && work.Index.WaitingForIndex)
                    {
                        if (work.Awaiting.HasValue && work.Deferred.Any(entry => !DeferredSiteTerrainExhausted(actor, entry)))
                            return TaskOutcome("waiting", "当前已查范围没有合适地点，正在等待相关原版地形。", work.Caught,
                                reason: "waiting_for_world");
                        if (!work.Awaiting.HasValue && Main.netMode != 1)
                            return TaskOutcome("waiting", "当前已查范围没有合适地点，等待相关的冷索引页。", work.Caught,
                                reason: "waiting_for_index");
                        return TaskOutcome("blocked", "当前已查范围没有合适地点，仍有未收到的原版地形。", work.Caught,
                            reason: "site_coverage_incomplete");
                    }
                    if (work.UnconfirmedCasts.Count != 0) return RetryUnconfirmedSiteCast(actor, work, work.Caught);
                    return TaskOutcome(work.Caught > 0 ? "partial" : "failed", (work.LastFailure ?? "当前已查范围没有核实到合适地点。") + " " +
                        (SharedWorldMemory?.SiteCoverage ?? "只查了当前已知范围。"), work.Caught, reason: "site_candidates_exhausted");
                }
                work.Awaiting = null;
            }

            var chosen = work.Chosen;
            bool fishing = finish == "fish";
            bool needsResource = work.Spec.NeedsResource;
            if (needsResource && !chosen.Clue && !ActualSiteResource(chosen.Point, work.Spec, fishing, out var missingResource))
            {
                if (missingResource is Point missing) return DeferSiteCandidate(actor, work, missing);
                if (ReservedUnconfirmedSite(work, chosen) && work.RetryingUnconfirmed.HasValue)
                    ForgetUnconfirmedCast(work, work.RetryingUnconfirmed.Value);
                // A confirmed choice is a particular observed resource, not
                // a search hint that can be replaced as conditions change.
                if (work.FixedOption) return RejectSiteCandidate(actor, work, "选定地点的资源已变化或无法核实。",
                    new Rectangle(chosen.Point.X, chosen.Point.Y - 1, 1, 2));
                return RejectSiteCandidate(actor, work, work.Spec.Ore >= 0 ? "先前看到的矿物已变化，正在核对其他候选。" :
                    "先前看到的液体已变化，正在核对其他候选。", new Rectangle(chosen.Point.X, chosen.Point.Y - 1, 1, 2));
            }
            if (chosen.Clue && needsResource && SiteDistance(chosen.Point, CompanionNativeContact.Feet(actor.Body).ToTileCoordinates()) <= 18 * 18)
                return ReconnoiterSite(actor, work, fishing);

            Rectangle? pondSurface = null;
            if (work.Spec.Liquid >= 0 && !chosen.Clue)
            {
                if (!PondObservationCurrent(work.Pond))
                {
                    if (work.PondMeasured)
                    {
                        work.Arrival = null;
                        work.EarlierFishingBank = null;
                        work.ReturningToFishingBank = chosen.ComparedReferenceBank = false;
                        work.BankFootings = work.RetryFootings = null;
                        chosen.BankTerrain = null;
                        chosen.ProvenCastDistance = null;
                        chosen.Banks = null;
                        SetTaskTravel(actor, null);
                    }
                    work.PondMeasured = work.CompareFishingBanks && PondObservationCurrent(chosen.MeasuredFishingPond);
                    work.Pond = work.PondMeasured ? chosen.MeasuredFishingPond : NewPondObservation(chosen.Point);
                }
                int budget = CompanionFishingWater.ScanBudget;
                if (!work.PondMeasured)
                {
                    Tile Read(int x, int y)
                    {
                        var tile = ReadFishingTile(x, y);
                        if (tile == null) work.Awaiting = new Point(x, y);
                        return tile;
                    }
                    var scan = fishing ? work.Pond.ValidateMinimum(ref budget, Read) : work.Pond.ReadSurface(ref budget, Read);
                    if (scan == CompanionFishingWater.Result.Unknown && work.Awaiting is Point waiting)
                        return DeferSiteCandidate(actor, work, waiting);
                    if (scan == CompanionFishingWater.Result.Pending)
                        return TaskOutcome("running", "正在分批核对池界与原版水量。", reason: "search_budget");
                    if (fishing && (!work.Pond.Eligible || work.Pond.Liquid != work.Spec.Liquid))
                    {
                        RejectPool(work);
                        return RejectSiteCandidate(actor, work, "这一处水量或液体种类不符合原版钓鱼条件。", work.Pond.ProofBounds);
                    }
                    work.PondMeasured = true;
                }
                if (fishing && !work.FixedOption)
                {
                    var closure = work.Closure;
                    if (closure == null || !ReferenceEquals(closure.Pond, work.Pond) ||
                        SharedWorldMemory?.SiteTerrainChanged(closure.Bounds, closure.Revision) == true ||
                        closure.Missing is Point restored && WorldTileKnowledge.CellKnown(restored.X, restored.Y))
                        work.Closure = closure = new FishingSurfaceClosure(work.Pond, SharedWorldMemory?.SiteTerrainStamp ?? 0);
                    closure.Revision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
                    if (!closure.Advance(ref budget))
                        return TaskOutcome("running", "正在分批核对水面的实际开口。", reason: "search_budget");
                    if (closure.Missing is Point missing) RegisterSharedTerrainDependency(actor, missing);
                    if (closure.Enclosed)
                    {
                        RejectPool(work, closure.Bounds);
                        return RejectSiteCandidate(actor, work, "这段水面被完整的实体顶和两侧封住，正在核对其它可抛水面。", closure.Bounds);
                    }
                }
                pondSurface = fishing ? work.Spec.ClipWetRow(work.Pond.SurfaceBounds) : work.Pond.SurfaceBounds;
                if (work.CompareFishingBanks && pondSurface is Rectangle supported &&
                    !ReadFishingSurfaceAccess(actor, work, supported, ref budget))
                    return TaskOutcome("running", "正在分批核对可用入水列。", reason: "search_budget");
                if (work.CompareFishingBanks && pondSurface is Rectangle rankedRow && !rankedRow.IsEmpty)
                {
                    long lower = FishingBankLowerBound(work, rankedRow, rankedRow.Left, rankedRow.Right - 1);
                    chosen.MeasuredFishingLower = lower;
                    chosen.MeasuredFishingPond = work.Pond;
                    chosen.LowerTerrain = work.SurfaceAccess == null ? work.Pond.ProofBounds :
                        Rectangle.Union(work.Pond.ProofBounds, work.SurfaceAccess.Bounds);
                    chosen.LowerRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
                    // The page clue is only an optimistic rank. Use the
                    // measured row before asking the body to travel there.
                    if (!chosen.ProvenCastDistance.HasValue && !ReservedUnconfirmedSite(work, chosen) && work.Observed.Any(other =>
                        other.ProvenCastDistance is long proved && proved <= lower))
                    {
                        YieldRankedSite(actor, work);
                        return TaskOutcome("running", "该水面已核实，正在接续可用的更近抛点。", work.Caught, reason: "search_budget");
                    }
                }
            }
            if (work.Arrival == null)
            {
                Point bodyFeet = CompanionNativeContact.Feet(actor.Body).ToTileCoordinates();
                int x = chosen.Point.X;
                var preferred = chosen.Footing;
                if (pondSurface is Rectangle span && span.Width > 0)
                {
                    x = work.CompareFishingBanks ? BestFishingApproachColumn(work, span) : ClosestSiteColumn(span, bodyFeet.X);
                }
                work.Arrival = new ArrivalSearch { X = x, Y = chosen.Point.Y, HorizontalRadius = fishing ? 20 : 8,
                    VerticalRadius = 12, Name = chosen.Name, ResourceBounds = pondSurface,
                    PreferredFooting = preferred, SiteWater = work.Spec.Liquid >= 0 && !chosen.Clue ? (Point?)chosen.Point : null };
                if (fishing && !work.FixedOption && work.Spec.Biome == "desert" && !chosen.Clue &&
                    SharedWorldMemory?.SiteSceneCannotBeDesert(SiteSceneSearchBounds(actor.Body, work.Arrival)) == true)
                {
                    var scene = SiteSceneSearchBounds(actor.Body, work.Arrival);
                    RejectPool(work, scene);
                    return RejectSiteCandidate(actor, work, "已知池边地形不足以形成原版沙漠，正在核对其他候选。", scene);
                }
            }
            if (work.Arrival.RejectedBiomeOrigins?.Count > 0 && SharedWorldMemory?.SiteTerrainChanged(
                SiteSceneSearchBounds(actor.Body, work.Arrival), work.Arrival.BiomeRevision) == true)
            {
                work.Arrival.RejectedBiomeOrigins.Clear();
                foreach (var stand in work.Arrival.RejectedBiomeStands) ReopenSiteFooting(work.Arrival, stand);
                work.Arrival.RejectedBiomeStands.Clear();
                work.BiomeRejected = false;
            }
            var currentPool = work.Pond?.SurfaceBounds.Location ?? chosen.Point;
            bool retryingStand = work.RetryingUnconfirmed?.Pool == currentPool;
            var footings = retryingStand ? work.RetryFootings ?? (work.RetryFootings = NewUnconfirmedFishingFooting(actor, work)) : work.Arrival;
            RotateTaskFooting(actor, footings);
            // The actual current stand is eligible even before a route has
            // been assigned. The same pond, biome, support and cast geometry
            // gates apply here and after a navigation arrival.
            if (fishing && !chosen.Clue && !retryingStand && actor.TaskTravel == null && TaskPylonRequirementMet(actor, execution.Job) &&
                TryObservedSiteFeet(actor, work, out var localFeet))
                SetTaskTravel(actor, new TaskTravel { Feet = localFeet, Arrived = true, Name = chosen.Name });
            if (actor.TaskTravel == null)
            {
                if (!FindTaskFooting(actor, footings, out var feet, out bool exhausted,
                    fishing ? (Func<Vector2, bool>)(point => !SiteCastUnavailable(work, point) &&
                        (retryingStand || CanImproveFishingBank(actor.Body, work, point))) : null))
                {
                    if (exhausted)
                    {
                        if (retryingStand)
                        {
                            var unavailable = work.RetryingUnconfirmed.Value;
                            ClearSiteFishingRetry(work);
                            // A route without proof is still unknown, not an
                            // issued retry. Either way the ordinary bank cursor
                            // was never consumed while finding this exact stand.
                            if (footings.UnprovenRoute) work.UnprovedRetryRoutes.Add(unavailable);
                            else work.RetriedUnconfirmed.Add(unavailable);
                            return TaskOutcome("running", "此钓位的原版浮漂尚未确认，正在核对其他钓位。", work.Caught, reason: "cast_reposition");
                        }
                        if (work.UnconfirmedCasts.Keys.Any(key => key.Pool == currentPool))
                        {
                            if (work.FixedOption || work.Pond == null)
                                return RetryUnconfirmedSiteCast(actor, work, work.Caught, currentPool);
                            // Every unfinished pool keeps its own stands even
                            // while a different pool gets a normal or retry turn.
                            work.UnconfirmedRows[currentPool] = (chosen, work.Pond, true);
                            if (work.CandidateCount != 0 || SharedWorldMemory?.HasSiteSearchWork(work.Index) == true)
                            {
                                YieldSiteForOtherWater(actor, work, resumeBank: false);
                                return TaskOutcome("running", "这处原版浮漂尚未确认，正在核对其他候选。", work.Caught);
                            }
                            return RetryUnconfirmedSiteCast(actor, work, work.Caught);
                        }
                        if (work.EarlierFishingBank.HasValue)
                        {
                            if (work.Arrival.UnprovenRoute)
                                return TaskOutcome("blocked", "可能更近的站位仍缺通路证据。", work.Caught, reason: "site_coverage_incomplete");
                            return ReturnToEarlierFishingBank(actor, work, work.Caught);
                        }
                        var footprint = work.BiomeRejected ? SiteSceneSearchBounds(actor.Body, work.Arrival) : SiteStandSearchBounds(actor.Body, work.Arrival);
                        var pool = work.Pond?.SurfaceBounds.Location ?? chosen.Point;
                        var castReads = work.RejectedCasts.Where(rejected => rejected.Key.Pool == pool)
                            .SelectMany(rejected => rejected.Value.Reads).Distinct().ToArray();
                        bool castFailed = castReads.Length != 0;
                        if (work.Pond != null && !work.Arrival.UnprovenRoute && !castFailed)
                            RejectPool(work, footprint, castDependent: fishing);
                        return RejectSiteCandidate(actor, work, work.BiomeRejected ? "已核的站位原版没有判定为" + SiteBiomeName(work.Spec.Biome) +
                            "，正在核对其他候选。" :
                            work.Arrival.RejectedRoute ? "已知通路未能抵达这一处可站立的位置，正在核对其他候选。" :
                            "这一处没有找到可确认的安全落脚点。", footprint, castFailed ? pool : (Point?)null, castDependent: fishing, castReads: castReads);
                    }
                    if (footings.Awaiting is Point missing && (work.CandidateCount != 0 || retryingStand))
                        return DeferSiteCandidate(actor, work, missing);
                    return TaskFootingWait(footings, work.Caught);
                }
                SetTaskTravel(actor, new TaskTravel { Feet = feet, Name = chosen.Name });
                if (finish == "survey" && !work.SurveyDeparted)
                {
                    work.SurveyDeparted = true;
                    PublishTaskChatProgress(execution.Job, "正在前往" + chosen.Name + "核查。");
                }
            }
            if (actor.TaskTravel.Temporary || !actor.TaskTravel.Arrived)
                return SiteTravelProgress(actor, work, "正在前往" + chosen.Name + "核实。");
            if (chosen.Clue && needsResource) return ReconnoiterSite(actor, work, fishing);
            if (work.Spec.Biome != null && !ReadActorEnvironment(actor, exactOrigin: true))
            {
                if (MissingEnvironmentSection(actor.Body.Center.ToTileCoordinates()) is Point missing)
                    return DeferSiteCandidate(actor, work, missing);
                return TaskOutcome("waiting", "正在等实际落脚点附近的原版群系资料。", work.Caught, reason: "waiting_for_world");
            }
            if (!OriginalSiteBiome(actor.Body, work.Spec.Biome))
            {
                work.BiomeRejected = true;
                if (work.Spec.Biome == "desert" && SharedWorldMemory?.SiteSceneCannotBeDesert(SiteSceneSearchBounds(actor.Body, work.Arrival)) == true)
                {
                    var scene = SiteSceneSearchBounds(actor.Body, work.Arrival);
                    if (work.Pond != null) RejectPool(work, scene);
                    return RejectSiteCandidate(actor, work, "已核的站位原版没有判定为沙漠，附近已知地形也不足以形成沙漠。", scene);
                }
                // A native rejection is valid only for the same sample
                // origin. Interior stands at the same height can differ.
                RejectSiteBiome(actor, work.Arrival, actor.TaskTravel.Feet);
                RotateTaskFooting(actor, footings, arrivedOutsideReach: true);
                return TaskOutcome("running", "到场后原版没有判定为" + SiteBiomeName(work.Spec.Biome) + "，正在核对同一处其他站位。");
            }
            if (!fishing)
            {
                Vector2 actual = CompanionNativeContact.Feet(actor.Body);
                actor.TaskLastFeet = actual;
                if (finish == "survey") return SettleSiteSurvey(execution, work, actual.ToTileCoordinates());
                if (finish == "stay")
                {
                    SetTaskTravel(actor, new TaskTravel { Feet = actual, Arrived = true, LocalHold = true, Name = chosen.Name });
                    execution.Job.KeepControl = true;
                }
                return TaskOutcome("succeeded", "已到场并确认" + chosen.Name + "的实际落脚点。" +
                    (finish == "stay" ? "队友留在这里等候。" : ""), 1);
            }

            if (!SiteFishingReady(actor, work.Spec.Liquid, out string reason, out bool noBaitAtBank))
                return SiteFishingBlocked(execution, reason, noBaitAtBank, work.Caught);
            execution.FishingBaitNotice = false;
            var fishingSite = new FishingAnchor(work.ReturningToFishingBank ? actor.TaskTravel.Feet :
                CompanionNativeContact.Feet(actor.Body), actor.Body.gravDir);
            work.Fish = new TaskFish
            {
                Site = work.Arrival, Quantity = Math.Max(0, execution.Number("quantity") - work.Caught), Type = execution.Number("item_type"),
                FinishOnBait = FinishFishingOn(execution, "bait"), FinishOnOverflow = FinishFishingOn(execution, "inventory"),
                Activity = BeginFishingActivity(actor, fishingSite)
            };
            work.Fish.Activity.OwnerTaskId = execution.Job.Id;
            // Route arrival can occupy the intended contact within native
            // tolerance from an adjacent tile. The authorized stand still
            // owns this original hand, not the rounded live feet.
            var admittedStand = (work.Pond?.SurfaceBounds.Location ?? chosen.Point, actor.TaskTravel.Feet.ToTileCoordinates());
            if (work.RetryingUnconfirmed?.Equals(admittedStand) == true)
                work.ActiveUnconfirmedRetry = (admittedStand, work.Fish.Activity);
            work.Fish.Activity.RequiredSiteLiquid = work.Spec.Liquid;
            work.Fish.Activity.RequiredSiteBiome = work.Spec.Biome;
            work.Fish.Activity.RequiredSiteWater = chosen.Point;
            work.Fish.Activity.RequiredSiteScope = work.Spec;
            work.Fish.Activity.RequiredPond = work.Pond;
            work.Fish.Activity.RankedAdmissionRequired = work.Fish.Activity.CompareSiteCast = work.CompareFishingBanks;
            if (work.CompareFishingBanks) work.Fish.Activity.ArcRejections = work.ArcRejections;
            SetTaskTravel(actor, null);
            return TaskOutcome("running", "已核实池边，正在使用队友自己的钓具。");
        }

        private sealed class FishingSurfaceClosure
        {
            internal readonly CompanionFishingWater.Pond Pond;
            internal readonly Rectangle Bounds;
            internal int Revision;
            internal Point? Missing { get; private set; }
            internal bool Enclosed { get; private set; }
            private int next;
            private bool finished;

            internal FishingSurfaceClosure(CompanionFishingWater.Pond pond, int revision)
            {
                Pond = pond;
                Revision = revision;
                var row = pond.SurfaceBounds;
                Bounds = new Rectangle(row.Left - 1, row.Top - 1, row.Width + 2, 3);
                finished = row.Width == 0;
            }

            internal bool Advance(ref int budget)
            {
                int total = Bounds.Width * 2 + 2;
                while (!finished && budget-- > 0 && next < total)
                {
                    // Read the roof first for open pools. Then read both
                    // sides of the native first-wet band and its continuous
                    // lower liquid row, which excludes an inlet from below.
                    int side = next - Bounds.Width;
                    bool cover = side < 0;
                    bool wall = side >= 0 && side < 4;
                    int x = cover ? Bounds.Left + next : wall ? (side % 2 == 0 ? Bounds.Left : Bounds.Right - 1) :
                        Bounds.Left + 1 + side - 4;
                    int y = cover ? Bounds.Top : wall ? Bounds.Top + 1 + side / 2 : Bounds.Bottom - 1;
                    var tile = ReadFishingTile(x, y);
                    next++;
                    if (tile == null)
                    {
                        if (!WorldTileKnowledge.CellKnown(x, y)) Missing = new Point(x, y);
                        finished = true;
                    }
                    else if (cover || wall)
                        finished = !FishingFullSolid(tile);
                    else
                        finished = tile.liquid != byte.MaxValue || tile.liquidType() != Pond.Liquid ||
                            !CompanionFishingWater.MeasureTile(tile);
                }
                if (finished) return true;
                return Enclosed = finished = next == total;
            }
        }

        private void PumpContinuousSiteFishing(Actor actor)
        {
            var execution = actor.ContinuousSiteFishing;
            if (execution == null || execution.Job.Paused) return;
            if (actor.TaskControlId != execution.Job.Id || !TaskActor(execution.Job.Identity, out _))
            {
                ClearTaskControl(actor);
                return;
            }
            var work = (SiteWork)execution.State;
            var activity = work.Fish?.Activity;
            // A no-birth receipt needs the same site handoff after the
            // first wet float has detached this task from the finite queue.
            if (activity != null && activity.RetryUnconfirmedAt == 0 && !activity.SiteWaterExhausted && !activity.SiteBiomeMismatch &&
                !(activity.CompareSiteCast && activity.Cast?.Found == true) &&
                !(activity.WaterTerrainPending && (work.CandidateCount > 0 || work.Arrival?.Reopened?.Count > 0))) return;
            if (!TaskSearchTurn(actor)) return;
            var next = TaskInvestigateSite(execution);
            work.ContinuousStatus = next.Detail;
            if (next.Reason == "evidence_changed")
                StopTask(execution.Job.Identity.OwnerId, execution.Job.Identity.ProfileId, execution.Job.Id);
        }

        private static string ContinuousFishingStatus(Actor actor) =>
            actor.Fishing?.Status ?? (actor.ContinuousSiteFishing?.State as SiteWork)?.ContinuousStatus;

        private void SaveSiteFailureEvidence(TaskExecution execution, string state)
        {
            if ((state != "partial" && state != "failed") || !(execution.State is SiteWork work) ||
                work.RecheckCandidates.Count == 0) return;
            // Keep each observation's own revision. A dependency can have
            // changed before the task finishes exporting its failure.
            execution.Job.SiteReadEvidence = work.RecheckCandidates.Values.SelectMany(entry =>
                new[] { (entry.Terrain, entry.Revision) }.Concat(entry.CastReads ?? Array.Empty<(Rectangle, int)>())).Distinct().ToArray();
            execution.Job.SiteEvidenceRevision = -1;
        }

        private bool NeedsCloserSitePages(SiteWork work, SiteCandidate candidate) => !work.FixedOption && work.Spec.NeedsResource &&
            (candidate == null || !candidate.Clue) &&
            SharedWorldMemory?.UnreadSitePagesMayBeCloser(work.Index, work.Spec.Center, work.Spec.Radius,
                candidate == null || candidate.Clue ? Int64.MaxValue : SiteSearchRank(work.Spec, candidate)) == true;

        private static long SiteSearchRank(SiteSpec spec, SiteCandidate site)
        {
            if (!site.ProvenCastDistance.HasValue && site.MeasuredFishingLower is long lower) return lower;
            if (site.ProvenCastDistance.HasValue || spec.Purpose != "fish" || site.Clue ||
                !(site.ProbeBounds is Rectangle page) || page.IsEmpty) return SiteRank(spec, site);
            // A sample is one wet cell, not a lower bound for its page.
            // Only the verified trajectory may become an upper bound.
            return SiteDistance(spec.Center, new Point(ClosestSiteColumn(page, spec.Center.X),
                Math.Max(page.Top, Math.Min(page.Bottom - 1, spec.Center.Y))));
        }

        private static int ClosestSiteColumn(Rectangle row, int column) => Math.Max(row.Left, Math.Min(row.Right - 1, column));

        private CompanionTaskOutcome ReadReferenceFishingWater(Actor actor, SiteWork work)
        {
            var water = work.ReferenceWater ?? (work.ReferenceWater = new CompanionFishingWater(work.Spec.Center.ToWorldCoordinates()));
            int budget = CompanionFishingWater.ScanBudget;
            if (water.AdvanceAroundGaps(ref budget, ReadFishingTile, point => RegisterSharedTerrainDependency(actor, point)) ==
                CompanionFishingWater.Result.Pending)
                return TaskOutcome("running", "正在分批核对参照点附近的独立水面。", reason: "search_budget");

            // Several disconnected rows can share a world-index page. Keep
            // one real exposed sample per run in the reference's local read.
            Point? best = null;
            Point? previous = null;
            foreach (var entry in water.Entries.OrderBy(entry => entry.Cell.Y).ThenBy(entry => entry.Cell.X))
            {
                var cell = entry.Cell;
                if (!ActualSiteResource(cell, work.Spec, true)) continue;
                if (previous is Point prior && (cell.Y != prior.Y || cell.X != prior.X + 1))
                {
                    AddBest();
                    best = null;
                }
                if (!best.HasValue || SiteDistance(work.Spec.Center, cell) < SiteDistance(work.Spec.Center, best.Value)) best = cell;
                previous = cell;
            }
            AddBest();
            work.ReferenceWater = null;
            work.ReferenceWaterRead = true;
            return null;

            void AddBest()
            {
                if (best is Point closest)
                    work.Add(new SiteCandidate { Point = closest, Surface = true, Name = SiteLiquidName(work.Spec.Liquid) });
            }
        }

        private static bool CanImproveFishingBank(Player body, SiteWork work, Vector2 feet)
        {
            if (work.SurfaceAccess?.Pond == work.Pond && work.SurfaceAccess?.Separates(body, feet) == true) return false;
            if (!work.EarlierFishingBank.HasValue) return true;
            var earlier = work.EarlierFishingBank.Value;
            var row = work.Spec.ClipWetRow(work.Pond.SurfaceBounds);
            // An admitted wet entry is inside the native water search
            // circle. Allow extra local arrival/stance adjustment and use
            // just the horizontal projection for a conservative bound.
            const int arrivalAllowance = 32;
            const int reach = CompanionFishingWater.Radius + arrivalAllowance;
            int left = Math.Max(row.Left, (int)Math.Floor((feet.X - reach) / 16));
            int right = Math.Min(row.Right - 1, (int)Math.Floor((feet.X + reach) / 16));
            if (left > right) return false;
            long lower = FishingBankLowerBound(work, row, left, right);
            if (lower < earlier.Distance) return true;
            if (lower != long.MaxValue && work.Chosen.Banks != null) work.Chosen.Banks.Pruned[feet] = lower;
            return false;
        }

        private static long FishingBankLowerBound(SiteWork work, Rectangle row, int left, int right)
        {
            int? column = work.SurfaceAccess?.Closest(work.Spec.Center.X, left, right);
            if (work.SurfaceAccess == null || work.SurfaceAccess.Pond != work.Pond)
                column = Math.Max(left, Math.Min(right, work.Spec.Center.X));
            return column.HasValue ? SiteDistance(work.Spec.Center, new Point(column.Value, row.Top)) : long.MaxValue;
        }

        private bool ReadFishingSurfaceAccess(Actor actor, SiteWork work, Rectangle row, ref int budget)
        {
            if (row.IsEmpty || !TryFishingRod(actor, work.Spec.Liquid, out var rod) || !FishingSurfaceAccess.CanRead(rod))
            {
                work.SurfaceAccess = null;
                return true;
            }
            var memory = SharedWorldMemory;
            var access = work.SurfaceAccess;
            if (access == null || !ReferenceEquals(access.Pond, work.Pond) || access.Speed != rod.shootSpeed ||
                memory?.SiteTerrainChanged(access.Bounds, access.Revision) == true)
                work.SurfaceAccess = access = new FishingSurfaceAccess(work.Pond, row, rod.shootSpeed, memory?.SiteTerrainStamp ?? 0);
            access.Revision = memory?.SiteTerrainStamp ?? 0;
            return access.Advance(ref budget);
        }

        private ArrivalSearch NewFishingBankFootings(SiteWork work)
        {
            var row = work.Spec.ClipWetRow(work.Pond.SurfaceBounds);
            return new ArrivalSearch
            {
                X = BestFishingApproachColumn(work, row), Y = row.Top, HorizontalRadius = 20, VerticalRadius = 12,
                Name = work.Chosen.Name, ResourceBounds = row, SiteWater = work.Chosen.Point
            };
        }

        private static int BestFishingApproachColumn(SiteWork work, Rectangle row) =>
            work.SurfaceAccess != null && ReferenceEquals(work.SurfaceAccess.Pond, work.Pond) ?
                work.SurfaceAccess.Closest(work.Spec.Center.X, row.Left, row.Right - 1) ?? ClosestSiteColumn(row, work.Spec.Center.X) :
                ClosestSiteColumn(row, work.Spec.Center.X);

        private void RememberFishingBankTerrain(Actor actor, SiteWork work, FishingActivity activity)
        {
            var site = work.Chosen;
            var bounds = activity.CastSearchBounds ?? work.Pond.ProofBounds;
            if (work.SurfaceAccess != null && work.SurfaceAccess.Pond == work.Pond)
                bounds = Rectangle.Union(bounds, work.SurfaceAccess.Bounds);
            if (work.BankFootings != null)
                bounds = Rectangle.Union(bounds, SiteStandSearchBounds(actor.Body, work.BankFootings));
            site.BankTerrain = site.BankTerrain is Rectangle previous ? Rectangle.Union(previous, bounds) : bounds;
            site.BankRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
            if (activity.CastSearchDependencies is HashSet<(Rectangle Bounds, int Revision)> rejections)
            {
                var banks = site.Banks ?? (site.Banks = new FishingBankKnowledge());
                (banks.ComparedRejections ?? (banks.ComparedRejections = new HashSet<(Rectangle, int)>())).UnionWith(rejections);
            }
        }

        private bool RefreshFishingBankTerrain(Actor actor, SiteWork work)
        {
            var memory = SharedWorldMemory;
            if (!work.CompareFishingBanks || memory == null || work.BankTerrainRead == memory.SiteTerrainStamp) return false;
            work.BankTerrainRead = memory.SiteTerrainStamp;
            bool changed = false;
            foreach (var option in work.Observed.Where(site => Stale(site)).ToArray())
            {
                work.Observed.Remove(option); // Rank is part of its set ordering.
                Invalidate(option);
                work.CandidateVersions.Remove((option.Point, option.Clue));
                work.Add(option);
                changed = true;
            }
            if (work.Chosen != null && Stale(work.Chosen))
            {
                Invalidate(work.Chosen);
                work.SurfaceAccess = null;
                work.EarlierFishingBank = null;
                work.ReturningToFishingBank = false;
                work.BankFootings = null;
                work.Arrival = work.PondMeasured && work.Pond != null ? NewFishingBankFootings(work) : null;
                if (work.Fish == null) SetTaskTravel(actor, null);
                changed = true;
            }
            return changed;

            bool Stale(SiteCandidate site) => site.BankTerrain is Rectangle bounds &&
                memory.SiteTerrainChanged(bounds, site.BankRevision) || site.LowerTerrain is Rectangle lower &&
                memory.SiteTerrainChanged(lower, site.LowerRevision) ||
                site.Banks?.ComparedRejections?.Any(proof => memory.SiteTerrainChanged(proof.Bounds, proof.Revision)) == true;

            void Invalidate(SiteCandidate site)
            {
                site.BankTerrain = null;
                site.ProvenCastDistance = null;
                site.MeasuredFishingLower = null;
                site.MeasuredFishingPond = null;
                site.LowerTerrain = null;
                site.ComparedReferenceBank = false;
                site.Banks = null;
            }
        }

        private bool FishingBankCapabilityChanged(Actor actor, SiteWork work, out FishingCastCapability current)
        {
            current = default;
            var activity = work.Fish?.Activity;
            if (!work.CompareFishingBanks || activity?.RankedAdmissionReceived == true ||
                FishingCastInFlight(actor, activity) || !CanReadBankCapability(actor, activity) ||
                !TryFishingRod(actor, work.Spec.Liquid, out var rod)) return false;
            current = new FishingCastCapability(actor.Body, rod);
            if (!work.RankCapability.HasValue) work.RankCapability = current;
            return !work.RankCapability.Value.Equals(current);
        }

        private static bool CanReadBankCapability(Actor actor, FishingActivity activity) => activity == null
            ? FishingGearStrategy(actor) == 0 && !actor.TileReachPending
            : !RankedFishingGearPending(actor, activity);

        private void RefreshFishingBankCapability(Actor actor, SiteWork work)
        {
            if (!FishingBankCapabilityChanged(actor, work, out var current)) return;
            bool surfaceChanged = !work.RankCapability.Value.SameSurfaceBound(current);
            work.RankCapability = current;
            // The selected rod and physical shape own the ranking and the
            // stand cursors. Pool measurements and terrain-only rejections
            // survive an equipment change, including completed index pages.
            if (surfaceChanged) work.SurfaceAccess = null;
            foreach (var option in work.Observed.ToArray())
            {
                if (option.Banks == null && !option.ProvenCastDistance.HasValue &&
                    !(surfaceChanged && option.MeasuredFishingLower.HasValue)) continue;
                work.Observed.Remove(option);
                Invalidate(option);
                work.Add(option);
            }
            foreach (var saved in work.Deferred.Concat(work.Resumable.Values))
            {
                Invalidate(saved.Candidate);
                saved.Arrival = NewArrivalForCapability(saved.Arrival);
                saved.Travel = null;
                saved.BankFootings = saved.RetryFootings = null;
                saved.EarlierFishingBank = null;
                saved.ReturningToFishingBank = false;
            }
            foreach (var rejection in work.RecheckCandidates.Values.Where(row => row.CastDependent).ToArray())
                ReopenSiteCandidate(work, rejection.Site);
            work.RejectedPonds.RemoveAll(pool => pool.CastDependent);
            ReopenChangedSiteStands(actor, work);
            if (work.Chosen == null || work.Chosen.Clue) return;
            Invalidate(work.Chosen);
            var arrival = NewArrivalForCapability(work.Arrival);
            var activity = work.Fish?.Activity;
            if (activity?.Hold == true && activity.Gravity == actor.Body.gravDir)
            {
                // This activity still owns the bank and any prepared gear.
                // Restart the comparison, leaving native retirement and the
                // loan return to a real move or exit from the activity.
                work.Arrival = arrival;
                activity.ResetCandidates();
                activity.CompareSiteCast = true;
                activity.CastConfirmed = activity.SiteWaterExhausted = activity.WaterTerrainPending = false;
                activity.CastSearchBounds = null;
                activity.AwaitingTile = activity.SurveyDependency = null;
                activity.NextFreshSearch = 0;
            }
            else if (activity != null)
                MoveSiteFishingBank(actor, work, work.Caught + work.Fish.Caught, arrival);
            else
            {
                work.Arrival = arrival;
                SetTaskTravel(actor, null);
            }
            work.EarlierFishingBank = null;
            work.ReturningToFishingBank = false;
            work.BankFootings = work.RetryFootings = null;

            void Invalidate(SiteCandidate site)
            {
                site.Banks = null;
                site.BankTerrain = null;
                if (site.ProvenCastDistance.HasValue || site.ComparedReferenceBank) site.Footing = null;
                site.ProvenCastDistance = null;
                site.ComparedReferenceBank = false;
                if (!surfaceChanged) return;
                site.MeasuredFishingLower = null;
                site.LowerTerrain = null;
            }
        }

        private static ArrivalSearch NewArrivalForCapability(ArrivalSearch prior)
        {
            if (prior == null) return null;
            return new ArrivalSearch
            {
                X = prior.X, Y = prior.Y, Name = prior.Name, HorizontalRadius = prior.HorizontalRadius,
                VerticalRadius = prior.VerticalRadius, ResourceBounds = prior.ResourceBounds, SiteWater = prior.SiteWater,
                RejectedBiomeOrigins = prior.RejectedBiomeOrigins, RejectedBiomeStands = prior.RejectedBiomeStands,
                BiomeRevision = prior.BiomeRevision
            };
        }

        private void SeedSiteSearch(Actor actor, SiteWork work, SiteCandidate suggestion)
        {
            work.CandidatesSeeded = true;
            var spec = work.Spec;
            var candidates = ReadSiteCandidates(actor, spec, work.Index);
            if (suggestion != null) candidates = new[] { suggestion }.Concat(candidates).ToArray();
            foreach (var candidate in RankSiteCandidates(candidates, spec)) work.Add(candidate);
            work.Choices.Enqueue(new SiteCandidate { Point = spec.Center, Clue = spec.NeedsResource,
                Name = "参照点附近", Evidence = "请求的调查中心" });
            int reach = spec.Radius == 0 ? 32 : Math.Min(32, spec.Radius);
            if (reach < 12) return;
            foreach (var offset in new[] { new Point(reach, 0), new Point(-reach, 0), new Point(0, reach), new Point(0, -reach) })
            {
                var point = new Point(spec.Center.X + offset.X, spec.Center.Y + offset.Y);
                if (WorldGen.InWorld(point.X, point.Y, 12))
                    work.Choices.Enqueue(new SiteCandidate { Point = point, Clue = spec.NeedsResource, Name = "参照点周边" });
            }
        }

        private CompanionTaskOutcome ProbeLocalFishingCandidate(Actor actor, SiteWork work)
        {
            var feet = CompanionNativeContact.Feet(actor.Body);
            var spec = work.Spec;
            if (work.LocalWater == null)
            {
                if (SiteDistance(feet.ToTileCoordinates(), spec.Center) > 20 * 20 ||
                    !CompanionNativeContact.ObservedSupport(actor.Body) ||
                    spec.Biome != null && (!ReadActorEnvironment(actor, exactOrigin: true) || !OriginalSiteBiome(actor.Body, spec.Biome)))
                {
                    work.LocalWaterTried = true;
                    return null;
                }
                work.LocalWater = new CompanionFishingWater(feet);
            }
            // Use the same bounded surface search as the original fishing
            // activity. Do not start distant index work until this opportunity is checked.
            int budget = CompanionFishingWater.ScanBudget;
            var scan = work.LocalWater.AdvanceAroundGaps(ref budget, ReadFishingTile, point => RegisterSharedTerrainDependency(actor, point));
            if (scan == CompanionFishingWater.Result.Pending)
                return TaskOutcome("running", "正在核对当前岸边的可抛竿水面。");
            work.LocalWaterTried = true;
            if (scan == CompanionFishingWater.Result.Ready)
                foreach (var entry in work.LocalWater.Entries)
                {
                    var point = entry.Cell;
                    if (!ActualSiteResource(point, spec, true) || !SiteFootingNearWater(actor.Body, feet, point, null, out _)) continue;
                    if (work.LocalFishingCandidates == null) work.LocalFishingCandidates = new Queue<SiteCandidate>();
                    work.LocalFishingCandidates.Enqueue(new SiteCandidate { Point = point, Surface = true, Name = "当前岸边" });
                }
            work.LocalWater = null;
            return null;
        }

        private static Rectangle SiteStandSearchBounds(Player body, ArrivalSearch arrival)
        {
            var stands = arrival.ResourceBounds ?? new Rectangle(arrival.X, arrival.Y, 1, 1);
            stands.Inflate(arrival.HorizontalRadius + 2, arrival.VerticalRadius + (body.height + 31) / 32 + 2);
            return stands;
        }

        private static Rectangle SiteSceneSearchBounds(Player body, ArrivalSearch arrival)
        {
            var stands = SiteStandSearchBounds(body, arrival);
            return Rectangle.Union(Utils.CenteredRectangle(new Point(stands.Left, stands.Top), SceneMetrics.ZoneScanSize),
                Utils.CenteredRectangle(new Point(stands.Right - 1, stands.Bottom - 1), SceneMetrics.ZoneScanSize));
        }

        private bool TryObservedSiteFeet(Actor actor, SiteWork work, out Vector2 feet)
        {
            feet = CompanionNativeContact.Feet(actor.Body);
            if (work.Chosen.Clue || !work.Spec.NeedsResource || Math.Abs(actor.Body.velocity.X) > 1.25f ||
                Math.Abs(actor.Body.velocity.Y) > 0.25f) return false;
            var area = work.Arrival;
            // When comparing or returning, do not immediately select the
            // stance just vacated. Its already measured arc has its own bound.
            if (work.EarlierFishingBank.HasValue || work.ReturningToFishingBank &&
                area.PreferredFooting != feet.ToTileCoordinates())
                return false;
            var site = area.ResourceBounds ?? new Rectangle(area.X, area.Y, 1, 1);
            site.Inflate(area.HorizontalRadius, area.VerticalRadius);
            if (!site.Contains(feet.ToTileCoordinates()) || SiteCastUnavailable(work, feet) ||
                work.Spec.Biome != null && (!ReadActorEnvironment(actor, exactOrigin: true) || !OriginalSiteBiome(actor.Body, work.Spec.Biome)) ||
                !CompanionNativeContact.ObservedSupport(actor.Body) ||
                area.SiteWater is Point water && !SiteFootingNearWater(actor.Body, feet, water, area.ResourceBounds, out _))
                return false;
            return true;
        }

        private CompanionTaskOutcome ReconnoiterSite(Actor actor, SiteWork work, bool surface)
        {
            const int radius = 24, step = 112;
            var target = work.Chosen.ProbeBounds;
            var center = target?.Center ?? work.Chosen.Point;
            // The original 74eaf7ef index can carry a full count but no
            // sample for water. Visit its entire known page, including edges.
            int spanX = target?.Width ?? 2 * radius + 1;
            int spanY = target?.Height ?? 2 * radius + 1;
            int count = spanX * spanY;
            if (!work.ProbeWater.HasValue)
            {
                int remaining = step;
                if (work.ProbeGaps?.Count > 0)
                {
                    // Only known dependencies reenter the cell slice. A
                    // delayed region does not restart the already read page.
                    Point? ready = null;
                    foreach (var section in work.ProbeGaps.Keys)
                    {
                        if (WorldTileKnowledge.CellKnown(section.X, section.Y)) ready = ready ?? section;
                        else RegisterSharedTerrainDependency(actor, section);
                    }
                    if (ready is Point loaded)
                    {
                        var pending = work.ProbeGaps[loaded];
                        while (remaining > 0 && pending.Count != 0)
                        {
                            remaining--;
                            if (ReadProbeCell(pending.Dequeue())) break;
                        }
                        if (pending.Count == 0) work.ProbeGaps.Remove(loaded);
                    }
                }
                int end = Math.Min(count, work.ProbeOffset + Math.Max(0, remaining));
                for (; !work.ProbeWater.HasValue && work.ProbeOffset < end; work.ProbeOffset++)
                {
                    var point = target.HasValue ? new Point(target.Value.Left + work.ProbeOffset % spanX,
                        target.Value.Top + work.ProbeOffset / spanX) :
                        new Point(center.X + AlternatingOffset(work.ProbeOffset % spanX), center.Y + AlternatingOffset(work.ProbeOffset / spanX));
                    if (!WorldGen.InWorld(point.X, point.Y, 4)) continue;
                    if (!work.Spec.Includes(point)) continue;
                    ReadProbeCell(point);
                }
            }
            if (!work.ProbeWater.HasValue && work.ProbeOffset == count && work.ProbeGaps?.Count > 0)
                return DeferSiteCandidate(actor, work, work.ProbeGaps.Keys.First());
            if (!work.ProbeWater.HasValue)
                return work.ProbeOffset < count ? TaskOutcome("running", "正在这片区域分批核查实际资源。") :
                    RejectSiteCandidate(actor, work, "已调查这处附近的已知地形，未找到符合条件的资源。",
                        target ?? new Rectangle(center.X - radius, center.Y - radius, spanX, spanY));

            var wet = work.ProbeWater.Value;
            work.Tried.Add(wet);
            work.Scout = work.Chosen;
            work.ScoutOffset = work.ProbeOffset;
            work.Chosen = new SiteCandidate { Point = wet, Surface = true,
                Name = SiteBiomeName(work.Spec.Biome) + (work.Spec.Ore >= 0 ? "矿点" : SiteLiquidName(work.Spec.Liquid)),
                Memory = work.Scout.Memory, Footing = work.Scout.Footing };
            work.Arrival = null;
            work.ProbeOffset = 0;
            work.ProbeWater = null;
            work.Awaiting = null;
            SetTaskTravel(actor, null);
            return TaskOutcome("running", "已核实资源，正在寻找实际可站立的位置。");

            bool ReadProbeCell(Point point)
            {
                bool available = ActualSiteResource(point, work.Spec, surface, out var unknown);
                if (unknown is Point missing)
                {
                    if (work.ProbeGaps == null) work.ProbeGaps = new Dictionary<Point, Queue<Point>>();
                    var section = new Point(Netplay.GetSectionX(missing.X) * Main.sectionWidth,
                        Netplay.GetSectionY(missing.Y) * Main.sectionHeight);
                    if (!work.ProbeGaps.TryGetValue(section, out var pending))
                    {
                        work.ProbeGaps.Add(section, pending = new Queue<Point>());
                        RegisterSharedTerrainDependency(actor, missing);
                    }
                    pending.Enqueue(point);
                }
                if (!available || work.Tried.Contains(point) || SitePoolRejected(work, point)) return false;
                work.ProbeWater = point;
                return true;
            }
        }

        private CompanionTaskOutcome SettleSiteSurvey(TaskExecution execution, SiteWork work, Point footing)
        {
            Point source = work.Chosen.Point;
            if (work.Spec.NeedsResource && !ActualSiteResource(source, work.Spec, false))
                return RejectSiteCandidate(execution.Actor, work, "到场时资源已变化，正在核对其他候选。");
            uint now = Main.GameUpdateCount;
            const string saving = "已到场核实，正在等世界文档接收地点。";
            if (work.SurveySaveStarted.HasValue && now < work.NextSurveySave)
                return TaskOutcome("waiting", saving);
            int ore = work.Spec.Ore >= 0 ? SiteOreAt(source) : -1;
            var record = SharedWorldMemory?.SaveSurveyPlace(ore >= 0 ? "ore" : work.Spec.Liquid == 3 ? "shimmer" : "place", source, footing);
            if (record?.State == "waiting" && record.Value == null)
            {
                // No write has been admitted. Keep this on-site witness in
                // the active native task for a short, cancellable retry.
                work.SurveySaveStarted = work.SurveySaveStarted ?? now;
                if (now - work.SurveySaveStarted.Value < 180)
                {
                    work.NextSurveySave = now + 15;
                    return TaskOutcome("waiting", saving);
                }
            }
            execution.Job.SurveyOre = ore;
            execution.Job.SurveyPoint = source;
            execution.Job.SurveyPlace = record?.Value;
            execution.Job.SurveyObservedAt = now;
            var oreItem = ore >= 0 ? ContentSamples.ItemsByType.Values.FirstOrDefault(item => item.createTile == ore) : null;
            string resource = oreItem == null ? work.Chosen.Name : Lang.GetItemNameValue(oreItem.type);
            string detail = "已到场核实" + resource + "在图格（" + source.X + "，" + source.Y + "）。";
            if (record != null) detail += record.State == "succeeded" ? "已记入此世界。" : record.Value != null ?
                "已交给世界记录保存。" : "这次还没有保存地点记录。";
            return TaskOutcome("succeeded", detail, 1, record?.Value);
        }

        private CompanionTaskOutcome RejectSiteCandidate(Actor actor, SiteWork work, string reason, Rectangle? dependency = null,
            Point? castPool = null, bool castDependent = false, (Rectangle Bounds, int Revision)[] castReads = null)
        {
            if (work.RetryingUnconfirmed.HasValue && work.RetryingUnconfirmed.Value.Pool == (work.Pond?.SurfaceBounds.Location ?? work.Chosen?.Point))
                ClearSiteFishingRetry(work);
            if (dependency.HasValue && work.Chosen != null)
            {
                work.RecheckCandidates[(work.Chosen.Point, work.Chosen.Clue)] =
                    (work.Chosen, dependency.Value, SharedWorldMemory?.SiteTerrainStamp ?? 0, castPool, castDependent, castReads);
            }
            if (work.Finish == "survey" && work.Spec.Liquid == 3 && work.Chosen?.Memory != null &&
                SharedWorldMemory?.TryGetPlace(work.Chosen.Memory, out var recorded) == true && !recorded.Invalid)
                SharedWorldMemory.RecheckShimmer(recorded, actor.Body.Center, out _, out _);
            if (work.FixedOption)
            {
                int retry = reason.IndexOf("，正在", StringComparison.Ordinal);
                string detail = retry < 0 ? reason : reason.Substring(0, retry) + "。";
                if (!work.ContinuousStarted) return TaskOutcome(work.Caught > 0 ? "partial" : "failed", detail, work.Caught);
                if (work.Fish != null && ReferenceEquals(actor.Fishing, work.Fish.Activity))
                    EndFishingActivity(actor, movingFishingTask: true);
                work.Fish = null;
                work.Pond = null;
                work.PondMeasured = work.BiomeRejected = false;
                work.Arrival = null;
                work.LastFailure = detail;
                SetTaskTravel(actor, null);
                return TaskOutcome("waiting", detail, work.Caught);
            }
            if (work.Fish != null && ReferenceEquals(actor.Fishing, work.Fish.Activity))
                EndFishingActivity(actor, movingFishingTask: true);
            work.Fish = null;
            work.Pond = null;
            work.EarlierFishingBank = null;
            work.ReturningToFishingBank = false;
            work.BankFootings = null;
            work.PondMeasured = work.BiomeRejected = false;
            work.Chosen = work.Scout;
            work.Scout = null;
            work.Arrival = null;
            work.ProbeOffset = work.Chosen != null ? work.ScoutOffset : 0;
            if (work.Chosen == null) work.ProbeGaps = null;
            work.SurveySaveStarted = null;
            work.NextSurveySave = 0;
            work.ProbeWater = null;
            work.Awaiting = null;
            work.LastFailure = reason;
            if (work.SurveyJob != null && (work.SurveyChanges ?? (work.SurveyChanges = new HashSet<string>())).Add(reason))
                PublishTaskChatProgress(work.SurveyJob, reason);
            SetTaskTravel(actor, null);
            return TaskOutcome("running", reason, work.Caught);
        }

        private bool ReopenChangedSiteCandidates(SiteWork work)
        {
            var memory = SharedWorldMemory;
            if (memory == null || work.RecheckCandidates.Count == 0 || work.RecheckRevision == memory.SiteTerrainStamp) return false;
            bool changed = false;
            foreach (var entry in work.RecheckCandidates.ToArray())
            {
                if (!memory.SiteTerrainChanged(entry.Value.Terrain, entry.Value.Revision) &&
                    entry.Value.CastReads?.Any(read => memory.SiteTerrainChanged(read.Bounds, read.Revision)) != true) continue;
                ReopenSiteCandidate(work, entry.Value.Site);
                changed = true;
            }
            work.RecheckRevision = memory.SiteTerrainStamp;
            return changed;
        }

        private static void ReopenSiteCandidate(SiteWork work, SiteCandidate candidate)
        {
            var key = (candidate.Point, candidate.Clue);
            work.RecheckCandidates.Remove(key);
            work.CandidateVersions.Remove(key);
            work.Tried.Remove(candidate.Point);
            if (candidate != work.Chosen)
            {
                work.Observed.Remove(candidate);
                candidate.ProvenCastDistance = null;
                candidate.MeasuredFishingLower = null;
                candidate.LowerTerrain = null;
                candidate.ComparedReferenceBank = false;
                candidate.BankTerrain = null;
                candidate.Banks = null;
                work.Add(candidate);
            }
        }

        private void RefreshSiteCastAdmission(Actor actor, FishingActivity activity)
        {
            if (!activity.RankedAdmissionRequired || activity.RankedAdmissionReceived ||
                !(CurrentFishingExecution(actor)?.State is SiteWork work) ||
                !ReferenceEquals(work.Fish?.Activity, activity)) return;
            RecheckUnissuedFishingComparison(actor, activity);
            // The body/cast hook can observe a trade before the parent
            // survey next receives a turn. Hold native launch in that gap.
            if (FishingBankCapabilityChanged(actor, work, out _)) activity.CompareSiteCast = true;
            // A valid arc proves only this stance. One newly relevant rival
            // reopens the parent decision without retiring that current arc.
            if (ReopenChangedSiteCandidates(work) | ReopenChangedSiteStands(actor, work) | RefreshFishingBankTerrain(actor, work))
                activity.CompareSiteCast = true;
        }

        private static SiteContinuation CaptureSiteContinuation(Actor actor, SiteWork work) => new SiteContinuation
        {
            Candidate = work.Chosen, Scout = work.Scout, Arrival = work.Arrival, Pond = work.Pond,
            PondMeasured = work.PondMeasured, BiomeRejected = work.BiomeRejected,
            ProbeOffset = work.ProbeOffset, ProbeWater = work.ProbeWater, ProbeGaps = work.ProbeGaps,
            ScoutOffset = work.ScoutOffset, Travel = actor.TaskTravel,
            FishingRetry = work.RetryingUnconfirmed, RetryFootings = work.RetryFootings,
            EarlierFishingBank = work.EarlierFishingBank, ReturningToFishingBank = work.ReturningToFishingBank,
            BankFootings = work.BankFootings
        };

        private void RestoreSiteContinuation(Actor actor, SiteWork work, SiteContinuation saved)
        {
            bool standsChanged = saved.ParkedStandTerrain.HasValue &&
                SharedWorldMemory?.SiteTerrainChanged(saved.ParkedStandTerrain.Value, saved.ParkedStandRevision) == true;
            var retry = saved.FishingRetry;
            if (retry.HasValue && work.UnconfirmedCasts.ContainsKey(retry.Value)) work.RetryingUnconfirmed = retry;
            work.RetryFootings = work.RetryingUnconfirmed == saved.FishingRetry && !standsChanged ? saved.RetryFootings : null;
            work.Scout = saved.Scout;
            work.Arrival = standsChanged ? NewArrivalForCapability(saved.Arrival) : saved.Arrival;
            work.Pond = saved.Pond;
            work.PondMeasured = saved.PondMeasured;
            work.BiomeRejected = saved.BiomeRejected;
            work.ProbeOffset = saved.ProbeOffset;
            work.ProbeWater = saved.ProbeWater;
            work.ProbeGaps = saved.ProbeGaps;
            work.ScoutOffset = saved.ScoutOffset;
            work.EarlierFishingBank = standsChanged ? null : saved.EarlierFishingBank;
            work.ReturningToFishingBank = !standsChanged && saved.ReturningToFishingBank;
            work.BankFootings = standsChanged ? null : saved.BankFootings;
            if (saved.Travel != null && !standsChanged &&
                (!saved.FishingRetry.HasValue || work.RetryingUnconfirmed == saved.FishingRetry))
            {
                saved.Travel.Arrived = saved.Travel.Temporary = false;
                SetTaskTravel(actor, saved.Travel);
            }
        }

        private void ClearCurrentSite(Actor actor, SiteWork work)
        {
            MoveSiteFishingBank(actor, work, work.Caught, null);
            ClearSiteFishingRetry(work);
            work.Chosen = work.Scout = null;
            work.Pond = null;
            work.EarlierFishingBank = null;
            work.ReturningToFishingBank = false;
            work.BankFootings = null;
            work.PondMeasured = work.BiomeRejected = false;
            work.ProbeOffset = 0;
            work.ProbeWater = null;
            work.ProbeGaps = null;
        }

        private CompanionTaskOutcome SiteTravelProgress(Actor actor, SiteWork work, string travelling)
        {
            var progress = TaskTravelProgress(actor, travelling, work.Caught);
            var retry = work.RetryingUnconfirmed;
            if (!work.FixedOption && retry.HasValue && actor.TaskTravel.Feet.ToTileCoordinates() == retry.Value.Stand &&
                retry.Value.Pool == (work.Pond?.SurfaceBounds.Location ?? work.Chosen?.Point) &&
                progress.State == "blocked" && progress.Reason == "site_coverage_incomplete" &&
                actor.Behavior.Navigator.AwaitingRouteCell is Point missing)
            {
                // TaskTravelProgress exhausted this exact travel's section.
                // Park the reservation, not a cast failure; do not start a
                // second budget under the parent or wake on an unrelated read.
                ParkSiteForTerrain(actor, work, missing, routeBudgetSpent: true);
                return TaskOutcome("running", "此钓位的原版浮漂尚未确认，正在核对其他钓位。", work.Caught, reason: "cast_reposition");
            }
            return progress;
        }

        private static bool DeferredSiteTerrainReceived(SiteContinuation saved)
        {
            if (WorldTileKnowledge.CellKnown(saved.Missing.X, saved.Missing.Y)) return true;
            if (saved.RouteBudgetSpent) return false;
            if (saved.ProbeGaps?.Keys.Any(key => WorldTileKnowledge.CellKnown(key.X, key.Y)) == true) return true;
            var footings = saved.RetryFootings ?? saved.Arrival;
            return footings?.Deferred.Keys.Any(key => WorldTileKnowledge.CellKnown(key.X * Main.sectionWidth, key.Y * Main.sectionHeight)) == true;
        }

        private bool DeferredSiteTerrainExhausted(Actor actor, SiteContinuation saved) =>
            saved.RouteBudgetSpent || TerrainDependencyExhausted(actor, saved.Missing);

        private void ParkSiteForTerrain(Actor actor, SiteWork work, Point missing, bool routeBudgetSpent = false)
        {
            var saved = CaptureSiteContinuation(actor, work);
            saved.Missing = missing;
            saved.RouteBudgetSpent = routeBudgetSpent;
            work.Deferred.Add(saved);
            work.Awaiting = missing;
            ClearCurrentSite(actor, work);
        }

        private CompanionTaskOutcome DeferSiteCandidate(Actor actor, SiteWork work, Point missing)
        {
            work.Awaiting = missing;
            RegisterSharedTerrainDependency(actor, missing);
            if (!work.FixedOption) ParkSiteForTerrain(actor, work, missing);
            return TerrainDependencyExhausted(actor, missing) ?
                TaskOutcome("blocked", "这处原版地形经重试仍未收到。", work.Caught, reason: "site_coverage_incomplete") :
                TaskOutcome("waiting", "正在等待这处的原版地形。", work.Caught, reason: "waiting_for_world");
        }

        private void RejectPool(SiteWork work, Rectangle? dependency = null, bool castDependent = false)
        {
            var surface = work.Pond.SurfaceBounds;
            work.RejectedPonds.Add((surface, dependency ?? work.Pond.ProofBounds, SharedWorldMemory?.SiteTerrainStamp ?? 0, castDependent));
        }

        private static bool SharesDeferredNativeRow(SiteWork work, SiteCandidate site)
        {
            // The saved continuation already owns that measured row and
            // its untried footings. Duplicate index samples must not steal
            // the turn from a distinct known pool while this row waits.
            return !site.Clue && (!ReservedUnconfirmedSite(work, site) &&
                (work.Deferred.Any(saved => saved.PondMeasured && saved.Pond?.Contains(site.Point.X, site.Point.Y) == true) ||
                 work.Resumable.Values.Any(saved => saved.ParkedStandTerrain.HasValue && !ReferenceEquals(saved.Candidate, site) &&
                    saved.PondMeasured && saved.Pond?.Contains(site.Point.X, site.Point.Y) == true)) ||
                work.UnconfirmedRows.Any(row => row.Value.Exhausted && row.Value.Pond.Contains(site.Point.X, site.Point.Y) &&
                    (work.RetryingUnconfirmed?.Pool != row.Key || !ReferenceEquals(row.Value.Site, site))));
        }

        private static bool ReservedUnconfirmedSite(SiteWork work, SiteCandidate site) =>
            work.RetryingUnconfirmed.HasValue && work.UnconfirmedRows.TryGetValue(work.RetryingUnconfirmed.Value.Pool, out var row) &&
                ReferenceEquals(row.Site, site) ||
            work.Resumable.TryGetValue(site, out var saved) && saved.FishingRetry.HasValue &&
                work.UnconfirmedCasts.ContainsKey(saved.FishingRetry.Value);

        private bool SitePoolRejected(SiteWork work, Point sample)
        {
            for (int i = work.RejectedPonds.Count - 1; i >= 0; i--)
            {
                var rejected = work.RejectedPonds[i];
                if (!rejected.Surface.Contains(sample)) continue;
                if (SharedWorldMemory?.SiteTerrainChanged(rejected.Terrain, rejected.Revision) != true) return true;
                // An actual edit in the measured pool reopens its evidence.
                // An index publish elsewhere cannot send the body back here.
                work.RejectedPonds.RemoveAt(i);
            }
            return false;
        }

        private CompanionTaskOutcome ReadSiteFishing(TaskExecution execution, SiteWork work)
        {
            var actor = execution.Actor;
            var activity = work.Fish.Activity;
            int caught = work.Caught + work.Fish.Caught;
            int total = FishingDisplayCount(execution, caught);
            if (!ReferenceEquals(actor.Fishing, activity)) return TaskOutcome("cancelled", "原钓鱼活动已结束。", caught);
            RefreshSiteCastAdmission(actor, activity);
            var activeRetry = work.ActiveUnconfirmedRetry.HasValue &&
                ReferenceEquals(work.ActiveUnconfirmedRetry.Value.Activity, activity) ?
                work.ActiveUnconfirmedRetry.Value.Key : ((Point Pool, Point Stand)?)null;
            if (activeRetry.HasValue)
            {
                var line = actor.FishingLine;
                // This is observed at the original hand receipt or its
                // settlement, never merely when booking the journey.
                if (activity.RetryUnconfirmedAt != 0 || activity.CastConfirmed ||
                    line.Issued == FishingHand.Cast && ReferenceEquals(line.CastActivity, activity))
                    work.RetriedUnconfirmed.Add(activeRetry.Value);
            }
            int quantity = execution.Number("quantity");
            if (quantity > 0 && caught >= quantity)
            {
                actor.TaskLastFeet = activity.FeetGoal;
                EndFishingActivity(actor);
                return TaskOutcome("succeeded", "已在实际合格的水面钓到 " + total + " 件渔获。", caught,
                    work.Fish.Type > 0 ? work.Fish.Type.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
            }
            if (work.Fish.FinishOnOverflow && work.Fish.Overflow != null)
            {
                EndFishingActivity(actor);
                return TaskOutcome("succeeded", "队友背包已无法接收渔获，已按委托收竿，实际渔获 " + total + " 件。", caught);
            }
            if (!SiteFishingReady(actor, work.Spec.Liquid, out var reason, out bool noBait))
            {
                if (noBait && work.Fish.FinishOnBait) EndFishingActivity(actor);
                return SiteFishingBlocked(execution, reason, noBait, caught);
            }
            execution.FishingBaitNotice = false;
            if (activity.CompareSiteCast && activity.Cast?.Found == true && !activity.CastConfirmed)
            {
                if (!TaskSearchTurn(actor)) return TaskOutcome("running", "正在核对可用入水点与地点范围。", caught, reason: "search_budget");
                long upper = SiteDistance(work.Spec.Center, activity.Cast.WetCell);
                var row = work.Spec.ClipWetRow(work.Pond.SurfaceBounds);
                int accessBudget = CompanionFishingWater.ScanBudget;
                if (!ReadFishingSurfaceAccess(actor, work, row, ref accessBudget))
                    return TaskOutcome("running", "正在核对已变化的可用入水列。", caught, reason: "search_budget");
                var chosen = work.Chosen;
                var banks = chosen.Banks ?? (chosen.Banks = new FishingBankKnowledge());
                if (chosen.ComparedReferenceBank && chosen.ProvenCastDistance.HasValue && chosen.ProvenCastDistance.Value < upper)
                {
                    // The stored winner could not reproduce its prior arc.
                    // Only that result expires. Other stances and the
                    // cursor remain valid under the same terrain and gear.
                    if (banks.Winner is Vector2 prior) banks.Confirmed.Remove(prior);
                    banks.Winner = null;
                    chosen.ComparedReferenceBank = false;
                    work.ReturningToFishingBank = false;
                }
                banks.Confirmed[activity.FeetGoal] = upper;
                if (!chosen.ComparedReferenceBank && row.Width > 1 &&
                    upper > FishingBankLowerBound(work, row, row.Left, row.Right - 1))
                {
                    var best = banks.Confirmed.OrderBy(pair => pair.Value).First();
                    work.EarlierFishingBank = (best.Key, best.Value);
                    var footings = work.BankFootings = banks.Footings ?? (banks.Footings = NewFishingBankFootings(work));
                    footings.Offered.Add(activity.FeetGoal);
                    foreach (var deferred in banks.Pruned.Where(pair => pair.Value < best.Value).ToArray())
                    {
                        banks.Pruned.Remove(deferred.Key);
                        ReopenSiteFooting(footings, deferred.Key.ToTileCoordinates());
                    }
                    RememberFishingBankTerrain(actor, work, activity);
                    if (FindTaskFooting(actor, footings, out var betterFeet, out bool exhausted,
                        point => !SiteCastUnavailable(work, point, reserveStand: false) && CanImproveFishingBank(actor.Body, work, point)))
                    {
                        if (activeRetry.HasValue) ClearSiteFishingRetry(work);
                        MoveSiteFishingBank(actor, work, caught, footings);
                        SetTaskTravel(actor, new TaskTravel { Feet = betterFeet, Name = chosen.Name });
                        return TaskOutcome("running", "正在核对同一水面仍可能更近的站位。", caught, reason: "search_budget");
                    }
                    if (!exhausted) return TaskFootingWait(footings, caught);
                    if (footings.UnprovenRoute)
                        return TaskOutcome("blocked", "可能更近的站位仍缺通路证据。", caught, reason: "site_coverage_incomplete");
                    if (best.Value < upper) return ReturnToEarlierFishingBank(actor, work, caught);
                }
                chosen.ComparedReferenceBank = true;
                chosen.ProvenCastDistance = upper;
                banks.Winner = activity.FeetGoal;
                RememberFishingBankTerrain(actor, work, activity);
                work.EarlierFishingBank = null;
                work.BankFootings = null;
                if (SharedWorldMemory?.HasSiteSearchWork(work.Index) == true &&
                    SharedWorldMemory.UnreadSitePagesMayBeCloser(work.Index, work.Spec.Center, work.Spec.Radius, upper))
                {
                    foreach (var candidate in ReadSiteCandidates(actor, work.Spec, work.Index, local: false)) work.Add(candidate);
                    return TaskOutcome("running", "正在比较更近的候选水面。", caught, reason: "search_budget");
                }
                foreach (var waiting in work.Deferred)
                {
                    if (SiteSearchRank(work.Spec, waiting.Candidate) >= upper) continue;
                    if (!waiting.RouteBudgetSpent) RegisterSharedTerrainDependency(actor, waiting.Missing);
                    if (WorldTileKnowledge.CellKnown(waiting.Missing.X, waiting.Missing.Y))
                    {
                        // Let the normal deferred selector restore this
                        // pool's cursor while keeping this valid arc as an upper bound.
                        work.CandidateVersions.Remove((waiting.Candidate.Point, waiting.Candidate.Clue));
                        work.Add(waiting.Candidate);
                        work.Resumable[waiting.Candidate] = waiting;
                        work.Deferred.Remove(waiting);
                        break;
                    }
                    return DeferredSiteTerrainExhausted(actor, waiting) ?
                        TaskOutcome("blocked", "可能更近的水面仍缺原版地形。", caught, reason: "site_coverage_incomplete") :
                        TaskOutcome("waiting", "正在等待可能更近的水面地形。", caught, reason: "waiting_for_world");
                }
                if (work.Observed.Any(candidate => SiteSearchRank(work.Spec, candidate) < upper &&
                    !work.Pond.Contains(candidate.Point.X, candidate.Point.Y) &&
                    !work.CandidateVersions.ContainsKey((candidate.Point, false)) &&
                    !work.RecheckCandidates.ContainsKey((candidate.Point, false)) && !SitePoolRejected(work, candidate.Point)))
                {
                    // This shore has an executable arc, independently of the
                    // seed used to find it. Keep it as an upper bound while a
                    // different, potentially closer candidate is checked.
                    var choice = work.Chosen;
                    choice.ProvenCastDistance = upper;
                    choice.Footing = activity.FeetGoal.ToTileCoordinates();
                    work.Caught = caught;
                    YieldRankedSite(actor, work);
                    return TaskOutcome("running", "这处可以下竿，正在核对另一个可能更近的水面。", caught, reason: "search_budget");
                }
                // A native birth failure is still an unresolved contender.
                // A proven lower bound may exclude it, but not its silence.
                if (work.UnconfirmedCasts.Any(missing => activeRetry?.Equals(missing.Key) != true && missing.Value.Lower < upper))
                    return RetryUnconfirmedSiteCast(actor, work, caught, rankBelow: upper, exceptStand: activeRetry);
                activity.CompareSiteCast = false;
            }
            if (activity.RetryUnconfirmedAt != 0 && TryFishingRod(actor, work.Spec.Liquid, out var attemptedRod))
            {
                var feet = activity.FeetGoal;
                var pool = work.Pond?.SurfaceBounds.Location ?? work.Chosen.Point;
                var stand = activeRetry?.Stand ?? feet.ToTileCoordinates();
                var bounds = activity.CastSearchBounds ?? SiteStandSearchBounds(actor.Body, work.Arrival);
                work.UnconfirmedCasts[(pool, stand)] = (SiteCastReads(activity, bounds),
                    new FishingCastCapability(actor.Body, attemptedRod), work.Chosen.MeasuredFishingLower ?? 0, activity.RetryUnconfirmedAt);
                if (work.RetryingUnconfirmed?.Equals((pool, stand)) == true) ClearSiteFishingRetry(work);
                work.ReadCastRevision = -1;
                work.Chosen.Banks?.Confirmed.Remove(feet);
                work.Chosen.ComparedReferenceBank = false;
                work.Chosen.ProvenCastDistance = null;
                work.EarlierFishingBank = null;
                work.ReturningToFishingBank = false;
                work.Arrival = work.BankFootings ?? work.Arrival;
                work.Arrival.Offered.Add(feet);
                if (!work.FixedOption && work.Pond != null)
                {
                    bool exhausted = work.UnconfirmedRows.TryGetValue(pool, out var row) &&
                        ReferenceEquals(row.Site, work.Chosen) && row.Exhausted;
                    work.UnconfirmedRows[pool] = (work.Chosen, work.Pond, exhausted);
                    // An unresolved rival is not necessarily actionable. Only
                    // an actual reservation can interrupt this pool's bank work.
                    var retry = ScheduleUnconfirmedSiteCast(actor, work, caught, out _, exceptPool: pool);
                    if (retry != null) return retry;
                }
                MoveSiteFishingBank(actor, work, caught, work.Arrival);
                return TaskOutcome("running", "此钓位的原版浮漂尚未确认，正在核对其他钓位。", caught, reason: "cast_reposition");
            }
            if (activity.CastConfirmed && work.Pond != null)
            {
                var key = activeRetry ?? (work.Pond.SurfaceBounds.Location, activity.FeetGoal.ToTileCoordinates());
                ForgetUnconfirmedCast(work, key);
            }
            if (!work.ContinuousStarted && activity.CastConfirmed && work.Fish.Quantity == 0 && !work.Fish.FinishIfBlocked)
            {
                actor.TaskLastFeet = activity.FeetGoal;
                // Admission can finish at the first wet float. Keep its
                // site search and permission available for native recovery.
                work.ContinuousStarted = true;
                actor.ContinuousSiteFishing = execution;
                execution.Job.KeepControl = true;
                return TaskOutcome("succeeded", "原版浮漂已进入核实后的水域，队友会继续钓鱼。", caught);
            }
            if (TaskFishCapacityBlocked(actor, work.Fish))
                return TaskOutcome("waiting", "已钓到渔获，队友主背包暂时放不下。清出空间后继续。", caught);
            if (activity.SiteWaterExhausted || activity.SiteBiomeMismatch)
            {
                if (!ActualSiteResource(work.Chosen.Point, work.Spec, true, out var missing))
                {
                    if (missing is Point cell)
                    {
                        RegisterSharedTerrainDependency(actor, cell);
                        if (!work.FixedOption && work.CandidateCount > 0)
                        {
                            work.Caught = caught;
                            EndFishingActivity(actor, movingFishingTask: true);
                            work.Fish = null;
                            return DeferSiteCandidate(actor, work, cell);
                        }
                        return TaskOutcome("waiting", "正在等待这处的原版地形。", caught, reason: "waiting_for_world");
                    }
                    work.Caught = caught;
                    var resource = work.Chosen.Point;
                    return RejectSiteCandidate(actor, work, "先前的水域已变化，正在核对其他候选。",
                        new Rectangle(resource.X, resource.Y - 1, 1, 2));
                }
                work.Caught = caught;
                if (activity.SiteWaterExhausted && TryFishingRod(actor, work.Spec.Liquid, out var rod))
                {
                    var stand = activity.FeetGoal.ToTileCoordinates();
                    var area = activity.CastSearchBounds ?? new Rectangle(stand.X - 20, stand.Y - 20, 41, 41);
                    var body = actor.Body;
                    var pool = work.Pond?.SurfaceBounds.Location ?? work.Chosen.Point;
                    // This proof belongs to the actual stance and rod.
                    // Returning to the same bank cannot create a fresh cast.
                    bool firstCastRejection = !work.RejectedCasts.Keys.Any(key => key.Pool == pool);
                    work.RejectedCasts[(pool, stand)] =
                        (SiteCastReads(activity, area), new FishingCastCapability(body, rod));
                    work.ReadCastRevision = -1;
                    if (activeRetry.HasValue)
                    {
                        // The exact selected stand has lost its legal cast
                        // under observed conditions, not just its receipt.
                        ForgetUnconfirmedCast(work, activeRetry.Value);
                    }
                    if (firstCastRejection)
                    {
                        // A nearby step back changes the whole launch arc
                        // and can preserve the handoff on this same bank.
                        // After this short set, continue the wider survey.
                        int away = stand.X <= work.Chosen.Point.X ? -1 : 1;
                        if (work.Arrival.Reopened == null) work.Arrival.Reopened = new Queue<Point>();
                        work.Arrival.Reopened.Enqueue(new Point(stand.X + 2 * away, stand.Y));
                        work.Arrival.Reopened.Enqueue(new Point(stand.X + 4 * away, stand.Y));
                        work.Arrival.Reopened.Enqueue(new Point(stand.X - 2 * away, stand.Y));
                    }
                }
                if (activity.SiteBiomeMismatch)
                    RejectSiteBiome(actor, work.Arrival, activity.FeetGoal);
                work.Arrival.Offered.Add(activity.FeetGoal);
                EndFishingActivity(actor, movingFishingTask: true);
                work.Fish = null;
                return TaskOutcome("running", "该站位没有得到符合原版条件的浮漂，正在尝试同一池的其他站位。", caught, reason: "cast_reposition");
            }
            if (work.Fish.Quantity > 0 && work.Fish.ActiveFishingExpired())
                return TaskOutcome(caught > 0 ? "partial" : "failed", "在实际钓鱼时间内未取得足够渔获。", caught);
            if (activity.AwaitingTile.HasValue || activity.WaterTerrainPending)
            {
                if (!work.FixedOption && work.CandidateCount > 0 &&
                    (activity.AwaitingTile ?? activity.SurveyDependency) is Point unavailable)
                {
                    work.Caught = caught;
                    EndFishingActivity(actor, movingFishingTask: true);
                    work.Fish = null;
                    return DeferSiteCandidate(actor, work, unavailable);
                }
                if ((activity.AwaitingTile ?? activity.SurveyDependency) is Point pending && FishingTerrainExhausted(actor, pending, activity))
                    return TaskOutcome("blocked", "抛竿所需的原版地形经重试仍未收到。", caught, reason: "site_coverage_incomplete");
                return TaskOutcome("waiting", activity.Status ?? "正在等待原版水域地形。", caught, reason: "waiting_for_world");
            }
            return TaskOutcome("running", activity.Status ?? "正在用原版方式抛竿。", caught);
        }

        private CompanionTaskOutcome ReturnToEarlierFishingBank(Actor actor, SiteWork work, int caught)
        {
            var earlier = work.EarlierFishingBank.Value;
            ClearSiteFishingRetry(work);
            work.EarlierFishingBank = null;
            work.ReturningToFishingBank = true;
            work.Chosen.ComparedReferenceBank = true;
            work.Chosen.ProvenCastDistance = earlier.Distance;
            if (work.Chosen.Banks != null) work.Chosen.Banks.Winner = earlier.Feet;
            var stand = earlier.Feet.ToTileCoordinates();
            MoveSiteFishingBank(actor, work, caught, new ArrivalSearch
            {
                X = stand.X, Y = work.Chosen.Point.Y, Name = work.Chosen.Name,
                HorizontalRadius = 20, VerticalRadius = 12, PreferredFooting = stand,
                ResourceBounds = work.Spec.ClipWetRow(work.Pond.SurfaceBounds), SiteWater = work.Chosen.Point
            });
            SetTaskTravel(actor, new TaskTravel { Feet = earlier.Feet, Name = work.Chosen.Name });
            return TaskOutcome("running", "正在返回已核实的原版抛竿站位。", caught, reason: "search_budget");
        }

        private void MoveSiteFishingBank(Actor actor, SiteWork work, int caught, ArrivalSearch arrival)
        {
            if (work.Fish != null && ReferenceEquals(actor.Fishing, work.Fish.Activity))
                EndFishingActivity(actor, movingFishingTask: true);
            work.Caught = caught;
            work.Fish = null;
            work.ActiveUnconfirmedRetry = null;
            work.Arrival = arrival;
            SetTaskTravel(actor, null);
        }

        private void YieldRankedSite(Actor actor, SiteWork work)
        {
            work.CandidateVersions.Remove((work.Chosen.Point, work.Chosen.Clue));
            work.Add(work.Chosen);
            MoveSiteFishingBank(actor, work, work.Caught, null);
            work.Chosen = null;
            work.Pond = null;
            work.PondMeasured = false;
            work.EarlierFishingBank = null;
            work.ReturningToFishingBank = false;
            work.BankFootings = null;
        }

        private static ArrivalSearch NewUnconfirmedFishingFooting(Actor actor, SiteWork work)
        {
            var stand = work.RetryingUnconfirmed.Value.Stand;
            var ordinary = work.Arrival;
            return new ArrivalSearch
            {
                X = stand.X, Y = stand.Y, Name = ordinary.Name, ResourceBounds = ordinary.ResourceBounds, SiteWater = ordinary.SiteWater,
                OnlyFooting = new Point(stand.X, stand.Y - (actor.Body.gravDir < 0 ? 1 : 0)),
                RejectedBiomeOrigins = ordinary.RejectedBiomeOrigins
            };
        }

        private static bool SiteCastUnavailable(SiteWork work, Vector2 feet, bool reserveStand = true)
        {
            var key = (work.Pond?.SurfaceBounds.Location ?? work.Chosen.Point, feet.ToTileCoordinates());
            if (work.RejectedCasts.ContainsKey(key)) return true;
            if (reserveStand && work.RetryingUnconfirmed.HasValue && work.RetryingUnconfirmed.Value.Pool == key.Item1)
                return !work.RetryingUnconfirmed.Value.Equals(key);
            return work.UnconfirmedCasts.ContainsKey(key);
        }

        private static void ClearSiteFishingRetry(SiteWork work)
        {
            work.RetryingUnconfirmed = null;
            work.RetryFootings = null;
        }

        private static void ForgetUnconfirmedCast(SiteWork work, (Point Pool, Point Stand) key)
        {
            if (work.UnconfirmedCasts.Remove(key) && !work.UnconfirmedCasts.Keys.Any(other => other.Pool == key.Pool))
                work.UnconfirmedRows.Remove(key.Pool);
            if (work.RetryingUnconfirmed?.Equals(key) == true) ClearSiteFishingRetry(work);
        }

        private void RejectSiteBiome(Actor actor, ArrivalSearch arrival, Vector2 feet)
        {
            if (arrival.RejectedBiomeOrigins == null) arrival.RejectedBiomeOrigins = new HashSet<Point>();
            if (arrival.RejectedBiomeStands == null) arrival.RejectedBiomeStands = new HashSet<Point>();
            if (arrival.RejectedBiomeStands.Count == 0) arrival.BiomeRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
            arrival.RejectedBiomeOrigins.Add(actor.Environment.Center);
            arrival.RejectedBiomeStands.Add(feet.ToTileCoordinates());
        }

        private static void ReopenSiteFooting(ArrivalSearch arrival, Point stand)
        {
            arrival.Offered.RemoveWhere(feet => feet.ToTileCoordinates() == stand);
            if (arrival.Reopened == null) arrival.Reopened = new Queue<Point>();
            arrival.Reopened.Enqueue(stand);
        }

        private bool ReopenChangedSiteStands(Actor actor, SiteWork work)
        {
            if (work.RejectedCasts.Count == 0 && work.UnconfirmedCasts.Count == 0) return false;
            FishingCastCapability current;
            if (work.CompareFishingBanks && !CanReadBankCapability(actor, work.Fish?.Activity))
            {
                // Bank travel returns loans normally. That transient naked
                // pose is not the setup used to evaluate either bank.
                if (!(work.RankCapability is FishingCastCapability prior)) return false;
                current = prior;
            }
            else
            {
                if (!TryFishingRod(actor, work.Spec.Liquid, out var rod)) return false;
                current = new FishingCastCapability(actor.Body, rod);
            }
            int revision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
            if (work.ReadCastRevision == revision && work.ReadCastCapability?.Equals(current) == true) return false;
            work.ReadCastRevision = revision;
            work.ReadCastCapability = current;
            var currentPool = work.Pond?.SurfaceBounds.Location ?? work.Chosen?.Point;
            bool changed = false;
            foreach (var entry in work.RejectedCasts.ToArray())
            {
                var failure = entry.Value;
                if (failure.Capability.Equals(current) &&
                    !failure.Reads.Any(read => SharedWorldMemory?.SiteTerrainChanged(read.Bounds, read.Revision) == true)) continue;
                work.RejectedCasts.Remove(entry.Key);
                if (entry.Key.Pool == currentPool && work.Arrival != null)
                {
                    ReopenSiteFooting(work.Arrival, entry.Key.Stand);
                    if (work.CompareFishingBanks)
                    {
                        work.Chosen.ComparedReferenceBank = false;
                        work.Chosen.ProvenCastDistance = null;
                        changed = true;
                    }
                }
                foreach (var candidate in work.RecheckCandidates.Values.Where(row => row.CastPool == entry.Key.Pool).ToArray())
                {
                    ReopenSiteCandidate(work, candidate.Site);
                    changed = true;
                }
            }
            foreach (var entry in work.UnconfirmedCasts.ToArray())
            {
                var proof = entry.Value;
                if (proof.Capability.Equals(current) &&
                    !proof.Reads.Any(read => SharedWorldMemory?.SiteTerrainChanged(read.Bounds, read.Revision) == true)) continue;
                work.UnconfirmedCasts.Remove(entry.Key);
                work.RetriedUnconfirmed.Remove(entry.Key);
                work.UnprovedRetryRoutes.Remove(entry.Key);
                if (work.RetryingUnconfirmed?.Equals(entry.Key) == true)
                {
                    ClearSiteFishingRetry(work);
                    if (work.Fish == null && entry.Key.Pool == currentPool) SetTaskTravel(actor, null);
                }
                if (entry.Key.Pool == currentPool && work.Arrival != null)
                {
                    ReopenSiteFooting(work.Arrival, entry.Key.Stand);
                    work.Chosen.ComparedReferenceBank = false;
                }
                if (work.UnconfirmedRows.TryGetValue(entry.Key.Pool, out var unresolved))
                {
                    if (work.UnconfirmedCasts.Keys.Any(key => key.Pool == entry.Key.Pool))
                        work.UnconfirmedRows[entry.Key.Pool] = (unresolved.Site, unresolved.Pond, false);
                    else work.UnconfirmedRows.Remove(entry.Key.Pool);
                    if (work.Resumable.TryGetValue(unresolved.Site, out var saved) && saved.Arrival != null)
                        ReopenSiteFooting(saved.Arrival, entry.Key.Stand);
                    ReopenSiteCandidate(work, unresolved.Site);
                }
                changed = true;
            }
            return changed;
        }

        private (Rectangle Bounds, int Revision)[] SiteCastReads(FishingActivity activity, Rectangle fallback) =>
            activity.CastSearchDependencies?.Count > 0 ? activity.CastSearchDependencies.ToArray() :
                new[] { (fallback, SharedWorldMemory?.SiteTerrainStamp ?? 0) };

        private void YieldSiteForOtherWater(Actor actor, SiteWork work, bool resumeBank)
        {
            // This pool is parked, not rejected. Keep the untried standings
            // and any still-valid bound across the other retry. If the
            // ordinary scan finished, retain it only for an exact retry.
            var saved = CaptureSiteContinuation(actor, work);
            if (saved.Arrival != null)
            {
                var bounds = SiteStandSearchBounds(actor.Body, saved.Arrival);
                if (saved.BankFootings != null && !ReferenceEquals(saved.BankFootings, saved.Arrival))
                    bounds = Rectangle.Union(bounds, SiteStandSearchBounds(actor.Body, saved.BankFootings));
                saved.ParkedStandTerrain = bounds;
                saved.ParkedStandRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
                if (saved.Candidate.ProvenCastDistance.HasValue && work.Fish?.Activity is FishingActivity ready)
                {
                    saved.Candidate.Footing = ready.FeetGoal.ToTileCoordinates();
                    ReopenSiteFooting(saved.Arrival, saved.Candidate.Footing.Value);
                }
            }
            if (resumeBank) QueueSiteContinuation(work, saved);
            else
            {
                work.Resumable[saved.Candidate] = saved;
                if (saved.Scout != null)
                {
                    QueueSiteContinuation(work, new SiteContinuation { Candidate = saved.Scout, ProbeOffset = saved.ScoutOffset, ProbeGaps = saved.ProbeGaps });
                    saved.Scout = null;
                    saved.ProbeGaps = null;
                }
            }
            ClearCurrentSite(actor, work);
            work.Awaiting = null;
        }

        private static void QueueSiteContinuation(SiteWork work, SiteContinuation saved)
        {
            var candidate = saved.Candidate;
            work.CandidateVersions.Remove((candidate.Point, candidate.Clue));
            work.Resumable[candidate] = saved;
            work.Add(candidate);
        }

        private CompanionTaskOutcome RetryUnconfirmedSiteCast(Actor actor, SiteWork work, int caught, Point? onlyPool = null,
            long rankBelow = long.MaxValue, (Point Pool, Point Stand)? exceptStand = null) =>
            ScheduleUnconfirmedSiteCast(actor, work, caught, out bool coolingDown, onlyPool, rankBelow, exceptStand: exceptStand) ??
            (coolingDown ? TaskOutcome("waiting", "正在等下一次原版抛竿确认机会。", caught, reason: "site_cast_unconfirmed") :
                TaskOutcome("blocked", "原版浮漂仍未确认，暂时无法核实这个抛竿位置。", caught, reason: "site_cast_unconfirmed"));

        private CompanionTaskOutcome ScheduleUnconfirmedSiteCast(Actor actor, SiteWork work, int caught, out bool coolingDown,
            Point? onlyPool = null, long rankBelow = long.MaxValue, Point? exceptPool = null, (Point Pool, Point Stand)? exceptStand = null)
        {
            var livePool = work.Pond?.SurfaceBounds.Location ?? work.Chosen?.Point;
            var now = Main.GameUpdateCount;
            (Point Pool, Point Stand)? retry = null;
            int oldestDue = -1;
            coolingDown = false;
            foreach (var entry in work.UnconfirmedCasts)
            {
                var key = entry.Key;
                if (onlyPool.HasValue && onlyPool.Value != key.Pool || exceptPool == key.Pool || exceptStand?.Equals(key) == true ||
                    entry.Value.Lower >= rankBelow || work.RetriedUnconfirmed.Contains(key) || work.UnprovedRetryRoutes.Contains(key) ||
                    work.Deferred.Any(saved => saved.FishingRetry?.Equals(key) == true) ||
                    livePool != key.Pool && (work.FixedOption || !work.UnconfirmedRows.TryGetValue(key.Pool, out var row) ||
                        work.RecheckCandidates.ContainsKey((row.Site.Point, row.Site.Clue)) || SitePoolRejected(work, row.Site.Point)))
                    continue;
                int elapsed = unchecked((int)(now - entry.Value.RetryAt));
                if (elapsed < 0) coolingDown = true;
                else if (elapsed > oldestDue) { retry = key; oldestDue = elapsed; }
            }
            if (retry.HasValue)
            {
                var next = retry.Value;
                // Give the oldest eligible stance its single delayed retry.
                // Selection is not an issued cast and not contrary evidence
                // against the currently parked pool or any other stance.
                work.Caught = caught;
                if (livePool == next.Pool)
                {
                    if (work.Fish != null) MoveSiteFishingBank(actor, work, caught, work.Arrival);
                }
                else
                {
                    if (work.Chosen != null)
                    {
                        bool ordinaryExhausted = livePool.HasValue && work.UnconfirmedRows.TryGetValue(livePool.Value, out var previous) &&
                            ReferenceEquals(previous.Site, work.Chosen) && previous.Exhausted;
                        YieldSiteForOtherWater(actor, work, !ordinaryExhausted || work.Chosen.ProvenCastDistance.HasValue);
                    }
                    var row = work.UnconfirmedRows[next.Pool];
                    work.CandidateVersions.Remove((row.Site.Point, row.Site.Clue));
                    work.Add(row.Site);
                }
                work.RetryingUnconfirmed = next;
                work.RetryFootings = null;
                return TaskOutcome("running", "正在重试此前未确认的原版抛竿。", caught, reason: "cast_reposition");
            }
            return null;
        }

        private CompanionTaskOutcome SiteFishingBlocked(TaskExecution execution, string reason, bool noBait, int caught)
        {
            var actor = execution.Actor;
            if (noBait) NotifyMissingTaskBait(execution);
            if ((caught > 0 || CarriedFishingCount(execution.Job, execution.StepIndex, execution.Iteration) > 0 ||
                ReferenceEquals(actor.ContinuousSiteFishing, execution)) && (!noBait || !FinishFishingOn(execution, "bait")))
                return TaskOutcome("waiting", reason, caught, reason: noBait ? "fishing_bait" : "fishing_gear");
            return noBait && FinishFishingOn(execution, "bait")
                ? TaskOutcome("succeeded", reason + "已按委托收竿，实际渔获 " + FishingDisplayCount(execution, caught) + " 件。", caught)
                : TaskOutcome(caught > 0 ? "partial" : "failed", reason, caught,
                    reason: noBait ? "fishing_bait" : "fishing_gear");
        }

        private bool SiteFishingReady(Actor actor, int liquid, out string reason, out bool noBait)
        {
            reason = CompanionHooks.FishingUnavailable != null ? "当前原版钓鱼接口不可用。" :
                !TryFishingRod(actor, liquid, out _) ? "队友没有适用于这种液体的鱼竿。" : null;
            noBait = false;
            if (reason != null) return false;
            FishingNativeBait(actor.Body, out int bait, out _);
            if (bait > 0) return true;
            noBait = true;
            reason = "队友没有可用鱼饵。";
            return false;
        }

        private void CancelSiteTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            if (execution.State is SiteWork work && work.Fish != null && ReferenceEquals(work.Fish.Activity, actor.Fishing))
                EndFishingActivity(actor);
            SetTaskTravel(actor, null);
        }
    }
}
