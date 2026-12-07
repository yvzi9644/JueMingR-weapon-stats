using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed class UiThemePalette
    {
        internal string Id;
        internal string ShortName;
        internal string DisplayName;
        internal string Subtitle;

        internal Color SwatchPrimary;
        internal Color SwatchSurface;
        internal Color SwatchAccent;

        internal Color WinBg;
        internal Color WinBorder;
        internal Color TopAccent;
        internal Color TopAccentSoft;

        internal Color PaneBg;
        internal Color PaneBorder;

        internal Color RowBg;
        internal Color RowHoverBg;
        internal Color RowBorder;

        internal Color FieldBg;
        internal Color FieldBorder;

        internal Color DangerBg;
        internal Color DangerBorder;

        internal Color NavIdleBg;
        internal Color NavHoverBg;
        internal Color NavActiveBg;
        internal Color NavActiveBorder;

        internal Color BtnIdleBg;
        internal Color BtnIdleBorder;
        internal Color BtnHoverBg;
        internal Color BtnHoverBorder;
        internal Color BtnPressedBg;
        internal Color BtnDisabledBg;
        internal Color BtnDisabledBorder;

        internal Color BtnOnBg;
        internal Color BtnOnBorder;
        internal Color BtnOnText;
        internal Color BtnOnHoverBg;

        internal Color BtnOffBg;
        internal Color BtnOffBorder;
        internal Color BtnOffText;
        internal Color BtnOffHoverBg;

        internal Color BtnOtherHoverBg;

        internal Color StatusOnBar;
        internal Color StatusOffBar;

        internal Color KeycapBg;
        internal Color KeycapHoverBg;
        internal Color KeycapBorder;
        internal Color KeycapShadow;

        internal Color SliderTrackBg;
        internal Color SliderTrackBorder;
        internal Color SliderFill;
        internal Color SliderDisabled;
        internal Color SliderThumbFace;
        internal Color SliderThumbFrame;

        internal Color TitleText;
        internal Color TextNormal;
        internal Color TextMuted;
        internal Color Gold;
        internal Color Divider;
        internal Color TooltipBg;
        internal Color TooltipBorder;
    }

    // Unified live-switchable visual theme engine across F5, popups, QER Recipe Explorer,
    // Top-Right Checklist, and combat HUDs. All translucent colors use premultiplied alpha
    // for XNA BlendState.AlphaBlend so lines, glass panes, and borders stay silky smooth.
    internal static class UiTheme
    {
        private static readonly Rectangle UnitRect = new Rectangle(0, 0, 1, 1);

        internal static Color Premul(int r, int g, int b, int a)
        {
            return new Color(r, g, b) * (a / 255f);
        }

        private static readonly UiThemePalette[] Palettes = BuildPalettes();
        private static UiThemePalette current = Palettes[0];

        internal static IReadOnlyList<UiThemePalette> AllPalettes { get { return Palettes; } }
        internal static UiThemePalette Current { get { return current; } }
        internal static string CurrentId { get { return current.Id; } }

        internal static void SetTheme(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                current = Palettes[0];
                return;
            }
            for (int i = 0; i < Palettes.Length; i++)
            {
                if (string.Equals(Palettes[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    current = Palettes[i];
                    return;
                }
            }
            current = Palettes[0];
        }

        internal static string StepTheme(int delta)
        {
            int idx = 0;
            for (int i = 0; i < Palettes.Length; i++)
            {
                if (ReferenceEquals(Palettes[i], current))
                {
                    idx = i;
                    break;
                }
            }
            int next = ((idx + delta) % Palettes.Length + Palettes.Length) % Palettes.Length;
            current = Palettes[next];
            return current.Id;
        }

        // Dynamic theme color accessors read live on every draw pass
        internal static Color WinBg { get { return current.WinBg; } }
        internal static Color WinBorder { get { return current.WinBorder; } }
        internal static Color TopAccent { get { return current.TopAccent; } }
        internal static Color TopAccentSoft { get { return current.TopAccentSoft; } }

        internal static Color PaneBg { get { return current.PaneBg; } }
        internal static Color PaneBorder { get { return current.PaneBorder; } }

        internal static Color RowBg { get { return current.RowBg; } }
        internal static Color RowHoverBg { get { return current.RowHoverBg; } }
        internal static Color RowBorder { get { return current.RowBorder; } }

        internal static Color FieldBg { get { return current.FieldBg; } }
        internal static Color FieldBorder { get { return current.FieldBorder; } }

        internal static Color DangerBg { get { return current.DangerBg; } }
        internal static Color DangerBorder { get { return current.DangerBorder; } }

        internal static Color NavIdleBg { get { return current.NavIdleBg; } }
        internal static Color NavHoverBg { get { return current.NavHoverBg; } }
        internal static Color NavActiveBg { get { return current.NavActiveBg; } }
        internal static Color NavActiveBorder { get { return current.NavActiveBorder; } }

        internal static Color BtnIdleBg { get { return current.BtnIdleBg; } }
        internal static Color BtnIdleBorder { get { return current.BtnIdleBorder; } }
        internal static Color BtnHoverBg { get { return current.BtnHoverBg; } }
        internal static Color BtnHoverBorder { get { return current.BtnHoverBorder; } }
        internal static Color BtnPressedBg { get { return current.BtnPressedBg; } }
        internal static Color BtnDisabledBg { get { return current.BtnDisabledBg; } }
        internal static Color BtnDisabledBorder { get { return current.BtnDisabledBorder; } }

        internal static Color BtnOnBg { get { return current.BtnOnBg; } }
        internal static Color BtnOnBorder { get { return current.BtnOnBorder; } }
        internal static Color BtnOnText { get { return current.BtnOnText; } }
        internal static Color BtnOnHoverBg { get { return current.BtnOnHoverBg; } }

        internal static Color BtnOffBg { get { return current.BtnOffBg; } }
        internal static Color BtnOffBorder { get { return current.BtnOffBorder; } }
        internal static Color BtnOffText { get { return current.BtnOffText; } }
        internal static Color BtnOffHoverBg { get { return current.BtnOffHoverBg; } }

        internal static Color BtnOtherHoverBg { get { return current.BtnOtherHoverBg; } }

        internal static Color StatusOnBar { get { return current.StatusOnBar; } }
        internal static Color StatusOffBar { get { return current.StatusOffBar; } }

        internal static Color KeycapBg { get { return current.KeycapBg; } }
        internal static Color KeycapHoverBg { get { return current.KeycapHoverBg; } }
        internal static Color KeycapBorder { get { return current.KeycapBorder; } }
        internal static Color KeycapShadow { get { return current.KeycapShadow; } }

        internal static Color SliderTrackBg { get { return current.SliderTrackBg; } }
        internal static Color SliderTrackBorder { get { return current.SliderTrackBorder; } }
        internal static Color SliderFill { get { return current.SliderFill; } }
        internal static Color SliderDisabled { get { return current.SliderDisabled; } }
        internal static Color SliderThumbFace { get { return current.SliderThumbFace; } }
        internal static Color SliderThumbFrame { get { return current.SliderThumbFrame; } }

        internal static Color TitleText { get { return current.TitleText; } }
        internal static Color TextNormal { get { return current.TextNormal; } }
        internal static Color TextMuted { get { return current.TextMuted; } }
        internal static Color Gold { get { return current.Gold; } }
        internal static Color Divider { get { return current.Divider; } }
        internal static Color TooltipBg { get { return current.TooltipBg; } }
        internal static Color TooltipBorder { get { return current.TooltipBorder; } }

        internal static void Fill(SpriteBatch batch, Texture2D pixel, float x, float y, float w, float h, Color color)
        {
            if (pixel == null || w <= 0f || h <= 0f) return;
            batch.Draw(pixel, new Vector2(x, y), UnitRect, color, 0f, Vector2.Zero, new Vector2(w, h), SpriteEffects.None, 0f);
        }

        // Crisp glass panel with optional subtle 1px chamfered corners and 2px theme top accent strip.
        internal static void DrawGlassPanel(
            SpriteBatch batch,
            Texture2D pixel,
            F5Rect rect,
            Color fill,
            Color border,
            bool topAccent = false,
            bool chamfered = true)
        {
            if (pixel == null || rect.Width <= 0f || rect.Height <= 0f) return;

            float x = rect.X;
            float y = rect.Y;
            float w = rect.Width;
            float h = rect.Height;

            bool canChamfer = chamfered && w >= 8f && h >= 8f;
            if (canChamfer)
            {
                Fill(batch, pixel, x + 1f, y, w - 2f, 1f, fill);
                Fill(batch, pixel, x, y + 1f, w, h - 2f, fill);
                Fill(batch, pixel, x + 1f, y + h - 1f, w - 2f, 1f, fill);

                Fill(batch, pixel, x + 1f, y, w - 2f, 1f, border);
                Fill(batch, pixel, x + 1f, y + h - 1f, w - 2f, 1f, border);
                Fill(batch, pixel, x, y + 1f, 1f, h - 2f, border);
                Fill(batch, pixel, x + w - 1f, y + 1f, 1f, h - 2f, border);
                Fill(batch, pixel, x + 1f, y + 1f, 1f, 1f, border);
                Fill(batch, pixel, x + w - 2f, y + 1f, 1f, 1f, border);
                Fill(batch, pixel, x + 1f, y + h - 2f, 1f, 1f, border);
                Fill(batch, pixel, x + w - 2f, y + h - 2f, 1f, 1f, border);
            }
            else
            {
                Fill(batch, pixel, x, y, w, h, fill);
                Fill(batch, pixel, x, y, w, 1f, border);
                Fill(batch, pixel, x, y + h - 1f, w, 1f, border);
                Fill(batch, pixel, x, y, 1f, h, border);
                Fill(batch, pixel, x + w - 1f, y, 1f, h, border);
            }

            if (topAccent && w >= 24f && h >= 12f)
            {
                float inset = Math.Min(18f, w * 0.10f);
                Fill(batch, pixel, x + 2f, y + 1f, w - 4f, 1f, TopAccentSoft);
                Fill(batch, pixel, x + inset, y + 1f, w - inset * 2f, 2f, TopAccent);
            }
        }

        internal static void DrawSlider(
            SpriteBatch batch,
            Texture2D pixel,
            F5Rect track,
            float fraction,
            bool available)
        {
            if (pixel == null || track.Width <= 2f) return;
            float frac = fraction < 0f ? 0f : (fraction > 1f ? 1f : fraction);
            Color fillCol = available ? SliderFill : SliderDisabled;

            float railY = track.Y + (track.Height - 4f) * 0.5f;
            Fill(batch, pixel, track.X, railY, track.Width, 4f, SliderTrackBg);
            Fill(batch, pixel, track.X, railY, track.Width, 1f, SliderTrackBorder);
            Fill(batch, pixel, track.X, railY + 3f, track.Width, 1f, SliderTrackBorder);

            float fillW = track.Width * frac;
            if (fillW > 0.5f)
            {
                Fill(batch, pixel, track.X, railY + 1f, fillW, 2f, fillCol);
            }

            float thumbX = track.X + fillW - 3f;
            float thumbY = track.Y;
            Fill(batch, pixel, thumbX - 1f, thumbY, 8f, 14f, SliderThumbFrame);
            Fill(batch, pixel, thumbX, thumbY + 1f, 6f, 12f, available ? SliderThumbFace : SliderDisabled);
            Fill(batch, pixel, thumbX + 1f, thumbY + 2f, 4f, 2f, Color.White * (available ? 0.55f : 0.2f));
        }

        internal static void DrawKeycap(SpriteBatch batch, Texture2D pixel, F5Rect slot, bool hovered)
        {
            if (pixel == null) return;
            float size = Math.Min(slot.Width, 22f);
            float h = Math.Min(slot.Height, 22f);
            float x = slot.X + (slot.Width - size) * 0.5f;
            float y = slot.Y + (slot.Height - h) * 0.5f;
            var cap = new F5Rect(x, y, size, h);
            DrawGlassPanel(
                batch,
                pixel,
                cap,
                hovered ? KeycapHoverBg : KeycapBg,
                hovered ? TopAccent : KeycapBorder,
                topAccent: false,
                chamfered: true);
            Fill(batch, pixel, cap.X + 1f, cap.Bottom - 2f, cap.Width - 2f, 2f, KeycapShadow);
        }

        private static UiThemePalette CreatePalette(
            string id,
            string shortName,
            string displayName,
            string subtitle,
            (int r, int g, int b) win,
            (int r, int g, int b) pane,
            (int r, int g, int b) row,
            (int r, int g, int b) hover,
            (int r, int g, int b) field,
            (int r, int g, int b) accent,
            (int r, int g, int b) borderBase,
            (int r, int g, int b) navActive,
            (int r, int g, int b) gold,
            (int r, int g, int b) titleText,
            (int r, int g, int b) textNormal,
            (int r, int g, int b) textMuted)
        {
            return new UiThemePalette
            {
                Id = id,
                ShortName = shortName,
                DisplayName = displayName,
                Subtitle = subtitle,

                SwatchPrimary = new Color(win.r, win.g, win.b),
                SwatchSurface = new Color(row.r, row.g, row.b),
                SwatchAccent = new Color(accent.r, accent.g, accent.b),

                WinBg = Premul(win.r, win.g, win.b, 240),
                WinBorder = Premul((borderBase.r + accent.r) / 2, (borderBase.g + accent.g) / 2, (borderBase.b + accent.b) / 2, 226),
                TopAccent = Premul(accent.r, accent.g, accent.b, 236),
                TopAccentSoft = Premul(accent.r, accent.g, accent.b, 92),

                PaneBg = Premul(pane.r, pane.g, pane.b, 228),
                PaneBorder = Premul(borderBase.r, borderBase.g, borderBase.b, 114),

                RowBg = Premul(row.r, row.g, row.b, 224),
                RowHoverBg = Premul(hover.r, hover.g, hover.b, 238),
                RowBorder = Premul(borderBase.r + 10, borderBase.g + 10, borderBase.b + 10, 118),

                FieldBg = Premul(field.r, field.g, field.b, 236),
                FieldBorder = Premul(borderBase.r, borderBase.g, borderBase.b, 156),

                DangerBg = Premul(54, 22, 32, 228),
                DangerBorder = Premul(206, 86, 102, 185),

                NavIdleBg = Premul(pane.r + 2, pane.g + 2, pane.b + 2, 228),
                NavHoverBg = Premul(hover.r, hover.g, hover.b, 238),
                NavActiveBg = Premul(navActive.r, navActive.g, navActive.b, 242),
                NavActiveBorder = Premul(accent.r, accent.g, accent.b, 235),

                BtnIdleBg = Premul(pane.r + 2, pane.g + 2, pane.b + 2, 230),
                BtnIdleBorder = Premul(borderBase.r, borderBase.g, borderBase.b, 132),
                BtnHoverBg = Premul(hover.r + 2, hover.g + 2, hover.b + 2, 240),
                BtnHoverBorder = Premul(accent.r, accent.g, accent.b, 215),
                BtnPressedBg = Premul(win.r, win.g, win.b, 244),
                BtnDisabledBg = Premul(win.r + 2, win.g + 2, win.b + 2, 180),
                BtnDisabledBorder = Premul(borderBase.r - 12, borderBase.g - 12, borderBase.b - 12, 108),

                // Consistent high-contrast ON (emerald) & calm muted OFF across every theme
                BtnOnBg = Premul(20, 78, 60, 242),
                BtnOnHoverBg = Premul(28, 96, 74, 248),
                BtnOnBorder = Premul(74, 222, 128, 245),
                BtnOnText = new Color(148, 246, 186),

                BtnOffBg = Premul(48, 24, 34, 216),
                BtnOffHoverBg = Premul(66, 32, 44, 232),
                BtnOffBorder = Premul(166, 78, 92, 165),
                BtnOffText = new Color(214, 148, 158),

                BtnOtherHoverBg = Premul(Math.Min(255, navActive.r + 12), Math.Min(255, navActive.g + 12), Math.Min(255, navActive.b + 16), 248),

                StatusOnBar = Premul(74, 222, 128, 245),
                StatusOffBar = Premul(textMuted.r - 42, textMuted.g - 42, textMuted.b - 42, 105),

                KeycapBg = Premul(row.r + 2, row.g + 2, row.b + 4, 236),
                KeycapHoverBg = Premul(hover.r + 4, hover.g + 6, hover.b + 10, 244),
                KeycapBorder = Premul(borderBase.r + 10, borderBase.g + 10, borderBase.b + 10, 188),
                KeycapShadow = Premul(Math.Max(4, win.r - 6), Math.Max(4, win.g - 6), Math.Max(6, win.b - 10), 240),

                SliderTrackBg = Premul(field.r, field.g, field.b, 238),
                SliderTrackBorder = Premul(borderBase.r - 8, borderBase.g - 8, borderBase.b - 8, 155),
                SliderFill = Premul(accent.r, accent.g, accent.b, 242),
                SliderDisabled = Premul(110, 122, 144, 185),
                SliderThumbFace = Premul(Math.Min(255, accent.r + 28), Math.Min(255, accent.g + 24), Math.Min(255, accent.b + 20), 255),
                SliderThumbFrame = Premul(Math.Max(6, field.r - 2), Math.Max(6, field.g - 2), Math.Max(10, field.b - 4), 248),

                TitleText = new Color(titleText.r, titleText.g, titleText.b),
                TextNormal = new Color(textNormal.r, textNormal.g, textNormal.b),
                TextMuted = new Color(textMuted.r, textMuted.g, textMuted.b),
                Gold = new Color(gold.r, gold.g, gold.b),
                Divider = Premul(borderBase.r + 36, borderBase.g + 36, borderBase.b + 36, 70),
                TooltipBg = Premul(field.r, field.g, field.b, 246),
                TooltipBorder = Premul(accent.r, accent.g, accent.b, 198)
            };
        }

        private static UiThemePalette[] BuildPalettes()
        {
            return new[]
            {
                // A: Obsidian Lunar Cyan (default)
                CreatePalette("obsidian", "星穹黑曜", "A · 星穹黑曜", "现代磨砂战备",
                    (13, 19, 34), (17, 25, 45), (23, 33, 56), (31, 45, 76), (10, 15, 28),
                    (86, 204, 242), (76, 112, 168), (32, 62, 108), (245, 196, 81),
                    (244, 248, 255), (224, 234, 248), (150, 168, 200)),

                // D: Abyssal Mithril Mint-Teal
                CreatePalette("mithril", "幽影秘银", "D · 幽影秘银", "深海护眼薄荷青",
                    (12, 21, 26), (16, 28, 34), (22, 37, 44), (29, 49, 58), (9, 16, 20),
                    (56, 217, 169), (64, 126, 130), (24, 68, 68), (255, 212, 59),
                    (238, 252, 248), (217, 236, 234), (143, 176, 178)),

                // E: Nebula Twilight Amethyst
                CreatePalette("nebula", "星尘暮紫", "E · 星尘暮紫", "微光星界幻紫",
                    (18, 16, 34), (24, 21, 44), (32, 28, 56), (43, 38, 74), (13, 11, 25),
                    (167, 139, 250), (118, 98, 186), (64, 48, 114), (251, 191, 36),
                    (245, 243, 255), (229, 225, 250), (164, 155, 200)),

                // G: Chlorophyte Forest Moss
                CreatePalette("forest", "叶绿森境", "G · 叶绿森境", "丛林建筑柔和绿",
                    (14, 23, 19), (18, 30, 24), (24, 40, 32), (32, 54, 43), (10, 17, 14),
                    (74, 222, 128), (74, 136, 98), (28, 76, 48), (250, 204, 21),
                    (240, 253, 244), (220, 252, 231), (148, 184, 164)),

                // B: Twilight Gilded Gold
                CreatePalette("gilded", "暮夜秘金", "B · 暮夜秘金", "泰拉夜空典藏金",
                    (17, 24, 46), (22, 31, 58), (28, 39, 71), (37, 51, 92), (12, 17, 34),
                    (234, 179, 84), (146, 124, 82), (82, 64, 34), (255, 217, 125),
                    (254, 243, 199), (226, 232, 246), (165, 180, 207)),

                // F: Volcanic Brimstone Amber
                CreatePalette("amber", "熔岩琥珀", "F · 熔岩琥珀", "白天水下高辨识",
                    (21, 18, 19), (28, 24, 25), (36, 31, 32), (48, 41, 42), (15, 12, 13),
                    (245, 158, 11), (148, 114, 72), (86, 58, 26), (253, 224, 71),
                    (255, 251, 235), (242, 235, 225), (184, 170, 153)),

                // H: Frosted Graphite
                CreatePalette("graphite", "霜灰石磨", "H · 霜灰石磨", "中性无色偏速通",
                    (21, 24, 30), (27, 31, 39), (34, 38, 48), (44, 50, 62), (15, 17, 22),
                    (147, 197, 253), (104, 114, 134), (50, 64, 90), (245, 196, 81),
                    (248, 250, 252), (226, 232, 240), (148, 163, 184)),

                // I: Boreal Aurora Frost
                CreatePalette("boreal", "极光冰原", "I · 极光冰原", "极夜冰岩清冷蓝",
                    (14, 22, 34), (19, 30, 46), (25, 40, 60), (34, 54, 80), (10, 16, 26),
                    (125, 211, 252), (96, 138, 178), (36, 72, 112), (253, 230, 138),
                    (240, 249, 255), (224, 242, 254), (158, 188, 214)),

                // J: Crimson Bloodmoon Velvet
                CreatePalette("crimson", "绯月幽夜", "J · 绯月幽夜", "暗夜绯晶玫瑰金",
                    (24, 16, 24), (32, 21, 32), (42, 28, 42), (56, 37, 54), (16, 10, 17),
                    (244, 114, 182), (142, 92, 126), (92, 42, 72), (251, 191, 36),
                    (253, 242, 248), (242, 226, 236), (186, 152, 176)),

                // K: Celestial Deep Cobalt
                CreatePalette("stardust", "苍穹星海", "K · 苍穹星海", "深邃星辰靛海蓝",
                    (11, 20, 38), (15, 27, 50), (20, 36, 66), (28, 49, 88), (8, 14, 28),
                    (56, 189, 248), (74, 124, 188), (26, 68, 124), (250, 204, 21),
                    (240, 249, 255), (222, 238, 252), (148, 176, 212))
            };
        }
    }
}
