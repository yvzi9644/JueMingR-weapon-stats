using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        internal uint? FixedOwnerProjectionAt { private get; set; }

        private bool SupportedOwnerGoal(Player body, Vector2 goal, out float width)
        {
            width = 0;
            if (ownerTrail == null || !ownerTrail.TryGetCurrent(out var owner) || !owner.SupportKnown ||
                (owner.Mode & CompanionOwnerTrail.Contact.Supported) == 0 || owner.Gravity != body.gravDir ||
                owner.Feet != goal) return false;
            width = owner.Width;
            return true;
        }

        // An airborne owner's projected feet do not identify a deck. Only
        // a real change to supported contact or a bank goal can take over
        // from free flight. Keep the fishing anchor and its tighter spacing.
        private bool TryApproachDeck(Player body, CompanionMobilitySnapshot state, Vector2 goal,
            ref CompanionMobilityFrame frame)
        {
            float gap = goal.X - body.Bottom.X;
            if (state.Wet || !state.UnlimitedMountHover || supported) return false;
            bool follow = acceptance.Kind == NavigationGoalKind.Follow;
            // Intercept the same approach that could press Down in Ride,
            // even before horizontal pursuit reaches its release window.
            if (Math.Abs(gap) > (follow ? RideApproachWidth : 24f)) return false;
            float width = body.DefaultSize.X;
            if (follow)
            {
                if (!SupportedOwnerGoal(body, goal, out width)) return false;
            }
            else if (acceptance.Kind != NavigationGoalKind.FishingStand) return false;
            if (!TryDeckSpan(goal, width, out float left, out float right)) return false;
            float depth = goal.Y - body.Bottom.Y;
            // A target can switch to a platform while this body is still
            // coasting below it. Rejoin from above, never dismount inside it.
            if (depth < 0)
            {
                if (!follow || depth < -8f || !CompanionMobilityGeometry.TransportSpace(
                    body.position + new Vector2(0, depth), body.width, body.height + (int)Math.Ceiling(-depth))) return false;
                if (body.velocity.Y >= -.01f) frame.Vertical = -1;
                return true;
            }
            // The projected unmounted feet must overlap the platform, even
            // when the owner's center is already beyond the edge. Keep
            // braking Y while X aligns. The final test is native contact.
            float drift = CompanionStepSelector.RestDrift(body.velocity.X, body.runSlowdown * .5f);
            float stop = body.Bottom.X + drift;
            float half = body.DefaultSize.X * .5f;
            if (Math.Abs(gap - drift) > Math.Min(acceptance.Horizontal, half) || stop + half <= left || stop - half >= right)
            {
                float aim = MathHelper.Clamp(goal.X, left, right);
                int direction = Math.Sign(aim - stop);
                if (!Corridor(body, body.width, body.height, direction, (int)Math.Ceiling(Math.Abs(aim - body.Bottom.X)))) return false;
                frame.Move = direction;
            }
            SteerOntoDeck(body, state, depth, ref frame);
            return true;
        }

        // Top-only support may touch either edge of the body without
        // touching the center tile. Match TileCollision's strict overlap.
        private static bool TryDeckSpan(Vector2 feet, float width, out float left, out float right)
        {
            left = float.MaxValue;
            right = float.MinValue;
            int y = (int)Math.Floor(feet.Y / 16f);
            int end = (int)Math.Ceiling((feet.X + width * .5f) / 16f);
            for (int x = (int)Math.Floor((feet.X - width * .5f) / 16f); x < end; ++x)
            {
                if (CompanionRouteGrid.Classify(x, y) != CompanionRouteGrid.Platform) continue;
                left = Math.Min(left, x * 16f);
                right = (x + 1) * 16f;
            }
            return left < right;
        }

        // A capped search is inconclusive. Only use separate completed
        // requests without intervening physical progress to try a new pose.
        internal bool FixedStandSearchLimited(Vector2 feetGoal) =>
            hasGoal && lastGoal == feetGoal && requestGoal == feetGoal && acceptance.Kind == NavigationGoalKind.FixedStand &&
            supported && !TemporaryControl && !committed && route == null && routeJobId < 0 &&
            NoProgressFrames >= RouteAbandonFrames && QueryStatus == NavigationQueryStatus.NeedsMoreRegion;

        // FindExactTaskFooting may have used the unmounted or compact box.
        // Recheck live terrain and ownership near the goal. No route, body
        // size or arrival is credited until the native player changes shape.
        private bool TryFixedStand(Player body, CompanionMobilityState native, Vector2 feetGoal,
            ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            // A short jump can change the receiving side before our first
            // jump lands. Wait only at a close obstacle, without interrupting
            // a committed action, or postponing a sustained hover indefinitely.
            if (FixedOwnerProjectionAt is uint projected && Main.GameUpdateCount - projected < IgnoreAirborneFrames &&
                supported && !committed && body.gravDir == 1f && !body.mount.Active && !state.Wet && !state.Controlled &&
                !state.GrappleAttached && !state.GrappleInFlight && Vector2.DistanceSquared(body.Bottom, feetGoal) <= 64 * 64 &&
                (Math.Abs(body.Bottom.Y - feetGoal.Y) > acceptance.Vertical || !DirectApproach(body, feetGoal.X - body.Bottom.X)))
            {
                ClearProgram();
                GuardBoundary(body, ref frame);
                return true;
            }
            if (body.gravDir != 1f || body.IsRidingTracks || state.Controlled || state.Wet || state.Shimmer ||
                state.GrappleAttached || state.GrappleInFlight || state.HandBusy || native.AwaitingEquipmentObservation ||
                !body.mount.Active && (!supported || state.MountChoices == null || state.MountChoices.Length == 0) ||
                Vector2.DistanceSquared(body.Bottom, feetGoal) > 256 * 256) return false;
            if (transportSequence != 0 && native.Sequence == transportSequence && native.Result == CompanionMobilityResult.Rejected)
            {
                transportBackoff = Main.GameUpdateCount;
                transportSequence = 0;
            }
            if (transportBackoff.HasValue && Main.GameUpdateCount - transportBackoff.Value < 60) return false;

            bool Fits(int width, int height) => CompanionMobilityGeometry.TransportSpace(
                feetGoal - new Vector2(width * .5f, height), width, height);
            Point cell = feetGoal.ToTileCoordinates();
            bool hoverDeck = body.mount.Active && state.MountHover &&
                CompanionRouteGrid.Classify(cell.X, cell.Y) == CompanionRouteGrid.Platform;
            if (!hoverDeck && Fits(body.width, body.height)) return false;
            if (body.mount.Active)
            {
                if (!CompanionMobilityGeometry.DismountFits(body)) return false;
                if (!Fits((int)body.DefaultSize.X, (int)body.DefaultSize.Y))
                {
                    // A tall mount may need to give way to an available
                    // compact form. Commit only the dismount now and inspect
                    // the live body and inventory again after that receipt.
                    bool compact = false;
                    if (state.MountChoices != null && !body.noItems && !body.cursed)
                        foreach (var choice in state.MountChoices)
                            if (choice.Compact && choice.Type != body.mount.Type && choice.SourceCurrent(body) &&
                                Fits(choice.Width, choice.Height)) { compact = true; break; }
                    if (!compact) return false;
                }
                if (supported && state.CanDismount && Math.Abs(body.velocity.Y) <= .5f)
                    frame.Activation = CompanionMovementActivation.Dismount;
                else
                {
                    // Descend only onto a known solid support directly under
                    // this hover. Down through a platform would lose the deck.
                    if (!state.MountHover || body.velocity.Y < -.1f || !TryFixedLanding(body, out float depth)) return false;
                    if (CompanionNativeContact.DropDown(body, false, 0, depth,
                        Math.Max(0, body.velocity.Y))) frame.Vertical = 1;
                }
            }
            else
            {
                if (body.noItems || body.cursed) return false;
                foreach (var choice in state.MountChoices)
                {
                    if (!choice.Compact || !choice.SourceCurrent(body) || !Fits(choice.Width, choice.Height) ||
                        !CompanionMobilityGeometry.MountFits(body, choice.Type)) continue;
                    using (CompanionCollisionScope.Save()) if (!body.mount.CanMount(choice.Type, body)) continue;
                    frame.Activation = CompanionMovementActivation.QuickMount;
                    frame.MountTypePlusOne = choice.Type + 1;
                    frame.ItemSlot = choice.ItemSlot;
                    break;
                }
                if (frame.Activation == CompanionMovementActivation.None) return false;
            }
            ClearProgram();
            frame.ActionId = pendingAction = ++actionId;
            if (frame.Activation != CompanionMovementActivation.None) frame.Sequence = transportSequence = ++sequence;
            GuardBoundary(body, ref frame);
            return true;
        }

        private static bool TryFixedLanding(Player body, out float depth, bool allowPlatform = false)
        {
            // TileCollision surveys the current footprint's neighbours. A
            // single long probe can skip the very floor we want to land on.
            depth = 0;
            Vector2 at = body.position;
            for (int n = 0; n < 4; ++n)
            {
                if (!CompanionNativeContact.TryMove(body, at, new Vector2(0, 8),
                    CompanionNativeContact.PlatformContact.Geometry(true), false, out var step) ||
                    step.Position.X != at.X || step.Position.Y < at.Y ||
                    CompanionZoneMotion.Enters(body, at, step.Position) ||
                    !CompanionMobilityGeometry.ClearBody(step.Position, body.width, body.height)) return false;
                at = step.Position;
                if (!step.Ground) continue;
                depth = at.Y - body.position.Y;
                // Only a controller that can brake above a one-way top and
                // recheck the unmounted feet may use it as a landing.
                return !step.WaterSurface && (allowPlatform ||
                    depth > 0 && CompanionNativeContact.Supported(body, at, platforms: false));
            }
            return false;
        }
    }
}
