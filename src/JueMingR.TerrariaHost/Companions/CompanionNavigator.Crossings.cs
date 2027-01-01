using System;
using JueMingR.Features.Companions;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // A local crossing is a route with a particular receiving surface. The
        // same object goes to presentation and post-Update projection. Never
        // replace an outstanding worker job, descent or unobserved movement.
        private readonly CompanionAscent ascent = new CompanionAscent();
        private readonly CompanionHookReceipt hookReceipt = new CompanionHookReceipt();
        private readonly CompanionPassageProgress passageProgress = new CompanionPassageProgress();
        private CompanionRoutePath localPath;
        private AscentBody departure;
        private AscentPhase localPhase;
        private int localRevision, exitRequest, exitAdmitted;
        private bool recovering, localIssued;
        private bool Crossing => ascent.Active || probe.overhead.Active;
        private bool CrossingLocked => ascent.Locked || probe.overhead.Active && (probe.overhead.Rising || probe.overheadShot != 0);
        private bool LocalRoute => localPath != null && ReferenceEquals(localPath, route);

        // Cache only a declined local survey. A grounded launch, change of
        // posture or new goal is independent from a declined hover approach.
        // Do not consume the team's next capture slot on every idle update.
        private Vector2 declinedOrigin, declinedGoal;
        private uint? declinedAt;
        private int declinedShape;
        private bool RecentlyDeclined(Player body, Vector2 goal)
        {
            return declinedAt.HasValue && Main.GameUpdateCount - declinedAt < RouteCooldown &&
                declinedShape == capability && declinedFloor == supported &&
                Vector2.DistanceSquared(declinedOrigin, body.Bottom) <= GoalShift * GoalShift &&
                Vector2.DistanceSquared(declinedGoal, goal) <= GoalShift * GoalShift;
        }
        private bool declinedFloor;

        private void DeclineSurvey(Player body, Vector2 goal)
        {
            declinedOrigin = body.Bottom;
            declinedFloor = supported;
            declinedGoal = goal;
            declinedShape = capability;
            declinedAt = Main.GameUpdateCount;
        }

        // Retiring a goal revokes its plan and accounting. It does not grant
        // the next task an unobserved body or cancel a native operation.
        private void EndCrossing()
        {
            recovering |= CrossingLocked;
            if (LocalRoute) route = null;
            localPath = null;
            probe.overhead.Active = localIssued = false;
            ascent.Reset();
            localPhase = AscentPhase.Other;
            exitRequest = exitAdmitted = 0;
        }

        private AscentBody Departure(Player body, CompanionMobilityState native, Vector2 goal, bool wings)
        {
            var s = native.Observed;
            var feet = body.Bottom;
            bool mounted = body.mount.Active;
            bool hover = mounted && s.MountHover && s.UnlimitedMountHover;
            bool contact = supported || hover && CompanionNativeContact.Supported(body, body.position);
            bool airStart = !Crossing && !contact && hover && feet.Y <= goal.Y && goal.Y - feet.Y <= body.height &&
                CompanionMobilityGeometry.StableHoverNear(body, feet, true);
            float floor = feet.Y;
            if (!Crossing && !contact && !airStart)
            {
                if (!hover || !CompanionMotionProbe.TryFixedLanding(body, out float depth)) return default;
                floor += depth;
            }
            if (!Crossing && contact && Math.Abs(body.velocity.Y) < .1f)
                floor = (float)Math.Round(feet.Y / 16) * 16;
            return new AscentBody {
                X = feet.X, Y = feet.Y, Vx = body.velocity.X, Vy = body.velocity.Y,
                GoalX = goal.X, GoalY = goal.Y, Radius = acceptance.Horizontal,
                Width = body.width, Height = body.height, RestHeight = (int)body.DefaultSize.Y,
                AirStart = airStart, GroundY = floor, Ground = supported,
                Contact = contact && Math.Abs(body.velocity.Y) <= .1f, Mounted = mounted,
                Hover = hover, CanFly = wings, Release = s.ReleaseJump, Jumping = body.jump > 0,
                Dismount = mounted && !s.HandBusy && s.CanDismount && CompanionMobilityGeometry.DismountFits(body) &&
                    native.Result != CompanionMobilityResult.Started,
                JumpRise = CompanionRouteGrid.JumpRise(s),
                Lift = wings ? 16 * CompanionMotionProbe.WingLiftRows(s, s.WingTime, supported) : 0,
                Speed = s.WingSpeed, Acceleration = Math.Min(s.RunAcceleration, s.WingAcceleration),
                Fuel = s.UnlimitedWings ? float.MaxValue : s.WingTime,
                LiftDuration = s.WingTime + s.JumpHeight + s.JumpSpeed / Math.Max(.02f, Math.Abs(s.Gravity)),
                Brake = Math.Max(.05f, s.RunSlowdown),
                HoverAccel = hover ? CompanionNativeContact.HoverAcceleration(body) : 0
            };
        }

        private bool SelectCrossing(Player body, CompanionMobilityState native, Vector2 goal,
            bool wings, bool allowed, bool surfaceGoal, ref CompanionMobilityFrame frame, out bool vertical)
        {
            var s = native.Observed;
            vertical = false;
            bool prior = Crossing;
            bool locked = CrossingLocked;
            bool exiting = exitRequest != 0 && native.Sequence == exitRequest &&
                native.Action == CompanionMovementActivation.Dismount;
            bool pull = probe.overhead.Active && (native.Action == CompanionMovementActivation.Hook &&
                native.Sequence == probe.overheadShot || native.Action == CompanionMovementActivation.ReleaseHook &&
                native.Sequence == probe.overhead.Release);
            bool busy = route != null && !LocalRoute || routeJobId >= 0 || routeMissing.HasValue ||
                renewRoute || programFrame < program.Length || committed || delivered ||
                !exiting && !pull && native.Result == CompanionMobilityResult.Started;
            if (!allowed || busy || body.gravDir != 1 || s.Wet || s.Pulley || body.IsRidingTracks ||
                !pull && (s.GrappleAttached || s.GrappleInFlight) || s.DashActive ||
                body.mount.Active && !s.UnlimitedMountHover ||
                native.AwaitingEquipmentObservation || probe.passage != 0 || probe.hatchDirection != 0 ||
                probe.doorBypass.Side != 0 || probe.liftDeck.HasValue || probe.airExit.Active || probe.Flying || probe.shaftTop.HasValue ||
                exiting && native.Result == CompanionMobilityResult.Rejected)
            {
                if (prior) EndCrossing();
                return prior;
            }
            departure = Departure(body, native, goal, wings);
            if (departure.Width == 0) return false;
            AscentStep action = default;
            bool granted = false;
            if (!probe.overhead.Active && (prior || surfaceGoal && CanCapture(Main.GameUpdateCount) &&
                !RecentlyDeclined(body, goal) && routeStatus == NavigationQueryStatus.Idle))
            {
                uint now = Main.GameUpdateCount;
                action = CompanionAscentSurvey.Propose(ascent, departure, out granted, out var missing, CanCapture(now));
                if (granted && ascent.Full) lastCapture = now;
                if (action.Phase == AscentPhase.FreeLift)
                {
                    vertical = true;
                    return false;
                }
                if (missing.HasValue) awaitingCell = missing;
                if (action.Phase == AscentPhase.Other && granted) DeclineSurvey(body, goal);
            }
            var feet = body.Bottom;
            // Re-read the work endpoint before an elevated hanging shot.
            // The floor proposal itself conveys no future hand authority.
            if (equipmentTravel && s.HookRange > 0 && action.Phase == AscentPhase.Other &&
                (!prior || probe.overhead.Active && probe.overhead.Side == 0 && probe.overheadShot == 0))
                probe.leg.anchor = HostCompanions.ConstructionHookTarget(body);
            if (Receiver == Landing.Hook)
            {
                // The face is not a walkable deck. Only the live hand owner
                // can confirm this endpoint, including a lifted shot.
                probe.leg.hanging = true;
                if (probe.overheadShot == 0 || !prior)
                {
                    if (!probe.leg.anchor.HasValue || probe.leg.anchor != workTravel?.HookFace)
                    {
                        if (prior) EndCrossing();
                        return prior;
                    }
                }
            }
            if (!prior && action.Phase == AscentPhase.Other && equipmentTravel &&
                probe.TryPlanOverhead(body, native, goal.X - feet.X, feet.Y - goal.Y,
                    workTravel != null && s.HookRange > 0 && supported && Math.Abs(body.velocity.X) <= .1f &&
                    feet.Y - goal.Y > body.height ? HostCompanions.WorkReach(workTravel, body, singleTile: true) : default))
            {
                probe.overhead.Active = true;
                localPath = null;
            }
            else if (Receiver == Landing.Hook && !prior && probe.overhead.Failed &&
                probe.overhead.Issued == Main.GameUpdateCount && probe.overhead.Anchor.ToTileCoordinates() == probe.leg.anchor)
            {
                // All supported launches towards this exact receiver failed
                // the live projectile/body sweep. Other faces remain usable.
                declinedReceiver = true;
            }

            if (probe.overhead.Active)
            {
                MotionSuggestion hook = default;
                action = probe.HookStep(body, native, ref hook);
                // Shaft geometry alone does not grant this turn. An
                // obstructed live ray or an unsafe first step rejects the
                // proposal without consuming the alternatives' input.
                if (!prior && action.Phase == AscentPhase.Retire)
                {
                    probe.overhead.Active = false;
                    return false;
                }
                Accept(hook, ref frame);
                if (hook.Activation == CompanionMovementActivation.ReleaseHook)
                {
                    probe.AcceptRelease();
                    if (probe.overhead.HandGoal.HasValue)
                    {
                        // Transfer only the approved neutral arc to the
                        // matching receipt. Hand use can now share its drop.
                        releaseSequence = frame.Sequence;
                        bankLanding = probe.overhead.HandFloor;
                        probe.overhead.Active = false;
                        EndCrossing();
                        hookControl = true;
                        GuardBoundary(body, ref frame);
                        return true;
                    }
                }
                probe.overhead.Issued = Main.GameUpdateCount;
                hookControl = true;
                departure.GoalX = probe.overhead.Anchor.X;
                departure.GoalY = probe.overhead.Anchor.Y - 8;
            }

            // The geometry proof may have reset itself. Preserve the previous
            // physical obligation independently of that cache's lifetime.
            if (action.Phase == AscentPhase.Other || action.Phase == AscentPhase.Rest ||
                action.Phase == AscentPhase.Retire && !ascent.Active)
            {
                bool held = prior || probe.overhead.Active;
                if (held)
                {
                    if (action.Phase == AscentPhase.Rest) probe.overhead.Active = false;
                    else recovering |= locked;
                    EndCrossing();
                }
                return held;
            }

            if (!probe.overhead.Active && !granted && supported && Math.Abs(body.velocity.X) > s.RunSlowdown)
                action.Axis = -Math.Sign(body.velocity.X);
            if (!probe.overhead.Active && !ascent.Selected)
            {
                if (LocalRoute) route = null;
                localPath = null;
            }
            else if (localPath == null || localRevision != ascent.Revision)
            {
                var dock = probe.overhead.Active ? new Vector2(departure.GoalX, departure.GoalY) :
                    new Vector2(ascent.Dock, ascent.DockY);
                localRevision = ascent.Revision;
                localPath = route = CompanionRoutePath.Connect(feet, goal,
                    probe.overhead.Active ? probe.overhead.LaunchX : ascent.Entry, dock, ascent.Direct,
                    probe.overhead.Active, probe.overhead.Active ? feet.Y : ascent.Floor);
                routeLostAt = NoProgressFrames;
            }
            if (LocalRoute) route.RequestGoal = goal;
            localPhase = action.Phase;
            frame.Move = action.Axis;
            frame.Vertical = action.Vertical;
            frame.Jump = action.Jump;
            if (action.Exit)
            {
                frame.Activation = CompanionMovementActivation.Dismount;
                frame.Sequence = exitRequest = ++sequence;
            }
            if (localPhase == AscentPhase.Pending) frame.Status = "停留";
            if (!awaitingCell.HasValue) frame.ActionId = pendingAction = ++actionId;
            GuardBoundary(body, ref frame);
            localIssued = true;
            return true;
        }

        private void ObserveCrossing(Player body, CompanionMobilityState native)
        {
            bool applied = delivered && native.Generation == generation;
            if (probe.overhead.Active && probe.overheadShot != 0)
            {
                bool released = probe.overhead.Release != 0;
                applied &= native.Sequence == (released ? probe.overhead.Release : probe.overheadShot) &&
                    native.Result == CompanionMobilityResult.Completed && native.Action ==
                    (released ? CompanionMovementActivation.ReleaseHook : CompanionMovementActivation.Hook);
            }
            bool contact = supported || body.mount.Active && CompanionNativeContact.Supported(body, body.position) &&
                Math.Abs(body.velocity.Y) < .1f;
            bool exited = exitAdmitted != 0 && native.Sequence == exitAdmitted &&
                native.Action == CompanionMovementActivation.Dismount &&
                native.Result == CompanionMobilityResult.Completed && !body.mount.Active;
            var feet = body.Bottom;
            if (localPhase != AscentPhase.Pending && localPhase != AscentPhase.Retire)
            {
                if (!probe.overhead.Active) ascent.Observe(feet.X, feet.Y, body.velocity.Y, contact, applied);
                bool progress = passageProgress.Observe(localPhase, departure,
                    probe.overhead.Active ? probe.overhead.Origin.Y + body.height * .5f : ascent.Floor,
                    probe.overhead.Active ? probe.overhead.LaunchX : ascent.Entry, ascent.Dock, ascent.Direct,
                    feet, body.velocity, contact, body.mount.Active, exited, applied);
                if (applied && !TemporaryControl)
                {
                    if (LocalRoute) route.Observe(feet, out _);
                    RecordTravelProgress(feet, progress);
                }
            }
            delivered = localIssued = false;
            if (NoProgressFrames - routeLostAt >= RouteAbandonFrames)
            {
                DeclineSurvey(body, lastGoal);
                EndCrossing();
            }
        }
    }
}
