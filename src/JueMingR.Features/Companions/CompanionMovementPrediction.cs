using System;

namespace JueMingR.Features.Companions
{
    // Pixel kinematics only. The game thread supplies measured velocities and
    // verified endpoints. These calculations cannot grant a departure or receipt.
    public static class CompanionMovementPrediction
    {
        // The body has to clear the near face before turning back over the lip.
        // Use the same steering rule when forecasting and when playing the arc.
        public static int EdgeAxis(int side, float clearance, float verticalSpeed, float distance, float drift)
        {
            if (clearance >= 8f && verticalSpeed < 0) return Math.Sign(side);
            return Math.Abs(distance - drift) < 1f ? 0 : Math.Sign(distance - drift);
        }

        // First overlap of the leading 10px hook square with a 16px
        // tile. AI checks before projectile motion, after the body update.
        // Return the free vertical drift until then, not latch permission.
        public static float HookDrift(float dx, float rise, float speed, float vy, float gravity)
        {
            float distance = (float)Math.Sqrt(dx * dx + rise * rise);
            float face = Math.Max(Math.Abs(dx), rise);
            if (!(speed > 0 && gravity > 0 && rise > 0 && face > 13)) return float.NaN;
            float updates = 2f + (float)Math.Floor(distance * (face - 13f) / (face * speed));
            return updates * (vy + gravity * (updates + 1f) * .5f);
        }

        // Steering without spending a jump is useful only if the current motion
        // reaches the requested level, then stops closer on continuous support.
        public static int CoastAxis(float start, float velocity, float target, float level,
            float firstX, float firstY, float stopX, float stopY, float finalSpeed)
        {
            float delta = target - start;
            if (!(Math.Abs(delta) < float.PositiveInfinity && Math.Abs(velocity) < float.PositiveInfinity &&
                Math.Abs(firstY - level) <= 1f && Math.Abs(stopY - level) <= 1f && Math.Abs(finalSpeed) <= .01f &&
                delta * velocity > 0 && (firstX - start) * velocity > 0 && (stopX - firstX) * velocity >= 0 &&
                Math.Abs(target - stopX) < Math.Abs(delta))) return 0;
            return Math.Sign(delta);
        }

        // An available wing alone says nothing about reaching this exact landing.
        public static bool CanFinishLift(float fuel, float liftSpeed, float rise, float gap, float velocity,
            float slowdown, int width)
        {
            if (fuel <= 0 || liftSpeed <= 0 || slowdown <= 0 || rise <= 0 || rise > fuel * liftSpeed) return false;
            float drift = velocity * Math.Abs(velocity) / (2f * slowdown);
            return Math.Abs(gap - drift) <= width * .5f;
        }
    }
}
