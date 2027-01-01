using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        internal const float RideApproachWidth = 58f;
        private const float RideLiftHeight = 40f;
        private const float MountClimbHeight = 96f, MountTurnClearance = 12f;

        internal void ResetTransport()
        {
            transportBackoff = null;
            ridge = default;
            failedRidge = null;
            liftDeck = null;
            failedWingAt = null;
            wallFlight = default;
            liftProbe = null;
            mountExit = default;
            mountExitProbed = null;
            ForgetRailExit();
            ResetRideLanding();
            ropeDeparture = ropeStarted = null;
            transportSequence = 0;
            TransportCells = 0;
        }

        // Player.Update tests LavaCollision for damage before the narrower
        // wet check clears lavaWet. A foot on a half-block may still burn.
        internal static bool InLavaDanger(Player body, CompanionMobilitySnapshot state)
        {
            if (body.lavaImmune || body.shimmering || state.Ready && state.LavaTime > 24) return false;
            int height = body.height - (body.waterWalk ? 6 : 0);
            return CompanionMobilityGeometry.TouchesLava(body.position, body.width, height);
        }

        // Low breath preempts follow (including TryEnvironment). Up alone
        // cannot start another flipper stroke. Keep the real release frame
        // even on the bottom when another threat also suggests jumping.
        internal bool AirStroke(Player body, CompanionMobilitySnapshot state, ref MotionSuggestion frame)
        {
            bool lava = InLavaDanger(body, state);
            if (!lava && (!body.wet || !state.Wet || state.Lava || body.breath >= body.breathMax / 3 || body.gills || state.BreathProtected) ||
                body.gravDir != 1 || state.Shimmer ||
                body.mount.Active || state.Pulley || state.GrappleAttached || state.GrappleInFlight) return false;
            // Ordinary swimmers can push off only from a real floor. Release
            // Jump during descent to make the first legal edge available.
            frame.Jump = body.jump > 0 || state.ReleaseJump && (!lava && state.CanSwim ||
                CompanionNativeContact.ObservedSupport(body) && (!lava || body.velocity.Y == 0));
            if (lava) frame.Move = BankAxis(body, frame.Move);
            return true;
        }

        // Wing immunity covers a fall, not lava at its end. A hand can
        // request a hold in open air; use the same 0.6 px/tick² braking
        // estimate as wing pursuit, with two inputs and a tile of margin.
        // A fast crossing cannot be judged from the column below the feet.
        internal bool BrakeAboveLava(Player body, bool hold, out MotionSuggestion brake)
        {
            brake = default;
            float speed = body.velocity.Y;
            if (speed <= 0 || Math.Abs(body.velocity.X) >= 1f || body.lavaImmune || body.mount.Active ||
                body.stoned) return false;
            float limit = body.Bottom.Y + Math.Min(8 * 16, 16 + speed * (2 + speed / 1.2f));
            int left = (int)(body.Left.X / 16), right = (int)((body.Right.X - .001f) / 16);
            for (int y = (int)(body.Bottom.Y / 16); y * 16 < limit; y++)
            {
                bool lava = false;
                for (int x = left; x <= right; x++)
                {
                    TransportCells++;
                    if (!CompanionNativeContact.CollisionTile(x, y)) return false;
                    var tile = Main.tile[x, y];
                    if (tile.nactive() && Main.tileSolid[tile.type]) return false;
                    lava |= tile.liquid != 0 && tile.lava();
                }
                if (!lava) continue;
                var position = new Vector2(body.position.X, Math.Min(limit, (y + 1) * 16) - body.height);
                if (!CompanionMobilityGeometry.TouchesLava(position, body.width, body.height - (body.waterWalk ? 6 : 0)))
                    return false;
                brake.Jump = true;
                if (!hold) brake.Move = BankAxis(body, 0, new Point((int)(body.Bottom.X / 16), y + 1));
                return true;
            }
            return false;
        }

        // A damaging liquid is itself a threat, even when the NPC field
        // has no preferred direction. Aim for a known dry bank within the
        // ordinary push-off. At the surface normal air steering takes over.
        private int BankAxis(Player body, int preferred, Point? onBank = null)
        {
            int first = preferred != 0 ? preferred : body.velocity.X < 0 ? -1 : 1;
            var foot = onBank ?? body.Bottom.ToTileCoordinates();
            for (int offset = 1; offset <= 6; offset++)
                for (int side = first; side != 0; side = side == first ? -first : 0)
                    for (int rise = 0; rise <= 4; rise++)
                    {
                        int x = foot.X + side * offset, y = foot.Y - rise;
                        TransportCells++;
                        if (CompanionRouteGrid.Classify(x, y) != CompanionRouteGrid.Solid) continue;
                        var bank = new Vector2(16 * x + 8 - body.width * .5f, 16 * y - body.height);
                        if (CompanionMobilityGeometry.ClearBody(bank, body.width, body.height) &&
                            !CompanionZoneMotion.Swept(body, body.position, bank) &&
                            CompanionNativeContact.Supported(body, bank)) return side;
                    }
            return preferred;
        }

        internal bool TryEnvironment(Player body, CompanionMobilityState native, Vector2 feetGoal,
            Vector2 targetVelocity, bool ownerInAir, ref MotionSuggestion frame)
        {
            var state = native.Observed;
            if (!body.IsRidingTracks) ForgetRailExit();
            if (body.gravDir != 1f || state.Shimmer || native.AwaitingEquipmentObservation) return false;
            if (native.Result == CompanionMobilityResult.Started && native.Action == CompanionMovementActivation.QuickCart)
                return true;
            if (state.GrappleAttached || state.GrappleInFlight) return false;
            if (transportSequence != 0 && native.Sequence == transportSequence &&
                native.Result == CompanionMobilityResult.Rejected)
            {
                transportBackoff = Main.GameUpdateCount;
                transportSequence = 0;
            }
            Vector2 delta = feetGoal - body.Bottom;
            // A shaft borrows the existing movement channel. It can only
            // yield to ordinary pursuit after its receiving deck, rejection
            // or a real interruption. The final goal can be several floors
            // below the first rise, so do not choose using delta.Y here.
            bool wing = CanFly(body, native) && !FlightBlocked;
            bool mountReady = !state.HandBusy && !state.DashActive && !state.Lava &&
                (!transportBackoff.HasValue || Main.GameUpdateCount - transportBackoff.Value >= 60);
            if (!body.mount.Active && (ContinueWingLift(body, state, feetGoal, wing, ref frame) ||
                leg.supported && !leg.committed && !state.Wet && !state.Pulley && !state.DashActive &&
                BoardShaft(body, state, feetGoal, wing, mountReady, ref frame)))
            {
                ResetRideLanding();
                if (liftDeck.HasValue && liftMount < 0)
                {
                    frame.ActionId = leg.nextAction;
                    return true;
                }
            }
            else if (body.mount.Active)
            {
                // Inventory ItemCheck can mount after ResetFlightTime. A
                // jump on the next input would leave the ground before a
                // released Jump can restore the actual reserve. A newly
                // equipped mount can also precede its first observation.
                if (leg.supported && delta.Y < -RideLiftHeight && !state.Wet && body.jump == 0 &&
                    body.mount.FlyTime == 0 && !body.mount.CanHover() &&
                    (state.MountType == body.mount.Type ? state.MountFly :
                        CompanionMobilityState.MountData(body.mount.Type) is Mount.MountData data &&
                        CompanionMobilityState.FlightBudget(body, body.mount.Type, data) > 0))
                {
                    ResetRideLanding();
                    return true;
                }
                if (RideShaft(body, state, feetGoal, ref frame) || TryApproachDeck(body, state, feetGoal, ref frame) ||
                    TryMountExit(body, state, delta, default, ref frame))
                    ResetRideLanding();
                else if (!Ride(body, state, delta, targetVelocity, ownerInAir, ref frame)) return false;
                if (frame.Vertical > 0 && state.UnlimitedMountHover && !state.Wet &&
                    !HoverDescentClear(body, frame.Move)) frame.Vertical = 0;
            }
            else if (state.Wet && state.CanSwim && !state.Lava && !state.Pulley && delta.Y < -12)
            {
                // JumpMovement spends a real flipper stroke, then requires
                // releaseJump again. Merman keeps the hold alive until dry.
                // Use the native observation so removing a shell or leaving
                // the water hands control back without a synthetic jump.
                frame.Jump = body.jump > 0 || state.ReleaseJump;
                frame.Move = Math.Abs(delta.X) > 16 ? Math.Sign(delta.X) : 0;
            }
            else
            {
                ResetRideLanding();
                liftDeck = null;
                bool wings = wing && (state.UnlimitedWings || state.WingTime > 0);
                if (state.Pulley || !mountReady || leg.committed && !leg.supported && !leg.walkedOff) return false;
                if (!(state.CanUseCart && !state.Wet && BoardRail(body, delta, ref frame)) &&
                    !SelectMount(body, state, delta, wings, ref frame)) return false;
            }
            frame.ActionId = leg.nextAction;
            if (frame.Activation != CompanionMovementActivation.None)
            {
                frame.Sequence = transportSequence = leg.nextSequence;
                if (frame.Activation == CompanionMovementActivation.Dismount) transportBackoff = Main.GameUpdateCount;
            }
            return true;
        }

        internal const float ShaftTolerance = 3f;

        // During a supported takeoff the last JumpMovement hold overlaps
        // the first powered frame. Model the ordinary WingMovement ascent
        // (1.4.6.2: at least +0.1 per update up to 1.5 times jump speed)
        // and one coast. No boosted mode, boots or future refill required.
        // A hook release in mid-air cannot claim a fresh jump impulse.
        internal static int WingLiftRows(CompanionMobilitySnapshot state, float fuel, bool grounded)
        {
            if (fuel <= 0f) return 0;
            if (state.UnlimitedWings) return ExitRows;
            float speed = state.JumpSpeed;
            float height = speed * fuel;
            if (grounded)
            {
                const float acceleration = .1f;
                float gravity = Math.Max(.02f, Math.Abs(state.Gravity));
                float cap = speed * 1.5f;
                float ramp = (float)Math.Floor(Math.Min(fuel, (cap - speed) / acceleration));
                float final = Math.Min(cap, speed + acceleration * fuel);
                height = state.JumpHeight * Math.Max(0f, speed - gravity) +
                    speed * ramp + acceleration * ramp * (ramp + 1f) * .5f +
                    cap * (fuel - ramp) + CompanionStepSelector.RestDrift(final, gravity);
            }
            return Math.Min(ExitRows, (int)(height / 16f));
        }

        // Use only the routed vertical leg. A two-tile shaft leaves less
        // than one tick of cruising speed on either side. Settle at its
        // mouth before asking the real mount to change the body shape.
        private bool BoardShaft(Player body, CompanionMobilitySnapshot state, Vector2 goal,
            bool wing, bool mountReady, ref MotionSuggestion frame)
        {
            if (!leg.routed || leg.missingContact.HasValue || state.Lava ||
                Vector2.DistanceSquared(leg.endpoint, goal) > RouteGoalShift * RouteGoalShift ||
                !leg.Platform(out var deck)) return false;
            bool hover = false;
            if (mountReady && state.MountChoices != null)
                foreach (var choice in state.MountChoices)
                    if (choice.Hover && choice.FlightTicks == CompanionMountChoice.UnboundedFlight &&
                        choice.Type != MountID.Drill && choice.SourceCurrent(body)) { hover = true; break; }
            int wingRows = wing && (failedDirect || !failedWingAt.HasValue || Main.GameUpdateCount - failedWingAt.Value >= RouteAbandonFrames ||
                Vector2.DistanceSquared(failedWingGoal, goal) > GoalShift * GoalShift ||
                Vector2.DistanceSquared(failedWingStart, body.Bottom) > 16f * 16f)
                ? WingLiftRows(state, state.WingTime, grounded: true) : 0;
            bool fly = wingRows * 16 >= body.Bottom.Y - deck.Y;
            if (!hover && !fly) return false;
            // Choose the means of reaching the first deck before extending
            // the leg. Merely carrying a ride that might not fit upstairs
            // cannot invalidate a usable wing launch to the first landing.
            deck.X = leg.launch;
            if (leg.nextDeck.HasValue && (!fly || wingRows * 16 >= body.Bottom.Y - leg.nextDeck.Value))
                deck.Y = leg.nextDeck.Value;
            float gap = deck.X - body.Center.X;
            if (Math.Abs(gap) > ShaftTolerance || Math.Abs(body.velocity.X) > .01f)
                return AlignShaft(body, state, deck.X, ShaftTolerance, false, ref frame);
            var top = new Vector2(body.position.X, deck.Y - body.height);
            if (CompanionRouteGrid.Classify((int)(body.Center.X / 16f), (int)Math.Round(deck.Y / 16f)) != CompanionRouteGrid.Platform ||
                !ExitStrip(body, top, body.position, false))
                return false;
            var turn = new Ridge { X = body.Center.X, Y = deck.Y, End = body.Center.X };
            if (!fly && !SelectMount(body, state, goal - body.Bottom, false, ref frame, turn)) return false;
            BeginLift(body, state, goal, deck, fly ? -1 : frame.MountTypePlusOne - 1);
            if (fly) frame.Jump = body.releaseJump;
            return true;
        }

        internal void BeginLift(Player body, CompanionMobilitySnapshot state, Vector2 goal, Vector2 deck, int mount)
        {
            liftStart = body.Bottom;
            liftDeck = deck;
            liftGoal = goal;
            liftStarted = Main.GameUpdateCount;
            liftLanded = null;
            liftMount = mount;
            if (mount < 0)
            {
                wingDeparted = !leg.supported;
                liftWings = state.Wings;
                FlightId = leg.nextAction;
            }
        }

        private void FailWingLift()
        {
            failedDirect = false;
            failedWingAt = Main.GameUpdateCount;
            failedWingStart = liftStart;
            failedWingGoal = liftGoal;
            liftDeck = null;
        }

        private bool ContinueWingLift(Player body, CompanionMobilitySnapshot state, Vector2 goal,
            bool wing, ref MotionSuggestion frame)
        {
            if (!liftDeck.HasValue || liftMount >= 0) return false;
            var deck = liftDeck.Value;
            float rise = body.Bottom.Y - deck.Y;
            if (state.Wings != liftWings || !leg.routed ||
                Vector2.DistanceSquared(liftGoal, goal) > RouteGoalShift * RouteGoalShift ||
                Math.Abs(body.Bottom.X - deck.X) > body.width ||
                CompanionRouteGrid.Classify((int)(body.Center.X / 16f), (int)Math.Round(deck.Y / 16f)) != CompanionRouteGrid.Platform)
            {
                liftDeck = null;
                return false;
            }
            // Coast through the lip with Jump released. Down-hover can
            // pass through this very deck. The next actual support, not
            // crossing its Y on the way up, is the handoff to walking.
            if (leg.supported && rise <= 1f)
            {
                // Tile contact may still report a positive vy. Jump then
                // spends the old reserve in air instead of starting a fresh
                // jump. Let the native body settle and reset flight time
                // before an adjacent launch, at most one update for each.
                if (wing && wingDeparted && (body.velocity.Y != 0 || !body.releaseJump ||
                    state.WingTime < state.WingTimeMax) && leg.deck.HasValue)
                {
                    if (!liftLanded.HasValue) liftLanded = Main.GameUpdateCount;
                    if (Main.GameUpdateCount - liftLanded.Value < 2) return true;
                }
                liftDeck = null;
                return false;
            }
            float up = Math.Max(0f, -body.velocity.Y);
            bool needsLift = rise > CompanionStepSelector.RestDrift(up, Math.Max(.02f, Math.Abs(state.Gravity)));
            // A hook pulls toward a tile centre, sometimes leaving the
            // shoulder just outside an otherwise open shaft. While there
            // is headroom steer back across the actual swept rectangle.
            // Recheck each step, never assume we have already recentered.
            float gap = deck.X - body.Center.X;
            bool correcting = rise > 0 && (gap * body.velocity.X < 0f ||
                Math.Abs(gap) > ShaftTolerance &&
                Math.Abs(gap) > Math.Abs(CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown)));
            float checkRise = Math.Min(rise, Math.Max(16f, up + state.JumpSpeed));
            if (FlightBlocked || leg.supported && wingDeparted || Main.GameUpdateCount - liftStarted >= RouteAbandonFrames ||
                rise > 0 && (needsLift && state.WingTime <= 0 ||
                !ExitStrip(body, body.position + new Vector2(correcting ? gap : 0f, -checkRise), body.position, correcting)))
            {
                FailWingLift();
                return false;
            }
            if (!wing || !Flying)
            {
                // Withheld input or a different movement owner cannot
                // count as a physical failure of this shaft.
                liftDeck = null;
                return false;
            }
            if (!leg.supported) wingDeparted = true;
            if (correcting) frame.Move = Math.Sign(gap);
            frame.Jump = needsLift && (!leg.supported || body.releaseJump);
            return true;
        }

        // Keep the platform as the receiving floor across the QuickMount
        // receipt. Following the owner directly here would pull us into
        // the shaft wall, or press Down through the deck under a low roof.
        private bool RideShaft(Player body, CompanionMobilitySnapshot state, Vector2 goal, ref MotionSuggestion frame)
        {
            if (!liftDeck.HasValue) return false;
            var deck = liftDeck.Value;
            if (Main.GameUpdateCount - liftStarted > 2 * RouteAbandonFrames || body.mount.Type != liftMount ||
                !state.UnlimitedMountHover || state.Wet ||
                Vector2.DistanceSquared(liftGoal, goal) > RouteGoalShift * RouteGoalShift ||
                CompanionRouteGrid.Classify((int)(body.Center.X / 16f), (int)Math.Round(deck.Y / 16f)) != CompanionRouteGrid.Platform)
            {
                liftDeck = null;
                return false;
            }
            float height = deck.Y - body.Bottom.Y;
            if (height < 0)
            {
                var top = body.position - new Vector2(0, Math.Min(16f, -height));
                if (!ExitStrip(body, top, body.position, false)) { liftDeck = null; return false; }
                float up = Math.Max(0f, -body.velocity.Y);
                if (up + CompanionStepSelector.RestDrift(up, CompanionNativeContact.HoverAcceleration(body)) < 1f - height)
                {
                    frame.Vertical = -1;
                    frame.Jump = leg.supported && !body.releaseUp && state.ReleaseJump;
                }
            }
            else
            {
                SteerOntoDeck(body, state, height, ref frame);
                if (frame.Activation == CompanionMovementActivation.Dismount) liftDeck = null;
            }
            return true;
        }

        // Down can release the very platform we need, and some riders ignore
        // it even with Down released. Reserve the full coast, including any
        // descent inherited from the previous approach. Only a settled,
        // supported unmounted shape may request the native dismount.
        private static void SteerOntoDeck(Player body, CompanionMobilitySnapshot state, float depth,
            ref MotionSuggestion frame)
        {
            float lift = CompanionNativeContact.HoverAcceleration(body);
            float speed = body.velocity.Y;
            if (depth <= 2f && frame.Move == 0 && Math.Abs(body.velocity.X) < .01f && CanLandOnDeck(body, state))
                frame.Activation = CompanionMovementActivation.Dismount;
            else if (speed > 2f * lift && CompanionStepSelector.RestDrift(speed, lift) > depth)
                frame.Vertical = -1;
            else if (frame.Move == 0 && speed >= -.01f && HoverPressDepth(body) < depth - 1f)
                frame.Vertical = 1;
        }

        private static bool CanLandOnDeck(Player body, CompanionMobilitySnapshot state) =>
            !body.controlDown && Math.Abs(body.velocity.Y) < .01f && state.CanDismount &&
            FootingAfterDismount(body, body.Bottom);

        // A ride that ignores one-way tiles cannot report ground contact
        // there. During a blocked approach, test the next platform at the
        // settled X before spending another Down press. Use the same native
        // unmounted support and braking as a routed shaft, even when the
        // owner is far away on the opposite side of a wall.
        private bool TryLandUnderRide(Player body, CompanionMobilitySnapshot state, ref MotionSuggestion frame)
        {
            if (!state.UnlimitedMountHover || Math.Abs(body.velocity.X) >= .01f ||
                !state.CanDismount || body.velocity.Y < -.01f) return false;
            var feet = body.Bottom;
            feet.Y = (float)Math.Ceiling(feet.Y / 16f) * 16;
            float depth = feet.Y - body.Bottom.Y;
            if (!TryDeckSpan(feet, body.DefaultSize.X, out _, out _) ||
                !FootingAfterDismount(body, feet) ||
                !ExitStrip(body, body.position, body.position + new Vector2(0, depth), true)) return false;
            SteerOntoDeck(body, state, depth, ref frame);
            return true;
        }

        internal static bool FootingAfterDismount(Player body, Vector2 feet) =>
            CompanionNativeContact.TryMoveShape(body, (int)body.DefaultSize.X, (int)body.DefaultSize.Y,
                feet - new Vector2(body.DefaultSize.X * .5f, body.DefaultSize.Y), new Vector2(0, 2),
                CompanionNativeContact.PlatformContact.Geometry(true), false, out var floor) && floor.Ground;

        // Mount.Hover keeps most of its descent after releasing Down.
        // Reserve one press followed by the complete vertical coast.
        private static float HoverPressDepth(Player body) => HoverPressDepth(body, out _, out _);

        private static float HoverPressDepth(Player body, out float next, out float acceleration)
        {
            acceleration = CompanionNativeContact.HoverAcceleration(body);
            next = CompanionNativeContact.HoverPressSpeed(body, Math.Max(0f, body.velocity.Y));
            return next + CompanionStepSelector.RestDrift(next, acceleration);
        }

        // A lava timer cannot guarantee an exit. Keep the scan local even
        // if another action imparted an unusually large velocity. Only solid
        // cover across the whole drift can hide a pool from a Down input.
        private bool HoverDescentClear(Player body, int move)
        {
            float down = HoverPressDepth(body, out float speed, out float acceleration);
            float vx = body.velocity.X + move * body.runAcceleration;
            float drag = body.runSlowdown * .5f;
            float drift = vx + CompanionStepSelector.RestDrift(vx, drag);
            // Releasing Down leaves the pursuit key held. The horizontal
            // axis can keep accelerating for the entire braking interval,
            // including one native increment across the running cap.
            bool accelerating = vx * move > 0f;
            float cap = Math.Max(Math.Abs(vx), Math.Max(body.maxRunSpeed, body.accRunSpeed) + body.runAcceleration);
            if (acceleration <= 0 || down > 32 * 16f || Math.Abs(drift) > 48 * 16f) return false;
            float feet = body.Bottom.Y, projected = feet, reach = 0;
            int bottom = (int)Math.Floor((feet + down + 1f) / 16f);
            for (int y = (int)feet / 16; y <= bottom; ++y)
            {
                // Only widen as far as the glide can travel before
                // the body clears this row. A wall might stop X earlier.
                while (vx != 0 && speed > 0 && projected < (y + 1) * 16 + body.height)
                {
                    reach += vx;
                    if (accelerating) vx = move * Math.Min(cap, Math.Abs(vx) + body.runAcceleration);
                    else vx = Math.Sign(vx) * Math.Max(0f, Math.Abs(vx) - drag);
                    projected += speed;
                    speed -= acceleration;
                }
                if (speed <= 0 && Math.Abs(reach) < Math.Abs(drift)) reach = drift;
                if (Math.Abs(reach) > 48 * 16f) return false;
                int left = (int)Math.Floor((body.Left.X + Math.Min(reach, 0f)) / 16f);
                int right = (int)Math.Floor((body.Right.X + Math.Max(reach, 0f) - .001f) / 16f);
                bool covered = y * 16 >= feet;
                for (int x = left; x <= right; ++x)
                {
                    TransportCells++;
                    if (!CompanionNativeContact.CollisionTile(x, y)) return false;
                    var tile = Main.tile[x, y];
                    if (tile.liquid > 0 && (tile.shimmer() || tile.lava() && !body.lavaImmune)) return false;
                    covered = covered && WorldGen.SolidTile(tile);
                }
                if (covered) break;
            }
            return true;
        }

        // A new shape invalidates the route's dimensions. Keep following
        // the current route until the candidate itself clears both strips,
        // including the turn above the lip. Do not spend every frame checking
        // all the same inventory entries under an unchanged roof.
        private bool MountRoute(Player body, CompanionMountChoice choice, Vector2 delta)
        {
            float rise = Math.Min(-delta.Y + MountTurnClearance, CompanionRouteGrid.MaxHeight * 16f);
            int cross = Math.Min((int)Math.Ceiling(Math.Abs(delta.X)), CompanionRouteGrid.MaxWidth * 16);
            var top = body.Bottom - new Vector2(choice.Width * .5f, choice.Height + rise);
            int shaft = choice.Height + (int)Math.Floor(rise);
            TransportCells += (choice.Width / 16 + 2) * (shaft / 16 + 2);
            if (!CompanionMobilityGeometry.TransportSpace(top, choice.Width, shaft)) return false;
            if (cross <= 8) return true;
            if (delta.X < 0) top.X -= cross;
            TransportCells += ((cross + choice.Width) / 16 + 2) * (choice.Height / 16 + 2);
            return CompanionMobilityGeometry.TransportSpace(top, choice.Width + cross, choice.Height);
        }

        internal void ResetRideLanding()
        {
            stalledRide = 0;
            landingRide = false;
            refusedRide = null;
        }

        private bool NeedLanding(Player body, Vector2 delta, bool rendezvous, bool blockedSide, bool zoneLimited)
        {
            uint now = Main.GameUpdateCount;
            bool blockedAbove = delta.Y < -24 && body.velocity.Y >= -.1f && !Headroom(body);
            // A stationary hover and a coasting turn both deliver neutral
            // frames. Neither proves obstruction. An airborne target owns
            // the vertical axis again as soon as its approach clears, even
            // if the owner moved less than a route's replan distance.
            // A forbidden strip can stop both bodies equally. Trading a
            // usable flight for walking here can forfeit the launch column
            // or the only foothold on this side of the strip.
            if (!blockedAbove && (zoneLimited || rendezvous && !blockedSide))
            {
                ResetRideLanding();
                return false;
            }
            // A blocked descent used to own the ride until a dismount,
            // including after a rendezvous changed the destination. Recheck
            // from the real body when that goal or the attempt expires.
            if (landingRide && (now - landingStarted >= RouteAbandonFrames ||
                Vector2.DistanceSquared(landingGoal, body.Bottom + delta) > RouteGoalShift * RouteGoalShift))
            {
                landingRide = false;
                stalledRide = 0;
            }
            if (!landingRide)
            {
                bool recent = (leg.attempted || blockedSide) && leg.movementDeliveredAt.HasValue && now - leg.movementDeliveredAt.Value <= 1;
                if (!recent ||
                    Vector2.DistanceSquared(lastRideFeet, body.Bottom) > 4f * 4f ||
                    Math.Abs(delta.Y) < 12 && Math.Abs(delta.X) < 48)
                {
                    stalledRide = 0;
                    lastRideFeet = body.Bottom;
                }
                else if (++stalledRide > 18) landingRide = true;
                if (blockedAbove) landingRide = true;
                if (landingRide)
                {
                    landingStarted = now;
                    landingGoal = body.Bottom + delta;
                }
            }
            return landingRide;
        }

        private bool Corridor(Player body, int width, int height, int side, int ahead)
        {
            var top = body.Bottom - new Vector2(width * .5f + (side < 0 ? ahead : 0), height);
            TransportCells += ((width + ahead) / 16 + 2) * (height / 16 + 2);
            return CompanionMobilityGeometry.TransportSpace(top, width + ahead, height);
        }

        // Only an admission bound. Actual flight still consumes the
        // current rider's observed reserve one native update at a time.
        internal static bool CanCoverRise(float rise, int jumpHeight, float jumpSpeed, int flight) =>
            flight > 0 && (flight >= CompanionMountChoice.UnboundedFlight ||
                (jumpHeight + flight * 1.5f) * jumpSpeed >= rise);

        // A short clear strip proves room to mount, not a shortcut past
        // the turn. A shared stair endpoint can be within the floor-span
        // tolerance even while the next step continues away from the goal.
        private bool FollowingTurn(Vector2 feet, int side)
        {
            if (leg.drop) return true;
            if (!leg.routed) return false;
            return leg.transition || leg.turn * side < 0;
        }

        private bool SelectMount(Player body, CompanionMobilitySnapshot state, Vector2 delta, bool wings,
            ref MotionSuggestion frame, Ridge? turn = null)
        {
            var choices = state.MountChoices;
            if (choices == null || choices.Length == 0) return false;
            int side = Math.Sign(delta.X);
            float distance = Math.Abs(delta.X);
            // A wing icon alone cannot veto a capable mount. Reserve the
            // open ascent for wings only while their observed lift covers it.
            bool climb = delta.Y < -MountClimbHeight && (!wings ||
                WingLiftRows(state, state.WingTime, leg.supported) * 16 < -delta.Y);
            bool swim = state.Wet && (Math.Abs(delta.Y) > 32f || distance > 80f || state.Breath < state.BreathMax / 2);
            bool run = leg.supported && !state.Wet && distance > 240f && Math.Abs(delta.Y) < 48f;
            bool ridgeLift = turn.HasValue;
            bool tight = !ridgeLift && leg.supported && distance > 48 && Math.Abs(delta.Y) < 32 && !Corridor(body, body.width, body.height, side, 42);
            if (!ridgeLift && !climb && !swim && (!run && !tight || FollowingTurn(body.Bottom, side))) return false;
            if (!ridgeLift && climb && !swim)
            {
                if (mountExit.Side != 0 && TryMountExit(body, state, delta, default, ref frame)) return true;
                if (liftProbe.HasValue && Main.GameUpdateCount - liftProbe.Value < 5) return false;
                liftProbe = Main.GameUpdateCount;
            }

            // Compare only admitted, live sources. Selection never changes an
            // equipment slot. The winning item goes through QuickMount or the
            // same inventory ItemCheck that a normal hand use would consume.
            float best = 0, exitScore = 0;
            CompanionMountChoice exitSource = default;
            bool ordinaryJump = state.ExtraJumps > 0 || state.RocketAvailable;
            foreach (var choice in choices)
            {
                int type = choice.Type;
                if (!choice.SourceCurrent(body) || type == MountID.Drill || type == MountID.Scutlix ||
                    type == MountID.Santank || type == MountID.Bee && state.Wet ||
                    type == MountID.Bat && (state.Wet || body.dripping)) continue;
                var data = CompanionMobilityState.MountData(type);
                if (data == null) continue;
                int flight = CompanionMobilityState.FlightBudget(body, type, data);
                float score = 0;
                if (ridgeLift)
                {
                    if (!choice.Hover || flight != CompanionMountChoice.UnboundedFlight ||
                        !RiderFitsTurn(body, choice, turn.Value)) continue;
                    score = 100 + choice.RunSpeed;
                }
                else if (tight && choice.Compact && Corridor(body, choice.Width, choice.Height, side, 42))
                    score = 500 - choice.Width - choice.Height;
                else if (swim)
                {
                    if (type == MountID.Turtle) score = state.Breath < state.BreathMax / 2 ? 400 : 120;
                    else if (type == MountID.LavaShark || type == MountID.CuteFishron) score = 130 + choice.WaterSpeed;
                    else if (type == MountID.Flamingo) score = 110;
                    else if (flight > 0 && choice.Hover) score = 90 + choice.RunSpeed;
                }
                else if (climb)
                {
                    if (flight > 0 && (leg.supported || flight == CompanionMountChoice.UnboundedFlight))
                    {
                        if (!CanCoverRise(-delta.Y, data.jumpHeight, data.jumpSpeed, flight)) continue;
                        score = 200 + Math.Min(100, flight / 10) + choice.RunSpeed - (choice.Compact ? 12 : 0);
                        if (score <= best) continue;
                        if (!MountRoute(body, choice, delta))
                        {
                            // A direct launch from any admitted source wins.
                            // Only one alternative opening search can follow.
                            if (leg.supported && score > exitScore) { exitSource = choice; exitScore = score; }
                            continue;
                        }
                    }
                    else if (leg.supported && !ordinaryJump && !HasLiftAlternative && !WaterMount(type) &&
                        type != MountID.PogoStick && !choice.Hover)
                    {
                        // This dry take-off bound only admits a candidate.
                        // The real mounted jump, including its coast after
                        // release, still goes through the ground selector.
                        var jump = state;
                        jump.JumpHeight = data.jumpHeight + (data.MovementStatsAreAdditive ? state.JumpHeight : 0);
                        jump.JumpSpeed = data.jumpSpeed + (data.MovementStatsAreAdditive ? state.JumpSpeed : 0);
                        float rise = CompanionRouteGrid.JumpRise(jump);
                        if (rise >= -delta.Y && rise > CompanionRouteGrid.JumpRise(state) &&
                            MountRoute(body, choice, delta)) score = 100 + jump.JumpSpeed;
                    }
                }
                else if (run && !choice.Compact && !WaterMount(type))
                {
                    // Native sets maxRunSpeed and accRunSpeed separately.
                    // A unicorn and a slime share base speed but have very
                    // different running caps. Skates add to the wearer.
                    float speed = Math.Max(choice.RunSpeed, data.dashSpeed);
                    if (data.MovementStatsAreAdditive) speed += state.Speed;
                    if (speed > Math.Max(state.Speed, body.maxRunSpeed) + .5f && type != MountID.PogoStick &&
                        Corridor(body, choice.Width, choice.Height, side, 48))
                        score = speed + choice.Acceleration * 2;
                }
                if (score <= best || !CompanionMobilityGeometry.MountFits(body, type)) continue;
                using (CompanionCollisionScope.Save()) if (!body.mount.CanMount(type, body)) continue;
                best = score;
                frame.Activation = CompanionMovementActivation.QuickMount;
                frame.MountTypePlusOne = type + 1;
                frame.ItemSlot = choice.ItemSlot;
            }
            if (best > 0) return true;
            if (!exitSource.Valid || !CompanionMobilityGeometry.MountFits(body, exitSource.Type)) return false;
            using (CompanionCollisionScope.Save()) if (!body.mount.CanMount(exitSource.Type, body)) return false;
            return TryMountExit(body, state, delta, exitSource, ref frame);
        }

        private static bool WaterMount(int type) => type == MountID.LavaShark || type == MountID.Flamingo || type == MountID.Turtle;

        internal bool Ride(Player body, CompanionMobilitySnapshot state, Vector2 delta, Vector2 targetVelocity,
            bool ownerInAir, ref MotionSuggestion frame)
        {
            int type = body.mount.Type;
            if (state.MountCart || body.IsRidingTracks) return RideRail(body, state, delta, ref frame);
            bool near = Math.Abs(delta.X) < RideApproachWidth && Math.Abs(delta.Y) < 28 && !ownerInAir;
            bool waterOnly = WaterMount(type);
            bool ground = leg.supported || Math.Abs(body.velocity.Y) <= .01f && CompanionNativeContact.Supported(body, body.position);
            bool rendezvous = !state.Wet && state.UnlimitedMountHover && ownerInAir;
            bool powered = !state.Wet && state.MountFly && !state.MountHover &&
                (ground || body.jump > 0 || state.MountFlightTime > 0);
            // A grounded owner's higher lip needs a vertical turn. A flying
            // owner can instead cross back over the rider during an ascent.
            float dx = delta.X + targetVelocity.X * 3;
            int side = Math.Sign(dx);
            float brake = body.velocity.X * Math.Abs(body.velocity.X) / (2 * Math.Max(.1f, body.runSlowdown));
            bool advance = (state.MountHover || state.MountFly || state.Wet && waterOnly) &&
                Math.Abs(dx) > 24 && side * (dx - brake) > 8 && (delta.Y >= -16 || state.Wet || rendezvous || powered);
            // A non-hovering flyer can be within follow spacing while its
            // feet are still entirely outside the lip. Do not release X
            // into an unsupported stop. The corrected approach must pass
            // the same climb, wall and zone checks as ordinary pursuit.
            // A fixed task needs real support. Fishing can also hold a
            // stationary broom just beyond the lip, beside the actual bank.
            bool receiving = (powered || state.UnlimitedMountHover && leg.acceptance.Kind == NavigationGoalKind.FixedStand) &&
                !ground && !ownerInAir && Math.Abs(delta.X) <= RideApproachWidth &&
                (leg.acceptance.RequiresStableSupport || SupportedOwnerGoal(body, body.Bottom + delta, out _));
            if (receiving && !advance)
            {
                float drift = CompanionStepSelector.RestDrift(body.velocity.X, body.runSlowdown * .5f);
                float error = delta.X - drift;
                if (Math.Abs(error) > leg.acceptance.Horizontal ||
                    !FootingAfterDismount(body, body.Bottom + new Vector2(drift, delta.Y)))
                {
                    side = Math.Sign(error);
                    advance = side != 0;
                }
            }
            bool climbing = powered && delta.Y < 0;
            bool blockedSide = advance && !(climbing ? ClimbLane(body, side, -delta.Y) :
                Corridor(body, body.width, body.height, side, 32));
            bool zoneLimited = !state.Wet && (state.MountFly || state.UnlimitedMountHover) && CompanionZoneMotion.Enabled &&
                (refusedRide.HasValue && Main.GameUpdateCount - refusedRide.Value <= 1 ||
                 blockedSide && CompanionZoneMotion.Swept(body, body.position, body.position + new Vector2(side * 32, 0)) ||
                 delta.Y < 0 && CompanionZoneMotion.Swept(body, body.position,
                     body.position + new Vector2(0, Math.Max(-ExitRows * 16, delta.Y))));
            bool landing = !state.Wet && (state.MountFly || state.MountHover) &&
                NeedLanding(body, delta, rendezvous, blockedSide, zoneLimited);
            if (ground && state.CanDismount && !state.Wet && (near && !zoneLimited || waterOnly || landing || !state.MountFly && !state.MountHover &&
                !MountID.Sets.DontHoldItems[type] && leg.NoProgressFrames >= RetreatAfter))
            {
                frame.Activation = CompanionMovementActivation.Dismount;
                return true;
            }
            if (landing && !ground)
            {
                if (TryLandUnderRide(body, state, ref frame)) return true;
                if (state.MountHover && (delta.Y <= 0 || CompanionNativeContact.DropDown(body, false, 0,
                    delta.Y, Math.Max(0f, body.velocity.Y)))) frame.Vertical = 1;
                return true;
            }
            if (!state.MountHover && !state.MountFly && !(state.Wet && waterOnly)) return false;

            if (advance && !blockedSide) frame.Move = side;
            if (state.MountHover && type != MountID.DarkMageBook)
            {
                if (rendezvous)
                    frame.Vertical = HoverPursuit(body, delta.Y, targetVelocity.Y);
                else if (delta.Y < -8 || delta.Y < 8 && Math.Abs(dx) > 24) frame.Vertical = -1;
                else if ((delta.Y > 24 || near && !ground) && CompanionNativeContact.DropDown(body, false, 0,
                    delta.Y, Math.Max(0f, body.velocity.Y))) frame.Vertical = 1;
                if (ground && frame.Vertical < 0 && !body.releaseUp) frame.Jump = state.ReleaseJump;
            }
            else if (state.Wet && waterOnly)
            {
                frame.Jump = delta.Y < -8 && (body.jump > 0 || state.ReleaseJump);
                frame.Vertical = Math.Abs(delta.Y) > 8 ? Math.Sign(delta.Y) : 0;
            }
            else
            {
                // Keep the ordinary ground selector available for detours.
                // Only hold a blocked lip where even one body-width retreat
                // would take the mount back off the receiving floor.
                if (ground && delta.Y >= -RideLiftHeight)
                    return zoneLimited && blockedSide && !DirectApproach(body, -side * body.width);
                if (powered)
                {
                    if (climbing && blockedSide && body.velocity.X * side > body.runSlowdown + body.runAcceleration)
                        frame.Move = -side;
                    frame.Jump = ground ? state.ReleaseJump : HoldFlight(body, delta, ownerInAir, receiving);
                }
                else
                {
                    frame.Jump = delta.Y < -8 && (body.jump > 0 || ground && state.ReleaseJump ||
                        state.MountFly && state.MountFlightTime > 0);
                    if (delta.Y > 12) frame.Vertical = 1;
                }
            }
            return true;
        }

        // Non-hovering flyers need time to build lateral speed. Start in
        // parallel with the climb only while the next input and its coast
        // leave a clear ascent column. If the lip blocks X, keep climbing
        // and re-evaluate from the new height on the next update.
        private bool ClimbLane(Player body, int side, float rise)
        {
            float speed = Math.Max(0, body.velocity.X * side + body.runAcceleration);
            float reach = speed + CompanionStepSelector.RestDrift(speed, body.runSlowdown * .5f);
            if (reach > ExitColumns * 16 || rise > ExitRows * 16) return false;
            return Corridor(body, body.width, body.height + (int)Math.Ceiling(rise), side, (int)Math.Ceiling(reach));
        }

        // Player.Update uses Jump for both the launch impulse and powered
        // flight. Release into gravity before the apex. While crossing a
        // gap reserve the next unpowered step and the Flight braking arc.
        // Once the receiving floor is under us, let it catch the body.
        private bool HoldFlight(Player body, Vector2 delta, bool ownerInAir, bool receiving)
        {
            float vy = body.velocity.Y;
            float coast = CompanionStepSelector.RestDrift(Math.Max(0, -vy), body.gravity);
            float fall = Math.Max(0, vy + body.gravity);
            float brake = 5f * CompanionNativeContact.FlightImpulse(body);
            if (delta.Y > CompanionNativeContact.FlightTravel(body,
                fall + CompanionStepSelector.RestDrift(fall, brake) - coast)) return false;
            // X can already be coasting into a legal stop while the live
            // feet still miss the edge. Keep lift until they have crossed.
            return delta.Y < 0 || ownerInAir || (receiving || Math.Abs(delta.X) > leg.acceptance.Horizontal) &&
                !CompanionNativeContact.Supported(body, body.position + new Vector2(0, delta.Y));
        }

        // No floor arrests an airborne rendezvous. Release into the actual
        // vertical coast and countersteer only to remove excess momentum.
        // An already started descent can finish inside the narrower window
        // without starting a new descent from a stable 10px offset.
        internal static int HoverPursuit(Player body, float gap, float targetSpeed)
        {
            float lift = CompanionNativeContact.HoverAcceleration(body);
            float speed = body.velocity.Y;
            float relative = speed - targetSpeed;
            float drift = CompanionStepSelector.RestDrift(relative, lift);
            if (Math.Abs(speed) > .01f && speed * relative > 0f && (drift - gap) * drift > 0f)
                return Math.Abs(speed) > 2f * lift && Math.Abs(drift - gap) > 8f ? -Math.Sign(speed) : 0;
            if (CompanionMobilityGeometry.HoverHeightAligned(gap, speed <= .01f)) return 0;
            return Math.Sign(gap);
        }
    }
}
