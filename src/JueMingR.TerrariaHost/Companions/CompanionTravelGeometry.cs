using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal static class CompanionTravelGeometry
    {
        internal const int RouteCooldown = 45;
        internal const int RouteAbandonFrames = 90;
        internal const int RetreatAfter = 18;
        internal const float RouteProgressEpsilon = 8f;
        internal const float RouteGoalShift = 96f;
        internal const uint ReplanWindow = 300;
        internal const float GoalShift = 32f;
        internal const float LiftHeight = 44f;
        internal const float Deviation = 6f;
        internal const int IgnoreAirborneFrames = 90;

        // Only check a close shortcut when it would stop movement or retire a
        // detour. A clear first step can still end against the other side of a
        // wall. Use short native sweeps through the whole gap (normally
        // 96 px, extended only for the one-time hook departure check).
        internal static bool DirectApproach(Player body, float dx, int steps = 8)
        {
            var position = body.position;
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, body.stairFall);
            float targetX = position.X + dx;
            for (int i = 0; i < steps && Math.Abs(targetX - position.X) > 1f; i++)
            {
                var velocity = new Vector2(MathHelper.Clamp(targetX - position.X, -12f, 12f),
                    Math.Max(.05f, body.gravity) * body.gravDir);
                if (!CompanionNativeContact.TryMove(body, position, velocity, contact, true, out var step) ||
                    step.Wall || !step.Ground || CompanionZoneMotion.Enters(body, position, step.Position)) return false;
                position = step.Position;
            }
            return Math.Abs(targetX - position.X) <= 1f;
        }
    }
}
