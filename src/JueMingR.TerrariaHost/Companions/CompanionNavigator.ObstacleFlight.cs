using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // A local turn over a solid face. X and Y are the body's feet
        // at the launch column and the crossing height. Leave the real goal
        // and the progress observer untouched throughout this manoeuvre.
        private struct Ridge
        {
            internal int Side;
            internal float X, Y, End;
            internal bool Climbing, Crossing;
            internal uint Last, Since;
        }
        private Ridge ridge;
        private uint? failedRidge;

        private bool TryObstacleFlight(Player body, CompanionMobilityState native, Vector2 goal, bool wings,
            ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            float dx = goal.X - body.Center.X;
            int side = Math.Sign(dx);
            bool ride = body.mount.Active && state.MountHover && state.UnlimitedMountHover &&
                body.mount.Type != MountID.DarkMageBook;
            bool wing = wings && (state.UnlimitedWings || state.WingTime > 0);
            if (liftDeck.HasValue || body.gravDir != 1f || state.Wet || state.Pulley || state.GrappleAttached || state.GrappleInFlight ||
                native.AwaitingEquipmentObservation || state.DashActive || committed || airExit.Active || shaftTop.HasValue ||
                missingContact.HasValue || body.mount.Active && !ride || !supported && !ride && !Flying ||
                !ride && !wing && (state.HandBusy || state.MountChoices == null || state.MountChoices.Length == 0))
                return false;

            uint now = Main.GameUpdateCount;
            if (ridge.Side != 0 && (ridge.Side != side || now - ridge.Last > 1 ||
                (ridge.End - body.Center.X) * side <= 0 || (goal.X - ridge.End) * side < -16f))
                ridge = default;
            if (ridge.Side != 0 && (now - ridge.Since >= RouteAbandonFrames || !ride && !wing))
            {
                ridge = default;
                failedRidge = now;
                return false;
            }
            if (ridge.Side == 0)
            {
                if (Math.Abs(dx) < 48 || failedRidge.HasValue && now - failedRidge.Value < RouteCooldown ||
                    !ride && !wing && (transportBackoff.HasValue && now - transportBackoff.Value < 60 ||
                    transportSequence != 0 && native.Sequence == transportSequence && native.Result == CompanionMobilityResult.Rejected) ||
                    route != null && (route.TryPlatformRise(body.Bottom, out _) ||
                        route.TryFloorSpan(body.Bottom, out float end) && (end - body.Center.X) * side < 0 ||
                        route.ApproachingDrop(body.Bottom, out _))) return false;
                // Fly already owns an open lift to a higher floor and any
                // ceiling encountered on that ascent. With wings, only
                // search for a separate crest when an actual stride is
                // obstructed. Skip even that test during a free ground run.
                if (!ride && wing && (body.Bottom.Y - goal.Y >= LiftHeight || Flying && goal.Y < body.Bottom.Y ||
                    supported && body.velocity.X * side > .1f && NoProgressFrames < RetreatAfter ||
                    !CompanionTerrain.TryStride(body, side, 16, out var stride) || !stride.Wall)) return false;
                if (!FindRidge(body, side, dx, ride || Flying, out var turn)) return false;
                // Keep finite wings over a real launch surface. Include the
                // ascent and the horizontal turn before committing a reserve.
                if (!ride && wing && !state.UnlimitedWings &&
                    state.WingTime < (body.Bottom.Y - turn.Y) / Math.Max(1f, state.JumpSpeed) +
                        Math.Abs(turn.End - turn.X) / Math.Max(1f, state.WingSpeed) + 8)
                    wing = false;
                if (!ride && !wing)
                {
                    // Admission and actual activation go through the same
                    // mount source, native fit and hand checks as TryEnvironment.
                    if (!supported || state.HandBusy ||
                        transportBackoff.HasValue && now - transportBackoff.Value < 60 ||
                        !SelectMount(body, state, goal - body.Bottom, false, ref frame, turn))
                    {
                        failedRidge = now;
                        return false;
                    }
                    frame.Sequence = transportSequence = ++sequence;
                }
                ridge = turn;
                ridge.Since = now;
                ClearProgram();
                ResetRideLanding();
            }
            ridge.Last = now;
            if (frame.Activation == CompanionMovementActivation.None)
            {
                // Use the measured pose at each turn. A shift in the world
                // or in the actual trajectory invalidates the next strip.
                // Time each leg separately. A successful retreat plus a
                // coasting ascent can consume the whole crossing allowance.
                if (!ridge.Climbing && (body.Center.X - ridge.X) * side <= 0f)
                {
                    ridge.Climbing = true;
                    ridge.Since = now;
                }
                if (ridge.Climbing && !ridge.Crossing && body.Bottom.Y <= ridge.Y)
                {
                    ridge.Crossing = true;
                    ridge.Since = now;
                }
                bool retreat = !ridge.Climbing;
                bool lift = !retreat && body.Bottom.Y > ridge.Y;
                if (retreat)
                {
                    if (!RetreatStride(body, side, ridge.X, ride, ref frame))
                    {
                        ridge = default;
                        failedRidge = now;
                        return false;
                    }
                }
                else if (lift && (!Headroom(body) ||
                    !ExitStrip(body, body.position - new Vector2(0, 16), body.position, false)) ||
                    !ExitStrip(body, body.position, body.position + new Vector2(
                        ridge.Crossing ? side * 12 : 0, 0), true))
                {
                    ridge = default;
                    failedRidge = now;
                    return false;
                }
                if (ridge.Crossing) frame.Move = side;
                if (ride)
                {
                    if (lift && body.velocity.Y < 0f && !ridge.Crossing &&
                        CompanionStepSelector.RestDrift(-body.velocity.Y, CompanionNativeContact.HoverAcceleration(body)) >= body.Bottom.Y - ridge.Y)
                        lift = false;
                    if (lift) frame.Vertical = -1;
                    if (lift && supported && !body.releaseUp) frame.Jump = state.ReleaseJump;
                }
                else if (!retreat)
                {
                    if (!Flying)
                    {
                        FlightBlocked = false;
                        FlightId = actionId + 1;
                    }
                    frame.Jump = (!supported || body.releaseJump) && (lift || state.WingHover || body.velocity.Y > 0);
                    if (frame.Jump && !lift && state.WingHover) frame.Vertical = 1;
                }
            }
            frame.ActionId = pendingAction = ++actionId;
            GuardBoundary(body, ref frame);
            return true;
        }

        // A release does not stop a broom. Before accelerating away from
        // the lip, check the whole runout including the slower airborne
        // brake after takeoff. Let the old impulse finish when another
        // input would carry the body beyond the validated launch column.
        private bool RetreatStride(Player body, int side, float launchX, bool ride, ref CompanionMobilityFrame frame)
        {
            float speed = Math.Max(0f, -side * body.velocity.X);
            float next = speed + body.runAcceleration;
            float brake = body.runSlowdown * .5f;
            if (brake <= 0) return false;
            float travel = next + CompanionStepSelector.RestDrift(next, brake);
            if (speed > 0 && travel > (body.Center.X - launchX) * side + 2f) return true;
            if (travel > 64 || !ExitStrip(body, body.position,
                body.position - new Vector2(side * travel, 0), true)) return false;
            // A ground launch needs continuous real support through the
            // braking strip, not just a distant point beyond a pit.
            if (!ride && !TakeoffFloor(body, body.position, body.position.X - side * travel)) return false;
            frame.Move = -side;
            return true;
        }

        // On a flat strip the last overlap with a supporting tile ends
        // when the trailing edge crosses its boundary. Sampling only tile
        // centers can put alternate feet on opposite sides of a pit.
        private static bool TakeoffFloor(Player body, Vector2 from, float endX)
        {
            int direction = Math.Sign(endX - from.X);
            if (direction == 0) return true;
            float offset = direction > 0 ? 0 : body.width;
            float edge = (from.X + offset) / 16f;
            float tile = direction > 0 ? (float)Math.Floor(edge) : (float)Math.Ceiling(edge);
            for (float x = (tile + direction) * 16f - offset; (endX - x) * direction > 0; x += direction * 16f)
                if (!CompanionNativeContact.Supported(body, new Vector2(x, from.Y))) return false;
            return CompanionNativeContact.Supported(body, new Vector2(endX, from.Y));
        }

        // Larger mounts expand from the same feet. Verify the wider
        // ascent, turn and any outward leg before requesting QuickMount.
        private bool RiderFitsTurn(Player body, CompanionMountChoice choice, Ridge turn)
        {
            if (choice.Width <= body.width && choice.Height <= body.height) return true;
            return RiderSpace(body.Bottom, new Vector2(turn.X, body.Bottom.Y), choice) &&
                RiderSpace(new Vector2(turn.X, body.Bottom.Y), new Vector2(turn.X, turn.Y), choice) &&
                RiderSpace(new Vector2(turn.X, turn.Y), new Vector2(turn.End, turn.Y), choice);
        }

        private bool RiderSpace(Vector2 a, Vector2 b, CompanionMountChoice choice)
        {
            var top = Vector2.Min(a, b) - new Vector2(choice.Width * .5f, choice.Height);
            int width = choice.Width + (int)Math.Ceiling(Math.Abs(a.X - b.X));
            int height = choice.Height + (int)Math.Ceiling(Math.Abs(a.Y - b.Y));
            int reads = (width / 16 + 2) * (height / 16 + 2);
            if (ExitCells + reads > ExitReadBudget) return false;
            ExitCells += reads;
            return CompanionMobilityGeometry.TransportSpace(top, width, height);
        }

        // Use the existing exit budget even for an unsuccessful search.
        // Open ground looks at just the next few columns, at foot level
        // while flying or above step height while walking.
        private bool FindRidge(Player body, int side, float dx, bool airborne, out Ridge turn)
        {
            turn = default;
            int face = (int)Math.Floor(((side > 0 ? body.Right.X : body.Left.X) + side * .01f) / 16);
            int row = (int)Math.Floor((body.Bottom.Y - (airborne ? .1f : 17f)) / 16);
            int distance = airborne ? 5 : 3;
            for (int i = 0; ; i++, face += side)
            {
                if (i >= distance || (face * 16 + 8 - body.Center.X) * side >= Math.Abs(dx)) return false;
                ExitCells++;
                byte tile = CompanionRouteGrid.Classify(face, row);
                if (tile == CompanionRouteGrid.Unknown) return false;
                if (tile == CompanionRouteGrid.Solid) break;
            }
            ushort type = Main.tile[face, row].type;
            if (type == TileID.ClosedDoor || type == TileID.TallGateClosed) return false;
            float end = (side > 0 ? face + 1 : face) * 16 + (side > 0 ? 16 : -body.width - 16);
            end = side > 0 ? Math.Min(end, body.position.X + dx) : Math.Max(end, body.position.X + dx);
            // Include all columns under the body at the far end. On a
            // staircase the first riser alone would aim into the next one.
            int crest = row;
            int last = side > 0 ? (int)Math.Ceiling((end + body.width) / 16f) - 1 : (int)Math.Floor(end / 16f);
            for (int x = face; (last - x) * side >= 0; x += side)
            {
                while (true)
                {
                    ExitCells++;
                    byte tile = CompanionRouteGrid.Classify(x, crest - 1);
                    if (tile == CompanionRouteGrid.Unknown) return false;
                    if (tile != CompanionRouteGrid.Solid) break;
                    crest--;
                    if (row - crest > ExitRows) return false;
                }
            }
            if (!airborne && body.Bottom.Y - crest * 16 < 80f) return false;

            // An overhang may project towards the rider. Try successively
            // farther columns on the approach side, never through that lip.
            float y = crest * 16 - body.height - 8;
            for (int n = 0; n <= ExitColumns && ExitCells < ExitReadBudget; n++)
            {
                var from = body.position - new Vector2(n * side * 16, 0);
                if (n > 0 && !ExitStrip(body, from + new Vector2(side * 16, 0), from, true)) break;
                var top = new Vector2(from.X, y);
                if (!ExitStrip(body, top, from, false)) continue;
                if (!ExitStrip(body, top, new Vector2(end, y), true)) break;
                turn = new Ridge { Side = side, X = from.X + body.width * .5f, Y = y + body.height,
                    End = end + body.width * .5f };
                return true;
            }
            failedRidge = Main.GameUpdateCount;
            return false;
        }
    }
}
