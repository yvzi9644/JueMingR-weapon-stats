using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Compact live workshop modal for Character Particle Trails & Celestial Atmosphere.
    // Defaults to the right side of the viewport so the player character remains visible
    // for instant live preview while toggling presets, combos, and sliders.
    internal sealed class VfxAtmosphereHud
    {
        private enum HitKind : byte
        {
            Close,
            ToggleMaster,
            Combo,
            TrailPreset,
            ToggleAfterimage,
            SkyPreset,
            ToggleSurfaceOnly,
            ToggleDaySoft,
            ToggleCombatDim
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        private enum SliderId : byte
        {
            None = 0,
            TrailDensity = 1,
            TrailLength = 2,
            SkyIntensity = 3,
            WindBias = 4
        }

        private const float PanelW = 540f;
        private const float PanelH = 390f;
        private const float HeaderH = 28f;
        private const float ScreenMargin = 8f;

        private readonly HostWeaponStats host;
        private readonly List<HitTarget> hits = new List<HitTarget>(32);

        private bool visible;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private bool leftTail;
        private bool draggingWindow;
        private SliderId activeSlider = SliderId.None;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private F5Rect panelBounds;
        private F5Rect headerBounds;
        private F5Rect sliderTrailDensity;
        private F5Rect sliderTrailLength;
        private F5Rect sliderSkyIntensity;
        private F5Rect sliderWindBias;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal VfxAtmosphereHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Open()
        {
            visible = true;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            leftTail = false;
            draggingWindow = false;
            activeSlider = SliderId.None;
        }

        internal void Close()
        {
            visible = false;
            draggingWindow = false;
            activeSlider = SliderId.None;
            leftTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
        }

        internal void Clear()
        {
            Close();
        }

        private void EnsureBounds()
        {
            float sw = Math.Max(PanelW + ScreenMargin * 2f, Main.screenWidth);
            float sh = Math.Max(PanelH + ScreenMargin * 2f, Main.screenHeight);
            if (winX < 0f || winY < 0f)
            {
                // Anchor to right-center so the local character stays visible at screen center
                winX = (float)Math.Round(sw - PanelW - 28f);
                winY = (float)Math.Round((sh - PanelH) * 0.5f);
            }
            if (winX < ScreenMargin) winX = ScreenMargin;
            if (winY < ScreenMargin) winY = ScreenMargin;
            if (winX + PanelW > sw - ScreenMargin) winX = sw - ScreenMargin - PanelW;
            if (winY + PanelH > sh - ScreenMargin) winY = sh - ScreenMargin - PanelH;

            panelBounds = new F5Rect(winX, winY, PanelW, PanelH);
            headerBounds = new F5Rect(winX, winY, PanelW - 108f, HeaderH);
        }

        internal void UpdateInteraction(bool canInteract)
        {
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;

            if (!visible || !canInteract)
            {
                draggingWindow = false;
                activeSlider = SliderId.None;
                leftTail = false;
                return;
            }

            EnsureBounds();

            MouseState mouse = PlayerInput.MouseInfo;
            Vector2 raw = new Vector2(mouse.X * PlayerInput.RawMouseScale.X, mouse.Y * PlayerInput.RawMouseScale.Y);
            Vector2 uiPos = Vector2.Transform(raw, Matrix.Invert(Main.UIScaleMatrix));
            lastMouseUiX = uiPos.X;
            lastMouseUiY = uiPos.Y;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool leftJustPressed = leftDown && !prevLeftDown;
            bool rightJustPressed = rightDown && !prevRightDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;

            KeyboardState kb = Keyboard.GetState();
            bool escDown = kb.IsKeyDown(Keys.Escape);
            bool escJust = escDown && !prevEscDown;
            prevEscDown = escDown;

            if (escJust)
            {
                Close();
                ConsumeLeft = true;
                ConsumeRight = true;
                return;
            }

            bool inside = panelBounds.Contains(uiPos.X, uiPos.Y);
            if (inside || draggingWindow || activeSlider != SliderId.None || leftTail)
            {
                OwnsPointer = true;
            }

            if (draggingWindow)
            {
                ConsumeLeft = true;
                if (leftDown)
                {
                    winX = uiPos.X - dragOffset.X;
                    winY = uiPos.Y - dragOffset.Y;
                    EnsureBounds();
                }
                else
                {
                    draggingWindow = false;
                }
                return;
            }

            if (activeSlider != SliderId.None)
            {
                ConsumeLeft = true;
                if (leftDown)
                {
                    ApplySliderAtX(activeSlider, uiPos.X);
                }
                else
                {
                    activeSlider = SliderId.None;
                    if (host != null && host.VfxAtmosphereRenderer != null)
                    {
                        host.VfxAtmosphereRenderer.SaveSettings();
                    }
                }
                return;
            }

            if (leftTail)
            {
                ConsumeLeft = true;
                if (!leftDown) leftTail = false;
                return;
            }

            if (!inside) return;

            ConsumeLeft = leftDown || leftJustPressed;
            ConsumeRight = rightDown || rightJustPressed;
            if (PlayerInput.ScrollWheelDeltaForUI != 0) ConsumeWheel = true;

            if (leftJustPressed)
            {
                leftTail = true;
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(uiPos.X, uiPos.Y))
                    {
                        HandleClick(hits[i]);
                        return;
                    }
                }

                if (HitSlider(sliderTrailDensity, uiPos))
                {
                    activeSlider = SliderId.TrailDensity;
                    leftTail = false;
                    ApplySliderAtX(activeSlider, uiPos.X);
                    return;
                }
                if (HitSlider(sliderTrailLength, uiPos))
                {
                    activeSlider = SliderId.TrailLength;
                    leftTail = false;
                    ApplySliderAtX(activeSlider, uiPos.X);
                    return;
                }
                if (HitSlider(sliderSkyIntensity, uiPos))
                {
                    activeSlider = SliderId.SkyIntensity;
                    leftTail = false;
                    ApplySliderAtX(activeSlider, uiPos.X);
                    return;
                }
                if (HitSlider(sliderWindBias, uiPos))
                {
                    activeSlider = SliderId.WindBias;
                    leftTail = false;
                    ApplySliderAtX(activeSlider, uiPos.X);
                    return;
                }

                if (headerBounds.Contains(uiPos.X, uiPos.Y))
                {
                    draggingWindow = true;
                    leftTail = false;
                    dragOffset = new Vector2(uiPos.X - winX, uiPos.Y - winY);
                }
            }
        }

        private static bool HitSlider(F5Rect track, Vector2 pos)
        {
            if (track.Width <= 0f) return false;
            var expanded = new F5Rect(track.X - 4f, track.Y - 4f, track.Width + 8f, track.Height + 8f);
            return expanded.Contains(pos.X, pos.Y);
        }

        private void ApplySliderAtX(SliderId id, float uiX)
        {
            VfxAtmosphereRenderer r = host != null ? host.VfxAtmosphereRenderer : null;
            if (r == null) return;
            VfxAtmosphereSettings s = r.Settings;
            F5Rect track;
            switch (id)
            {
                case SliderId.TrailDensity:
                    track = sliderTrailDensity;
                    s.TrailDensityPercent = LerpSlider(track, uiX, VfxAtmosphereSettings.MinTrailDensity, VfxAtmosphereSettings.MaxTrailDensity, 5);
                    break;
                case SliderId.TrailLength:
                    track = sliderTrailLength;
                    s.TrailLengthPercent = LerpSlider(track, uiX, VfxAtmosphereSettings.MinTrailLength, VfxAtmosphereSettings.MaxTrailLength, 5);
                    break;
                case SliderId.SkyIntensity:
                    track = sliderSkyIntensity;
                    s.SkyIntensityPercent = LerpSlider(track, uiX, VfxAtmosphereSettings.MinSkyIntensity, VfxAtmosphereSettings.MaxSkyIntensity, 5);
                    break;
                case SliderId.WindBias:
                    track = sliderWindBias;
                    s.WindBiasPercent = LerpSlider(track, uiX, VfxAtmosphereSettings.MinWindBias, VfxAtmosphereSettings.MaxWindBias, 10);
                    break;
            }
            s.Clamp();
        }

        private static int LerpSlider(F5Rect track, float uiX, int min, int max, int step)
        {
            float frac = (uiX - track.X) / Math.Max(1f, track.Width);
            if (frac < 0f) frac = 0f;
            if (frac > 1f) frac = 1f;
            float raw = min + (max - min) * frac;
            int snapped = (int)Math.Round(raw / step) * step;
            return snapped < min ? min : (snapped > max ? max : snapped);
        }

        private void HandleClick(HitTarget h)
        {
            VfxAtmosphereRenderer r = host != null ? host.VfxAtmosphereRenderer : null;
            if (r == null && h.Kind != HitKind.Close) return;
            VfxAtmosphereSettings s = r != null ? r.Settings : null;

            switch (h.Kind)
            {
                case HitKind.Close:
                    Close();
                    break;
                case HitKind.ToggleMaster:
                    r.SetEnabled(!s.Enabled);
                    break;
                case HitKind.Combo:
                    s.ApplyCombo(h.Arg);
                    r.NotifySettingsChanged(true);
                    break;
                case HitKind.TrailPreset:
                    s.TrailPreset = (VfxTrailPreset)h.Arg;
                    if (s.TrailPreset != VfxTrailPreset.None) s.Enabled = true;
                    r.NotifySettingsChanged(false);
                    break;
                case HitKind.ToggleAfterimage:
                    s.DashAfterimageEnabled = !s.DashAfterimageEnabled;
                    r.NotifySettingsChanged(false);
                    break;
                case HitKind.SkyPreset:
                    s.AtmospherePreset = (VfxAtmospherePreset)h.Arg;
                    if (s.AtmospherePreset != VfxAtmospherePreset.None) s.Enabled = true;
                    r.NotifySettingsChanged(true);
                    break;
                case HitKind.ToggleSurfaceOnly:
                    s.SurfaceOnlySky = !s.SurfaceOnlySky;
                    r.NotifySettingsChanged(false);
                    break;
                case HitKind.ToggleDaySoft:
                    s.DaytimeSoftSky = !s.DaytimeSoftSky;
                    r.NotifySettingsChanged(false);
                    break;
                case HitKind.ToggleCombatDim:
                    s.CombatAutoDim = !s.CombatAutoDim;
                    r.NotifySettingsChanged(false);
                    break;
            }
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (!visible || batch == null || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen)
            {
                return;
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            VfxAtmosphereRenderer r = host != null ? host.VfxAtmosphereRenderer : null;
            if (pixel == null || font == null || r == null) return;

            VfxAtmosphereSettings s = r.Settings;
            EnsureBounds();
            hits.Clear();

            // Main glass frame
            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, UiTheme.WinBorder, topAccent: true, chamfered: true);

            // Title bar
            DrawText(batch, font, "角色粒子拖尾 & 唯美天象工坊", winX + 12f, winY + 6f, UiTheme.TitleText, 0.68f);
            DrawButton(batch, pixel, font, new F5Rect(winX + PanelW - 102f, winY + 5f, 68f, 18f), s.Enabled ? "● 已开启" : "○ 已关闭", s.Enabled, HitKind.ToggleMaster, 0, danger: !s.Enabled);
            DrawButton(batch, pixel, font, new F5Rect(winX + PanelW - 28f, winY + 5f, 20f, 18f), "×", false, HitKind.Close, 0, danger: true);

            float cx = winX + 12f;
            float innerW = PanelW - 24f;
            float y = winY + 38f;

            // Row 1: One-click curated combos
            DrawText(batch, font, "一键搭配", cx, y + 4f, UiTheme.TextMuted, 0.54f);
            float comboX = cx + 62f;
            float comboW = (innerW - 62f - 16f) / VfxAtmosphereSettings.ComboCount;
            for (int i = 0; i < VfxAtmosphereSettings.ComboCount; i++)
            {
                DrawButton(batch, pixel, font, new F5Rect(comboX + i * (comboW + 4f), y, comboW, 24f), VfxAtmosphereSettings.GetComboName(i), false, HitKind.Combo, i);
            }
            y += 32f;

            // Section 1: Character Particle Trails
            var sec1 = new F5Rect(cx, y, innerW, 134f);
            UiTheme.DrawGlassPanel(batch, pixel, sec1, UiTheme.PaneBg, UiTheme.PaneBorder, topAccent: false, chamfered: true);
            DrawText(batch, font, "角色专属粒子拖尾（融合原版 Dust + 2px 像素吸附）", cx + 10f, y + 7f, UiTheme.TitleText, 0.56f);
            DrawButton(batch, pixel, font, new F5Rect(sec1.Right - 88f, y + 5f, 78f, 20f), s.DashAfterimageEnabled ? "冲刺残影:开" : "冲刺残影:关", s.DashAfterimageEnabled, HitKind.ToggleAfterimage, 0);

            float py = y + 32f;
            float btnW4 = (innerW - 20f - 12f) / 4f;
            VfxTrailPreset[] row1Trails = { VfxTrailPreset.Stardust, VfxTrailPreset.Sakura, VfxTrailPreset.Shadowflame, VfxTrailPreset.Prismatic };
            for (int i = 0; i < row1Trails.Length; i++)
            {
                VfxTrailPreset preset = row1Trails[i];
                DrawButton(batch, pixel, font, new F5Rect(cx + 10f + i * (btnW4 + 4f), py, btnW4, 24f), VfxAtmosphereSettings.GetTrailName(preset), s.TrailPreset == preset, HitKind.TrailPreset, (int)preset);
            }
            py += 29f;
            DrawButton(batch, pixel, font, new F5Rect(cx + 10f, py, btnW4, 24f), VfxAtmosphereSettings.GetTrailName(VfxTrailPreset.Solar), s.TrailPreset == VfxTrailPreset.Solar, HitKind.TrailPreset, (int)VfxTrailPreset.Solar);
            DrawButton(batch, pixel, font, new F5Rect(cx + 10f + (btnW4 + 4f), py, btnW4, 24f), VfxAtmosphereSettings.GetTrailName(VfxTrailPreset.Frost), s.TrailPreset == VfxTrailPreset.Frost, HitKind.TrailPreset, (int)VfxTrailPreset.Frost);
            DrawButton(batch, pixel, font, new F5Rect(cx + 10f + (btnW4 + 4f) * 2f, py, btnW4 * 2f + 4f, 24f), VfxAtmosphereSettings.GetTrailName(VfxTrailPreset.None), s.TrailPreset == VfxTrailPreset.None, HitKind.TrailPreset, (int)VfxTrailPreset.None);

            // Sliders for Trail
            float sy1 = py + 34f;
            float halfW = (innerW - 36f) * 0.5f;
            DrawText(batch, font, "粒子密度 " + s.TrailDensityPercent.ToString(CultureInfo.InvariantCulture) + "%", cx + 10f, sy1 - 2f, UiTheme.TextMuted, 0.50f);
            sliderTrailDensity = new F5Rect(cx + 10f, sy1 + 14f, halfW, 14f);
            UiTheme.DrawSlider(batch, pixel, sliderTrailDensity,
                (s.TrailDensityPercent - VfxAtmosphereSettings.MinTrailDensity) / (float)(VfxAtmosphereSettings.MaxTrailDensity - VfxAtmosphereSettings.MinTrailDensity),
                true);

            float rx2 = cx + 26f + halfW;
            DrawText(batch, font, "拖尾长度 " + s.TrailLengthPercent.ToString(CultureInfo.InvariantCulture) + "%", rx2, sy1 - 2f, UiTheme.TextMuted, 0.50f);
            sliderTrailLength = new F5Rect(rx2, sy1 + 14f, halfW, 14f);
            UiTheme.DrawSlider(batch, pixel, sliderTrailLength,
                (s.TrailLengthPercent - VfxAtmosphereSettings.MinTrailLength) / (float)(VfxAtmosphereSettings.MaxTrailLength - VfxAtmosphereSettings.MinTrailLength),
                true);

            y += 142f;

            // Section 2: Celestial Atmosphere (single balanced 5-button row, aurora removed)
            var sec2 = new F5Rect(cx, y, innerW, 106f);
            UiTheme.DrawGlassPanel(batch, pixel, sec2, UiTheme.PaneBg, UiTheme.PaneBorder, topAccent: false, chamfered: true);
            DrawText(batch, font, "唯美天象氛围覆盖（露天/玻璃窗透出 · 兼容缩放视野）", cx + 10f, y + 7f, UiTheme.TitleText, 0.56f);

            float ay = y + 32f;
            float btnW5 = (innerW - 20f - 16f) / 5f;
            VfxAtmospherePreset[] rowSky =
            {
                VfxAtmospherePreset.Meteor,
                VfxAtmospherePreset.SakuraSnow,
                VfxAtmospherePreset.Firefly,
                VfxAtmospherePreset.Shimmer,
                VfxAtmospherePreset.None
            };
            for (int i = 0; i < rowSky.Length; i++)
            {
                DrawButton(batch, pixel, font, new F5Rect(cx + 10f + i * (btnW5 + 4f), ay, btnW5, 24f), VfxAtmosphereSettings.GetAtmosphereName(rowSky[i]), s.AtmospherePreset == rowSky[i], HitKind.SkyPreset, (int)rowSky[i]);
            }

            float sy2 = ay + 34f;
            DrawText(batch, font, "天象浓度 " + s.SkyIntensityPercent.ToString(CultureInfo.InvariantCulture) + "%", cx + 10f, sy2 - 2f, UiTheme.TextMuted, 0.50f);
            sliderSkyIntensity = new F5Rect(cx + 10f, sy2 + 14f, halfW, 14f);
            UiTheme.DrawSlider(batch, pixel, sliderSkyIntensity,
                (s.SkyIntensityPercent - VfxAtmosphereSettings.MinSkyIntensity) / (float)(VfxAtmosphereSettings.MaxSkyIntensity - VfxAtmosphereSettings.MinSkyIntensity),
                true);

            string windStr = (s.WindBiasPercent >= 0 ? "+" : "") + (s.WindBiasPercent / 100f).ToString("0.0", CultureInfo.InvariantCulture);
            DrawText(batch, font, "风力方向 " + windStr, rx2, sy2 - 2f, UiTheme.TextMuted, 0.50f);
            sliderWindBias = new F5Rect(rx2, sy2 + 14f, halfW, 14f);
            UiTheme.DrawSlider(batch, pixel, sliderWindBias,
                (s.WindBiasPercent - VfxAtmosphereSettings.MinWindBias) / (float)(VfxAtmosphereSettings.MaxWindBias - VfxAtmosphereSettings.MinWindBias),
                true);

            y += 114f;

            // Section 3: Terraria environment blending toggles
            float btnW3 = (innerW - 20f - 8f) / 3f;
            var sec3 = new F5Rect(cx, y, innerW, 38f);
            UiTheme.DrawGlassPanel(batch, pixel, sec3, UiTheme.PaneBg, UiTheme.PaneBorder, topAccent: false, chamfered: true);
            DrawButton(batch, pixel, font, new F5Rect(cx + 10f, y + 7f, btnW3, 24f), s.SurfaceOnlySky ? "✓ 仅地表露天" : "仅地表露天", s.SurfaceOnlySky, HitKind.ToggleSurfaceOnly, 0);
            DrawButton(batch, pixel, font, new F5Rect(cx + 10f + (btnW3 + 4f), y + 7f, btnW3, 24f), s.DaytimeSoftSky ? "✓ 昼夜柔化" : "昼夜柔化（白天全亮）", s.DaytimeSoftSky, HitKind.ToggleDaySoft, 0);
            DrawButton(batch, pixel, font, new F5Rect(cx + 10f + (btnW3 + 4f) * 2f, y + 7f, btnW3, 24f), s.CombatAutoDim ? "✓ Boss战自动柔化" : "Boss战自动柔化", s.CombatAutoDim, HitKind.ToggleCombatDim, 0);

            y += 45f;
            DrawText(batch, font, "拖动标题栏移到角落实时看效果 · 纯客户端视觉，不改天气、光照、刷怪或存档（关闭后零开销）", cx + 2f, y, UiTheme.TextMuted, 0.48f);
        }

        private void DrawButton(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string label, bool active, HitKind kind, int arg, bool danger = false)
        {
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = danger
                ? (hover ? UiTheme.BtnOffHoverBg : UiTheme.BtnOffBg)
                : (active ? (hover ? UiTheme.BtnOnHoverBg : UiTheme.BtnOnBg) : (hover ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg));
            Color bd = danger
                ? UiTheme.BtnOffBorder
                : (active ? UiTheme.BtnOnBorder : (hover ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder));
            Color tc = danger
                ? UiTheme.BtnOffText
                : (active ? UiTheme.BtnOnText : UiTheme.TextNormal);
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, topAccent: false, chamfered: true);

            float maxW = Math.Max(8f, rect.Width - 8f);
            float baseW = Math.Max(1f, font.MeasureString(label).X);
            float sc = Math.Min(0.54f, maxW / baseW);
            Vector2 sz = font.MeasureString(label) * sc;
            DrawText(batch, font, label, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, tc, sc);

            hits.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }
    }
}
