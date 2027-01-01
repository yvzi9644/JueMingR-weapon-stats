using System;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        internal enum Traverse { None, Bank, Gap, Platform, Overhang, Step, Relay }

        internal void ResetAgility()
        {
            dashBrake = 0;
            traverse = Traverse.None;
            climbShot = climbRelease = 0;
            cooling = false;
        }

        private void MissedTraverse(uint now)
        {
            ResetAgility();
            cooling = true;
            lastFailure = now;
        }

        // A failed braking sweep alone cannot condemn a lift. Remember
        // only known liquid inside the actual launch footprint, never an
        // unknown tile, the end of a probe budget or an excessive run-up.
        private bool WetLaunch(Player body, float x)
        {
            int left = (int)Math.Floor((x - body.width * .5f) / 16f);
            int right = (int)Math.Ceiling((x + body.width * .5f) / 16f);
            int top = (int)Math.Floor(body.position.Y / 16f);
            int bottom = (int)Math.Ceiling(body.Bottom.Y / 16f);
            for (int row = bottom - 1; row >= top; row--)
                for (int col = left; col < right; col++)
                {
                    if (AgilityCells >= 1024) return false;
                    AgilityCells++;
                    if (!CompanionMobilityGeometry.Known(col, row) || Main.tile[col, row].liquid == 0) continue;
                    shaftLiquid = new Point(col, row);
                    blockedLaunch = new Vector2(x, body.Bottom.Y);
                    blockedShaftGoal = leg.lastGoal;
                    wetFooting = true;
                    return true;
                }
            return false;
        }

        // The stopping point can lie beyond the shaft, or on the
        // opposite side when reversing. Hook, wing and mount approaches
        // share the same supported strip, including the next acceleration.
        private bool AlignShaft(Player body, CompanionMobilitySnapshot state, float x, float tolerance,
            bool rememberWet, ref MotionSuggestion frame, float maxSpan = 64f)
        {
            if (state.RunSlowdown <= 0f) return false;
            float gap = x - body.Center.X;
            float correction = gap - CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown);
            int move = Math.Abs(correction) > tolerance ? Math.Sign(correction) : 0;
            float next = body.velocity.X + move * state.RunAcceleration;
            float stop = next + CompanionStepSelector.RestDrift(next, state.RunSlowdown);
            float left = Math.Min(0f, Math.Min(gap, stop)), right = Math.Max(0f, Math.Max(gap, stop));
            if (right - left > maxSpan || !DirectApproach(body, left) || !DirectApproach(body, right)) return false;
            if (!ExitStrip(body, body.position + new Vector2(left, 0), body.position + new Vector2(right, 0), true))
            {
                if (!rememberWet || !WetLaunch(body, x)) return false;
                move = 0;
            }
            frame.Move = move;
            return true;
        }

        // Only a real, local opening can supersede the ground selector.
        // Preserve the route and its cursor during an approach. A reversal,
        // failed real ascent or blocked edge returns control to it.
        internal bool TryAgility(Player body, CompanionMobilityState native, float dx, float rise, bool wings,
            ref MotionSuggestion frame)
        {
            var state = native.Observed;
            uint now = Main.GameUpdateCount;
            if (body.gravDir != 1f || body.mount.Active || state.Wet || state.Pulley || native.AwaitingEquipmentObservation ||
                leg.missingContact.HasValue || leg.routeMissing.HasValue || CompanionZoneMotion.AtFeet(body, leg.lastGoal)) return false;
            if (traverse != Traverse.None)
            {
                // A step may brake against the goal. Descending onto it
                // through a web is still progress towards real support.
                if (!LandingPresent() || Vector2.DistanceSquared(leg.lastGoal, traverseGoal) > RouteGoalShift * RouteGoalShift ||
                    traverse != Traverse.Step && dx * traverseDirection < -16f ||
                    leg.supported && (traverse == Traverse.Gap && (body.Center.X - landingX) * traverseDirection >= 0 ||
                    traverse != Traverse.Gap && body.Bottom.Y - landing.Y * 16 < 24f))
                    ResetAgility();
                else if (traverse != Traverse.Gap ? body.Bottom.Y < traverseBest - 5f ||
                    traverse == Traverse.Step && body.Bottom.Y < landing.Y * 16f && body.Bottom.Y > traverseBest + 5f :
                    (body.Center.X - traverseBest) * traverseDirection > 5f)
                {
                    traverseBest = traverse == Traverse.Gap ? body.Center.X : body.Bottom.Y;
                    lastGain = now;
                }
                else if (now - lastGain > 55 || leg.supported && traverse != Traverse.Gap &&
                    now - lastGain > 8 && body.Bottom.Y > traverseBest + 16f)
                    MissedTraverse(now);
            }
            if (traverse == Traverse.None)
            {
                int side = Math.Sign(dx);
                // The spent jump still owns the air. An actual swept shot
                // onto the adjacent lip is the only transfer it can offer.
                if (leg.committed)
                    return !leg.supported && !leg.routed && leg.routeJobId < 0 && !wings &&
                        rise > CompanionRouteGrid.JumpRise(state) && StepPull(body, state, side, now, ref frame);
                if (cooling && now - lastFailure < RouteAbandonFrames) return false;
                bool boost = state.ExtraJumps > 0 || state.RocketAvailable;
                if (leg.routed)
                {
                    if (!leg.supported || !CanClimbPlatform(body, state) ||
                        Vector2.DistanceSquared(leg.lastGoal, leg.endpoint) > RouteGoalShift * RouteGoalShift ||
                        !leg.Platform(out var deck)) return false;
                    // The pull converges on a tile centre. Leave space for
                    // that drift on both sides before firing up a narrow slot,
                    // even if we have just landed from another pull.
                    float gap = deck.X - body.Center.X;
                    if (Math.Abs(gap) > .6f || Math.Abs(body.velocity.X) > .01f)
                    {
                        if (!AlignShaft(body, state, deck.X, .6f, !wings && !boost, ref frame)) return false;
                        frame.ActionId = leg.nextAction;
                        return true;
                    }
                    if (!PlatformAbove(body, deck.Y)) return false;
                    traverse = Traverse.Platform;
                    side = 0;
                    traverseBest = body.Bottom.Y;
                }
                else if (leg.routeJobId >= 0) return false;
                else if ((boost || state.WallGrip > 0 || state.HookRange > 0) && (leg.supported || body.velocity.Y >= -1f) &&
                    (rise >= LiftHeight || leg.supported && Math.Abs(dx) > body.width + 16f &&
                    CompanionTerrain.TryStride(body, side, 16, out var face) && face.Wall))
                {
                    if (leg.supported && rise >= LiftHeight && (boost || state.HookRange > 0) &&
                        PlatformAbove(body, leg.lastGoal.Y) && ReachableHeight(state, rise))
                        traverse = Traverse.Platform;
                    else if (leg.supported && CanClimbPlatform(body, state) &&
                        rise > CompanionRouteGrid.JumpRise(state) && FindCrest(body, state, out int bankSide, out float stance, out var roof))
                    {
                        float gap = stance - body.Center.X;
                        frame.Launch = new Vector2(stance, body.Bottom.Y);
                        if (Math.Abs(gap) > .9f || Math.Abs(body.velocity.X) > .01f)
                        {
                            if (!AlignShaft(body, state, stance, .7f, false, ref frame, maxSpan: RouteGoalShift)) return false;
                            frame.ActionId = leg.nextAction;
                            return true;
                        }
                        if (roof.HasValue)
                        {
                            BeginStep(body, landing, bankSide, roof.Value, now, ref frame);
                            return true;
                        }
                        side = bankSide;
                        traverse = landingX == stance ? Traverse.Overhang : Traverse.Relay;
                    }
                    else if (side != 0 && CompanionTerrain.TryStride(body, side, 16, out var step) && step.Wall && Headroom(body))
                    {
                        if (!BankAbove(body, state, side, step.Position))
                        {
                            MissedTraverse(now);
                            return false;
                        }
                        traverse = Traverse.Bank;
                    }
                    else return false;
                    traverseBest = body.Bottom.Y;
                }
                else if (leg.supported && (state.CarpetAvailable || boost) && Math.Abs(rise) < 16f && Math.Abs(dx) > 80f &&
                    GapLane(body, state, side, Math.Abs(dx)))
                {
                    traverse = Traverse.Gap;
                    traverseBest = body.Center.X;
                }
                else return false;
                traverseGoal = leg.lastGoal;
                traverseDirection = side;
                lastGain = now;
            }
            frame.Move = traverseDirection;
            if (traverse == Traverse.Step)
            {
                // The pull cleared the lip. Steer onto its top until real
                // support takes over. Do not chain a shot from a projected pose.
                frame.ActionId = leg.nextAction;
                return true;
            }
            if (traverse == Traverse.Gap)
            {
                if ((body.Center.X - landingX) * traverseDirection >= 0)
                {
                    ResetAgility();
                    frame.Move = 0;
                    return false;
                }
                frame.Jump = leg.supported ? body.releaseJump : body.jump > 0 || state.CarpetReady ||
                    (state.ExtraJumps > 0 ? state.ReleaseJump && body.velocity.Y >= .5f : state.RocketReady);
            }
            else
            {
                rise = body.Bottom.Y - landing.Y * 16;
                // A hook can renew spent resources but only after an actual
                // attachment. Stop horizontal drift before an aimed shot.
                // Start a routed pull from the aligned stance. Jumping
                // first can spend the boot reserve on wings and leave too
                // little pull distance to coast above the very same deck.
                bool relay = traverse == Traverse.Relay;
                bool approachFace = (relay || traverse == Traverse.Overhang) && state.HookRange > 0 &&
                    body.Bottom.Y > landing.Y * 16 + body.height && climbShot == 0 &&
                    (relay || body.Center.Y - landing.Y * 16 <= state.HookRange);
                if (approachFace && body.Top.Y >= landing.Y * 16)
                {
                    int row = (int)Math.Floor(body.Top.Y / 16);
                    AgilityCells++;
                    var shoulder = CompanionRouteGrid.Classify(landing.X, row);
                    if (relay && (shoulder == CompanionRouteGrid.Air ||
                        Math.Abs(body.velocity.X) > .1f || Math.Abs(body.Center.X - landingX) > 1f))
                    {
                        float drift = CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown * .5f);
                        float correction = landingX - body.Center.X - drift;
                        frame.Move = Math.Abs(correction) > .6f ? Math.Sign(correction) : 0;
                        frame.Jump = leg.supported ? body.releaseJump : body.jump > 0;
                        frame.ActionId = leg.nextAction;
                        return true;
                    }
                    if (shoulder == CompanionRouteGrid.Air && (leg.supported || body.jump > 0))
                    {
                        // Below a lip the first pull would draw the shoulder
                        // under it. Rise in the verified clear column until
                        // the live shoulder can slide along the face.
                        frame.Move = 0;
                        frame.Jump = leg.supported ? body.releaseJump : body.jump > 0;
                        frame.ActionId = leg.nextAction;
                        return true;
                    }
                    approachFace = shoulder == CompanionRouteGrid.Solid;
                }
                bool launchPull = traverse == Traverse.Platform && leg.supported && leg.routed ||
                    approachFace && !leg.supported && body.velocity.Y < -1f;
                if (rise >= LiftHeight && state.HookRange > 0 && (state.WallGrip == 0 || traverse == Traverse.Platform) &&
                    (launchPull || state.ExtraJumps == 0 && !state.RocketAvailable && (leg.supported || body.velocity.Y >= -1f)))
                {
                    if (StartClimb(body, native, now, ref frame)) return true;
                    // A bank with no jump source needs an actual shot.
                    // A failed launch while still running is not a new
                    // traversal, and cannot reserve the next turn either.
                    if (leg.supported && state.ExtraJumps == 0 && !state.RocketAvailable &&
                        state.WallGrip == 0 && Math.Abs(body.velocity.X) >= .01f)
                        return false;
                    if (leg.supported && Math.Abs(body.velocity.X) < .01f)
                    {
                        MissedTraverse(now);
                        frame.Move = 0;
                        return false;
                    }
                }
                // Vanilla resolves the order (wall, jump options, boots).
                // Release between impulses; never advance the state machine
                // from a requested key or an estimated number of jumps.
                if (leg.supported) frame.Jump = body.releaseJump && (state.ExtraJumps > 0 || state.RocketAvailable || state.WallGrip > 0);
                else if (body.jump > 0) frame.Jump = rise > 0;
                else if (rise > 0) frame.Jump = ContinueAscent(body,state);
                if (Math.Abs(dx) < 16f || traverse == Traverse.Platform && rise > 0) frame.Move = 0;
            }
            frame.ActionId = leg.nextAction;
            return true;
        }

        private bool PlatformAbove(Player body, float deckY)
        {
            if (body.Bottom.Y - deckY > 48 * 16) return false;
            int x = (int)(body.Center.X / 16f), y = (int)Math.Round(deckY / 16f);
            AgilityCells++;
            if (CompanionRouteGrid.Classify(x, y) != CompanionRouteGrid.Platform) return false;
            landing = new Point(x, y);
            return ClearLane(body, new Vector2(body.position.X, y * 16 - body.height));
        }

        // Called only after the native jump hold ends. The same release
        // edges govern a route to a ledge and a pass through tool range.
        internal static bool ContinueAscent(Player body,CompanionMobilitySnapshot state) =>
            state.Sliding ? state.ReleaseJump : state.ExtraJumps>0
                ? state.ReleaseJump && body.velocity.Y>=-1.25f : state.RocketAvailable && state.RocketReady;

        private bool LandingPresent()
        {
            AgilityCells++;
            byte cell = CompanionRouteGrid.Classify(landing.X, landing.Y);
            return cell == CompanionRouteGrid.Solid || cell == CompanionRouteGrid.Platform;
        }

        // ExtraJumps is a native option mask, not a jump count. This upper
        // limit rejects impossible climbs; it never grants an actual edge.
        internal static bool ReachableHeight(CompanionMobilitySnapshot state, float rise)
        {
            if (state.HookRange > 0 || state.WallGrip > 0 || state.RocketAvailable) return true;
            float jump = CompanionRouteGrid.JumpRise(state);
            float available = jump;
            for (int bits = state.ExtraJumps; bits != 0; bits &= bits - 1)
                available += jump * ((bits & 1) != 0 ? 1f : (bits & 2) != 0 ? 3f : 2f);
            return rise <= available + 8f;
        }

        // An overhang needs a clear shaft to reach its lower edge.
        // On a continuous wall, look for a covered entrance before
        // committing to the ordinary tangent pull up the outside.
        private bool FindCrest(Player body, in CompanionMobilitySnapshot state, out int side, out float stance,
            out Vector2? roof)
        {
            roof = null;
            side = 0;
            stance = 0;
            int row = (int)Math.Round(leg.lastGoal.Y / 16);
            int target = (int)(leg.lastGoal.X / 16);
            float top = row * 16f, rise = body.Bottom.Y - top;
            if (Math.Abs(top - leg.lastGoal.Y) > 1 || rise > 2 * state.HookRange ||
                Math.Abs(leg.lastGoal.X - body.Center.X) > 160f) return false;
            int toward = body.Center.X < leg.lastGoal.X ? -1 : 1;
            for (int pass = 0; pass < 2; pass++)
            {
                int outside = pass == 0 ? toward : -toward;
                int x = target;
                for (int distance = 0; distance <= 10 && AgilityCells < 1024; distance++, x += outside)
                {
                    AgilityCells++;
                    byte cell = CompanionRouteGrid.Classify(x, row);
                    if (cell == CompanionRouteGrid.Solid) continue;
                    if (distance == 0 || cell != CompanionRouteGrid.Air) break;
                    int face = x - outside;
                    int shoulder = (int)Math.Floor(body.Top.Y / 16f);
                    if (shoulder <= row || AgilityCells + shoulder - row + 1 > 1024) break;
                    int contact = shoulder;
                    AgilityCells++;
                    byte wall = CompanionRouteGrid.Classify(face, contact);
                    if (wall != CompanionRouteGrid.Air)
                    {
                        if (wall != CompanionRouteGrid.Solid ||
                            !CoveredStep(body, state, face, row, outside, out stance, out roof)) break;
                        landing = new Point(face, row);
                        side = -outside;
                        return true;
                    }
                    while (wall == CompanionRouteGrid.Air && contact > row)
                    {
                        AgilityCells++;
                        wall = CompanionRouteGrid.Classify(face, --contact);
                    }
                    if (wall != CompanionRouteGrid.Solid ||
                        body.Top.Y - (contact + 1) * 16f >= CompanionRouteGrid.JumpRise(state)) break;
                    // The jump first brings the shoulder alongside this
                    // face. At that instant even the highest tile may be
                    // too close for StartClimb. A thin lip then offers no
                    // hook relay; keep independent boosts and wall jumps.
                    bool needsHook = state.ExtraJumps == 0 && !state.RocketAvailable && state.WallGrip == 0;
                    if (needsHook &&
                        (contact + 1 - row) * 16f + body.height * .5f - 8f <= WallHookRise) break;
                    float lane = (outside > 0 ? x : x + 1) * 16f + outside * (body.width * .5f + 1);
                    var anchor = new Point(face, row);
                    var start = new Vector2(lane - body.width * .5f, body.position.Y);
                    int cost = (body.width / 16 + 2) * ((int)rise / 16 + body.height / 16 + 3);
                    if (leg.anchor == anchor || Math.Abs(lane - body.Center.X) > RouteGoalShift || AgilityCells + cost > 1024 ||
                        Main.tile[face, row].slope() != 0) break;
                    stance = lane;
                    if (!DirectApproach(body, lane - body.Center.X))
                    {
                        // A matching floor edge leaves the tangent a pixel
                        // beyond support. Start a short jump beside it and
                        // brake in air before firing along the face.
                        stance -= outside * 4f;
                        if (state.RunSlowdown <= 0 || state.RunAcceleration <= 0 ||
                            !DirectApproach(body, stance - body.Center.X) ||
                            !ExitStrip(body, new Vector2(stance - body.width * .5f, body.position.Y), start, true)) break;
                    }
                    else if (rise > state.HookRange) break;
                    AgilityCells += cost;
                    var above = new Vector2(start.X, top - body.height);
                    // Do not jump into a marked lane only to discover a
                    // cuttable obstacle on the next pull. At launch each
                    // actual segment is rechecked from the live body.
                    if ((stance != lane || needsHook) &&
                        !ClearHookLane(body, state.HookType,
                            new Vector2(face * 16 + 8, top + 40), true, new Vector2(lane, body.Center.Y)) ||
                        CompanionZoneMotion.Swept(body, start, above) ||
                        !CompanionMobilityGeometry.TransportSpace(above, body.width, body.height + (int)Math.Ceiling(rise)) ||
                        !ExitStrip(body, above,
                            leg.lastGoal - new Vector2(body.width * .5f, body.height), true)) break;
                    landing = anchor;
                    side = -outside;
                    landingX = lane;
                    return true;
                }
            }
            return false;
        }

        // Do not spend all the jumps against a blank shaft. Find a real
        // crest and the clear stance on it before lifting. Only inspect the
        // contacted face; a tunnel or distant ledge belongs to the router.
        private bool BankAbove(Player body, CompanionMobilitySnapshot state, int side, Vector2 contact)
        {
            int x = (int)Math.Floor((contact.X + (side > 0 ? body.width + 1 : -1)) / 16f);
            int first = (int)Math.Floor((body.Bottom.Y - 1) / 16f);
            for (int y = first; y >= first - 48 && AgilityCells < 1024; y--)
            {
                AgilityCells++;
                byte cell = CompanionRouteGrid.Classify(x, y);
                if (cell == CompanionRouteGrid.Solid) continue;
                if (cell == CompanionRouteGrid.Unknown || y == first) return false;
                int floor = y + 1;
                float rise = body.Bottom.Y - floor * 16;
                if (rise < LiftHeight || !ReachableHeight(state, rise)) return false;
                var top = new Vector2(body.position.X, floor * 16 - body.height);
                var across = new Vector2(x * 16 + 8 - body.width * .5f, top.Y);
                if (!ClearLane(body, top) || CompanionZoneMotion.Swept(body, top, across)) return false;
                int cost = (body.width / 16 + 2) * (body.height / 16 + 2);
                if (AgilityCells + cost > 1024) return false;
                AgilityCells += cost;
                if (!CompanionMobilityGeometry.ClearBody(across, body.width, body.height)) return false;
                landing = new Point(x, floor);
                return true;
            }
            return false;
        }

        // Start before crossing the lip. Require both a usable landing and
        // a clear lane. A jump or burst covers a shorter span than a carpet.
        private bool GapLane(Player body, CompanionMobilitySnapshot state, int side, float distance)
        {
            int x = (int)(body.Center.X / 16f), y = (int)Math.Round(body.Bottom.Y / 16f);
            int gap = 0;
            for (int offset = 1; offset <= 32 && offset * 16f <= distance; offset++)
            {
                int column = x + side * offset;
                var floor = CompanionRouteGrid.Classify(column, y);
                AgilityCells++;
                if (floor == CompanionRouteGrid.Unknown) return false;
                if (floor == CompanionRouteGrid.Air)
                {
                    if (gap == 0) gap = offset;
                    continue;
                }
                if (gap == 0) { if (offset >= (state.CarpetAvailable ? 4 : 3)) return false; continue; }
                if (offset - gap < 4) return false;
                AgilityCells++;
                var next = CompanionRouteGrid.Classify(column + side, y);
                if (next == CompanionRouteGrid.Air || next == CompanionRouteGrid.Unknown) continue;
                landing = new Point(column, y);
                landingX = column * 16 + 8 + side * 8;
                if (!state.CarpetAvailable)
                {
                    float speed = Math.Min(Math.Abs(body.velocity.X) + 1f, body.maxRunSpeed);
                    float frames = (state.JumpHeight + state.JumpSpeed / Math.Max(.05f, state.Gravity)) * 2.4f;
                    if (speed * frames < Math.Abs(landingX - body.Center.X)) return false;
                }
                var end = new Vector2(landingX - body.width * .5f, body.position.Y - (state.CarpetAvailable ? 112 : 208));
                return ClearLane(body, end);
            }
            return false;
        }

        // Include the whole body above the floor at either end. This short
        // bounding box is intentionally conservative for a fast impulse
        // which cannot be cancelled by changing next frame's direction.
        private bool ClearLane(Player body, Vector2 end)
        {
            var min = Vector2.Min(body.position, end);
            var delta = Vector2.Max(body.position, end) - min;
            int width = body.width + (int)Math.Ceiling(delta.X);
            int height = body.height + (int)Math.Ceiling(delta.Y);
            // Rounding a falling body's fractional height outward from
            // the top would put the sweep inside its solid landing floor.
            if (end.Y > body.position.Y) min.Y = end.Y + body.height - height;
            int cells = (width / 16 + 2) * (height / 16 + 2);
            if (cells > 1024 - AgilityCells) return false;
            AgilityCells += cells;
            return !CompanionZoneMotion.Swept(body, body.position, end) &&
                CompanionMobilityGeometry.ClearBody(min, width, height);
        }

        // DashMovement keeps its impulse until ordinary run speed. Use
        // the native fast/slow decay phases and the weaker airborne brake
        // when falling, then reserve a final ordinary stopping distance.
        // Very slippery or unusual modes can exceed the local lane budget.
        private static int DashSpan(Player body, CompanionMobilitySnapshot state, bool ground, float speed = 0f)
        {
            int type = state.DashType;
            float velocity = type == 2 ? 14.5f : type == 3 ? 21.9f : type == 6 ? 16f : 16.9f;
            if (speed > 0) velocity = speed;
            float distance = velocity;
            float brake = state.RunSlowdown * (ground ? 1f : .5f);
            // Skates clamp slowdown to zero below running speed. Once
            // above it the native dash restores ordinary ground friction.
            if (ground && body.mount.Active && Terraria.ID.MountID.Sets.IsRollerSkates[body.mount.Type] && brake == 0f)
                brake = .2f;
            // Sand boots may lose the extra friction one tile into a dash.
            if (ground && body.runningOnSand) brake = Math.Min(.2f, brake);
            if (!ground && state.Wings > 0) brake = Math.Min(brake, state.WingBaseSlowdown * .5f);
            if (brake <= 0f || body.PortalPhysicsEnabled) return 0;
            bool shield = type == 2 || type == 3;
            for (int i = 0; i < 96 && velocity > body.maxRunSpeed; i++)
            {
                velocity = Math.Max(0f, velocity - brake);
                velocity *= velocity > (type == 3 ? 14f : 12f)
                    ? (shield ? .985f : .992f) : (shield ? .94f : .96f);
                distance += velocity;
            }
            distance += velocity * velocity / (2f * brake);
            return distance > 47 * 16 ? 0 : (int)Math.Ceiling(distance / 16);
        }

        internal void OfferDash(Player body, CompanionMobilitySnapshot state, float dx, ref MotionSuggestion frame)
        {
            if (!state.DashReady || frame.ActionId == 0 || frame.Move == 0 || frame.Move * dx < (state.DashType == 2 ? 224f : 300f) ||
                frame.Move * body.velocity.X < -.5f || body.gravDir != 1f || state.Wet || state.Pulley ||
                leg.missingContact.HasValue || leg.routeMissing.HasValue || frame.Activation != CompanionMovementActivation.None ||
                Main.GameUpdateCount - dashChecked < 10 || !leg.supported && !Flying && body.velocity.Y <= 0f) return;
            dashChecked = Main.GameUpdateCount;
            int side = frame.Move;
            int span = DashSpan(body, state, leg.supported);
            // A long final approach can allow a running arrival. An earlier
            // launch or turn needs the entire stopping distance reserved.
            if (span == 0 || Math.Abs(dx) < span * 8f ||
                leg.dashBoundary.HasValue && (leg.dashBoundary.Value - body.Center.X) * side < span * 16f + body.width ||
                !leg.routed && leg.routeJobId >= 0 && Math.Abs(leg.lastGoal.Y - body.Bottom.Y) > leg.acceptance.Vertical)
                return;
            var end = body.position + new Vector2(side * span * 16, Flying ? -32 : 0);
            if (!ClearLane(body, end)) return;
            if (!Flying)
            {
                int x = (int)(body.Center.X / 16f), floor = (int)Math.Ceiling(body.Bottom.Y / 16f);
                int depth = leg.supported ? 0 : 12;
                if (span + depth + 1 > 1024 - AgilityCells) return;
                for (int n = 0; n <= depth; n++)
                {
                    AgilityCells++;
                    byte cell = CompanionRouteGrid.Classify(x, floor);
                    if (cell == CompanionRouteGrid.Unknown) return;
                    if (cell != CompanionRouteGrid.Air) break;
                    if (n == depth) return;
                    floor++;
                }
                for (int i = 1; i <= span; i++)
                {
                    AgilityCells++;
                    byte cell = CompanionRouteGrid.Classify(x + side * i, floor);
                    if (cell == CompanionRouteGrid.Air || cell == CompanionRouteGrid.Unknown) return;
                }
                if (!leg.supported && !ClearLane(body, new Vector2(end.X, floor * 16 - body.height))) return;
            }
            frame.Dash = side;
        }

        internal void BrakeDash(Player body, CompanionMobilitySnapshot state, float dx, ref MotionSuggestion frame)
        {
            int side = Math.Sign(body.velocity.X);
            if (side != dashBrake || Math.Abs(body.velocity.X) <= state.RunSlowdown + state.RunAcceleration)
                dashBrake = 0;
            if (dashBrake != 0)
            {
                frame.Move = -side;
                frame.Jump = false;
                return;
            }
            if (!state.DashActive || Math.Abs(body.velocity.X) <= body.maxRunSpeed) return;
            int span = DashSpan(body, state, true, Math.Abs(body.velocity.X));
            if (leg.dashBoundary.HasValue && (leg.dashBoundary.Value - body.Center.X) * side < span * 16f + body.width)
            {
                dashBrake = side;
                frame.Move = -side;
                frame.Jump = false;
                return;
            }
            if (span == 0 || span > 1024 - AgilityCells)
            {
                frame.Move = -side;
                frame.Jump = false;
                return;
            }
            int x = (int)(body.Center.X / 16f), floor = (int)Math.Ceiling(body.Bottom.Y / 16f);
            // Reverse input brakes the real forward sweep. A wall behind the
            // body does not prevent slowing before a newly missing floor.
            for (int i = 1; i <= span; i++)
            {
                AgilityCells++;
                byte cell = CompanionRouteGrid.Classify(x + i * side, floor);
                if (cell != CompanionRouteGrid.Air && cell != CompanionRouteGrid.Unknown && dx * side >= span * 16f - 32f) continue;
                // A real gap needs the full braking tail, including the
                // first ordinary steps after dashDelay changes sign.
                if (cell == CompanionRouteGrid.Air || cell == CompanionRouteGrid.Unknown) dashBrake = side;
                frame.Move = -side;
                frame.Jump = false;
                return;
            }
        }
    }
}
