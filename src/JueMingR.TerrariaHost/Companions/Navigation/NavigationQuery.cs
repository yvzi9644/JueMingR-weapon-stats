using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed class NavigationReadSet
    {
        private readonly NavigationWorld world;
        private readonly Dictionary<Point, int> chunks = new Dictionary<Point, int>();
        private readonly Dictionary<Point, NavigationCell> observed = new Dictionary<Point, NavigationCell>();
        private readonly List<Point> observedOrder = new List<Point>();
        private readonly HashSet<Point> unknownAreas = new HashSet<Point>();
        private readonly List<Point> unknownTiles = new List<Point>();
        private int checkedRevision;
        private int probeCell, probeUnknown;
        private bool changed;
        internal Point? UnknownCell
        {
            get
            {
                for (int i = 0; i < unknownTiles.Count; i++)
                {
                    var cell = unknownTiles[(probeUnknown + i) % unknownTiles.Count];
                    if (!world.HasNativeCell(cell)) return cell;
                }
                return null;
            }
        }

        internal NavigationReadSet(NavigationWorld world)
        {
            this.world = world;
            checkedRevision = world.EditRevision;
        }

        internal void Record(Point cell)
        {
            if (!world.TryEditVersion(cell, out Point chunk, out int version) ||
                !world.TryObservedCell(cell, out var snapshot) || !snapshot.Known) return;
            RecordObserved(cell, chunk, version, snapshot);
        }

        internal void RecordObserved(Point cell, Point chunk, int version, NavigationCell snapshot)
        {
            if (!chunks.TryGetValue(chunk, out int previous))
                chunks.Add(chunk, version);
            else changed |= previous != version;
            if (observed.TryGetValue(cell, out var prior))
                changed |= !prior.Equals(snapshot);
            else
            {
                observed.Add(cell, snapshot);
                observedOrder.Add(cell);
            }
        }

        internal void RecordUnknown(Point cell)
        {
            if (!NavigationWorld.InWorld(cell)) return;
            Point area = Main.netMode == 1 ?
                new Point(Netplay.GetSectionX(cell.X), Netplay.GetSectionY(cell.Y)) :
                new Point(cell.X / NavigationWorld.ChunkSize, cell.Y / NavigationWorld.ChunkSize);
            if (unknownAreas.Add(area)) unknownTiles.Add(cell);
        }

        internal bool ProbeChange(NavigationBudget budget, int maxProbes = 12)
        {
            if (!Current()) return true;
            // Synchronization belongs to the original section manager, not
            // to a resident geometry chunk. Keep checking the actual
            // outstanding frontier even when another body evicts its chunk.
            int unknownProbes = Math.Min(maxProbes / 2, unknownTiles.Count);
            for (int i = 0; i < unknownProbes && budget.TryTiles(); i++)
            {
                Point unresolved = unknownTiles[probeUnknown];
                probeUnknown = (probeUnknown + 1) % unknownTiles.Count;
                maxProbes--;
                if (world.HasNativeCell(unresolved)) return changed = true;
            }
            int probes = Math.Min(maxProbes, observedOrder.Count);
            for (int probe = 0; probe < probes; probe++)
            {
                Point cell = observedOrder[probeCell];
                if (!world.TryVerifyObservedCell(cell, observed[cell], budget, out bool edited)) return false;
                if (edited) return changed = true;
                probeCell = (probeCell + 1) % observedOrder.Count;
            }
            return false;
        }

        internal bool Current()
        {
            if (changed) return false;
            if (checkedRevision == world.EditRevision) return true;
            checkedRevision = world.EditRevision;
            // Geometry readers also keep their original observed cells. A
            // reload preserves edit versions until a bounded probe sees a change.
            foreach (var pair in chunks)
            {
                if (world.EditVersion(pair.Key) != pair.Value)
                {
                    changed = true;
                    return false;
                }
            }
            return true;
        }

        internal bool TryExpectedCell(Point cell, out NavigationCell expected) => observed.TryGetValue(cell, out expected);
    }

    // Goal changes create a fresh OPEN, best labels and parent tree. The
    // shared terrain survives generation changes and never stores CLOSED.
    internal sealed class NavigationQuery
    {
        private const int NodeLimit = 1800;
        private const int LabelLimit = 4200;
        private const int ClosedSummaryLimit = LabelLimit * 3;
#if DEBUG
        // The native fixture can intersect real OPEN with a small page.
        internal static int NodePageOverride = 0;
        internal static int LabelLimitOverride = 0;
        internal static int HardLabelLimitOverride = 0;
#endif

        internal sealed class Label
        {
            internal NavigationNode Node;
            internal Label Parent;
            internal NavigationTransition Edge;
            internal float Cost, Estimate;
            internal int Sequence;
            internal NavigationNode? FacilityExit;
            internal bool UsedPylon;
            internal bool ReversiblePrefix;
            internal bool ReversibleFacilitySuffix;
            internal int Children;
            internal bool Open;
            internal float CheckpointScore;
            internal int RemainingEnergy => Node.Energy;
        }

        internal readonly struct OutletApproach
        {
            internal readonly NavigationNode Node;
            internal readonly NavigationTransition ReceivingEdge;
            internal readonly NavigationReadSet Reads;
            private readonly Label label;

            internal OutletApproach(Label label, NavigationReadSet reads)
            { this.label = label; Node = label.Node; ReceivingEdge = label.Edge; Reads = reads; }

            internal void CopyTail(List<NavigationTransition> destination, int limit)
            {
                destination.Clear();
                for (var parent = label; parent?.Parent != null && destination.Count < limit; parent = parent.Parent)
                    destination.Add(parent.Edge);
                destination.Reverse();
            }
        }

        private sealed class OpenOrder : IComparer<Label>
        {
            internal static readonly OpenOrder Instance = new OpenOrder();
            public int Compare(Label a, Label b)
            {
                int score = (a.Cost + a.Estimate).CompareTo(b.Cost + b.Estimate);
                if (score != 0) return score;
                int heuristic = a.Estimate.CompareTo(b.Estimate);
                if (heuristic != 0) return heuristic;
                return a.Sequence.CompareTo(b.Sequence);
            }
        }

        // A completed expansion remains useful after a physical checkpoint
        // changes the root. It biases scheduling only. The new root can
        // still walk through this state and revalidate all actual edges.
        internal sealed class SearchHistory
        {
            private const int Capacity = 512;
            private readonly Dictionary<(Point, NavigationMedium, int, bool), int> spent =
                new Dictionary<(Point, NavigationMedium, int, bool), int>();
            private readonly Queue<(Point, NavigationMedium, int, bool)> order = new Queue<(Point, NavigationMedium, int, bool)>();

            internal void Record(NavigationNode node, int page)
            {
                var key = (node.Cell, node.Medium, node.Gravity, node.Mounted);
                if (spent.ContainsKey(key)) return;
                if (order.Count == Capacity) spent.Remove(order.Dequeue());
                order.Enqueue(key);
                spent.Add(key, page);
            }

            internal bool Earlier(NavigationNode node, int page) =>
                spent.TryGetValue((node.Cell, node.Medium, node.Gravity, node.Mounted), out int seen) && seen < page;

            internal void Clear()
            {
                spent.Clear();
                order.Clear();
            }
        }

        private readonly SortedSet<Label> open = new SortedSet<Label>(OpenOrder.Instance);
        private readonly SortedSet<Label> ordinaryFrontiers = new SortedSet<Label>(Comparer<Label>.Create((a, b) =>
        {
            int score = a.CheckpointScore.CompareTo(b.CheckpointScore);
            return score != 0 ? score : a.Sequence.CompareTo(b.Sequence);
        }));
        private readonly Dictionary<NavigationNode, List<Label>> labels = new Dictionary<NavigationNode, List<Label>>();
        private readonly List<Label> retained = new List<Label>();
        private readonly Dictionary<(NavigationNode, bool), float> compactClosed =
            new Dictionary<(NavigationNode, bool), float>();
        private readonly NavigationFacilityIndex facilities;
        private readonly List<NavigationTransition> nearbyFacilities = new List<NavigationTransition>();
        private readonly NavigationTraversal traversal;
        private readonly NavigationWorld world;
        private readonly NavigationCapabilities capabilities;
        private readonly NavigationReadSet readSet;
        private readonly Predicate<NavigationNode> alreadyVisited;
        private readonly SearchHistory history;
        private readonly int historyPage;
        private readonly bool continuingCapacity;
        private readonly NavigationAcceptance acceptance;
        private readonly bool requirePylon, preferPylon;
        private Label current, result, bestTerminal, hookApproach;
        private int option, branch, sequence, expanded, nextLabelPage, compactCursor, compacted;
        private bool compacting;
        internal int CompletedNodePages { get; private set; }
        internal int CompletedLabelPages { get; private set; }
        internal int ReclaimedLabels { get; private set; }
        private bool unknown, capacity;
        internal readonly NavigationNode Start, Goal;
        private readonly NavigationNode observedGoal;
        private readonly Vector2? actualStart, actualGoal;
        internal Vector2? StartPose => actualStart;
        internal Vector2? GoalPose => Goal.EqualsRegion(observedGoal) ? actualGoal : null;
        internal bool Valid => readSet.Current();
        internal NavigationReadSet Dependencies => readSet;
        internal NavigationQueryStatus Status { get; private set; }
        internal NavigationNode? FrontierNode => Status == NavigationQueryStatus.NeedsMoreRegion ? result?.Node : null;

        internal NavigationQuery(NavigationTraversal traversal, NavigationCapabilities capabilities,
            NavigationNode start, NavigationNode goal, NavigationFacilityIndex facilities,
            NavigationWorld world, NavigationNode? observedGoal = null,
            Vector2? actualStart = null, Vector2? actualGoal = null, Predicate<NavigationNode> alreadyVisited = null,
            NavigationAcceptance acceptance = default, SearchHistory history = null, int historyPage = 0, bool continuingCapacity = false,
            bool requirePylon = false, bool preferPylon = false)
        {
            this.traversal = traversal;
            this.world = world;
            this.alreadyVisited = alreadyVisited;
            this.acceptance = acceptance;
            this.requirePylon = requirePylon;
            this.preferPylon = preferPylon;
            this.history = history;
            this.historyPage = historyPage;
            this.continuingCapacity = continuingCapacity;
            this.capabilities = capabilities;
            this.facilities = capabilities.Has(NavigationModes.Facility) ? facilities : null;
            readSet = new NavigationReadSet(world);
            Start = start;
            Goal = goal;
            this.observedGoal = observedGoal ?? goal;
            this.actualStart = actualStart;
            this.actualGoal = actualGoal;
            readSet.Record(start.Cell);
            readSet.Record(goal.Cell);
            readSet.Record(this.observedGoal.Cell);
            Add(start, null, default, 0);
            Status = NavigationQueryStatus.PendingBudget;
        }

        internal void Advance(NavigationBudget budget, Predicate<NavigationTransition> rejected)
        {
            if (Status != NavigationQueryStatus.PendingBudget) return;
            int candidates = NavigationTraversal.CandidateCount(capabilities);
            int nodeLimit = NodeLimit, labelLimit = LabelLimit, hardLimit = LabelLimit;
#if DEBUG
            if (NodePageOverride > 0) nodeLimit = NodePageOverride;
            if (LabelLimitOverride > 4) labelLimit = LabelLimitOverride;
            if (HardLabelLimitOverride > 4) hardLimit = HardLabelLimitOverride;
#endif
            if (nextLabelPage == 0) nextLabelPage = labelLimit;
            while (budget.ExpansionsRemaining > 0)
            {
                if (compacting || retained.Count >= hardLimit)
                {
                    if (!compacting && bestTerminal != null)
                    {
                        Finish();
                        return;
                    }
                    if (!compacting && ordinaryFrontiers.Count != 0 && ordinaryFrontiers.Min.ReversibleFacilitySuffix)
                    {
                        // The pylon and a distinct receiving corridor are
                        // already proved. Re-anchor from the real receipt
                        // instead of holding the body on an obsolete floor.
                        capacity = true;
                        Finish();
                        return;
                    }
                    if (!CompactClosed(budget, hardLimit, out bool released)) return;
                    if (!released)
                    {
                        if (current != null)
                        {
                            current.Open = true;
                            open.Add(current);
                            if (CanCheckpoint(current)) ordinaryFrontiers.Add(current);
                        }
                        capacity = true;
                        Finish();
                        return;
                    }
                }
                if (current == null)
                {
                    if (bestTerminal != null && (facilities == null || open.Count == 0 ||
                        (!preferPylon || bestTerminal.UsedPylon) && open.Min.Cost + open.Min.Estimate >= bestTerminal.Cost))
                    {
                        result = bestTerminal;
                        Status = NavigationQueryStatus.ReadyPrefix;
                        return;
                    }
                    if (open.Count == 0)
                    {
                        capacity = open.Count != 0;
                        Finish();
                        return;
                    }
                    // The expansion page is a scheduling limit. The hard
                    // label limit owns memory. Keep the original frontier,
                    // contact states and parent chains across node pages.
                    if (expanded >= nodeLimit || sequence >= nextLabelPage)
                    {
                        if (sequence >= nextLabelPage) CompletedLabelPages++;
                        expanded = 0;
                        nextLabelPage = sequence + labelLimit;
                        CompletedNodePages++;
                        return;
                    }
                    current = open.Min;
                    open.Remove(current);
                    current.Open = false;
                    ordinaryFrontiers.Remove(current);
                    facilities?.ReadNearby(CoarseFeet(current.Node), nearbyFacilities);
                    option = -1;
                    branch = NavigationTraversal.FirstBranch;
                    expanded++;
                    budget.RecordExpansion();
                }
                int count = candidates + nearbyFacilities.Count;
                traversal.Begin(capabilities, budget, readSet);
                if (option < 0)
                {
                    budget.TryExpand();
                    bool projected = !Goal.EqualsRegion(observedGoal);
                    var goalFeet = projected ? traversal.Feet(Goal) : actualGoal ?? traversal.Feet(Goal);
                    // Only the navigator knows whether its live body is
                    // already in follow range. The root has no action to offer.
                    bool canFinish = !requirePylon || current.UsedPylon;
                    bool accepted = canFinish && current.Parent != null &&
                        (traversal.GoalEndpoint(current.Node, Goal, goalFeet, acceptance) ||
                        projected && traversal.GoalEndpoint(current.Node, observedGoal, actualGoal ?? traversal.Feet(observedGoal), acceptance));
                    if (traversal.Pending) return;
                    unknown |= traversal.Unknown;
                    if (accepted)
                    {
                        RememberTerminal(current);
                        if (facilities == null) { Finish(); return; }
                        // Other incoming labels may be cheaper, but routes
                        // continuing from this accepted pose cannot be.
                        FinishExpansion();
                        continue;
                    }
                    // The connected part of the destination support band is
                    // an ordinary graph edge. Publishing its label avoids
                    // expanding every interior point on a traversable run.
                    bool linked = traversal.GroundGoalLink(current.Node, Goal, out var goalNode,
                        out var groundEdge, out float groundCost, current.Parent == null ? actualStart : null, goalFeet);
                    if (traversal.Pending) return;
                    unknown |= traversal.Unknown;
                    if (canFinish && linked && !rejected(groundEdge))
                    {
                        // The precise last step can share a coarse label
                        // with its parent. Do not let label dominance erase it.
                        RememberTerminal(new Label { Node = goalNode, Parent = current, Edge = groundEdge,
                            Cost = current.Cost + TravelCost(groundEdge, groundCost), UsedPylon = current.UsedPylon });
                        if (facilities == null) { Finish(); return; }
                    }
                    option = 0;
                    continue;
                }
                int facilityCount = nearbyFacilities.Count;
                int movementOption = option - facilityCount;
                if (movementOption >= 0 && !traversal.IsApplicable(current.Node, movementOption))
                {
                    if (++option == count) FinishExpansion();
                    continue;
                }
                budget.TryExpand();
                budget.RecordCandidate();
                bool offered = movementOption < 0
                    ? TryFacility(current.Node, option, out var destination, out var edge, out var cost)
                    : traversal.OfferNext(current.Node, movementOption, ref branch, out destination, out edge, out cost);
                if (traversal.Pending) return;
                unknown |= traversal.Unknown;
                if (offered && !rejected(edge)) Add(destination, current, edge, current.Cost + TravelCost(edge, cost));
                bool currentHasWork = branch != NavigationTraversal.FirstBranch || ++option != count;
                if (!currentHasWork) FinishExpansion();
            }
        }

        private void FinishExpansion()
        {
            history?.Record(current.Node, historyPage);
            current = null;
        }

        private void RememberTerminal(Label terminal)
        {
            if (bestTerminal == null || preferPylon && terminal.UsedPylon && !bestTerminal.UsedPylon ||
                (!preferPylon || terminal.UsedPylon == bestTerminal.UsedPylon) && terminal.Cost < bestTerminal.Cost)
                bestTerminal = terminal;
        }

        private bool CompactClosed(NavigationBudget budget, int hardLimit, out bool released)
        {
            released = false;
            if (!compacting)
            {
                compacting = true;
                compactCursor = compacted = 0;
            }
            // Only graph labels which have no way to contribute another
            // edge or serve a live prefix can retire. Keep their exact
            // oriented state/energy and cheapest explored cost in a compact
            // summary. This loop owns part of the normal query slice.
            while (compactCursor < retained.Count && compacted < Math.Max(1, hardLimit / 8))
            {
                if (!budget.TryExpand()) return false;
                var label = retained[compactCursor];
                if (label.Open || label.Children != 0 || ReferenceEquals(label, current) ||
                    ReferenceEquals(label, bestTerminal) || ReferenceEquals(label, bestTerminal?.Parent) ||
                    ReferenceEquals(label, hookApproach))
                {
                    compactCursor++;
                    continue;
                }
                var key = (label.Node, (requirePylon || preferPylon) && label.UsedPylon);
                if (compactClosed.TryGetValue(key, out float previous))
                    compactClosed[key] = Math.Min(previous, label.Cost);
                else if (compactClosed.Count < ClosedSummaryLimit)
                    compactClosed.Add(key, label.Cost);
                else break;
                if (labels.TryGetValue(Portal(label.Node), out var peers))
                {
                    peers.Remove(label);
                    if (peers.Count == 0) labels.Remove(Portal(label.Node));
                }
                if (label.Parent != null) label.Parent.Children--;
                int last = retained.Count - 1;
                retained[compactCursor] = retained[last];
                retained.RemoveAt(last);
                compacted++;
            }
            released = compacted != 0;
            ReclaimedLabels += compacted;
            compacting = false;
            return true;
        }

        internal void CopyCorridor(List<NavigationTransition> corridor)
        {
            corridor.Clear();
            for (var label = result; label?.Parent != null; label = label.Parent)
                corridor.Add(label.Edge);
            corridor.Reverse();
        }

        internal void CopyFrontierAlternatives(List<OutletApproach> alternatives)
        {
            alternatives.Clear();
            if (Status != NavigationQueryStatus.NeedsMoreRegion || result == null) return;
            var regions = new HashSet<NavigationRegion>();
            regions.Add(new NavigationRegion(world, result.Node));
            int scanned = 0;
            foreach (var label in ordinaryFrontiers)
            {
                if (++scanned > 32) break;
                if (label.Parent == null || label.FacilityExit.HasValue || !label.Node.Grounded ||
                    alreadyVisited?.Invoke(label.Node) == true || !regions.Add(new NavigationRegion(world, label.Node))) continue;
                alternatives.Add(new OutletApproach(label, readSet));
                if (alternatives.Count == 16) break;
            }
        }

        private static NavigationNode Portal(NavigationNode node) =>
            new NavigationNode(node.Cell, node.Medium, node.Gravity, node.Mounted, 0,
                node.MountMode, node.RailFrame, node.OffsetX, node.MountChoice, node.OffsetY);

        private Label Add(NavigationNode node, Label parent, NavigationTransition edge, float cost)
        {
            // Only equal portal/body-mode envelopes are comparable. A lower
            // cost with less flight time cannot dominate an otherwise legal label.
            var portal = Portal(node);
            bool usedPylon = edge.Detail == NavigationTraversalDetail.Pylon || parent?.UsedPylon == true;
            if (compactClosed.TryGetValue((node, (requirePylon || preferPylon) && usedPylon), out float visitedCost) && visitedCost <= cost)
                return null;
            if (!labels.TryGetValue(portal, out var peers))
            {
                peers = new List<Label>(1);
                labels.Add(portal, peers);
            }
            NavigationNode? facilityExit = edge.Kind == NavigationAction.Facility ? node : parent?.FacilityExit;
            bool crossedFacility = facilityExit.HasValue;
            for (int i = peers.Count - 1; i >= 0; i--)
            {
                var peer = peers[i];
                if ((requirePylon || preferPylon) && peer.UsedPylon != usedPylon) continue;
                if (peer.Cost <= cost && peer.RemainingEnergy >= node.Energy && (!peer.FacilityExit.HasValue || crossedFacility)) return peer;
                if (cost <= peer.Cost && node.Energy >= peer.RemainingEnergy && (!crossedFacility || peer.FacilityExit.HasValue))
                {
                    open.Remove(peer);
                    peer.Open = false;
                    ordinaryFrontiers.Remove(peer);
                    peers.RemoveAt(i);
                }
            }
            float distance = GoalDistance(node);
            bool reversibleLeg = parent != null && edge.Kind == NavigationAction.Walk && node.Grounded &&
                parent.Node.Grounded && Math.Abs(edge.To.Y - edge.From.Y) <= 16f;
            var label = new Label
            {
                Node = node, Parent = parent, Edge = edge, Cost = cost,
                Estimate = Estimate(node, distance) + EarlierExpansionPenalty(node),
                // At a memory handoff, keep physical progress across a
                // real unexplored boundary. Remaining closeness is only a
                // secondary rank after the owned approach length.
                CheckpointScore = distance * .25f + cost * .15f - Distance(node, Start),
                FacilityExit = facilityExit,
                UsedPylon = usedPylon,
                Open = true,
                ReversiblePrefix = parent == null || parent.ReversiblePrefix && reversibleLeg,
                ReversibleFacilitySuffix = edge.Kind == NavigationAction.Facility && parent?.ReversiblePrefix == true && node.Grounded ||
                    parent?.ReversibleFacilitySuffix == true && reversibleLeg,
                Sequence = sequence++
            };
            peers.Add(label);
            retained.Add(label);
            if (parent != null) parent.Children++;
            open.Add(label);
            // A grounded exit is independently useful when this body can
            // survive reaching it. Native refinement owns that life proof.
            bool decisionBoundary = !edge.Irreversible || node.Grounded;
            bool unvisitedBoundary = parent != null && decisionBoundary && alreadyVisited?.Invoke(node) != true;
            if (CanCheckpoint(label)) ordinaryFrontiers.Add(label);
            if (unvisitedBoundary && edge.Kind == NavigationAction.Hook &&
                Math.Abs(node.Cell.X - observedGoal.Cell.X) <= 1 &&
                (node.Cell.Y - observedGoal.Cell.Y) * node.Gravity > 0 &&
                (parent.Node.Cell.Y - node.Cell.Y) * node.Gravity >= 2 &&
                (hookApproach == null || FrontierScore(label) < FrontierScore(hookApproach)))
                hookApproach = label;
            return label;
        }

        // OPEN alone proves neither a continuation nor a way back. Limit a
        // capacity waypoint to reversible floor travel or a separately
        // qualified facility with a connected floor well past its exit.
        private bool CanCheckpoint(Label label) => label.Parent != null &&
            (label.ReversiblePrefix && Distance(label.Node, Start) >= 3f ||
                label.ReversibleFacilitySuffix && label.FacilityExit is NavigationNode exit && Distance(label.Node, exit) >= 5f) &&
            alreadyVisited?.Invoke(label.Node) != true &&
            (!continuingCapacity || history?.Earlier(label.Node, historyPage) != true);

        private float FrontierScore(Label label) => GoalDistance(label.Node) + label.Cost * .25f;

        private float EarlierExpansionPenalty(NavigationNode node) =>
            continuingCapacity && (history?.Earlier(node, historyPage) == true || alreadyVisited?.Invoke(node) == true) ? 24f : 0f;

        private bool TryFacility(NavigationNode from, int index, out NavigationNode to, out NavigationTransition edge, out float cost)
        {
            edge = nearbyFacilities[index];
            to = default;
            cost = 0;
            var feet = traversal.Feet(from);
            float distance = Vector2.DistanceSquared(feet, edge.From);
            if (distance > 30f * 30f)
            {
                // Link the ordinary supported approach to an already
                // qualified entrance. Its independent facility edge stays
                // in the graph and must still get its own native receipt.
                if (!from.Grounded || distance > 128f * 128f || !KnowsFacilityTile(edge, edge.EntryTile)) return false;
                var entry = traversal.Anchor(edge.From, true);
                return traversal.GroundGoalLink(from, entry, out to, out edge, out cost);
            }
            if (!KnowsFacilityTile(edge, edge.EntryTile) || !KnowsFacilityTile(edge, edge.ExitTile)) return false;
            if (!traversal.KnownClear(feet, edge.From, from.Gravity, from.MountMode, 3, from.MountChoice)) return false;
            bool pylon = edge.Detail == NavigationTraversalDetail.Pylon;
            if (pylon)
            {
                if (!traversal.TryPylonExit(edge.ExitTile, from, out var arrival)) return false;
                edge = new NavigationTransition(edge.Kind, edge.From, arrival, edge.EntryTile, edge.ExitTile,
                    edge.TerrainVersion, edge.Irreversible, edge.Detail, edge.InteractionPosition);
            }
            to = traversal.FacilityExit(edge.To, from, pylon);
            cost = preferPylon && edge.Detail == NavigationTraversalDetail.Pylon
                ? NavigationTransition.PreferredPylonCost : NavigationTransition.FacilityCost;
            return true;
        }

        private bool KnowsFacilityTile(NavigationTransition edge, Point cell)
        {
            if (edge.Detail == NavigationTraversalDetail.Rod || world.HasNativeCell(cell)) return true;
            unknown = true;
            readSet.RecordUnknown(cell);
            return false;
        }

        private float TravelCost(NavigationTransition edge, float cost) =>
            Start.Medium == NavigationMedium.Track && edge.Detail != NavigationTraversalDetail.TrackRide
                ? cost / NavigationRail.RelativeTravelCost : cost;

        private float Estimate(NavigationNode node, float distance)
        {
            if (facilities == null)
            {
                // A stable hover can branch into many equivalent air poses
                // before a safe route bends around a wall. Favor completing
                // one ordinary Follow route sooner. GoalEndpoint and the
                // live edge checks still authorize every movement.
                bool ordinaryHover = acceptance.Kind == NavigationGoalKind.Follow && !requirePylon && !preferPylon &&
                    Start.Medium == NavigationMedium.Air && Start.MountMode == NavigationTraversalDetail.MountFlight &&
                    capabilities.Has(NavigationModes.StableMountHover);
                return Math.Max(0f, distance - 3f) * (ordinaryHover ? 1.75f : 1f);
            }
            // Allow a relaxed suffix of further facilities. Charging only
            // the approach to the first inlet keeps the estimate admissible.
            float first = facilities.DistanceToAnyInletBand(CoarseFeet(node)) / 16f;
            return Math.Max(0f, Math.Min(distance, first + (preferPylon
                ? NavigationTransition.PreferredPylonCost : NavigationTransition.FacilityCost)) - 3f);
        }

        private static Vector2 CoarseFeet(NavigationNode node) =>
            new Vector2(node.Cell.X * 16f + 8f, node.Cell.Y * 16f + 8f);

        private void Finish()
        {
            if (bestTerminal != null)
            {
                result = bestTerminal;
                Status = NavigationQueryStatus.ReadyPrefix;
                return;
            }
            // Only pending approaches can carry a capacity checkpoint.
            // A closer branch already removed from OPEN has no remaining
            // work and must never pull the body into an exhausted pocket.
            Label ordinary = capacity ? ordinaryFrontiers.Min : null;
            // A native hook attachment is a distinct, controllable contact
            // under an elevated goal. Its live release is reconsidered
            // from the measured hang rather than pretending it is a floor.
            result = ordinary ?? (capacity ? null : hookApproach);
            if (result != null)
            {
                Status = NavigationQueryStatus.NeedsMoreRegion;
                return;
            }
            Status = capacity ? NavigationQueryStatus.NeedsMoreRegion : unknown
                ? NavigationQueryStatus.AwaitingWorldData : NavigationQueryStatus.NoRouteInKnownGraph;
        }

        private static float Distance(NavigationNode a, NavigationNode b)
        {
            float dx = a.Cell.X - b.Cell.X, dy = a.Cell.Y - b.Cell.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private float GoalDistance(NavigationNode node) =>
            Math.Min(Distance(node, Goal), Distance(node, observedGoal));
    }
}
