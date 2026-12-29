using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // An empty exit box is not a landing. Test the actual outgoing momentum
    // through neutral movement until this body can stop on known support.
    // Do not spend a hypothetical hook, wing refill or potion on arrival.
    internal static class CompanionFacilityLanding
    {
        private const int Horizon = 72;

        internal static bool Safe(Player body, Vector2 top, Vector2 velocity, bool portal = false)
        {
            if (!Inside(body, top) || !(velocity.LengthSquared() <= 16f * 16f) ||
                !CompanionMobilityGeometry.TransportSpace(top, body.width, body.height)) return false;

            using (CompanionNativeContact.BeginReadScope())
            {
                // A stationary wire or pylon exit usually needs one contact
                // query. Even a small horizontal impulse can carry a toe off
                // a ledge, so moving exits must finish their braking sweep.
                if (velocity == Vector2.Zero && CompanionNativeContact.Supported(body, top)) return true;
                var shape = CompanionMotionBody.ForNavigator(body, default);
                shape.PortalPhysics |= portal;
                float drag = shape.RunSlow;
                var pose = new CompanionMotionState
                {
                    Position = top, Velocity = velocity, ReleaseJump = true,
                    // Vanilla Player.Teleport restarts the fall at the exit.
                    FallStart = (int)(top.Y / 16f)
                };
                for (int tick = 0; tick < Horizon; tick++)
                {
                    var from = pose.Position;
                    // Player.HorizontalMovement retains the portal impulse
                    // in the air. Ground contact restores normal braking.
                    shape.RunSlow = shape.PortalPhysics && pose.Velocity.Y != 0 ? 0f : drag;
                    // Forecast recomputes gravity at the exit. At low gravity
                    // an upward sweep can extend beyond vy + defaultGravity.
                    // Include both extrema before invoking native collision.
                    float vy = pose.Velocity.Y;
                    float next = vy + Player.defaultGravity * body.gravDir;
                    float high = Math.Min(0f, Math.Min(vy, next));
                    float low = Math.Max(0f, Math.Max(vy, next));
                    var begin = new Vector2(from.X, from.Y + high);
                    var travel = new Vector2(pose.Velocity.X, low - high);
                    if (!CompanionNativeContact.Footprint(body.width, body.height, begin, travel) ||
                        !CompanionMotionForecast.Step(shape, default, ref pose, out _, out bool ground) ||
                        !Inside(body, pose.Position) ||
                        CompanionZoneMotion.Swept(body, from, pose.Position) ||
                        CompanionFallSafety.DangerousLiquid(body, pose.Position)) return false;
                    if (!ground) continue;
                    if (CompanionFallSafety.LandingLoss(body, pose.Position, pose.FallStart) >= body.statLife) return false;
                    if (Math.Abs(pose.Velocity.X) <= .01f)
                        return CompanionMobilityGeometry.TransportSpace(pose.Position, body.width, body.height);
                }
                return false;
            }
        }

        private static bool Inside(Player body, Vector2 position) =>
            position.X >= Main.leftWorld + 640f && position.X + body.width <= Main.rightWorld - 640f &&
            position.Y >= Main.topWorld + 640f && position.Y + body.height <= Main.bottomWorld - 640f;
    }
}
