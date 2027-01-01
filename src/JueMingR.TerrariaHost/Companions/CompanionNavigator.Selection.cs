using System;
using JueMingR.Features.Companions;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private enum Motion { Ground, Passage, Deck, Obstacle, Medium, Traverse, Flight, Wedge, Transit, Rope }
        private Motion steering;

        // Continuation requires both the selected motion and its live geometric
        // premise. A stale cache or a matching label alone confers no priority.
        private bool Underway(Motion motion)
        {
            if (motion != steering) return false;
            switch (motion)
            {
                case Motion.Passage: return probe.passage != 0 || probe.hatchDirection != 0 || probe.doorBypass.Side != 0;
                case Motion.Wedge: return probe.wedgeDirection != 0;
                case Motion.Medium: return probe.liftDeck.HasValue;
                case Motion.Traverse: return probe.traverse != CompanionMotionProbe.Traverse.None &&
                    (!supported || probe.climbShot != 0 || probe.traverse == CompanionMotionProbe.Traverse.Gap);
                case Motion.Obstacle: return probe.ridge.Side != 0;
                case Motion.Flight: return probe.airExit.Active || probe.shaftTop.HasValue;
                default: return false;
            }
        }

        private bool BlockedLaunch(Player body, in CompanionMobilitySnapshot state, bool wings)
        {
            if (!(probe.shaftLiquid is Point cell)) return false;
            probe.AgilityCells++;
            if (Vector2.DistanceSquared(lastGoal, probe.blockedShaftGoal) > GoalShift * GoalShift ||
                Vector2.DistanceSquared(body.Bottom, probe.blockedLaunch) > 24f * 24f ||
                !CompanionMobilityGeometry.Known(cell.X, cell.Y) || Main.tile[cell.X, cell.Y].liquid == 0)
            {
                probe.shaftLiquid = null;
                if (route == null && routeJobId < 0 && !routeMissing.HasValue)
                {
                    retryDelay = RouteCooldown;
                    routeFailed = false;
                    windowRequests = replans = 0;
                }
                return false;
            }
            return route == null && supported && !wings && state.ExtraJumps <= 0 && !state.RocketAvailable;
        }

        private bool SelectMovement(Player body, CompanionMobilityState native, Vector2 goal,
            Vector2 targetVelocity, bool ownerInAir, bool tactical, bool doorGoal, bool hoverDoor, bool stepGoal,
            bool wings, NavigationAcceptance desired, float dx, float dy, int direction, ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            bool local = !tactical && !leavingZone && !missingContact.HasValue && !HoldingPosition &&
                doorGoal && desired.Kind != NavigationGoalKind.Waypoint;
            bool requested = routeJobId >= 0 || routeMissing.HasValue;
            bool open = !committed && route == null && !requested;
            bool mounted = body.mount.Active || state.Wet || state.Pulley;
            bool shaft = probe.leg.deck.HasValue;
            bool attached = state.Pulley || body.IsRidingTracks;
            bool launch = equipmentTravel && !committed;
            bool air = equipmentTravel && (!committed || walkedOff);
            bool freeLift = false;

            // Native receipts and previously admitted route segments are
            // obligations. No speculative candidate can race an unobserved step.
            if (stepGoal && stepSequence != 0 && FollowStep(body, native, goal, ref frame)) return true;
            bool approach = dy >= 16 || hoverDoor && !supported && dy <= 0 &&
                Math.Abs(dx) > CompanionMotionProbe.RideApproachWidth;
            bool tether = Receiver == Landing.Hook;
            if ((Crossing || (Receiver == Landing.Surface || tether) && open && local && approach && !Underway(steering)) &&
                SelectCrossing(body, native, goal, wings, local, !ownerInAir && !tether, ref frame, out freeLift))
            {
                steering = Motion.Ground;
                return true;
            }
            if (launch && !mounted && !shaft && BlockedLaunch(body, state, wings))
            {
                RequestRoute(body, state, body.Bottom, lastGoal, Main.GameUpdateCount);
                ClearProgram();
                frame.ActionId = pendingAction = ++actionId;
                GuardBoundary(body, ref frame);
                return true;
            }

            // Work on private poses. All alternatives see the same receiver
            // and action edges. Rejected proposals may charge reads but may
            // not publish an input, replace the program or alter its route.
            var choice = new CompanionMovementChoice();
            Motion selected = Motion.Ground;
            MotionSuggestion request = default;
            CompanionMotionProbe winner = default;
            Point? unknown = null;
            bool hold = false;
            bool shape = desired.Kind == NavigationGoalKind.FixedStand && !tactical && !committed;
            bool retryFromFloor = shape && !requested && Receiver == Landing.Surface && !TemporaryControl &&
                StalledAboveFloor(body, state);
            bool atDoor = doorGoal && !tactical && !committed && !attached;
            bool powered = wings && (state.UnlimitedWings || state.WingTime > 0);
            bool verifiedLift = freeLift && powered && !probe.FlightBlocked && supported && !mounted &&
                dy >= LiftHeight && departure.Lift >= dy;
            bool carrying = probe.liftDeck.HasValue;
            bool formRequired = shape && body.mount.Active && Math.Abs(dx) <= 256 &&
                !CompanionMobilityGeometry.TransportSpace(goal - new Vector2(body.width * .5f, body.height),
                    body.width, body.height);

            void Evaluate(Motion motion)
            {
                if (hold) return;
                bool continuing = Underway(motion);
                var trial = probe.Trial();
                MotionSuggestion offer = default;
                bool valid;
                switch (motion)
                {
                    case Motion.Transit:
                        valid = trial.TryTransit(body, native, goal, Receiver == Landing.Hover, ref offer);
                        break;
                    case Motion.Rope:
                        valid = trial.ProposeRope(body, native, goal, ref offer);
                        break;
                    case Motion.Wedge:
                        valid = trial.TryWedge(body, goal, false, false, ref offer);
                        break;
                    case Motion.Passage:
                        valid = trial.doorBypass.Side != 0 && trial.ContinueDoorBypass(body, native, goal, ref offer) ||
                            trial.CrossHatch(body, native, goal, ref offer) ||
                            trial.CrossDoor(body, native, goal, direction, hoverDoor, ref offer);
                        break;
                    case Motion.Deck:
                        valid = trial.TryFixedStand(body, native, goal, retryFromFloor, ref offer);
                        break;
                    case Motion.Obstacle:
                        valid = trial.TryObstacleFlight(body, native, goal, wings, ref offer);
                        break;
                    case Motion.Medium:
                        valid = trial.TryEnvironment(body, native, goal, targetVelocity, ownerInAir, ref offer);
                        break;
                    case Motion.Traverse:
                        valid = trial.TryAgility(body, native, dx, dy, wings, ref offer);
                        break;
                    case Motion.Flight:
                        // Only the owner reads the task, and only for a
                        // repeated launch. The trial receives geometry.
                        if (shape && supported && !mounted && workTravel != null && !workTravel.AirWork)
                        {
                            int side = trial.RepeatedLiftSide(body, dx, dy);
                            if (side != 0) trial.RecheckLift(body, side, HostCompanions.WorkReach(workTravel, body));
                        }
                        valid = !trial.NeedsWallRoute(body, dx, dy) &&
                            trial.Fly(body, state, dx, dy, targetVelocity, ownerInAir, ref offer);
                        break;
                    default: throw new InvalidOperationException();
                }
                probe.Charge(trial);
                probe.RememberSurvey(trial);
                if (!valid)
                {
                    if (continuing) Retire(motion);
                    return;
                }

                if (trial.awaitingCell.HasValue)
                {
                    unknown = unknown ?? trial.awaitingCell;
                    hold = continuing || attached;
                    return;
                }
                bool entrance = offer.Opening.HasValue || trial.passage != 0 || trial.hatchDirection != 0 ||
                    trial.doorBypass.Side != 0 || trial.wedgeDirection != 0;
                // Shape and resource edges are constraints on this same
                // passage, not a transfer of authority to the proposing item.
                bool fitting = (formRequired || retryFromFloor) && motion == Motion.Deck;
                bool charging = body.mount.Active && supported && body.mount.FlyTime == 0 &&
                    !body.mount.CanHover() && offer.ActionId == 0 && offer.Activation == CompanionMovementActivation.None &&
                    dy > 0 && state.MountUseWings && !state.Wet;
                // An aligned approach with a closed far side cannot yield
                // to an unverified direct thrust through that same opening.
                bool obstructed = offer.Exit is Rectangle exit && offer.Opening is Rectangle opening &&
                    (exit.Center.X - opening.Center.X) * direction > 0 &&
                    (goal.X - opening.Center.X) * direction > 0 && body.Bottom.Y >= opening.Top &&
                    body.Top.Y <= opening.Bottom;
                bool receiver = attached || continuing && entrance || charging || obstructed;
                bool turn = motion == Motion.Obstacle && trial.ridge.Side != 0;
                // An exhausted wing can only coast. A legal mid-air transfer
                // to a verified unbounded flight source still supplies lift.
                bool airborneLift = !supported && !powered && !state.Wet && dy > 0 &&
                    offer.Activation == CompanionMovementActivation.QuickMount && offer.MountTypePlusOne > 0;
                bool approachLane = offer.Launch.HasValue && supported &&
                    Math.Abs(offer.Launch.Value.Y - body.Bottom.Y) <= .1f &&
                    DirectApproach(body, offer.Launch.Value.X - body.Bottom.X);
                bool reaches = approachLane || motion == Motion.Transit || motion == Motion.Rope ||
                    offer.Activation == CompanionMovementActivation.QuickCart ||
                    offer.Activation == CompanionMovementActivation.Hook && trial.traverse != CompanionMotionProbe.Traverse.None;
                bool connected = reaches || entrance || fitting || turn || airborneLift || shaft && (trial.liftDeck.HasValue || motion == Motion.Traverse ||
                    motion == Motion.Medium && offer.Move != 0) || motion == Motion.Flight && verifiedLift;
                float gap = approachLane ? Math.Abs(offer.Launch.Value.X - body.Bottom.X) :
                    turn ? Math.Abs(trial.ridge.X - body.Bottom.X) :
                    shaft ? Math.Abs(probe.leg.launch - body.Bottom.X) :
                    receiver || entrance || fitting || reaches ? 0 : Math.Max(0, Math.Abs(dx) - desired.Horizontal);
                float speed = Math.Max(.01f, motion == Motion.Flight ? state.WingSpeed : state.Speed);
                // Compare remaining height on this same leg. Fuel estimates
                // never establish a landing or consume a native use.
                float margin = 0;
                if (trial.liftDeck.HasValue && trial.liftMount >= 0 && state.UnlimitedMountHover)
                    margin = float.MaxValue;
                else if (motion == Motion.Flight || trial.liftDeck.HasValue && trial.liftMount < 0)
                    margin = Math.Max(0, CompanionMotionProbe.WingLiftRows(state, state.WingTime, supported) * 16 -
                        (shaft ? body.Bottom.Y - probe.leg.deck.Value.Y : dy));
                if (!choice.Offer(continuing, receiver, connected, offer.Activation != CompanionMovementActivation.None,
                    gap, speed, margin)) return;
                selected = motion;
                request = offer;
                winner = trial;
                hold = continuing || receiver;
            }

            // Geometry restricts admission before the bounded native probes.
            // An occupied portal or restraint has no legal alternative until
            // its live probe releases it; a free shaft can have several.
            var active = Underway(steering) ? steering : Motion.Ground;
            bool Can(Motion motion)
            {
                switch (motion)
                {
                    case Motion.Transit: return local && open && launch && (Receiver == Landing.Transit || Receiver == Landing.Hover) &&
                        !renewRoute && !delivered && programFrame >= program.Length && !Underway(steering);
                    case Motion.Rope: return air && !body.mount.Active && !state.GrappleAttached &&
                        (state.Pulley || !shaft && !carrying && !body.IsRidingTracks);
                    case Motion.Passage: return atDoor;
                    case Motion.Wedge: return launch && !mounted && (probe.wedgeDirection != 0 || open && dy <= -32);
                    case Motion.Deck: return shape;
                    case Motion.Obstacle: return launch && !attached && !state.Wet && !shaft && !carrying;
                    case Motion.Medium: return air;
                    case Motion.Traverse:
                        if (committed)
                            return equipmentTravel && !supported && !mounted && !tactical && !requested && route == null &&
                                state.HookRange > 0 && dy > LiftHeight && body.jump == 0 && body.velocity.Y >= 0 &&
                                Math.Abs(body.velocity.X) < .1f && probe.traverse == CompanionMotionProbe.Traverse.None;
                        return launch && !mounted && (shaft || dy > 0 ||
                            Math.Abs(dx) > body.width || probe.traverse != CompanionMotionProbe.Traverse.None);
                    case Motion.Flight: return air && wings && !shaft && !carrying;
                    default: return false;
                }
            }
            if (Can(active)) Evaluate(active);
            void Consider(Motion m)
            {
                if (!hold && m != active && Can(m)) Evaluate(m);
            }
            Consider(Motion.Passage);
            Consider(Motion.Wedge);
            Consider(Motion.Deck);
            Consider(Motion.Transit);
            Consider(Motion.Rope);
            Consider(Motion.Obstacle);
            Consider(Motion.Medium);
            Consider(Motion.Traverse);
            Consider(Motion.Flight);
            if (selected == Motion.Ground)
            {
                if (!unknown.HasValue) return false;
                awaitingCell = unknown;
                return true;
            }

            // A body already able to roll to a supported stop need not spend
            // an item edge to change shape. Query the whole short floor strip,
            // including the final contact. A drop-through deck still needs
            // its mounting/dismounting proof; it is not a solid floor.
            if (!formRequired && selected == Motion.Medium && request.Activation == CompanionMovementActivation.Dismount &&
                supported && !state.Wet && !state.Pulley && desired.RequiresStableSupport &&
                Math.Abs(dy) <= desired.Vertical && Math.Abs(dx) < CompanionMotionProbe.RideApproachWidth &&
                CompanionRouteGrid.Classify((int)(goal.X / 16), (int)Math.Round(goal.Y / 16)) == CompanionRouteGrid.Solid &&
                DirectApproach(body, dx))
                return false;

            winner.Charge(probe);
            winner.RememberSurvey(probe);
            winner.RestoreBuffers(probe);
            probe = winner;
            steering = selected;
            if (selected == Motion.Flight && !probe.shaftTop.HasValue && !probe.airExit.Active && !supported)
                probe.OfferDash(body, state, dx, ref request);
            if (probe.wetFooting)
            {
                probe.wetFooting = false;
                if (route != null && route.TryPlatformRise(body.Bottom, out var rise) &&
                    Math.Abs(rise.X - probe.blockedLaunch.X) <= body.width)
                {
                    DiscardRoute();
                    routeChanged = true;
                }
            }
            if (selected == Motion.Medium && probe.liftDeck.HasValue)
            {
                probe.ResetAgility();
                probe.wallFlight = default;
            }
            if (selected == Motion.Medium && (!probe.liftDeck.HasValue || probe.liftMount >= 0) ||
                selected == Motion.Passage || selected == Motion.Wedge || selected == Motion.Traverse ||
                selected == Motion.Rope || selected == Motion.Transit)
                probe.StopFlight();
            if (selected == Motion.Passage && probe.doorBypass.Side != 0)
            {
                probe.ridge = default;
                probe.liftDeck = null;
                probe.ResetRideLanding();
            }
            if ((!committed || walkedOff || selected == Motion.Traverse &&
                probe.traverse == CompanionMotionProbe.Traverse.Step) && program.Length > 0) ClearProgram();
            Accept(request, ref frame);
            GuardBoundary(body, ref frame);
            return true;
        }

        private void Retire(Motion motion)
        {
            steering = Motion.Ground;
            switch (motion)
            {
                case Motion.Passage:
                    probe.passage = probe.hatchDirection = 0;
                    probe.doorBypass = default;
                    break;
                case Motion.Wedge: probe.wedgeDirection = 0; break;
                case Motion.Obstacle: probe.ridge = default; break;
                case Motion.Flight: probe.StopFlight(); break;
                case Motion.Traverse: probe.ResetAgility(); break;
                case Motion.Medium:
                    if (probe.liftDeck.HasValue && probe.liftMount < 0) probe.StopFlight();
                    probe.liftDeck = null;
                    break;
            }
        }
    }
}
