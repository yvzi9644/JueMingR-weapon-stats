using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private CompanionMotionProbe probe;

        private void PrepareProbe(Player body)
        {
            probe.awaitingCell = null;
            var leg = new MotionLeg
            {
                supported = supported, committed = committed, walkedOff = walkedOff, attempted = attempted,
                equipmentTravel = equipmentTravel, walkDoors = walkDoors, leavingZone = leavingZone,
                acceptance = acceptance, requestGoal = requestGoal, lastGoal = lastGoal, lastGoalY = lastGoalY,
                lastSupportedFeetY = lastSupportedFeetY, movementDeliveredAt = movementDeliveredAt,
                retryHookAt = retryHookAt, FixedOwnerProjectionAt = FixedOwnerProjectionAt,
                NoProgressFrames = NoProgressFrames, ownerAirFrames = ownerAirFrames,
                routeJobId = routeJobId, lastRouteRequest = lastRouteRequest, retryDelay = retryDelay,
                routeMissing = routeMissing, missingContact = missingContact,
                nextAction = actionId + 1, nextSequence = sequence + 1,
                drop = program.Kind == CompanionStepSelector.Kind.Drop && programFrame < program.Length
            };
            if (ownerTrail != null && ownerTrail.TryGetCurrent(out var owner) && owner.SupportKnown &&
                (owner.Mode & CompanionOwnerTrail.Contact.Supported) != 0 && owner.Gravity == body.gravDir)
            {
                leg.supportPoint = owner.Feet;
                leg.supportWidth = owner.Width;
            }
            if (route != null)
            {
                var feet = body.Bottom;
                leg.routed = true;
                leg.endpoint = route.RequestGoal;
                leg.dashBoundary = route.DashBoundary(Math.Sign(leg.lastGoal.X - feet.X));
                int i = route.Cursor;
                if (route.TryFloorSpan(feet, out float end))
                {
                    leg.floor = end;
                    leg.turn = end - feet.X;
                }
                else
                {
                    if (i + 1 < route.Moves.Length && Vector2.DistanceSquared(route.Points[i + 1], feet) <= 4f) i++;
                    leg.turn = route.Points[i + 1].X - route.Points[i].X;
                }
                leg.transition = route.ApproachingDrop(feet, out _);
                if (route.TryPlatformRise(feet, out var deck))
                {
                    leg.deck = deck;
                    leg.launch = deck.X;
                    leg.transition = true;
                    for (i = route.Cursor; i < route.Moves.Length && i <= route.Cursor + 2; i++)
                    {
                        if (route.Moves[i] != CompanionRouteMove.PlatformRise || route.Points[i + 1] != deck) continue;
                        leg.launch = route.Points[i].X;
                        if (i + 1 < route.Moves.Length && route.Moves[i + 1] == CompanionRouteMove.PlatformRise &&
                            Math.Abs(route.Points[i + 1].X - leg.launch) <= CompanionMotionProbe.ShaftTolerance)
                            leg.nextDeck = route.Points[i + 2].Y;
                        break;
                    }
                }
            }
            probe.leg = leg;
        }

        // TryPlatformRise is a take-off query. Once the hook has lifted
        // the body, the old floor is necessarily below its feet. Match the
        // live rise and its launch column instead of requiring a second
        // take-off from that floor.
        private bool LeadsToDeck(Vector2 deck, int width)
        {
            if (route == null) return false;
            for (int i = route.Cursor; i < route.Moves.Length && i <= route.Cursor + 2; i++)
            {
                if (route.Moves[i] != CompanionRouteMove.PlatformRise) continue;
                return route.Points[i + 1].Y == deck.Y && Math.Abs(route.Points[i].X - deck.X) <= width;
            }
            return false;
        }

        private void Accept(in MotionSuggestion request, ref CompanionMobilityFrame frame)
        {
            frame.Move = request.Move;
            frame.Vertical = request.Vertical;
            frame.Jump = request.Jump;
            frame.Drop = request.Drop;
            frame.Dash = request.Dash;
            frame.ClimbWall = request.ClimbWall;
            if (request.ActionId != 0) frame.ActionId = pendingAction = ++actionId;
            awaitingCell = awaitingCell ?? probe.awaitingCell;
            if (request.Activation == CompanionMovementActivation.None) return;
            frame.Sequence = ++sequence;
            frame.Activation = request.Activation;
            frame.MountTypePlusOne = request.MountTypePlusOne;
            frame.ItemSlot = request.ItemSlot;
            frame.DoorPass = request.DoorPass;
            frame.DoorFamily = request.DoorFamily;
            frame.WorldX = request.WorldX;
            frame.WorldY = request.WorldY;
        }
    }
}
