using System;
using System.Reflection;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        // Only a live attachment needs this read-only vanilla calculation.
        // Bind once; the actual GrappleMovement and projectile lifetime remain
        // entirely inside Player.Update.
        internal static class HookPull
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

        internal const int ReleaseHorizon = 120;

        // A struct copy alone still aliases both arrays. Speculative movement
        // can see the scalar costs and obligations, never the active path or
        // its scratch space. Only an admitted proposal recovers the storage.
        internal CompanionMotionProbe Trial()
        {
            var copy = this;
            copy.releasePath = copy.releasePreview = null;
            return copy;
        }

        internal void RestoreBuffers(in CompanionMotionProbe owner)
        {
            releasePath = owner.releasePath;
            releasePreview = owner.releasePreview;
        }

        internal bool HasRelease => releasePath != null && releaseFrame < releaseLength;
        internal Vector2 ReleasePoint(int frame) => releasePath[frame];

        // Both release forecasts can fail after writing several poses.
        // Only the owner of an accepted release swaps the scratch arc
        // into playback. The native receipt still gates every input.
        internal void AcceptRelease()
        {
            if (previewLength > 0)
            {
                var previous = releasePath;
                releasePath = releasePreview;
                releasePreview = previous;
            }
            releaseFrame = 0;
            releaseLength = previewLength;
            releaseDirection = previewDirection;
            releaseHold = previewHold;
            releaseDown = previewDown;
            previewLength = 0;
        }

        internal bool SafeRelease(Player body, CompanionMobilitySnapshot state, Vector2 pull, bool down,
            bool preferToward = false, bool record = true, float? supportX = null) =>
            PreviewRelease(body, state, pull, down, preferToward, record, supportX, null);

        internal bool PreviewRelease(Player body, CompanionMobilitySnapshot state, Vector2 pull, bool down,
            bool preferToward, bool record, float? supportX, Vector2? ledge, Vector2? handRelease = null,
            bool guardContact = false)
        {
            // GrappleMovement resets fallStart before setting the pull. On
            // Jump it can launch a stationary body, or retain both components
            // of the pull. Account for the release step before ordinary gravity.
            Vector2 start = handRelease ?? body.position;
            // A bank or hand release commits to a single steering rule.
            // A step can still brake or reverse, but every candidate must
            // clear the same contact check under the same terrain budget.
            bool fixedArc = ledge.HasValue || handRelease.HasValue;
            guardContact |= fixedArc;
            bool downward = pull.Y > 0f;
            bool bounce = !down && (body.velocity.LengthSquared() < 4f ||
                body.wet && Math.Abs(body.velocity.Y) < .02f) && (ledge.HasValue || !downward || body.velocity.Y != 0f);
            pull.Y = bounce ? -state.JumpSpeed : pull.Y + .01f;
            if (pull.LengthSquared() > 16f * 16f) return false;
            bool ignore = downward || body.gravDir < 0;
            var contact = new CompanionNativeContact.PlatformContact(down || ignore, ignore, down || ignore || body.stairFall);
            if (!CompanionNativeContact.TryMove(body, start, pull, contact, false, out var first))
            {
                releaseMissing = releaseMissing ?? first.MissingCell;
                return false;
            }
            Rectangle clear = default;
            if (guardContact && !DryBankStep(body, start, first.Position, ref clear) ||
                Hazard(body, first.Position) || CompanionZoneMotion.Enters(body, start, first.Position)) return false;
            previewDown = down;
            previewDirection = previewLength = 0;
            if (first.Ground) return !fixedArc;

            // A trial for a platform or wall only asks if release is safe.
            // It cannot publish playback and does not allocate an unused arc.
            if (record && releasePreview == null) releasePreview = new Vector2[ReleaseHorizon];
            var shape = CompanionMotionBody.ForNavigator(body, state);
            shape.Grapple = -1;
            int toward = leg.lastGoal.X < body.Center.X ? -1 : 1;
            // Full left/right input can overshoot a narrow support while
            // neutral falls past it. Spend only unused steps of the same
            // three-arc budget on braking back onto the last observed floor.
            int budget = 3 * ReleaseHorizon;
            // On a sloped lip the outer half can be air. Cross halfway
            // before coasting; keep the same flat-plane landing requirement.
            int overlap = 2;
            if (ledge is Vector2 lip)
            {
                var tile = lip.ToTileCoordinates();
                if (!CompanionMobilityGeometry.Known(tile.X, tile.Y)) return false;
                if (Main.tile[tile.X, tile.Y].slope() != 0) overlap += 8;
            }
            for (int attempt = 0; attempt < (fixedArc ? 1 : 4); attempt++)
            {
                bool braking = attempt == 3;
                int direction = attempt == 2 ? -toward : (attempt == 0) == preferToward ? toward : 0;
                float bank = 0;
                if (braking)
                {
                    if (!record || budget <= 0 || !supportX.HasValue ||
                        !TryReturnBank(body, supportX.Value, out bank)) break;
                    direction = Math.Sign(bank - body.Center.X);
                    if (direction == 0) break;
                }
                int hold = ReleaseHorizon;
                var input = new CompanionMotionInput(direction < 0, direction > 0, ledge.HasValue, false, false);
                var pose = new CompanionMotionState { Position = first.Position, Velocity = first.Velocity,
                    StairFall = first.StairFall, ReleaseJump = false, Jump = ledge.HasValue ? state.JumpHeight : 0 };
                bool reached = !handRelease.HasValue;
                float apex = start.Y;
                for (int i = 0; i < ReleaseHorizon && budget > 0; i++)
                {
                    if (handRelease.HasValue)
                    {
                        if (OverheadSteps >= OverheadBudget) return false;
                        OverheadSteps++;
                    }
                    --budget;
                    var previous = pose.Position;
                    // Up+Jump keeps the native jump counter. Forecast
                    // neutral steering after the required overlap. Only a
                    // predicted landing on this tile admits the release;
                    // the hand can work during the neutral part of the arc.
                    if (ledge.HasValue && i < hold && previous.Y + body.height < ledge.Value.Y - 8 &&
                        (previous.X + body.width * .5f - ledge.Value.X) * direction >= -(body.width * .5f + 8 - overlap))
                    {
                        hold = i;
                        input = default;
                    }
                    if (braking && i < hold && direction * (previous.X + body.width * .5f +
                        CompanionStepSelector.RestDrift(pose.Velocity.X, shape.RunSlow * .5f) - bank) >= 0)
                    {
                        hold = i;
                        input = default;
                    }
                    if (record) releasePreview[i] = previous;
                    if ((pose.Position.Y - apex) * body.gravDir < 0f) apex = pose.Position.Y;
                    if (!CompanionMotionForecast.TryStep(shape, input, ref pose, out _, out bool ground, out var missing))
                    {
                        releaseMissing = releaseMissing ?? missing;
                        break;
                    }
                    if (guardContact && !DryBankStep(body, previous, pose.Position, ref clear) ||
                        Hazard(body, pose.Position) || CompanionZoneMotion.Enters(body, previous, pose.Position)) break;
                    if (!reached && pose.Position.X < overhead.HandReach.Right && pose.Position.X + body.width > overhead.HandReach.Left &&
                        pose.Position.Y < overhead.HandReach.Bottom && pose.Position.Y + body.height > overhead.HandReach.Top) reached = true;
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
                    if (!reached) break;
                    if (ledge.HasValue && (hold == ReleaseHorizon ||
                        Math.Abs(pose.Position.Y + body.height - (ledge.Value.Y - 8)) > 1 ||
                        Math.Abs(pose.Position.X + body.width * .5f - ledge.Value.X) > body.width * .5f + 7)) break;
                    if (braking && (Math.Abs(pose.Position.X + body.width * .5f - bank) > body.width * .5f ||
                        Math.Abs(pose.Position.Y + body.height - leg.lastSupportedFeetY) > 1f ||
                        Math.Abs(pose.Velocity.X) > shape.RunSlow)) break;
                    // Do not credit the grapple in hand, a jump counter or
                    // a momentary fall reset as immunity on a future impact.
                    if (SmartFallDecision.Risk(pose.Position.Y, (int)(apex / 16f), body.gravDir, body.extraFall,
                        body.mount.Active ? body.mount.ExtraFall : 0, 1f, body.stoned,
                        SmartFallCapabilities.FallImmune(body), false, body.mount.Active ? body.mount.FallDamage : 1f)) break;
                    // The placement can share an airborne hand window:
                    // no lateral input is due, but the landing must stay
                    // reserved through the actual release receipt.
                    if (handRelease.HasValue)
                    {
                        overhead.HandFloor = (pose.Position + new Vector2(body.width * .5f, body.height + 1)).ToTileCoordinates();
                        hold = 0;
                    }
                    previewDirection = direction;
                    previewHold = hold;
                    if (record) previewLength = i + 1;
                    return true;
                }
            }
            return false;
        }

        private bool TryReturnBank(Player body, float origin, out float bank)
        {
            bank = 0;
            if (body.gravDir != 1 || body.mount.Active || body.width > 32 ||
                leg.lastSupportedFeetY <= body.Bottom.Y) return false;
            int row = (int)Math.Floor((leg.lastSupportedFeetY + .01f) / 16);
            int first = (int)Math.Floor((origin - body.width * .5f) / 16);
            int last = (int)Math.Floor((origin + body.width * .5f - .01f) / 16);
            float distance = float.MaxValue;
            for (int x = first; x <= last; x++)
            {
                byte cell = CompanionRouteGrid.Classify(x, row);
                if (cell != CompanionRouteGrid.Solid && cell != CompanionRouteGrid.Platform) continue;
                float target = x * 16 + 8;
                if (Math.Abs(target - origin) >= distance) continue;
                distance = Math.Abs(target - origin);
                bank = target;
            }
            return distance < float.MaxValue;
        }

        internal bool Hazard(Player body, Vector2 position)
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
