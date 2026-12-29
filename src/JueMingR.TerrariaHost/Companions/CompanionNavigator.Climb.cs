using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private int climbShot, climbRelease;
        private float hookOrigin, hookLaunchX;
        private uint hookFired;
        private int overheadShot;
        private uint overheadAt;
        private float overheadOrigin;

        private static bool CanClimbPlatform(Player body, in CompanionMobilitySnapshot state) =>
            HookPull.At != null && state.HookRange > 0 && !body.noItems && !body.cursed && !body.mount.Active &&
            body.gravDir == 1f && !state.Wet && !state.Pulley && !state.GrappleAttached && !state.GrappleInFlight &&
            state.HookType != 935 && state.HookType != 446 && state.HookType != 652 && state.HookType != 865 &&
            state.HookType != ProjectileID.TrackHook;

        // A real overhead ledge can be the only contact inside a narrow
        // shaft. Probe the target row and its lip, never fire at the owner
        // or manufacture an anchor. The host still owns hand arbitration,
        // source validation and the native projectile.
        private bool TryOverheadHook(Player body, CompanionMobilityState native, float dx, float rise,
            bool wings, ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            uint now = Main.GameUpdateCount;
            if (!supported || committed || wings || state.HookRange <= 0 || body.mount.Active || state.Wet ||
                state.Pulley || body.gravDir != 1 || state.GrappleAttached || state.GrappleInFlight ||
                body.noItems || body.cursed || native.AwaitingEquipmentObservation || HookPull.At == null ||
                route != null || routeMissing.HasValue || missingContact.HasValue || native.Result == CompanionMobilityResult.Started ||
                Math.Abs(body.velocity.X) > .1f || Math.Abs(dx) > 32f ||
                rise < LiftHeight || rise < CompanionRouteGrid.JumpRise(state) ||
                rise > state.HookRange + body.height || CompanionZoneMotion.AtFeet(body, lastGoal) ||
                overheadShot != 0 && now - overheadAt < RouteAbandonFrames && retryHookAt != now) return false;
            int x = (int)(lastGoal.X / 16f), y = (int)Math.Round(lastGoal.Y / 16f);
            for (int row = y; row <= y + 1; row++)
            {
                AgilityCells++;
                if (!CompanionMobilityGeometry.Known(x, row)) return false;
                if (!Main.tile[x, row].nactive() || !Main.tileSolid[Main.tile[x, row].type] ||
                    Main.tileSolidTop[Main.tile[x, row].type]) continue;
                var anchor = new Vector2(x * 16 + 8, row * 16 + 8);
                if (!CompanionMobilityGeometry.HookAnchor(body, anchor, state.HookType, state.HookRange, swept: true)) return false;
                ClearProgram();
                frame.Activation = CompanionMovementActivation.Hook;
                frame.ActionId = pendingAction = ++actionId;
                frame.Sequence = overheadShot = ++sequence;
                frame.WorldX = anchor.X;
                frame.WorldY = anchor.Y;
                overheadAt = now;
                overheadOrigin = body.Center.Y;
                return true;
            }
            return false;
        }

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
            if (gap < 0f || gap > 2f || climb < 48f || climb > range - 16f ||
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
            aim = body.Center + (new Vector2(face - side * 5f, target.Y) - body.Center) * 8f;
            return true;
        }

        private bool StartClimb(Player body, CompanionMobilityState native, uint now, ref CompanionMobilityFrame frame)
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
                    if (!CompanionMobilityGeometry.HookAnchor(body, target, state.HookType, state.HookRange, swept: true)) continue;
                    landing.X = column;
                    RequestClimb(body, target, now, ref frame);
                    return true;
                }
                return false;
            }
            int side = traverseDirection;
            int x = (int)((body.Center.X + side * (body.width * .5f + 4f)) / 16f);
            float range = state.HookRange;
            if (!supported)
            {
                // The hook's range is tested relative to the moving body.
                // Reserve the fall during its outbound flight and prefer a
                // nearer catch while the previous jump is coasting.
                var item = body.QuickGrapple_GetItemToUse();
                if (item == null || item.IsAir || item.shootSpeed <= 0) return false;
                float gravity = Math.Max(.05f, state.Gravity);
                float ticks = (float)Math.Sqrt(2f * 32f / gravity);
                range = Math.Min(range - 32, (float)Math.Floor(item.shootSpeed * ticks));
            }
            int first = (int)Math.Ceiling((body.Center.Y - range + 8f) / 16f);
            int last = (int)Math.Floor((body.Center.Y - 56f) / 16f);
            for (int y = Math.Max(first, last - 32); y <= last; y++)
            {
                AgilityCells++;
                byte cell = CompanionRouteGrid.Classify(x, y);
                if (cell == CompanionRouteGrid.Unknown) return false;
                if (cell != CompanionRouteGrid.Solid) continue;
                var anchor = new Vector2(x * 16 + 8, y * 16 + 8);
                AgilityCells += 6 * (last - y + 9);
                if (!WallHookAim(body, anchor, state.HookType, state.HookRange, out _)) return false;
                RequestClimb(body, anchor, now, ref frame);
                frame.ClimbWall = true;
                return true;
            }
            return false;
        }

        private void RequestClimb(Player body, Vector2 anchor, uint now, ref CompanionMobilityFrame frame)
        {
            frame.Move = 0;
            frame.Activation = CompanionMovementActivation.Hook;
            frame.WorldX = anchor.X;
            frame.WorldY = anchor.Y;
            frame.Sequence = climbShot = ++sequence;
            hookOrigin = body.Center.Y;
            hookLaunchX = body.Center.X;
            hookFired = now;
        }

        // Only our own climbing receipt can delay the rescue controller.
        // A missed anchor, an interrupted hand or changed intent hands the
        // live projectile back to the normal safe-release path immediately.
        private bool FollowClimb(Player body, CompanionMobilityState native, uint now, ref CompanionMobilityFrame frame)
        {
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
                        else if (!supported && route != null &&
                            Vector2.DistanceSquared(lastGoal, traverseGoal) <= RouteGoalShift * RouteGoalShift)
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
                                BeginLift(body, native.Observed, lastGoal, new Vector2(hookLaunchX, y), -1);
                            else if (rise > 0) MissedTraverse(now);
                        }
                    }
                }
                return false;
            }
            if (native.Action != CompanionMovementActivation.Hook || native.Sequence != climbShot ||
                native.Result == CompanionMobilityResult.Rejected || !native.LiveHook(body) || !native.SourceCurrent(body) ||
                !LandingPresent() || now - hookFired > 105 ||
                Vector2.DistanceSquared(lastGoal, traverseGoal) > RouteGoalShift * RouteGoalShift ||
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
            if (hookOrigin - body.Center.Y < 24f || body.Center.Y - native.Hook.Center.Y > releaseGap || !body.releaseJump) return true;
            HookPull.At(body, body.Center, out _, out float vx, out float vy);
            if (!SafeRelease(body, native.Observed, new Vector2(vx, vy), false, preferToward: true))
            {
                MissedTraverse(now);
                return false;
            }
            frame.Activation = CompanionMovementActivation.ReleaseHook;
            frame.Sequence = climbRelease = ++sequence;
            return true;
        }
    }
}
