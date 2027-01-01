using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        // Minimum centre-to-centre rise used by the actual tangent shot.
        // Crest admission must leave room for this same receiver.
        private const float WallHookRise = 48f;

        internal static bool CanClimbPlatform(Player body, in CompanionMobilitySnapshot state) =>
            HookPull.At != null && state.HookRange > 0 && !body.noItems && !body.cursed && !body.mount.Active &&
            body.gravDir == 1f && !state.Wet && !state.Pulley && !state.GrappleAttached && !state.GrappleInFlight &&
            state.HookType != 935 && state.HookType != 446 && state.HookType != 652 && state.HookType != 865 &&
            state.HookType != ProjectileID.TrackHook;

        // A ray to the tile centre strikes a much lower brick on a vertical
        // wall. AI_007 latches when the leading edge of its 10px square
        // crosses the face. Aim along that tangent, while keeping the actual
        // tile as the receipt target. Only an unobstructed, known body-wide
        // shaft immediately beside a solid face admits this special shot.
        internal static bool WallHookAim(Player body, Vector2 target, int type, float range, out Vector2 aim)
        {
            aim = default;
            if (type == 446 || type == 652 || type == 865 || type == 935 || type == ProjectileID.TrackHook ||
                body.mount.Active || body.gravDir != 1f || body.wet || range <= 0f) return false;
            Point anchor = target.ToTileCoordinates();
            int side = Math.Sign(target.X - body.Center.X);
            float face = target.X - side * 8f;
            float gap = (face - body.Center.X) * side - body.width * .5f;
            float climb = body.Center.Y - target.Y;
            if (gap < 0f || gap > 2f || climb < WallHookRise || climb > range - 16f ||
                !CompanionMobilityGeometry.HookAnchor(body, target, type, range, swept: false)) return false;
            var tile = Main.tile[anchor.X, anchor.Y];
            if (Main.tileSolidTop[tile.type] || !Main.tileSolid[tile.type] || tile.halfBrick() || tile.slope() != 0) return false;
            var top = new Vector2(body.position.X + side * gap, target.Y - body.height * .5f - 16f);
            int height = (int)Math.Ceiling(body.Bottom.Y - top.Y);
            int width = body.width + (int)Math.Ceiling(gap);
            var start = new Vector2(Math.Min(body.position.X, top.X), top.Y);
            if (!CompanionMobilityGeometry.ClearBody(start, width, height) ||
                CompanionZoneMotion.Swept(body, body.position, top)) return false;
            // Platforms do not stop the body on the way up but do catch
            // hooks. Reject them (and breakable bricks) in the shot lane.
            for (int y = anchor.Y; y <= (int)(body.Center.Y / 16f); y++)
            {
                var cell = Main.tile[anchor.X - side, y];
                if (cell.nactive() && (Main.tileSolid[cell.type] || cell.type == TileID.MinecartTrack)) return false;
                // The native hook can shatter cracked dungeon bricks in
                // its footprint before evaluating a possible attachment.
                if (!CompanionMobilityGeometry.Known(anchor.X, y)) return false;
                var faceTile = Main.tile[anchor.X, y];
                if (faceTile.nactive() && TileID.Sets.CrackedBricks[faceTile.type]) return false;
            }
            // Extend only the mouse vector to reduce input rounding. Native
            // launch speed, range, anchor and all pull remain authoritative.
            aim = body.Center + (Tangent(target, side) - body.Center) * 8f;
            return true;
        }

        private static Vector2 Tangent(Vector2 tile, int side) =>
            new Vector2(tile.X - side * (8f + 5f), tile.Y);

        // AI_007's 10px contact test is smaller than some hooks' cutting
        // boxes. Native cuts start after the first advancement. Cover the
        // outbound box through one extra advance at the far surface, plus
        // integer cursor rounding. This check does not grant attachment.
        internal bool ClearHookLane(Player body, int type, Vector2 target, bool tangent, Vector2? from = null)
        {
            Item item = body.QuickGrapple_GetItemToUse();
            if (item == null || item.IsAir || item.shoot != type || item.shootSpeed <= 0 ||
                !ContentSamples.ProjectilesByType.TryGetValue(type, out var hook)) return false;
            var origin = from ?? body.Center;
            var aim = tangent ? Tangent(target, Math.Sign(target.X - origin.X)) : target;
            float distance = Vector2.Distance(origin, aim);
            if (distance < 1f) return false;
            var delta = (aim - origin) / distance;
            var margin = new Vector2(hook.width * .5f + 1f, hook.height * .5f + 1f);
            var point = origin + item.shootSpeed * delta;
            if (tangent)
            {
                // A blocked entrance can still leave a valid hook target
                // higher up the same wall. A clean projectile lane does
                // not protect a shoulder dragged along a harmful face.
                int side = Math.Sign(target.X - origin.X);
                var top = target - new Vector2(side * (8 + body.width * .5f), 16);
                Rectangle clear = default;
                return DryBankStep(body, origin - body.Size * .5f, top - body.Size * .5f, ref clear) &&
                    ClearCutBox(point, aim + item.shootSpeed * delta, margin);
            }
            // Check narrow intervals along a diagonal, not all terrain in
            // the rectangle between the launcher and a distant catch.
            for (float d = 0; d < distance; d += item.shootSpeed)
            {
                var next = origin + (Math.Min(distance, d + item.shootSpeed) + item.shootSpeed) * delta;
                if (!ClearCutBox(point, next, margin)) return false;
                point = next;
            }
            return true;
        }

        private bool ClearCutBox(Vector2 first, Vector2 last, Vector2 margin)
        {
            Point a = (Vector2.Min(first, last) - margin).ToTileCoordinates();
            Point b = (Vector2.Max(first, last) + margin).ToTileCoordinates();
            int cells = (b.X - a.X + 1) * (b.Y - a.Y + 1);
            if (AgilityCells + cells > 1024) return false;
            AgilityCells += cells;
            for (int y = a.Y; y <= b.Y; y++)
                for (int x = a.X; x <= b.X; x++)
                {
                    if (!CompanionMobilityGeometry.Known(x, y)) return false;
                    var tile = Main.tile[x, y];
                    if (tile.active() && (Main.tileCut[tile.type] || TileID.Sets.CrackedBricks[tile.type])) return false;
                }
            return true;
        }

        // The jump has run out just below a bank. A pull from the
        // underside can complete the step only if the far lower corner
        // clears both shoulders and the real projectile lane is clean.
        private bool StepPull(Player body, in CompanionMobilitySnapshot state, int side, uint now, ref MotionSuggestion frame)
        {
            if (side == 0 || body.jump != 0 || body.velocity.Y < 0 || Math.Abs(body.velocity.X) > .1f ||
                !CanClimbPlatform(body, state) || state.HandBusy || !body.releaseUseItem) return false;
            int x = (int)((body.Center.X + side * (body.width * .5f + 1)) / 16);
            int y = (int)(body.Bottom.Y / 16);
            if (leg.lastSupportedFeetY <= 16 * y || AgilityCells >= 1024) return false;
            AgilityCells++;
            if (CompanionRouteGrid.Classify(x, y) != CompanionRouteGrid.Solid ||
                Main.tile[x, y].halfBrick() || Main.tile[x, y].slope() != 0) return false;
            int first = (int)Math.Floor((body.Top.Y - Math.Min(state.HookRange, CompanionRouteGrid.JumpRise(state))) / 16);
            for (int row = y - 1; row >= first && AgilityCells < 1024; row--)
            {
                AgilityCells++;
                byte tile = CompanionRouteGrid.Classify(x, row);
                if (tile == CompanionRouteGrid.Air) continue;
                if (tile != CompanionRouteGrid.Solid || (y - row - 1) * 16 < body.height) return false;
                // Use the far corner of this tile. Left edges are inclusive.
                // Scale exclusive edges by the largest float below one so
                // even at large world coordinates they stay inside. The native
                // cursor still rounds to pixels, covered by ClearHookLane.
                const float inside = 1f - 1f / (1 << 24);
                var aim = new Vector2(side > 0 ? (x + 1) * 16f * inside : x * 16f, (row + 1) * 16f * inside);
                int cost = 4 * (1 + (int)(Vector2.Distance(body.Center, aim) / 6f));
                if (AgilityCells + cost > 1024) return false;
                AgilityCells += cost;
                if (!CompanionMobilityGeometry.HookAnchor(body, aim, state.HookType, state.HookRange, true) ||
                    !ClearHookLane(body, state.HookType, aim, false)) return false;
                Rectangle clear = default;
                var top = new Vector2(x * 16 + 8 - body.width * .5f, (row + 1) * 16);
                if (!DryBankStep(body, body.position, top, ref clear)) return false;
                BeginStep(body, new Point(x, y), side, aim, now, ref frame);
                return true;
            }
            return false;
        }

        private void BeginStep(Player body, Point lip, int side, Vector2 aim, uint now, ref MotionSuggestion frame)
        {
            landing = lip;
            traverseGoal = leg.lastGoal;
            traverseDirection = side;
            traverseBest = body.Bottom.Y;
            traverse = Traverse.Step;
            cooling = false;
            lastGain = now;
            RequestClimb(body, aim, now, ref frame);
        }

        // A continuous face can hide a covered entrance above the jump.
        // Aim just inside the exposed corner to avoid cutting behind it.
        // The actual pull converges on the tile centre: project a line
        // through the lip as the shoulder clears the floor.
        private bool CoveredStep(Player body, in CompanionMobilitySnapshot state, int face, int row,
            int outside, out float stance, out Vector2? roof)
        {
            stance = 0;
            roof = null;
            if (leg.hanging || !leg.equipmentTravel || state.HandBusy || !body.releaseUseItem ||
                state.DashActive || body.IsRidingTracks || Main.tile[face, row].halfBrick() ||
                Main.tile[face, row].slope() != 0) return false;
            // Only a body-height slot needs this close turn. Leave
            // larger approaches to the ordinary wall and relay probes.
            int ceiling = row - 1 - (body.height + 15) / 16;
            for (int y = row - 1; y >= ceiling && AgilityCells < 1024; y--)
            {
                AgilityCells++;
                byte cell = CompanionRouteGrid.Classify(face, y);
                if (cell == CompanionRouteGrid.Air) continue;
                float opening = (row - y - 1) * 16;
                if (cell != CompanionRouteGrid.Solid || opening <= body.height ||
                    Main.tile[face, y].halfBrick() || Main.tile[face, y].slope() != 0) return false;
                float edge = face * 16 + 8 + outside * 8;
                var aim = new Vector2(edge - outside * .5f, (y + 1) * 16 - 1);
                float rise = body.Center.Y - (y * 16 + 8);
                float offset = rise * (8 + body.width * .5f) / (8 + opening - body.height * .5f) - 8;
                stance = edge + outside * offset;
                if (Math.Abs(stance - body.Center.X) > RouteGoalShift || offset < body.width * .5f ||
                    rise > state.HookRange || rise > (25 + body.extraFall) * 16) return false;
                // Recheck the real departure, not just the ideal rest point.
                var origin = Math.Abs(stance - body.Center.X) <= .9f ? body.Center : new Vector2(stance, body.Center.Y);
                // Vanilla advances in whole pulls. A thin opening can be
                // crossed in a single tick without ever entering the gap.
                var grip = new Vector2(face * 16 + 8, y * 16 + 8);
                var pull = Vector2.Normalize(grip - origin) * PullSpeed(state.HookType);
                var crossing = origin + pull * (float)Math.Ceiling((body.Bottom.Y - row * 16) / -pull.Y);
                float shoulder = (crossing.X - edge) * outside - body.width * .5f;
                if (crossing.Y - body.height * .5f <= (y + 1) * 16 || shoulder >= 0 ||
                    shoulder - pull.X * outside < 0) return false;
                int width = (int)Math.Ceiling(Math.Abs(origin.X - edge) + body.width * .5f);
                int height = (int)Math.Ceiling(body.Bottom.Y - (y + 1) * 16);
                int cells = (width / 16 + 2) * (height / 16 + 2) +
                    4 * (1 + (int)(Vector2.Distance(origin, aim) / 6f));
                if (AgilityCells + cells > 1024) return false;
                AgilityCells += cells;
                var top = new Vector2(outside > 0 ? edge : edge - width, (y + 1) * 16);
                var start = origin - body.Size * .5f;
                var goal = CompanionNativeContact.TopLeft(body, leg.lastGoal);
                var turn = new Vector2(edge + outside * body.width * .5f - body.width * .5f, goal.Y);
                Rectangle clear = default;
                if (!ClearHookLane(body, state.HookType, aim, false, origin) ||
                    !CompanionMobilityGeometry.TransportSpace(top, width, height) ||
                    !ExitStrip(body, turn, goal, true) || !DryBankStep(body, body.position, start, ref clear) ||
                    !DryBankStep(body, start, new Vector2(goal.X, top.Y), ref clear) ||
                    !CompanionMobilityGeometry.HookAnchorAt(body, origin, aim, state.HookType, state.HookRange, true)) return false;
                roof = aim;
                return true;
            }
            return false;
        }

        private bool StartClimb(Player body, CompanionMobilityState native, uint now, ref MotionSuggestion frame)
        {
            var state = native.Observed;
            if (state.HandBusy || body.noItems || body.cursed || !body.releaseUseItem ||
                state.GrappleAttached || state.GrappleInFlight || Math.Abs(body.velocity.X) > .1f || HookPull.At == null) return false;
            if (traverse == Traverse.Platform)
            {
                if (!CanClimbPlatform(body, state)) return false;
                // A centred stance may straddle two hookable tiles. Pulling
                // towards the tile by the wall can clip the shoulder. Try
                // the other actual contact, with the same complete sweep.
                int left = (int)Math.Floor(body.Left.X / 16f);
                int right = (int)Math.Ceiling(body.Right.X / 16f) - 1;
                for (int i = -1; i <= right - left; i++)
                {
                    int column = i < 0 ? landing.X : left + i;
                    if (i >= 0 && (column == landing.X ||
                        CompanionRouteGrid.Classify(column, landing.Y) != CompanionRouteGrid.Platform)) continue;
                    var target = new Vector2(column * 16 + 8, landing.Y * 16 + 8);
                    if (!CompanionMobilityGeometry.HookAnchor(body, target, state.HookType, state.HookRange, swept: true) ||
                        !ClearHookLane(body, state.HookType, target, false)) continue;
                    landing.X = column;
                    RequestClimb(body, target, now, ref frame);
                    return true;
                }
                return false;
            }
            int side = traverseDirection;
            int x = (int)((body.Center.X + side * (body.width * .5f + 4f)) / 16f);
            float range = state.HookRange;
            if (!leg.supported)
            {
                // The hook's range is tested relative to the moving body.
                // Reserve the fall during its outbound flight and prefer a
                // nearer catch while the previous jump is coasting.
                var item = body.QuickGrapple_GetItemToUse();
                if (item == null || item.IsAir || item.shootSpeed <= 0) return false;
                float gravity = Math.Max(.05f, state.Gravity);
                float ticks = (float)Math.Sqrt(2f * 32f / gravity);
                float flight = (body.Center.Y - landing.Y * 16f) / item.shootSpeed;
                if (traverse != Traverse.Relay || body.velocity.Y + .5f * gravity * flight > 0)
                    range = Math.Min(range - 32, (float)Math.Floor(item.shootSpeed * ticks));
            }
            int first = (int)Math.Ceiling((body.Center.Y - range + 8f) / 16f);
            int last = (int)Math.Floor((body.Center.Y - WallHookRise - 8f) / 16f);
            if (traverse == Traverse.Relay)
            {
                // Use the lower reachable contact while rising into a shaft.
                // Keep the last shot inside the face: the actual grapple
                // can travel past the aimed tile before testing the wall.
                int near = landing.Y + 2;
                int link = landing.Y + (int)((state.HookRange - 2 * WallHookRise) / 16);
                first = first <= near ? near : Math.Max(first, Math.Min(last, link));
            }
            for (int y = Math.Max(first, last - 32); y <= last; y++)
            {
                AgilityCells++;
                byte cell = CompanionRouteGrid.Classify(x, y);
                if (cell == CompanionRouteGrid.Unknown) return false;
                if (cell != CompanionRouteGrid.Solid) continue;
                var anchor = new Vector2(x * 16 + 8, y * 16 + 8);
                int cost = 6 * (last - y + 9);
                if (AgilityCells + cost > 1024) return false;
                AgilityCells += cost;
                if (!WallHookAim(body, anchor, state.HookType, state.HookRange, out _) ||
                    !ClearHookLane(body, state.HookType, anchor, true)) return false;
                RequestClimb(body, anchor, now, ref frame);
                frame.ClimbWall = true;
                return true;
            }
            return false;
        }

        private void RequestClimb(Player body, Vector2 anchor, uint now, ref MotionSuggestion frame)
        {
            frame.Move = 0;
            frame.Activation = CompanionMovementActivation.Hook;
            frame.WorldX = anchor.X;
            frame.WorldY = anchor.Y;
            frame.Sequence = climbShot = leg.nextSequence;
            hookOrigin = body.Center.Y;
            hookLaunchX = body.Center.X;
            hookFired = now;
        }

        // Only our own climbing receipt can delay the rescue controller.
        // A missed anchor, an interrupted hand or changed intent hands the
        // live projectile back to the normal safe-release path immediately.
        internal bool FollowClimb(Player body, CompanionMobilityState native, uint now, ref MotionSuggestion frame,
            out Vector2? nextDeck)
        {
            nextDeck = null;
            if (climbShot == 0) return false;
            if (climbRelease != 0)
            {
                if (native.Action != CompanionMovementActivation.ReleaseHook || native.Sequence != climbRelease ||
                    native.Result != CompanionMobilityResult.Completed) MissedTraverse(now);
                else
                {
                    climbRelease = climbShot = 0;
                    lastGain = now;
                    // This receipt only confirms detachment. A wing can
                    // replace a free wall climb, but it may not fly towards
                    // a lower owner before the routed platform is reached.
                    if (CanFly(body, native) && native.Observed.WingTime > 0f)
                    {
                        if (traverse != Traverse.Platform) ResetAgility();
                        else if (!leg.supported && leg.routed &&
                            Vector2.DistanceSquared(leg.lastGoal, traverseGoal) <= RouteGoalShift * RouteGoalShift)
                        {
                            float y = landing.Y * 16;
                            float rise = body.Bottom.Y - y;
                            // The pull may have taken a shoulder outside
                            // the shaft. Test the known launch column up
                            // to the deck, then ContinueWingLift checks
                            // the actual return sweep before moving.
                            var aligned = new Vector2(hookLaunchX - body.width * .5f, body.position.Y);
                            if (rise > 0 && WingLiftRows(native.Observed, native.Observed.WingTime, grounded: false) * 16 >= rise &&
                                CompanionRouteGrid.Classify((int)(hookLaunchX / 16), landing.Y) == CompanionRouteGrid.Platform &&
                                ExitStrip(body, aligned - new Vector2(0, rise), aligned, false))
                                nextDeck = new Vector2(hookLaunchX, y);
                            else if (rise > 0) MissedTraverse(now);
                        }
                    }
                }
                return false;
            }
            if (native.Action != CompanionMovementActivation.Hook || native.Sequence != climbShot ||
                native.Result == CompanionMobilityResult.Rejected || !native.LiveHook(body) || !native.SourceCurrent(body) ||
                !LandingPresent() || now - hookFired > 105 ||
                Vector2.DistanceSquared(leg.lastGoal, traverseGoal) > RouteGoalShift * RouteGoalShift ||
                CompanionZoneMotion.Enters(body, body.position, new Vector2(body.position.X, native.Target.Y - body.height * .5f)))
            {
                MissedTraverse(now);
                return false;
            }
            if (native.Observed.GrappleInFlight || native.Result == CompanionMobilityResult.Started) return true;
            if (native.Result != CompanionMobilityResult.Completed || !native.ReachedHookAnchor(body) ||
                !native.OwnsAttachedHooks(body, out bool directional) || directional)
            {
                MissedTraverse(now);
                return false;
            }
            // Keep the genuine upward impulse for the last ledge; the first
            // contact alone proves neither a height gain nor safe release.
            // Keep room to coast before the head reaches a platform. Its
            // tile-centred pull can otherwise pin a 20px body against the
            // solid side of a two-tile opening. Wall climbs keep their lip.
            float releaseGap = traverse == Traverse.Platform ? 80f : 48f;
            if (!body.releaseJump || (traverse == Traverse.Step
                ? body.Bottom.Y >= landing.Y * 16f || body.velocity.Y >= 0
                : hookOrigin - body.Center.Y < 24f || body.Center.Y - native.Hook.Center.Y > releaseGap)) return true;
            HookPull.At(body, body.Center, out _, out float vx, out float vy);
            if (!PreviewRelease(body, native.Observed, new Vector2(vx, vy), false, preferToward: true,
                record: false, supportX: null, ledge: null, guardContact: traverse == Traverse.Step))
            {
                // An early release can overshoot the crest. Retry only
                // while the attached pull is closing the vertical gap.
                if (traverse == Traverse.Overhang && body.velocity.Y < -1f && body.Center.Y > native.Hook.Center.Y) return true;
                MissedTraverse(now);
                return false;
            }
            // Only a neutral or reverse arc may fit the narrow step.
            // Keep the safe steering before another preview replaces it.
            if (traverse == Traverse.Step) traverseDirection = previewDirection;
            frame.Activation = CompanionMovementActivation.ReleaseHook;
            frame.Sequence = climbRelease = leg.nextSequence;
            return true;
        }
    }
}
