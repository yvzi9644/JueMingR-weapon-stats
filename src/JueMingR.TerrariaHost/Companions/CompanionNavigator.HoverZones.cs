using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
#if DEBUG
        internal int HoverZoneSweeps { get; private set; }
#endif

        // Player.HorizontalMovement halves neutral drag in air. Mount.Hover
        // instead brakes Y by its own acceleration, including Fishron's
        // reduced dry acceleration. Reserve one more key and the full coast.
        // With no key reserve the remaining coast only, even if another
        // controller already released the key on this update.
        private static float HoverReach(float speed, int key, float impulse, float drag)
        {
            if (key == 0) return CompanionStepSelector.RestDrift(speed, drag);
            float next = speed + key * impulse;
            return next + CompanionStepSelector.RestDrift(next, drag);
        }

        private bool HoverBlocked(Player body, float x, float y)
        {
#if DEBUG
            HoverZoneSweeps++;
#endif
            // Use the same local limits as the descent scan. Each sweep
            // queries the published run map, never a second terrain scan.
            return Math.Abs(x) > 48 * 16 || Math.Abs(y) > 32 * 16 ||
                CompanionZoneMotion.Swept(body, body.position, body.position + new Vector2(x, y));
        }

        // Jump can reset the launch speed or spend one real Flight tick.
        // Releasing it brakes a rise by gravity; Down is not a brake on
        // this branch. A falling body needs actual power to arrest a fall.
        private static float FlightReach(Player body, CompanionMobilitySnapshot state, bool jump)
        {
            float speed = body.velocity.Y;
            float impulse = CompanionNativeContact.FlightImpulse(body);
            if (jump && (speed == 0 || body.jump > 0))
                speed = Math.Min(speed, -Math.Max(state.JumpSpeed, body.mount.JumpSpeed(body.velocity.X)));
            else if (jump && state.MountFlightTime > 0)
                speed -= speed > 0 ? 5f * impulse : impulse;
            else if (speed != 0) speed += body.gravity;
            float coast = speed < 0 ? CompanionStepSelector.RestDrift(speed, body.gravity) :
                state.MountFlightTime > 0 ? CompanionStepSelector.RestDrift(speed, 5f * impulse) : 0;
            return CompanionNativeContact.FlightTravel(body, speed + coast);
        }

        private void GuardMountedFlightZone(Player body, CompanionMobilitySnapshot state, ref CompanionMobilityFrame frame)
        {
            var v = body.velocity;
            float drag = body.runSlowdown * .5f;
            float lift = CompanionNativeContact.HoverAcceleration(body);
            int upDown = frame.Jump ? -1 : frame.Drop ? 1 : frame.Vertical;
            float turn = body.runSlowdown + body.runAcceleration;
            // At low speeds the extra horizontal slowdown on a turn
            // can change which side of the body needs clearance.
            float vx = v.X;
            if (vx * frame.Move < -body.runSlowdown) vx += frame.Move * body.runSlowdown;
            float x = HoverReach(vx, frame.Move, body.runAcceleration, drag);
            // On a supported launch Player.Update can set Y before
            // Mount.Hover runs. A held Up with a fresh Jump can deliver
            // the mount's full jump instead of the small Up release edge.
            float vy = v.Y;
            if (upDown < 0 && vy == 0 && body.releaseUp && frame.Vertical < 0)
                vy = -(body.mount.Acceleration + body.gravity + .001f);
            if (frame.Jump && (vy == 0 || body.jump > 0)) vy = Math.Min(vy, -state.JumpSpeed);
            float y = !state.MountHover ? FlightReach(body, state, frame.Jump) :
                upDown == 0 ? CompanionStepSelector.RestDrift(vy, lift) :
                HoverReach(vy, upDown, CompanionNativeContact.HoverPressSpeed(body, vy * upDown) - vy * upDown, lift);
            if (!HoverBlocked(body, x, y)) return;

            // A braking key may only reduce momentum, never set off in the
            // opposite direction. Horizontal reversal adds the full ground
            // slowdown; vertical reversal applies the hover impulse twice.
            // Near rest just release. Do not invent input for a deferred
            // operation, a blocked network boundary or a disabled actor.
            bool canBrake = frame.Activation == CompanionMovementActivation.None && !body.CCed &&
                state.Ready && !state.Controlled && !body.dead && body.active && !awaitingCell.HasValue;
            int brakeX = Math.Abs(v.X) > turn ? -Math.Sign(v.X) : 0;
            int brakeY = state.MountHover && Math.Abs(v.Y) > 2f * lift ? -Math.Sign(v.Y) : 0;

            // A diagonal can touch a marked corner while either straight
            // approach is legal. Keep one original axis only if that whole
            // strip is clear even with the other axis coasting toward it.
            float coastX = CompanionStepSelector.RestDrift(v.X, drag);
            float coastY = state.MountHover ? CompanionStepSelector.RestDrift(v.Y, lift) : FlightReach(body, state, false);
            bool keepX = frame.Move != 0 && !HoverBlocked(body, x, coastY);
            bool keepY = !keepX && upDown != 0 && !HoverBlocked(body, coastX, y);
            int move = keepX ? frame.Move : brakeX;
            int vertical = keepY ? frame.Vertical : brakeY;
            bool jump = keepY ? frame.Jump : !state.MountHover && !supported && body.jump == 0 &&
                state.MountFlightTime > 0 && v.Y > 5f * CompanionNativeContact.FlightImpulse(body);
            bool drop = keepY && frame.Drop;
            if (!TemporaryControl && frame.ActionId != 0 && frame.ActionId == pendingAction)
                probe.refusedRide = Main.GameUpdateCount;
            StopZoneInput(ref frame);
            if (!canBrake) return;
            frame.Move = move;
            frame.Vertical = vertical;
            frame.Jump = jump;
            frame.Drop = drop;
            if (move == 0 && vertical == 0 && !jump && !drop) return;
            // The rejected step earns no credit. Attribute only the new,
            // independently guarded input to this actor's actual motion.
            frame.ActionId = pendingAction = ++actionId;
            GuardBoundary(body, ref frame);
        }
    }
}
