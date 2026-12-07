using System;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // World-space Hoik slope & half-brick push direction visualizer.
    // Activates automatically when enabled AND the local player is holding a hammer (HeldItem.hammer > 0).
    // Scans a compact radius around the cursor, drawing crisp directional arrows on sloped tiles (slope 1..4),
    // half-bricks, and hammered platforms, plus a live hovered-tile direction tooltip.
    internal sealed class HoikOverlayHud
    {
        private const float TileSize = 16f;
        private const int ScanRadiusX = 16;
        private const int ScanRadiusY = 12;

        // Color-coded by Hoik tooth polarity so vertical/horizontal direction reads at a glance:
        //   Bottom teeth (slope 1/2, push UP + R/L): bright mint-cyan
        //   Top teeth (slope 3/4, push DOWN + R/L): bright amber-gold
        //   Half-bricks (step-up mount): sky-blue
        //   Hammered platforms (one-way/mount): soft lavender
        private static readonly Color BottomToothColor = new Color(92, 246, 188);
        private static readonly Color TopToothColor = new Color(255, 204, 88);
        private static readonly Color HalfBrickColor = new Color(118, 212, 255);
        private static readonly Color PlatformColor = new Color(196, 162, 255);

        private readonly HostWeaponStats host;

        internal HoikOverlayHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
        }

        // Called in InterfaceScaleType.Game (world-space GameViewMatrix already active).
        // Zero work when feature is off or player is not holding a hammer.
        internal void DrawWorld()
        {
            if (host == null || !host.HoikOverlayEnabled || !WorldPresentation.CanDraw || Main.spriteBatch == null)
            {
                return;
            }

            Player player = Main.LocalPlayer;
            if (player == null || !player.active || player.dead || player.mouseInterface)
            {
                return;
            }

            Item held = player.HeldItem;
            if (held == null || held.IsAir || held.hammer <= 0)
            {
                return;
            }

            if (Main.tile == null) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            if (pixel == null) return;

            Vector2 mw = Main.MouseWorld;
            int centerX = (int)(mw.X / TileSize);
            int centerY = (int)(mw.Y / TileSize);
            int minX = Math.Max(2, centerX - ScanRadiusX);
            int maxX = Math.Min(Main.maxTilesX - 3, centerX + ScanRadiusX);
            int minY = Math.Max(2, centerY - ScanRadiusY);
            int maxY = Math.Min(Main.maxTilesY - 3, centerY + ScanRadiusY);
            if (minX > maxX || minY > maxY) return;

            float gravity = player.gravDir == -1 ? -1f : 1f;
            float zoom = GetCurrentZoomScale();
            float opacity = Math.Max(0.10f, Math.Min(1.0f, host.HoikOverlayOpacityPercent / 100f));
            SpriteBatch batch = Main.spriteBatch;

            HoikTileAnalysis hoveredAnalysis = default(HoikTileAnalysis);
            bool hasHovered = false;

            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile == null || !tile.active()) continue;

                    byte slope = tile.slope();
                    bool half = tile.halfBrick();
                    if (slope == 0 && !half) continue;

                    int type = tile.type;
                    bool isPlatform = type < TileID.Sets.Platforms.Length && TileID.Sets.Platforms[type];
                    bool isSolid = type < Main.tileSolid.Length && Main.tileSolid[type];
                    if (!isSolid && !isPlatform) continue;

                    HoikTileShape shape = HoikSlopeClassifier.ResolveShape(slope, half);
                    bool vertPartner = false;
                    bool horizPartner = false;
                    bool rightToothOnRight = false;
                    bool leftToothOnLeft = false;

                    if (!isPlatform)
                    {
                        if (shape == HoikTileShape.HalfBrick)
                        {
                            HoikTileShape rightShape = ReadSolidShape(x + 1, y);
                            HoikTileShape leftShape = ReadSolidShape(x - 1, y);
                            rightToothOnRight = HoikSlopeClassifier.GetHorizontalPush(rightShape) == HoikDirection.Right;
                            leftToothOnLeft = HoikSlopeClassifier.GetHorizontalPush(leftShape) == HoikDirection.Left;
                        }
                        else
                        {
                            vertPartner =
                                HoikSlopeClassifier.IsVerticalPartner(shape, ReadSolidShape(x, y - 2)) ||
                                HoikSlopeClassifier.IsVerticalPartner(shape, ReadSolidShape(x, y + 2)) ||
                                HoikSlopeClassifier.IsVerticalPartner(shape, ReadSolidShape(x, y - 1)) ||
                                HoikSlopeClassifier.IsVerticalPartner(shape, ReadSolidShape(x, y + 1));
                            horizPartner =
                                HoikSlopeClassifier.IsHorizontalPartner(shape, ReadSolidShape(x - 2, y)) ||
                                HoikSlopeClassifier.IsHorizontalPartner(shape, ReadSolidShape(x + 2, y));
                        }
                    }

                    HoikTileAnalysis info = HoikSlopeClassifier.Classify(
                        slope,
                        half,
                        isPlatform,
                        tile.inActive(),
                        vertPartner,
                        horizPartner,
                        rightToothOnRight,
                        leftToothOnLeft);
                    if (!info.IsValid) continue;

                    bool isHovered = (x == centerX && y == centerY);
                    if (isHovered)
                    {
                        hoveredAnalysis = info;
                        hasHovered = true;
                    }

                    DrawHoikTileIndicator(batch, pixel, x, y, info, isHovered, gravity, opacity);
                }
            }

            if (hasHovered)
            {
                DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
                if (font != null)
                {
                    DrawHoveredTooltip(batch, pixel, font, centerX, centerY, hoveredAnalysis, gravity, zoom, opacity);
                }
            }
        }

        private static HoikTileShape ReadSolidShape(int tx, int ty)
        {
            if (tx < 1 || tx >= Main.maxTilesX - 1 || ty < 1 || ty >= Main.maxTilesY - 1)
            {
                return HoikTileShape.None;
            }
            Tile t = Main.tile[tx, ty];
            if (t == null || !t.active()) return HoikTileShape.None;
            int type = t.type;
            if (type >= Main.tileSolid.Length || !Main.tileSolid[type]) return HoikTileShape.None;
            if (type < TileID.Sets.Platforms.Length && TileID.Sets.Platforms[type]) return HoikTileShape.None;
            return HoikSlopeClassifier.ResolveShape(t.slope(), t.halfBrick());
        }

        private static void DrawHoikTileIndicator(
            SpriteBatch batch,
            Texture2D pixel,
            int tx,
            int ty,
            HoikTileAnalysis info,
            bool isHovered,
            float gravity,
            float opacity)
        {
            Color baseCol = ResolveIndicatorColor(info);
            float alpha = (info.IsActuated ? (isHovered ? 0.62f : 0.36f) : (isHovered ? 1.0f : 0.88f)) * opacity;
            Color col = baseCol * alpha;
            Color shadow = Color.Black * (0.78f * alpha);

            Vector2 centerScreen = WorldToScreen((tx + 0.5f) * TileSize, (ty + 0.5f) * TileSize, gravity);
            int cx = (int)Math.Round(centerScreen.X);
            int cy = (int)Math.Round(centerScreen.Y);

            // Subtle hovered tile outline so hammer clicks confirm the exact target block
            if (isHovered)
            {
                Color outlineCol = baseCol * opacity;
                int left = cx - 8;
                int top = cy - 8;
                batch.Draw(pixel, new Rectangle(left, top, 16, 1), new Rectangle(0, 0, 1, 1), outlineCol);
                batch.Draw(pixel, new Rectangle(left, top + 15, 16, 1), new Rectangle(0, 0, 1, 1), outlineCol);
                batch.Draw(pixel, new Rectangle(left, top, 1, 16), new Rectangle(0, 0, 1, 1), outlineCol);
                batch.Draw(pixel, new Rectangle(left + 15, top, 1, 16), new Rectangle(0, 0, 1, 1), outlineCol);
            }

            // Flip vertical arrow visually under reverse gravity so arrows always match on-screen travel
            HoikDirection drawPrimary = FlipForGravity(info.PrimaryDirection, gravity);
            DrawPixelArrow(batch, pixel, cx, cy, drawPrimary, col, shadow);

            // Compact secondary polarity pip (shows vertical up/down tooth polarity on horizontal tracks,
            // or adjacent track direction on half-brick mounting tiles)
            if (info.SecondaryDirection != HoikDirection.None && !info.IsPlatform)
            {
                HoikDirection sec = FlipForGravity(info.SecondaryDirection, gravity);
                int px = cx;
                int py = cy;
                if (sec == HoikDirection.Up) py -= 6;
                else if (sec == HoikDirection.Down) py += 6;
                else if (sec == HoikDirection.Right) px += 6;
                else if (sec == HoikDirection.Left) px -= 6;

                batch.Draw(pixel, new Rectangle(px - 2, py - 2, 4, 4), new Rectangle(0, 0, 1, 1), shadow);
                batch.Draw(pixel, new Rectangle(px - 1, py - 1, 2, 2), new Rectangle(0, 0, 1, 1), col);
            }
        }

        // Draws a crisp 9x9 pixel-art arrow centered at (cx, cy) with 1px dark shadow backing
        private static void DrawPixelArrow(
            SpriteBatch batch,
            Texture2D pixel,
            int cx,
            int cy,
            HoikDirection dir,
            Color color,
            Color shadow)
        {
            switch (dir)
            {
                case HoikDirection.Right:
                    // Shaft + arrowhead pointing right (→)
                    DrawArrowSegment(batch, pixel, cx - 5, cy - 1, 8, 2, color, shadow);
                    DrawArrowSegment(batch, pixel, cx + 1, cy - 3, 2, 6, color, shadow);
                    DrawArrowSegment(batch, pixel, cx + 3, cy - 2, 2, 4, color, shadow);
                    DrawArrowSegment(batch, pixel, cx + 4, cy - 1, 2, 2, color, shadow);
                    break;
                case HoikDirection.Left:
                    // Shaft + arrowhead pointing left (←)
                    DrawArrowSegment(batch, pixel, cx - 3, cy - 1, 8, 2, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 3, cy - 3, 2, 6, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 5, cy - 2, 2, 4, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 6, cy - 1, 2, 2, color, shadow);
                    break;
                case HoikDirection.Up:
                    // Shaft + arrowhead pointing up (↑)
                    DrawArrowSegment(batch, pixel, cx - 1, cy - 3, 2, 8, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 3, cy - 3, 6, 2, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 2, cy - 5, 4, 2, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 1, cy - 6, 2, 2, color, shadow);
                    break;
                case HoikDirection.Down:
                    // Shaft + arrowhead pointing down (↓)
                    DrawArrowSegment(batch, pixel, cx - 1, cy - 5, 2, 8, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 3, cy + 1, 6, 2, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 2, cy + 3, 4, 2, color, shadow);
                    DrawArrowSegment(batch, pixel, cx - 1, cy + 4, 2, 2, color, shadow);
                    break;
            }
        }

        private static void DrawArrowSegment(
            SpriteBatch batch,
            Texture2D pixel,
            int x,
            int y,
            int w,
            int h,
            Color color,
            Color shadow)
        {
            batch.Draw(pixel, new Rectangle(x - 1, y - 1, w + 2, h + 2), new Rectangle(0, 0, 1, 1), shadow);
            batch.Draw(pixel, new Rectangle(x, y, w, h), new Rectangle(0, 0, 1, 1), color);
        }

        private static void DrawHoveredTooltip(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int tx,
            int ty,
            HoikTileAnalysis info,
            float gravity,
            float zoom,
            float opacity)
        {
            Color accent = ResolveIndicatorColor(info);
            float scale = Math.Max(0.58f, Math.Min(0.84f, 0.66f / zoom));
            string text = info.ShapeLabel + " · " + info.HoikSummary;
            Vector2 sz = font.MeasureString(text) * scale;
            int boxW = (int)Math.Ceiling(sz.X) + 12;
            int boxH = (int)Math.Ceiling(sz.Y) + 6;

            Vector2 anchor = WorldToScreen((tx + 0.5f) * TileSize, ty * TileSize - 10f, gravity);
            int bx = (int)Math.Round(anchor.X - boxW * 0.5f);
            int by = (int)Math.Round(anchor.Y - boxH);

            float textAlpha = Math.Max(0.25f, opacity);
            batch.Draw(pixel, new Rectangle(bx, by, boxW, boxH), new Rectangle(0, 0, 1, 1), F5.UiTheme.TooltipBg * opacity);
            batch.Draw(pixel, new Rectangle(bx, by, boxW, 2), new Rectangle(0, 0, 1, 1), accent * (0.92f * opacity));
            batch.Draw(pixel, new Rectangle(bx, by + boxH - 1, boxW, 1), new Rectangle(0, 0, 1, 1), accent * (0.55f * opacity));
            Utils.DrawBorderStringFourWay(batch, font, text, bx + 6f, by + 3f, accent * textAlpha, Color.Black * textAlpha, Vector2.Zero, scale);
        }

        private static Color ResolveIndicatorColor(HoikTileAnalysis info)
        {
            if (info.IsPlatform) return PlatformColor;
            if (info.Shape == HoikTileShape.HalfBrick) return HalfBrickColor;
            if (info.Shape == HoikTileShape.SlopeDownRight || info.Shape == HoikTileShape.SlopeDownLeft) return BottomToothColor;
            return TopToothColor;
        }

        private static HoikDirection FlipForGravity(HoikDirection dir, float gravity)
        {
            if (gravity >= 0f) return dir;
            if (dir == HoikDirection.Up) return HoikDirection.Down;
            if (dir == HoikDirection.Down) return HoikDirection.Up;
            return dir;
        }

        private static Vector2 WorldToScreen(float wx, float wy, float gravity)
        {
            float sx = wx - Main.screenPosition.X;
            float sy = gravity == -1f ? Main.screenHeight - (wy - Main.screenPosition.Y) : (wy - Main.screenPosition.Y);
            return new Vector2(sx, sy);
        }

        private static float GetCurrentZoomScale()
        {
            if (Main.GameViewMatrix == null) return 1f;
            float zx = Main.GameViewMatrix.Zoom.X;
            float zy = Main.GameViewMatrix.Zoom.Y;
            float z = Math.Min(zx > 0.05f ? zx : 1f, zy > 0.05f ? zy : 1f);
            return z < 0.1f ? 0.1f : z;
        }
    }
}
