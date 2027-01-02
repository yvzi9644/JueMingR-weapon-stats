using System;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Instruments
{
    // Only the performance owner calls these checks. In particular, merely
    // holding The Axe must never change the player's manual tool behaviour.
    internal static class InstrumentAxeSafety
    {
        private static bool Known(Player player, Item item)
        {
            return player != null && item != null && !item.IsAir && item.type == 1305 &&
                item.useStyle == 1 && item.axe > 0 && item.hammer > 0 && Main.tile != null;
        }

        internal static bool CanTarget(Player player, Item item, int x, int y)
        {
            if (!Known(player, item) || x < 1 || y < 1 || x >= Main.maxTilesX - 1 ||
                y >= Main.maxTilesY - 1 || Main.tile[x, y] == null) return false;
            // IsTargetTileInItemRange uses the global cursor. During candidate
            // selection it still belongs to the player, so use its exact range
            // predicate with explicit coordinates. Recheck the native target
            // after smart cursor adjustment on each owned mining attempt.
            if (player.noBuilding ||
                !player.IsInTileInteractionRange(x, y, TileReachCheckSettings.Simple, item.tileBoost)) return true;
            if (Main.tile[x, y].active()) return false;

            // TryFindingWallToHammer can redirect an empty foreground target
            // according to sub-tile mouse fractions. Cover all four quadrants.
            for (int i = x - 1; i <= x + 1; i++)
                for (int j = y - 1; j <= y + 1; j++)
                    if (Main.tile[i, j] == null || Main.tile[i, j].wall != 0) return false;
            return true;
        }

        internal static bool CanSwing(Player player, Item item)
        {
            if (!Known(player, item)) return false;
            try
            {
                var frame = Item.GetDrawHitbox(item.type, player);
                if (frame.Width <= 0 || frame.Height <= 0) return false;
                var ignore = player.GetTileCutIgnorance(false, false);
                // At note admission the aim can still turn the player. Sample
                // all three discrete style-1 hitbox poses on a private body in
                // both directions. No animation or use runs on the live player.
                var body = HostMeleeAttack.PlayerCopy(player);
                body.itemAnimationMax = 6;
                for (int direction = -1; direction <= 1; direction += 2)
                {
                    body.direction = direction;
                    for (int tick = 6; tick > 0; tick /= 2)
                    {
                        body.itemAnimation = tick;
                        body.itemLocation = HostSwingAttack.Pose(body, item, frame, player.HeightOffsetHitboxCenter);
                        body.ItemCheck_GetMeleeHitbox(item, frame, out bool inactive, out var box);
                        if (!inactive && !CanCut(player, item, box, ignore, false)) return false;
                    }
                }
                return true;
            }
            catch (Exception)
            {
                // An unavailable native frame cannot establish a safe swing.
                return false;
            }
        }

        internal static bool CanCut(Player player, Item item, Rectangle box, bool[] ignore, bool extra)
        {
            if (!Known(player, item) || ignore == null || box.Width <= 0 || box.Height <= 0) return false;
            // ItemCheck_CutTiles includes right/bottom tile boundaries. Test
            // the actual rectangle again throughout the owned animation: both
            // the player's position and the world may have changed since start.
            int left = box.Left / 16, right = box.Right / 16 + 1;
            int top = box.Top / 16, bottom = box.Bottom / 16 + 1;
            Utils.ClampWithinWorld(ref left, ref top, ref right, ref bottom);
            if (left >= right || top >= bottom) return false;
            for (int x = left; x < right; x++)
            {
                for (int y = top; y < bottom; y++)
                {
                    var tile = Main.tile[x, y];
                    if (tile == null) return false;
                    // The client cut loop tests type even on cleared tiles.
                    // It can still send a removal for that coordinate when
                    // an inactive tile retains the old cuttable type.
                    if (Main.netMode != 1 && !tile.active()) continue;
                    int type = tile.type;
                    if (type >= Main.tileCut.Length || type >= ignore.Length ||
                        (extra && type >= TileID.Sets.bonusCutTiles.Length)) return false;
                    if (ignore[type] || (!Main.tileCut[type] && !(extra && TileID.Sets.bonusCutTiles[type]))) continue;
                    if (y + 1 >= Main.maxTilesY || Main.tile[x, y + 1] == null ||
                        WorldGen.CanCutTile(x, y, TileCuttingContext.AttackMelee)) return false;
                }
            }
            return true;
        }
    }
}
