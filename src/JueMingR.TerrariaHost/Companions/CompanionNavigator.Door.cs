using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // The navigator owns only the approach and crossing. The actor's
        // mobility receipt exclusively owns the right to close an opened door.
        private Point doorway;
        private int passage;
        private bool routePassage;

        // An owner can turn back before we brake. When the opening is
        // already clear but we are steering back into it, keep it for the
        // return crossing rather than shutting it in front of ourselves.
        internal bool EnteringDoor(CompanionDoor door, Player body) =>
            passage != 0 && doorway == door.Hinge && passage * (door.Target.X - body.Center.X) > 0f;

        // World edits can narrow an opening after capture. Check just the
        // occupied lip row at the current edge (or the next one after the
        // approach), never walk the rest of the route on the game thread.
        private void CheckNearbyOpening(Vector2 feet)
        {
            if (route == null) return;
            int last = Math.Min(route.Moves.Length, route.Cursor + 2);
            for (int i = route.Cursor; i < last; i++)
            {
                var move = route.Moves[i];
                if (move != CompanionRouteMove.EdgeDrop && move != CompanionRouteMove.PlatformDrop) continue;
                float x = route.Points[i + 1].X;
                if (Math.Abs(x - feet.X) > 48f || Math.Abs(route.Points[i].Y - feet.Y) > 9f) return;
                int row = route.Cells[i].Y;
                int first = (int)Math.Floor((x - bodyWidth * .5f) / 16f);
                int end = (int)Math.Ceiling((x + bodyWidth * .5f) / 16f);
                for (int col = first; col < end; col++)
                {
                    var cell = CompanionRouteGrid.MovementCell(col, row, gravityDirection < 0);
                    if (cell == CompanionRouteGrid.Air ||
                        cell == CompanionRouteGrid.Platform && move == CompanionRouteMove.PlatformDrop) continue;
                    DiscardRoute();
                    routeChanged = true;
                    if (cell == CompanionRouteGrid.Unknown) awaitingCell = new Point(col, row);
                    return;
                }
                return;
            }
        }

        private bool CrossDoor(Player body, CompanionMobilityState native, Vector2 goal, int direction, bool hovering,
            ref CompanionMobilityFrame frame)
        {
            int previous = passage;
            passage = 0;
            if (!supported && !hovering || committed || !walkDoors) return false;

            // On a detour the owner can be below us and on the opposite
            // side of the screen. Only the current floor span can authorize
            // a door, never a later crossing after a jump, drop or U-turn.
            bool sameFloor = Math.Abs(body.Bottom.Y - goal.Y) <= 32f;
            bool routed = route != null && Vector2.DistanceSquared(goal, route.RequestGoal) <= RouteGoalShift * RouteGoalShift;
            if (routed && previous != 0 && sameFloor)
            {
                // A real reversal across the active door can retire the
                // current leg. Mere proximity across a wall cannot.
                float hinge = doorway.X * 16 + 8;
                if ((route.RequestGoal.X - hinge) * previous > 0 && (goal.X - hinge) * previous < 0)
                    routed = false;
            }
            if (routed)
            {
                if (previous != 0 && routePassage)
                {
                    // The cursor can already point to the next descent while
                    // the trailing edge of the body is still inside the door.
                    direction = previous;
                    goal.X = doorway.X * 16 + 8 + previous * (body.width + 32);
                }
                else
                {
                    if (!route.TryFloorSpan(body.Bottom, out float end)) return false;
                    goal.X = end;
                    direction = Math.Sign(end - body.Center.X);
                }
            }
            // A nearby doorway can lead under the owner's floor. Require
            // the actual leaf on the way and an obstructed upward approach
            // before taking that shortcut away from the owner's level.
            else if (!sameFloor && (!hovering || goal.Y >= body.Bottom.Y ||
                previous == 0 && CompanionMobilityGeometry.TransportSpace(
                    body.position - new Vector2(0, 64), body.width, body.height + 64))) return false;

            CompanionDoor door = default;
            // The owner's stopping radius may extend through the door. Carry
            // the crossing until the trailing edge clears, even when the owner
            // stops on the opposite threshold. Re-read the actual tiles first.
            if (previous != 0 && CompanionDoor.TryRead(doorway, out var active) && active.Hinge == doorway &&
                (active.Open || (goal.X - active.Target.X) * previous > 0) &&
                (body.Center.X - active.Target.X) * Math.Sign(goal.X - active.Target.X) < body.width / 2f + 21f)
            {
                direction = Math.Sign(goal.X - active.Target.X);
                door = active;
            }
            else
            {
                if (direction == 0) return false;
                int x = (int)Math.Floor(((direction > 0 ? body.Right.X : body.Left.X) + direction * .1f) / 16f);
                int y = (int)Math.Floor(body.Center.Y / 16f);
                // A walking forecast can brake before AtApproach. Look just
                // beyond that braking window, never past another closed wall.
                // A hovering body can stop one column earlier at a low
                // eave. Keep the extra look local to that mounted approach.
                int columns = hovering ? 6 : 5;
                for (int i = 0; i < columns && (goal.X - (x * 16 + 8)) * direction > 0; i++, x += direction)
                {
                    if (!CompanionMobilityGeometry.Known(x, y)) return false;
                    var tile = Main.tile[x, y];
                    if (!tile.nactive()) continue;
                    if (tile.type == TileID.ClosedDoor || tile.type == TileID.OpenDoor ||
                        tile.type == TileID.TallGateClosed || tile.type == TileID.TallGateOpen)
                    {
                        if (!CompanionDoor.TryRead(new Point(x, y), out door)) return false;
                        break;
                    }
                    if (CompanionRouteGrid.Classify(x, y) == CompanionRouteGrid.Solid) return false;
                }
            }

            if (door.Family != CompanionDoorFamily.Door && door.Family != CompanionDoorFamily.Gate ||
                (goal.X - door.Target.X) * direction <= 0) return false;
            var aperture = door.Aperture;
            float distance = direction > 0 ? aperture.Left - body.Right.X : body.Left.X - aperture.Right;
            if (distance > (hovering ? 96f : 80f) || Math.Abs(body.Bottom.Y - aperture.Bottom) > (hovering ? 20f : 9f) ||
                !hovering && distance > 8f &&
                !DirectApproach(body, (distance - 6f) * direction)) return false;

            // A too-tall rider must not open the leaf on the assumption
            // that dismounting will succeed. Hand back to walking only on
            // a real nearby floor; re-read the body and door next update.
            if (body.height > aperture.Height)
                return hovering && ApproachLowDoor(body, native, aperture, direction, ref frame);

            if (hovering)
            {
                // Sustained hover needs clearance at the crossing height,
                // including over an open shaft or a platform the rider ignores.
                // A low exit can block passage even when the door can swing.
                // Treat that leaf as a barrier for flight. Never force a
                // dismount into the low exit or open it for a rejected path.
                bool high = body.position.Y < aperture.Top;
                if (body.Bottom.Y > aperture.Bottom) return false;
                var aligned = body.position;
                if (high) aligned.Y = aperture.Top + (aperture.Height - body.height) * .5f;
                var exit = new Vector2(direction > 0 ? aperture.Right : aperture.Left - body.width * 2, aligned.Y);
                var farExit = direction > 0 ? exit + new Vector2(body.width, 0f) : exit;
                // The red strip above the opening may extend past the
                // lintel. Check descent and crossing as two orthogonal
                // legs. The upper corner of their union is never visited.
                if (!CompanionMobilityGeometry.ClearBody(exit, body.width * 2, body.height) ||
                    CompanionZoneMotion.Swept(body, aligned, farExit))
                {
                    TryDoorBypass(body, native, door, direction, ref frame);
                    if (doorBypass.Side == 0 && CanTurnAtDoor(body, native) && BrakeBlockedDoor(body, direction, ref frame))
                    {
                        frame.ActionId = pendingAction = ++actionId;
                        GuardBoundary(body, ref frame);
                    }
                    return true;
                }
                if (distance > 80f) return false;
                if (distance > 8f && !CompanionMobilityGeometry.TransportSpace(
                    aligned + new Vector2(direction < 0 ? 6f - distance : 0f, 0f),
                    body.width + (int)Math.Ceiling(distance - 6f), body.height)) return false;
                ResetRideLanding();
                if (high)
                {
                    // A hovering body can stay just above the lintel forever.
                    // Lower it on the near side before requesting a swing,
                    // then re-read both clearances at the actual new height.
                    if (!CompanionMobilityGeometry.TransportSpace(body.position, body.width,
                        body.height + (int)Math.Ceiling(aligned.Y - body.position.Y))) return false;
                    ClearProgram();
                    frame.ActionId = pendingAction = ++actionId;
                    if (HoverDown(body, aligned.Y - body.position.Y)) frame.Vertical = 1;
                    GuardBoundary(body, ref frame);
                    return true;
                }
            }
            else
            {
                // Walking still requires actual support, including a possible
                // half-block step down, on the far side of the closed leaf.
                var far = new Vector2(direction > 0 ? aperture.Right : aperture.Left - body.width, aperture.Bottom - body.height);
                if (!CompanionNativeContact.TryMove(body, far, new Vector2(0f, 10f),
                    CompanionNativeContact.PlatformContact.Native(body, false, false), false, out var landing) ||
                    !landing.Ground || !CompanionMobilityGeometry.ClearBody(landing.Position, body.width, body.height) ||
                    CompanionZoneMotion.Enters(body, body.position, landing.Position))
                {
                    if (routed) { DiscardRoute(); routeChanged = true; }
                    awaitingCell = landing.MissingCell;
                    return awaitingCell.HasValue;
                }
            }
            if (!door.Open)
            {
                // InReach includes both possible swing directions. Waiting
                // for its missing section is not a failed open attempt.
                if (Main.netMode == 1)
                {
                    awaitingCell = CompanionMobilityGeometry.FirstUnknownTile(
                        new Vector2(aperture.Left - 32, aperture.Top - 32), new Vector2(aperture.Right + 32, aperture.Bottom + 32));
                    if (awaitingCell.HasValue) return true;
                }
                if (!door.SwingClear(direction) && !door.SwingClear(-direction))
                {
                    if (routed) { DiscardRoute(); routeChanged = true; }
                    return false;
                }
                if (native.Action == CompanionMovementActivation.Door && native.Target == door.Target &&
                    native.Result == CompanionMobilityResult.Rejected && Main.GameUpdateCount - native.Started < RouteCooldown)
                    return false;
            }

            doorway = door.Hinge;
            passage = direction;
            routePassage = routed;
            ClearProgram();
            if (routed) routeChanged = false;
            else if (route != null || routeJobId >= 0 || routeMissing.HasValue) DiscardRoute();
            frame.ActionId = pendingAction = ++actionId;
            if (door.Open || !door.AtApproach(body, direction)) frame.Move = direction;
            else if (!native.AwaitingEquipmentObservation && native.Result != CompanionMobilityResult.Started)
            {
                frame.Activation = CompanionMovementActivation.Door;
                frame.WorldX = door.Target.X;
                frame.WorldY = door.Target.Y;
                frame.Sequence = ++sequence;
                frame.DoorPass = direction;
                frame.DoorFamily = door.Family;
            }
            GuardBoundary(body, ref frame);
            return true;
        }

        private bool ApproachLowDoor(Player body, CompanionMobilityState native, Rectangle aperture, int side,
            ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            if (!CanTurnAtDoor(body, native) || state.HandBusy || body.DefaultSize.Y > aperture.Height ||
                !state.CanDismount || body.Bottom.Y > aperture.Bottom) return false;
            // A tall rider may ignore the platform that its walking body
            // needs. Keep both braking axes live until that body can take
            // over. Without nearby support release the door approach.
            bool braking = BrakeBlockedDoor(body, side, ref frame) || Math.Abs(body.velocity.X) > .01f;
            if (TryFixedLanding(body, out float depth, allowPlatform: true))
            {
                SteerOntoDeck(body, state, depth, ref frame);
                if (frame.Vertical > 0 && (braking || !HoverDescentClear(body, 0))) frame.Vertical = 0;
                if (frame.Activation == CompanionMovementActivation.Dismount)
                {
                    frame.Sequence = transportSequence = ++sequence;
                    transportBackoff = Main.GameUpdateCount;
                }
            }
            else if (!braking) return false;
            ResetRideLanding();
            ClearProgram();
            frame.ActionId = pendingAction = ++actionId;
            GuardBoundary(body, ref frame);
            return true;
        }

        // A three-tile opening leaves only a few pixels to coast. Release
        // Down before the next impulse would carry us onto the floor.
        private static bool HoverDown(Player body, float remaining) => remaining > HoverPressDepth(body);
    }
}
