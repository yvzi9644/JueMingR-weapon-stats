using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // Zone cells constrain requests only. Never add collision or support to
    // the native world. A body exactly touching a cell edge is still outside.
    internal static class CompanionZoneMotion
    {
        internal static bool Enabled => (CompanionZones.Current.Kinds & ZoneKind.Move) != 0;

        internal static bool Occupied(Player body, Vector2 topLeft) =>
            Enabled && Swept(body, topLeft, topLeft);

        internal static bool AtFeet(Player body, Vector2 feet) =>
            Occupied(body, feet - new Vector2(body.width * .5f, body.gravDir > 0 ? body.height : 0));

        // For a single physics step include the corners of the sweep too:
        // native step-up/step-down can move one axis before the other.
        internal static bool Swept(Player body, Vector2 from, Vector2 to) =>
            CompanionZones.Current.Intersects(
                (int)Math.Floor(Math.Min(from.X, to.X) / 16f),
                (int)Math.Floor(Math.Min(from.Y, to.Y) / 16f),
                (int)Math.Ceiling((Math.Max(from.X, to.X) + body.width) / 16f) - 1,
                (int)Math.Ceiling((Math.Max(from.Y, to.Y) + body.height) / 16f) - 1, ZoneKind.Move);

        // Once the forecast leaves the restricted area even one frame,
        // subsequent steps may not re-enter on the same command.
        internal static bool Enters(Player body, Vector2 from, Vector2 to) =>
            Enabled && Swept(body, from, to) && !Occupied(body, from);

        // Prefer the nearer horizontal exit. Search only a local strip, then
        // continue in bounded stages for a very large painted area. The actual
        // walk/jump and fall checks still belong to the ordinary selector.
        internal static Vector2 Exit(Player body, Vector2 feet, int preferred, int avoid)
        {
            for (int i = 1; i <= 48; i++)
                for (int side = preferred; ; side = -preferred)
                {
                    var target = feet + new Vector2(side * i * 16f, 0);
                    if (side != avoid && !AtFeet(body, target) &&
                        CompanionMobilityGeometry.ClearBody(body.position + target - feet, body.width, body.height))
                        return target;
                    if (side != preferred) break;
                }
            return feet + new Vector2((avoid == 0 ? preferred : -avoid) * 48 * 16, 0);
        }
    }

    internal sealed partial class CompanionNavigator
    {
        private long zoneRevision;
        private bool leavingZone;
        private Vector2 zoneExit;
        private float exitStart;
        private uint exitSince;

        // Native momentum (or a newly painted zone) can leave just the
        // rider's head inside a roof mark. A vertical exit no more than
        // one tile below overlaps the old footprint, so every newly
        // occupied cell belongs to the checked, clear final footprint.
        private bool TryHoverZoneDescent(Player body, CompanionMobilitySnapshot state, ref CompanionMobilityFrame frame)
        {
            if (!body.mount.Active || !state.UnlimitedMountHover || body.gravDir != 1f || state.Wet ||
                Math.Abs(body.velocity.X) > .01f || !CompanionNativeContact.TryMove(body, body.position,
                    new Vector2(0, 16), CompanionNativeContact.PlatformContact.Native(body, false, false), false, out var descent) ||
                descent.Position.Y <= body.position.Y ||
                !CompanionMobilityGeometry.TransportSpace(descent.Position, body.width, body.height)) return false;
            // Only descend far enough to clear the last marked row.
            float clearance = ((float)Math.Floor(body.position.Y / 16f) + 1f) * 16f - body.position.Y;
            frame.Vertical = CompanionMotionProbe.HoverDown(body, clearance + 1f) ? 1 : 0;
            frame.ActionId = pendingAction = ++actionId;
            TemporaryControl = true;
            GuardBoundary(body, ref frame);
            return true;
        }

        // A brush revision does not revoke a projectile. Recheck the real
        // approach, pull and accepted descent before giving a live hook to
        // rescue. Ascent surveys re-read their own required cells on each
        // turn. The final input is still screened after arbitration.
        private bool NeedsZoneReplan(Player body, CompanionMobilityState native)
        {
            if (!CompanionZones.Current.Ready) return true;
            var from = body.position;
            var state = native.Observed;
            if (state.GrappleAttached || state.GrappleInFlight || probe.climbShot != 0 ||
                probe.overhead.Active && probe.overhead.Release == 0)
            {
                if (!CompanionZoneMotion.Enabled) return false;
                var target = native.Target;
                if (probe.overhead.Active)
                {
                    target = probe.overhead.Anchor;
                    if (probe.overheadShot == 0)
                    {
                        var launch = new Vector2(probe.overhead.LaunchX - body.width * .5f, from.Y);
                        if (CompanionZoneMotion.Swept(body, from, launch)) return true;
                        from = launch;
                    }
                }
                return CompanionZoneMotion.Swept(body, from, target - body.Size * .5f);
            }
            if (probe.HasRelease &&
                (releaseSequence != 0 || probe.overhead.Active))
            {
                for (int i = probe.releaseFrame; i < probe.releaseLength; i++)
                {
                    var next = probe.ReleasePoint(i);
                    if (CompanionZoneMotion.Swept(body, from, next)) return true;
                    from = next;
                }
                return false;
            }
            if (ascent.Active || recovering) return false;
            if (program.Predicted != null && programFrame < program.Length)
            {
                for (int i = programFrame + 1; i <= program.Length; i++)
                {
                    var next = program.Predicted[i];
                    if (CompanionZoneMotion.Swept(body, from, next)) return true;
                    from = next;
                }
                if (committed) return false;
            }
            // Unexecuted worker paths were priced with the old zone map.
            // They can be replanned without disturbing a physical handoff.
            return route != null || routeJobId >= 0 || routeMissing.HasValue ||
                hasGoal && CompanionZoneMotion.AtFeet(body, lastGoal);
        }

        private void ObserveZones(Player body, CompanionMobilityState native, Vector2 feet, Vector2 goal, uint now)
        {
            var zones = CompanionZones.Current;
            bool inside = zones.Ready && CompanionZoneMotion.Occupied(body, body.position);
            if (zoneRevision != zones.Revision || leavingZone != inside)
            {
                zoneRevision = zones.Revision;
                if (!inside && !leavingZone && !NeedsZoneReplan(body, native)) return;
                // Invalidate a committed program too. Native momentum, gravity
                // and already submitted network actions remain untouched.
                ClearProgram();
                ResetIntent();
                ResetRescue();
                leavingZone = inside;
                if (!inside) return;
                zoneExit = feet;
            }
            if (!inside) return;
            bool stalled = now - exitSince >= 45 && Math.Abs(exitStart - feet.X) < 4f;
            if (stalled || Math.Abs(zoneExit.X - feet.X) < 8f || Math.Abs(zoneExit.Y - feet.Y) > 24f)
            {
                int avoid = stalled ? Math.Sign(zoneExit.X - feet.X) : 0;
                zoneExit = CompanionZoneMotion.Exit(body, feet, goal.X < feet.X ? -1 : 1, avoid);
                exitSince = now;
                exitStart = feet.X;
            }
            else if (now - exitSince >= 45)
            {
                exitStart = feet.X;
                exitSince = now;
            }
        }

        // Recheck the actual keys after tactical/flight/hand arbitration.
        // A preview is only a proposal: the real pose and speed can differ.
        // Refusing an input must never edit velocity, position or a hook.
        internal void GuardZoneInput(Player body, CompanionMobilitySnapshot state, ref CompanionMobilityFrame frame)
        {
#if DEBUG
            HoverZoneSweeps = 0;
#endif
            if (!CompanionZoneMotion.Enabled) return;
            if (!CompanionZones.Current.Ready || zoneRevision != CompanionZones.Current.Revision)
            {
                StopZoneInput(ref frame);
                return;
            }
            // Finite flight also coasts at the airborne horizontal rate.
            // The vertical law depends separately on Hover vs Flight.
            bool mountedFlight = (state.UnlimitedMountHover || state.MountFly) &&
                body.mount.Active && body.mount.Type == state.MountType &&
                body.gravDir == 1f && !state.Wet && !state.Shimmer && !state.DashActive && !state.Pulley &&
                !state.GrappleAttached && !state.GrappleInFlight && frame.Dash == 0;
            if (frame.Move == 0 && !frame.Jump && !frame.Drop && frame.Vertical == 0 && frame.Dash == 0 &&
                (!mountedFlight || body.velocity.LengthSquared() < .0001f)) return;
            if (CompanionZoneMotion.Occupied(body, body.position))
            {
                if (!leavingZone || frame.Move * (zoneExit.X - body.Center.X) < 0) StopZoneInput(ref frame);
                return;
            }
            if (mountedFlight)
            {
                GuardMountedFlightZone(body, state, ref frame);
                return;
            }
            var velocity = body.velocity;
            float brake = Math.Max(.05f, probe.Flying ? state.WingSlowdown : body.runSlowdown);
            float accel = Math.Max(.05f, probe.Flying ? state.WingAcceleration : body.runAcceleration);
            int move = frame.Dash != 0 ? frame.Dash : frame.Move;
            float vx = velocity.X + move * accel;
            float dx = vx + CompanionStepSelector.RestDrift(vx, brake);
            if (frame.Dash != 0) dx = move * Math.Max(64f, Math.Abs(dx));
            float dy = velocity.Y;
            if (frame.Jump || frame.Vertical < 0)
            {
                // Include the ascent after letting go. Ordinary jumps already
                // have a full native preview, wing controls and emergencies don't.
                // The first supported wing take-off is still a vanilla
                // ground jump. The airborne lift impulse underestimates its
                // swept head clearance under a marked overhang.
                float rise = Math.Max(-dy * body.gravDir, probe.Flying && !supported ? 2f : state.JumpSpeed);
                dy = -body.gravDir * (rise + rise * rise / (2f * Math.Max(.05f, body.gravity)));
            }
            else if (frame.Drop || frame.Vertical > 0) dy += 16f * body.gravDir;
            var position = body.position;
            if (CompanionZoneMotion.Swept(body, position, position + new Vector2(dx, velocity.Y)) ||
                CompanionZoneMotion.Swept(body, position, position + new Vector2(vx, dy)))
            {
                // The flat braking projection can cross a low mark below
                // a perfectly clear jump. Only accept the already checked
                // airborne arc when the actual body and this exact input
                // still reproduce the next native step of that arc.
                if (!MatchesZoneJump(body, state, frame))
                {
                    // This is evidence of a blocked approach only. The
                    // rejected key earns no delivery or movement credit.
                    if (body.mount.Active && state.MountHover && !TemporaryControl && frame.ActionId == pendingAction)
                        probe.refusedRide = Main.GameUpdateCount;
                    StopZoneInput(ref frame);
                }
            }
        }

        private bool MatchesZoneJump(Player body, CompanionMobilitySnapshot state, CompanionMobilityFrame frame)
        {
            if (!program.Landed || program.Predicted == null || programFrame >= program.Length ||
                frame.ActionId == 0 || frame.ActionId != pendingAction || frame.Dash != 0 || frame.Vertical != 0 ||
                frame.Activation != CompanionMovementActivation.None ||
                program.Kind != CompanionStepSelector.Kind.JumpFull && program.Kind != CompanionStepSelector.Kind.JumpShort &&
                program.Kind != CompanionStepSelector.Kind.JumpSettled ||
                Vector2.DistanceSquared(body.position, program.Predicted[programFrame]) > .01f) return false;
            var pose = new CompanionMotionState { Position = body.position, Velocity = body.velocity,
                Jump = body.jump, ReleaseJump = body.releaseJump, StairFall = body.stairFall };
            var input = new CompanionMotionInput(frame.Move < 0, frame.Move > 0, frame.Jump, frame.Drop, false);
            return CompanionMotionForecast.Step(CompanionMotionBody.ForNavigator(body, state), input, ref pose, out _, out _) &&
                Vector2.DistanceSquared(pose.Position, program.Predicted[programFrame + 1]) <= .01f &&
                !CompanionZoneMotion.Swept(body, body.position, pose.Position);
        }

        private void StopZoneInput(ref CompanionMobilityFrame frame)
        {
            ClearProgram();
            // Drop any live wing command, but a rejected ground key does
            // not reopen the ceiling that the real body already struck.
            if (!probe.FlightBlocked) probe.StopFlight();
            probe.passage = 0;
            frame = Idle();
            frame.Status = "停留";
            frame.TemporaryGoal = TemporaryControl;
        }
    }
}
