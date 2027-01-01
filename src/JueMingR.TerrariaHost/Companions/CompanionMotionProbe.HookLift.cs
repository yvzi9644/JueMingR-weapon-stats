using System;
using JueMingR.Features.Companions;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;
using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        // The estimate only selects a launch column. Real jump edges, wing
        // consumption and the remaining coast decide when a shot is possible.
        private static float LaunchHeight(Player body, CompanionMobilityState native)
        {
            var state = native.Observed;
            if (CanFly(body, native) && state.WingTime > 0)
                return WingLiftRows(state, state.WingTime, true) * 16f;
            float jump = CompanionRouteGrid.JumpRise(state);
            float lift = jump;
            for (int bits = state.ExtraJumps; bits != 0; bits &= bits - 1) lift += jump;
            return Math.Min(lift, ExitRows * 16f);
        }

        // A work planner can ask this cheap capability question before it
        // proposes a perch. It neither observes terrain nor reserves a hook.
        internal static bool CanReachLaunch(Player body, CompanionMobilityState native, Vector2 anchor)
        {
            var state = native.Observed;
            float rise = body.Center.Y - anchor.Y;
            float lift = LaunchHeight(body, native);
            // Prefer an uninterrupted flight when it already reaches the
            // receiver. Require a safe failed takeoff over the original floor.
            return !native.AwaitingEquipmentObservation && CanClimbPlatform(body, state) &&
                state.Gravity > 0 && lift < rise && rise - lift < state.HookRange &&
                (rise + body.height * .5f + 8 <= (25 + body.extraFall) * 16f ||
                    SmartFallCapabilities.FallImmune(body));
        }

        private bool PlanLift(Player body, CompanionMobilityState native)
        {
            var state = native.Observed;
            float rise = body.Center.Y - overhead.Anchor.Y;
            float lift = LaunchHeight(body, native);
            float shoulder = 8f + body.width * .5f;
            float head = 8f + body.height * .5f;
            // The preferred shot leaves room to brake before turning over
            // the corner. Try the nearer side first, then its mirror and a
            // narrower entry. A failed survey never reserves an anchor.
            float height = rise - lift;
            int near = body.Center.X < overhead.Anchor.X ? -1 : 1;
            bool hang = (leg.hanging || !state.WingAbilities) && leg.anchor == overhead.Anchor.ToTileCoordinates();
            for (int i = hang ? -1 : 0; i < (leg.hanging ? 0 : 4) && ExitCells < ExitReadBudget; i++)
            {
                int side = i < 0 ? 0 : (i & 1) == 0 ? near : -near;
                float offset = height * shoulder / (head + body.height + (i < 2 ? 0 : shoulder));
                var top = new Vector2(overhead.Anchor.X + side * offset, body.Center.Y - lift);
                float walk = top.X - body.Center.X;
                var start = body.position + new Vector2(walk, 0);
                if (Math.Abs(walk) > 32 * 12 || !ExitStrip(body, body.position, start, true) ||
                    !DirectApproach(body, walk, 32) || !ExitStrip(body, top - body.Size * .5f, start, false) ||
                    !HookLane(body, top, state)) continue;
                overhead.Side = side;
                overhead.LaunchX = top.X;
                overhead.Lift = lift;
                return true;
            }
            return false;
        }

        private bool CanTurnAbove(Player body, in CompanionMobilitySnapshot state,
            Vector2 position, Vector2 velocity, float reserve)
        {
            var destination = overhead.Anchor - new Vector2(0, 8);
            var gap = destination - position - new Vector2(body.width * .5f, body.height);
            float margin = 8 + body.width * .5f;
            if (!state.WingAbilities || reserve <= 0 || -gap.Y > state.JumpSpeed * reserve ||
                Math.Abs(gap.X) < margin || Math.Abs(gap.X) > body.width * 2 ||
                Math.Abs(velocity.X) > state.RunSlowdown ||
                !FootingAfterDismount(body, destination)) return false;
            var turn = position + new Vector2(0, gap.Y - body.height);
            return ExitStrip(body, turn, position, false) &&
                ExitStrip(body, turn, turn + new Vector2(gap.X, 0), true);
        }

        private AscentStep FlyOverLip(Player body, CompanionMobilityState native, Vector2 gap)
        {
            var state = native.Observed;
            var retire = new AscentStep { Phase = AscentPhase.Retire };
            if (!CanFly(body, native) || Math.Abs(gap.X) > body.width * 2) return retire;
            bool below = gap.Y < 0;
            if (below ? !CanTurnAbove(body, state, body.position, body.velocity, state.WingTime) :
                !ExitStrip(body, body.position, body.position + new Vector2(gap.X, 0), true))
                return retire;
            float drift = CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown * .5f);
            int axis = below ? 0 : Math.Abs(gap.X - drift) > 1f ? Math.Sign(gap.X - drift) : 0;
            return new AscentStep { Phase = AscentPhase.Lift, Axis = axis, Jump = below };
        }

        private bool AimHook(Player body, ref MotionSuggestion frame)
        {
            // A valid solid catch can still cut vines on the way out.
            // Check the native projectile box from the actual launch,
            // whether we walked here or used a powered ascent.
            if (!ClearHookLane(body, overhead.Type, overhead.Anchor, false)) return false;
            frame.Activation = CompanionMovementActivation.Hook;
            frame.Sequence = overheadShot = leg.nextSequence;
            frame.WorldX = overhead.Anchor.X;
            frame.WorldY = overhead.Anchor.Y;
            return true;
        }

        // Bound the ray samples for both the speculative shot and the pull.
        // Terrain, zones and blocked proposals also consume this tick's work.
        internal bool HookLane(Player body, Vector2 from, in CompanionMobilitySnapshot state, Vector2? target = null)
        {
            var aim = target ?? overhead.Anchor;
            if (!CompanionMobilityGeometry.HookAnchorAt(body, from, aim,
                state.HookType, state.HookRange, false)) return false;
            float distance = Vector2.Distance(from, aim);
            for (float d = 0; d < distance; d += 6f)
            {
                if (HookSteps >= OverheadBudget) return false;
                HookSteps++;
                if (!CompanionMobilityGeometry.HookSweepStep(body, from, aim,
                    state.HookType, distance, d)) return false;
            }
            return true;
        }

        private bool LiftToHook(Player body, CompanionMobilityState native, ref MotionSuggestion frame)
        {
            var state = native.Observed;
            var center = body.Center;
            if (leg.supported || Math.Abs(center.X - overhead.LaunchX) > body.width * .5f ||
                Math.Abs(body.velocity.X) > .01f || state.Gravity <= 0) return false;
            float rise = center.Y - overhead.Anchor.Y;
            float gap = center.X - overhead.Anchor.X;
            float speed = body.velocity.Y;
            float coast = CompanionStepSelector.RestDrift(Math.Max(0, -speed), state.Gravity);
            if (!ExitStrip(body, body.position - Vector2.UnitY * Math.Max(coast, body.height),
                body.position, false)) return false;

            // No wing fuel is needed to fire. Losing the last powered frame
            // still leaves a real upward velocity. Check the actual quick
            // hook and its contact pose before submitting the one action.
            if (speed < 0 && gap * gap + rise * rise <= state.HookRange * state.HookRange)
            {
                var hook = body.QuickGrapple_GetItemToUse();
                if (hook == null || hook.IsAir || hook.shoot != state.HookType) return false;
                float drift = CompanionMovementPrediction.HookDrift(gap, rise, hook.shootSpeed, speed, state.Gravity);
                var contact = center + Vector2.UnitY * drift;
                // A slower shot can latch after the jump apex. Check the
                // falling body as well as the ray from its earlier pose.
                if (rise + drift > body.height && contact.Y < overhead.Origin.Y &&
                    gap * gap + (rise + drift) * (rise + drift) <= state.HookRange * state.HookRange)
                {
                    // Once a physical window exists the refusal may depend on
                    // terrain, work intent or this frame's remaining budget.
                    // None of those is evidence of insufficient lift.
                    overhead.SkipMiss = true;
                    if ((drift <= 0 || ExitStrip(body, body.position,
                            body.position + Vector2.UnitY * (drift + body.height), false)) &&
                        HookLane(body, center, state) && HookLane(body, contact, state) &&
                        (overhead.Side == 0 ? leg.anchor == overhead.Anchor.ToTileCoordinates() :
                            PlanRelease(body, state, contact)))
                    {
                        return AimHook(body, ref frame);
                    }
                }
            }
            frame.Jump = body.jump > 0 || (CanFly(body, native) && state.WingTime > 0) || ContinueAscent(body, state);
            if (frame.Jump || speed < 0) return true;
            // A full takeoff without an in-range latch need not be repeated
            // on each landing. Only this departure is temporarily declined.
            overhead.Failed = !overhead.SkipMiss && ExitCells < ExitReadBudget;
            return false;
        }
    }
}
