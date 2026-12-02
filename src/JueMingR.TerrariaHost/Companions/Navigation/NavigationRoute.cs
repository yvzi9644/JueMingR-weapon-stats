using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // One actual body owns an attachment, a corridor and at most one pending
    // search. A native commitment owns the input until a physical handoff.
    // Issuing reversible input alone does not pin the published corridor.
    internal sealed class NavigationRoute
    {
        private const int MaximumFailures = 12;
        private const int MaximumBlockedInlets = 4;

        private readonly struct Failure
        {
            internal readonly NavigationTransition Edge;
            internal readonly NavigationCapabilities Capabilities;
            internal readonly int Until, Revision;
            internal readonly bool Geometric, AwaitingTerrain, Attachment;
            internal readonly Vector2 Contact;

            internal Failure(NavigationTransition edge, NavigationCapabilities capabilities, int until, int revision, bool geometric,
                bool awaitingTerrain, Vector2 contact, bool attachment = false)
            {
                Edge = edge;
                Capabilities = capabilities;
                Until = until;
                Revision = revision;
                Geometric = geometric;
                AwaitingTerrain = awaitingTerrain;
                Contact = contact;
                Attachment = attachment;
            }
        }

        private readonly NavigationWorld world;
        private readonly NavigationTraversal traversal;
        private readonly NavigationQuery.SearchHistory searchHistory = new NavigationQuery.SearchHistory();
        private readonly List<NavigationTransition> corridor = new List<NavigationTransition>();
        private readonly List<NavigationTransition> candidate = new List<NavigationTransition>();
        private readonly List<NavigationTransition> outletPrefix = new List<NavigationTransition>();
        private readonly List<NavigationTransition> reconnectPrefix = new List<NavigationTransition>();
        private readonly List<int> stageEnds = new List<int>();
        private readonly List<NavigationQuery.OutletApproach> newOutlets = new List<NavigationQuery.OutletApproach>();
        private readonly List<NavigationQuery.OutletApproach> alternatives = new List<NavigationQuery.OutletApproach>();
        private readonly List<(NavigationNode Node, int Revision)> visitedOutlets =
            new List<(NavigationNode, int)>();
        private readonly List<Failure> failures = new List<Failure>(MaximumFailures);
        private readonly List<BlockedInlet> blockedInlets = new List<BlockedInlet>(MaximumBlockedInlets);
        private readonly Predicate<NavigationTransition> rejectFilter;

        private readonly struct BlockedInlet
        {
            internal readonly NavigationTransition Sweep;
            internal readonly NavigationCapabilities Shape;
            internal readonly float Limit;
            internal readonly bool StairFall;
            internal readonly int Terrain, Epoch;
            internal BlockedInlet(NavigationTransition sweep, NavigationCapabilities shape, float limit, bool stairFall, int terrain, int epoch)
            { Sweep = sweep; Shape = shape; Limit = limit; StairFall = stairFall; Terrain = terrain; Epoch = epoch; }
        }
        private uint blockedInletProbe;
        private readonly Predicate<NavigationNode> visitedOutletFilter;
        private IReadOnlyList<NavigationTransition> facilities = Array.Empty<NavigationTransition>();
        private NavigationFacilityIndex facilityIndex;
        internal bool MayImproveDirect { get; private set; }
        private NavigationQuery query;
        private NavigationNode? corridorFrontier;
        private NavigationReadSet waitingReads;
        private NavigationReadSet corridorReads;
        private NavigationNode waitingStart, waitingGoal;
        private Vector2? waitingGoalPose;
        private NavigationCapabilities waitingCaps;
        private NavigationQueryStatus waitingStatus;
        private int waitingRetry, waitingNativeRetry;
        private NavigationCapabilities capabilities;
        private NavigationNode corridorGoal;
        private Vector2? corridorGoalPose;
        private NavigationTransition offer, checking;
        private Vector2 observedFeet;
        private Point? missingAttachment;
        private NavigationQuery.OutletApproach? reconnectOutlet;
        private NavigationQuery.OutletApproach? checkingAlternative;
        private int alternateEntry;
        private Vector2 alternateRoot, alternateTarget;
        private int worldEpoch, corridorIndex, cursor, clock;
        private int searchHistoryRevision;
        private int offerIndex, offerEnd, checkIndex, checkEnd, verificationIndex, stageIndex;
        private int lastTraversal = -1;
        private bool known, offered, issued, committed, verifying, connector;
        private bool facilitiesChanged, skipFlightMerge, verificationChanged, awaitingFacilityLanding, recheckRoot;
        private bool continuingCapacity, localPreparation, changedJumpContact;
        private int parkedMount = -1, parkedMountRevision;
        private Vector2 parkedMountTarget;
        private NavigationTransition? shapeReceipt;
        private Vector2 targetMotion;
        private bool needFlightMount, targetAirborne, attachedHook, requirePylon, preferPylon;
        private NavigationAcceptance acceptance;
        private NavigationTransition? localFixture;

        internal NavigationQueryStatus Status { get; private set; }
        internal int Generation { get; private set; }
        internal int CorridorLength => Math.Max(0, corridor.Count - corridorIndex);
        internal Point? QueryGoal => query?.Goal.Cell;
        internal Point? AwaitingCell { get; private set; }
        internal Vector2? StageTarget => corridorIndex >= corridor.Count ? (Vector2?)null :
            corridor[stageIndex < stageEnds.Count ? stageEnds[stageIndex] : corridor.Count - 1].To;
        internal bool RetryingActions => waitingReads != null && clock < waitingNativeRetry;
        internal bool HasAlternative => alternatives.Count != 0;
        internal bool HasBlockedPhysicalInlet => blockedInlets.Count != 0;
        internal bool ContinuingCapacity => continuingCapacity;
        internal int EvidenceRevision { get; private set; }
        internal long ProvenStages { get; private set; }
#if DEBUG
        internal int SearchCapacityHandoffs { get; private set; }
        internal int SearchLabelPages { get; private set; }
        internal int ReclaimedLabels { get; private set; }
#endif

        internal NavigationRoute(NavigationWorld world)
        {
            this.world = world;
            traversal = new NavigationTraversal(world);
            rejectFilter = IsRejected;
            visitedOutletFilter = VisitedOutlet;
        }

        internal void Reset()
        {
            known = false;
            ForgetCheckpoints();
            query = null;
            waitingReads = null;
            corridor.Clear();
            corridorReads = null;
            missingAttachment = null;
            stageEnds.Clear();
            stageIndex = 0;
            lastTraversal = -1;
            candidate.Clear();
            failures.Clear();
            blockedInlets.Clear();
            blockedInletProbe = 0;
            corridorIndex = cursor = 0;
            offered = issued = committed = verifying = false;
            skipFlightMerge = false;
            localPreparation = false;
            changedJumpContact = false;
            awaitingFacilityLanding = false;
            recheckRoot = false;
            shapeReceipt = null;
            facilities = Array.Empty<NavigationTransition>();
            facilityIndex = null;
            MayImproveDirect = false;
            facilitiesChanged = false;
            needFlightMount = false;
            targetMotion = default;
            targetAirborne = false;
            attachedHook = false;
            localFixture = null;
            parkedMount = -1;
            Status = NavigationQueryStatus.Idle;
            AwaitingCell = null;
            EvidenceRevision++;
        }

        internal void ChangeStage()
        {
            ClearCorridor();
            query = null;
            waitingReads = null;
            AwaitingCell = null;
            Status = NavigationQueryStatus.PendingBudget;
            EvidenceRevision++;
        }

        internal bool HasLiveApproach(Vector2 feet, Vector2 goal)
        {
            if (corridorIndex >= corridor.Count) return false;
            var first = corridor[corridorIndex];
            if (!CompanionMotionAction.Near(feet, first.From, 46f, 24f)) return false;
            // A witnessed approach to an outlet can initially run away
            // from the owner. Preserve the actual entry through a handoff.
            Vector2 leg = first.To - feet, towardOwner = goal - feet;
            return first.Kind != NavigationAction.Walk || corridorIndex <= lastTraversal || corridorFrontier.HasValue ||
                Math.Abs(leg.Y) <= 24f && leg.X * towardOwner.X > 0f;
        }

        internal void ForgetCheckpoints()
        {
            alternatives.Clear();
            newOutlets.Clear();
            visitedOutlets.Clear();
            corridorFrontier = null;
            reconnectOutlet = null;
            checkingAlternative = null;
            reconnectPrefix.Clear();
            searchHistory.Clear();
            continuingCapacity = false;
        }

        internal bool TryTakeAlternative(Vector2 feet, NavigationBudget budget, out Vector2 alternate)
        {
            alternate = default;
            if (alternatives.Count == 0) return false;
            int selected = -1;
            float closest = float.MaxValue;
            traversal.Begin(capabilities, budget);
            var start = traversal.Anchor(feet, capabilities.Supported, actual: true);
            if (traversal.Pending) return false;
            if (checkingAlternative is NavigationQuery.OutletApproach pending &&
                (Vector2.DistanceSquared(feet, alternateRoot) > 8f * 8f || !pending.Reads.Current()))
                checkingAlternative = null;
            int i = 0;
            for (; !checkingAlternative.HasValue && i < alternatives.Count && budget.TryExpand() && !traversal.Pending; i++)
            {
                var contender = alternatives[i];
                var node = contender.Node;
                if (!contender.Reads.Current() || node.Gravity != capabilities.Gravity || node.Mounted != capabilities.Mounted ||
                    VisitedOutlet(node) || IsRejected(contender.ReceivingEdge)) continue;
                Vector2 point = traversal.Feet(node);
                float distance = Vector2.DistanceSquared(feet, point);
                if (distance >= closest || distance <= 20f * 20f) continue;
                alternate = point;
                closest = distance;
                selected = i;
            }
            if (selected >= 0)
            {
                checkingAlternative = alternatives[selected];
                alternateRoot = feet;
                alternateTarget = alternate;
                checkingAlternative.Value.CopyTail(outletPrefix, 16);
                alternateEntry = outletPrefix.Count - 1;
            }
            if (checkingAlternative is NavigationQuery.OutletApproach approach)
            {
                if (traversal.Pending || budget.ExpansionsRemaining == 0) return false;
                alternate = alternateTarget;
                reconnectPrefix.Clear();
                traversal.Begin(capabilities, budget);
                if (traversal.GroundGoalLink(start, approach.Node, out _, out var join, out _, feet, alternate))
                    reconnectPrefix.Add(join);
                else
                {
                    // Inspect the chosen shared parent chain's tail. A nearby
                    // entry can reuse it directly. Otherwise the alternate
                    // becomes a real local retreat/reconnection goal.
                    if (traversal.Pending) return false;
                    for (; alternateEntry >= 0 && budget.TryExpand(); alternateEntry--)
                    {
                        var next = outletPrefix[alternateEntry];
                        bool attached = !IsRejected(next) && traversal.CanAttach(feet, next, out join);
                        if (traversal.Pending) return false;
                        if (!attached) continue;
                        reconnectPrefix.Add(join);
                        if (join.Kind == NavigationAction.Walk && next.Kind != NavigationAction.Walk) reconnectPrefix.Add(next);
                        for (int rest = alternateEntry + 1; rest < outletPrefix.Count; rest++) reconnectPrefix.Add(outletPrefix[rest]);
                        break;
                    }
                }
                if (reconnectPrefix.Count == 0 && alternateEntry >= 0) return false;
                if (reconnectPrefix.Count == 0 && traversal.UnknownCell is Point unknown)
                {
                    AwaitingCell = unknown;
                    alternateEntry = outletPrefix.Count - 1;
                    return false;
                }
                reconnectOutlet = reconnectPrefix.Count != 0 ? approach : (NavigationQuery.OutletApproach?)null;
                alternatives.Remove(approach);
                checkingAlternative = null;
                return true;
            }
            if (i == alternatives.Count && !traversal.Pending && !traversal.Unknown) alternatives.Clear();
            return false;
        }

        private bool VisitedOutlet(NavigationNode node)
        {
            foreach (var tried in visitedOutlets)
            {
                if (tried.Node.Medium == node.Medium && tried.Node.Gravity == node.Gravity &&
                    tried.Node.MountChoice.Equals(node.MountChoice) && tried.Revision == OutletRevision(tried.Node) &&
                    NearbyConnectedRegion(world, tried.Node, node))
                    return true;
            }
            return false;
        }

        private static bool NearbyConnectedRegion(NavigationWorld world, NavigationNode a, NavigationNode b) =>
            a.Cell == b.Cell || Math.Abs(a.Cell.X - b.Cell.X) <= 3 && a.Cell.Y == b.Cell.Y &&
                new NavigationRegion(world, a).Equals(new NavigationRegion(world, b));

        private void RememberOutlet(NavigationNode node)
        {
            if (VisitedOutlet(node)) return;
            if (visitedOutlets.Count == 24) visitedOutlets.RemoveAt(0);
            visitedOutlets.Add((node, OutletRevision(node)));
        }

        private int OutletRevision(NavigationNode node) =>
            unchecked(world.EditVersion(node.Cell) * 397 ^
                world.EditVersion(new Point(node.Cell.X, node.Cell.Y - 3 * node.Gravity)));

        internal void SetFacilities(IReadOnlyList<NavigationTransition> offers)
        {
            if (offers.Count == 0) MayImproveDirect = false;
            if (SameFacilities(facilities, offers)) return;
            int length = offers?.Count ?? 0;
            var snapshot = length == 0 ? Array.Empty<NavigationTransition>() : new NavigationTransition[length];
            for (int i = 0; i < length; i++) snapshot[i] = offers[i];
            facilities = snapshot;
            facilityIndex = length == 0 ? null : new NavigationFacilityIndex(snapshot);
            facilitiesChanged = true;
        }

        internal void SetFacilityCompetition(bool competitive) => MayImproveDirect = competitive;

        internal void SetTargetMotion(Vector2 velocity)
        {
            targetMotion = velocity;
        }

        internal void SetTargetAirborne(bool airborne) => targetAirborne = airborne;

        internal void SetAcceptance(NavigationAcceptance value) => acceptance = value;

        internal void SetPylonRequirement(bool required, bool preferred)
        {
            if (required == requirePylon && preferred == preferPylon) return;
            requirePylon = required;
            preferPylon = preferred;
            query = null;
            waitingReads = null;
        }

        internal void SetHookContact(bool attached) => attachedHook = attached;

        internal void SetCommitted(bool value) => committed = issued && value;

        internal void SetLocalFixture(NavigationTransition? fixture)
        {
            localFixture = fixture;
        }

        internal void ParkMountForStand(int type, Vector2 target)
        {
            parkedMount = type;
            parkedMountTarget = target;
            parkedMountRevision = world.EditRevision;
        }

        internal void SetNeedFlightMount(bool needed)
        {
            needFlightMount = needed;
        }

        internal void Advance(Vector2 feet, Vector2 target, NavigationCapabilities current, NavigationBudget budget)
        {
            clock++;
            observedFeet = feet;
            world.Synchronize();
            if (parkedMount >= 0 && (world.EditRevision != parkedMountRevision ||
                Vector2.DistanceSquared(target, parkedMountTarget) > 24f * 24f)) parkedMount = -1;
            if (AwaitingCell is Point loaded && world.HasNativeCell(loaded)) AwaitingCell = null;
            if (known && worldEpoch != world.Epoch)
            {
                var snapshot = facilities;
                var index = facilityIndex;
                bool shortcut = MayImproveDirect;
                Reset();
                facilities = snapshot;
                facilityIndex = index;
                MayImproveDirect = shortcut;
            }
            if (!known || !capabilities.SameShape(current))
            {
                // The original mount receipt advanced the planned graph
                // edge already. Attach its successor with the actual body.
                // An unrelated equipment/shape change still retires it.
                bool expected = known && IsExpectedShape(current);
                if (known && !expected) ForgetCheckpoints();
                query = null;
                waitingReads = null;
                if (!committed && !expected) ClearCorridor();
            }
            shapeReceipt = null;
            capabilities = current;
            known = true;
            worldEpoch = world.Epoch;
            if (searchHistoryRevision != world.EditRevision)
            {
                searchHistory.Clear();
                continuingCapacity = false;
                searchHistoryRevision = world.EditRevision;
            }
            traversal.Begin(current, budget);
            NavigationNode start = traversal.Anchor(feet, current.Supported, actual: true);
            // A selected stand already has a receiving plane. The current
            // mount may pass through it, but a lower floor cannot replace it.
            var observed = acceptance.RequiresStableSupport ? traversal.AnchorStableStand(target) :
                traversal.Anchor(target, !targetAirborne);
            bool unavailable = traversal.Unknown;
            NavigationNode goal = acceptance.RequiresStableSupport ? observed : traversal.FallingGoal(target, targetMotion, start, observed);
            Vector2? goalPose = goal.EqualsRegion(observed) ? target : (Vector2?)null;
            if (traversal.Pending)
            {
                Status = offered ? NavigationQueryStatus.ReadyPrefix : NavigationQueryStatus.PendingBudget;
                return;
            }
            if (!NavigationWorld.InWorld(start.Cell) || !NavigationWorld.InWorld(goal.Cell) || unavailable)
            {
                AwaitingCell = traversal.UnknownCell;
                Status = offered ? NavigationQueryStatus.ReadyPrefix : NavigationQueryStatus.AwaitingWorldData;
                return;
            }

            if (recheckRoot && query != null)
            {
                bool connected = SameGoal(query.Start, start, query.StartPose, feet);
                if (traversal.Pending) return;
                if (!connected) query = null;
            }
            recheckRoot = false;

            // The query's endpoint and heuristic are bound together. A live
            // positional drift can still use its old exit, while an obsolete
            // medium or different contacted floor cannot spend another slice.
            if (query != null && ObsoleteGoal(query.Goal, goal, query.GoalPose, goalPose))
            {
                query = null;
            }

            if (!issued && reconnectOutlet is NavigationQuery.OutletApproach outlet)
            {
                // Carry the verified connection across adoption of the
                // waypoint. Prepare still attaches and refines with live feet.
                reconnectOutlet = null;
                if (goal.EqualsRegion(outlet.Node) && outlet.Reads.Current())
                {
                    ClearCorridor();
                    foreach (var edge in reconnectPrefix) AddCorridorEdge(edge);
                    corridorFrontier = outlet.Node;
                    corridorGoal = goal;
                    corridorGoalPose = goalPose;
                }
                reconnectPrefix.Clear();
            }

            var localCandidate = localFixture;
            NavigationTransition? localCrossing = null;
            bool localReceivesGoal = false;
            bool sameCorridorGoal = corridor.Count != 0 && SameGoal(corridorGoal, goal, corridorGoalPose, goalPose);
            if (!issued && needFlightMount && traversal.LocalFlightMount(feet, start, rejectFilter, out var mount))
                localCandidate = mount;
            if (!issued && !localCandidate.HasValue && corridorIndex > lastTraversal &&
                traversal.LocalHoik(feet, target, start, out var hoik) && !IsRejected(hoik)) localCandidate = hoik;
            if (!issued && attachedHook && !localCandidate.HasValue &&
                traversal.LocalAttachedDrop(feet, start, goal, goalPose, out var hookDrop))
            {
                localCandidate = hookDrop;
                localReceivesGoal = true;
            }
            // A nearby native release can be the fastest useful prefix if
            // its receiving floor already has a route to the goal.
            if (!issued && !localCandidate.HasValue && corridorIndex >= corridor.Count && start.Grounded)
            {
                Vector2 descentTarget = goalPose ?? traversal.Feet(goal);
                if (traversal.LocalPlatformExit(feet, start, goal, goalPose, rejectFilter, out var descent))
                {
                    localCandidate = descent;
                    localReceivesGoal = true;
                }
                else if (acceptance.Kind == NavigationGoalKind.Follow && goal.Grounded && traversal.LocalPlatformBridge(feet, descentTarget, start,
                    rejectFilter, out descent, out var crossing))
                {
                    localCandidate = descent;
                    localCrossing = crossing;
                }
            }
            if (facilitiesChanged) query = null;
            if (facilitiesChanged) waitingReads = null;
            facilitiesChanged = false;
            if (waitingReads != null)
            {
                if (!localCandidate.HasValue && waitingStart.EqualsRegion(start) && SameGoal(waitingGoal, goal, waitingGoalPose, goalPose) &&
                    waitingCaps.SameFlightConditions(current) && WaitingFailuresCurrent(current) &&
                    clock < waitingRetry && !waitingReads.ProbeChange(budget))
                {
                    AwaitingCell = waitingReads.UnknownCell;
                    Status = waitingStatus;
                    return;
                }
                waitingReads = null;
                EvidenceRevision++;
            }

            if (!issued && corridorIndex >= corridor.Count && localCandidate.HasValue && !IsRejected(localCandidate.Value) &&
                (!requirePylon && !preferPylon || localCandidate.Value.Kind == NavigationAction.Dismount))
            {
                ClearCorridor();
                AddCorridorEdge(localCandidate.Value);
                if (localCrossing.HasValue) AddCorridorEdge(localCrossing.Value);
                localPreparation = !localReceivesGoal;
                corridorGoal = goal;
                corridorGoalPose = goalPose;
                sameCorridorGoal = true;
            }
            // A natural owner step can shift the terminal pose while the
            // same selected inlet is still reachable from the real body.
            // Let Prepare verify that prefix before a new local lane takes it.
            bool retainApproach = !issued && !sameCorridorGoal && acceptance.Kind == NavigationGoalKind.Follow &&
                TryTraversalApproach(feet, out _) && !ObsoleteGoal(corridorGoal, goal, corridorGoalPose, goalPose);
            if (!issued && !requirePylon && !preferPylon && !retainApproach && (corridor.Count == 0 || !sameCorridorGoal))
            {
                NavigationTransition local = default;
                bool localTerminal = !MayImproveDirect && traversal.LocalLevel(feet, start, goal, out local) && !IsRejected(local);
                if (localTerminal || traversal.LocalDoor(feet, target, start, out local) && !IsRejected(local) ||
                    traversal.LocalTrack(feet, target, start, out local) && !IsRejected(local))
                {
                    ClearCorridor();
                    AddCorridorEdge(local);
                    localPreparation = !localTerminal;
                    corridorGoal = goal;
                    corridorGoalPose = goalPose;
                    sameCorridorGoal = true;
                }
            }
            if (!issued && corridorIndex < corridor.Count)
            {
                Prepare(feet, budget);
                if (sameCorridorGoal && corridor.Count != 0 && !localPreparation)
                {
                    Status = offered ? NavigationQueryStatus.ReadyPrefix : AwaitingCell.HasValue ?
                        NavigationQueryStatus.AwaitingWorldData : NavigationQueryStatus.PendingBudget;
                    return;
                }
            }
            if (issued && sameCorridorGoal && !localPreparation)
            {
                Status = NavigationQueryStatus.ReadyPrefix;
                return;
            }
            // A change can open a portal already examined by OPEN/CLOSED
            // while this query still has a distant frontier to expand.
            // Reserve most of the slice for search and audit its own read
            // set even before it reaches a waiting disposition.
            if (query != null && query.Dependencies.ProbeChange(budget, Math.Min(6, budget.TilesRemaining / 4)))
                query = null;
            if (query == null)
            {
                Generation++;
                query = new NavigationQuery(traversal, current, start, goal, facilityIndex, world, observed,
                    feet, target, visitedOutletFilter, acceptance, searchHistory, Generation, continuingCapacity, requirePylon, preferPylon);
            }
#if DEBUG
            int previousPages = query.CompletedLabelPages;
            int previousReclaimed = query.ReclaimedLabels;
#endif
            query.Advance(budget, rejectFilter);
#if DEBUG
            SearchLabelPages += query.CompletedLabelPages - previousPages;
            ReclaimedLabels += query.ReclaimedLabels - previousReclaimed;
#endif
            AwaitingCell = query.Dependencies.UnknownCell;
            Status = offered ? NavigationQueryStatus.ReadyPrefix : query.Status == NavigationQueryStatus.ReadyPrefix
                ? NavigationQueryStatus.PendingBudget : query.Status;
            if (!query.Valid)
            {
                query = null;
                return;
            }
            if (query.Status == NavigationQueryStatus.PendingBudget || committed || issued && sameCorridorGoal && !localPreparation) return;
            var completedQuery = query;
            query.CopyCorridor(candidate);
            bool currentGoal = SameGoal(query.Goal, goal, query.GoalPose, goalPose);
            if (!currentGoal)
            {
                // Allow an older result to supply a short approach to a
                // verified outlet even when that approach goes away from
                // the owner. A stale plain run has no such outlet evidence.
                int entry = candidate.FindIndex(edge => edge.Kind != NavigationAction.Walk && edge.Kind != NavigationAction.Dash);
                if (!SharesOutlet(candidate, entry)) candidate.Clear();
                else candidate.RemoveRange(entry + 1, candidate.Count - entry - 1);
            }
            query = null;
            if (candidate.Count == 0)
            {
                // A nearby proven input and the competing search can coexist.
                // Preserve the provisional prefix even if OPEN has no offer.
                if (corridor.Count == 0 && currentGoal && start.EqualsRegion(completedQuery.Start) &&
                    (completedQuery.Status == NavigationQueryStatus.NoRouteInKnownGraph ||
                    completedQuery.Status == NavigationQueryStatus.AwaitingWorldData ||
                    completedQuery.Status == NavigationQueryStatus.NeedsMoreRegion))
                {
                    // Retain only consulted chunks/conditions while a settled
                    // search waits. A scheduled terrain edit probe can wake
                    // this body without rebuilding the same A* labels.
                    waitingReads = completedQuery.Dependencies;
                    waitingStart = completedQuery.Start;
                    waitingGoal = completedQuery.Goal;
                    waitingGoalPose = completedQuery.GoalPose;
                    waitingCaps = current;
                    waitingStatus = completedQuery.Status;
                    waitingRetry = int.MaxValue;
                    waitingNativeRetry = 0;
                    foreach (var failure in failures)
                        if (failure.Until > clock && failure.Capabilities.SameFailureConditions(current, failure.Edge.Kind))
                        {
                            waitingRetry = Math.Min(waitingRetry, failure.Until);
                            if (!failure.Geometric && !failure.AwaitingTerrain)
                                waitingNativeRetry = Math.Max(waitingNativeRetry, failure.Until);
                        }
                    EvidenceRevision++;
                }
                return;
            }
            if (issued && !HasNearbyEntry(feet, candidate)) return;
            ClearCorridor();
            if (currentGoal && completedQuery.FrontierNode is NavigationNode frontier)
            {
                corridorFrontier = frontier;
                continuingCapacity = true;
#if DEBUG
                SearchCapacityHandoffs++;
#endif
                completedQuery.CopyFrontierAlternatives(newOutlets);
                foreach (var approach in newOutlets)
                {
                    if (VisitedOutlet(approach.Node)) continue;
                    for (int i = alternatives.Count - 1; i >= 0; i--)
                        if (alternatives[i].Node.EqualsRegion(approach.Node)) alternatives.RemoveAt(i);
                    if (alternatives.Count == 24) alternatives.RemoveAt(0);
                    alternatives.Add(approach);
                }
            }
            else if (currentGoal) continuingCapacity = false;
            foreach (var edge in candidate) AddCorridorEdge(edge);
            corridorReads = completedQuery.Dependencies;
            EvidenceRevision++;
            candidate.Clear();
            corridorGoal = goal;
            corridorGoalPose = goalPose;
            corridorIndex = cursor = 0;
            Prepare(feet, budget);
            Status = offered ? NavigationQueryStatus.ReadyPrefix : NavigationQueryStatus.PendingBudget;
        }

        private bool SharesOutlet(List<NavigationTransition> path, int entry)
        {
            if (entry < 0 || entry >= 8) return false;
            var outlet = path[entry];
            // Remote facilities are qualified against their query's target.
            // Reconsider them under the latest request through its own graph.
            if (outlet.Kind == NavigationAction.Facility) return false;
            if (corridorIndex >= corridor.Count) return true;
            for (int i = corridorIndex; i < Math.Min(corridorIndex + 8, corridor.Count); i++)
                if (SameFailure(corridor[i], outlet)) return true;
            return false;
        }

        private static bool HasNearbyEntry(Vector2 feet, List<NavigationTransition> path)
        {
            for (int i = 0; i < Math.Min(9, path.Count); i++)
                if (Vector2.DistanceSquared(feet, path[i].From) <= 42f * 42f) return true;
            return false;
        }

        internal bool TrySelect(Vector2 feet, out NavigationTransition transition)
        {
            transition = offer;
            if (!offered) return false;
            if (issued || Vector2.DistanceSquared(feet, offer.From) <= 42f * 42f) return true;
            offered = verifying = false;
            cursor = corridorIndex;
            Status = NavigationQueryStatus.PendingBudget;
            return false;
        }

        internal void MarkIssued(NavigationTransition transition)
        {
            if (offered && offer.SameEdge(transition)) issued = true;
        }

        internal bool TryReceiveHigherJump(NavigationTransition transition, Vector2 contact, Vector2 goal,
            out NavigationTransition revised)
        {
            revised = transition;
            if (!offered || issued || !offer.SameEdge(transition) || transition.Kind != NavigationAction.Jump ||
                (contact.Y - goal.Y) * capabilities.Gravity < -5f) return false;
            Point support = NavigationTraversal.CellAt(contact + new Vector2(0f, capabilities.Gravity));
            if (!world.HasNativeCell(support)) return false;
            var tile = Main.tile[support.X, support.Y];
            if (!tile.nactive() || !Main.tileSolidTop[tile.type]) return false;
            // This earlier one-way catch is on the same rising column and
            // still below the requested floor. Use its actual receipt before
            // finding the remaining leg from the new support.
            revised = new NavigationTransition(transition.Kind, transition.From, contact, transition.MountChoice,
                transition.EntryTile, support, world.Revision, transition.Irreversible, transition.Detail);
            if (IsRejected(revised)) return false;
            offer = revised;
            changedJumpContact = true;
            return true;
        }

        internal bool ContinuesWithForwardSpeed(NavigationTransition transition)
        {
            if (!offered || offer.Kind != NavigationAction.Walk || !offer.SameEdge(transition)) return false;
            int direction = Math.Sign(offer.To.X - offer.From.X);
            int index = connector ? offerIndex : offerIndex + 1;
            if (index >= corridor.Count) return false;
            var next = corridor[index];
            // Adjacent support labels preserve branches without requiring a
            // complete stop at each still-connected forward checkpoint.
            return direction != 0 && Math.Sign(next.To.X - next.From.X) == direction &&
                (next.Kind == NavigationAction.Walk || next.Detail == NavigationTraversalDetail.RunningJump);
        }

        internal bool IsTraversalApproach(NavigationTransition transition)
        {
            if (!offered || !offer.SameEdge(transition)) return false;
            return corridorFrontier.HasValue || offer.Detail == NavigationTraversalDetail.PlatformBridge ||
                (connector ? offerIndex : offerIndex + (offer.Kind == NavigationAction.Walk ? 1 : 0)) <= lastTraversal;
        }

        internal bool TryTraversalApproach(Vector2 feet, out Vector2 approach)
        {
            approach = default;
            if (issued || corridorIndex >= corridor.Count) return false;
            var first = corridor[corridorIndex];
            if (Vector2.DistanceSquared(feet, first.From) > 42f * 42f || corridorIndex > lastTraversal && !corridorFrontier.HasValue)
                return false;
            // Walk and Dash share a ground-run waypoint while proof is
            // pending. Ordinary steering still sweeps and brakes on its own
            // support. Only a refined offer can start the native dash or
            // the next traversal.
            approach = first.Kind == NavigationAction.Walk || first.Kind == NavigationAction.Dash ? first.To : first.From;
            return true;
        }

        private void AddCorridorEdge(NavigationTransition edge)
        {
            if (corridor.Count != 0 && !SameStage(corridor[corridor.Count - 1], edge))
                stageEnds.Add(corridor.Count - 1);
            // Keep the chosen exit visible even beyond a long floor run.
            // The per-update handoff check never scans the published path.
            if (edge.Kind != NavigationAction.Walk && edge.Kind != NavigationAction.Dash ||
                edge.Detail == NavigationTraversalDetail.PlatformBridge)
                lastTraversal = corridor.Count;
            corridor.Add(edge);
        }

        private static bool SameStage(NavigationTransition first, NavigationTransition next)
        {
            if (first.Kind == NavigationAction.Facility || next.Kind == NavigationAction.Facility) return false;
            if (first.Kind == NavigationAction.Walk || first.Kind == NavigationAction.Dash)
                return next.Kind == NavigationAction.Walk || next.Kind == NavigationAction.Dash;
            return first.Kind == next.Kind && first.Detail == next.Detail;
        }

        internal void Complete(NavigationTransition transition, Vector2 actualFeet)
        {
            if (!offered || !offer.SameEdge(transition)) return;
            if (changedJumpContact)
            {
                ClearCorridor();
                query = null;
                waitingReads = null;
                Status = NavigationQueryStatus.PendingBudget;
                EvidenceRevision++;
                return;
            }
            offered = issued = committed = verifying = false;
            Status = NavigationQueryStatus.PendingBudget;
            corridorIndex = connector ? offerIndex : offerEnd + 1;
            cursor = corridorIndex;
            skipFlightMerge = false;
            bool receivingSupport = transition.Kind == NavigationAction.Drop || transition.Kind == NavigationAction.PlatformDrop;
            if (Vector2.DistanceSquared(actualFeet, offer.To) > 35f * 35f ||
                receivingSupport && Math.Abs(actualFeet.Y - offer.To.Y) > 8f)
            {
                ClearCorridor();
                // A survivable actual landing can differ from its coarse
                // exit. The pending search may still attach from that pose.
            }
            else
            {
                shapeReceipt = transition.Kind == NavigationAction.Mount || transition.Kind == NavigationAction.Dismount
                    ? transition : (NavigationTransition?)null;
                awaitingFacilityLanding = transition.Kind == NavigationAction.Facility &&
                    corridorIndex < corridor.Count && corridor[corridorIndex].Kind == NavigationAction.Walk;
                ObserveCompletedStages();
                if (corridorIndex >= corridor.Count)
                {
                    ClearCorridor();
                }
            }
        }

        private bool IsExpectedShape(NavigationCapabilities current)
        {
            if (!(shapeReceipt is NavigationTransition action) || capabilities.Gravity != current.Gravity ||
                capabilities.Geometry.BaseWidth != current.Geometry.BaseWidth || capabilities.Geometry.BaseHeight != current.Geometry.BaseHeight)
                return false;
            return action.Kind == NavigationAction.Dismount ? !current.Mounted && current.Width == current.Geometry.BaseWidth &&
                current.Height == current.Geometry.BaseHeight : action.MountChoice.Valid && current.Mounted &&
                action.MountChoice.Type == current.ActiveMountType && action.MountChoice.Width == current.Width &&
                action.MountChoice.Height == current.Height;
        }

        private void ObserveCompletedStages()
        {
            while (stageIndex < stageEnds.Count && corridorIndex > stageEnds[stageIndex])
            {
                stageIndex++;
                ProvenStages++;
            }
            if (corridorIndex == corridor.Count) ProvenStages++;
            if (corridorIndex == corridor.Count && corridorFrontier is NavigationNode reached) RememberOutlet(reached);
        }

        internal void Reject(NavigationTransition transition, Vector2 actualFeet)
        {
            RememberFailure(transition, actualFeet, 48, true, false);
        }

        internal void Defer(NavigationTransition transition, bool awaitingTerrain, Point? unknownCell = null)
        {
            RememberFailure(transition, transition.From, awaitingTerrain ? 24 : 8, false, awaitingTerrain);
            if (awaitingTerrain)
            {
                AwaitingCell = unknownCell;
                Status = NavigationQueryStatus.AwaitingWorldData;
            }
        }

        internal void RecheckFacility(NavigationTransition transition, Vector2 actualFeet) =>
            RememberFailure(transition, actualFeet, 60, false, false);

        internal bool TryShortenFlight(NavigationTransition transition)
        {
            if (!offered || committed || offerEnd == offerIndex || !offer.SameEdge(transition)) return false;
            offered = issued = verifying = false;
            Status = NavigationQueryStatus.PendingBudget;
            cursor = corridorIndex;
            skipFlightMerge = true;
            return true;
        }

        private void RememberFailure(NavigationTransition transition, Vector2 contact, int retry, bool geometric,
            bool awaitingTerrain, bool attachment = false)
        {
            var edge = transition;
            if (offered && offer.SameEdge(transition) && !connector && offerEnd == offerIndex &&
                SameFailure(transition, corridor[offerIndex])) edge = corridor[offerIndex];
            int until = clock + retry;
            int revision = EdgeVersion(edge, contact, capabilities);
            for (int i = failures.Count - 1; i >= 0; i--)
            {
                var previous = failures[i];
                if (!SameFailure(previous.Edge, edge) || previous.Attachment != attachment ||
                    attachment && Vector2.DistanceSquared(previous.Contact, contact) > 8f * 8f) continue;
                bool current = previous.Revision == EdgeVersion(previous.Edge, previous.Contact, previous.Capabilities) &&
                    previous.Capabilities.SameFailureConditions(capabilities, edge.Kind);
                if (current && previous.Geometric && !geometric && previous.Until > clock)
                {
                    // Preserve an already proved obstruction when a later
                    // observation only reports unavailable input or terrain.
                    ClearCorridor();
                    return;
                }
                if (current && geometric && previous.Geometric)
                    until = Math.Min(clock + 120, Math.Max(until, previous.Until + 24));
                failures.RemoveAt(i);
            }
            if (failures.Count == MaximumFailures) failures.RemoveAt(0);
            // An executor can reject direct motion too. Rejections bind the
            // actual attempted direction/entry to this body and the terrain
            // revision seen during the attempt, with a finite recheck time.
            failures.Add(new Failure(edge, capabilities, until, revision, geometric, awaitingTerrain, contact, attachment));
            ClearCorridor();
            if (geometric) query = null;
            waitingReads = null;
        }

        internal void Abandon(NavigationTransition transition)
        {
            if (!offered || !offer.SameEdge(transition)) return;
            ClearCorridor();
            query = null;
            waitingReads = null;
        }

        internal void ReleaseOffer(NavigationTransition transition)
        {
            if (!offered || !offer.SameEdge(transition)) return;
            // Temporary steering can move the actual body away from this
            // entry. Keep the corridor and let Prepare reattach a suffix.
            offered = issued = committed = verifying = false;
            cursor = corridorIndex;
        }

        internal void ResumeFromActualBody()
        {
            // Preserve the query only if its original root still connects
            // from the actual body at the next budgeted observation.
            recheckRoot = true;
            Status = NavigationQueryStatus.PendingBudget;
            AwaitingCell = null;
        }

        internal void Supersede(NavigationTransition transition)
        {
            if (!offered || !offer.SameEdge(transition)) return;
            ClearCorridor();
            waitingReads = null;
        }

        internal bool IsRejected(NavigationTransition transition)
        {
            if (parkedMount >= 0 && transition.Kind == NavigationAction.Mount && transition.MountChoice.Type == parkedMount)
                return true;
            if (BlockedPhysicalInlet(transition, capabilities)) return true;
            for (int i = failures.Count - 1; i >= 0; i--)
            {
                var failure = failures[i];
                if (failure.Until <= clock)
                {
                    failures.RemoveAt(i);
                    continue;
                }
                if (SameFailure(failure.Edge, transition) &&
                    (!failure.Attachment || Vector2.DistanceSquared(failure.Contact, observedFeet) <= 8f * 8f) &&
                    failure.Capabilities.SameFailureConditions(capabilities, transition.Kind) &&
                    failure.Revision == EdgeVersion(failure.Edge, failure.Contact, capabilities)) return true;
            }
            return false;
        }

        internal void ObserveBlockedInlet(Vector2 feet, int direction, float limit, bool stairFall, NavigationCapabilities shape)
        {
            var sweep = new NavigationTransition(shape.Supported ? NavigationAction.Walk : NavigationAction.Flight, feet,
                feet + new Vector2(direction * 7f, 0f));
            int revision = EdgeVersion(sweep, feet, shape);
            if (BlockedPhysicalInlet(sweep, shape)) return;
            if (blockedInlets.Count == MaximumBlockedInlets) blockedInlets.RemoveAt(0);
            blockedInlets.Add(new BlockedInlet(sweep, shape, limit, stairFall, revision, world.Epoch));
        }

        internal void VerifyBlockedPhysicalInlet(Player body, Vector2 feet, NavigationCapabilities current, NavigationBudget budget)
        {
            if (blockedInlets.Count == 0 || unchecked((int)(Main.GameUpdateCount - blockedInletProbe)) < 0) return;
            for (int i = blockedInlets.Count - 1; i >= 0; i--)
            {
                var inlet = blockedInlets[i];
                var sweep = inlet.Sweep;
                if (Vector2.DistanceSquared(feet, sweep.From) > 12f * 12f || !inlet.Shape.SameShape(current)) continue;
                if (!budget.TryPredict()) return;
                blockedInletProbe = Main.GameUpdateCount + 18;
                // This is a collision read, never another attempt to apply
                // movement. A parked body must still see a newly opened wall.
                bool blocked = CompanionMotionAction.TryHorizontalInlet(body, sweep.From,
                    Math.Sign(sweep.To.X - sweep.From.X), inlet.Shape.Supported, inlet.StairFall, out float limit, out bool known);
                if (!known) return;
                if (blocked)
                    blockedInlets[i] = new BlockedInlet(sweep, inlet.Shape, limit, inlet.StairFall,
                        EdgeVersion(sweep, sweep.From, inlet.Shape), world.Epoch);
                else
                {
                    blockedInlets.RemoveAt(i);
                    query = null;
                    waitingReads = null;
                }
                return;
            }
        }

        internal bool BlockedPhysicalInlet(NavigationTransition choice, NavigationCapabilities shape)
        {
            bool ground = choice.Kind == NavigationAction.Walk || choice.Kind == NavigationAction.Dash;
            bool air = choice.Kind == NavigationAction.Flight && !shape.Supported;
            if (blockedInlets.Count == 0 || !(ground || air) || Math.Abs(choice.To.Y - choice.From.Y) > 3f) return false;
            int heading = Math.Sign(choice.To.X - choice.From.X);
            if (heading == 0) return false;
            foreach (var inlet in blockedInlets)
            {
                var sweep = inlet.Sweep;
                if (ground != inlet.Shape.Supported || Math.Sign(sweep.To.X - sweep.From.X) != heading ||
                    Math.Abs(choice.From.Y - sweep.From.Y) > 2f || Math.Abs(choice.From.X - sweep.From.X) > 5f ||
                    (choice.To.X - inlet.Limit) * heading <= .05f || inlet.Epoch != world.Epoch || !inlet.Shape.SameShape(shape)) continue;
                // The native contact occupies the same first part of this
                // sweep. A label or a graph node rounding cannot reopen it;
                // a new height, direction, shape, or affected tile may.
                if (inlet.Terrain == EdgeVersion(sweep, sweep.From, shape)) return true;
            }
            return false;
        }

        internal bool HasRejectedLaunchNearby(Vector2 feet)
        {
            foreach (var failure in failures)
                if (failure.Until > clock && failure.Geometric && failure.Edge.Kind == NavigationAction.Jump &&
                    Vector2.DistanceSquared(feet, failure.Edge.From) <= 18f * 18f &&
                    failure.Capabilities.SameFailureConditions(capabilities, failure.Edge.Kind) &&
                    failure.Revision == EdgeVersion(failure.Edge, failure.Contact, capabilities)) return true;
            return false;
        }

        internal bool HasRejectedDescentNearby(Vector2 feet)
        {
            foreach (var failure in failures)
                if (failure.Until > clock && failure.Geometric &&
                    (failure.Edge.Kind == NavigationAction.PlatformDrop || failure.Edge.Kind == NavigationAction.Drop) &&
                    Vector2.DistanceSquared(feet, failure.Edge.From) <= 18f * 18f &&
                    failure.Capabilities.SameFailureConditions(capabilities, failure.Edge.Kind) &&
                    failure.Revision == EdgeVersion(failure.Edge, failure.Contact, capabilities)) return true;
            return false;
        }

        private void Prepare(Vector2 feet, NavigationBudget budget)
        {
            if (awaitingFacilityLanding)
            {
                if (!capabilities.Supported && corridorIndex < corridor.Count &&
                    Vector2.DistanceSquared(feet, corridor[corridorIndex].From) <= 50f * 50f) return;
                awaitingFacilityLanding = false;
            }
            if (offered && !issued && Vector2.DistanceSquared(feet, offer.From) > 42f * 42f)
            {
                offered = verifying = false;
                cursor = corridorIndex;
            }
            if (offered || corridorIndex == corridor.Count) return;
            while (corridorIndex < corridor.Count && AlreadyAtWalkExit(feet, corridor[corridorIndex]))
            {
                corridorIndex++;
                cursor = corridorIndex;
            }
            ObserveCompletedStages();
            if (corridorIndex == corridor.Count)
            {
                ClearCorridor();
                return;
            }
            if (!verifying)
            {
                // Reconnect across an equivalent supported run. The first
                // unconsumed traversal or facility owns its receiving side;
                // straight clearance to a later pose cannot replace it.
                int limit = Math.Min(corridor.Count - 1, corridorIndex + 8);
                for (int index = corridorIndex; index < limit; index++)
                    if (!OrdinaryRun(corridor[index])) { limit = index; break; }
                while (cursor <= limit && budget.TryExpand())
                {
                    int index = limit - (cursor - corridorIndex);
                    var edge = corridor[index];
                    traversal.Begin(capabilities, budget);
                    bool attached = traversal.CanAttach(feet, edge, out var joined);
                    if (traversal.Pending) return;
                    cursor++;
                    missingAttachment = missingAttachment ?? traversal.UnknownCell;
                    if (!attached || IsRejected(edge) || IsRejected(joined)) continue;
                    checking = joined;
                    checkIndex = checkEnd = index;
                    if (!skipFlightMerge) MergeVerticalFlight();
                    if (checkEnd != checkIndex && IsRejected(checking))
                    {
                        checking = joined;
                        checkEnd = checkIndex;
                    }
                    verificationIndex = 0;
                    verificationChanged = false;
                    verifying = true;
                    break;
                }
                if (!verifying)
                {
                    if (cursor > limit)
                    {
                        if (missingAttachment.HasValue)
                        {
                            AwaitingCell = missingAttachment;
                            missingAttachment = null;
                            cursor = corridorIndex;
                            return;
                        }
                        // Preserve the disqualification at the measured
                        // inlet. A different contact can still use this edge.
                        RememberFailure(corridor[corridorIndex], feet, 240, true, false, attachment: true);
                    }
                    return;
                }
            }

            // The base game has no complete tile-mutation event. Before a
            // route is offered, recheck its finite local envelope against the
            // real loaded tiles. Motion separately owns the actual sweep.
            var margin = new Vector2(capabilities.Width / 2f + 16f, capabilities.Height + 16f);
            Point first = NavigationTraversal.CellAt(Vector2.Min(checking.From, checking.To) - margin);
            Point last = NavigationTraversal.CellAt(Vector2.Max(checking.From, checking.To) + margin);
            if (checking.Kind == NavigationAction.Facility)
            {
                first = NavigationTraversal.CellAt(checking.From - margin);
                last = NavigationTraversal.CellAt(checking.From + margin);
            }
            int width = last.X - first.X + 1;
            int cells = width * (last.Y - first.Y + 1);
            while (verificationIndex < cells)
            {
                var point = new Point(first.X + verificationIndex % width, first.Y + verificationIndex / width);
                bool verified = corridorReads != null && corridorReads.TryExpectedCell(point, out var expected)
                    ? world.TryVerifyObservedCell(point, expected, budget, out bool changed)
                    : world.TryVerify(point, budget, out changed);
                if (!verified) return;
                verificationIndex++;
                if (!changed) continue;
                if (checking.Kind == NavigationAction.Jump && checking.Detail == NavigationTraversalDetail.None)
                {
                    float halfWidth = capabilities.Width * .5f;
                    float left = Math.Min(feet.X, Math.Min(checking.From.X, checking.To.X)) - halfWidth;
                    float right = Math.Max(feet.X, Math.Max(checking.From.X, checking.To.X)) + halfWidth;
                    // The scan includes side padding. The normal jump's
                    // native arc still checks excursions into it from the
                    // actual pose and velocity. Running jumps keep runway checks.
                    if ((point.X + 1) * 16f <= left || point.X * 16f >= right)
                    {
                        if (query != null && !query.Valid) query = null;
                        continue;
                    }
                }
                verificationChanged = true;
            }
            // A multi-tile edit can change several cached cells at once.
            // Finish the bounded scan across slices before planning anew.
            // The stale edge stays unoffered during the entire scan.
            if (verificationChanged)
            {
                ClearCorridor();
                query = null;
                return;
            }
            traversal.Begin(capabilities, budget);
            var checkedMotion = traversal.BindDropPolicy(checking);
            if (traversal.Pending) return;
            offer = checkedMotion;
            offerIndex = checkIndex;
            offerEnd = checkEnd;
            connector = !checking.SameEdge(corridor[checkIndex]) && checking.To == corridor[checkIndex].From;
            verifying = false;
            offered = true;
        }

        private void MergeVerticalFlight()
        {
            if (checking.Kind != NavigationAction.Flight || checking.Detail != NavigationTraversalDetail.None ||
                checking.Irreversible || Math.Abs(checking.To.X - checking.From.X) > 2f ||
                (checking.To.Y - checking.From.Y) * capabilities.Gravity >= -12f) return;
            // A straight known shaft can keep one set of flight controls
            // instead of slowing at every coarse air label. This is still
            // one bounded native refinement to a local viable endpoint.
            while (checkEnd + 1 < corridor.Count)
            {
                var next = corridor[checkEnd + 1];
                if (next.Kind != NavigationAction.Flight || next.Detail != NavigationTraversalDetail.None ||
                    next.Irreversible || next.From != checking.To || Math.Abs(next.To.X - checking.From.X) > 2f ||
                    (next.To.Y - next.From.Y) * capabilities.Gravity >= -8f ||
                    Math.Abs(next.To.Y - checking.From.Y) > 112f ||
                    !traversal.KnownClear(checking.From, next.To, capabilities.Gravity, capabilities.ActiveMount, 3,
                        checking.MountChoice)) return;
                checking = new NavigationTransition(NavigationAction.Flight, checking.From, next.To, checking.MountChoice,
                    checking.EntryTile, next.ExitTile, world.Revision);
                checkEnd++;
            }
        }

        private bool AlreadyAtWalkExit(Vector2 feet, NavigationTransition edge) =>
            capabilities.Supported && OrdinaryRun(edge) &&
            Math.Abs(feet.X - edge.To.X) <= 3f && Math.Abs(feet.Y - edge.To.Y) <= 13f;

        private static bool OrdinaryRun(NavigationTransition edge) =>
            (edge.Kind == NavigationAction.Walk || edge.Kind == NavigationAction.Dash) && edge.Detail == NavigationTraversalDetail.None;

        private void ClearCorridor()
        {
            corridorReads = null;
            missingAttachment = null;
            corridor.Clear();
            corridorFrontier = null;
            stageEnds.Clear();
            stageIndex = 0;
            lastTraversal = -1;
            corridorIndex = cursor = 0;
            offered = issued = committed = verifying = false;
            skipFlightMerge = false;
            localPreparation = false;
            changedJumpContact = false;
            awaitingFacilityLanding = false;
            if (Status == NavigationQueryStatus.ReadyPrefix) Status = NavigationQueryStatus.PendingBudget;
        }

        private bool SameGoal(NavigationNode previous, NavigationNode current, Vector2? previousPose, Vector2? currentPose)
        {
            if (previous.EqualsRegion(current) && previousPose == currentPose) return true;
            if (previous.Medium != current.Medium || previous.Gravity != current.Gravity) return false;
            if (previous.Medium == NavigationMedium.Air) return traversal.SameAirRegion(previous, current, previousPose, currentPose);
            // A tile-distance comparison would merge positions on the
            // opposite sides of a wall or above/below distinct platforms.
            return traversal.SameGroundRegion(previous, current, previousPose, currentPose);
        }

        private bool ObsoleteGoal(NavigationNode previous, NavigationNode current, Vector2? previousPose, Vector2? currentPose)
        {
            if (previous.Gravity != current.Gravity || previous.Medium != current.Medium) return true;
            // Nearby separated floors can be distinguished from gradual
            // slopes. Horizontal pursuit and open-air travel keep the search
            // as the owner moves beyond the original terminal envelope.
            return current.Grounded && (Math.Abs(previous.Cell.Y - current.Cell.Y) > 1 ||
                    Math.Abs(previous.Cell.X - current.Cell.X) > 4) &&
                Math.Abs(previous.Cell.X - current.Cell.X) <= 18 &&
                !SameGoal(previous, current, previousPose, currentPose) && !traversal.Pending && !traversal.Unknown;
        }

        internal static bool SameFailure(NavigationTransition a, NavigationTransition b) =>
            a.Kind == b.Kind && (a.Detail == b.Detail || a.Kind == NavigationAction.PlatformDrop &&
                a.Detail != NavigationTraversalDetail.AirborneDescent && b.Detail != NavigationTraversalDetail.AirborneDescent) &&
            a.RailFrame == b.RailFrame && a.RailDirection == b.RailDirection &&
            a.RailEntryFrame == b.RailEntryFrame && a.MountChoice.Equals(b.MountChoice) &&
            a.EntryTile == b.EntryTile && a.ExitTile == b.ExitTile &&
            NavigationTraversal.CellAt(a.From) == NavigationTraversal.CellAt(b.From) &&
            NavigationTraversal.CellAt(a.To) == NavigationTraversal.CellAt(b.To) &&
            Math.Abs(a.From.X - b.From.X) <= 3f && Math.Abs(a.To.X - b.To.X) <= 3f &&
            Math.Sign(a.To.X - a.From.X) == Math.Sign(b.To.X - b.From.X);

        private int EdgeVersion(NavigationTransition edge, Vector2 contact, NavigationCapabilities body)
        {
            int revision = unchecked(world.EditVersion(edge.EntryTile) * 397 ^ world.EditVersion(edge.ExitTile));
            var margin = new Vector2(body.Width * .5f + 16f, body.Height + 16f);
            var end = edge.Kind == NavigationAction.Facility ? edge.From : edge.To;
            var first = NavigationTraversal.CellAt(Vector2.Min(contact, Vector2.Min(edge.From, end)) - margin);
            var last = NavigationTraversal.CellAt(Vector2.Max(contact, Vector2.Max(edge.From, end)) + margin);
            // A head-height edit can open the inlet without changing the
            // ground chunk. Include the consulted chunks around the body.
            int size = NavigationWorld.ChunkSize;
            for (int y = first.Y / size; y <= last.Y / size; y++)
                for (int x = first.X / size; x <= last.X / size; x++)
                {
                    revision = unchecked(revision * 397 ^ world.EditVersion(new Point(x * size, y * size)));
                }
            return revision;
        }

        private bool WaitingFailuresCurrent(NavigationCapabilities current)
        {
            foreach (var failure in failures)
            {
                var kind = failure.Edge.Kind;
                if (failure.Until > clock && waitingCaps.SameFailureConditions(failure.Capabilities, kind) &&
                    !waitingCaps.SameFailureConditions(current, kind)) return false;
            }
            return true;
        }

        private static bool SameFacilities(IReadOnlyList<NavigationTransition> old, IReadOnlyList<NavigationTransition> current)
        {
            if (old.Count != (current?.Count ?? 0)) return false;
            for (int i = 0; i < old.Count; i++)
            {
                if (!old[i].SameEdge(current[i])) return false;
            }
            return true;
        }
    }
}
