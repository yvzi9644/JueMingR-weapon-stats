using System;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // Only delivered local inputs can start an attempt. Standing still,
        // arbitration deferrals, a pending world receipt and a tactical turn
        // cannot by themselves condemn a route or a movement ability.
        private const int FailureLife = 180, FailureSlots = 6;
        private struct FailedStep
        {
            public Vector2 Origin, Goal;
            public int Input, Terrain, StalledMount;
            public long Progress;
            public uint At;
        }

        private FailedStep[] failures;
        private int failureCount, failureCursor;
        private int attemptInput, attemptFrames, capability, deliveredInput;
        private CompanionMountChoice[] observedMounts;
        private int observedHook, observedWings;
        private Vector2 departureFeet, attemptFeet, attemptGoal;
        private FailedStep returnCandidate;
        private CompanionRoutePath attemptedPath;
        private int attemptedSegment;
        private bool leftFloor;
        private uint lastAttempt;
        private int blockedInput;
        private uint blockedAt;
        private long blockedProgress;
        private Vector2 blockedGoal;
        private bool changingStep;
        private struct Turn
        {
            public Vector2 Feet, Goal;
            public uint At;
            public long Progress;
            public int Direction;
        }
        private Turn lastTurn, priorTurn;
#if DEBUG
        internal int EscapeFailures { get; private set; }
        internal int EscapeReads { get; private set; }
        internal int EscapeReuses { get; private set; }
#endif

        private void ResetEscape()
        {
            probe.shaftLiquid = null;
            failureCount = failureCursor = 0;
            blockedInput = 0;
            changingStep = false;
            ForgetAttempt();
        }

        private void ForgetAttempt()
        {
            attemptFrames = attemptInput = 0;
            attemptedPath = null;
            lastTurn = priorTurn = default;
            returnCandidate = default;
            leftFloor = false;
        }

        // Read the last native observation, never the equipment request.
        // Varying quantities (current speed, remaining flight ticks, etc.)
        // are not new movement modes and must not keep waking a sealed room.
        private void CheckCapabilities(in CompanionMobilitySnapshot state)
        {
            int key = state.JumpHeight;
            unchecked
            {
                key = key * 31 + (int)(state.JumpSpeed * 100);
                key = key * 31 + state.Wings;
                key = key * 31 + state.WingTimeMax;
                key = key * 31 + state.MountType;
                key = key * 31 + state.ExtraJumps;
                key = key * 31 + state.RocketBoots;
                key = key * 31 + state.HookType;
                key = key * 31 + state.DashType;
                key = key * 31 + state.WallGrip;
                key = key * 31 + (state.Carpet ? 1 : 0);
            }
            // The host retains this immutable array until the available
            // mount sources actually change. MountType only sees a rider.
            if (key == capability && ReferenceEquals(observedMounts, state.MountChoices)) return;
            // Only source changes retire an active detour. Jump charges,
            // riding and dismounting may change the ordinary failure key
            // without introducing a new way through the current obstacle.
            bool changedMount = observedMounts != null && !ReferenceEquals(observedMounts, state.MountChoices);
            bool replacement = observedMounts != null &&
                (changedMount || observedHook != state.HookType || observedWings != state.Wings);
            observedMounts = state.MountChoices;
            observedHook = state.HookType;
            observedWings = state.Wings;
            capability = key;
            ForgetAttempt();
            if (replacement && probe.failedDirect) probe.failedWingAt = null;
            if (replacement && acceptance.Kind == NavigationGoalKind.Follow && !committed)
            {
                // No old worker reply or failed handoff may survive a new
                // mobility choice. Keep the ordinary shared capture cadence.
                ResetEscape();
                probe.ResetAgility();
                probe.failedRidge = probe.liftProbe = null;
                probe.failedWingAt = null;
                probe.wallFlight = default;
                if (changedMount)
                {
                    probe.transportBackoff = null;
                    probe.transportSequence = 0;
                }
                DiscardRoute();
                ClearProgram();
                retryDelay = RouteCooldown;
                routeFailed = false;
                replans = windowRequests = 0;
                return;
            }
            if (failureCount == 0 && routeStatus == NavigationQueryStatus.Idle && !routeFailed) return;
            ResetEscape();
            if (route != null || routeJobId >= 0 || committed || routeMissing.HasValue) return;
            // A real improvement may reopen an exhausted graph. It still
            // pays the ordinary cooldown and competes for the one capture.
            retryDelay = RouteCooldown;
            routeFailed = false;
            replans = windowRequests = 0;
            routeStatus = NavigationQueryStatus.Idle;
            routeEnd = null;
            ClearProgram();
        }

        private void ObserveAttempt(Player body, in CompanionMobilitySnapshot state, bool wasSupported)
        {
            changingStep = false;
            if (TemporaryControl || tacticalGoal.HasValue || awaitingCell.HasValue || routeMissing.HasValue ||
                missingContact.HasValue || probe.Flying || probe.passage != 0 || state.GrappleAttached || state.GrappleInFlight ||
                state.Wet || state.Pulley || state.DashActive || program.Length == 0 ||
                !acceptance.RequiresStableSupport && acceptance.Kind != NavigationGoalKind.Follow)
            {
                ForgetAttempt();
                return;
            }
            uint now = Main.GameUpdateCount;
            var feet = CompanionNativeContact.Feet(body);
            bool hover = state.MountHover && acceptance.Kind == NavigationGoalKind.FixedStand;
            // An arriving worker reply or a crossed waypoint changes the
            // requested leg. Do not attribute an earlier take-off to it.
            if (now - lastAttempt > 1 || attemptInput != 0 &&
                (Vector2.DistanceSquared(lastGoal, attemptGoal) > GoalShift * GoalShift ||
                !ReferenceEquals(attemptedPath, route) || attemptedSegment != (route?.Cursor ?? -1)))
                ForgetAttempt();
            lastAttempt = now;
            int input = deliveredInput;
            // One landing can lead straight back to the original support
            // by a different input (e.g. a drop and a jump). Do not lose
            // that evidence on the airborne part of the return. A real
            // advance, new request or terrain change still retires it.
            if (returnCandidate.Input != 0)
            {
                if (now - returnCandidate.At >= FailureLife ||
                    returnCandidate.Goal != lastGoal || returnCandidate.Progress != progressSequence)
                    returnCandidate = default;
                else if (supported && (leftFloor || wasSupported && program.Kind == CompanionStepSelector.Kind.Walk) &&
                    Vector2.DistanceSquared(feet, returnCandidate.Origin) <= 12f * 12f &&
                    (leftFloor || Vector2.DistanceSquared(departureFeet, returnCandidate.Origin) > Vector2.DistanceSquared(feet, returnCandidate.Origin)))
                {
                    RememberFailure(returnCandidate, false);
                    returnCandidate = default;
                    attemptInput = 0;
                    leftFloor = false;
                    return;
                }
            }
            // Report recovery only while a fixed job is actually trying
            // different keys after an observed local failure. A historical
            // veto, a neutral pause or another goal has no status of its own.
            changingStep = blockedInput != 0 && input != 0 && input != blockedInput &&
                acceptance.Kind == NavigationGoalKind.FixedStand && lastGoal == blockedGoal &&
                progressSequence == blockedProgress && now - blockedAt < RetreatAfter;
            if ((wasSupported || hover) && !leftFloor && input == 0)
            {
                // Neutral stand and coasting frames must not extend a
                // previous single press into a sustained blocked attempt.
                attemptInput = 0;
                attemptedPath = null;
                attemptFrames = 0;
                return;
            }
            if ((wasSupported || hover) && input != 0 &&
                (attemptInput != input || Vector2.DistanceSquared(feet, attemptFeet) > 8f * 8f))
            {
                attemptInput = input;
                attemptFeet = departureFeet;
                attemptGoal = lastGoal;
                attemptedPath = route;
                attemptedSegment = route?.Cursor ?? -1;
                attemptFrames = 0;
                leftFloor = false;
            }
            bool loop = !hover && supported && wasSupported && input != 0 &&
                program.Kind == CompanionStepSelector.Kind.Walk && RepeatedTurn(feet, now);
            if (attemptInput == 0) return;
            if (!supported && !hover) { leftFloor = true; return; }
            if (Vector2.DistanceSquared(feet, attemptFeet) > 12f * 12f)
            {
                if (leftFloor && (Math.Abs(feet.Y - attemptFeet.Y) < 2f || workTravel != null && route == null) &&
                    TerrainAt(attemptFeet, out int origin))
                    returnCandidate = new FailedStep { Origin = attemptFeet, Goal = attemptGoal,
                        Input = attemptInput, Terrain = origin, At = now, Progress = progressSequence,
                        StalledMount = -1 };
                attemptInput = 0;
                attemptedPath = null;
                leftFloor = false;
                return;
            }
            if (!loop && !leftFloor && ++attemptFrames < RetreatAfter) return;
            // Web and honey contacts can move only a few pixels over the
            // ordinary stall window. Keep a real, advancing stride alive.
            if (!loop && !leftFloor && program.SlowContact && program.Kind == CompanionStepSelector.Kind.Walk &&
                (feet.X - attemptFeet.X) * program.Direction > 1f)
            {
                attemptFeet = feet;
                attemptFrames = 0;
                return;
            }
            // A completed leap returning to its launch, or a delivered walk
            // that stalled against a wall. Suppress only that exact control
            // near this footprint. Later valid landings are never rolled back.
            if (TerrainAt(attemptFeet, out int hash))
                RememberFailure(new FailedStep { Origin = attemptFeet, Goal = attemptGoal,
                    Input = attemptInput, Terrain = hash, At = now, Progress = progressSequence,
                    StalledMount = hover ? state.MountType : -1 });
            attemptInput = 0;
            attemptedPath = null;
            leftFloor = false;
        }

        private void RememberFailure(FailedStep entry, bool stalled = true)
        {
            if (acceptance.Kind == NavigationGoalKind.FixedStand && entry.StalledMount < 0)
            {
                blockedAt = Main.GameUpdateCount;
                blockedProgress = entry.Progress;
                blockedGoal = entry.Goal;
                blockedInput = entry.Input;
            }
            if (failures == null) failures = new FailedStep[FailureSlots];
            failures[failureCursor] = entry;
            failureCursor = (failureCursor + 1) % FailureSlots;
            failureCount = Math.Min(FailureSlots, failureCount + 1);
            if (stalled && !committed) ClearProgram();
#if DEBUG
            EscapeFailures++;
#endif
        }

        // Only compare the two previous real direction changes. Returning
        // to the same turn after a full back-and-forth without new progress
        // is not a fresh approach. A route turn or moving goal is different.
        private bool RepeatedTurn(Vector2 feet, uint now)
        {
            int side = program.Direction;
            if (side == 0 || side == lastTurn.Direction) return false;
            bool repeated = route == null && NoProgressFrames >= RetreatAfter &&
                priorTurn.Direction == side && priorTurn.Progress == progressSequence &&
                now - priorTurn.At < FailureLife && Math.Abs(lastTurn.Feet.X - feet.X) > bodyWidth &&
                Math.Abs(lastTurn.Feet.Y - feet.Y) < 4f &&
                Vector2.DistanceSquared(feet, priorTurn.Feet) <= 12f * 12f &&
                Vector2.DistanceSquared(lastGoal, priorTurn.Goal) < 16f * 16f;
            priorTurn = lastTurn;
            lastTurn = new Turn { Direction = side, Feet = feet, Goal = lastGoal, At = now, Progress = progressSequence };
            return repeated;
        }

        // Only a candidate being retried near a remembered launch pays this
        // short strip. Reading a missing cell withholds the veto, never input
        // permission. Forecast, zones and the host still own validation.
        private bool TerrainAt(Vector2 feet, out int hash)
        {
            hash = 17;
            int x = (int)(feet.X / 16f), y = (int)(feet.Y / 16f);
            for (int row = -1; row <= 6; row++)
                for (int column = x - 2; column <= x + 2; column++)
                {
                    int cy = y - row * (gravityDirection < 0 ? -1 : 1);
#if DEBUG
                    EscapeReads++;
#endif
                    if (!CompanionNativeContact.CollisionTile(column, cy)) return false;
                    var tile = Main.tile[column, cy];
                    int value = tile.nactive() ? 1 + tile.type * 16 + tile.slope() + (tile.halfBrick() ? 8 : 0) : 0;
                    unchecked { hash = hash * 31 + value * 1024 + tile.liquid * 4 + tile.liquidType(); }
                }
            return true;
        }

        private int FailedInputs(Vector2 feet, uint now)
        {
            int mask = 0;
            for (int i = 0; i < failureCount; i++)
            {
                ref var entry = ref failures[i];
                if (entry.Input == 0) continue;
                if (now - entry.At >= FailureLife || Vector2.DistanceSquared(lastGoal, entry.Goal) > GoalShift * GoalShift)
                { entry.Input = 0; continue; }
                if (Vector2.DistanceSquared(feet, entry.Origin) > 12f * 12f) continue;
                if (!TerrainAt(entry.Origin, out int hash) || entry.Terrain != hash)
                { entry.Input = 0; continue; }
                mask |= entry.Input;
            }
#if DEBUG
            if (mask != 0) EscapeReuses++;
#endif
            return mask;
        }

        // The last delivered stall may suggest retrying from the floor.
        // It cannot itself spend a dismount edge or clear another program.
        // Movement, a changed receiver or altered terrain retires the hint.
        private bool StalledAboveFloor(Player body, in CompanionMobilitySnapshot state)
        {
            if (!body.mount.Active || !state.MountHover || failureCount == 0) return false;
            ref readonly var stall = ref failures[(failureCursor + FailureSlots - 1) % FailureSlots];
            return stall.Input != 0 && stall.StalledMount == state.MountType && stall.Goal == lastGoal &&
                stall.Progress == progressSequence && Main.GameUpdateCount - stall.At < FailureLife &&
                Math.Abs(stall.Origin.X - body.Bottom.X) <= 12f && Math.Abs(stall.Origin.Y - body.Bottom.Y) <= 32f &&
                TerrainAt(stall.Origin, out int hash) && hash == stall.Terrain;
        }
    }
}
