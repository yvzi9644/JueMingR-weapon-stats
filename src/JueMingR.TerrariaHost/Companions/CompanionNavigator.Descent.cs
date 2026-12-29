using System;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // The target can move into range or the terrain can change after
        // selection. DirectApproach to the owner doesn't cover the far
        // side of the lip. Countersteer only while neutral would overrun
        // that known approach and leave the floor.
        private static void BrakeArrival(Player body, CompanionMobilitySnapshot state, float dx,
            ref CompanionMobilityFrame frame)
        {
            if (state.Wet || state.DashActive || body.mount.Active || Math.Abs(body.velocity.X) <= state.RunSlowdown)
                return;
            float drift = CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown);
            if ((drift - dx) * drift > 0f && !DirectApproach(body, drift))
                frame.Move = -Math.Sign(body.velocity.X);
        }

        private static bool SolidLanding(Player body, Microsoft.Xna.Framework.Vector2 position)
        {
            int row = (int)((position.Y + (body.gravDir > 0 ? body.height + 1 : -1)) / 16f);
            return CompanionRouteGrid.Classify((int)((position.X + body.width * .5f) / 16f), row)
                == CompanionRouteGrid.Solid;
        }

        // The first frame was selected from this exact body. A later launch
        // may have lost life, gear, support, or a clear shaft since selection.
        // Revalidate the chosen controls at the exit and before spending
        // the remaining braking room. Re-ranking every stride loses a good
        // coast near a zone and can replace a winged walk-off with a jump.
        private bool RecheckDeparture(Player body, CompanionMobilitySnapshot state)
        {
            if (!supported || programFrame == 0 || program.Predicted == null || programFrame >= program.Length)
                return false;
            var pose = MotionStart(body);
            var parameters = CompanionMotionBody.ForNavigator(body, state);
            // A side wall can remove the turn into a narrow shelf while
            // the next stride still has support. Recheck this walk through
            // its first landing before spending the last braking room.
            float predicted = program.Predicted[program.Length].Y;
            bool approachingLedge = program.Kind == CompanionStepSelector.Kind.Walk && program.Landed &&
                (predicted - body.position.Y) * body.gravDir > 16f &&
                !CompanionNativeContact.Supported(body, new Microsoft.Xna.Framework.Vector2(
                    body.position.X + CompanionStepSelector.RestDrift(body.velocity.X, parameters.RunSlow) +
                    Math.Sign(body.velocity.X) * 16f, body.position.Y));
            bool left = false;
            for (int tick = 0; tick < CompanionStepSelector.MaxHorizon; tick++)
            {
                int index = programFrame + tick;
                var input = index < program.Length ? CompanionStepSelector.InputAt(program, index) : default;
                if (input.Down && (pose.Position.Y - program.Predicted[0].Y) * body.gravDir > 16f)
                    input = new CompanionMotionInput(input.Left, input.Right, false, false, false);
                var from = pose.Position;
                if (!CompanionMotionForecast.Step(parameters, input, ref pose, out _, out bool ground) ||
                    CompanionZoneMotion.Enters(body, from, pose.Position) ||
                    CompanionFallSafety.DangerousLiquid(body, pose.Position)) return true;
                if (!ground)
                {
                    left = true;
                    if (approachingLedge && (pose.Position.Y - predicted) * body.gravDir > 1) return true;
                }
                else if (left || !approachingLedge)
                    return left && CompanionFallSafety.LandingLoss(body, pose.Position, pose.FallStart) >= body.statLife;
            }
            return !CompanionFallSafety.CanContinueFlight(body, state) &&
                !CompanionFallSafety.CanFinishDescent(body, parameters, pose);
        }

        private static CompanionMotionState MotionStart(Player body) => new CompanionMotionState
        {
            Position = body.position, Velocity = body.velocity, Jump = body.jump,
            ReleaseJump = body.releaseJump, StairFall = body.stairFall, FallStart = body.fallStart
        };

        // Down+Jump can skip platforms. Reserve a straight, known shaft
        // ending on solid ground and leave all steering drops to the selector.
        private bool RamLanding(Player body)
        {
            float end = program.Predicted[program.Length].Y;
            if (end - body.position.Y > CompanionRouteGrid.MaxHeight * 16) return false;
            var landing = new Microsoft.Xna.Framework.Vector2(body.position.X, end);
            if (CompanionZoneMotion.Swept(body, body.position, landing) ||
                !CompanionMobilityGeometry.ClearBody(body.position, body.width, body.height + (int)(end - body.position.Y)))
                return false;
            int row = (int)(end + body.height + 1) / 16;
            for (int x = (int)body.Left.X / 16; x <= (int)(body.Right.X - .01f) / 16; x++)
                if (CompanionRouteGrid.Classify(x, row) != CompanionRouteGrid.Solid) return false;
            return true;
        }

        // ThreatField ranks enemy contacts only. A rejected jump must not
        // silently turn into a horizontal acceleration over a lethal edge.
        private static void GuardEscape(Player body, CompanionMobilitySnapshot state, bool jumpClear,
            ref CompanionMobilityFrame frame)
        {
            if (jumpClear && body.releaseJump && EscapeLanding(body, state, frame.Move, true))
            {
                frame.Jump = true;
                return;
            }
            if (frame.Move == 0 || EscapeLanding(body, state, frame.Move, false)) return;
            frame.Move = 0;
            // If already moving into the gap, brake against that velocity.
            // Never start a fresh move in the opposite direction from rest.
            if (Math.Abs(body.velocity.X) > body.runSlowdown)
                frame.Move = -Math.Sign(body.velocity.X);
        }

        private static bool EscapeLanding(Player body, CompanionMobilitySnapshot state, int direction, bool jump)
        {
            var parameters = CompanionMotionBody.ForNavigator(body, state);
            var pose = MotionStart(body);
            bool left = false;
            // A persistent threat can keep steering the entire jump. For a
            // stride, reserve its braking room before the next decision.
            for (int tick = 0; tick < CompanionStepSelector.MaxHorizon; tick++)
            {
                var input = new CompanionMotionInput((jump || tick == 0) && direction < 0, (jump || tick == 0) && direction > 0,
                    jump && (tick == 0 || pose.Jump > 0), false, false);
                var from = pose.Position;
                if (!CompanionMotionForecast.Step(parameters, input, ref pose, out _, out bool grounded) ||
                    CompanionZoneMotion.Enters(body, from, pose.Position) ||
                    CompanionFallSafety.DangerousLiquid(body, pose.Position)) return false;
                if (!grounded) left = true;
                else if (left) return CompanionFallSafety.LandingLoss(body, pose.Position, pose.FallStart) < body.statLife;
                else if (Math.Abs(pose.Velocity.X) <= parameters.RunSlow) return true;
            }
            return false;
        }
    }
}
