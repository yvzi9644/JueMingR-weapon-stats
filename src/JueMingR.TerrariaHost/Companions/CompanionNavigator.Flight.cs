using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // A lift borrows the first actual movement id. Only a delivered input
        // and its own post-Update observation can reject that lift. A blocked
        // attempt stays retired until the body has headroom to take off again.
        internal long FlightId { get; private set; }
        internal bool Flying => FlightId != 0 && !FlightBlocked;
        internal bool FlightBlocked { get; private set; }
        internal bool FlightDelivered { get; private set; }
        private bool lifting;
        private float ceilingY;
        private float? shaftTop;
        private int recheckWings;
        private uint recheckAt;
        private int wingDirection, pressedFrames;
        private Vector2 pressedFrom;
        private struct WallFlight
        {
            internal int Side, Wings;
            internal Vector2 Feet, Goal;
            internal uint Since;
        }
        private WallFlight wallFlight;
#if DEBUG
        internal int LiftCells { get; private set; }
#endif

        // A fresh job may replace the previous detour when an actual landing
        // differs from the forecast. Do not rush back up through that gap
        // between retiring the old route and polling the replacement.
        private bool HasLiftAlternative =>
            route != null && Vector2.DistanceSquared(lastGoal, route.RequestGoal) <= RouteGoalShift * RouteGoalShift ||
            routeJobId >= 0 && Vector2.DistanceSquared(lastGoal, requestGoal) <= RouteGoalShift * RouteGoalShift;

        private void StopFlight()
        {
            FlightId = 0;
            pressedFrames = 0;
            recheckWings = 0;
            FlightBlocked = FlightDelivered = false;
            shaftTop = null;
            airExit = default;
        }

        private static bool CanFly(Player body, CompanionMobilityState native)
        {
            var state = native.Observed;
            return state.WingAbilities && state.WingTimeMax > 0 && !native.AwaitingEquipmentObservation &&
                !state.Wet && !state.Pulley && !state.GrappleAttached && !state.GrappleInFlight &&
                (!body.mount.Active || state.MountUseWings && !body.IsRidingTracks) && body.gravDir == 1f && !body.shimmering;
        }

        private void ObserveFlight(Player body)
        {
            // Side contact is normal while rising beside a shaft. Retire
            // only a delivered lateral pursuit with no motion on either
            // axis and a real wall. The next choice still has to land or
            // find a usable local passage before planning from a new floor.
            if (!supported && wingDirection != 0 && !airExit.Active && !shaftTop.HasValue &&
                !liftDeck.HasValue && ridge.Side == 0 && Math.Abs(body.velocity.X) < .1f &&
                (lastGoal.X - body.Center.X) * wingDirection > acceptance.Horizontal)
            {
                if (pressedFrames == 0 || Vector2.DistanceSquared(pressedFrom, body.Bottom) > 4f)
                {
                    pressedFrames = 0;
                    pressedFrom = body.Bottom;
                }
                if (++pressedFrames >= RetreatAfter)
                {
                    pressedFrames = 0;
                    if (CompanionTerrain.TryStride(body, wingDirection, out var side) && side.Wall)
                    {
                        wallFlight = new WallFlight { Side = wingDirection, Goal = lastGoal,
                            Feet = body.Bottom, Wings = body.wingsLogic, Since = Main.GameUpdateCount };
                        StopFlight();
                        return;
                    }
                }
            }
            else pressedFrames = 0;
            if (airExit.Direction != 0 && !airExit.Climbing)
            {
                // A contact with the underside during the outward leg is
                // expected. Only delivered, actual lateral travel counts.
                float gained = (body.position.X - airExit.BestX) * airExit.Direction;
                if (gained >= 1f) { airExit.BestX = body.position.X; airExit.Stall = 0; }
                else if (++airExit.Stall > 12) StopFlight();
                return;
            }
            // A hover or a release near the goal also brings vy to zero.
            // Require the actual ceiling directly against the rising body.
            if (lifting && body.velocity.Y >= -.1f && (!liftDeck.HasValue || body.Bottom.Y > liftDeck.Value.Y) &&
                CompanionNativeContact.TryMove(body, body.position, new Vector2(0f, -2f),
                    CompanionNativeContact.PlatformContact.Geometry(false), false, out var step) &&
                step.Position.Y > body.position.Y - 1.9f)
            {
                ceilingY = body.position.Y;
                FlightBlocked = true;
                shaftTop = null;
                airExit = default;
            }
            else if (supported) StopFlight();
        }

        // Give the router first refusal only where a speculative drop can
        // lose the current platform. A wall at the planned turn alone says
        // nothing about a clear ascent outside a cliff or a higher crest.
        // On solid ground leave those to Fly, including its ceiling probe
        // and lateral exit. An unanswered/failed route is not a flight veto.
        private bool NeedsWallRoute(Player body, float dx, float rise)
        {
            int side = Math.Sign(dx);
            if (wallFlight.Side != 0)
            {
                if (side == wallFlight.Side && body.wingsLogic == wallFlight.Wings &&
                    Math.Abs(wallFlight.Feet.X - body.Center.X) <= body.width &&
                    Vector2.DistanceSquared(lastGoal, wallFlight.Goal) <= GoalShift * GoalShift &&
                    Main.GameUpdateCount - wallFlight.Since < RouteAbandonFrames) return true;
                wallFlight = default;
            }
            if (!supported || committed || Flying || FlightBlocked || route != null || routeMissing.HasValue ||
                routeJobId < 0 && Main.GameUpdateCount - lastRouteRequest < retryDelay ||
                Math.Abs(dx) <= acceptance.Horizontal || rise > ExitRows * 16 ||
                !CompanionTerrain.TryStride(body, side, 16f, out var stride) || !stride.Wall ||
                !TryDeckSpan(body.Bottom, body.width, out _, out _)) return false;
            if (rise < LiftHeight) return true;
            var turn = body.position - new Vector2(0, rise);
            return !LiftClear(body, turn, turn + new Vector2(side * 16, 0), true, false, out bool solid) && solid &&
                LiftClear(body, turn, body.position, false);
        }

        private bool Fly(Player body, CompanionMobilitySnapshot state, float dx, float rise,
            Vector2 targetVelocity, bool ownerInAir, ref CompanionMobilityFrame frame)
        {
            if (FlightBlocked && body.position.Y - rise >= ceilingY) StopFlight();
            if (airExit.Active && (state.Wings != airExit.Wings ||
                Vector2.DistanceSquared(airExit.Goal, lastGoal) > RouteGoalShift * RouteGoalShift ||
                state.WingTime <= 0 && !state.UnlimitedWings))
                StopFlight();
            bool low = !Flying && supported && rise >= LiftHeight && !Headroom(body);
            if (!Flying && rise > 0 && !committed && !HasLiftAlternative && !missingContact.HasValue &&
                (FlightBlocked || low))
                TryAirExit(body, state, dx, rise);
            if (!Flying)
            {
                // A real walk off the lip may hand off to wings. Falling
                // behind a descending owner is not a reason to climb back
                // to yesterday's floor. Leave jump and drop programs intact.
                if (!supported && state.WingTime <= 0f) return false;
                if (committed && (!walkedOff || body.jump > 0 || body.velocity.Y <= 0f || missingContact.HasValue ||
                    targetVelocity.Y > .1f || lastGoalY > lastSupportedFeetY + 1f)) return false;
                // An unchanged wing can resume a climb after another
                // accessory was removed. Do not wait for another full
                // takeoff gap while the owner continues to rise.
                bool resume = !supported && ownerInAir && targetVelocity.Y <= .1f && rise >= 0f &&
                    recheckWings != 0 && state.Wings == recheckWings;
                if (rise < LiftHeight && !resume)
                {
                    // When the owner is already flying across a gap, the
                    // first useful lift is at the last supported stride.
                    // Keep walking across real floors and down steps.
                    if (!supported || FlightBlocked || !ownerInAir || ownerAirFrames < 6 ||
                        Math.Abs(dx) <= acceptance.Horizontal || targetVelocity.Y > .1f || rise < 0f ||
                        !CompanionTerrain.TryStride(body, Math.Sign(dx), out var stride) ||
                        stride.Ground || stride.Wall) return false;
                }
                if (FlightBlocked && !supported) return false;
                // A sloping ceiling changes height at every column. Leaving
                // the previous impact point does not open a shaft. Before a
                // retry, or replacing a live detour (including its walk-off),
                // recheck the whole ascent with today's actual body.
                bool detour = HasLiftAlternative;
                var top = body.position - new Vector2(0f, Math.Min(rise, CompanionRouteGrid.MaxHeight * 16f));
                if (CompanionZoneMotion.Enters(body, body.position, top)) return false;
                if (FlightBlocked || detour)
                {
                    // Only the head enters new cells during ascent. A real
                    // slope or half brick already touching the feet is legal.
                    if (!LiftClear(body, top, body.position, false)) return false;
                    // After a deliberate drop the shaft itself may be clear
                    // while the balcony wall still separates it from the goal.
                    // Give the current route priority until the crossing opens.
                    if (!detour)
                    {
                        // A retry from a new support has to clear the local
                        // lip too, even if the graph could not route there.
                        if (!TryCrossing(body, body.position, dx, ref top)) return false;
                    }
                    else
                    {
                        float gap = Math.Max(0f, Math.Abs(dx) - acceptance.Horizontal);
                        var end = top + new Vector2(Math.Sign(dx) * Math.Min(gap, CompanionRouteGrid.MaxWidth * 16f), 0);
                        if (!LiftClear(body, top, end, true) || CompanionZoneMotion.Enters(body, top, end)) return false;
                    }
                }
                if (low || supported && rise < LiftHeight && !Headroom(body)) return false;
                // Native landing replenishes the reserve and releases Jump.
                // Never infer a full tank (or an available edge) from contact.
                if (supported && (!body.releaseJump || !state.UnlimitedWings && state.WingTime < state.WingTimeMax))
                    return true;
                ClearProgram();
                // A clear shaft and a clear crossing are not a clear diagonal.
                // Keep the route until the real body reaches the turn. A failed
                // launch can then resume the same detour from the next landing.
                if ((detour || FlightBlocked) && rise >= LiftHeight)
                {
                    shaftTop = top.Y;
                    if (!detour) airExit = new AirExit { Climbing = true, Wings = state.Wings, Goal = lastGoal };
                }
                else DiscardRoute();
                FlightBlocked = false;
                FlightId = actionId + 1;
            }

            frame.ActionId = pendingAction = ++actionId;
            if (airExit.Direction != 0 && !airExit.Climbing)
            {
                if ((body.position.X - airExit.X) * airExit.Direction < 0)
                {
                    var stride = body.position + new Vector2(airExit.Direction * Math.Min(16f, Math.Abs(body.position.X - airExit.X)), 0f);
                    if (!ExitStrip(body, body.position, stride, true))
                    {
                        StopFlight();
                        frame.ActionId = pendingAction = 0;
                        return false;
                    }
                    frame.Move = airExit.Direction;
                    frame.Jump = !supported;
                    GuardBoundary(body, ref frame);
                    if (frame.ActionId == 0) StopFlight();
                    return true;
                }
                if (!ExitStrip(body, new Vector2(body.position.X, shaftTop.Value), body.position, false))
                {
                    StopFlight();
                    frame.ActionId = pendingAction = 0;
                    return false;
                }
                airExit.Climbing = true;
            }
            // Predict the braking distance from this wing's actual run mode.
            // Tracking the owner's velocity keeps an already matched pursuit
            // from alternately tapping opposite directions at high speed.
            float vx = body.velocity.X;
            if (shaftTop.HasValue)
            {
                if (body.position.Y <= shaftTop.Value || !airExit.Active && !HasLiftAlternative)
                {
                    shaftTop = null;
                    airExit = default;
                    DiscardRoute();
                }
                else
                {
                    dx = 0f;
                    targetVelocity.X = 0f;
                    // Hold the verified turn altitude, not a moving owner's
                    // slightly lower floor. A larger change retires the route
                    // above and immediately returns both axes to live pursuit.
                    rise = body.position.Y - shaftTop.Value;
                }
            }
            float relative = vx - targetVelocity.X;
            float brake = Math.Max(.1f, state.WingSlowdown);
            float error = dx - relative * Math.Abs(relative) / (2f * brake);
            if (Math.Abs(error) > 10f) frame.Move = Math.Sign(error);
            else if (Math.Abs(targetVelocity.X) > 1f && Math.Abs(vx) <= Math.Abs(targetVelocity.X) + .2f)
                frame.Move = Math.Sign(targetVelocity.X);

            float vy = body.velocity.Y;
            // A grounded target's floor is also the lip of its shaft.
            // Levelling even a fraction below that plane pins the feet
            // against the wall. Leave clearance until we can settle nearby.
            bool lip = !ownerInAir && !supported && Math.Abs(vx) < .2f && Math.Abs(dx) > 2f && Math.Abs(rise) < 16f &&
                CompanionNativeContact.TryMove(body, body.position, new Vector2(Math.Sign(dx) * 6f, 0f),
                    CompanionNativeContact.PlatformContact.Geometry(false), false, out var side) && side.Wall;
            bool crossing = !ownerInAir && (Math.Abs(dx) > 52f || lip);
            // Landing removes the fast wing brake. At the end of a hover
            // crossing, spend the excess speed in air while the original
            // wing is still active, before switching to ground friction.
            if (!ownerInAir && state.WingHovering && !crossing && !shaftTop.HasValue &&
                Math.Abs(rise) < 16f && Math.Abs(relative) > Math.Max(1f, body.maxRunSpeed) &&
                relative * relative > 2f * Math.Max(.05f, state.WingBaseSlowdown) *
                    (Math.Abs(dx) + acceptance.Horizontal))
            {
                frame.Move = -Math.Sign(relative);
                crossing = true;
            }
            float altitude = lip || shaftTop.HasValue ? rise + 8f : rise;
            // Ordinary wings need several updates to arrest a fall. Waiting
            // until below a hovering owner loses height even under full lift.
            // Estimate stopping distance with WingMovement's ordinary
            // 0.6 px/tick² brake and project the owner's ascent over the
            // same four updates as our own. Leave landings and turns alone.
            if (!supported && ownerInAir && ownerAirFrames >= 6 && targetVelocity.Y <= .1f &&
                !state.WingHover && !shaftTop.HasValue && !airExit.Active)
            {
                if (vy > 0f) altitude += vy * vy / (2f * .6f);
                altitude -= targetVelocity.Y * 4f;
            }
            bool ascending = supported || altitude > Math.Max(4f, -vy * 4f);
            // Down+Jump is the real hover chord. Only use it while airborne
            // and still pursuing. Over a grounded owner release to land.
            bool level = !ascending && !supported && state.WingHover && rise >= -24f &&
                (ownerInAir || crossing) && targetVelocity.Y < 2f;
            if ((ascending || level) && (state.WingTime > 0f || state.UnlimitedWings))
            {
                frame.Jump = true;
                frame.Vertical = level ? 1 : state.WingFastAscent && rise > 100f ? -1 : 0;
                // JumpMovement consumes a fresh edge before wing flight.
                // Let the native impulse finish first, then spend the next
                // observed jump while the goal still warrants a climb.
                if (!supported && rise >= LiftHeight && !airExit.Active &&
                    state.ExtraJumps > 0 && body.jump == 0 && !body.releaseJump)
                    frame.Jump = false;
            }
            GuardBoundary(body, ref frame);
            if (frame.ActionId == 0 && FlightId == actionId) StopFlight();
            return true;
        }

        private static bool Headroom(Player body)
        {
            const float clearance = 16f;
            return CompanionNativeContact.TryMove(body, body.position, new Vector2(0f, -clearance),
                CompanionNativeContact.PlatformContact.Geometry(false), false, out var head) &&
                head.Position.Y <= body.position.Y - clearance + .1f;
        }

        // Route shortcuts use two strips at most, bounded by the route
        // dimensions. Local escape alternatives share a separate hard cap.
        // Platforms admit upward flight. Unknown cells cannot
        // justify discarding a route through already observed terrain.
        private bool LiftClear(Player body, Vector2 a, Vector2 b, bool horizontal, bool exitProbe = false)
            => LiftClear(body, a, b, horizontal, exitProbe, out _);

        private bool LiftClear(Player body, Vector2 a, Vector2 b, bool horizontal, bool exitProbe, out bool solid)
        {
            solid = false;
            int left = (int)Math.Floor(Math.Min(a.X, b.X) / 16f);
            int right = (int)Math.Ceiling((Math.Max(a.X, b.X) + body.width) / 16f);
            int top = (int)Math.Floor(Math.Min(a.Y, b.Y) / 16f);
            int bottom = (int)Math.Ceiling((b.Y + (horizontal ? body.height : 0)) / 16f);
            // Start at the head, so a low ceiling ends the scan early.
            for (int y = bottom - 1; y >= top; y--)
                for (int x = left; x < right; x++)
                {
                    if (exitProbe)
                    {
                        if (ExitCells >= ExitReadBudget) return false;
                        ExitCells++;
                    }
#if DEBUG
                    else LiftCells++;
#endif
                    byte cell = CompanionRouteGrid.Classify(x, y);
                    if (cell == CompanionRouteGrid.Solid) { solid = true; return false; }
                    if (cell == CompanionRouteGrid.Unknown) return false;
                    // A dry escape cannot assume lift or protection after
                    // entering a liquid pool, even if this tile is air.
                    if (exitProbe && Main.tile[x, y].liquid != 0) return false;
                }
            return true;
        }
    }
}
