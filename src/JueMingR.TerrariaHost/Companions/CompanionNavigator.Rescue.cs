using System;
using System.Reflection;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // Only a live attachment needs this read-only vanilla calculation.
        // Bind once; the actual GrappleMovement and projectile lifetime remain
        // entirely inside Player.Update.
        private static class HookPull
        {
            internal delegate void Read(Player body, Vector2 center, out int? facing, out float x, out float y);
            internal static readonly Read At = Bind();

            private static Read Bind()
            {
                try
                {
                    var byRef = typeof(float).MakeByRefType();
                    var method = typeof(Player).GetMethod("GetGrapplingForces",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null,
                        new[] { typeof(Vector2), typeof(int?).MakeByRefType(), byRef, byRef }, null);
                    if (method == null || method.ReturnType != typeof(void) || method.ContainsGenericParameters) return null;
                    var args = method.GetParameters();
                    if (!args[1].IsOut || !args[2].IsOut || !args[3].IsOut) return null;
                    return Delegate.CreateDelegate(typeof(Read), method, false) as Read;
                }
                catch (Exception error) when (error is AmbiguousMatchException || error is MemberAccessException ||
                    error is ArgumentException || error is System.Security.SecurityException)
                {
                    return null;
                }
            }
        }

        private const int ReleaseHorizon = 120;
        private uint? lastReleaseProbe, retryHookAt;
        private Point? releaseMissing;
        private Vector2[] releasePath;
        private int releaseSequence, releaseLength, releaseFrame, releaseDirection;
        private bool releaseDown, hookControl;

        private void ResetRescue()
        {
            hookControl = false;
            releaseSequence = releaseFrame = releaseLength = 0;
            lastReleaseProbe = retryHookAt = null;
            releaseMissing = null;
        }

        private bool HandleRescue(Player body, CompanionMobilityState native, uint now, ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            if (state.GrappleInFlight || state.GrappleAttached)
            {
                Interrupt();
                hookControl = true;
                frame.Status = "防摔中";
                releaseFrame = 0;
                // A projectile may still miss or retract. No second shot,
                // normal jump or task movement while the hook owns the body.
                if (state.GrappleInFlight || native.Result == CompanionMobilityResult.Started ||
                    native.AwaitingEquipmentObservation || !body.releaseJump ||
                    !native.OwnsAttachedHooks(body, out bool directional)) return true;

                // An intentional pull is useful only after the body moves.
                // Owner changes do not revoke a projectile already in the
                // air. The normal safe-release check still owns the exit.
                if (overheadShot != 0 && native.Sequence == overheadShot && native.ReachedHookAnchor(body) &&
                    now - overheadAt < 60 && lastGoal.Y < body.Top.Y &&
                    overheadOrigin - body.Center.Y < 36f && body.Center.Y - native.Hook.Center.Y > 32f) return true;

                // A dangerous shaft is not an invitation to let go. Recheck
                // on section receipt or at a bounded cadence for terrain edits.
                if (lastReleaseProbe.HasValue && now - lastReleaseProbe.Value < 8 &&
                    (!releaseMissing.HasValue || !CompanionMobilityGeometry.Known(releaseMissing.Value.X, releaseMissing.Value.Y)))
                {
                    awaitingCell = releaseMissing;
                    return true;
                }
                lastReleaseProbe = now;
                releaseMissing = null;
                bool safe;
                if (HookPull.At == null)
                {
                    // A different game ABI can disable the airborne preview
                    // without taking away the original grounded Jump release.
                    releaseLength = 0;
                    releaseDown = false;
                    safe = supported && body.velocity.LengthSquared() < 4f;
                }
                else
                {
                    HookPull.At(body, body.Center, out _, out float x, out float y);
                    var pull = new Vector2(x, y);
                    // First try neutral landing without the low-speed bounce.
                    // Jump alone can keep a platform that Down would pass through.
                    safe = !directional && SafeRelease(body, state, pull, true) ||
                        SafeRelease(body, state, pull, false);
                }
                if (safe)
                {
                    frame.Activation = CompanionMovementActivation.ReleaseHook;
                    frame.Drop = releaseDown;
                    frame.Sequence = releaseSequence = ++sequence;
                    lastReleaseProbe = null;
                    releaseMissing = null;
                }
                else awaitingCell = releaseMissing;
                return true;
            }

            // A command alone is not a release. Only a matching receipt and
            // first real post-release position admit the short descent. If a
            // tile, collision or teleport changes it, re-evaluate this body.
            if (releaseSequence != 0 && native.Action == CompanionMovementActivation.ReleaseHook &&
                native.Sequence == releaseSequence && native.Result == CompanionMobilityResult.Completed &&
                !supported && !native.AwaitingEquipmentObservation && releaseFrame < releaseLength &&
                Vector2.DistanceSquared(body.position, releasePath[releaseFrame]) <= Deviation * Deviation)
            {
                Interrupt();
                hookControl = true;
                releaseFrame++;
                frame.Move = releaseDirection;
                GuardBoundary(body, ref frame);
                if (awaitingCell.HasValue) ResetRescue();
                return true;
            }
            if (releaseSequence != 0 || lastReleaseProbe.HasValue) ResetRescue();
            // Player.Update excludes real wings from ordinary fall damage.
            // Projecting a fast horizontal hover beyond a ledge can miss
            // every floor. That alone cannot justify interrupting this lift.
            // Keep actual hooks, stone and equipment transitions observable.
            if (Flying && body.hasWings && !body.stoned && CanFly(body, native)) return false;
            bool retry = retryHookAt == now && body.releaseUseItem && !state.HandBusy && !body.noItems && !body.cursed;
            if (supported || native.AwaitingEquipmentObservation || state.Wet && !state.Shimmer ||
                body.velocity.Y * body.gravDir <= 0f || !retry && now - lastRescue < RescueCooldown ||
                !CompanionFallSafety.NeedsRescue(body, state, out bool fatal)) return false;
            TryRescue(body, state, ref frame, fatal);
            if (!frame.EmergencyHand && !frame.Jump) return false;
            hookControl = frame.EmergencyHand;
            Interrupt();
            GuardBoundary(body, ref frame);
            return true;
        }

        private bool SafeRelease(Player body, CompanionMobilitySnapshot state, Vector2 pull, bool down, bool preferToward = false)
        {
            // GrappleMovement resets fallStart before setting the pull. On
            // Jump it can launch a stationary body, or retain both components
            // of the pull. Account for the release step before ordinary gravity.
            bool downward = pull.Y > 0f;
            bool bounce = !down && (body.velocity.LengthSquared() < 4f ||
                body.wet && Math.Abs(body.velocity.Y) < .02f) && !(downward && body.velocity.Y == 0f);
            pull.Y = bounce ? -state.JumpSpeed : pull.Y + .01f;
            if (pull.LengthSquared() > 16f * 16f) return false;
            bool ignore = downward || body.gravDir < 0;
            var contact = new CompanionNativeContact.PlatformContact(down || ignore, ignore, down || ignore || body.stairFall);
            if (!CompanionNativeContact.TryMove(body, body.position, pull, contact, false, out var first))
            {
                releaseMissing = releaseMissing ?? first.MissingCell;
                return false;
            }
            if (Hazard(body, first.Position) || CompanionZoneMotion.Enters(body, body.position, first.Position)) return false;
            releaseDown = down;
            releaseDirection = releaseLength = 0;
            if (first.Ground) return true;

            if (releasePath == null) releasePath = new Vector2[ReleaseHorizon];
            var shape = CompanionMotionBody.ForNavigator(body, state);
            shape.Grapple = -1;
            int toward = lastGoal.X < body.Center.X ? -1 : 1;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int direction = attempt == 2 ? -toward : (attempt == 0) == preferToward ? toward : 0;
                var input = new CompanionMotionInput(direction < 0, direction > 0, false, false, false);
                var pose = new CompanionMotionState { Position = first.Position, Velocity = first.Velocity,
                    StairFall = first.StairFall, ReleaseJump = false };
                float apex = body.position.Y;
                for (int i = 0; i < ReleaseHorizon; i++)
                {
                    releasePath[i] = pose.Position;
                    if ((pose.Position.Y - apex) * body.gravDir < 0f) apex = pose.Position.Y;
                    if (!CompanionMotionForecast.TryStep(shape, input, ref pose, out _, out bool ground, out var missing))
                    {
                        releaseMissing = releaseMissing ?? missing;
                        break;
                    }
                    if (Hazard(body, pose.Position) || CompanionZoneMotion.Enters(body, releasePath[i], pose.Position)) break;
                    if (!ground) continue;
                    // The motion forecast also stops a jump at Collision.up.
                    // A ceiling is not support: verify the gravity-facing side
                    // of this exact pose before trusting it as a landing.
                    if (!CompanionNativeContact.TryMove(body, pose.Position, new Vector2(0, 1f * body.gravDir),
                        CompanionNativeContact.PlatformContact.Geometry(body.gravDir > 0), false, out var floor))
                    {
                        releaseMissing = releaseMissing ?? floor.MissingCell;
                        break;
                    }
                    if (!floor.Ground) continue;
                    // Do not credit the grapple in hand, a jump counter or
                    // a momentary fall reset as immunity on a future impact.
                    if (SmartFallDecision.Risk(pose.Position.Y, (int)(apex / 16f), body.gravDir, body.extraFall,
                        body.mount.Active ? body.mount.ExtraFall : 0, 1f, body.stoned,
                        SmartFallCapabilities.FallImmune(body), false, body.mount.Active ? body.mount.FallDamage : 1f)) break;
                    releaseDirection = direction;
                    releaseLength = i + 1;
                    return true;
                }
            }
            return false;
        }

        private bool Hazard(Player body, Vector2 position)
        {
            if (CompanionMobilityGeometry.FirstUnknownTile(position, position + body.Size) is Point missing)
            {
                if (Main.netMode == 1) releaseMissing = releaseMissing ?? missing;
                return true;
            }
            return !body.lavaImmune && CompanionMobilityGeometry.TouchesLava(position, body.width, body.height) ||
                CompanionMobilityGeometry.TouchesShimmer(position, body.width, body.height);
        }
    }
}
