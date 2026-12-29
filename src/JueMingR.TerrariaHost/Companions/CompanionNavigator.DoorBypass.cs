using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // Keep this local turn across frames even when the door leaves the
        // rider's row. All corners are top-left body positions, not feet.
        private struct DoorBypass
        {
            internal Vector2 Goal, Corner, End;
            internal float Hinge, Remaining;
            internal int Side, Mount, Leg;
            internal uint Last, Since;
            internal bool ViaDoor;
        }
        private DoorBypass doorBypass;
        private Point? blockedDoor;
        private int nextDoorProbe;
        private uint doorProbedAt;

        private bool CanTurnAtDoor(Player body, CompanionMobilityState native)
        {
            var state = native.Observed;
            return walkDoors && body.mount.Active && body.mount.Type != MountID.DarkMageBook &&
                state.MountHover && state.UnlimitedMountHover && !native.AwaitingEquipmentObservation &&
                !state.DashActive && !state.GrappleAttached && !state.GrappleInFlight && !state.Pulley &&
                !committed && !missingContact.HasValue;
        }

        private void TryDoorBypass(Player body, CompanionMobilityState native, CompanionDoor door, int side,
            ref CompanionMobilityFrame frame)
        {
            uint now = Main.GameUpdateCount;
            if (doorBypass.Side != 0 || !CanTurnAtDoor(body, native) || (lastGoal.X - door.Target.X) * side <= 0 ||
                blockedDoor == door.Hinge && now - doorProbedAt < RouteCooldown) return;
            if (blockedDoor != door.Hinge) nextDoorProbe = 0;
            blockedDoor = door.Hinge;
            doorProbedAt = now;
            if (!FindDoorBypass(body, door.Aperture, side, out var corner, out var end, out bool viaDoor)) return;
            ClearProgram();
            DiscardRoute();
            ridge = default;
            liftDeck = null;
            ResetRideLanding();
            doorBypass = new DoorBypass { Goal = lastGoal, Hinge = door.Target.X, Mount = body.mount.Type,
                Side = side, Corner = corner, End = end, ViaDoor = viaDoor, Last = now, Since = now };
            // The first impulse must still be able to check its stopping
            // space. A search that used the last cell can start next tick.
            if (ExitCells < ExitReadBudget) ContinueDoorBypass(body, native, lastGoal, ref frame);
        }

        // A closed leaf has a lintel and a sill. Try both sides of that
        // vertical span, backing out from under eaves when necessary.
        // Use the same dry, known strips and per-update budget as flight.
        private bool FindDoorBypass(Player body, Rectangle aperture, int side, out Vector2 corner, out Vector2 end,
            out bool viaDoor)
        {
            corner = default;
            end = default;
            var step = new Vector2(16 * side, 0);
            viaDoor = false;
            // Interleave above and below. A tall face must not consume
            // the entire budget before even trying the nearby lower gap.
            // Resume an interrupted column after cooldown. Carry only the
            // search order, never clearance from an earlier tick.
            int first = nextDoorProbe;
            nextDoorProbe = 0;
            float pad = ((float)Math.Ceiling(body.height / 16f) * 16 - body.height) * .5f;
            // Try the actual pose first. Then align the rider's centre to
            // tile boundaries. Offsetting a tile-centred 20px body by 16
            // each time would always occupy three columns in a 2-tile shaft.
            float origin = body.Center.X / 16f;
            float alignedX = (float)(side > 0 ? Math.Ceiling(origin) : Math.Floor(origin)) * 16 - body.width * .5f;
            var previous = body.position;
            for (int column = first; column <= ExitColumns; column++)
            {
                var start = column == 0 ? body.position : new Vector2(alignedX - column * step.X, body.position.Y);
                if (start.X < Main.leftWorld + 640f || start.X + body.width > Main.rightWorld - 640f) break;
                if (column > 0 && !ExitStrip(body, previous, start, true)) break;
                previous = start;
                int blocked = 0;
                for (int i = 0; i < 2 * ExitRows && blocked != 3 && ExitCells < ExitReadBudget; i++)
                {
                    int bit = 1 << (i % 2);
                    if ((blocked & bit) != 0) continue;
                    bool up = bit == 1;
                    int offset = (1 + i / 2) * 16;
                    float y = up ? aperture.Top - offset - body.height - pad : aperture.Bottom + offset + pad;
                    var to = new Vector2(start.X, y);
                    var from = i < 2 ? start : to + new Vector2(0, up ? 16 : -16);
                    if (y < Main.topWorld + 640f || y + body.height > Main.bottomWorld - 640f ||
                        !ExitStrip(body, Vector2.Min(from, to), Vector2.Max(from, to), true))
                    {
                        blocked |= bit;
                        continue;
                    }
                    var face = new Vector2(aperture.Center.X - body.width * .5f, y);
                    if (!ExitStrip(body, face, face, true))
                    {
                        if (!AlternateDoor(body, aperture, side, to, out end.X)) continue;
                        viaDoor = true;
                        corner = to;
                        return true;
                    }
                    var far = new Vector2((side > 0 ? aperture.Right + 16 : aperture.Left - 16) - body.width * .5f, y);
                    if (!ExitStrip(body, to, far, true)) continue;
                    // Under a floor, crossing the door's X alone would
                    // leave the rider pinned beneath the same obstacle.
                    float doorY = aperture.Bottom - body.height - pad;
                    float returnY = MathHelper.Clamp(lastGoal.Y - body.height, Math.Min(y, doorY), Math.Max(y, doorY));
                    for (int n = 0; n < ExitColumns; n++, far += step)
                    {
                        if (far.X < Main.leftWorld + 640f || far.X + body.width > Main.rightWorld - 640f) break;
                        if (n != 0 && !ExitStrip(body, far - step, far, true)) break;
                        var back = new Vector2(far.X, returnY);
                        if (!ExitStrip(body, Vector2.Min(back, far), Vector2.Max(back, far), true)) continue;
                        corner = to;
                        end = back;
                        return true;
                    }
                }
                if (ExitCells >= ExitReadBudget)
                {
                    nextDoorProbe = column == first ? column + 1 : column;
                    if (nextDoorProbe > ExitColumns) nextDoorProbe = 0;
                    break;
                }
            }
            return false;
        }

        // A stacked door may be the only opening in this wall. Reach its
        // near side only. CrossDoor owns the final fit, support, opening
        // request, network wait and crossing using the actual rider pose.
        private bool AlternateDoor(Player body, Rectangle aperture, int side, Vector2 from, out float end)
        {
            end = side > 0 ? aperture.Left - body.width - 4 : aperture.Right + 4;
            if (ExitCells >= ExitReadBudget) return false;
            ExitCells++;
            var cell = new Point(aperture.Left / 16, (int)(from.Y / 16));
            if (!CompanionDoor.TryRead(cell, out var door) || door.Hinge != cell ||
                door.Family != CompanionDoorFamily.Door && door.Family != CompanionDoorFamily.Gate ||
                from.Y + body.height > door.Aperture.Bottom ||
                !door.Open && !door.SwingClear(side) && !door.SwingClear(-side)) return false;
            var near = new Vector2(end, from.Y);
            var exit = new Vector2(side > 0 ? aperture.Right : aperture.Left - body.width, from.Y);
            var far = exit + new Vector2(side * body.width, 0);
            return !CompanionZoneMotion.Swept(body, near, far) && ExitStrip(body, from, near, true) &&
                ExitStrip(body, exit, far, true);
        }

        // Coasting into a closed leaf forfeits the takeoff column. Apply
        // opposite input only while it still reduces forward momentum.
        private static bool BrakeBlockedDoor(Player body, int side, ref CompanionMobilityFrame frame)
        {
            if (body.velocity.X * side <= body.runSlowdown + body.runAcceleration) return false;
            frame.Move = -side;
            return true;
        }

        private bool ContinueDoorBypass(Player body, CompanionMobilityState native, Vector2 goal,
            ref CompanionMobilityFrame frame)
        {
            uint now = Main.GameUpdateCount;
            ref var turn = ref doorBypass;
            if (!CanTurnAtDoor(body, native) || body.mount.Type != turn.Mount ||
                (goal.X - turn.Hinge) * turn.Side <= 0 || Vector2.DistanceSquared(goal, turn.Goal) > RouteGoalShift * RouteGoalShift ||
                now - turn.Last > 1 || now - turn.Since >= RouteAbandonFrames)
            {
                turn = default;
                return false;
            }
            turn.Last = now;
            // Settle the previous impulse before turning a corner. Native
            // friction, not the forecast, determines the next leg's origin.
            // Keep horizontal input released through the far shaft. If
            // ordinary follow resumes at the lip, it can fly over a narrow
            // opening before the rider's head clears the other side.
            while (turn.Leg < (turn.ViaDoor ? 3 : 4))
            {
                bool vertical = turn.Leg == 1 || turn.Leg == 3;
                var deltaToCorner = (turn.Leg < 2 ? turn.Corner : turn.End) - body.position;
                float delta = vertical ? deltaToCorner.Y : deltaToCorner.X;
                float speed = vertical ? body.velocity.Y : body.velocity.X;
                if (Math.Abs(delta) <= 2f && body.velocity.LengthSquared() < .01f)
                {
                    turn.Leg++;
                    turn.Since = now;
                    turn.Remaining = 0;
                    continue;
                }
                // A long crossing can outlast the stall timeout. Only real
                // travel toward this corner renews its local allowance.
                if (turn.Remaining == 0 || Math.Abs(delta) <= turn.Remaining - RouteProgressEpsilon)
                {
                    turn.Remaining = Math.Abs(delta);
                    turn.Since = now;
                }
                float brake = vertical ? CompanionNativeContact.HoverAcceleration(body) : body.runSlowdown * .5f;
                int sign = Math.Sign(delta);
                float next = vertical ? CompanionNativeContact.HoverPressSpeed(body, Math.Max(0, speed * sign)) :
                    Math.Max(0, speed * sign) + body.runAcceleration;
                float travel = next + CompanionStepSelector.RestDrift(next, brake);
                bool braking = turn.Leg == 0 && BrakeBlockedDoor(body, turn.Side, ref frame);
                if (!braking && Math.Abs(delta) > 2f && speed * sign >= -.01f && travel <= Math.Abs(delta) + 2f)
                {
                    var stop = body.position + (vertical ? new Vector2(0, sign * travel) : new Vector2(sign * travel, 0));
                    if (!ExitStrip(body, Vector2.Min(body.position, stop), Vector2.Max(body.position, stop), true))
                    {
                        if (ExitCells < ExitReadBudget) turn = default;
                        return true;
                    }
                    if (vertical)
                    {
                        frame.Vertical = sign;
                        frame.Jump = sign < 0 && supported && !body.releaseUp && native.Observed.ReleaseJump;
                    }
                    else frame.Move = sign;
                }
                frame.ActionId = pendingAction = ++actionId;
                GuardBoundary(body, ref frame);
                return true;
            }
            if (turn.ViaDoor)
            {
                // Same-floor passage is local to the alternative door.
                // Do not replace the real task or its arrival conditions.
                goal.Y = turn.Corner.Y + body.height;
                if (CrossDoor(body, native, goal, turn.Side, true, ref frame)) return true;
            }
            turn = default;
            return false;
        }
    }
}
