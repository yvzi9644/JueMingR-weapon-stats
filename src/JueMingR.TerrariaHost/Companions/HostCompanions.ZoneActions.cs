using Microsoft.Xna.Framework;
using JueMingR.TerrariaHost.World;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ObjectData;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static bool ObjectPermitted(int x, int y, ZoneKind kind)
        {
            var zones = CompanionZones.Current;
            if ((zones.Kinds & kind) == 0) return true;
            if (zones.Has(x, y, kind)) return false;
            return !TileObjectData.TryGetTileBounds(x, y, out var bounds) ||
                !zones.Intersects(bounds.Left, bounds.Top, bounds.Right - 1, bounds.Bottom - 1, kind);
        }

        // The historical task hand is disabled in ordinary builds. Keep the
        // admission at the shared held-input outlet as well as its planning
        // check so a queued or channelled tool cannot spend stale permission.
        private static bool WorldActionPermitted(Point point, string operation, Rectangle? placement)
        {
            var zones = CompanionZones.Current;
            if (operation == "switch" || operation == "extract" || operation == "actuate")
                return ObjectPermitted(point.X, point.Y, ZoneKind.Interact);
            if (zones.ForbidBuild || zones.Has(point.X, point.Y, ZoneKind.Build)) return false;
            if (placement is Rectangle box)
                return !zones.Intersects(box.Left, box.Top, box.Right - 1, box.Bottom - 1, ZoneKind.Build);
            return operation != "mine" && operation != "axe" && operation != "hammer" ||
                ObjectPermitted(point.X, point.Y, ZoneKind.Build);
        }

        // A terrain-changing shot has no fixed footprint at admission. Check
        // the actual ammo first: e.g. a Musket's base shoot is also 10.
        // Never alter shots already handed to vanilla.
        private static bool TerrainShotRestricted(Item item, Item ammo)
        {
            var zones = CompanionZones.Current;
            if (!zones.ForbidBuild && (zones.Kinds & ZoneKind.Build) == 0) return false;
            int shot = item.shoot;
            if (ammo != null)
            {
                if (AmmoID.Sets.SpecificLauncherAmmoProjectileMatches.TryGetValue(item.type, out var choices) &&
                    choices.TryGetValue(ammo.type, out int chosen)) shot = chosen;
                else if (item.type == 1946) shot = 338 + ammo.type - 771;
                else if (item.type == 3930) shot = 715 + ammo.type - AmmoID.Rocket;
                else if (item.useAmmo == AmmoID.Rocket || item.useAmmo == AmmoID.Solution) shot += ammo.shoot;
                else if (ammo.shoot > 0) shot = ammo.shoot;
            }
            switch (shot)
            {
                // 1.4.6.2 calls WorldGen.Convert on impact for thrown water
                // and along the flight for powders. Only the outbound
                // Axearang extends CutTilesAt beyond normal cuts to trunks.
                case ProjectileID.HolyWater: case ProjectileID.UnholyWater: case ProjectileID.BloodWater:
                case ProjectileID.PurificationPowder: case ProjectileID.VilePowder: case ProjectileID.ViciousPowder:
                case ProjectileID.Axearang: return true;
                // SpreadDry clears liquid rather than placing it. The same
                // ammo in Celebration Mk2 becomes a non-draining shot (717).
                case ProjectileID.DryBomb: case ProjectileID.DryRocket: case ProjectileID.DryGrenade:
                case ProjectileID.DryMine: case ProjectileID.DrySnowmanRocket: return true;
                // ScarabBomb breaks a directed strip separately. The grenade
                // variants invoke ExplodeCrackedTiles even on ordinary worlds.
                case ProjectileID.ScarabBomb:
                case ProjectileID.Grenade: case ProjectileID.StickyGrenade:
                case ProjectileID.BouncyGrenade: case ProjectileID.PartyGirlGrenade:
                case 28: case 29: case 37: case 108: case 136: case 137: case 138:
                case 142: case 143: case 144: case 339: case 341: case 470: case 516:
                case 519: case 637: case 716: case 718: case 780: case 781: case 782:
                case 783: case 796: case 797: case 798: case 804: case 809: case 863:
                case 1086: case 1087: case 1136: return true;
                case 102: return Main.getGoodWorld && !Main.tenthAnniversaryWorld;
                default: return item.makeNPC == NPCID.ExplosiveBunny || PlacesWorldProjectile(shot);
            }
        }

        // Mirror FindSpawn without changing the player's selected bed. Ask
        // vanilla for its actual floor correction, including team spawns.
        // Never speculate on an unloaded destination or a random server roll.
        private static bool ZoneItemDestination(Player body, ChatItemTeleport kind)
        {
            if (kind == ChatItemTeleport.None) return true;
            var zones = CompanionZones.Current;
            if (!zones.Ready) return false;
            if (kind != ChatItemTeleport.Home && kind != ChatItemTeleport.WorldSpawn)
                return !CompanionZoneMotion.Enabled;
            if (!CompanionZoneMotion.Enabled && !zones.ForbidBuild && (zones.Kinds & ZoneKind.Build) == 0) return true;
            int x = Main.spawnTileX, y = Main.spawnTileY;
            if (kind == ChatItemTeleport.Home)
            {
                for (int i = 0; i < body.spN.Length && body.spN[i] != null; i++)
                {
                    if (body.spN[i] != Main.worldName || body.spI[i] != Main.worldID) continue;
                    int bx = body.spX[i], by = body.spY[i];
                    if (WorldGen.InWorld(bx, by, 10))
                    {
                        if (!HousingFootprintLoaded(bx, by - 1)) return false;
                        if (ValidCompanionBed(bx, by))
                            return !CompanionZoneMotion.Occupied(body, new Vector2(bx * 16 + 8 - body.width / 2, by * 16 - body.height));
                    }
                    break;
                }
                if (Main.teamBasedSpawnsSeed)
                {
                    if (!ExtraSpawnPointManager.TryGetExtraSpawnPointForTeam(body.team, out var team)) return false;
                    x = team.X;
                    y = team.Y;
                }
            }
            if (!CompanionMobilityGeometry.Known(x, y) ||
                Main.netMode == 1 && !WorldTileKnowledge.RegionKnown(x - 4, y - 33, x + 5, y + 82)) return false;
            body.Spawn_GetPositionAtSpawn(x, y, ref x, ref y);
            if (!CompanionMobilityGeometry.Known(x, y) ||
                CompanionZoneMotion.Occupied(body, new Vector2(x * 16 + 8 - body.width / 2, y * 16 - body.height))) return false;
            // A blocked spawn can make vanilla clear a three by three area.
            return Player.Spawn_IsAreaValidSpawn(x, y) || !zones.ForbidBuild &&
                !zones.Intersects(x - 1, y - 3, x + 1, y - 1, ZoneKind.Build);
        }
    }
}
