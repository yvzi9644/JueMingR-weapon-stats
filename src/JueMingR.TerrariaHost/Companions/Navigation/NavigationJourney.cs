using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    // The live destination outlives the local searches used to connect
    // witnessed regions. Each attachment is independently routed and
    // refined using this body's geometry and abilities.
    internal sealed class NavigationJourney
    {
        internal readonly struct TrailStage
        {
            internal readonly Vector2 Feet;
            internal readonly bool Grounded, SurfaceTransport;

            internal TrailStage(CompanionOwnerTrail.Sample witness)
            {
                Feet = witness.Feet;
                Grounded = (witness.Mode & CompanionOwnerTrail.Contact.Supported) != 0;
                SurfaceTransport = (witness.Mode & (CompanionOwnerTrail.Contact.Wet |
                    CompanionOwnerTrail.Contact.Rope | CompanionOwnerTrail.Contact.Rail)) != 0;
            }

            internal TrailStage(Vector2 feet)
            {
                Feet = feet;
                Grounded = true;
                SurfaceTransport = false;
            }
        }

        private readonly Dictionary<long, int> rejected = new Dictionary<long, int>();
        private readonly Predicate<CompanionOwnerTrail.Sample> canTry;
        private CompanionOwnerTrail.Sample current;
        private Vector2? alternate;
        private NavigationWorld world;
        private long passed, consideredAt;
        private uint reconsiderAt;
        private long departureConsideredAt = -1;
        private uint departureReconsiderAt;

        internal NavigationJourney() => canTry = CanTry;

        internal bool HasStage => current.Sequence != 0 || alternate.HasValue;
        internal long PassedWitness => passed;
        internal long ActiveWitness => current.Sequence;

        internal bool TryGetStage(out TrailStage stage)
        {
            stage = alternate.HasValue ? new TrailStage(alternate.Value) : new TrailStage(current);
            return HasStage;
        }

        internal void Reset()
        {
            current = default;
            alternate = null;
            passed = consideredAt = 0;
            reconsiderAt = 0;
            departureConsideredAt = -1;
            departureReconsiderAt = 0;
            rejected.Clear();
        }

        internal bool ConsiderDeparture(CompanionOwnerTrail trail, NavigationWorld terrain, Vector2 feet, Vector2 goal,
            float gravity, uint now)
        {
            if (trail == null || HasStage || Math.Abs(feet.Y - goal.Y) < 48f ||
                Vector2.DistanceSquared(feet, goal) < 220f * 220f ||
                departureConsideredAt == trail.Latest && unchecked((int)(now - departureReconsiderAt)) < 0) return false;
            world = terrain;
            departureConsideredAt = trail.Latest;
            departureReconsiderAt = now + 60;
            return trail.TryConnection(feet, goal, gravity, passed, true, now, canTry, out current);
        }

        internal void ObservePassage(Vector2 feet, bool supported, CompanionMobilitySnapshot state)
        {
            if (current.Sequence <= passed || !CompanionMotionAction.Near(feet, current.Feet, 13f, 7f)) return;
            const CompanionOwnerTrail.Contact groundContact = CompanionOwnerTrail.Contact.Supported | CompanionOwnerTrail.Contact.Door;
            bool contact = supported && (current.Mode & groundContact) != 0 ||
                state.Wet && (current.Mode & CompanionOwnerTrail.Contact.Wet) != 0 ||
                state.Pulley && (current.Mode & CompanionOwnerTrail.Contact.Rope) != 0 ||
                state.Track && (current.Mode & CompanionOwnerTrail.Contact.Rail) != 0;
            if (contact) passed = current.Sequence;
        }

        internal bool Advance(CompanionOwnerTrail trail, NavigationWorld terrain, NavigationRoute route,
            Vector2 from, Vector2 destination, float gravity, uint now, bool reached, bool noUsefulControl,
            NavigationBudget budget, bool pendingApproach = false)
        {
            world = terrain;
            var status = route.Status;
            bool settled = status == NavigationQueryStatus.NoRouteInKnownGraph && !route.RetryingActions;
            bool capacityLimited = status == NavigationQueryStatus.NeedsMoreRegion;
            bool stageExhausted = settled || capacityLimited && route.CorridorLength == 0;
            if (alternate.HasValue)
            {
                if (!reached && !stageExhausted) return false;
                alternate = null;
                if (reached) return true;
                if (route.TryTakeAlternative(from, budget, out var further)) alternate = further;
                return true;
            }
            bool removed = false;
            if (current.Sequence != 0)
            {
                if (current.Gravity != gravity) { Reset(); return true; }
                reached |= passed == current.Sequence;
                if (!reached && !stageExhausted) return false;
                if (reached) passed = current.Sequence;
                else
                {
                    if (rejected.Count >= 128) rejected.Clear();
                    rejected[current.Sequence] = EvidenceRevision(current);
                }
                current = default;
                removed = true;
            }
            // A fast safe live control prefix can still work when the local
            // graph's coarse media cannot describe it, such as water walking.
            // While a body is failing to change floor, the observed departure
            // is useful before OPEN exhausts. The new query still proves the
            // entire attachment with this body's dimensions and abilities.
            bool recentDescent = trail != null && (destination.Y - from.Y) * gravity >= 48f &&
                status == NavigationQueryStatus.PendingBudget;
            bool ascent = pendingApproach && trail != null && (from.Y - destination.Y) * gravity >= 48f;
            bool needsConnection = route.CorridorLength == 0 &&
                (noUsefulControl && (settled || capacityLimited || recentDescent) || ascent && pendingApproach);
            if (!removed && !needsConnection) return false;
            if ((settled || capacityLimited) && route.TryTakeAlternative(from, budget, out var replacement))
            {
                alternate = replacement;
                return true;
            }
            if (trail == null) return removed;
            if (!removed && consideredAt == trail.Latest && unchecked((int)(now - reconsiderAt)) < 0) return false;
            consideredAt = trail.Latest;
            reconsiderAt = now + 60;
            if (trail.TryConnection(from, destination, gravity, passed, !settled && !ascent, now, canTry, out current,
                recentDeparture: !settled, approachBand: ascent)) return true;
            // At the end of the witnessed segment, try the live destination
            // again. A teleport has already retired this segment upstream.
            return removed;
        }

        private bool CanTry(CompanionOwnerTrail.Sample witness) =>
            !rejected.TryGetValue(witness.Sequence, out int revision) || EvidenceRevision(witness) != revision;

        private int EvidenceRevision(CompanionOwnerTrail.Sample witness)
        {
            Point cell = NavigationTraversal.CellAt(witness.Feet);
            return unchecked(world.EditVersion(cell) * 397 ^ world.EditVersion(new Point(cell.X, cell.Y - 3)));
        }
    }
}
