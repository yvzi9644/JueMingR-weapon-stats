using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    // The per-body session chooses one input owner. The shared world and
    // query can progress after the original update even when a prefix is held.
    internal sealed class CompanionNavigator
    {
        private const int StallUpdates = 44;
        private readonly CompanionMotionAction action = new CompanionMotionAction();
        private readonly CompanionActionRefinement refine = new CompanionActionRefinement();
        private readonly List<NavigationTransition> facilities = new List<NavigationTransition>();
        private enum DirectKind { Swim, Walk, Dash, Flight, FlightDash, Dismount, Count }
        private readonly DirectFailure[] directFailures = new DirectFailure[(int)DirectKind.Count];

        private struct DirectFailure
        {
            internal uint Until;
            internal Vector2 Position;
            internal Point Contact;
            internal int Direction, Elevation, Width, Height, Source, FootVersion, ContactVersion;
            internal bool Supported;
        }

        private NavigationWorld world;
        private NavigationRoute route;
        private NavigationRoute persistentRoute, temporaryRoute;
        private readonly NavigationJourney journey = new NavigationJourney();
        private NavigationTransition offered;
        private NavigationTransition? settleDropEntry;
        private Vector2 offeredEntry;
        private CompanionFallRisk.ReleaseCorridor offeredFallRelease;
        private int offeredLifeCost, offeredProtection, activeLifeCost, activeProtection;
        private bool hasOffer, hasTarget, supported, targetChanged, rescuePending, rescuing, offeredFlightLanding;
        private bool offeredLandingRisk, activeLandingRisk;
        private bool actionEmergency, knowsPositionRevision, keepAirContact, hasBlockedRoof, targetAirborne, targetContactKnown;
        private CompanionOwnerTrail observedTrail;
        private Point? ownerContactUnknown;
        private uint nextFacilities, nextRodComparison, pendingSince, nextDashCheck, nextCruiseCheck, nextMountCheck, dashPreparedUntil, lastRescue;
        private bool goalContactProved;
        private Vector2 provedGoalContact;
        private Vector2 target, targetVelocity;
        private Vector2 blockedRoof, blockedRoofGoal;
        private Vector2? offeredFlightTouchdown, activeFlightTouchdown;
        private long actionGeneration, nextAction, bodyGeneration, retiringAction;
        private float spacing, offeredFallOutletX;
        private NavigationAcceptance acceptance;
        private CompanionTravelMethod travelMethod;
        private Guid travelJob;
        private Point? sourcePylon, destinationPylon;
        private Point? receiptSource, receiptDestination;
        private Guid pendingPylonJob;
        private Point? pendingPylonEntry, pendingPylonExit;
        private Guid pylonActionJob, pylonCarryJob;
        private bool persistentPylonAction;
        private bool confirmedPylon, hasTaskTravel;
        internal bool PylonConfirmed => confirmedPylon;
        internal int PylonCandidates { get; private set; }
        private bool RequiresPylon => hasTaskTravel && !TemporaryControl &&
            travelMethod == CompanionTravelMethod.RequirePylon && !confirmedPylon;
        private int previousGravity, trailSegment, previousPositionRevision, pylonCount;
        private NavigationTransition rescue;
        private NavigationTransition suspendedEdge;
        private CompanionMovementDeferral suspendedReason;
        private uint retrySuspendedAt;
        private SmartFallGrapple rescueHook;
        private Vector2 progressBoundary, actionOwnerTarget;
        private int noUsefulProgress, nextStallCheck = StallUpdates;
        private bool hasPersistentGoal, temporaryControl, controlWithheld, resumeDeparturePending;
        private Vector2 persistentGoal;
        private Vector2? offeredTemporaryFeet;
        private float offeredTemporarySpacing;
        private long passageSequence;
        private readonly CompanionDashMotion.Preparation dashPreparation = new CompanionDashMotion.Preparation();
        private CompanionDashMotion.Plan dashPlan;

        internal long ActionId => action.Id;
        internal NavigationAction ActionKind => action.Edge.Kind;
        internal NavigationTransition ActionTransition => action.Edge;
        internal bool ActionCommitted => action.Committed;
        internal CompanionActionOutcome ActionOutcome => action.Outcome;
        // Cancelled commands and new rescue actions cannot inherit the wait
        // for a different action's native receipt or physical handoff.
        internal bool RetiringIntent => retiringAction != 0 && action.Id == retiringAction;
        internal CompanionMovementDeferral LastDeferral => action.Deferral;
        internal NavigationQueryStatus QueryStatus => hasPersistentGoal && ownerContactUnknown.HasValue ?
            NavigationQueryStatus.AwaitingWorldData : persistentRoute?.Status ?? NavigationQueryStatus.Idle;
        internal int QueryGeneration => persistentRoute?.Generation ?? 0;
        internal uint QueryPendingAge => pendingSince == 0 ? 0 : Main.GameUpdateCount - pendingSince;
        internal Vector2 Target => target;
        internal bool Supported => supported;
        internal bool TemporaryControl => temporaryControl || route != persistentRoute;
        internal Point? AwaitingCell => !controlWithheld && hasPersistentGoal ? ownerContactUnknown ?? route?.AwaitingCell : null;
        internal Point? AwaitingRouteCell => !controlWithheld && hasPersistentGoal ? route?.AwaitingCell : null;

        internal bool TemporaryStandpointFailed(Vector2 feet) => temporaryControl && route == temporaryRoute &&
            !controlWithheld && !RetiringIntent && route != null && (route.Status == NavigationQueryStatus.NoRouteInKnownGraph ||
                route.Status == NavigationQueryStatus.NeedsMoreRegion && route.CorridorLength == 0) &&
            !route.RetryingActions && !route.HasAlternative && !route.AwaitingCell.HasValue &&
            Vector2.DistanceSquared(feet, target) <= 1f;

        internal CompanionNavigationProgress ReadTaskProgress(Vector2 feetGoal)
        {
            if (!hasPersistentGoal || Vector2.DistanceSquared(feetGoal, persistentGoal) > .01f)
                return new CompanionNavigationProgress(NavigationQueryStatus.Idle, CompanionNavigationFailureScope.None,
                    CompanionNavigationWait.Planning, feetGoal, 0, passageSequence);
            var status = QueryStatus;
            bool nativeWait = controlWithheld || RetiringIntent ||
                action.Id != 0 && (action.Committed && action.Edge.Kind == NavigationAction.Facility ||
                    action.Deferral != CompanionMovementDeferral.None && action.Deferral != CompanionMovementDeferral.PlanningSlice) ||
                retrySuspendedAt != 0 && unchecked((int)(Main.GameUpdateCount - retrySuspendedAt)) < 0 ||
                status == NavigationQueryStatus.NoRouteInKnownGraph && persistentRoute.RetryingActions;
            var waiting = TemporaryControl ? CompanionNavigationWait.TemporaryControl :
                nativeWait ? CompanionNavigationWait.NativeAction :
                persistentRoute.AwaitingCell.HasValue || status == NavigationQueryStatus.AwaitingWorldData ? CompanionNavigationWait.WorldData :
                status == NavigationQueryStatus.PendingBudget || status == NavigationQueryStatus.NeedsMoreRegion ||
                    status == NavigationQueryStatus.Idle ? CompanionNavigationWait.Planning : CompanionNavigationWait.None;
            var scope = status == NavigationQueryStatus.NoRouteInKnownGraph && persistentRoute.RetryingActions ?
                CompanionNavigationFailureScope.Action :
                status == NavigationQueryStatus.NeedsMoreRegion && waiting == CompanionNavigationWait.Planning &&
                    action.Id == 0 && !journey.HasStage && !persistentRoute.HasAlternative ?
                    CompanionNavigationFailureScope.Standpoint :
                waiting != CompanionNavigationWait.None ? CompanionNavigationFailureScope.None :
                status != NavigationQueryStatus.NoRouteInKnownGraph || action.Id != 0 && !Terminal(action.Outcome) ?
                    CompanionNavigationFailureScope.None :
                RequiresPylon || journey.HasStage || persistentRoute.HasAlternative ?
                    CompanionNavigationFailureScope.Route : CompanionNavigationFailureScope.Standpoint;
            Vector2 stage = persistentRoute.StageTarget ??
                (journey.TryGetStage(out var waypoint) ? waypoint.Feet : persistentGoal);
            return new CompanionNavigationProgress(status, scope, waiting, stage,
                persistentRoute.EvidenceRevision, passageSequence);
        }

        internal bool TaskArrived(Player body, Vector2 goal) => hasTarget && hasPersistentGoal && !TemporaryControl &&
            !journey.HasStage && action.Id == 0 && !RequiresPylon &&
            Vector2.DistanceSquared(persistentGoal, goal) <= .01f &&
            acceptance.ObservesArrival(CompanionNativeContact.Feet(body), goal, body.velocity, supported) &&
            CloseTarget(body, CompanionNativeContact.Feet(body));

        internal Vector2 DeliveredTravelAxis(CompanionMovementDelivery delivery, Vector2 feet)
        {
            // Freeze the physical leg before Observe can retire or advance it.
            // Mounting and changing gravity are preparations, not passage.
            if (action.Id == 0 || action.Id != delivery.ActionId || Terminal(action.Outcome) || delivery.NativeShapeExit)
                return Vector2.Zero;
            var edge = action.Edge;
            Vector2 direction = action.ProgressTarget - feet;
            if (edge.Kind == NavigationAction.Mount || edge.Kind == NavigationAction.Dismount || edge.Kind == NavigationAction.Gravity)
                return Vector2.Zero;
            if (edge.Kind == NavigationAction.Walk || edge.Kind == NavigationAction.Door)
                direction.Y = 0f;
            if (direction.LengthSquared() < 1f) direction = edge.To - edge.From;
            return direction.LengthSquared() >= 1f ? Vector2.Normalize(direction) : Vector2.Zero;
        }

        internal bool WithinOwnerFollowBand(Player body)
        {
            Vector2 feet = CompanionNativeContact.Feet(body);
            if (observedTrail == null || !observedTrail.TryGetCurrent(out var pose)) return false;
            Vector2 goal = CompanionOwnerTrail.FollowFeet(body, pose);
            // CloseTarget can currently describe a weapon or emergency goal.
            // Use the real owner's contact and the same local passage checks.
            bool airborne = CompanionOwnerTrail.FollowInAir(body, pose);
            if (!CompanionMotionAction.Near(feet, goal, ArrivalSpacing(body, 34f, airborne, pose.Velocity.X), 10f)) return false;
            return supported ? CompanionGroundRun.ConnectGroundTarget(body, goal) : NearLine(body, feet, goal, wholeLane: true);
        }

        internal bool HasBoundedFollowWait => RetiringIntent || ownerContactUnknown.HasValue || route?.AwaitingCell != null ||
            action.Id != 0 && (action.Committed || action.Outcome == CompanionActionOutcome.Waiting);

#if DEBUG
        internal long OwnerPassageWitness => journey.PassedWitness;
        internal long ActiveOwnerWitness => journey.ActiveWitness;
        internal int PlannerSlices { get; private set; }
        internal int TileWork { get; private set; }
        internal int ExpansionWork { get; private set; }
        internal int CandidateWork { get; private set; }
        internal int ShapeReadWork { get; private set; }
        internal int AStarWork { get; private set; }
        internal int PredictionWork { get; private set; }
        internal int MovementDeliveries { get; private set; }
        internal int MovementObservations { get; private set; }
        internal int ImmediateContactReads { get; private set; }
        internal int ImmediateContactPredictions { get; private set; }
        internal int ImmediateBrakingTicks { get; private set; }
        internal int RejectedActions { get; private set; }
        internal int FacilityUses { get; private set; }
        internal CompanionMovementDelivery LastMovementDelivery { get; private set; }
#endif

        internal void BindWorld(NavigationWorld current)
        {
            if (ReferenceEquals(current, world)) return;
            world = current;
            route = persistentRoute = new NavigationRoute(world);
            temporaryRoute = null;
            ResetPosition();
        }

        internal void ResetPosition()
        {
            persistentRoute?.Reset();
            temporaryRoute?.Reset();
            facilities.Clear();
            route = persistentRoute;
            journey.Reset();
            hasPersistentGoal = temporaryControl = controlWithheld = resumeDeparturePending = false;
            passageSequence = 0;
            confirmedPylon = false;
            PylonCandidates = 0;
            hasTaskTravel = false;
            travelJob = Guid.Empty;
            travelMethod = CompanionTravelMethod.Automatic;
            sourcePylon = destinationPylon = null;
            receiptSource = receiptDestination = null;
            ownerContactUnknown = null;
            pendingPylonJob = Guid.Empty;
            pendingPylonEntry = pendingPylonExit = null;
            pylonActionJob = pylonCarryJob = Guid.Empty;
            persistentPylonAction = false;
            action.Reset();
            refine.Reset();
            settleDropEntry = null;
            hasOffer = hasTarget = supported = targetChanged = rescuing = rescuePending = false;
            retiringAction = 0;
            Array.Clear(directFailures, 0, directFailures.Length);
            nextFacilities = nextRodComparison = pendingSince = nextDashCheck = nextCruiseCheck = nextMountCheck = dashPreparedUntil = lastRescue = 0;
            dashPreparation.Reset();
            dashPlan = default;
            previousGravity = 0;
            pylonCount = -1;
            knowsPositionRevision = false;
            actionEmergency = false;
            activeLandingRisk = false;
            activeFlightTouchdown = null;
            hasBlockedRoof = false;
            retrySuspendedAt = 0;
            noUsefulProgress = 0;
            nextStallCheck = StallUpdates;
        }

        internal void IntentChanged(CompanionMobilityState native)
        {
            // The target and its segment are published together by Control.
            // A later native owner warp can arrive after Control but before
            // this body's planner slice. Retire that target before any work.
            hasTarget = false;
            hasPersistentGoal = false;
            resumeDeparturePending = false;
            targetChanged = true;
            ClearPrefix();
            persistentRoute?.Reset();
            temporaryRoute?.Reset();
            journey.Reset();
            facilities.Clear();
            pendingSince = nextFacilities = nextRodComparison = dashPreparedUntil = retrySuspendedAt = 0;
            dashPreparation.Reset();
            dashPlan = default;
            // A latched hook already controls the body even after its
            // launch receipt completes. Its next input may release it
            // against the newly published target using the actual hang.
            bool attachedHook = action.Edge.Kind == NavigationAction.Hook && native.Observed.GrappleAttached;
            if (action.Id != 0 && !Terminal(action.Outcome) &&
                (RetiringIntent || action.Committed || attachedHook || action.AwaitingNativeTool(native)))
            {
                retiringAction = action.Id;
                return;
            }
            // An owner warp invalidates the staged entry before the next
            // actual key. A body already airborne finishes its own action.
            action.Reset();
            retiringAction = 0;
        }

        internal bool ObserveOwnerTrail(CompanionOwnerTrail trail, CompanionMobilityState native)
        {
            int segment = trail?.Segment ?? 0;
            bool changed = !ReferenceEquals(trail, observedTrail) || trailSegment != segment;
            if (changed) IntentChanged(native);
            observedTrail = trail;
            trailSegment = segment;
            return changed;
        }

        // A temporary control point uses the same native action owner. The
        // persistent corridor stays bound to its own destination and read set.
        internal void OfferTemporaryControl(Vector2? feet, float spacing)
        {
            offeredTemporaryFeet = feet;
            offeredTemporarySpacing = spacing;
        }

        internal CompanionMobilityFrame Decide(Player body, CompanionMobilityState native, Vector2 feetGoal, Vector2 targetVelocity,
            NavigationAcceptance desired, bool emergency, int threatDirection, bool ownerInAir, bool contactKnown,
            CompanionTravelMethod method, Point? source, Point? destination, Guid job, bool hasTravel, Point? missingSupportCell)
        {
            Vector2? temporaryFeet = offeredTemporaryFeet;
            float temporarySpacing = offeredTemporarySpacing;
            offeredTemporaryFeet = null;
#if DEBUG
            int reads = CompanionNativeContact.Reads, steps = CompanionNativeContact.Predictions, braking = CompanionNativeContact.BrakingTicks;
            try { return DecideIntent(body, native, feetGoal, targetVelocity, desired, emergency, threatDirection, ownerInAir, contactKnown,
                temporaryFeet, temporarySpacing, method, source, destination, job, hasTravel, missingSupportCell); }
            finally
            {
                ImmediateContactReads += CompanionNativeContact.Reads - reads;
                ImmediateContactPredictions += CompanionNativeContact.Predictions - steps;
                ImmediateBrakingTicks += CompanionNativeContact.BrakingTicks - braking;
            }
#else
            return DecideIntent(body, native, feetGoal, targetVelocity, desired, emergency, threatDirection, ownerInAir, contactKnown,
                temporaryFeet, temporarySpacing, method, source, destination, job, hasTravel, missingSupportCell);
#endif
        }

        private CompanionMobilityFrame DecideIntent(Player body, CompanionMobilityState native, Vector2 feetGoal, Vector2 goalVelocity,
            NavigationAcceptance desired, bool emergency, int threatDirection, bool ownerInAir, bool contactKnown,
            Vector2? temporaryFeet, float temporarySpacing, CompanionTravelMethod method, Point? source, Point? destination,
            Guid job, bool hasTravel, Point? missingSupportCell)
        {
            if (native.Generation != bodyGeneration)
            {
                ResetPosition();
                bodyGeneration = native.Generation;
            }
            ownerContactUnknown = missingSupportCell;
            if (knowsPositionRevision && previousPositionRevision != native.PositionRevision)
            {
                // A shared-world decoder can apply a confirmed warp between
                // our native updates. Retire the old input before staging the
                // next frame, allowing only its matching facility receipt.
                if (native.Generation == actionGeneration && action.CompletedFacilityReceipt(native))
                {
#if DEBUG
                    FacilityUses++;
#endif
                    route?.Complete(action.Edge, CompanionNativeContact.Feet(body));
                    ObservePylonReceipt(action.Edge);
                    ReattachAfterFacility();
                }
                else RetireBinding();
                supported = CompanionNativeContact.ObservedSupport(body);
            }
            previousPositionRevision = native.PositionRevision;
            knowsPositionRevision = true;
            if (job != travelJob || hasTravel && (method != travelMethod || source != sourcePylon || destination != destinationPylon))
            {
                // An already delivered tool or irreversible move owns its
                // native receipt. Only the uncommitted route adopts a revision.
                if (!TemporaryControl && action.Id != 0 && !Terminal(action.Outcome) &&
                    (action.Committed || action.AwaitingNativeTool(native)))
                    return DecideCurrent(body, native, target, targetVelocity, acceptance, actionEmergency, 0,
                        targetAirborne, targetContactKnown);
                if (job != travelJob)
                {
                    receiptSource = job != Guid.Empty && pendingPylonJob == job ? pendingPylonEntry : null;
                    receiptDestination = receiptSource.HasValue ? pendingPylonExit : null;
                    if (job != Guid.Empty)
                    {
                        pendingPylonJob = Guid.Empty;
                        pendingPylonEntry = pendingPylonExit = null;
                    }
                }
                travelMethod = method;
                travelJob = job;
                sourcePylon = source;
                destinationPylon = destination;
                confirmedPylon = MatchingPylonReceipt();
                PylonCandidates = 0;
                nextFacilities = nextRodComparison = 0;
                facilities.Clear();
                journey.Reset();
                persistentRoute?.ChangeStage();
                persistentRoute?.SetFacilities(Array.Empty<NavigationTransition>());
                if (!TemporaryControl)
                {
                    action.Reset();
                    ClearPrefix();
                }
                targetChanged = true;
            }
            hasTaskTravel = hasTravel;
            if (hasPersistentGoal && Vector2.DistanceSquared(persistentGoal, feetGoal) > 512f * 512f)
            {
                journey.Reset();
                persistentRoute?.ForgetCheckpoints();
            }
            persistentGoal = feetGoal;
            hasPersistentGoal = true;
            if (controlWithheld || TemporaryControl) resumeDeparturePending = true;
            temporaryControl = temporaryFeet.HasValue;
            controlWithheld = body.CCed || native.Observed.Controlled;
            if (RetiringIntent && emergency && !action.Committed && !action.AwaitingNativeTool(native))
            {
                action.Reset();
                retiringAction = 0;
                ClearPrefix();
            }
            bool wasTemporary = route != persistentRoute;
            if (temporaryControl != wasTemporary && !RetiringIntent)
            {
                bool protectedAction = action.Id != 0 && !Terminal(action.Outcome) &&
                    (action.Committed || action.AwaitingNativeTool(native));
                if (!protectedAction)
                {
                    if (action.Id != 0 && !action.Direct) route?.ReleaseOffer(action.Edge);
                    action.Reset();
                    ClearPrefix();
                    if (temporaryControl && temporaryRoute == null) temporaryRoute = new NavigationRoute(world);
                    if (!temporaryControl) temporaryRoute?.Reset();
                    route = temporaryControl ? temporaryRoute : persistentRoute;
                    route?.ResumeFromActualBody();
                    targetChanged = true;
                    noUsefulProgress = 0;
                    nextStallCheck = StallUpdates;
                }
            }
            if (temporaryControl != (route != persistentRoute) || RetiringIntent)
            {
                // A jump or native transaction in progress sees its original
                // endpoint while the newer control request awaits handoff.
                return DecideCurrent(body, native, target, targetVelocity, acceptance, actionEmergency, 0,
                    targetAirborne, targetContactKnown);
            }
            if (temporaryFeet.HasValue)
                return DecideCurrent(body, native, temporaryFeet.Value, Vector2.Zero,
                    new NavigationAcceptance(emergency ? NavigationGoalKind.Escape : NavigationGoalKind.Tactical, temporarySpacing),
                    emergency, threatDirection, false, true);
            // After a genuine interruption the old departure can reconnect
            // before a local input is published. A moving owner otherwise
            // keeps the stable live path and ordinary low-latency steering.
            if (!RequiresPylon && persistentRoute != null && resumeDeparturePending && !controlWithheld && supported &&
                contactKnown && !ownerInAir &&
                (action.Id == 0 || Terminal(action.Outcome) || !action.Committed && !action.AwaitingNativeTool(native)))
            {
                resumeDeparturePending = false;
                Vector2 feet = CompanionNativeContact.Feet(body);
                if (!persistentRoute.HasLiveApproach(feet, feetGoal) &&
                    journey.ConsiderDeparture(observedTrail, world, feet, feetGoal, body.gravDir, Main.GameUpdateCount))
                    AdoptJourneyStage();
            }
            if (journey.TryGetStage(out var stage))
                return DecideCurrent(body, native, stage.Feet, Vector2.Zero, new NavigationAcceptance(NavigationGoalKind.Waypoint, 10f), emergency, threatDirection,
                    !stage.Grounded && !stage.SurfaceTransport, true);
            return DecideCurrent(body, native, feetGoal, goalVelocity, desired, emergency, threatDirection,
                ownerInAir, contactKnown);
        }

        private CompanionMobilityFrame DecideCurrent(Player body, CompanionMobilityState native, Vector2 feetGoal, Vector2 targetVelocity,
            NavigationAcceptance desired, bool emergency, int threatDirection, bool ownerInAir, bool contactKnown)
        {
            goalContactProved = false;
            Vector2 feet = CompanionNativeContact.Feet(body);
            targetChanged |= !hasTarget || !SameLocalTarget(target, feetGoal);
            bool acceptanceChanged = acceptance.Kind != desired.Kind;
            target = feetGoal;
            this.targetVelocity = targetVelocity;
            acceptance = desired;
            spacing = desired.Horizontal;
            hasTarget = true;
            targetAirborne = ownerInAir;
            targetContactKnown = contactKnown;
            if (!native.Observed.Ready) supported = CompanionNativeContact.ObservedSupport(body);
            keepAirContact = ownerInAir && !supported && native.Observed.WingHover && CompanionMotionProfile.Wings(native.Observed);
            if (body.CCed || native.Observed.Controlled)
                return new CompanionMobilityFrame { Status = "停留" };

            if (rescuePending)
            {
                // The latest real update can already have stabilized the
                // fall. A stale forecast must never trigger a tool anyway.
                rescuePending = false;
                if (!supported && CompanionFallRisk.MayNeedRescue(body) && !native.AwaitingEquipmentObservation)
                {
                    ClearPrefix();
                    if (action.Id != 0) route?.ReleaseOffer(action.Edge);
                    rescuing = true;
                    actionEmergency = true;
                    activeLandingRisk = false;
                    activeFlightTouchdown = null;
                    action.Begin(++nextAction, rescue, false, rescue.From);
                    actionGeneration = bodyGeneration;
                }
            }

            if (Terminal(action.Outcome))
            {
                if (action.Direct && (action.Outcome == CompanionActionOutcome.Rejected ||
                    action.Outcome == CompanionActionOutcome.Blocked))
                {
                    RememberDirectFailure(body, native.Observed, feet);
                    if (action.Edge.Kind == NavigationAction.Flight && action.HasRoofContact)
                    {
                        blockedRoof = action.RoofContact;
                        blockedRoofGoal = target;
                        hasBlockedRoof = true;
                    }
                }
                action.Reset();
                rescuing = false;
            }
            // A fixed stand can take control while a reversible flight is
            // still steered at the old owner's position. Check the new
            // receiving lane before spending more reserve on that flight.
            if (!emergency && action.Id != 0 && action.Direct && !action.Committed &&
                action.Edge.Kind == NavigationAction.Flight && desired.RequiresStableSupport && acceptanceChanged &&
                !DirectGroundedFlightLane(body, feet, feetGoal))
                action.Reset();
            if (action.Id != 0 && !actionEmergency && emergency && !action.Committed)
            {
                // Oxygen or danger can evict a request that has not released
                // support or entered a native operation. In-flight drops
                // still own their controls until a real rescue or landing.
                if (!action.Direct) route?.Abandon(action.Edge);
                action.Reset();
                ClearPrefix();
            }
            if (action.Id != 0 && activeLandingRisk && !action.Committed &&
                action.Edge.Kind != NavigationAction.Drop && action.Edge.Kind != NavigationAction.PlatformDrop &&
                (body.statLife <= activeLifeCost || CompanionFallRisk.ProtectionKey(body) != activeProtection))
            {
                route?.Abandon(action.Edge);
                action.Reset();
                ClearPrefix();
            }
            if (!emergency && !RequiresPylon && action.CanRetarget && action.Edge.Kind == NavigationAction.Swim &&
                !supported && !native.Observed.Wet && ownerInAir && body.velocity.Y * body.gravDir < 0f &&
                FlightConnectsLiveBand(body, feet, feetGoal) && TryDirect(body, native, feet, false, out var dryFlight) &&
                dryFlight.Kind == NavigationAction.Flight)
            {
                // Native dry contact releases water input while the body
                // still has upward momentum in the receiving air lane.
                if (!action.Direct) route.Supersede(action.Edge);
                ClearPrefix();
                Begin(dryFlight, true, false);
            }
            if (hasOffer && (!route.TrySelect(feet, out var current) || !current.SameEdge(offered))) ClearPrefix();
            if (hasOffer && offeredLandingRisk &&
                (body.statLife <= offeredLifeCost || CompanionFallRisk.ProtectionKey(body) != offeredProtection)) ClearPrefix();
            bool offerReady = ReadyOffer(body, native, feet);
            if (!emergency && action.Id == 0 && supported && settleDropEntry is NavigationTransition settling &&
                route.TrySelect(feet, out var stillPlanned) && stillPlanned.SameEdge(settling) && Math.Abs(body.velocity.X) > .35f)
            {
                int brake = -Math.Sign(body.velocity.X);
                return new CompanionMobilityFrame { Move = WalkStride(body, brake, 4f) ? brake : 0, Status = "减速中" };
            }
            bool waitingForTransport = !emergency && route?.MayImproveDirect == true && supported && !ownerInAir &&
                (Math.Abs(feetGoal.Y - feet.Y) > 5f || !CompanionGroundRun.TryFlatLane(body,
                    MathHelper.Clamp(feetGoal.X - feet.X, -192f, 192f), proveBrakingSurface: true));
            bool selectedApproach = hasOffer && route.IsTraversalApproach(offered);
            Vector2 approach = default;
            bool approaching = !emergency && route?.TryTraversalApproach(feet, out approach) == true;
            if (approaching && supported)
            {
                // Steering toward an unissued entrance still needs a real
                // stride on this floor. A stale blocked corridor must not
                // displace a different usable local move.
                float offset = approach.X - feet.X;
                approaching = Math.Abs(approach.Y - feet.Y) <= 24f && (Math.Abs(offset) <= 3f ||
                    WalkStride(body, Math.Sign(offset), Math.Min(Math.Abs(offset), Math.Max(4f, Math.Abs(body.velocity.X) + 1f))));
            }
            if (action.Id != 0 && action.Direct && action.Edge.Kind == NavigationAction.Walk &&
                supported && !ownerInAir && !emergency && !approaching && !offerReady &&
                (waitingForTransport || (feetGoal.Y - feet.Y) * body.gravDir > 24f && !ReversibleFollowRun(body, feet)))
            {
                // The local runway is a renewable proof. A live walk can
                // reach its end while a different-floor query still runs.
                // Stop feeding forward keys before that support changes.
                action.Reset();
            }
            Vector2 toGoal = feetGoal - feet, toOffer = offered.To - feet;
            bool verifiedDetour = selectedApproach &&
                (toGoal.X * toOffer.X < -16f || toGoal.Y * toOffer.Y < -64f);
            bool liveAirLane = offerReady && !RequiresPylon && !emergency && ownerInAir && !supported &&
                (action.Id == 0 || action.Direct && action.Edge.Kind == NavigationAction.Flight &&
                    !action.BoundedFlight && !action.LosingProgress) &&
                FlightConnectsLiveBand(body, feet, feetGoal);
            if (action.Id != 0 && action.Direct && action.CanRetarget && offerReady && !liveAirLane &&
                (verifiedDetour || selectedApproach && action.BoundedFlight ||
                    action.LosingProgress || selectedApproach && (supported || action.LosingVerticalProgress) && !ownerInAir &&
                    Math.Abs(feetGoal.Y - feet.Y) > 17f ||
                    offered.Kind == NavigationAction.Facility ||
                    action.Edge.Kind == NavigationAction.Walk &&
                    (selectedApproach || offered.Kind != NavigationAction.Walk && (Math.Abs(feetGoal.Y - feet.Y) > 18f ||
                        offered.Kind == NavigationAction.Facility || offered.Detail == NavigationTraversalDetail.TrackBoard)) ||
                    action.Edge.Kind == NavigationAction.Flight && offered.Detail == NavigationTraversalDetail.MountFlight &&
                        NeedsFlightMount(body, native.Observed, feet) ||
                    supported && (offered.Kind == NavigationAction.Drop || offered.Kind == NavigationAction.PlatformDrop) &&
                        (feetGoal.Y - feet.Y) * body.gravDir >= 16f))
            {
                // Eligibility is checked with the current body before the
                // prepared traversal replaces any useful steering input.
                Begin(offered, false, emergency);
                hasOffer = false;
            }
            bool replaceablePlan = action.Id != 0 && !action.Direct && action.CanRetarget;
            bool reversedPlan = replaceablePlan && !approaching && !route.IsTraversalApproach(action.Edge) &&
                (target.X - actionOwnerTarget.X) * Math.Sign(action.Edge.To.X - action.Edge.From.X) < -4f &&
                (action.Edge.To.X - feet.X) * (feetGoal.X - feet.X) < -48f;
            if (!emergency && !RequiresPylon && replaceablePlan && !supported && !approaching && ownerInAir &&
                action.Edge.Kind == NavigationAction.Flight && action.Edge.Detail == NavigationTraversalDetail.None &&
                (action.Edge.From.Y - action.Edge.To.Y) * body.gravDir > 24f && route.CorridorLength == 1 &&
                (!offerReady || offered.SameEdge(action.Edge)) && Math.Abs(targetVelocity.X) >= .75f &&
                Math.Sign(targetVelocity.X) == Math.Sign(feetGoal.X - feet.X) &&
                (feet.Y - action.Edge.To.Y) * body.gravDir <= 10f &&
                !native.AwaitingEquipmentObservation && CompanionMotionProfile.CanFly(native.Observed) &&
                TryAirOutlet(body, feet, feetGoal.X, action.Edge.To.Y, out var airOutlet))
            {
                // The real body has cleared enough of the lift to see its
                // next runway. Carry its upward velocity into that measured
                // prefix instead of first settling at the ascent waypoint.
                route.Supersede(action.Edge);
                ClearPrefix();
                Begin(airOutlet, true, false);
                replaceablePlan = false;
            }
            else if (replaceablePlan && hasOffer && offerReady && !offered.SameEdge(action.Edge))
            {
                Begin(offered, false, emergency);
                hasOffer = false;
            }
            else if (reversedPlan && action.Edge.Kind == NavigationAction.Flight && !supported &&
                !native.AwaitingEquipmentObservation && DirectReady(body, native.Observed, feet, feetGoal, DirectKind.Flight, emergency) &&
                Vector2.DistanceSquared(feet, feetGoal) <= 48f * 48f && CanLiftDirectly(body, native.Observed, feet) &&
                NearLine(body, feet, feetGoal, wholeLane: true))
            {
                route.Supersede(action.Edge);
                ClearPrefix();
                Begin(new NavigationTransition(NavigationAction.Flight, feet, feetGoal), true, emergency);
            }
            else if (reversedPlan && DirectWalk(body, feet, native.Observed, target.X, LocalSpacing(body), this.targetVelocity.X, emergency) &&
                CompanionGroundRun.TryFlatLane(body, feetGoal.X - feet.X, false))
            {
                // A proved lane now points back along the body's own floor.
                // An obsolete command retires without a geometric rejection.
                route.Supersede(action.Edge);
                ClearPrefix();
                Begin(new NavigationTransition(NavigationAction.Walk, feet, new Vector2(feetGoal.X, feet.Y)), true, emergency);
            }
            bool cruiseCheck = action.Id != 0 && action.Edge.Kind == NavigationAction.Walk &&
                Math.Abs(feetGoal.X - feet.X) > 104f && CompanionMotionProfile.CanFly(native.Observed) &&
                unchecked((int)(Main.GameUpdateCount - nextCruiseCheck)) >= 0;
            bool ordinaryOffer = hasOffer && offered.Kind == NavigationAction.Walk && !selectedApproach &&
                Math.Abs(offered.To.Y - feet.Y) <= 10f && Math.Abs(feetGoal.Y - feet.Y) <= 10f &&
                (offered.To.X - offered.From.X) * (feetGoal.X - feet.X) >= 0f;
            bool wetLocalWalk = hasOffer && offered.Kind == NavigationAction.Walk && !selectedApproach &&
                route.CorridorLength == 1 && native.Observed.Wet && !native.Observed.Shimmer &&
                Math.Abs(offered.To.Y - feet.Y) <= 10f && Math.Abs(feetGoal.Y - feet.Y) <= 10f;
            bool preparedDash = CanTakeDash(body, native.Observed);
            bool forwardFloorPlan = replaceablePlan && preparedDash && supported && !approaching &&
                action.Edge.Kind == NavigationAction.Walk && !route.IsTraversalApproach(action.Edge) &&
                Math.Abs(action.Edge.From.Y - feet.Y) <= 3f && Math.Abs(action.Edge.To.Y - feet.Y) <= 3f &&
                Math.Abs(feetGoal.Y - feet.Y) <= 3f &&
                (action.Edge.To.X - action.Edge.From.X) * (feetGoal.X - feet.X) > 0f &&
                (!hasOffer || ordinaryOffer);
            if (!RequiresPylon && forwardFloorPlan && TryDirect(body, native, feet, emergency, out var pulse) &&
                pulse.Kind == NavigationAction.Dash)
            {
                // The graph only owns an ordinary forward floor prefix.
                // Keep its ongoing search and never bypass a traversal inlet.
                route.Supersede(action.Edge);
                ClearPrefix();
                Begin(pulse, true, emergency);
            }
            // A queued ordinary floor walk should not suppress a pulse
            // that has already proved a longer stopping lane. Keep actual
            // traversal approaches, facilities and handoffs in control.
            if (action.Id != 0 && action.Direct && action.CanRetarget && !approaching &&
                (!hasOffer || ordinaryOffer && preparedDash) &&
                (action.Edge.Kind == NavigationAction.Walk || action.Edge.Kind == NavigationAction.Flight) &&
                (cruiseCheck || preparedDash || action.Edge.Kind == NavigationAction.Walk &&
                    (feetGoal.Y - feet.Y) * body.gravDir < -26f ||
                    action.Edge.Kind == NavigationAction.Flight && supported && !ownerInAir))
            {
                if (cruiseCheck) nextCruiseCheck = Main.GameUpdateCount + 10;
                if (TryDirect(body, native, feet, emergency, out var faster) &&
                    (faster.Kind != action.Edge.Kind || faster.Detail != action.Edge.Detail) &&
                    (!hasOffer || faster.Kind == NavigationAction.Dash) &&
                    RetainFlightOutlet(body, feet, ref faster))
                {
                    if (!action.TryRetarget(faster)) Begin(faster, true, emergency);
                    else if (faster.Detail == NavigationTraversalDetail.FlightDash)
                    {
                        action.DashPlan = dashPlan;
                        dashPreparedUntil = 0;
                    }
                    action.BoundedFlight = faster.Kind == NavigationAction.Flight && faster.To != target;
                }
            }
            bool atGoal = action.Id == 0 && !RequiresPylon && CloseTarget(body, feet);
            goalContactProved = atGoal;
            if (atGoal) provedGoalContact = feet;
            var state = native.Observed;
            if (atGoal && !TemporaryControl && !journey.HasStage && supported && !ownerInAir && !emergency &&
                (state.MountHover || state.MountFly) && !state.Wet &&
                state.CanDismount && !native.AwaitingEquipmentObservation &&
                this.targetVelocity.LengthSquared() <= .25f && body.velocity.LengthSquared() <= .25f)
            {
                // Compact mounts can disable item use while the hands are
                // idle. The native stage arbitrates real hand work on exit.
                var exit = new NavigationTransition(NavigationAction.Dismount, feet, feet);
                if (CanResume(native, exit) && DirectReady(body, state, feet, feet, DirectKind.Dismount, false))
                    Begin(exit, true, false);
            }
            if (action.Id == 0 && !atGoal)
            {
                if (offerReady && !supported && preparedDash && offered.Kind == NavigationAction.Drop &&
                    !ownerInAir && body.velocity.Y * body.gravDir > 0f &&
                    dashPlan.LandsOn(offered.To.Y) && dashPlan.LandsOn(feetGoal.Y) &&
                    TryDirect(body, native, feet, emergency, out var airbornePulse) &&
                    airbornePulse.Detail == NavigationTraversalDetail.FlightDash)
                {
                    // The original fall is already in motion and its
                    // unreleased graph offer lands on the same verified
                    // floor. Keep the corridor for reattachment from the
                    // actual end of this horizontal pulse.
                    ClearPrefix();
                    Begin(airbornePulse, true, emergency);
                }
                else if (liveAirLane && TryDirect(body, native, feet, emergency, out var liveAir))
                    Begin(liveAir, true, emergency);
                else if (offerReady && !wetLocalWalk)
                {
                    Begin(offered, false, emergency);
                    hasOffer = false;
                }
                else if (approaching && DirectWalk(body, feet, native.Observed, approach.X, 1f, 0f, emergency))
                    Begin(new NavigationTransition(NavigationAction.Walk, feet, approach), true, emergency);
                else if (!RequiresPylon && !waitingForTransport && (!approaching || !supported) &&
                    TryDirect(body, native, feet, emergency, out var edge))
                    Begin(edge, true, emergency);
                else if (offerReady)
                {
                    Begin(offered, false, emergency);
                    hasOffer = false;
                }
            }
            if (action.Id != 0)
            {
                if (activeLandingRisk && action.Edge.Kind == NavigationAction.Flight && supported && !action.Committed &&
                    native.AwaitingEquipmentObservation) return new CompanionMobilityFrame { Status = "停留" };
                bool rollingWalk = !action.Direct && route?.ContinuesWithForwardSpeed(action.Edge) == true;
                bool followingEntry = action.Direct && action.Edge.Kind == NavigationAction.Walk && approaching;
                bool flightPrefix = action.BoundedFlight;
                Vector2 live = followingEntry ? approach : flightPrefix ? action.Edge.To : action.Direct ? LiveTarget(body, feet) : target;
                Vector2 liveVelocity = followingEntry || flightPrefix ? Vector2.Zero : this.targetVelocity;
                var frame = action.Input(body, native, supported, live, liveVelocity,
                    followingEntry ? 1f : flightPrefix ? 6f : action.Direct ? LocalSpacing(body) : 0f,
                    threatDirection, emergency || rescuing, keepAirContact, ownerInAir, rollingWalk);
                if (action.DashPlanRejected)
                {
                    dashPreparation.Reset();
                    dashPreparedUntil = 0;
                }
                // Check the particular proved landing when a grounded
                // flight is actually about to hand over its native jump.
                // Once released, the airborne body keeps its controls.
                if (frame.Jump && supported && !action.Committed && activeFlightTouchdown.HasValue &&
                    !CompanionNativeContact.Supported(body, activeFlightTouchdown.Value))
                {
                    route.Abandon(action.Edge);
                    action.Reset();
                    ClearPrefix();
                    return new CompanionMobilityFrame { Status = "正在找路" };
                }
                if (rescuing) frame.Status = "缓解坠落";
                return frame;
            }
            var status = TemporaryControl ? route?.Status : QueryStatus;
            return new CompanionMobilityFrame { Status = atGoal || spacing == 0f ? "停留" :
                status == NavigationQueryStatus.AwaitingWorldData ? "等待地形" : "正在找路" };
        }

        private bool ReadyOffer(Player body, CompanionMobilityState native, Vector2 feet)
        {
            if (!hasOffer || !ReachableEntry(feet, offered) || !CanResume(native, offered) ||
                native.AwaitingEquipmentObservation && offered.Kind != NavigationAction.Walk) return false;
            if (offered.Kind == NavigationAction.Mount && offered.MountChoice.Valid && !offered.MountChoice.SourceCurrent(body) ||
                offeredFlightTouchdown.HasValue && !CompanionNativeContact.Supported(body, offeredFlightTouchdown.Value))
            {
                route.Abandon(offered);
                ClearPrefix();
                return false;
            }
            // StageMobilityInputs owns the native hand. A ready tool must
            // reach it to request the release edge while combat holds use.
            return true;
        }

        private void Begin(NavigationTransition edge, bool direct, bool emergency)
        {
            Vector2 previousLeg = action.Edge.To - action.Edge.From;
            Vector2 nextLeg = edge.To - edge.From;
            // A verified retreat must measure progress from this contact.
            // Inherit the old stall age only when retrying the same heading.
            if (noUsefulProgress == 0 || !direct && previousLeg.LengthSquared() > 16f && nextLeg.LengthSquared() > 16f &&
                Vector2.Dot(previousLeg, nextLeg) < 0f)
            {
                progressBoundary = edge.From;
                noUsefulProgress = 0;
                nextStallCheck = StallUpdates;
            }
            if (!direct) route.MarkIssued(edge);
            action.Begin(++nextAction, edge, direct, direct ? edge.From : offeredEntry);
            action.BoundedFlight = direct && edge.Kind == NavigationAction.Flight && edge.To != target;
            settleDropEntry = null;
            persistentPylonAction = edge.Kind == NavigationAction.Facility && edge.Detail == NavigationTraversalDetail.Pylon &&
                route == persistentRoute;
            pylonActionJob = persistentPylonAction ? travelJob : Guid.Empty;
            pylonCarryJob = Guid.Empty;
            if (!direct)
            {
                action.FallRelease = offeredFallRelease;
                action.FallOutletX = offeredFallOutletX;
                action.FlightLanding = offeredFlightLanding;
            }
            activeLifeCost = direct ? 0 : offeredLifeCost;
            activeProtection = direct ? 0 : offeredProtection;
            activeLandingRisk = !direct && offeredLandingRisk;
            activeFlightTouchdown = direct ? null : offeredFlightTouchdown;
            actionEmergency = emergency;
            actionOwnerTarget = target;
            actionGeneration = bodyGeneration;
            if (edge.Kind == NavigationAction.Dash || edge.Detail == NavigationTraversalDetail.FlightDash)
            {
                action.DashPlan = dashPlan;
                dashPreparedUntil = 0;
            }
        }

        private bool CanResume(CompanionMobilityState native, NavigationTransition edge)
        {
            if (retrySuspendedAt == 0 || !NavigationRoute.SameFailure(edge, suspendedEdge)) return true;
            switch (suspendedReason)
            {
                case CompanionMovementDeferral.HandBusy:
                case CompanionMovementDeferral.ReleaseInput:
                    return !native.Observed.HandBusy;
                case CompanionMovementDeferral.EquipmentObservation:
                    return !native.AwaitingEquipmentObservation;
                case CompanionMovementDeferral.NativeTransition:
                    return native.Result != CompanionMobilityResult.Started;
                default:
                    return unchecked((int)(Main.GameUpdateCount - retrySuspendedAt)) >= 0;
            }
        }

        internal void RecordDelivery(CompanionMovementDelivery delivery)
        {
            action.Record(delivery);
#if DEBUG
            MovementDeliveries++;
            LastMovementDelivery = delivery;
#endif
        }

        internal void Observe(Player body, CompanionMobilityState native)
        {
#if DEBUG
            MovementObservations++;
#endif
            var state = native.Observed;
            supported = (!state.Wet || CompanionNativeContact.CanObserveWetSupport(body, state)) &&
                CompanionNativeContact.ObservedSupport(body);
            if (route == persistentRoute && !temporaryControl && journey.ActiveWitness != 0)
                journey.ObservePassage(CompanionNativeContact.Feet(body), supported, state);
            int gravity = body.gravDir < 0 ? -1 : 1;
            bool gravityChanged = previousGravity != 0 && previousGravity != gravity;
            bool repositioned = knowsPositionRevision && previousPositionRevision != native.PositionRevision;
            previousGravity = gravity;
            previousPositionRevision = native.PositionRevision;
            knowsPositionRevision = true;
            if (action.Id == 0 || native.Generation != actionGeneration)
            {
                if (repositioned || gravityChanged) RetireBinding();
                return;
            }
            if (Terminal(action.Outcome))
            {
                if (repositioned || gravityChanged) RetireBinding();
                return;
            }
            var result = action.Observe(body, native, supported, target, action.Direct && CloseTarget(body, CompanionNativeContact.Feet(body)));
            if (RetiringIntent)
            {
                // A matching native facility can complete during the old
                // action. Otherwise changing intent earns no route failure.
                // The first real landing or settled hook owns the handoff,
                // even when the old edge's endpoint was never reached.
                bool completedFacility = result == CompanionActionOutcome.Complete && action.Edge.Kind == NavigationAction.Facility;
                if (completedFacility || action.CanYieldIntent(native, supported))
                {
                    if (completedFacility)
                    {
#if DEBUG
                        FacilityUses++;
#endif
                        ObservePylonReceipt(action.Edge);
                        ReattachAfterFacility();
                        retiringAction = 0;
                        return;
                    }
                    else action.Outcome = CompanionActionOutcome.Superseded;
                    retiringAction = 0;
                }
                else if (Terminal(result)) action.Outcome = CompanionActionOutcome.Running;
                if (repositioned || gravityChanged) RetireBinding();
                return;
            }
            if (result == CompanionActionOutcome.Running)
            {
                Vector2 feet = CompanionNativeContact.Feet(body);
                // Measure passage across the actual floor/air envelope,
                // including intentional detours. Reissuing a local command
                // does not erase the age of progress at the same contact.
                Vector2 destination = action.ProgressTarget;
                bool horizontallyCloser = Math.Abs(destination.X - progressBoundary.X) -
                    Math.Abs(destination.X - feet.X) >= 10f;
                if (action.RoofEscapeDirection != 0)
                    horizontallyCloser = (feet.X - progressBoundary.X) * action.RoofEscapeDirection >= 10f;
                bool verticallyCloser = Math.Abs(destination.Y - progressBoundary.Y) -
                    Math.Abs(destination.Y - feet.Y) >= 12f;
                bool holding = keepAirContact && action.Direct && action.Edge.Kind == NavigationAction.Flight &&
                    CompanionMotionAction.Near(feet, target, spacing + 4f, 11f) && Math.Abs(targetVelocity.Y) < .4f ||
                    action.Edge.Kind == NavigationAction.Hook && state.GrappleAttached &&
                    (target.Y - feet.Y) * body.gravDir <= 18f && Math.Abs(target.X - feet.X) <= 36f;
                if (horizontallyCloser || verticallyCloser && (supported || action.Edge.Kind == NavigationAction.Flight))
                {
                    progressBoundary = feet;
                    noUsefulProgress = 0;
                    nextStallCheck = StallUpdates;
                }
                else if (!holding && !action.Braking && ++noUsefulProgress >= nextStallCheck && !action.Committed &&
                    action.Edge.Kind != NavigationAction.Hoik)
                    result = action.Outcome = CompanionActionOutcome.Blocked;
            }
            if (result == CompanionActionOutcome.Complete)
            {
                if (route == persistentRoute && !temporaryControl && !rescuing &&
                    action.Edge.Kind != NavigationAction.Mount && action.Edge.Kind != NavigationAction.Dismount &&
                    action.Edge.Kind != NavigationAction.Gravity && action.Edge.Kind != NavigationAction.Facility)
                    passageSequence++;
                if (action.Edge.Kind == NavigationAction.Door || action.Edge.Kind == NavigationAction.Facility ||
                    action.Edge.Kind == NavigationAction.Mount || action.Edge.Kind == NavigationAction.Dismount ||
                    supported && (action.Edge.Kind == NavigationAction.Drop || action.Edge.Kind == NavigationAction.PlatformDrop) &&
                    Math.Abs(CompanionNativeContact.Feet(body).Y - progressBoundary.Y) > 8f)
                {
                    progressBoundary = CompanionNativeContact.Feet(body);
                    noUsefulProgress = 0;
                    nextStallCheck = StallUpdates;
                }
#if DEBUG
                if (action.Edge.Kind == NavigationAction.Facility) FacilityUses++;
#endif
                if (!action.Direct && !rescuing) route?.Complete(action.Edge, CompanionNativeContact.Feet(body));
                if (action.BoundedFlight)
                    route?.ResumeFromActualBody();
                if (action.Edge.Kind == NavigationAction.Facility)
                {
                    // Use the actual exit to attach the next phase of the
                    // accepted route. This receipt never restages the switch.
                    ObservePylonReceipt(action.Edge);
                    ReattachAfterFacility();
                }
                else if (gravityChanged || repositioned)
                {
                    // The host confirmed the real endpoint. Old waits and
                    // evidence are position-bound, while the shared map is not.
                    ClearPrefix();
                    route?.ChangeStage();
                }
            }
            else if (repositioned || gravityChanged) RetireBinding();
            else if (result == CompanionActionOutcome.Suspended)
            {
                if (action.Deferral == CompanionMovementDeferral.HandBusy) resumeDeparturePending = true;
                suspendedEdge = action.Edge;
                suspendedReason = action.Deferral;
                retrySuspendedAt = Main.GameUpdateCount + 8;
                if (!action.Direct && !rescuing) route?.Defer(action.Edge, false);
                ClearPrefix();
            }
            else if (result == CompanionActionOutcome.Superseded)
            {
                if (!action.Direct && !rescuing) route?.Abandon(action.Edge);
                ClearPrefix();
            }
            else if (Terminal(result))
            {
                // An actual failed candidate earns one bounded attempt at
                // an alternative. The same contact's stall age is retained.
                nextStallCheck = Math.Max(nextStallCheck, noUsefulProgress + 20);
#if DEBUG
                RejectedActions++;
#endif
                if (!rescuing && result == CompanionActionOutcome.Blocked && route != null &&
                    action.TryObserveBlockedInlet(body, supported, out int blockedDirection, out float blockedAt))
                    route.ObserveBlockedInlet(CompanionNativeContact.Feet(body), blockedDirection, blockedAt, body.stairFall,
                        CompanionMotionProfile.Read(body, state, supported));
                if (!action.Direct && !rescuing && route?.TryShortenFlight(action.Edge) != true)
                {
                    Vector2 feet = CompanionNativeContact.Feet(body);
                    if (action.Edge.Kind == NavigationAction.Facility) route?.RecheckFacility(action.Edge, feet);
                    else route?.Reject(action.Edge, feet);
                }
                ClearPrefix();
            }
        }

        private void RetireBinding()
        {
            action.Reset();
            ClearPrefix();
            route?.ChangeStage();
            Array.Clear(directFailures, 0, directFailures.Length);
            nextFacilities = dashPreparedUntil = retrySuspendedAt = 0;
            dashPreparation.Reset();
            dashPlan = default;
            retiringAction = 0;
            rescuing = rescuePending = false;
            hasBlockedRoof = false;
            targetChanged = true;
            noUsefulProgress = 0;
            nextStallCheck = StallUpdates;
        }

        private void ObservePylonReceipt(NavigationTransition edge)
        {
            // The matching native action and generation have already been
            // checked. A newer escape intent can own input but cannot own
            // this transaction. Stash a transfer only for its own task.
            if (!persistentPylonAction || edge.Detail != NavigationTraversalDetail.Pylon) return;
            persistentPylonAction = false;
            if (pylonActionJob == travelJob || pylonCarryJob != Guid.Empty && pylonCarryJob == travelJob)
            {
                receiptSource = edge.EntryTile;
                receiptDestination = edge.ExitTile;
                confirmedPylon = MatchingPylonReceipt();
                passageSequence++;
            }
            Guid receiptOwner = pylonCarryJob != Guid.Empty ? pylonCarryJob : pylonActionJob;
            if (receiptOwner != Guid.Empty && receiptOwner != travelJob)
            {
                pendingPylonJob = receiptOwner;
                pendingPylonEntry = edge.EntryTile;
                pendingPylonExit = edge.ExitTile;
            }
        }

        private bool MatchingPylonReceipt() => receiptSource.HasValue &&
            (!sourcePylon.HasValue || sourcePylon == receiptSource) &&
            (!destinationPylon.HasValue || destinationPylon == receiptDestination);

        internal bool HasTaskPylonReceipt(Guid job, Point? source, Point? destination)
        {
            Point? entry = travelJob == job ? receiptSource : pendingPylonJob == job ? pendingPylonEntry : null;
            Point? exit = travelJob == job ? receiptDestination : pendingPylonJob == job ? pendingPylonExit : null;
            return entry.HasValue && (!source.HasValue || source == entry) && (!destination.HasValue || destination == exit);
        }

        // A submitted facility owns its original route until native
        // observation accounts for the receipt, even in the arrival frame.
        internal bool HasTaskPylonPending(Guid job, CompanionMobilityState native) =>
            job != Guid.Empty && persistentPylonAction && (pylonActionJob == job || pylonCarryJob == job) &&
            (action.AwaitingNativeTool(native) || action.CompletedFacilityReceipt(native));

        internal void CarryPylonReceipt(Guid previousJob, Guid nextJob)
        {
            // A same-goal replacement may have to scout before it takes
            // motion control. Hold the original receipt for that job alone.
            if (persistentPylonAction && action.Id != 0 && (pylonActionJob == previousJob || pylonCarryJob == previousJob))
                pylonCarryJob = nextJob;
            if (pendingPylonJob == previousJob && pendingPylonEntry.HasValue) pendingPylonJob = nextJob;
            else if (travelJob == previousJob && MatchingPylonReceipt())
            {
                pendingPylonJob = nextJob;
                pendingPylonEntry = receiptSource;
                pendingPylonExit = receiptDestination;
            }
        }

        private void ReattachAfterFacility()
        {
            action.Reset();
            ClearPrefix();
            targetChanged = true;
            nextFacilities = 0;
            dashPreparedUntil = 0;
            dashPreparation.Reset();
            hasBlockedRoof = false;
            noUsefulProgress = 0;
            nextStallCheck = StallUpdates;
        }

        private void ClearPrefix()
        {
            hasOffer = false;
            refine.Reset();
        }

        private void AdoptJourneyStage()
        {
            if (action.Id != 0 && !action.Direct) route.ReleaseOffer(action.Edge);
            action.Reset();
            ClearPrefix();
            route.ChangeStage();
            targetChanged = true;
        }

        internal void Advance(Player body, CompanionMobilityState native, CompanionOwnerTrail trail, NavigationBudget budget)
        {
            ObserveOwnerTrail(trail, native);
            if (!hasTarget || route == null || native.Observed.Controlled) return;
#if DEBUG
            PlannerSlices++;
            int tiles = budget.Tiles, expansions = budget.Expansions, predictions = budget.Predictions;
            int candidates = budget.Candidates, shapes = budget.ShapeReads, nodes = budget.AStarExpansions;
            try { AdvanceCore(body, native, trail, budget); }
            finally
            {
                TileWork += budget.Tiles - tiles;
                ExpansionWork += budget.Expansions - expansions;
                PredictionWork += budget.Predictions - predictions;
                CandidateWork += budget.Candidates - candidates;
                ShapeReadWork += budget.ShapeReads - shapes;
                AStarWork += budget.AStarExpansions - nodes;
            }
#else
            AdvanceCore(body, native, trail, budget);
#endif
        }

        internal bool NeedsPlanning(Player body, CompanionMobilityState native)
        {
            if (!hasTarget || route == null || native.Observed.Controlled) return false;
            // A fall still receives its physical rescue check even while
            // another native action finishes. Waiting on a real input or a
            // missing owner contact cannot spend another graph slice.
            if (!supported && CompanionFallRisk.MayNeedRescue(body)) return true;
            if (RetiringIntent || !targetContactKnown || action.Id != 0 && !Terminal(action.Outcome) && action.Committed)
                return false;
            return !goalContactProved || Vector2.DistanceSquared(provedGoalContact, CompanionNativeContact.Feet(body)) > 1f ||
                targetChanged || route.HasBlockedPhysicalInlet || journey.HasStage;
        }

        private void AdvanceCore(Player body, CompanionMobilityState native, CompanionOwnerTrail trail, NavigationBudget budget)
        {
            Vector2 feet = CompanionNativeContact.Feet(body);
            var state = native.Observed;
            if (TryPrepareRescue(body, native, feet, budget)) return;
            if (RetiringIntent || !targetContactKnown) return;
            if (route.HasBlockedPhysicalInlet)
                route.VerifyBlockedPhysicalInlet(body, feet, CompanionMotionProfile.Read(body, state, supported), budget);
            if (state.DashReady && !native.AwaitingEquipmentObservation &&
                Math.Abs(target.X - feet.X) > 48f && unchecked((int)(Main.GameUpdateCount - nextDashCheck)) >= 0)
            {
                int direction = Math.Sign(target.X - feet.X);
                if (dashPreparation.Advance(body, state, supported, direction, target, budget, out var plan, out bool rejected))
                {
                    dashPreparedUntil = Main.GameUpdateCount + 3;
                    dashPlan = plan;
                }
                // Pending budget and insufficient owner gap leave the
                // cursor ready for the next allocation. Back off only after
                // reading a real obstacle or unavailable contact band.
                else if (rejected) nextDashCheck = Main.GameUpdateCount + 10;
            }
            bool active = action.Id != 0 && !Terminal(action.Outcome);
            route.SetCommitted(active && action.Committed);
            if (active && action.Committed) return;
            bool directPrefix = active && action.Direct && !action.LosingProgress && !targetChanged;
            var availableTrail = supported || state.Pulley || state.Track ? trail : null;
            if (!RequiresPylon && route == persistentRoute && !temporaryControl &&
                journey.Advance(availableTrail, world, route, feet, persistentGoal, body.gravDir, Main.GameUpdateCount,
                    action.Id == 0 && CloseTarget(body, feet), !directPrefix, budget,
                    Math.Abs(targetVelocity.X) < 1.25f && pendingSince != 0 && Main.GameUpdateCount - pendingSince > 150))
            {
                AdoptJourneyStage();
                return;
            }
            bool selectedApproach = route.TryTraversalApproach(feet, out _);
            bool needFlightMount = NeedsFlightMount(body, state, feet) && !native.AwaitingEquipmentObservation;
            bool needsDifferentFloor = Math.Abs(target.Y - feet.Y) > 17f &&
                (action.Edge.Kind == NavigationAction.Walk || action.LosingVerticalProgress);
            var groundMount = GroundMountFixture(body, state, feet, budget);
            var lowClearanceExit = RequiresPylon || native.AwaitingEquipmentObservation ? null : LowClearanceMountExit(body, state, feet, budget);
            if (!RequiresPylon && action.Id == 0 && CloseTarget(body, feet) && !targetChanged) return;

            // A proved plain approach can continue independently of optional
            // transports. A selected graph traversal retains its own inlet.
            var method = hasTaskTravel ? travelMethod : CompanionTravelMethod.Automatic;
            bool preferPylon = method == CompanionTravelMethod.PreferPylon && !confirmedPylon;
            bool compareRoutes = route == persistentRoute && !temporaryControl && !journey.HasStage;
            float distance = Vector2.Distance(feet, target);
            bool? plainGround = null;
            int registeredPylons = Main.PylonSystem?.Pylons?.Count ?? 0;
            if (compareRoutes && method != CompanionTravelMethod.Walk &&
                (pylonCount != registeredPylons || unchecked((int)(Main.GameUpdateCount - nextFacilities)) >= 0) &&
                budget.TryExpand())
            {
                pylonCount = registeredPylons;
                nextFacilities = Main.GameUpdateCount + 45;
                facilities.Clear();
                bool explicitPylonComplete = confirmedPylon &&
                    (method == CompanionTravelMethod.RequirePylon || method == CompanionTravelMethod.PreferPylon);
                CompanionNavigationFacilities.Collect(body, state, target, world, budget, facilities,
                    explicitPylonComplete ? CompanionTravelMethod.ForbidPylon : method,
                    hasTaskTravel ? sourcePylon : null, hasTaskTravel ? destinationPylon : null);
                PylonCandidates = 0;
                foreach (var facility in facilities)
                    if (facility.Detail == NavigationTraversalDetail.Pylon) PylonCandidates++;
                route.SetFacilities(facilities);
            }
            if (compareRoutes)
                route.SetFacilityCompetition(facilities.Count > 0 && (!HasPlainGround() ||
                    CompanionNavigationFacilities.ImprovesDirect(feet, target, distance, LocalSpacing(body), facilities, preferPylon)));
            NavigationTransition? localRod = null;
            if (compareRoutes && !RequiresPylon && !preferPylon && method != CompanionTravelMethod.Walk &&
                !native.AwaitingEquipmentObservation && !selectedApproach && !hasOffer && route.CorridorLength == 0 &&
                CompanionNavigationFacilities.CanCompareRod(body, state, distance) &&
                unchecked((int)(Main.GameUpdateCount - nextRodComparison)) >= 0 &&
                (!HasPlainGround() || distance > NavigationTransition.FacilityCost * 16f + LocalSpacing(body)) && budget.TryTiles(256))
            {
                nextRodComparison = Main.GameUpdateCount + 45;
                localRod = CompanionNavigationFacilities.ReadLocalRod(body, feet, target);
            }
            // Keep ordinary walking cheap. A known utility or an actual
            // nearby rail may justify comparing a second legal route while
            // the local walking prefix still moves the body.
            if (!RequiresPylon && directPrefix && !groundMount.HasValue && !lowClearanceExit.HasValue && !selectedApproach && !needFlightMount && !needsDifferentFloor &&
                !localRod.HasValue && !route.MayImproveDirect && (action.Edge.Kind == NavigationAction.Walk && HasPlainGround() &&
                    (Vector2.DistanceSquared(feet, target) <= 100f * 100f ||
                    !state.CanUseCart || !CompanionNavigationFacilities.HasNearbyTrack(feet, budget)) ||
                    action.Edge.Kind == NavigationAction.Flight && !action.BoundedFlight &&
                    FlightConnectsLiveBand(body, feet, target) || action.Edge.Kind == NavigationAction.Swim &&
                    acceptance.Near(feet, target) && NearLine(body, feet, target, wholeLane: true))) return;
            targetChanged = false;
            var capabilities = CompanionMotionProfile.Read(body, state, supported);
            route.SetLocalFixture(lowClearanceExit ?? LocalFixture(body, feet, budget) ?? groundMount ??
                ObstructedMountDismount(body, state, feet, budget) ?? localRod ?? LocalRiseFixture(body, native, feet, budget));
            route.SetTargetMotion(targetVelocity);
            route.SetTargetAirborne(targetAirborne);
            route.SetAcceptance(new NavigationAcceptance(acceptance.Kind, LocalSpacing(body), acceptance.Vertical));
            route.SetPylonRequirement(RequiresPylon, !TemporaryControl && travelMethod == CompanionTravelMethod.PreferPylon && !confirmedPylon);
            route.SetHookContact(state.GrappleAttached && !state.GrappleInFlight);
            route.SetNeedFlightMount(needFlightMount);
            route.Advance(feet, target, capabilities, budget);
            if (route.Status == NavigationQueryStatus.PendingBudget)
            {
                if (pendingSince == 0) pendingSince = Main.GameUpdateCount;
            }
            else pendingSince = 0;
            if (hasOffer && !ReachableEntry(feet, offered))
                ClearPrefix();
            if (!route.TrySelect(feet, out var edge)) return;
            if (active && !action.Direct && (!action.CanRetarget || action.Edge.SameEdge(edge))) return;
            if (hasOffer && offered.SameEdge(edge)) return;
            bool retestingDrop = settleDropEntry is NavigationTransition settling && settling.SameEdge(edge);
            if (retestingDrop && supported && Math.Abs(body.velocity.X) > .35f) return;
            if (!retestingDrop) settleDropEntry = null;

            // Each accepted prefix carries only the cost to its next actual
            // decision boundary. The subsequent action uses fresh life,
            // equipment, and contact after the real landing or handoff.
            bool dependsOnLanding = edge.Irreversible || edge.Kind == NavigationAction.Flight ||
                edge.Kind == NavigationAction.Jump || edge.Kind == NavigationAction.Drop || edge.Kind == NavigationAction.PlatformDrop;
            if (!refine.Active || !refine.Edge.SameEdge(edge) ||
                dependsOnLanding && refine.EntryProtection != CompanionFallRisk.ProtectionKey(body))
            {
                refine.Begin(body, edge, supported);
            }
            var result = refine.Advance(body, state, budget);
            if (result == CompanionRefinementResult.Pending) return;
            if (result == CompanionRefinementResult.Alternate)
            {
                if (refine.HigherJumpContact is Vector2 catchPoint && route.TryReceiveHigherJump(edge, catchPoint, target, out var revised))
                {
                    edge = revised;
                    result = CompanionRefinementResult.Ready;
                }
                else result = CompanionRefinementResult.Failed;
            }
            if (result != CompanionRefinementResult.Ready)
            {
                if (result == CompanionRefinementResult.Failed && edge.Kind == NavigationAction.Drop && supported &&
                    Math.Abs(body.velocity.X) > .35f && (action.Id == 0 || Terminal(action.Outcome)) && !retestingDrop)
                {
                    // The forecast used this arrival's momentum. Preserve
                    // the chosen lip and try its release once after a real brake.
                    settleDropEntry = edge;
                    ClearPrefix();
                    return;
                }
                settleDropEntry = null;
                if (route.TryShortenFlight(edge))
                {
                    ClearPrefix();
                    return;
                }
                if (result == CompanionRefinementResult.Unknown || result == CompanionRefinementResult.Unavailable)
                    route.Defer(edge, result == CompanionRefinementResult.Unknown, refine.UnknownCell);
                else route.Reject(edge, feet);
                ClearPrefix();
                return;
            }
            CompanionMotionWitness end = refine.Witness;
            offered = edge;
            offeredEntry = refine.Entry;
            offeredFallRelease = refine.FallRelease;
            offeredFallOutletX = refine.FallOutletX;
            offeredFlightLanding = refine.FlightLanding;
            offeredLifeCost = end.Valid ? refine.EntryLife - end.RemainingLife : 0;
            offeredProtection = refine.EntryProtection;
            offeredFlightTouchdown = edge.Kind == NavigationAction.Flight && end.Valid && end.Grounded
                ? (Vector2?)end.Position : null;
            bool HasPlainGround()
            {
                if (!plainGround.HasValue)
                    plainGround = !RequiresPylon && !preferPylon && supported && Math.Abs(feet.Y - target.Y) <= 5f &&
                        (!active || directPrefix && action.Edge.Kind == NavigationAction.Walk) &&
                        CompanionGroundRun.ConnectGroundTarget(body, target);
                return plainGround.Value;
            }
            // A reversible flight or jump can still carry a landing proof
            // whose safety depends on current life, including zero damage
            // granted by actual protection.
            offeredLandingRisk = edge.Irreversible || dependsOnLanding && end.Valid && end.Grounded;
            hasOffer = true;
        }

        private NavigationTransition? GroundMountFixture(Player body, CompanionMobilitySnapshot state, Vector2 feet,
            NavigationBudget budget)
        {
            float offset = target.X - feet.X;
            if (!supported || body.mount.Active || body.gravDir < 0 || state.HandBusy || body.noItems || body.cursed ||
                state.Wet || state.GrappleAttached || state.GrappleInFlight || state.Pulley ||
                state.MountChoices == null || state.MountChoices.Length == 0 || hasOffer || route.CorridorLength != 0 ||
                Math.Abs(offset) < 144f ||
                unchecked((int)(Main.GameUpdateCount - nextMountCheck)) < 0 || !budget.TryTiles(160)) return null;
            nextMountCheck = Main.GameUpdateCount + 12;
            int heading = Math.Sign(offset);
            float runway = Math.Min(192f, Math.Abs(offset));
            if (!CompanionGroundRun.TryFlatLane(body, heading * runway, false)) return null;

            var objective = new Vector2(feet.X + heading * runway, feet.Y);
            float best = CompanionGroundRun.DirectTravelTicks(body, state, NavigationAction.Walk, feet, objective);
            if (CanLiftDirectly(body, state, feet))
                best = Math.Min(best, CompanionGroundRun.DirectTravelTicks(body, state, NavigationAction.Flight, feet, objective));
            if (CanTakeDash(body, state))
                best = Math.Min(best, dashPlan.TravelTicks(body, state, feet, objective, false));
            var cell = NavigationTraversal.CellAt(feet);
            NavigationTransition? selected = null;
            foreach (var choice in state.MountChoices)
            {
                if (choice.Compact || !choice.SourceCurrent(body) || choice.RunSpeed <= 0f || choice.Acceleration <= 0f)
                    continue;
                float ticks = 12f + CompanionGroundRun.TravelTicks(runway, choice.RunSpeed, choice.Acceleration,
                    body.velocity.X * heading);
                var edge = new NavigationTransition(NavigationAction.Mount, feet, feet, choice, cell, cell,
                    detail: NavigationTraversalDetail.MountGround);
                if (ticks + 3f >= best || route.IsRejected(edge)) continue;
                var corner = feet - new Vector2(choice.Width * .5f + (heading < 0 ? runway : 0f), choice.Height);
                if (!budget.TryTiles((choice.Height / 16 + 2) * ((choice.Width + (int)runway) / 16 + 2))) break;
                if (!CompanionMobilityGeometry.ClearBody(corner, choice.Width + (int)runway, choice.Height)) continue;
                selected = edge;
                best = ticks;
            }
            return selected;
        }

        private NavigationTransition? LocalFixture(Player body, Vector2 feet, NavigationBudget budget)
        {
            int direction = Math.Sign(target.X - feet.X);
            if (!supported || route.CorridorLength != 0 || Math.Abs(target.X - feet.X) < 18f ||
                !budget.TryTiles(40) || !CompanionDoor.AtHorizontalInlet(body, direction, out var door)) return null;
            var aperture = door.Aperture;
            float farSide = direction > 0 ? aperture.Right : aperture.Left;
            if ((target.X - farSide) * direction < 10f) return null;
            var exit = new Vector2(farSide + direction * (body.width * .5f + 6f), feet.Y);
            return new NavigationTransition(NavigationAction.Door, feet, exit, entryTile: door.Target.ToTileCoordinates());
        }

        private NavigationTransition? LocalRiseFixture(Player body, CompanionMobilityState native, Vector2 feet, NavigationBudget budget)
        {
            var state = native.Observed;
            float rise = (feet.Y - target.Y) * body.gravDir;
            bool pursuingClimb = targetAirborne && Math.Abs(targetVelocity.X) >= .75f &&
                targetVelocity.Y * body.gravDir <= -2f && rise >= 16f;
            if (acceptance.RequiresStableSupport || !targetAirborne && targetVelocity.LengthSquared() < .4f ||
                rise < -6f || route.CorridorLength != 0 || hasOffer || native.AwaitingEquipmentObservation ||
                state.Pulley || state.GrappleAttached || state.GrappleInFlight || state.Track || state.Wet || body.stoned ||
                !(CompanionMotionProfile.Wings(state) || state.RocketAvailable || CompanionMotionProfile.MountFlight(state)) ||
                Math.Abs(target.X - feet.X) <= 8f || StillBlockedByRoof(body, feet) || !budget.TryPredict() ||
                !pursuingClimb && NearLine(body, feet, target) || !budget.TryTiles(40) || !budget.TryPredict(3)) return null;
            // A wall can block the diagonal while the body has a usable
            // vertical inlet. The shared refiner still requires enough real
            // lift, clearance and reserve for this bounded air endpoint.
            float approach = targetAirborne && Math.Abs(targetVelocity.X) >= .75f ? body.width : 0f;
            Vector2 outlet;
            if (pursuingClimb)
            {
                Vector2 delta = target - feet;
                Vector2 nearby = delta.LengthSquared() <= 64f * 64f ? target : feet + Vector2.Normalize(delta) * 64f;
                if (NearLine(body, feet, nearby, wholeLane: true)) return null;
                float outletY = feet.Y - 96f * body.gravDir;
                if (!TryRiseOutlet(body, feet, target.X, outletY, approach, out outlet))
                {
                    // A tall wall can take more than one lift to reach its
                    // rim. Climb only the currently clear column and let
                    // the next observed pose prove its own continuation.
                    outlet.Y = feet.Y - 160f * body.gravDir;
                    if (!NearLine(body, feet, outlet, wholeLane: true))
                    {
                        outlet = new Vector2(feet.X, outlet.Y);
                        if (!NearLine(body, feet, outlet, wholeLane: true)) return null;
                    }
                }
            }
            else
            {
                if (rise > DirectFlightReach - 12f) return null;
                float outletY = target.Y - 12f * body.gravDir;
                if (!TryRiseOutlet(body, feet, target.X, outletY, approach, out outlet) &&
                    (approach == 0f || !TryRiseOutlet(body, feet, target.X, outletY, 0f, out outlet))) return null;
            }
            return new NavigationTransition(NavigationAction.Flight, feet, outlet,
                NavigationTraversal.CellAt(feet), NavigationTraversal.CellAt(outlet));
        }

        private static bool TryRiseOutlet(Player body, Vector2 feet, float goalX, float outletY, float approach, out Vector2 outlet)
        {
            outlet = new Vector2(feet.X + Math.Sign(goalX - feet.X) * Math.Min(approach, Math.Abs(goalX - feet.X)), outletY);
            return NearLine(body, feet, outlet, wholeLane: true) &&
                BoundedFlightLane(body, outlet, new Vector2(goalX, outlet.Y), out _);
        }

        private static bool TryAirOutlet(Player body, Vector2 feet, float goalX, float outletY, out NavigationTransition edge)
        {
            edge = default;
            float offset = goalX - feet.X;
            if (Math.Abs(offset) <= body.width * 3f) return false;
            var outlet = new Vector2(feet.X + MathHelper.Clamp(offset, -96f, 96f), outletY);
            if (!NearLine(body, feet, outlet, wholeLane: true)) return false;
            edge = new NavigationTransition(NavigationAction.Flight, feet, outlet);
            return true;
        }

        private bool RetainFlightOutlet(Player body, Vector2 feet, ref NavigationTransition faster)
        {
            if (!action.BoundedFlight || faster.Detail != NavigationTraversalDetail.FlightDash) return true;
            // Dash changes horizontal momentum. A live destination must
            // still use the receiving height of its current air envelope.
            var lane = new Vector2(faster.To.X, action.Edge.To.Y);
            if (!BoundedFlightLane(body, feet, lane, out var prefix)) return false;
            faster = new NavigationTransition(NavigationAction.Flight, feet, prefix, detail: faster.Detail);
            return true;
        }

        private NavigationTransition? LowClearanceMountExit(Player body, CompanionMobilitySnapshot state, Vector2 feet,
            NavigationBudget budget)
        {
            // Compare the same complete floor lane with both native shapes.
            // A lower endpoint alone cannot justify dropping a mount in
            // front of a solid wall, over a gap, or on the wrong floor.
            if (!state.CanDismount || state.Wet || !body.mount.Active || !supported && !(state.MountFly || state.MountHover) ||
                body.gravDir < 0 || targetAirborne || body.height <= body.DefaultSize.Y ||
                acceptance.Kind != NavigationGoalKind.Follow && !acceptance.RequiresStableSupport ||
                Math.Abs(body.velocity.X) > 1.25f || Math.Abs(body.velocity.Y) > 1.25f) return null;
            float descent = target.Y - feet.Y, offset = target.X - feet.X;
            if (descent < -.5f || descent > 40f || Math.Abs(offset) < body.width || Math.Abs(offset) > 224f) return null;
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            // Ordinary open mounted travel never pays for the unmounted
            // sweep. Confirm that the receiving point excludes this shape.
            var mountedAtGoal = CompanionNativeContact.TopLeft(body, target);
            if (!budget.TryTiles(20) || !budget.TryPredict(1) ||
                CompanionNativeContact.TryMove(body, mountedAtGoal, Vector2.Zero, contact, false, out var mounted) ||
                !mounted.Known) return null;
            var position = body.position;
            float remaining = Math.Max(.05f, descent + .05f);
            while (remaining > 0f)
            {
                float stride = Math.Min(remaining, 8f);
                if (!budget.TryTiles(20) || !budget.TryPredict(1) ||
                    !CompanionNativeContact.TryMove(body, position, new Vector2(0, stride), contact, false, out var landing) ||
                    Math.Abs(landing.Position.X - position.X) > .05f ||
                    !CompanionMobilityGeometry.ClearBody(landing.Position, body.width, body.height)) return null;
                position = landing.Position;
                if (landing.Ground) break;
                remaining -= stride;
                if (remaining <= 0f) return null;
            }
            Vector2 foot = position + new Vector2(body.width * .5f, body.height);
            if (Math.Abs(foot.Y - target.Y) > .5f) return null;
            int width = (int)body.DefaultSize.X, height = (int)body.DefaultSize.Y;
            var normalPosition = foot - new Vector2(width * .5f, height);
            var ground = CompanionNativeContact.PlatformContact.Geometry(true);
            int count = (int)Math.Ceiling(Math.Abs(offset) / 8f);
            Vector2 step = new Vector2(offset / count, 1f);
            for (int i = 0; i < count; i++)
            {
                if (!budget.TryTiles(24) || !budget.TryPredict(1) ||
                    !CompanionNativeContact.TryMoveShape(body, width, height, normalPosition, step, ground, false, out var walking) ||
                    !walking.Ground || Vector2.DistanceSquared(walking.Position, normalPosition + new Vector2(step.X, 0)) > .0025f ||
                    CompanionMobilityGeometry.TouchesLava(walking.Position, width, height) ||
                    CompanionMobilityGeometry.TouchesShimmer(walking.Position, width, height)) return null;
                normalPosition = walking.Position;
            }
            if (!supported)
            {
                var touchdown = new NavigationTransition(NavigationAction.Flight, feet, foot,
                    NavigationTraversal.CellAt(feet), NavigationTraversal.CellAt(foot));
                return route.IsRejected(touchdown) ? (NavigationTransition?)null : touchdown;
            }
            // Request the native operation only from proven support. Its
            // controller rechecks CanDismount before delivering the input.
            var exit = new NavigationTransition(NavigationAction.Dismount, feet, feet);
            if (route.IsRejected(exit)) return null;
            route.ParkMountForStand(state.MountType, target);
            return exit;
        }

        private NavigationTransition? ObstructedMountDismount(Player body, CompanionMobilitySnapshot state, Vector2 feet,
            NavigationBudget budget)
        {
            if (!acceptance.RequiresStableSupport || state.Wet || !(state.MountFly || state.MountHover) ||
                route.CorridorLength != 0 || pendingSince == 0 || Main.GameUpdateCount - pendingSince < 24 ||
                Math.Abs(target.Y - feet.Y) < 64f) return null;
            if (!supported)
            {
                // Bring the existing flying shape to a receiving floor
                // before asking the native mount to change the body.
                var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
                if (Math.Abs(body.velocity.Y) > 1f || !budget.TryTiles(96) || !budget.TryPredict(6)) return null;
                Vector2 position = body.position;
                var move = new Vector2(0f, 6f * body.gravDir);
                for (int probe = 0; probe < 6; probe++)
                {
                    if (!CompanionNativeContact.TryMove(body, position, move, contact, false, out var landing) ||
                        !CompanionMobilityGeometry.ClearBody(landing.Position, body.width, body.height)) return null;
                    position = landing.Position;
                    if (!landing.Ground) continue;
                    var exit = position + new Vector2(body.width * .5f, body.gravDir > 0 ? body.height : 0);
                    return new NavigationTransition(NavigationAction.Flight, feet, exit,
                        NavigationTraversal.CellAt(feet), NavigationTraversal.CellAt(exit));
                }
                return null;
            }
            if (!state.CanDismount || DirectGroundedFlightLane(body, feet, target)) return null;
            // The next search uses the actual native dismount and support.
            var dismount = new NavigationTransition(NavigationAction.Dismount, feet, feet);
            if (route.IsRejected(dismount)) return null;
            route.ParkMountForStand(state.MountType, target);
            return dismount;
        }

        private bool TryPrepareRescue(Player body, CompanionMobilityState native, Vector2 feet, NavigationBudget budget)
        {
            var state = native.Observed;
            int horizon = Math.Min(budget.PredictionsRemaining, CompanionFallRisk.RescueHorizon);
            if (rescuing || supported || state.Wet || state.Pulley || state.GrappleAttached || state.GrappleInFlight ||
                native.AwaitingEquipmentObservation || !CompanionFallRisk.MayNeedRescue(body) ||
                lastRescue != 0 && unchecked(Main.GameUpdateCount - lastRescue) < 12 ||
                horizon == 0 || !budget.TryPredict(horizon)) return false;
            if (!CompanionFallRisk.Threatened(body, horizon, out var contact)) return false;
            if (CompanionMotionProfile.CanFly(state) && CompanionMotionAction.ClearVertical(body, -(int)body.gravDir))
            {
                rescue = new NavigationTransition(NavigationAction.Flight, feet, feet - new Vector2(0, 48f * body.gravDir));
            }
            else if (state.ExtraJumps > 0 && CompanionMotionAction.ClearVertical(body, -(int)body.gravDir))
            {
                // An observed saved extra jump owns its ordinary release
                // and ignition just like every other native jump action.
                rescue = new NavigationTransition(NavigationAction.Jump, feet, feet - new Vector2(0, 48f * body.gravDir));
            }
            else
            {
                if (state.HookRange <= 0f || !budget.TryTiles(1200)) return false;
                long reads = 0;
                var item = body.QuickGrapple_GetItemToUse();
                if (rescueHook == null) rescueHook = new SmartFallGrapple();
                var plan = rescueHook.Find(body, item, contact, ref reads);
                if (!plan.Found) return false;
                rescue = new NavigationTransition(NavigationAction.Hook, feet, plan.Target, exitTile: plan.Target.ToTileCoordinates());
            }
            lastRescue = Main.GameUpdateCount;
            rescuePending = true;
            return true;
        }

        private bool TryDirect(Player body, CompanionMobilityState native, Vector2 feet, bool emergency, out NavigationTransition edge)
        {
            edge = default;
            var state = native.Observed;
            if (state.Wet && !state.Shimmer && ((feet.Y - target.Y) * body.gravDir <= 12f ||
                CompanionMotionAction.CanClimbWater(state, supported) || Math.Abs(feet.X - target.X) > 24f) &&
                DirectReady(body, state, feet, target, DirectKind.Swim, emergency) && NearLine(body, feet, target))
            {
                edge = new NavigationTransition(NavigationAction.Swim, feet, target);
                return true;
            }
            var groundTarget = new Vector2(target.X, feet.Y);
            bool walk = DirectWalk(body, feet, state, target.X, LocalSpacing(body), targetVelocity.X, emergency);
            // Going back toward the same divider after a rejected launch
            // can undo the approach before an alternate launch is refined.
            // A complete nearby lane still permits an immediate reversal.
            if (walk && route?.HasRejectedLaunchNearby(feet) == true &&
                !CompanionGroundRun.TryFlatLane(body, target.X - feet.X, false)) walk = false;
            float horizontal = Math.Abs(target.X - feet.X);
            float rise = (feet.Y - target.Y) * body.gravDir;
            bool separatedSupport = supported && !targetAirborne && Math.Abs(rise) > 24f;
            if (walk && separatedSupport && !emergency)
            {
                // A projected X advance across a support boundary can
                // enter a pocket with no route toward the owner. Keep only
                // the proved flat approach while the route locates its inlet.
                walk = !acceptance.RequiresStableSupport && ReversibleFollowRun(body, feet);
            }
            // A short native-clear downward prefix needs no lift to start.
            // Rank it alongside a prepared dash, as with other air input.
            bool descending = !supported && (rise < -18f && horizontal <= 48f || state.MountHover && rise < -18f ||
                state.MountHover && !targetAirborne && rise < -.2f) &&
                !state.Wet && !state.Pulley && !state.GrappleAttached &&
                !native.AwaitingEquipmentObservation && (CompanionFallRisk.ImmuneToDrop(body) || state.MountHover) &&
                DirectReady(body, state, feet, target, DirectKind.Flight, emergency) && NearLine(body, feet, target);
            bool runway = false;
            if (walk && Math.Abs(rise) <= 8f && horizontal > 104f && CompanionMotionProfile.CanFly(state))
            {
                // A horizontal speed advantage can justify lift on an open
                // run. A nearby upcoming ledge belongs to the plan instead
                // of a cruise that changes its required approach posture.
                float lookAhead = Math.Max(body.width * 2f, Math.Abs(targetVelocity.X) * 12f);
                float span = Math.Min(192f, horizontal + lookAhead);
                runway = CompanionGroundRun.TryFlatLane(body, Math.Sign(target.X - feet.X) * span, false);
            }
            bool flight = descending || !native.AwaitingEquipmentObservation && (!walk || rise > 24f || runway) && rise > -18f &&
                DirectReady(body, state, feet, target, DirectKind.Flight, emergency) &&
                CanLiftDirectly(body, state, feet);
            Vector2 flightTarget = target;
            if (flight && !emergency && !runway && targetContactKnown)
            {
                // A launch spends the present support and reserve. A distant
                // air target may use a short verified continuation only from
                // an already airborne body, while its separate search runs.
                bool alignedRise = rise > 24f && horizontal <= body.width * .5f && targetAirborne;
                if (!alignedRise)
                    flight = !targetAirborne || supported
                        ? DirectGroundedFlightLane(body, feet, target, climbBesideLedge: !targetAirborne)
                        : BoundedFlightLane(body, feet, target, out flightTarget);
            }
            bool dash = !native.AwaitingEquipmentObservation && CanTakeDash(body, state) &&
                DirectReady(body, state, feet, supported ? groundTarget : target, supported ? DirectKind.Dash : DirectKind.FlightDash, emergency);
            if (separatedSupport && !emergency) dash = false;
            if (!(walk || flight || dash)) return false;
            if (flight && rise > 24f)
            {
                // This candidate advances the unresolved rise. Don't rank
                // its climb against the time for a ground-only prefix.
                var airDetail = !supported && dash && dashPlan.TravelTicks(body, state, feet, target, true) + 2f <
                    CompanionGroundRun.DirectTravelTicks(body, state, NavigationAction.Flight, feet, target)
                    ? NavigationTraversalDetail.FlightDash : NavigationTraversalDetail.None;
                edge = new NavigationTransition(NavigationAction.Flight, feet, flightTarget, detail: airDetail);
                return true;
            }
            // Compare travel tools over the same local ground run while the
            // real two-dimensional owner location remains a planner input.
            Vector2 comparison = supported && (walk || dash) ? groundTarget : target;
            var kind = walk ? NavigationAction.Walk : NavigationAction.Flight;
            float best = walk ? CompanionGroundRun.DirectTravelTicks(body, state, kind, feet, comparison) : float.PositiveInfinity;
            float hold = action.Id != 0 && action.Direct && !action.LosingProgress ? 2f : 0f;
            if (flight)
            {
                float time = CompanionGroundRun.DirectTravelTicks(body, state, NavigationAction.Flight, feet, comparison);
                if (time + hold < best)
                {
                    kind = NavigationAction.Flight;
                    best = time;
                }
            }
            var detail = NavigationTraversalDetail.None;
            if (dash && dashPlan.TravelTicks(body, state, feet, comparison, !supported) + hold < best)
            {
                if (supported) kind = NavigationAction.Dash;
                else { kind = NavigationAction.Flight; detail = NavigationTraversalDetail.FlightDash; }
            }
            if (kind == NavigationAction.Flight && !flight && detail != NavigationTraversalDetail.FlightDash) return false;
            edge = new NavigationTransition(kind, feet, kind == NavigationAction.Flight ? flightTarget : groundTarget, detail: detail);
            return true;
        }

        private bool ReversibleFollowRun(Player body, Vector2 feet)
        {
            if (route?.ContinuingCapacity == true ||
                (target.Y - feet.Y) * body.gravDir > 24f && route?.HasRejectedDescentNearby(feet) == true) return false;
            float delta = target.X - feet.X;
            float span = Math.Min(Math.Abs(delta), Math.Max(42f, body.width * 2f + Math.Abs(body.velocity.X) * 6f));
            return CompanionGroundRun.TryFlatLane(body, Math.Sign(delta) * span, true);
        }

        private bool CanTakeDash(Player body, CompanionMobilitySnapshot state) =>
            dashPreparedUntil != 0 && unchecked((int)(dashPreparedUntil - Main.GameUpdateCount)) >= 0 &&
            dashPlan.CanLaunch(body, state, supported, Math.Sign(target.X - body.Center.X), target.X, false);

        private bool CanLiftDirectly(Player body, CompanionMobilitySnapshot state, Vector2 feet)
        {
            float rise = (feet.Y - target.Y) * body.gravDir;
            // Finite unprotected launch needs the shared native refinement
            // to a safe contact or controlled reserve. Steering an already
            // airborne body remains available while that route is sought.
            if (supported && (!CompanionFallRisk.ImmuneToDrop(body) || body.stoned)) return false;
            if (!CompanionMotionProfile.CanFly(state) || StillBlockedByRoof(body, feet) ||
                supported && rise <= 24f && !NearLine(body, feet, feet - new Vector2(0f, 18f * body.gravDir)))
                return false;
            // A newly mounted body can have genuine open vertical clearance
            // even when the current wall blocks every diagonal first step.
            return NearLine(body, feet, target) || !supported && rise > 24f && CompanionMotionProfile.MountFlight(state) &&
                CompanionMotionAction.ClearVertical(body, -(int)body.gravDir);
        }

        private bool NeedsFlightMount(Player body, CompanionMobilitySnapshot state, Vector2 feet)
        {
            if (supported || body.mount.Active || state.MountChoices == null || state.UnlimitedWings || state.Wet ||
                state.Pulley || state.GrappleAttached || state.GrappleInFlight) return false;
            float rise = (feet.Y - target.Y) * body.gravDir;
            float upwardSpeed = Math.Max(0f, -body.velocity.Y * body.gravDir);
            float coast = upwardSpeed * upwardSpeed / (2f * Math.Max(.05f, body.gravity));
            float available = state.WingTime + (state.RocketAvailable ? (state.RocketTime + 1) * Math.Max(8, state.RocketDelay) : 0);
            // Keep an active native wing as the local prefix. Ask the same
            // route for a mounted continuation before its observed reserve
            // can no longer reach the higher moving objective.
            if (rise <= 40f || rise + 20f <= coast + available * Math.Max(3f, state.JumpSpeed)) return false;
            foreach (var choice in state.MountChoices)
                if (choice.CanFly) return true;
            return false;
        }

        private bool StillBlockedByRoof(Player body, Vector2 feet)
        {
            if (!hasBlockedRoof) return false;
            float center = blockedRoof.X + body.width * .5f;
            // Releasing lift often separates the body from the exact
            // contact for a few frames. Recheck that contact, since checking
            // only the new pose would immediately retry the same ceiling.
            if (Math.Abs(feet.X - center) <= 16f && Math.Abs(target.X - blockedRoofGoal.X) <= 64f &&
                (target.Y - feet.Y) * body.gravDir < -12f)
            {
                var rise = new Vector2(0, -6f * body.gravDir);
                if (!CompanionNativeContact.TryMove(body, blockedRoof, rise,
                    CompanionNativeContact.PlatformContact.Native(body, false, false), false, out var step) ||
                    Math.Abs(step.Position.Y - blockedRoof.Y) < 3f) return true;
            }
            hasBlockedRoof = false;
            return false;
        }

        private bool DirectWalk(Player body, Vector2 feet, CompanionMobilitySnapshot state, float x, float band, float speed, bool emergency)
        {
            if (!supported || state.GrappleAttached || state.Pulley || state.Track ||
                !DirectReady(body, state, feet, new Vector2(x, feet.Y), DirectKind.Walk, emergency)) return false;
            int direction = CompanionMotionProfile.Steer(body, state, x, speed, band, false);
            if (direction == 0) return false;
            return WalkStride(body, direction, Math.Max(7f, Math.Abs(body.velocity.X) + 2f)) &&
                (emergency || !WalkWouldLeaveSupport(body, direction));
        }

        private static bool WalkWouldLeaveSupport(Player body, int direction) =>
            direction != 0 && CompanionGroundRun.BrakingRoom(body, direction, Math.Max(.5f, Math.Abs(body.velocity.X)), 0,
                includeForwardStride: true) == CompanionBrakingRoom.Ledge;

        private static bool WalkStride(Player body, int direction, float stride) =>
            CompanionMotionAction.ClearAhead(body, direction, stride, true) ||
                CompanionGroundRun.HasShallowStepOff(body, direction) &&
                CompanionMotionAction.ClearAhead(body, direction, stride, false, allowSteps: true);

        private void RememberDirectFailure(Player body, CompanionMobilitySnapshot state, Vector2 feet)
        {
            var kind = action.Edge.Kind == NavigationAction.Walk ? DirectKind.Walk : action.Edge.Kind == NavigationAction.Dash ? DirectKind.Dash :
                action.Edge.Kind == NavigationAction.Swim ? DirectKind.Swim :
                action.Edge.Kind == NavigationAction.Dismount ? DirectKind.Dismount :
                action.Edge.Detail == NavigationTraversalDetail.FlightDash ? DirectKind.FlightDash : DirectKind.Flight;
            Vector2 goal = action.ProgressTarget;
            int direction = Math.Sign(goal.X - feet.X);
            int elevation = Elevation(goal, feet);
            float contactY = elevation == 0 ? -body.height * .5f * body.gravDir :
                elevation * (elevation * body.gravDir < 0f ? body.height + 5f : 8f);
            Point contact = NavigationTraversal.CellAt(feet + new Vector2(direction * (body.width * .5f + 6f), contactY));
            directFailures[(int)kind] = new DirectFailure
            {
                Until = Main.GameUpdateCount + 36, Position = feet, Supported = supported,
                Contact = contact, Direction = direction, Elevation = elevation, Width = body.width, Height = body.height,
                Source = DirectSource(state, kind), FootVersion = TerrainVersion(NavigationTraversal.CellAt(feet)),
                ContactVersion = TerrainVersion(contact)
            };
        }

        private bool DirectReady(Player body, CompanionMobilitySnapshot state, Vector2 feet, Vector2 goal, DirectKind kind, bool emergency)
        {
            if (!emergency && route != null && (kind == DirectKind.Walk || kind == DirectKind.Dash ||
                !supported && (kind == DirectKind.Flight || kind == DirectKind.FlightDash)) &&
                route.HasBlockedPhysicalInlet && route.BlockedPhysicalInlet(new NavigationTransition(
                    kind == DirectKind.Walk || kind == DirectKind.Dash ? NavigationAction.Walk : NavigationAction.Flight,
                    feet, goal), CompanionMotionProfile.Read(body, state, supported))) return false;
            // Retry only the failed input at this local contact. A stalled
            // launch must never occupy the next known horizontal stride.
            var failure = directFailures[(int)kind];
            return emergency || failure.Until == 0 || unchecked((int)(Main.GameUpdateCount - failure.Until)) >= 0 ||
                failure.Supported != supported || failure.Width != body.width || failure.Height != body.height ||
                Vector2.DistanceSquared(feet, failure.Position) > 24f * 24f || failure.Direction != Math.Sign(goal.X - feet.X) ||
                failure.Elevation != Elevation(goal, feet) || failure.Source != DirectSource(state, kind) ||
                failure.FootVersion != TerrainVersion(NavigationTraversal.CellAt(failure.Position)) ||
                failure.ContactVersion != TerrainVersion(failure.Contact);
        }

        private static int Elevation(Vector2 goal, Vector2 feet) => Math.Abs(goal.Y - feet.Y) > 16f ? Math.Sign(goal.Y - feet.Y) : 0;

        private int TerrainVersion(Point cell) => world?.EditVersion(cell) ?? 0;

        private static int DirectSource(CompanionMobilitySnapshot state, DirectKind kind)
        {
            if (kind == DirectKind.Dash) return state.DashType;
            if (kind == DirectKind.Walk || kind == DirectKind.Dismount) return state.MountType;
            if (kind == DirectKind.Swim) return state.MountType * 2 + (state.CanSwim ? 1 : 0);
            return unchecked((((state.MountType * 397 + state.Wings) * 397 + state.RocketBoots) * 397 + state.DashType) * 4 +
                (state.RocketAvailable ? 1 : 0) + (state.CarpetReady ? 2 : 0));
        }

        private bool CloseTarget(Player body, Vector2 feet)
        {
            // A nearby airborne owner still needs the original hover input
            // on the next update. Idle would spend that frame falling.
            if (keepAirContact || Math.Abs(feet.X - target.X) > LocalSpacing(body) || Math.Abs(feet.Y - target.Y) > acceptance.Vertical ||
                acceptance.RequiresStableSupport && !supported ||
                !targetAirborne && !supported && body.mount.CanHover() && (target.Y - feet.Y) * body.gravDir > .2f) return false;
            // A short same-floor distance can still cross a divider. A flat
            // lane or native stair sweep must connect the two contact points.
            if (supported) return CompanionGroundRun.ConnectGroundTarget(body, target);
            return NearLine(body, feet, target, wholeLane: true);
        }

        private float LocalSpacing(Player body) => ArrivalSpacing(body, spacing, targetAirborne, targetVelocity.X);

        private float ArrivalSpacing(Player body, float band, bool airborne, float speed)
        {
            // When the owner has stopped, the body settles toward the inner
            // part of its following band. Moving input keeps the extra room
            // for native braking and matches the observed owner velocity.
            return supported && !airborne && band >= 30f && Math.Abs(speed) < .4f ? band - body.width * .4f : band;
        }

        private Vector2 LiveTarget(Player body, Vector2 feet)
        {
            bool walk = action.Edge.Kind == NavigationAction.Walk;
            var destination = walk || action.Edge.Kind == NavigationAction.Dash ? new Vector2(target.X, feet.Y) : target;
            if (!walk && action.Edge.Kind != NavigationAction.Flight) return destination;
            float dx = target.X - feet.X;
            if (Math.Abs(dx) <= spacing + 12f || Math.Abs(targetVelocity.X) < 1f) return destination;
            float lead = MathHelper.Clamp(targetVelocity.X * 2f, -12f, 12f);
            // Follow only the short observed lane. GroundInput still owns
            // braking and support, and planned detours never lead the owner.
            if (dx * lead <= 0f || Math.Abs(dx) > 56f) return destination;
            if (walk)
            {
                if (!CompanionGroundRun.TryFlatLane(body, dx + lead, false)) return destination;
            }
            else if (!NearLine(body, feet, target + new Vector2(lead, 0f), wholeLane: true)) return destination;
            return destination + new Vector2(lead, 0f);
        }

        private static bool NearLine(Player body, Vector2 from, Vector2 to, bool wholeLane = false)
        {
            Vector2 direction = to - from;
            float length = direction.Length();
            if (length <= 1f) return true;
            int steps = wholeLane ? (int)Math.Ceiling(length / 18f) : 1;
            Vector2 passage = direction * Math.Min(1f / steps, 18f / length);
            Vector2 position = CompanionNativeContact.TopLeft(body, from);
            var platforms = CompanionNativeContact.PlatformContact.Native(body, false, false);
            for (int i = 0; i < steps; i++)
            {
                if (!CompanionNativeContact.TryMove(body, position, passage, platforms, false, out var contact) ||
                    Vector2.DistanceSquared(contact.Position, position + passage) > 5f * 5f ||
                    !(body.lavaImmune || body.lavaTime > 24 || body.lavaWet) &&
                        CompanionMobilityGeometry.TouchesLava(contact.Position, body.width, body.height) ||
                    CompanionMobilityGeometry.TouchesShimmer(contact.Position, body.width, body.height)) return false;
                position = contact.Position;
            }
            return !wholeLane || Vector2.DistanceSquared(position, CompanionNativeContact.TopLeft(body, to)) <= 5f * 5f;
        }

        private const float DirectFlightReach = 320f;

        private static bool BoundedFlightLane(Player body, Vector2 feet, Vector2 destination, out Vector2 prefix)
        {
            Vector2 offset = destination - feet;
            prefix = offset.LengthSquared() <= DirectFlightReach * DirectFlightReach ? destination :
                feet + Vector2.Normalize(offset) * DirectFlightReach;
            return NearLine(body, feet, prefix, wholeLane: true);
        }

        private static bool FlightConnectsLiveBand(Player body, Vector2 feet, Vector2 destination) =>
            Math.Abs(feet.Y - destination.Y) <= body.height * .6f &&
            Vector2.DistanceSquared(feet, destination) <= DirectFlightReach * DirectFlightReach &&
            NearLine(body, feet, destination, wholeLane: true);

        private static bool DirectGroundedFlightLane(Player body, Vector2 feet, Vector2 destination, bool climbBesideLedge = true)
        {
            if (Vector2.DistanceSquared(feet, destination) > DirectFlightReach * DirectFlightReach) return false;
            if (NearLine(body, feet, destination, wholeLane: true)) return true;
            if (!climbBesideLedge || (feet.Y - destination.Y) * body.gravDir <= 16f) return false;
            // The native flight input can clear a bank in the open column
            // before moving sideways onto it. Qualify both parts of that
            // maneuver when a diagonal line cuts through the bank itself.
            float lip = destination.Y - 8f * body.gravDir;
            var aboveLaunch = new Vector2(feet.X, lip);
            var aboveGoal = new Vector2(destination.X, lip);
            return NearLine(body, feet, aboveLaunch, wholeLane: true) &&
                NearLine(body, aboveLaunch, aboveGoal, wholeLane: true) && NearLine(body, aboveGoal, destination, wholeLane: true);
        }

        private static bool SameLocalTarget(Vector2 previous, Vector2 current) =>
            (int)(previous.X / 64f) == (int)(current.X / 64f) && (int)(previous.Y / 32f) == (int)(current.Y / 32f);
        private static bool ReachableEntry(Vector2 feet, NavigationTransition edge) =>
            CompanionMotionAction.Near(feet, edge.From, edge.Kind == NavigationAction.Walk ? 48f : 36f, 24f);
        private static bool Terminal(CompanionActionOutcome outcome) => outcome == CompanionActionOutcome.Complete ||
            outcome == CompanionActionOutcome.Blocked || outcome == CompanionActionOutcome.Rejected ||
            outcome == CompanionActionOutcome.Suspended || outcome == CompanionActionOutcome.Superseded;
    }
}
