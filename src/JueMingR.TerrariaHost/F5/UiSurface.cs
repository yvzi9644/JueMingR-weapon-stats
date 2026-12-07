using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using ReLogic.Graphics;
using Terraria;

namespace JueMingR.TerrariaHost.F5
{
    // F5 and Notes borrow the same current skin and use one surface implementation.
    // This helper owns no assets; skin replacement must never dispose shared textures.
    internal static class UiSurface
    {
        internal static void Panel(SpriteBatch batch, Texture2D pixel, F5Rect rect, Texture2D texture, Color tint,
            bool roundedOuter = false, bool fractionalSurface = false)
        {
            if (pixel == null || rect.Width <= 0f || rect.Height <= 0f) return;

            // Map semantic caller tints into Scheme A (Obsidian Slate & Lunar Cyan) 4-tier depth hierarchy:
            //   - Outer windows / popups (roundedOuter or bright white tint): deep obsidian glass + Lunar Cyan top accent
            //   - Row cards (tint ~232): elevated slate card
            //   - Content panes (tint ~200-215): recessed mid-obsidian pane
            //   - Slider / input fields (tint ~180): deep dark well
            //   - Danger / warning sub-panels (warm reddish tint): soft crimson glass
            float alpha = tint.A / 255f;
            Color fill;
            Color border;
            bool showAccent = false;

            bool isWarmDanger = tint.R > tint.B + 24 && tint.R > tint.G + 20;
            int lum = (tint.R + tint.G + tint.B) / 3;

            if (isWarmDanger)
            {
                fill = UiTheme.DangerBg * alpha;
                border = UiTheme.DangerBorder * alpha;
            }
            else if (roundedOuter)
            {
                fill = UiTheme.WinBg * alpha;
                border = UiTheme.WinBorder * alpha;
                showAccent = rect.Width >= 180f && rect.Height >= 60f;
            }
            else if (lum <= 188)
            {
                fill = UiTheme.FieldBg * alpha;
                border = UiTheme.FieldBorder * alpha;
            }
            else if (lum <= 216)
            {
                fill = UiTheme.PaneBg * alpha;
                border = UiTheme.PaneBorder * alpha;
            }
            else if (lum >= 246 && rect.Width >= 180f && rect.Height >= 60f)
            {
                fill = UiTheme.WinBg * alpha;
                border = UiTheme.WinBorder * alpha;
                showAccent = true;
            }
            else
            {
                fill = UiTheme.RowBg * alpha;
                border = UiTheme.RowBorder * alpha;
            }

            UiTheme.DrawGlassPanel(batch, pixel, rect, fill, border, topAccent: showAccent, chamfered: true);
        }
    }
}
