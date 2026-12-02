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
            (Main.netMode != 1 || Main.sectionManager != null && Main.sectionManager.TileLoaded(x, y)) && Main.tile[x, y] != null;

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
            return travel <= 0 || travel > bodyDistance || ClearBody(point - halfSize, body.width, body.height);
        }

        internal static bool TrackEntry(Player body, Vector2 target)
        {
            Point tile = target.ToTileCoordinates();
            return body.gravDir > 0 && !body.mount.Active && Known(tile.X, tile.Y) &&
                Main.tile[tile.X, tile.Y].nactive() && Main.tile[tile.X, tile.Y].type == TileID.MinecartTrack &&
                body.IsInTileInteractionRange(tile.X, tile.Y, TileReachCheckSettings.Simple) &&
                KnownBox(Vector2.Min(body.Center, target) - new Vector2(16), Vector2.Max(body.Center, target) + new Vector2(16)) &&
                Collision.CanHitLine(body.Center, 0, 0, target, 0, 0);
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

        private static Vector2 PylonTopLeft(Player body, TeleportPylonInfo info) => info.PositionInTiles.ToWorldCoordinates() - new Vector2(0, body.HeightOffsetBoost);
        private static bool PylonExit(Player body, TeleportPylonInfo info) => PylonPresent(info) &&
            ClearBody(PylonTopLeft(body, info), body.width, body.height);
        private static bool PylonPresent(TeleportPylonInfo info)
        {
            int x = info.PositionInTiles.X, y = info.PositionInTiles.Y;
            return Known(x, y) && Main.tile[x, y].nactive() && Main.tile[x, y].type == TileID.TeleportationPylon;
        }

        internal static void ReadPylonLinks(Player body, NavigationBudget budget, List<NavigationTransition> links,
            Point? source, Point? destination)
        {
            var pylons = Main.PylonSystem?.Pylons;
            if (pylons == null || pylons.Count < 2 || !budget.TryExpand(pylons.Count)) return;
            // A registered exit can feed another walking/flying segment.
            // The original request still owns biome/boss/NPC admission.
            // Charge once for each registration, so a full list does not
            // repeatedly stop part-way through its Cartesian pairs.
            foreach (var exit in pylons)
            {
                var exitTile = new Point(exit.PositionInTiles.X, exit.PositionInTiles.Y);
                if (destination.HasValue && destination.Value != exitTile) continue;
                Vector2 end = PylonTopLeft(body, exit) + new Vector2(body.width * .5f, body.gravDir > 0 ? body.height : 0);
                bool exitKnown = Known(exitTile.X, exitTile.Y);
                if (exitKnown && !PylonPresent(exit)) continue;
                // The exit has a different native footprint for every
                // lawful graph stance. The actual PylonAt check still uses
                // the current actor when its transport input is dispatched.
                foreach (var entry in pylons)
                {
                    if (entry.PositionInTiles == exit.PositionInTiles) continue;
                    var entryTile = new Point(entry.PositionInTiles.X, entry.PositionInTiles.Y);
                    if (source.HasValue && source.Value != entryTile) continue;
                    var from = entry.PositionInTiles.ToWorldCoordinates(24f, 64f);
                    bool entryKnown = Known(entry.PositionInTiles.X, entry.PositionInTiles.Y);
                    if (entryKnown && !PylonPresent(entry)) continue;
                    links.Add(new NavigationTransition(NavigationAction.Facility, from, end,
                        entryTile, exitTile,
                        irreversible: true, detail: NavigationTraversalDetail.Pylon));
                }
            }
        }

        internal static void ReadPortalLinks(Player body, NavigationBudget budget, List<NavigationTransition> links)
        {
            if (!anyPortal() || body.mount.Active) return;
            int[,] known = portals();
            Vector2 footOffset = new Vector2(body.width * .5f, body.gravDir > 0 ? body.height : 0);
            for (int owner = 0; owner < known.GetLength(0); owner++)
                for (int side = 0; side < 2; side++)
                {
                    if (known[owner, side] < 0) continue;
                    if (!budget.TryExpand()) return;
                    if (!PortalPair(known, owner, side, out var from, out var to)) continue;
                    Vector2 exit = portalOut(body.Size, to.Center, to.ai[0], out _, out _);
                    Vector2 end = exit + footOffset;
                    Vector2 entry = from.Center + footOffset - body.Size * .5f;
                    Point fromTile = from.Center.ToTileCoordinates(), toTile = to.Center.ToTileCoordinates();
                    if (Known(fromTile.X, fromTile.Y) && Known(toTile.X, toTile.Y) &&
                        !ClearBody(exit, body.width, body.height, 32)) continue;
                    links.Add(new NavigationTransition(NavigationAction.Facility, entry, end,
                        fromTile, toTile, irreversible: true,
                        detail: NavigationTraversalDetail.Portal, interactionPosition: from.Center));
                }
        }

        private static bool PortalPair(int[,] known, int owner, int side, out Projectile from, out Projectile to)
        {
            from = to = null;
            int first = known[owner, side], second = known[owner, 1 - side];
            if (first < 0 || second < 0 || portalCooldown()[owner] > 0) return false;
            from = Main.projectile[first];
            to = Main.projectile[second];
            return from.active && to.active && from.owner == owner && to.owner == owner && from.ai[1] == side && to.ai[1] == 1 - side &&
                from.type == ProjectileID.PortalGunGate && to.type == ProjectileID.PortalGunGate;
        }

        internal static bool PortalEntry(Player body, Vector2 target, out Vector2 start, out Vector2 end)
        {
            start = end = default(Vector2);
            if (!anyPortal() || body.mount.Active || Vector2.DistanceSquared(body.Center, target) > 96f * 96f) return false;
            var known = portals();
            for (int owner = 0; owner < known.GetLength(0); owner++)
                for (int side = 0; side < 2; side++)
                {
                    if (!PortalPair(known, owner, side, out var from, out var to) || from.Center != target) continue;
                    portalEdges(from.Center, from.ai[0], out start, out end);
                    float collision = 0f;
                    if (!Collision.CheckAABBvLineCollision(body.position + body.velocity, body.Size, start, end, 2f, ref collision)) continue;
                    var exit = portalOut(body.Size, to.Center, to.ai[0], out int dx, out int dy) +
                        Vector2.Normalize(new Vector2(dx, dy)) * body.Hitbox.Distance(from.Center);
                    return !float.IsNaN(exit.X) && !float.IsNaN(exit.Y) && ClearBody(exit, body.width, body.height, 18);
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

        private static RodPosition RodDestination(Player body, Vector2 point)
        {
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
