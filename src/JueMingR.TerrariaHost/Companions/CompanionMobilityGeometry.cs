using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    // Projectiles are mutable and their slots can be reused before contact.
    // Keep only the identities and transforms of the chosen pair. Actual
    // collision and exit coordinates must follow the live body and velocity.
    internal sealed class CompanionPortalPair
    {
        internal readonly int Owner, Side;
        private readonly ProjectileKey entryId, exitId;
        private readonly Vector2 entry, exit;
        private readonly float entryAngle, exitAngle;

        internal CompanionPortalPair(Projectile from, Projectile to)
        {
            Owner = from.owner;
            Side = (int)from.ai[1];
            entryId = from.key;
            exitId = to.key;
            entry = from.Center;
            exit = to.Center;
            entryAngle = from.ai[0];
            exitAngle = to.ai[0];
        }

        internal bool Matches(Projectile from, Projectile to) => entryId.Equals(from.key) && exitId.Equals(to.key) &&
            entry == from.Center && exit == to.Center && entryAngle == from.ai[0] && exitAngle == to.ai[0];
    }

    internal static class CompanionMobilityGeometry
    {
        private enum RodPosition { Clear, FootprintBlocked, Unknown, Unreachable }
        private delegate void PortalEdges(Vector2 position, float angle, out Vector2 start, out Vector2 end);
        private delegate Vector2 PortalOut(Vector2 size, Vector2 point, float angle, out int dx, out int dy);

        private static readonly AccessTools.FieldRef<int[,]> portals = AccessTools.StaticFieldRefAccess<int[,]>(AccessTools.Field(typeof(PortalHelper), "FoundPortals"));
        private static readonly AccessTools.FieldRef<bool> anyPortal = AccessTools.StaticFieldRefAccess<bool>(AccessTools.Field(typeof(PortalHelper), "anyPortalAtAll"));
        private static readonly AccessTools.FieldRef<int[]> portalCooldown = AccessTools.StaticFieldRefAccess<int[]>(AccessTools.Field(typeof(PortalHelper), "PortalCooldownForPlayers"));
        private static readonly PortalEdges portalEdges = AccessTools.MethodDelegate<PortalEdges>(AccessTools.Method(typeof(PortalHelper), "GetPortalEdges"));
        private static readonly PortalOut portalOut = AccessTools.MethodDelegate<PortalOut>(AccessTools.Method(typeof(PortalHelper), "GetPortalOutingPoint"));

        internal static bool HasActivePortal => anyPortal();

        internal static bool MayReachPylon(Rectangle tileArea)
        {
            var pylons = Main.PylonSystem?.Pylons;
            if (pylons == null || pylons.Count == 0) return false;
            if (pylons.Count > 24) return true;
            TileReachCheckSettings.Pylons.GetRanges(out int x, out int y);
            tileArea.Inflate(x + 1, y + 1);
            foreach (var pylon in pylons)
                if (tileArea.Intersects(new Rectangle(pylon.PositionInTiles.X, pylon.PositionInTiles.Y, 3, 4))) return true;
            return false;
        }

        internal static bool Known(int x, int y) => Main.tile != null && x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY &&
            (Main.netMode != 1 || Main.sectionManager != null && Main.sectionManager.TileLoaded(x, y)) &&
            Main.tile[x, y] != null && !CompanionPendingSteps.Contains(x, y);

        internal static bool KnownBox(Vector2 start, Vector2 end)
            => !FirstUnknownTile(start, end).HasValue;

        internal static Point? FirstUnknownTile(Vector2 start, Vector2 end)
        {
            Point first = start.ToTileCoordinates(), last = end.ToTileCoordinates();
            for (int y = first.Y; y <= last.Y; y++)
                for (int x = first.X; x <= last.X; x++)
                    if (!Known(x, y)) return new Point(x, y);
            return null;
        }

        internal static bool ClearBody(Vector2 position, int width, int height, int margin = 0)
            => BodyFits(position, width, height, margin) && !TouchesLava(position, width, height) && !TouchesShimmer(position, width, height);

        internal static bool BodyFits(Vector2 position, int width, int height, int margin = 0)
        {
            var border = new Vector2(margin);
            Vector2 end = position + new Vector2(width, height);
            return KnownBox(position - border, end + border) && !Collision.SolidCollision(position, width, height);
        }

        internal static bool TouchesLava(Vector2 position, int width, int height) => Collision.LavaCollision(position, width, height);

        internal static bool TouchesShimmer(Vector2 position, int width, int height)
        {
            Point first = position.ToTileCoordinates(), last = (position + new Vector2(width, height)).ToTileCoordinates();
            for (int y = first.Y; y <= last.Y; y++)
                for (int x = first.X; x <= last.X; x++)
                    if (Main.tile[x, y].liquid > 0 && Main.tile[x, y].shimmer()) return true;
            return false;
        }

        private static bool Anchor(Tile tile, int type) => tile.nactive() && !TileID.Sets.CrackedBricks[tile.type] &&
            (type == ProjectileID.TrackHook ? tile.type == TileID.MinecartTrack :
            Main.tileSolid[tile.type] || tile.type == TileID.MinecartTrack || type == 865 &&
            (TileID.Sets.IsATreeTrunk[tile.type] || tile.type == 323));

        internal static bool HookAnchor(Player body, Vector2 target, int type, float range, bool swept) =>
            HookAnchorAt(body, body.Center, target, type, range, swept);

        internal static bool HookAnchorAt(Player body, Vector2 center, Vector2 target, int type, float range, bool swept)
        {
            var anchor = target.ToTileCoordinates();
            float distance = Vector2.Distance(center, target);
            if (distance < 8f || distance > range || !Known(anchor.X, anchor.Y) || !Anchor(Main.tile[anchor.X, anchor.Y], type) ||
                body.IsBlacklistedForGrappling(anchor)) return false;
            if (!swept) return true;

            // Hook first contact can differ from a center-to-center ray. Test
            // the projectile footprint and the larger body stopping at the
            // selected surface. Terrarian projectiles still decide attachment.
            for (float d = 0; d < distance; d += 6f)
                if (!HookSweepStep(body, center, target, type, distance, d)) return false;
            return true;
        }

        internal static bool HookSweepStep(Player body, Vector2 center, Vector2 target, int type, float distance, float travel)
        {
            var anchor = target.ToTileCoordinates();
            Vector2 delta = (target - center) / distance;
            var halfSize = body.Size * .5f;
            float bodyDistance = distance - 8f - Math.Abs(delta.X) * halfSize.X - Math.Abs(delta.Y) * halfSize.Y;
            var point = center + delta * travel;
            var first = (point - new Vector2(5f)).ToTileCoordinates();
            // AI_007's overlap test is strict at the far edges. A hook
            // touching the next cell boundary cannot latch to it yet.
            var last = (point + new Vector2(4.999f)).ToTileCoordinates();
            for (int y = first.Y; y <= last.Y; y++)
                for (int x = first.X; x <= last.X; x++)
                {
                    if (!Known(x, y)) return false;
                    var tile = Main.tile[x, y];
                    if (tile.nactive() && TileID.Sets.CrackedBricks[tile.type] ||
                        (x != anchor.X || y != anchor.Y) && Anchor(tile, type)) return false;
                }
            // The occupied starting pose can retain fractional native
            // floor overlap. From the first movement sample, require clearance.
            if (CompanionZoneMotion.Enabled && bodyDistance > 0 && CompanionZoneMotion.Enters(body,
                center + delta * Math.Min(travel, bodyDistance) - halfSize,
                center + delta * Math.Min(travel + 6f, bodyDistance) - halfSize)) return false;
            return travel <= 0 || travel > bodyDistance || ClearBody(point - halfSize, body.width, body.height);
        }

        internal static bool TransportSpace(Vector2 position, int width, int height, int margin = 0)
        {
            if (CompanionZoneMotion.Enabled && CompanionZones.Current.Intersects(
                (int)Math.Floor(position.X / 16f), (int)Math.Floor(position.Y / 16f),
                (int)Math.Ceiling((position.X + width) / 16f) - 1,
                (int)Math.Ceiling((position.Y + height) / 16f) - 1, ZoneKind.Move)) return false;
            return ClearBody(position, width, height, margin);
        }

        // Share the exact release window with Ride. A stationary airborne
        // rendezvous tolerates slightly more height above its moving target.
        // A bank or ground destination keeps the tighter clearance.
        internal static bool HoverHeightAligned(float gap, bool followInAir) =>
            gap >= -8f && (followInAir ? gap < 12f : gap <= 8f);

        // Admit only a stationary, self-sustaining hover here. A jump apex,
        // a powered glide and an ordinary supported arrival stay separate.
        internal static bool StableHoverNear(Player body, Vector2 feet, bool followInAir = false)
        {
            if (!body.mount.Active || body.gravDir != 1f || body.wet || body.shimmering ||
                body.pulley || body.grappling[0] >= 0 || body.CCed || body.tongued || body.isLockedToATile ||
                Math.Abs(body.velocity.X) > .01f || Math.Abs(body.velocity.Y) > .01f) return false;
            Vector2 gap = feet - body.Bottom;
            if (Math.Abs(gap.X) > 24f || !HoverHeightAligned(gap.Y, followInAir) ||
                !CompanionMobilityState.CanSustainHover(body.mount) || !CompanionZones.Current.Ready) return false;

            // The higher horizontal strip and the lower body's column omit
            // the unused corner at a bank. Ground and fishing goals keep the
            // bank as a boundary. Between airborne poses a one-way top can
            // arrest a descent, but cannot obstruct a horizontal hover.
            Vector2 target = CompanionNativeContact.TopLeft(body, feet);
            if (CompanionZoneMotion.Enabled && CompanionZoneMotion.Swept(body, body.position, target)) return false;
            Vector2 upper = Vector2.Min(body.position, target);
            int width = body.width + (int)Math.Ceiling(Math.Abs(gap.X));
            if (!HoverSpace(upper, width, body.height, followInAir)) return false;
            if (gap.Y == 0f) return true;
            var lower = gap.Y > 0f ? target : body.position;
            if (!HoverSpace(lower, body.width, body.height, followInAir)) return false;
            if (!followInAir || gap.Y < 0f) return true;
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, body.stairFall);
            return contact.IgnorePlatforms || CompanionNativeContact.TryMove(body, new Vector2(target.X, body.position.Y),
                new Vector2(0, gap.Y), contact, false, out var descent) && descent.Position.Y >= target.Y;
        }

        private static bool HoverSpace(Vector2 top, int width, int height, bool followInAir) =>
            KnownBox(top, top + new Vector2(width, height)) &&
            !Collision.SolidCollision(top, width, height, acceptTopSurfaces: !followInAir) &&
            !TouchesLava(top, width, height) && !TouchesShimmer(top, width, height);

        internal static bool MountFits(Player body, int type)
        {
            var data = CompanionMobilityState.MountData(type);
            if (data == null || type == MountID.Bee && body.wet) return false;
            var size = CompanionMobilityState.MountSize(body, body.Size, data);
            var start = body.Bottom - new Vector2(size.X * .5f, size.Y);
            // SetMount anchors at the current feet. CanFitInSpaceWithSize
            // tests the next pose. Protect both and the corners in between.
            using (CompanionCollisionScope.Save())
                return TransportSpace(Vector2.Min(start, start + body.velocity),
                    (int)size.X + (int)Math.Ceiling(Math.Abs(body.velocity.X)),
                    (int)size.Y + (int)Math.Ceiling(Math.Abs(body.velocity.Y)), 16);
        }

        internal static bool DismountFits(Player body)
        {
            // Native expansion can shift sideways or down to fit. Check the
            // full search margin before asking it for the actual normal pose.
            var margin = new Vector2(16 + Math.Max(0, 20 - body.width), 16 + Math.Max(0, 42 - body.height));
            if (!KnownBox(body.TopLeft - margin, body.BottomRight + margin)) return false;
            using (CompanionCollisionScope.Save())
            {
                if (!Collision.TryChangingSizeFromBottomCenter(body.Hitbox, 20, 42, out var rect)) return false;
                var position = new Vector2(rect.X, rect.Y);
                return TransportSpace(position, rect.Width, rect.Height, 16) &&
                    !CompanionZoneMotion.Enters(body, body.position, position);
            }
        }

        // GrappleMovement uses slot 2, with a built-in wooden cart fallback.
        // Never substitute a different cart to bypass automatic digging,
        // track laying or the enabled super-cart's autonomous targeting.
        internal static int CartType(Player body)
        {
            var item = body.miscEquips[2];
            if (body.UsingSuperCart || item == null || item.mountType >= MountID.Count) return -1;
            int type = item.stack > 0 && item.mountType >= 0 && MountID.Sets.Cart[item.mountType] &&
                (!item.expertOnly || Main.expertMode) ? item.mountType : MountID.MinecartWood;
            return type == MountID.DiggingMoleMinecart ? -1 : type;
        }

        internal static bool TrackEntry(Player body, Vector2 target)
        {
            Point tile = target.ToTileCoordinates();
            int type = CartType(body);
            if (type < 0 || body.gravDir <= 0 || body.mount.Active || !Known(tile.X, tile.Y) ||
                !Rail(tile.X, tile.Y) || !body.IsInTileInteractionRange(tile.X, tile.Y, TileReachCheckSettings.Simple)) return false;
            var snap = target - body.Size * .5f;
            int height = body.height + Mount.GetHeightBoost(type);
            if (!Minecart.GetOnTrack(tile.X, tile.Y, ref snap, body.width, height, body.MinecartSettings)) return false;
            // The magnet first snaps the ordinary body, then SetMount adds
            // height above its feet. Check the pull and both poses together.
            var top = Vector2.Min(body.position, snap - new Vector2(0, height - body.height));
            var end = Vector2.Max(body.BottomRight, snap + body.Size);
            using (CompanionCollisionScope.Save())
                return TransportSpace(top, (int)Math.Ceiling(end.X - top.X), (int)Math.Ceiling(end.Y - top.Y), 16) &&
                    Collision.CanHitLine(body.Center, 0, 0, target, 0, 0);
        }

        internal static bool Rail(int x, int y)
        {
            if (!Known(x, y)) return false;
            var cell = Main.tile[x, y];
            return cell.nactive() && cell.type == TileID.MinecartTrack && cell.frameX >= 0 && cell.frameX < 36 &&
                !CompanionZones.Current.Intersects(x, y, x, y, ZoneKind.Interact);
        }

        internal static bool PylonAt(Player body, Vector2 target, out TeleportPylonInfo destination, Point? source)
        {
            destination = default(TeleportPylonInfo);
            var pylons = Main.PylonSystem?.Pylons;
            if (pylons == null || !NearPylon(body, source)) return false;
            Point tile = target.ToTileCoordinates();
            foreach (var info in pylons)
                if (info.PositionInTiles.X == tile.X && info.PositionInTiles.Y == tile.Y && PylonExit(body, info))
                { destination = info; return true; }
            return false;
        }

        private static bool NearPylon(Player body, Point? source)
        {
            foreach (var info in Main.PylonSystem.Pylons)
                if ((!source.HasValue || source.Value.X == info.PositionInTiles.X && source.Value.Y == info.PositionInTiles.Y) &&
                    PylonPresent(info) &&
                    body.InTileEntityInteractionRange(info.PositionInTiles.X, info.PositionInTiles.Y, 3, 4, TileReachCheckSettings.Pylons)) return true;
            return false;
        }

        internal static Vector2 PylonTopLeft(Player body, TeleportPylonInfo info) => info.PositionInTiles.ToWorldCoordinates() - new Vector2(0, body.HeightOffsetBoost);
        private static bool PylonExit(Player body, TeleportPylonInfo info) => PylonPresent(info) &&
            !CompanionZoneMotion.Occupied(body, PylonTopLeft(body, info)) &&
            ClearBody(PylonTopLeft(body, info), body.width, body.height);
        internal static bool PylonPresent(TeleportPylonInfo info)
        {
            int x = info.PositionInTiles.X, y = info.PositionInTiles.Y;
            return Known(x, y) && Main.tile[x, y].nactive() && Main.tile[x, y].type == TileID.TeleportationPylon &&
                !CompanionZones.Current.Intersects(x, y, x + 2, y + 3, ZoneKind.Interact);
        }

        internal static int[,] PortalIndex => portals();

        internal static Vector2 PortalExit(Player body, Projectile to) =>
            portalOut(body.Size, to.Center, to.ai[0], out _, out _);

        internal static bool PortalAllowed(Player body, Projectile from, Projectile to, Vector2 exit, int margin)
        {
            Point startTile = from.Center.ToTileCoordinates(), endTile = to.Center.ToTileCoordinates();
            return !float.IsNaN(exit.X) && !float.IsNaN(exit.Y) &&
                Known(startTile.X, startTile.Y) && Known(endTile.X, endTile.Y) &&
                !CompanionZones.Current.Has(startTile.X, startTile.Y, ZoneKind.Interact | ZoneKind.Move) &&
                !CompanionZones.Current.Has(endTile.X, endTile.Y, ZoneKind.Interact | ZoneKind.Move) &&
                TransportSpace(exit, body.width, body.height, margin) &&
                CompanionFacilityLanding.Safe(body, exit, PortalMomentum(body, to), portal: true);
        }

        // PortalHelper redirects speed along the exit normal and supplies
        // a small lift even for an almost horizontal/stationary crossing.
        private static Vector2 PortalMomentum(Player body, Projectile to)
        {
            portalOut(body.Size, to.Center, to.ai[0], out int dx, out int dy);
            Vector2 velocity = Vector2.Normalize(new Vector2(dx, dy)) * Math.Max(.1f, body.velocity.Length());
            if (dy == -body.gravDir && Math.Sign(velocity.Y) != -body.gravDir || Math.Abs(velocity.Y) < .1f)
                velocity.Y = -.1f * body.gravDir;
            return velocity;
        }

        internal static bool PortalPair(int[,] known, int owner, int side, out Projectile from, out Projectile to)
        {
            from = to = null;
            int first = known[owner, side], second = known[owner, 1 - side];
            if (first < 0 || second < 0 || owner >= portalCooldown().Length || portalCooldown()[owner] > 0) return false;
            from = Main.projectile[first];
            to = Main.projectile[second];
            return from.active && to.active && from.owner == owner && to.owner == owner && from.ai[1] == side && to.ai[1] == 1 - side &&
                from.type == ProjectileID.PortalGunGate && to.type == ProjectileID.PortalGunGate;
        }

        internal static bool PortalEntry(Player body, Vector2 target, CompanionPortalPair selected,
            out Vector2 start, out Vector2 end, out Vector2 exit)
        {
            start = end = exit = default(Vector2);
            if (!anyPortal() || body.mount.Active || Vector2.DistanceSquared(body.Center, target) > 96f * 96f) return false;
            var known = portals();
            // Only a direct, target-only action needs a lookup at dispatch.
            // A routed action never switches to another owner's paired gate.
            int owners = selected == null ? known.GetLength(0) : selected.Owner + 1;
            int sides = selected == null ? 2 : selected.Side + 1;
            for (int owner = selected?.Owner ?? 0; owner < owners; owner++)
                for (int side = selected?.Side ?? 0; side < sides; side++)
                {
                    if (!PortalPair(known, owner, side, out var from, out var to) || from.Center != target) continue;
                    if (selected != null && !selected.Matches(from, to)) return false;
                    portalEdges(from.Center, from.ai[0], out start, out end);
                    float collision = 0f;
                    if (!Collision.CheckAABBvLineCollision(body.position + body.velocity, body.Size, start, end, 2f, ref collision)) continue;
                    exit = portalOut(body.Size, to.Center, to.ai[0], out int dx, out int dy) +
                        Vector2.Normalize(new Vector2(dx, dy)) * body.Hitbox.Distance(from.Center);
                    return PortalAllowed(body, from, to, exit, 18);
                }
            return false;
        }

        internal static bool RodAim(Player body, Vector2 bottom, bool correct, out Vector2 aim)
        {
            aim = default(Vector2);
            if (float.IsNaN(bottom.X) || float.IsNaN(bottom.Y) || float.IsInfinity(bottom.X) || float.IsInfinity(bottom.Y)) return false;
            Vector2 original = bottom - new Vector2(body.width / 2, body.height);
            int limit = correct ? 5 : 0;
            // A correction stays in the route's immediate landing area. Each
            // pixel target is validated after the real Integer mouse rounding.
            for (int r = 0; r <= limit; r++)
                for (int y = -r; y <= r; y++)
                    for (int x = -r; x <= r; x++)
                    {
                        if (Math.Max(Math.Abs(x), Math.Abs(y)) != r) continue;
                        var position = original + new Vector2(x * 8, y * 8);
                        aim = position + new Vector2(body.width / 2, body.gravDir > 0 ? body.height : 0);
                        var pixel = aim - Main.screenPosition;
                        position.X = (int)pixel.X + Main.screenPosition.X - body.width / 2;
                        position.Y = body.gravDir > 0 ? (int)pixel.Y + Main.screenPosition.Y - body.height :
                            Main.screenPosition.Y + Main.screenHeight - (int)(Main.screenHeight - pixel.Y);
                        var result = RodDestination(body, position);
                        if (result == RodPosition.Clear) return true;
                        // A collision correction stays inside this known
                        // destination area. A missing section or a native wall
                        // veto cannot be converted into an adjacent guess.
                        if (r == 0 && result != RodPosition.FootprintBlocked) return false;
                        if (r != 0 && result == RodPosition.Unreachable) return false;
                    }
            return false;
        }

        // Inside the actor's native input scope, derive the same top left
        // as Player.ItemCheck_UseTeleportRod, including integer mouse
        // rounding, inverted gravity and vanilla's final reach clamp.
        internal static bool ManualRodDestination(Player body)
        {
            var position=new Vector2(Main.mouseX+Main.screenPosition.X-body.width/2,
                body.gravDir==1f ? Main.mouseY+Main.screenPosition.Y-body.height :
                Main.screenPosition.Y+Main.screenHeight-Main.mouseY);
            body.LimitPointToPlayerReachableArea(ref position);
            return RodDestination(body, position)==RodPosition.Clear;
        }

        private static RodPosition RodDestination(Player body, Vector2 point)
        {
            if (CompanionZoneMotion.Occupied(body, point)) return RodPosition.FootprintBlocked;
            if (point.X <= 50 || point.Y <= 50 || point.X >= Main.maxTilesX * 16f - 50 || point.Y >= Main.maxTilesY * 16f - 50) return RodPosition.Unreachable;
            Vector2 limited = point;
            body.LimitPointToPlayerReachableArea(ref limited);
            if (Vector2.DistanceSquared(point, limited) > .0001f) return RodPosition.Unreachable;
            if (!KnownBox(point - new Vector2(16), point + body.Size + new Vector2(16))) return RodPosition.Unknown;
            Point tile = point.ToTileCoordinates();
            if (!NPC.downedPlantBoss && Main.tile[tile.X, tile.Y].wall == 87 && (Main.remixWorld || tile.Y > Main.worldSurface)) return RodPosition.Unreachable;
            if (!ClearBody(point, body.width, body.height)) return RodPosition.FootprintBlocked;
            Point from = body.Center.ToTileCoordinates(), to = (point + new Vector2(body.width / 2, body.height / 2)).ToTileCoordinates();
            int steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
            // Terraria's wall query reads neighboring cells during each line
            // step. Validate their loaded section before calling the native ray.
            for (int step = 0; step <= steps; step++)
            {
                int x = from.X + (steps == 0 ? 0 : (to.X - from.X) * step / steps);
                int y = from.Y + (steps == 0 ? 0 : (to.Y - from.Y) * step / steps);
                if (!KnownBox(new Vector2((x - 2) * 16, (y - 2) * 16), new Vector2((x + 2) * 16, (y + 2) * 16))) return RodPosition.Unknown;
            }
            return Collision.AnyWallOfTypeOnLine(from.X, from.Y, to.X, to.Y, 350) ? RodPosition.Unreachable : RodPosition.Clear;
        }
    }
}
