using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // The approach is disposable. A submitted operation belongs to its
        // body and command until that native operation ends, even if danger
        // interrupts steering or a same-site replacement takes the task.
        private struct Facility
        {
            internal CompanionMovementActivation Action;
            internal Vector2 Entry, Target, Exit;
            internal Point? Source, Destination;
            internal CompanionPortalPair Portal;
            internal int Slot;
        }

        private struct Transit
        {
            internal Facility Link;
            internal Guid Job;
            internal int Sequence, PositionRevision;
            internal long Generation;
            internal bool Matches(CompanionMobilityState native) =>
                Sequence != 0 && Sequence == native.Sequence && Generation == native.Generation &&
                Link.Action == native.Action && Link.Target == native.Target && Link.Source == native.PylonSource;
        }

        private Facility approach;
        private Transit transit, receipt;
        private CompanionTravelMethod facilityMethod;
        private Guid facilityJob;
        private Point? requiredSource, requiredDestination;
        private long facilityGeneration;
        private int knownPylons;
        private uint? surveyedAt, refusedAt, transferredAt;
        private Vector2 surveyGoal, transferGoal, transferOrigin;
        private uint? lastApproachAt;
        private float nearestApproach;
        private int pylonRefusals, missingSurveys;
        internal enum PylonFailure { None, Unavailable, Rejected, Unconfirmed, Approach }
        private PylonFailure failedTrip;
        internal PylonFailure RequiredTripFailure(Guid job) =>
            job == facilityJob && facilityMethod == CompanionTravelMethod.RequirePylon && !PylonConfirmed
                ? failedTrip : PylonFailure.None;

        internal int PylonCandidates { get; private set; }
        // Per decision: survey work only. Dispatch revalidates the selected
        // endpoints without repeating any table-wide discovery.
        internal int FacilitySurveys, FacilitySwitchCells, FacilityCircuits, FacilityPortalSlots, FacilityPylonPairs;
        internal int FacilityPortalLandings;
        internal bool PylonConfirmed => HasTaskPylonReceipt(facilityJob, requiredSource, requiredDestination);
        internal bool HasTaskPylonReceipt(Guid job, Point? source, Point? destination) =>
            receipt.Sequence != 0 && receipt.Job == job && receipt.Generation == generation &&
            (!source.HasValue || receipt.Link.Source == source) && (!destination.HasValue || receipt.Link.Destination == destination);

        internal bool HasTaskPylonPending(Guid job, CompanionMobilityState native) =>
            job != Guid.Empty && transit.Job == job && transit.Link.Action == CompanionMovementActivation.Pylon &&
            transit.Matches(native) && (native.Result == CompanionMobilityResult.Started || native.Result == CompanionMobilityResult.Completed);

        internal void CarryPylonReceipt(Guid previousJob, Guid nextJob)
        {
            if (previousJob == Guid.Empty || nextJob == Guid.Empty) return;
            if (transit.Job == previousJob && transit.Link.Action == CompanionMovementActivation.Pylon) transit.Job = nextJob;
            if (receipt.Job == previousJob) receipt.Job = nextJob;
        }

        private void ResetFacilities()
        {
            approach = default;
            surveyedAt = null;
            lastApproachAt = null;
            PylonCandidates = 0;
        }

        private void ObserveFacilities(Player body, CompanionMobilityState native, CompanionTravelMethod method,
            Point? source, Point? destination, Guid job, bool hasTravel)
        {
            FacilitySurveys = FacilitySwitchCells = FacilityCircuits = FacilityPortalSlots = FacilityPylonPairs = FacilityPortalLandings = 0;
            if (!hasTravel) job = Guid.Empty;
            if (facilityGeneration != native.Generation)
            {
                facilityGeneration = native.Generation;
                transit = receipt = default;
                transferredAt = refusedAt = null;
                pylonRefusals = missingSurveys = 0;
                failedTrip = PylonFailure.None;
                ResetFacilities();
            }
            if (facilityMethod != method || requiredSource != source || requiredDestination != destination || facilityJob != job)
            {
                ResetFacilities();
                pylonRefusals = missingSurveys = 0;
                failedTrip = PylonFailure.None;
                refusedAt = null;
                facilityMethod = method;
                requiredSource = source;
                requiredDestination = destination;
                facilityJob = job;
            }
            if (transit.Sequence == 0) return;
            bool same = transit.Matches(native);
            if (same && native.Result == CompanionMobilityResult.Started) return;
            // A packet in the socket queue, an item animation and another
            // player's warp cannot prove this operation. Only the native hook
            // records completion on a real displacement at the expected exit.
            if (same && native.Result == CompanionMobilityResult.Completed &&
                native.PositionRevision == unchecked(transit.PositionRevision + 1))
            {
                if (transit.Link.Action == CompanionMovementActivation.Pylon) receipt = transit;
                transferGoal = surveyGoal;
                transferOrigin = transit.Link.Entry;
                transferredAt = Main.GameUpdateCount;
                pylonRefusals = 0;
                ClearProgram();
                ResetRouteTask();
                ResetFacilities();
                supported = CompanionNativeContact.ObservedSupport(body);
                hasSupportedFeetY = false;
            }
            else if (!same || native.Result == CompanionMobilityResult.Rejected)
            {
                // A deferred frame did not start an operation. Only a
                // matching rejection consumes a retry, never a temporary
                // takeover, the in-flight wait or a different command.
                bool unconfirmed = same && native.FacilitySent;
                if (transit.Job == facilityJob && transit.Link.Action == CompanionMovementActivation.Pylon)
                {
                    if (unconfirmed || !same && native.PositionRevision != transit.PositionRevision)
                        failedTrip = PylonFailure.Unconfirmed;
                    else if (same && !native.PylonRequested) failedTrip = PylonFailure.Unavailable;
                    else if (same && ++pylonRefusals >= 3) failedTrip = PylonFailure.Rejected;
                }
                refusedAt = Main.GameUpdateCount;
                ResetFacilities();
            }
            transit = default;
        }

        private bool TryFacilities(Player body, CompanionMobilityState native, ref Vector2 feetGoal,
            ref NavigationAcceptance desired, ref CompanionMobilityFrame frame)
        {
            if (desired.Kind != NavigationGoalKind.FixedStand && desired.Kind != NavigationGoalKind.Follow) return false;
            if (transit.Sequence != 0) return true;
            bool require = facilityMethod == CompanionTravelMethod.RequirePylon;
            var state = native.Observed;
            if (require && !PylonConfirmed && requiredDestination.HasValue &&
                native.AmbiguousPylonExit(requiredDestination.Value)) failedTrip = PylonFailure.Unconfirmed;
            if (require && failedTrip != PylonFailure.None && !PylonConfirmed) return true;
            if (facilityMethod == CompanionTravelMethod.Walk || require && PylonConfirmed ||
                body.gravDir < 0 || body.IsRidingTracks || state.GrappleAttached || state.GrappleInFlight ||
                state.Pulley || state.Shimmer || native.AwaitingEquipmentObservation) return false;

            uint now = Main.GameUpdateCount;
            if (transferredAt.HasValue && now - transferredAt.Value < 45) return false;
            if (refusedAt.HasValue && now - refusedAt.Value < (pylonRefusals >= 3 ? 600 : pylonRefusals == 2 ? 120 : 45)) return require;
            Vector2 feet = body.Bottom;
            float distance = Vector2.Distance(feet, feetGoal);
            if (!require && (distance < 96f || Vector2.DistanceSquared(feetGoal, surveyGoal) > 96f * 96f))
            {
                // Drop stale steering now. Reversals and threshold crossings
                // must not force a full discovery on every owner update.
                approach = default;
                lastApproachAt = null;
                PylonCandidates = 0;
                if (distance < 96f) return false;
            }
            int registrations = Main.PylonSystem?.Pylons?.Count ?? 0;
            if (!surveyedAt.HasValue || now - surveyedAt.Value >= 15 || knownPylons != registrations)
            {
                ++FacilitySurveys;
                surveyedAt = now;
                surveyGoal = feetGoal;
                knownPylons = registrations;
                Facility prior = approach;
                approach = default;
                PylonCandidates = 0;
                float best = require ? float.MaxValue : distance - desired.Horizontal;
                if (facilityMethod != CompanionTravelMethod.ForbidPylon && registrations >= 2)
                    SurveyPylons(body, native, feetGoal, ref best);
                if (!require) SurveyOtherFacilities(body, native, feetGoal, distance, ref best);
                if (require && approach.Action == CompanionMovementActivation.None)
                {
                    if (++missingSurveys >= 3) failedTrip = PylonFailure.Unavailable;
                }
                else missingSurveys = 0;
                // Polling and the worker now target the local inlet. Never
                // keep a prefix leading to an obsolete entrance or endpoint.
                if (prior.Action != approach.Action || prior.Entry != approach.Entry)
                {
                    DiscardRoute();
                    ClearProgram();
                    lastApproachAt = null;
                }
            }

            if (approach.Action == CompanionMovementActivation.None) return require;
            var link = approach;
            if (link.Action == CompanionMovementActivation.Pylon)
            {
                if (!PylonReady(body, native, ref frame, out bool inRange)) return true;
                if (inRange) return SubmitFacility(link, native, ref frame);
            }
            else if (ExecuteOtherFacility(body, native, link, ref frame)) return true;

            float remaining = Vector2.Distance(feet, link.Entry);
            if (!lastApproachAt.HasValue || remaining + 8 < nearestApproach)
            {
                nearestApproach = remaining;
                lastApproachAt = now;
            }
            else if (now - lastApproachAt.Value >= 240 && routeJobId < 0 && route == null && !AwaitingRouteCell.HasValue)
            {
                if (require) failedTrip = PylonFailure.Approach;
                refusedAt = now;
                ResetFacilities();
                DiscardRoute();
                ClearProgram();
                return require;
            }

            // This is a steering target only. TaskArrived, travel receipts
            // and the follow trail retain the original destination.
            feetGoal = link.Entry;
            desired = new NavigationAcceptance(NavigationGoalKind.Waypoint, 3f);
            return false;
        }

        private bool SubmitFacility(Facility link, CompanionMobilityState native, ref CompanionMobilityFrame frame)
        {
            if (native.Result == CompanionMobilityResult.Started) return true;
            StopFlight();
            ClearProgram();
            frame.Activation = link.Action;
            frame.Sequence = ++sequence;
            frame.ActionId = pendingAction = ++actionId;
            frame.PylonSource = link.Source;
            frame.Portal = link.Portal;
            if (link.Action == CompanionMovementActivation.Teleporter) frame.PadOffset = link.Exit - link.Entry;
            frame.WorldX = link.Target.X;
            frame.WorldY = link.Target.Y;
            frame.ItemSlot = link.Slot;
            transit = new Transit { Link = link, Generation = native.Generation, Sequence = frame.Sequence,
                Job = facilityJob, PositionRevision = native.PositionRevision };
            return true;
        }
    }
}
