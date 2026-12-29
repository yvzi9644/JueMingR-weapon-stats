using System;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Movement;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // 导航器：目标理解（主人是否在起跳/空中、到达判定）与安全（防摔、紧急避险、钩爪救生）留在这一层；
    // CompanionStepSelector 比较输入，路线只提供方向。原版身体更新后的脚点才决定实际进展。
    //
    // 为什么这样拆：之前本能层和路线接管各有一套"能不能走/够不够得着"，互相否决，
    // 结果是简单的事也变得犹豫。现在只有一套打分，路线只给方向。
    internal sealed partial class CompanionNavigator
    {
        private const int RouteCooldown = 45;
        private const int RouteAbandonFrames = 90;
        private const int RetreatAfter = 18;
        private const uint RouteExhaustedBackoff = 300;
        private const float RouteProgressEpsilon = 8f;
        private const float RouteGoalShift = 96f;
        private const int MaxReplans = 100;
        private const uint ReplanWindow = 300;
        private const int ReplanFailCount = 4;
        private const int RescueCooldown = 12;
        private const float GoalShift = 32f;
        private const float LiftHeight = 44f;
        private const float Deviation = 6f;
        private const int IgnoreAirborneFrames = 90;
        private const float JumpRiseSpeed = 3f;
        private const float GoalRiseSpeed = 3f;
        internal const float TaskArrivedHorizontal = 8f;
        private const float FollowBandHorizontal = 96f, FollowBandVertical = 64f;

        private static readonly Func<Player, Vector2, int, float, bool> acceptsHook =
            (body, point, type, range) => CompanionMobilityGeometry.HookAnchor(body, point, type, range, swept: true);
        private readonly SmartFallGrapple rescueHook = new SmartFallGrapple();
        private readonly CompanionStepSelector selector = new CompanionStepSelector();
        private CompanionStepSelector.Program program;
        private int programFrame;
        private bool delivered, attempted, committed, airborneHandoff, walkedOff, retreatUsed;
        private int retreatDirection;
        private long actionId, pendingAction, generation, progressSequence;
        private Vector2 progressFeet;
        private bool hasProgressFeet;
        private int ownerSegment, bodyWidth, bodyHeight;
        private bool walkDoors, retiredForecast;
        private CompanionOwnerTrail ownerTrail;
        private long attemptedEntrance;

        private int routeOwner = CompanionRoutePlanner.NewOwner();
        private CompanionRoutePath route;
        private int routeJobId = -1;
        private int routeSide, triedSides;
        private bool routeChanged, renewRoute, routeFailed;
        private float routeBestRemaining;
        private uint lastRouteRequest, retryDelay, windowStart;
        private int replans, windowRequests, revision, routeLostAt;
        private Vector2 requestGoal;
        private NavigationQueryStatus routeStatus;
        // A failed search may have a last reachable cell. Keep only that fact,
        // never the failed candidate as a route for movement.
        private Point? routeEnd;
        private uint? movementDeliveredAt;
        private bool supported, hasGoal;
        private Vector2 lastGoal;
        private NavigationAcceptance acceptance;
        private float lastSupportedFeetY;
        private bool hasSupportedFeetY;
        private bool hasLastGoalY;
        private float lastGoalY, gravityDirection;
        private int sequence, ownerAirFrames;
        private uint lastRescue;
        private Point? awaitingCell, missingContact, routeMissing;

        internal bool ActionCommitted => committed;
        internal int NoProgressFrames { get; private set; }
        internal NavigationQueryStatus QueryStatus =>
            awaitingCell.HasValue || routeMissing.HasValue || missingContact.HasValue ? NavigationQueryStatus.AwaitingWorldData :
            route != null ? NavigationQueryStatus.ReadyPrefix :
            routeJobId >= 0 ? NavigationQueryStatus.PendingBudget : routeStatus;
        internal bool Supported => supported;
        internal bool TemporaryControl { get; private set; }
        // Temporary steering can still depend on a different section from
        // the owner's feet. The host deduplicates identical requests and
        // never charges emergency movement to the suspended task.
        internal Point? AwaitingCell => missingContact ?? awaitingCell;
        internal Point? AwaitingRouteCell => TemporaryControl ? awaitingCell : routeMissing ?? awaitingCell;
        // The existing auto-return observer owns one finite allowance across
        // all handoffs. Reissuing a tactical site or hook must not extend it.
        internal bool HasBoundedFollowWait => QueryStatus == NavigationQueryStatus.AwaitingWorldData || airborneHandoff ||
            passage != 0 || TemporaryControl && (tacticalGoal.HasValue || hookControl);

        internal CompanionNavigationProgress ReadTaskProgress(Vector2 feetGoal)
        {
            if (!hasGoal || feetGoal != lastGoal) return default;
            var waiting = TemporaryControl ? CompanionNavigationWait.TemporaryControl :
                AwaitingRouteCell.HasValue ? CompanionNavigationWait.WorldData :
                committed ? CompanionNavigationWait.NativeAction :
                route == null && routeJobId >= 0 ? CompanionNavigationWait.Planning : CompanionNavigationWait.None;
            var scope = !TemporaryControl && QueryStatus == NavigationQueryStatus.NoRouteInKnownGraph && NoProgressFrames >= RouteAbandonFrames
                ? CompanionNavigationFailureScope.Standpoint : CompanionNavigationFailureScope.None;
            if (scope == CompanionNavigationFailureScope.None && waiting == CompanionNavigationWait.None &&
                changingStep && movementDeliveredAt.HasValue && Main.GameUpdateCount - movementDeliveredAt.Value <= 1 &&
                progressSequence == blockedProgress &&
                blockedGoal == feetGoal) scope = CompanionNavigationFailureScope.Action;
            return new CompanionNavigationProgress(QueryStatus, scope, waiting, lastGoal, revision, progressSequence);
        }

        internal Vector2 DeliveredTravelAxis(CompanionMovementDelivery delivery, Vector2 feet)
        {
            if (delivery.InputsDeferred || delivery.Generation != generation) return Vector2.Zero;
            // An unrouted takeoff probe and the walk back to the same wall
            // are one stalled approach. A detour, actual lift or a new level
            // can still earn credit, even if it leads away from the owner.
            if (retreatDirection != 0 && delivered && supported && !TemporaryControl && route == null &&
                program.Kind == CompanionStepSelector.Kind.Walk && !delivery.Jump && delivery.Vertical == 0 &&
                (lastGoal.X - progressFeet.X) * retreatDirection < 0 &&
                Math.Abs(feet.Y - progressFeet.Y) < RouteProgressEpsilon &&
                (program.RetreatProbe || delivery.Move == -retreatDirection && (feet.X - progressFeet.X) * retreatDirection >= 0))
                return Vector2.Zero;
            // Only a real key (or an ongoing ballistic phase) can offer a direction.
            // The teleport observer measures actual displacement and rejects loops.
            float y = delivery.Jump ? -gravityDirection : delivery.Vertical != 0 ? delivery.Vertical * gravityDirection :
                committed ? Math.Sign(delivery.Velocity.Y) : 0f;
            var axis = new Vector2(delivery.Move, y);
            return axis == Vector2.Zero ? axis : Vector2.Normalize(axis);
        }
        internal bool ObserveOwnerTrail(CompanionOwnerTrail trail, CompanionMobilityState native)
        {
            int segment = trail?.Segment ?? 0;
            if (ReferenceEquals(ownerTrail, trail) && ownerSegment == segment) return false;
            ownerTrail = trail;
            ownerSegment = segment;
            IntentChanged(native);
            return true;
        }

        // Proposal, delivery and the post-Update contact are distinct. A frame
        // replaced during hand arbitration must not consume a jump edge or a step.
        internal void RecordDelivery(CompanionMovementDelivery delivery)
        {
            // A withheld native use edge is not a failed flight. Only the
            // next frame can retry it, and a retry cannot renew this exception.
            if (delivery.Activation == CompanionMovementActivation.Hook &&
                delivery.Generation == generation && delivery.Sequence == sequence &&
                delivery.Deferral == CompanionMovementDeferral.ReleaseInput && !delivery.ToolAdmitted &&
                retryHookAt != Main.GameUpdateCount)
                retryHookAt = unchecked(Main.GameUpdateCount + 1);
            else if (retryHookAt.HasValue) retryHookAt = null;
            delivered = pendingAction != 0 && delivery.ActionId == pendingAction &&
                delivery.Generation == generation && !delivery.InputsDeferred;
            if (!delivered && Flying && (pendingAction == FlightId || airExit.Active)) StopFlight();
            pendingAction = 0;
            // Observe consumes 'delivered' before the HUD runs. A replaced or
            // deferred frame must not display an older program as current input.
            movementDeliveredAt = delivered ? Main.GameUpdateCount : (uint?)null;
            if (!delivered) return;
            if (program.RetreatProbe && delivery.Move == program.Direction) retreatDirection = program.Direction;
            FlightDelivered = Flying && delivery.ActionId >= FlightId;
            wingDirection = delivery.Move;
            lifting = FlightDelivered && delivery.Jump && delivery.Vertical <= 0 && delivery.Velocity.Y < -.1f;
            programFrame++;
            attempted = delivery.Move != 0 || delivery.Jump || delivery.Vertical != 0;
            deliveredInput = attempted && (delivery.Jump || program.Kind == CompanionStepSelector.Kind.Walk ||
                program.Kind == CompanionStepSelector.Kind.Drop && delivery.Vertical > 0)
                ? CompanionStepSelector.InputBit(program.Kind, program.Direction) : 0;
        }

        internal void Observe(Player body, CompanionMobilityState native)
        {
            bool wasSupported = supported;
            supported = CompanionNativeContact.ObservedSupport(body);
            if (!delivered || native.Generation != generation)
            {
                ForgetAttempt();
                // The host can suppress a frame during a fishing handoff. A real
                // landing still ends the in-flight lock, with no movement credit.
                if (supported && committed) ClearProgram();
                return;
            }
            delivered = false;
            if (FlightDelivered) ObserveFlight(body);
            if (tacticalGoal.HasValue) ObserveTactical(body);
            ObserveAttempt(body, native.Observed, wasSupported);
            if (!supported)
            {
                // Record the original departure only. Air steering after a
                // jump or deliberate drop is also called Walk; it cannot
                // acquire permission to switch to wings just by replanning.
                // A real walk can cross the lip while braking. Its delivered
                // hold has already accelerated the body, and releasing the
                // direction is part of that same walk-off. Only commit on
                // actual support loss, never for idle or withheld controls.
                bool walkedOut = wasSupported && program.Kind == CompanionStepSelector.Kind.Walk &&
                    program.Hold > 0 && programFrame > program.Hold && programFrame <= program.Length &&
                    body.velocity.Y * gravityDirection > 0f;
                if ((attempted || walkedOut) && program.Length > 0 && !committed)
                {
                    walkedOff = wasSupported && !TemporaryControl && acceptance.Kind == NavigationGoalKind.Follow &&
                        program.Kind == CompanionStepSelector.Kind.Walk;
                    committed = true;
                }
                // Leaving support locks steering even under a low ceiling. Grant
                // a bounded wait only after a real excursion from takeoff, never
                // by adding up small bounces. Only the observer credits progress.
                if (committed && hasSupportedFeetY && !airborneHandoff &&
                    Math.Abs(CompanionNativeContact.Feet(body).Y - lastSupportedFeetY) >= CompanionAutoTeleport.PhysicalStep)
                    airborneHandoff = true;
                return;
            }
            bool landed = committed;
            if (landed) ClearProgram();
            // Coasting onto a routed platform delivers no direction or
            // Jump. Its real touchdown still advances the route cursor.
            bool landedLift = !wasSupported && liftDeck.HasValue && liftMount < 0 && route != null;
            if (TemporaryControl || !attempted && !landed && !landedLift &&
                (program.Kind != CompanionStepSelector.Kind.Stand || program.Length == 0)) return;
            var feet = CompanionNativeContact.Feet(body);
            if (!hasProgressFeet) { progressFeet = feet; hasProgressFeet = true; return; }
            bool advanced;
            if (route != null)
            {
                float remaining = route.Observe(feet, out float off);
                advanced = remaining + off <= routeBestRemaining - RouteProgressEpsilon;
                if (advanced) routeBestRemaining = remaining + off;
            }
            else
            {
                // Compare both real positions against today's target. An owner
                // moving at the same speed cannot erase useful ground travel.
                advanced = Vector2.Distance(progressFeet, lastGoal) - Vector2.Distance(feet, lastGoal) >= RouteProgressEpsilon;
            }
            if (advanced)
            {
                progressFeet = feet;
                routeLostAt = NoProgressFrames = windowRequests = 0;
                if (replans < MaxReplans) routeFailed = false;
                progressSequence++;
                retreatUsed = false;
                retreatDirection = 0;
                routeEnd = null;
                routeStatus = NavigationQueryStatus.Idle;
            }
            else if (NoProgressFrames < int.MaxValue) NoProgressFrames++;
        }

        private void ClearProgram()
        {
            program = default;
            programFrame = 0;
            pendingAction = 0;
            delivered = committed = airborneHandoff = walkedOff = retiredForecast = false;
        }

        internal void ResetPosition()
        {
            ClearProgram();
            lastRescue = 0;
            overheadShot = 0;
            ResetRescue();
            supported = false;
            ResetIntent();
        }

        internal void IntentChanged(CompanionMobilityState native)
        {
            // A new destination retires the route, not a jump already in flight.
            if (!committed || native.Generation != generation) ClearProgram();
            ResetIntent();
        }

        private void ResetIntent()
        {
            ResetFacilities();
            ResetAgility();
            ResetTransport();
            stepSequence = 0;
            nextConstruction = 0;
            previousExitProbe = default;
            doorBypass = default;
            blockedDoor = null;
            hasGoal = hasLastGoalY = hasSupportedFeetY = TemporaryControl = walkedOff = false;
            StopFlight();
            passage = 0;
            hatchDirection = 0;
            wedgeDirection = 0;
            ownerAirFrames = 0;
            missingContact = awaitingCell = null;
            offeredGoal = null;
            if (!committed) tacticalGoal = null;
            resumeNavigation = false;
            routeOwner = CompanionRoutePlanner.NewOwner();
            ResetRouteTask();
        }

        private void ResetRouteTask()
        {
            ResetEscape();
            DiscardRoute();
            attemptedEntrance = 0;
            routeChanged = routeFailed = false;
            retryDelay = windowStart = 0;
            replans = windowRequests = routeLostAt = NoProgressFrames = 0;
            hasProgressFeet = retreatUsed = false;
            retreatDirection = 0;
        }

        internal bool TaskArrived(Player body, Vector2 goal) =>
            !TemporaryControl && !CompanionZoneMotion.AtFeet(body, goal) &&
            acceptance.Kind == NavigationGoalKind.FixedStand && hasGoal && goal == lastGoal &&
            acceptance.ObservesArrival(CompanionNativeContact.Feet(body), goal, body.velocity, supported);

        // Safety branches may interrupt normal steering without chopping off
        // the native jump. A planned short jump still releases on schedule.
        private static void KeepJumpHold(Player body, ref CompanionMobilityFrame frame)
        {
            if (body.jump > 0 && body.velocity.Y * body.gravDir < 0f) frame.Jump = true;
        }

        internal bool WithinOwnerFollowBand(Player body)
        {
            var feet = CompanionNativeContact.Feet(body);
            // The wider steering band only controls when to ask the worker.
            // A blocked return may be retired only at a reachable follow stop.
            if (!hasGoal || acceptance.Kind != NavigationGoalKind.Follow) return false;
            if (supported && acceptance.Near(feet, lastGoal) && !CompanionZoneMotion.AtFeet(body, lastGoal) &&
                DirectApproach(body, lastGoal.X - feet.X)) return true;
            // The steering goal may still be projected onto an old floor
            // during a short jump. Only the real owner can settle a hover.
            return body.mount.Active && ownerTrail != null && ownerTrail.TryGetCurrent(out var owner) &&
                owner.SupportKnown && owner.Gravity == body.gravDir &&
                CompanionMobilityGeometry.StableHoverNear(body, CompanionOwnerTrail.FollowFeet(body, owner),
                    CompanionOwnerTrail.FollowInAir(body, owner));
        }

        // Only check a close shortcut when it would stop movement or retire a
        // detour. A clear first step can still end against the other side of a
        // wall. Use short native sweeps through the whole gap (at most 96 px).
        private static bool DirectApproach(Player body, float dx)
        {
            var position = body.position;
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, body.stairFall);
            float targetX = position.X + dx;
            for (int i = 0; i < 8 && Math.Abs(targetX - position.X) > 1f; i++)
            {
                var velocity = new Vector2(MathHelper.Clamp(targetX - position.X, -12f, 12f),
                    Math.Max(.05f, body.gravity) * body.gravDir);
                if (!CompanionNativeContact.TryMove(body, position, velocity, contact, true, out var step) ||
                    step.Wall || !step.Ground || CompanionZoneMotion.Enters(body, position, step.Position)) return false;
                position = step.Position;
            }
            return Math.Abs(targetX - position.X) <= 1f;
        }

        internal CompanionMobilityFrame Decide(Player body, CompanionMobilityState native, Vector2 feetGoal, Vector2 targetVelocity,
            NavigationAcceptance desired, bool emergency, int threatDirection, bool jumpClear, bool ownerInAir, bool contactKnown,
            CompanionTravelMethod method, Point? source, Point? destination, Guid job, bool hasTravel, Point? missingSupportCell)
        {
            var frame = Idle();
            var state = native.Observed;
            hookControl = FlightDelivered = false;
            var offered = offeredGoal;
            offeredGoal = null;
            awaitingCell = null;
            pendingAction = 0;
            uint now = Main.GameUpdateCount;
            if (now != recheckAt) recheckWings = 0;
#if DEBUG
            CompanionStepSelector.BeginTick();
            LiftCells = 0;
            EscapeReads = 0;
#endif
            ExitCells = 0;
            AgilityCells = 0;
            TransportCells = 0;
            if (generation != native.Generation)
            {
                ResetPosition();
                generation = native.Generation;
            }
            if (CompanionZoneMotion.Enabled || zoneRevision != CompanionZones.Current.Revision || leavingZone)
                ObserveZones(body, CompanionNativeContact.Feet(body), feetGoal, now);
            bool following = desired.Kind == NavigationGoalKind.Follow;
            if (gravityDirection != 0 && gravityDirection != body.gravDir)
            {
                // The old landing, jump and worker coordinates are measured from
                // the opposite side of the body, even when doors were disabled.
                ResetPosition();
                supported = CompanionNativeContact.ObservedSupport(body);
            }
            bool hoverDoor = body.mount.Active && state.MountHover && state.UnlimitedMountHover;
            bool doorGoal = following || desired.Kind == NavigationGoalKind.FixedStand ||
                desired.Kind == NavigationGoalKind.FishingStand;
            bool canUseDoors = doorGoal && body.gravDir == 1f && (!body.mount.Active || hoverDoor) && !state.Wet;
            if (bodyWidth != body.width || bodyHeight != body.height || walkDoors != canUseDoors)
            {
                // A still-current worker job and its polyline belong to
                // the old physical shape and door permissions. A speed
                // change alone does not retire a valid route.
                bodyWidth = body.width;
                bodyHeight = body.height;
                walkDoors = canUseDoors;
                if (hasGoal)
                {
                    ResetRouteTask();
                    if (!committed) ClearProgram();
                    else retiredForecast = true;
                    passage = 0;
                }
            }
            gravityDirection = body.gravDir;
            if (hasGoal && (acceptance.Kind != desired.Kind || !following && feetGoal != lastGoal))
                IntentChanged(native);
            missingContact = following && !contactKnown ? missingSupportCell : null;
            acceptance = desired;
            ObserveFacilities(body, native, method, source, destination, job, hasTravel);
            TemporaryControl = emergency;
            if (body.CCed || state.Controlled || !body.active || body.dead || !state.Ready || !CompanionZones.Current.Ready)
            {
                ResetAgility();
                StopFlight();
                passage = 0;
                ClearProgram();
                tacticalGoal = null;
                frame.Status = "停留";
                return frame;
            }

            // An unknown contact is not a free-falling body. Native collision
            // may allocate null tiles, so qualify the actual footprint first.
            if (!supported && !CompanionNativeContact.Footprint(body.width, body.height, body.position, body.velocity))
            {
                awaitingCell = CompanionNativeContact.FirstUnknownFootprint(body, body.position, body.velocity);
                ClearProgram();
                StopFlight();
                return frame;
            }
            var feet = CompanionNativeContact.Feet(body);
            if (supported || !hasSupportedFeetY) { lastSupportedFeetY = feet.Y; hasSupportedFeetY = true; }
            float goalRise = hasLastGoalY ? (lastGoalY - feetGoal.Y) * body.gravDir : 0f;
            lastGoalY = feetGoal.Y;
            hasLastGoalY = true;
            bool ownerJumping = targetVelocity.Y * body.gravDir < -JumpRiseSpeed || goalRise > GoalRiseSpeed;
            ownerAirFrames = following && ownerInAir ? ownerAirFrames + 1 : 0;
            // Only filter a brief rise. A lower floor, a fixed task and a real
            // landing must reach arrival, the selector and the worker unchanged.
            bool wings = following && CanFly(body, native);
            // Admit a sustained wing ascent only once the lift can actually
            // start. Otherwise a speculative short hop takes over first.
            bool chasingHeight = !following || (lastSupportedFeetY - feetGoal.Y) * body.gravDir <= 0f ||
                wings && (Flying || ownerAirFrames >= 6 && lastSupportedFeetY - feetGoal.Y >= LiftHeight) ||
                body.mount.Active && state.UnlimitedMountHover && ownerAirFrames >= 6 ||
                (!ownerJumping && (!ownerInAir || ownerAirFrames >= IgnoreAirborneFrames));
            // A submerged wing ascent can already be under way when the
            // owner leaves the pool. Restoring the pool floor as target then
            // sends Down+Jump (hover) instead of continuing to the surface.
            bool waterLift = following && state.Wet && state.WingAbilities && state.WingTime > 0 &&
                !state.Lava && !state.Shimmer && !native.AwaitingEquipmentObservation && !body.mount.Active &&
                !state.Pulley && !state.GrappleAttached && !state.GrappleInFlight && body.gravDir == 1;
            if (!chasingHeight && !waterLift) feetGoal.Y = lastSupportedFeetY;
            if (!hasGoal || !hasProgressFeet)
            {
                progressFeet = feet;
                hasProgressFeet = true;
            }
            lastGoal = feetGoal;
            hasGoal = true;
            if (!following || leavingZone || emergency || offered.HasValue || body.mount.Active || state.Pulley ||
                state.Wet || body.gravDir != 1f || native.AwaitingEquipmentObservation)
                ResetAgility();
            if (FollowClimb(body, native, now, ref frame)) return frame;
            if (HandleRescue(body, native, now, ref frame))
            {
                StopFlight();
                passage = 0;
                return frame;
            }

            // Contact can precede both the native zero-velocity tick and
            // Player.Update's actual Hurt. Never spend the same life on
            // another descent, including a cached exit or emergency jump.
            // Harmless landings and already airborne actors keep steering.
            if (supported && (native.AwaitingEquipmentObservation ||
                CompanionFallSafety.LandingLoss(body, body.position, body.fallStart) > 0))
            {
                StopFlight();
                ClearProgram();
                frame.Status = "停留";
                return frame;
            }
            if (following && (wedgeDirection != 0 || !offered.HasValue) &&
                TryWedge(body, feetGoal, emergency, jumpClear, ref frame)) return frame;
            if (leavingZone)
            {
                if (TryHoverZoneDescent(body, state, ref frame)) return frame;
                offered = zoneExit;
                offeredSpacing = 0;
            }
            else if (emergency)
            {
                StopFlight();
                passage = 0;
                Interrupt();
                float escapeX = (offered ?? feetGoal).X - feet.X;
                frame.Move = Math.Abs(escapeX) > 2f ? Math.Sign(escapeX) : threatDirection;
                frame.Vertical = state.Wet ? -1 : 0;
                if (!AirStroke(body, state, ref frame))
                {
                    if (supported && !state.Wet) GuardEscape(body, state, jumpClear, ref frame);
                    else if (supported && jumpClear) frame.Jump = true;
                    KeepJumpHold(body, ref frame);
                }
                GuardBoundary(body, ref frame);
                return frame;
            }

            bool tactical = SelectTactical(feet, offered, offeredSpacing, out var local);
            if (tactical)
            {
                // Keep lastGoal and acceptance owned by the long task. Only
                // this step and its braking envelope use the nearby opening.
                feetGoal = tacticalGoal.Value;
                desired = local;
                following = false;
            }
            else ResumeNavigation(feet);
            // A selected entrance borrows the ground navigator for this
            // update only. The travel job and its final acceptance stay put.
            if (!tactical && !committed && TryFacilities(body, native, ref feetGoal, ref desired, ref frame)) return frame;
            if (desired.Kind == NavigationGoalKind.Waypoint) following = false;
            float dx = feetGoal.X - feet.X, dy = (feet.Y - feetGoal.Y) * body.gravDir;
            int direction = Math.Abs(dx) > 2f ? Math.Sign(dx) : 0;
            if (!doorGoal || tactical) passage = hatchDirection = 0;
            if (!following || !wings)
            {
                // The equipment frame withholds all wing inputs. Only a
                // free airborne pursuit can revalidate its lift next tick.
                bool recheck = following && native.AwaitingEquipmentObservation && Flying &&
                    !supported && !shaftTop.HasValue && !airExit.Active;
                StopFlight();
                if (recheck)
                {
                    recheckWings = state.Wings;
                    recheckAt = unchecked(now + 1);
                    // A fallback airborne Walk would commit a new program
                    // before the native equipment observation can arrive.
                    GuardBoundary(body, ref frame);
                    return frame;
                }
            }
            // An arriving route can point to a doorway behind us. Consume
            // it before choosing a new ground action at that same entrance.
            if (!tactical && (supported && !committed || state.MountHover)) CheckCapabilities(state);
            // Doors, mounts and wing takeoffs run before the ground selector.
            // Retire a stale direction before it can veto this frame's turn,
            // even when the actor remains airborne for the entire pursuit.
            if (following && (route != null && Vector2.DistanceSquared(feetGoal, route.RequestGoal) > RouteGoalShift * RouteGoalShift ||
                route == null && routeJobId >= 0 && Vector2.DistanceSquared(feetGoal, requestGoal) > RouteGoalShift * RouteGoalShift))
            {
                DiscardRoute();
                routeChanged = true;
            }
            if (supported && !committed && !tactical)
            {
                PollRoute(feet, feetGoal);
                CheckNearbyOpening(feet);
                // A failed alignment or returning to the same launch can
                // immediately qualify for the same action again. Let the
                // route see stalled receipts before any of its consumers
                // can claim this update. Ordinary projection still runs
                // in the selector, and only Observe grants progress.
                if (following && route != null && NoProgressFrames - routeLostAt >= RouteAbandonFrames)
                    TrackRoute(feet, feetGoal, now);
            }
            if (doorGoal && !tactical && (doorBypass.Side != 0 && ContinueDoorBypass(body, native, feetGoal, ref frame) ||
                CrossHatch(body, native, feetGoal, ref frame) ||
                CrossDoor(body, native, feetGoal, direction, hoverDoor, ref frame)))
            {
                StopFlight();
                return frame;
            }
            if (!tactical && desired.Kind == NavigationGoalKind.FixedStand &&
                (TryFixedStand(body, native, feetGoal, ref frame) ||
                 recoverHover && LandStalledHover(body, native, ref frame))) return frame;
            if (following && FollowStep(body, native, feetGoal, ref frame)) return frame;
            if (following && TryObstacleFlight(body, native, feetGoal, wings, ref frame)) return frame;
            // A mounted angler needs the same controlled approach and landing.
            // Keep mount selection and other travel modes with ordinary follow.
            if ((following || !tactical && desired.Kind == NavigationGoalKind.FishingStand && hoverDoor) &&
                TryEnvironment(body, native, feetGoal, targetVelocity, ownerInAir, ref frame)) return frame;
            if (following && TryOverheadHook(body, native, dx, dy, wings, ref frame)) return frame;
            if (following && TryAgility(body, native, dx, dy, wings, ref frame)) return frame;
            bool wallDetour = following && wings && NeedsWallRoute(body, dx, dy);
            if (wallDetour && supported && !committed && route == null && !routeMissing.HasValue)
            {
                RequestRoute(body, state, feet, feetGoal, now);
                // A speculative jump or drop can move the actor a whole
                // storey away before PollRoute is allowed to read the reply.
                // Only wait on our own live request, within the retry window.
                if (routeJobId >= 0 && now - lastRouteRequest < RouteCooldown)
                {
                    ClearProgram();
                    frame.ActionId = pendingAction = ++actionId;
                    if (Math.Abs(body.velocity.X) > state.RunSlowdown) frame.Move = -Math.Sign(body.velocity.X);
                    GuardBoundary(body, ref frame);
                    return frame;
                }
            }
            if (following && wings && !wallDetour && Fly(body, state, dx, dy, targetVelocity, ownerInAir, ref frame))
            {
                if (!shaftTop.HasValue && !airExit.Active && !supported)
                    OfferDash(body, state, dx, ref frame);
                return frame;
            }
            bool nearby = supported && following && Math.Abs(dx) <= FollowBandHorizontal && Math.Abs(dy) <= FollowBandVertical;
            bool prohibitedGoal = CompanionZoneMotion.AtFeet(body, feetGoal);
            bool arrived = !prohibitedGoal && supported && desired.ObservesArrival(feet, feetGoal, body.velocity, supported);
            bool hasRoute = route != null || routeJobId >= 0 || routeMissing.HasValue;
            bool direct = nearby && Math.Abs(dy) <= desired.Vertical &&
                (arrived || hasRoute) && DirectApproach(body, dx);
            if (arrived && (!following || direct))
            {
                if (following) BrakeArrival(body, state, dx, ref frame);
                frame.Status = "停留";
                ClearProgram();
                if (tactical) frame.ActionId = pendingAction = ++actionId;
                else ResetRouteTask();
                return frame;
            }

            if (following && !prohibitedGoal && TryConstruction(body, native, feetGoal, ref frame)) return frame;
            if (state.Wet && !state.Shimmer)
            {
                ClearProgram();
                if (tactical) frame.ActionId = pendingAction = ++actionId;
                frame.Move = direction;
                frame.Vertical = dy > 8f ? -1 : dy < -8f ? 1 : 0;
                // Walking against a submerged bank cannot break the surface.
                // Let native JumpMovement start a supported jump; the next
                // dry update can then hand off to the actual equipped wing.
                if (following && dy > LiftHeight && (waterLift ||
                    supported && direction != 0 && !state.Lava && !body.mount.Active &&
                    state.ReleaseJump && CompanionTerrain.TryStride(body, direction, out var bank) && bank.Wall))
                    frame.Jump = true;
                KeepJumpHold(body, ref frame);
                GuardBoundary(body, ref frame);
                return frame;
            }

            if (!tactical && routeMissing is Point missing && (Main.netMode != 1 || WorldTileKnowledge.CellKnown(missing.X, missing.Y) ||
                Vector2.DistanceSquared(feetGoal, requestGoal) > RouteGoalShift * RouteGoalShift))
            {
                // A newly loaded section changes the available graph. Awaiting
                // its ACK cannot spend more replans or poison the retry window.
                routeMissing = null;
                retryDelay = 0;
                windowRequests = 0;
            }
            if (!tactical && supported && !committed)
            {
                if (direct)
                {
                    if (hasRoute)
                    {
                        DiscardRoute();
                        routeChanged = true;
                    }
                }
                else
                {
                    TrackRoute(feet, feetGoal, now);
                    if (!routeMissing.HasValue && (route == null || renewRoute) && (!nearby || NoProgressFrames >= RetreatAfter ||
                        CompanionZoneMotion.Enabled && !direct))
                        RequestRoute(body, state, feet, feetGoal, now);
                }
            }

            // The jump owns its release edge, hold length and landing control.
            // A drop owns Down only through the actual platform. Once clear,
            // re-evaluate safe steering from this body, including a neutral
            // trajectory for narrow shafts. Neither transition polls a new route.
            bool retreat = !tactical && !prohibitedGoal && supported && route == null && !retreatUsed && NoProgressFrames >= RetreatAfter;
            bool deviated = program.Predicted != null && programFrame < program.Length &&
                Vector2.DistanceSquared(body.position, program.Predicted[programFrame]) > Deviation * Deviation;
            // An unexpected fall past the predicted landing needs fresh air
            // steering. Do not replay an exhausted trajectory indefinitely.
            bool missedLanding = committed && programFrame >= program.Length && body.jump <= 0;
            bool clearedPlatform = committed && program.Kind == CompanionStepSelector.Kind.Drop &&
                (body.position.Y - program.Predicted[0].Y) * body.gravDir > 16f && body.velocity.Y * body.gravDir > 0f;
            bool inlet = supported && program.Kind == CompanionStepSelector.Kind.Walk && !program.CheckedDrop && dy < -desired.Vertical &&
                programFrame > 0 && (route == null || !route.ApproachingDrop(feet, out float gate) || Math.Abs(gate - feet.X) <= 12f) &&
                CompanionTerrain.TryDropThrough(body, out _);
            if (clearedPlatform || missedLanding || !committed && (programFrame >= program.Length || routeChanged || retreat || deviated || inlet ||
                program.RunUp && programFrame == program.Hold || RecheckDeparture(body, state) ||
                Vector2.DistanceSquared(feetGoal, program.Goal) > GoalShift * GoalShift ||
                program.Kind == CompanionStepSelector.Kind.Walk && direction != 0 && (tactical || route == null) &&
                direction != program.Direction && (tactical || !retreatUsed)))
            {
                int failed = !tactical && supported && failureCount > 0 ? FailedInputs(feet, now) : 0;
                if (!selector.Choose(body, state, feet, feetGoal, tactical ? null : route, supported, desired, retreat,
                    FlightBlocked && dy >= LiftHeight, out program, failed) &&
                    selector.Missing.HasValue)
                {
                    awaitingCell = selector.Missing;
                    ClearProgram();
                    frame.Status = "停留";
                }
                retiredForecast = false;
                if (retreat) retreatUsed = true;
                programFrame = 0;
                routeChanged = false;
            }

            if (programFrame < program.Length)
            {
                // A safe first drop can end in a sealed pocket above the
                // target. Give the pending route a chance to show the exit
                // before committing through that platform.
                if (!tactical && supported && route == null && routeJobId >= 0 && now - lastRouteRequest < 8 &&
                    program.Kind == CompanionStepSelector.Kind.Drop && program.Landed &&
                    (feetGoal.Y - feet.Y - (program.Predicted[program.Length].Y - body.position.Y)) * body.gravDir > desired.Vertical &&
                    SolidLanding(body, program.Predicted[program.Length]))
                {
                    if (Math.Abs(body.velocity.X) > state.RunSlowdown) frame.Move = -Math.Sign(body.velocity.X);
                    GuardBoundary(body, ref frame);
                    return frame;
                }
                var input = CompanionStepSelector.InputAt(program, programFrame);
                frame.Move = input.Left ? -1 : input.Right ? 1 : 0;
                frame.Jump = input.Jump;
                frame.Drop = input.Down;
            }
            else KeepJumpHold(body, ref frame);
            if (!awaitingCell.HasValue) frame.ActionId = pendingAction = ++actionId;
            if (following && !prohibitedGoal && (!committed || program.Kind == CompanionStepSelector.Kind.Walk) &&
                (!wings || supported && !ownerInAir) &&
                !frame.Drop && !frame.Jump)
                OfferDash(body, state, dx, ref frame);
            if (following && supported && (state.DashActive || dashBrake != 0) &&
                !state.Wet && body.gravDir > 0 && !frame.Drop && !Flying)
                BrakeDash(body, state, dx, ref frame);
            if (following && frame.Drop && committed && !supported && body.hasDeadCellsDownDash &&
                body.velocity.Y > 0 && state.ReleaseJump && !body.mount.Active && !body.isPerformingJump_DownDash &&
                body.gravDir > 0 && program.Direction == 0 && Math.Abs(body.velocity.X) < .05f && program.Landed &&
                program.Predicted[program.Length].Y - body.position.Y > 48f && RamLanding(body))
                frame.Jump = true;
            GuardBoundary(body, ref frame);
#if DEBUG
            CompanionStepSelector.EndTick();
#endif
            return frame;
        }

        // Multiplayer: check the swept body and braking space along the actual
        // command. An unloaded section behind a stationary body is irrelevant.
        private void GuardBoundary(Player body, ref CompanionMobilityFrame frame)
        {
            if (Main.netMode != 1) return;
            float x = body.velocity.X;
            float braking = x * Math.Abs(x) / (2f * Math.Max(.05f, body.runSlowdown));
            var travel = new Vector2(x + braking + frame.Move * 8f,
                body.velocity.Y + (frame.Jump ? -16 : frame.Drop ? 16 : 8 * frame.Vertical) * body.gravDir);
            var unknown = CompanionNativeContact.FirstUnknownFootprint(body, body.position, travel);
            if (!unknown.HasValue) return;
            awaitingCell = unknown;
            frame = Idle();
            frame.Status = "停留";
            ClearProgram();
        }

        private void DiscardRoute()
        {
            CompanionRoutePlanner.Cancel(routeJobId);
            routeJobId = -1;
            routeSide = triedSides = 0;
            route = null;
            routeMissing = null;
            routeEnd = null;
            renewRoute = false;
            routeStatus = NavigationQueryStatus.Idle;
        }

        private void RequestRoute(Player body, CompanionMobilitySnapshot state, Vector2 feet, Vector2 goal, uint now)
        {
            bool moved = Vector2.DistanceSquared(goal, requestGoal) > RouteGoalShift * RouteGoalShift;
            if (moved)
            {
                routeSide = triedSides = 0;
                if (routeFailed || replans >= MaxReplans)
                {
                    windowRequests = replans = 0;
                    routeFailed = false;
                }
                if (retryDelay > RouteCooldown) retryDelay = RouteCooldown;
                if (routeJobId >= 0)
                {
                    CompanionRoutePlanner.Cancel(routeJobId);
                    routeJobId = -1;
                }
            }
            if (routeJobId >= 0 || now - lastRouteRequest < retryDelay) return;
            // Sealed rooms can reopen without moving the target. After a
            // failed burst allow another bounded window after the backoff.
            if (routeFailed)
            {
                windowRequests = replans = 0;
                routeFailed = false;
            }
            if (windowRequests == 0 || now - windowStart > ReplanWindow)
            {
                windowStart = now;
                windowRequests = 0;
            }
            // Useful movement resets the burst window in Observe, including
            // travel away from the owner along a detour. Waiting for a shared
            // capture slot cannot spend an attempt.
            if (replans >= MaxReplans || windowRequests >= ReplanFailCount)
            {
                routeFailed = true;
                retryDelay = RouteExhaustedBackoff;
                return;
            }
            if (!CompanionRoutePlanner.TryReserveCapture(now)) return;
            var grid = CompanionRouteGrid.CaptureWindow(body, state, feet, goal, now, walkDoors, routeSide);
            if (routeSide == 0) triedSides = 0;
            triedSides |= routeSide;
            grid.TriedSides = triedSides;
            if (shaftLiquid.HasValue) grid.BlockedLaunch = blockedLaunch;
            routeSide = 0;
            if (acceptance.Kind == NavigationGoalKind.Follow && !grid.RestrictedGoal && !state.Wet &&
                !body.mount.Active && !body.noItems && !body.cursed && !state.Pulley && body.gravDir == 1)
            {
                if (CanClimbPlatform(body, state))
                    grid.HookRows = (int)((state.HookRange + body.height * .5f + 8f) / 16f);
                // A platform is a receiving surface for a wing as well as
                // a hook or ride. This estimates a fresh supported launch,
                // never a promise of fuel at the next actual takeoff.
                if (state.WingAbilities && state.WingTimeMax > 0)
                    grid.WingRows = WingLiftRows(state, state.WingTimeMax, grounded: true);
                if (state.MountChoices != null)
                    foreach (var choice in state.MountChoices)
                        if (choice.Hover && choice.FlightTicks == CompanionMountChoice.UnboundedFlight &&
                            choice.Type != Terraria.ID.MountID.Drill && !(choice.Type == Terraria.ID.MountID.Bat && body.dripping) &&
                            choice.Width <= body.width && choice.Height <= body.height && choice.SourceCurrent(body))
                        {
                            grid.CanHover = true;
                            break;
                        }
            }
            // A ground detour may end at an open launch column below
            // the goal. The worker can suggest that column only, and Fly
            // revalidates clearance and current fuel from the actual body.
            grid.AllowWingExit = acceptance.Kind == NavigationGoalKind.Follow && state.WingAbilities &&
                state.WingTimeMax > 0 && !state.Wet && !body.mount.Active && body.gravDir == 1f &&
                grid.Cell(grid.StartX, grid.StartY) == CompanionRouteGrid.Platform;
            if (acceptance.Kind == NavigationGoalKind.Follow && route == null && !grid.RestrictedGoal &&
                ownerTrail != null && ownerTrail.Segment == ownerSegment && !missingContact.HasValue)
                ownerTrail.CopyEntrances(grid, feet, attemptedEntrance);
            grid.OwnerKey = routeOwner;
            // The revision below identifies this submission only. A stale
            // or unusable reply cannot inherit the previous job's failure.
            routeStatus = NavigationQueryStatus.Idle;
            routeEnd = null;
            routeJobId = CompanionRoutePlanner.Submit(grid);
            requestGoal = goal;
            lastRouteRequest = now;
            retryDelay = RouteCooldown;
            windowRequests++;
            replans++;
            revision++;
        }

        private void PollRoute(Vector2 feet, Vector2 goal)
        {
            if (routeJobId < 0) return;
            if (!CompanionRoutePlanner.TryTake(routeJobId, out var result))
            {
                if (CompanionRoutePlanner.Superseded(routeJobId)) routeJobId = -1;
                return;
            }
            routeJobId = -1;
            if (Vector2.DistanceSquared(goal, result.RequestGoal) > RouteGoalShift * RouteGoalShift) return;
            if (result.Status == CompanionRouteStatus.Reached || result.Status == CompanionRouteStatus.Partial)
            {
                var next = CompanionRoutePath.From(result);
                if (next == null) return;
                float remaining = next.Observe(feet, out float off, true);
                if (off > RouteGoalShift || remaining < RouteProgressEpsilon) return;
                // Advancing the trial cursor is not progress. Only Observe
                // can give physical movement credit. Owner warps reset both.
                if (result.EntranceSequence != 0) attemptedEntrance = result.EntranceSequence;
                route = next;
                routeBestRemaining = remaining + off;
                routeChanged = true;
                renewRoute = false;
                routeLostAt = NoProgressFrames;
                return;
            }
            if (result.UnknownCell is Point missing && Main.netMode == 1 && !WorldTileKnowledge.CellKnown(missing.X, missing.Y))
            {
                routeMissing = missing;
                return;
            }
            if (result.Status == CompanionRouteStatus.Exhausted || result.Status == CompanionRouteStatus.RegionLimited)
            {
                if (acceptance.Kind == NavigationGoalKind.Follow && result.NextSide != 0)
                {
                    routeSide = result.NextSide;
                    routeStatus = NavigationQueryStatus.NeedsMoreRegion;
                    return;
                }
                retryDelay = RouteExhaustedBackoff;
                routeStatus = result.Status == CompanionRouteStatus.Exhausted && !result.UnknownCell.HasValue
                    ? NavigationQueryStatus.NoRouteInKnownGraph : NavigationQueryStatus.NeedsMoreRegion;
                if (routeStatus == NavigationQueryStatus.NoRouteInKnownGraph)
                    routeEnd = result.Nodes != null && result.Nodes.Length != 0
                        ? result.Nodes[result.Nodes.Length - 1] : new Point(result.StartX, result.StartY);
            }
        }

        private void TrackRoute(Vector2 feet, Vector2 goal, uint now)
        {
            if (route == null) return;
            float remaining = route.Observe(feet, out float off);
            // A partial segment near its end needs a successor. Once exhausted
            // discard it even if the worker is late, so it cannot pull us back.
            renewRoute = route.Partial && remaining <= RouteGoalShift;
            bool stale = Vector2.DistanceSquared(goal, route.RequestGoal) > RouteGoalShift * RouteGoalShift;
            bool exhausted = remaining <= RouteProgressEpsilon || off > RouteGoalShift;
            if (!stale && !exhausted && NoProgressFrames - routeLostAt < RouteAbandonFrames) return;
            if (!stale && !exhausted) route.BlockNearestSegment(routeOwner, feet, now);
            route = null;
            renewRoute = false;
            routeChanged = true;
        }

        // HUD access never polls a job, observes a position or advances a step.
        // The host checks actor ownership and the current activity before use.
        internal bool PathMatches(long activeGeneration, NavigationGoalKind kind) =>
            generation == activeGeneration && acceptance.Kind == kind;

        internal bool CopyPathView(Player body, CompanionPathView view)
        {
            view.Clear();
            if (zoneRevision != CompanionZones.Current.Revision || !hasGoal || TemporaryControl || body.width != bodyWidth || body.height != bodyHeight || body.CCed || body.dead || !body.active ||
                body.gravDir != gravityDirection || pendingAction != 0 || delivered) return false;
            bool waiting = awaitingCell.HasValue || routeMissing.HasValue || missingContact.HasValue;
            bool accepted = movementDeliveredAt == Main.GameUpdateCount;
            if (!accepted && !awaitingCell.HasValue) return false;
            if (!waiting && accepted && liftDeck.HasValue && route != null &&
                (liftMount < 0 ? Flying : body.mount.Active && body.mount.Type == liftMount) &&
                Vector2.DistanceSquared(lastGoal, route.RequestGoal) <= RouteGoalShift * RouteGoalShift)
            {
                // This is a real routed ascent. Join at the current body,
                // never at the last ground forecast or a hypothetical jump.
                view.Begin(body, default, 0);
                view.Continue(route, body);
                return view.RouteStart >= 0;
            }
            if (!waiting && wallFlight.Side != 0 && accepted && !supported && !Flying)
            {
                view.Begin(body, default, 0);
                view.Stop = CompanionNativeContact.Feet(body) + body.netOffset;
                view.Status = "前方受阻";
                return true;
            }
            if (Flying) return false;
            bool current = accepted && !retiredForecast && program.Length > 0 && programFrame > 0 && programFrame <= program.Length &&
                (committed || Vector2.DistanceSquared(program.Goal, lastGoal) <= GoalShift * GoalShift);
            if (!current && !awaitingCell.HasValue && !routeMissing.HasValue && (route == null || !supported)) return false;
            view.Begin(body, current ? program : default, programFrame);

            bool standing = supported && !committed && Math.Abs(body.velocity.X) <= .25f;
            // The selector returns a neutral Stand when no safe candidate
            // exists. It cannot accrue failed movement attempts, even if the
            // worker still has a direction that the body cannot take.
            bool noSafeStep = standing && current && program.Kind == CompanionStepSelector.Kind.Stand;
            bool stalled = standing && NoProgressFrames - (route == null ? 0 : routeLostAt) >= RouteAbandonFrames;
            bool pending = routeJobId >= 0 && Vector2.DistanceSquared(lastGoal, requestGoal) <= RouteGoalShift * RouteGoalShift;
            bool validRoute = route != null && !routeChanged && !awaitingCell.HasValue &&
                Vector2.DistanceSquared(lastGoal, route.RequestGoal) <= RouteGoalShift * RouteGoalShift &&
                NoProgressFrames - routeLostAt < RouteAbandonFrames;
            // Small owner movement preserves a real jump even if the distant
            // destination has already invalidated the old coarse direction.
            if (validRoute && (!current || program.Landed && (view.ShortCount > 1 || supported)))
                view.Continue(route, body);

            if (waiting)
            {
                Point cell = (awaitingCell ?? routeMissing ?? missingContact).Value;
                view.Partial = false;
                view.Marker = new Vector2(cell.X * 16f + 8f, cell.Y * 16f + 8f);
                view.MarkerText = "地形未加载";
                view.Status = awaitingCell.HasValue ? "等待地形加载" : "地形未加载";
            }
            else if (pending && (!validRoute || noSafeStep) && !committed)
            {
                // Do not flash a label for the usual one-frame worker handoff.
                if (Main.GameUpdateCount - lastRouteRequest >= 10) view.Status = "正在找路";
            }
            else if ((!validRoute || noSafeStep) && !committed)
            {
                bool relevant = Vector2.DistanceSquared(lastGoal, requestGoal) <= RouteGoalShift * RouteGoalShift;
                bool exhausted = !validRoute && relevant && routeStatus == NavigationQueryStatus.NoRouteInKnownGraph && routeEnd.HasValue;
                if (exhausted)
                {
                    var end = routeEnd.Value;
                    view.Marker = new Vector2(end.X * 16 + 8, (end.Y + (gravityDirection < 0 ? 1 : 0)) * 16);
                    view.MarkerText = "路线到此";
                }
                if (stalled || noSafeStep)
                {
                    view.Stop = CompanionNativeContact.Feet(body) + body.netOffset;
                    view.Status = noSafeStep ? "未找到安全走法" :
                        exhausted || routeFailed && relevant ? "暂未找到通路" : "前方受阻";
                }
            }
            else if (validRoute && view.RouteStart >= 0)
            {
                var feet = CompanionNativeContact.Feet(body);
                // A jump rises on almost any route. Count a real horizontal
                // departure, not a lone grid turn or a momentary change in Y.
                float dx = lastGoal.X - feet.X;
                float departure = view.Points[view.RouteStart].X - view.Points[0].X;
                if (Math.Abs(dx) >= 16f && Math.Abs(departure) >= 16f && dx * departure < 0f)
                    view.Status = "正在绕路";
            }
            return view.Count > 1 || view.Marker.HasValue || view.Status.Length != 0;
        }

        // Raw local forecast for the existing motion checks, in top-left coordinates.
        // 只读不改：绘制与决定在同一个游戏线程上，这里不复制整条路线、也不分配。
        internal int CopyPredictedTrail(Vector2[] destination)
        {
            var trail = program.Predicted;
            if (trail == null || program.Length <= 0 || programFrame >= program.Length) return 0;
            int count = Math.Min(destination.Length, program.Length - programFrame + 1);
            Array.Copy(trail, programFrame, destination, 0, count);
            return count;
        }

        // 走出边缘与空中自救的致命判定都在 CompanionFallSafety；这里只负责把自救手段接出去。
        private void TryRescue(Player body, CompanionMobilitySnapshot state, ref CompanionMobilityFrame frame, bool fatal)
        {
            lastRescue = Main.GameUpdateCount;
            var hook = body.QuickGrapple_GetItemToUse();
            if (hook != null && !hook.IsAir && state.HookRange > 0f && !state.GrappleAttached &&
                !body.noItems && !body.cursed && !body.CCed && !state.HandBusy)
            {
                long reads = 0;
                var contact = SmartFallGeometry.Contact(body, ref reads);
                // 扫不到落点时钩爪规划拿不到可用窗口，改用飞行或二段跳自救。
                if (contact.Found)
                {
                    var plan = rescueHook.FindAdmitted(body, hook, contact, ref reads, acceptsHook);
                    if (plan.Found)
                    {
                        frame.Activation = CompanionMovementActivation.Hook;
                        frame.WorldX = plan.Target.X;
                        frame.WorldY = plan.Target.Y;
                        frame.Sequence = ++sequence;
                        frame.EmergencyHand = true;
                        return;
                    }
                }
            }
            if (fatal && CompanionFallSafety.CanRise(state)) frame.Jump = true;
        }

        private static CompanionMobilityFrame Idle() => new CompanionMobilityFrame
        {
            ActionId = 0,
            Move = 0,
            Vertical = 0,
            Dash = 0,
            Jump = false,
            Drop = false,
            EmergencyHand = false,
            TemporaryGoal = false,
            Activation = CompanionMovementActivation.None,
            WorldX = 0f,
            WorldY = 0f,
            PylonSource = null,
            ItemSlot = 0,
            Sequence = 0,
            MountTypePlusOne = 0,
            DoorPass = 0,
            DoorFamily = CompanionDoorFamily.None,
            // 状态栏与宿主消费方要求非空：移动中沿用既有文案，停留与被控时改为"停留"。
            Status = "跟随中"
        };
    }
}
