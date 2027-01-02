using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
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
    // Floating translucent dark-navy combat stats panel modeled on the user's
    // reference screenshot. Supports L collapse/expand, I or click to toggle
    // itemized buff/equipment sources, Middle-click or Alt+Left-click drag,
    // and independent horizontal/vertical resizing clamped to screen bounds.
    internal sealed class WeaponStatsHud
    {
        private enum ResizeMode
        {
            None = 0,
            Horizontal = 1,
            Vertical = 2,
            Both = 3
        }

        private const float PanelWidth = 560f;
        private const float PadX = 12f;
        private const float TitleBarHeight = 30f;
        private const float RowHeight = 20f;
        private const float SectionHeaderHeight = 22f;
        private const float TextScale = 0.78f;
        private const float SmallScale = 0.76f;
        private const float ScreenMargin = 4f;

        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color ContentTint = new Color(205, 205, 205);
        private static readonly Color FooterTint = new Color(210, 210, 210);
        private static Color DividerColor { get { return UiTheme.Divider; } }

        private static Color TitleTextColor { get { return UiTheme.TitleText; } }
        private static Color HintTextColor { get { return UiTheme.TextMuted; } }
        private static Color SectionTitleColor { get { return UiTheme.Gold; } }
        private static Color LabelColor { get { return UiTheme.TextNormal; } }
        private static Color ValueWhite { get { return UiTheme.TitleText; } }
        private static Color ValueGreen { get { return UiTheme.BtnOnText; } }
        private static Color ValueCyan { get { return UiTheme.TopAccent; } }
        private static Color ValueGold { get { return UiTheme.Gold; } }
        private static Color ValueOrange { get { return UiTheme.BtnOffText; } }

        private readonly HostWeaponStats host;
        private readonly Dictionary<int, Texture2D> itemIconCache = new Dictionary<int, Texture2D>();
        private readonly Dictionary<int, Texture2D> buffIconCache = new Dictionary<int, Texture2D>();

        private bool dragging;
        private ResizeMode resizeMode;
        private Vector2 dragOffset;
        private float lastUnscaledHeight = 400f;
        private bool prevLDown;
        private bool prevIDown;
        private bool prevLeftDown;
        private bool prevMiddleDown;
        private bool leftTail;
        private F5Rect speedHeaderRect;
        private F5Rect damageHeaderRect;
        private F5Rect dotHeaderRect;
        private F5Rect sourcesHeaderRect;
        private F5Rect sourcesToggleRect;
        private F5Rect summonHeaderRect;
        private F5Rect defenseHeaderRect;
        private F5Rect defenseSourcesToggleRect;
        private F5Rect otherHeaderRect;
        private F5Rect resizeCornerRect;
        private F5Rect resizeRightRect;
        private F5Rect resizeBottomRect;
        private F5Rect saveBaselineBtnRect;
        private F5Rect clearBaselineBtnRect;

        internal F5Rect Bounds { get; private set; }
        internal bool Visible { get; private set; }
        internal bool IsDragging { get { return dragging || resizeMode != ResizeMode.None; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal WeaponStatsHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            Visible = false;
            dragging = false;
            resizeMode = ResizeMode.None;
            OwnsPointer = false;
            ConsumeLeft = false;
            leftTail = false;
            Bounds = default(F5Rect);
            speedHeaderRect = default(F5Rect);
            damageHeaderRect = default(F5Rect);
            dotHeaderRect = default(F5Rect);
            sourcesHeaderRect = default(F5Rect);
            sourcesToggleRect = default(F5Rect);
            summonHeaderRect = default(F5Rect);
            defenseHeaderRect = default(F5Rect);
            defenseSourcesToggleRect = default(F5Rect);
            otherHeaderRect = default(F5Rect);
            resizeCornerRect = default(F5Rect);
            resizeRightRect = default(F5Rect);
            resizeBottomRect = default(F5Rect);
            saveBaselineBtnRect = default(F5Rect);
            clearBaselineBtnRect = default(F5Rect);
        }

        internal void UpdateInteraction(bool canProcessHotkeys)
        {
            if (!host.Enabled || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                Clear();
                return;
            }

            // Never hold drag state, edge triggers, or pointer ownership when blocked
            // by a higher UI, unfocused, paused, or in modal/options/text UI.
            if (!canProcessHotkeys || (Main.instance == null || !Main.instance.IsActive) || !FocusHelper.IsSelectedApplication || Main.gamePaused || Main.ingameOptionsWindow || Main.inFancyUI || Main.blockInput)
            {
                if (dragging)
                {
                    dragging = false;
                    host.SavePosition(new WindowPosition((int)Math.Round(Bounds.X), (int)Math.Round(Bounds.Y)));
                }
                if (resizeMode != ResizeMode.None)
                {
                    resizeMode = ResizeMode.None;
                    host.SaveUiScale(host.ActiveUiScaleXPercent, host.ActiveUiScaleYPercent);
                }
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                prevLDown = false;
                prevIDown = false;
                prevLeftDown = false;
                prevMiddleDown = PlayerInput.MouseInfo.MiddleButton == ButtonState.Pressed;
                return;
            }

            // Keyboard shortcuts: L toggles collapse, I toggles sources breakdown
            if (canProcessHotkeys && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !PlayerInput.WritingText)
            {
                KeyboardState keys = Main.keyState;
                bool lDown = keys.IsKeyDown(Keys.L);
                bool iDown = keys.IsKeyDown(Keys.I);
                if (lDown && !prevLDown)
                {
                    host.ToggleCollapsed();
                }
                if (iDown && !prevIDown)
                {
                    host.ToggleSourcesExpanded();
                }
                prevLDown = lDown;
                prevIDown = iDown;
            }
            else
            {
                prevLDown = Main.keyState.IsKeyDown(Keys.L);
                prevIDown = Main.keyState.IsKeyDown(Keys.I);
            }

            if (!Visible)
            {
                dragging = false;
                resizeMode = ResizeMode.None;
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / uiMatrix.M11;
            float my = mouse.Y / uiMatrix.M22;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool middleJustPressed = middleDown && !prevMiddleDown;
            prevMiddleDown = middleDown;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            bool dragTrigger = middleDown || (altDown && leftDown);

            Vector2 screenNow = ScreenSize();
            float curUiW = screenNow.X / uiMatrix.M11;
            bool inside = Bounds.Contains(mx, my);
            bool yieldToVanillaUi = !dragging && resizeMode == ResizeMode.None && IsOverVanillaInventoryUi(mx, my, curUiW);
            bool clickedToggle = false;

            if (resizeMode != ResizeMode.None)
            {
                if (!leftDown)
                {
                    resizeMode = ResizeMode.None;
                    host.SaveUiScale(host.ActiveUiScaleXPercent, host.ActiveUiScaleYPercent);
                }
                else
                {
                    Vector2 screen = ScreenSize();
                    float uiW = screen.X / uiMatrix.M11;
                    float uiH = screen.Y / uiMatrix.M22;

                    int nextSx = host.ActiveUiScaleXPercent;
                    int nextSy = host.ActiveUiScaleYPercent;
                    float minScale = WeaponStatsPreferences.MinScalePercent / 100f;
                    float maxScale = WeaponStatsPreferences.MaxScalePercent / 100f;

                    if (resizeMode == ResizeMode.Horizontal || resizeMode == ResizeMode.Both)
                    {
                        float availW = Math.Max(40f, uiW - Bounds.X - ScreenMargin);
                        float maxW = Math.Min(PanelWidth * maxScale, Math.Min(Math.Max(40f, uiW - ScreenMargin * 2f), availW));
                        float minW = Math.Min(PanelWidth * minScale, maxW);
                        float targetW = Clamp(mx - Bounds.X, minW, maxW);
                        nextSx = WeaponStatsPreferences.ClampScale((int)Math.Round(targetW / PanelWidth * 100f));
                    }

                    if (resizeMode == ResizeMode.Vertical || resizeMode == ResizeMode.Both)
                    {
                        float baseH = lastUnscaledHeight > 20f ? lastUnscaledHeight : 400f;
                        float availH = Math.Max(40f, uiH - Bounds.Y - ScreenMargin);
                        float maxH = Math.Min(baseH * maxScale, Math.Min(Math.Max(40f, uiH - ScreenMargin * 2f), availH));
                        float minH = Math.Min(baseH * minScale, maxH);
                        float targetH = Clamp(my - Bounds.Y, minH, maxH);
                        nextSy = WeaponStatsPreferences.ClampScale((int)Math.Round(targetH / baseH * 100f));
                    }

                    host.SetDraftUiScale(nextSx, nextSy);
                }
            }
            else if (!dragging)
            {
                if (inside && (middleJustPressed || (!yieldToVanillaUi && altDown && leftPressed)))
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - Bounds.X, my - Bounds.Y);
                }
                else if (!yieldToVanillaUi && leftDown && !prevLeftDown && !altDown && resizeCornerRect.Contains(mx, my))
                {
                    resizeMode = ResizeMode.Both;
                }
                else if (!yieldToVanillaUi && leftDown && !prevLeftDown && !altDown && resizeRightRect.Contains(mx, my))
                {
                    resizeMode = ResizeMode.Horizontal;
                }
                else if (!yieldToVanillaUi && leftDown && !prevLeftDown && !altDown && resizeBottomRect.Contains(mx, my))
                {
                    resizeMode = ResizeMode.Vertical;
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && saveBaselineBtnRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.CaptureBuildBaseline();
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && clearBaselineBtnRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ClearBuildBaseline();
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && speedHeaderRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionSpeed);
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && damageHeaderRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionDamage);
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && dotHeaderRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionDot);
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && (sourcesHeaderRect.Contains(mx, my) || sourcesToggleRect.Contains(mx, my)))
                {
                    clickedToggle = true;
                    host.ToggleSourcesExpanded();
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && summonHeaderRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionSummon);
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && defenseHeaderRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionDefense);
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && defenseSourcesToggleRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionDefenseSources);
                }
                else if (!yieldToVanillaUi && inside && leftDown && !prevLeftDown && !altDown && otherHeaderRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSectionCollapsed(WeaponStatsPreferences.SectionOther);
                }
            }
            else
            {
                if (!dragTrigger)
                {
                    dragging = false;
                    host.SavePosition(new WindowPosition((int)Math.Round(Bounds.X), (int)Math.Round(Bounds.Y)));
                }
                else
                {
                    Vector2 screen = ScreenSize();
                    float uiW = screen.X / uiMatrix.M11;
                    float uiH = screen.Y / uiMatrix.M22;
                    float nx = Clamp(mx - dragOffset.X, ScreenMargin, Math.Max(ScreenMargin, uiW - Bounds.Width - ScreenMargin));
                    float ny = Clamp(my - dragOffset.Y, ScreenMargin, Math.Max(ScreenMargin, uiH - Bounds.Height - ScreenMargin));
                    host.SetDraftPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            bool overInteractive = !yieldToVanillaUi && IsOverInteractiveControl(mx, my);
            if (!leftDown)
            {
                leftTail = false;
            }
            else if (clickedToggle || dragging || resizeMode != ResizeMode.None)
            {
                leftTail = true;
            }

            prevLeftDown = leftDown;
            ConsumeLeft = leftTail || clickedToggle || resizeMode != ResizeMode.None || (dragging && leftDown) || (overInteractive && leftDown && !altDown);
            OwnsPointer = dragging || resizeMode != ResizeMode.None || leftTail || clickedToggle || overInteractive;
        }

        internal void Draw(SpriteBatch batch)
        {
            if (!host.Enabled || batch == null || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI || Main.gamePaused)
            {
                Visible = false;
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText?.Value;
            Texture2D pixel = TextureAssets.MagicPixel?.Value;
            if (font == null || pixel == null || pixel.IsDisposed)
            {
                Visible = false;
                return;
            }

            WeaponStatsViewModel model = host.CurrentViewModel;
            if (model == null)
            {
                Visible = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            WeaponStatsPreferences prefs = host.Preferences.Value;
            bool collapsed = prefs.Collapsed;
            bool sourcesExpanded = prefs.SourcesExpanded;
            bool showSummon = prefs.ShowSummonSection;
            int sectionMask = prefs.CollapsedSectionsMask;
            bool speedCollapsed = (sectionMask & WeaponStatsPreferences.SectionSpeed) != 0;
            bool damageCollapsed = (sectionMask & WeaponStatsPreferences.SectionDamage) != 0;
            bool dotCollapsed = (sectionMask & WeaponStatsPreferences.SectionDot) != 0;
            bool summonCollapsed = (sectionMask & WeaponStatsPreferences.SectionSummon) != 0;
            bool defenseCollapsed = (sectionMask & WeaponStatsPreferences.SectionDefense) != 0;
            bool defenseSourcesExpanded = (sectionMask & WeaponStatsPreferences.SectionDefenseSources) == 0;
            bool otherCollapsed = (sectionMask & WeaponStatsPreferences.SectionOther) != 0;

            float unscaledHeight = MeasurePanelHeight(model, collapsed, sourcesExpanded, showSummon, sectionMask);
            lastUnscaledHeight = unscaledHeight;

            // Clamp both horizontal and vertical scale so the panel never exceeds the screen.
            float maxPanelW = Math.Max(180f, uiW - ScreenMargin * 2f);
            float maxPanelH = Math.Max(80f, uiH - ScreenMargin * 2f);
            float maxSx = maxPanelW / PanelWidth;
            float maxSy = unscaledHeight > 1f ? (maxPanelH / unscaledHeight) : maxSx;

            float sx = Math.Min(host.ActiveUiScaleXPercent / 100f, maxSx);
            float sy = Math.Min(host.ActiveUiScaleYPercent / 100f, maxSy);
            float sFont = Math.Min(sx, sy);

            float panelW = PanelWidth * sx;
            float totalHeight = unscaledHeight * sy;
            float padX = Math.Max(6f, PadX * sx);
            float titleH = TitleBarHeight * sy;
            float rowH = RowHeight * sy;
            float secH = SectionHeaderHeight * sy;
            float tScale = TextScale * sFont;
            float sScale = SmallScale * sFont;
            float iconSmall = 16f * sFont;
            float iconWeapon = 18f * sFont;

            WindowPosition pos = host.ActivePosition;
            float x = pos != null ? pos.X : Math.Max(12f, uiW - panelW - 18f);
            float y = pos != null ? pos.Y : 48f;
            x = Clamp(x, ScreenMargin, Math.Max(ScreenMargin, uiW - panelW - ScreenMargin));
            y = Clamp(y, ScreenMargin, Math.Max(ScreenMargin, uiH - totalHeight - ScreenMargin));

            Bounds = new F5Rect(x, y, panelW, totalHeight);
            Visible = true;
            speedHeaderRect = default(F5Rect);
            damageHeaderRect = default(F5Rect);
            dotHeaderRect = default(F5Rect);
            sourcesHeaderRect = default(F5Rect);
            sourcesToggleRect = default(F5Rect);
            summonHeaderRect = default(F5Rect);
            defenseHeaderRect = default(F5Rect);
            defenseSourcesToggleRect = default(F5Rect);
            otherHeaderRect = default(F5Rect);
            saveBaselineBtnRect = default(F5Rect);
            clearBaselineBtnRect = default(F5Rect);

            MouseState hoverMouse = PlayerInput.MouseInfo;
            float hoverMx = hoverMouse.X / matrix.M11;
            float hoverMy = hoverMouse.Y / matrix.M22;
            if (IsOverVanillaInventoryUi(hoverMx, hoverMy, uiW))
            {
                hoverMx = -9999f;
                hoverMy = -9999f;
            }

            float gripSize = Math.Max(14f, 18f * sFont);
            float edgeThickness = 8f;
            if (collapsed)
            {
                resizeCornerRect = default(F5Rect);
                resizeRightRect = default(F5Rect);
                resizeBottomRect = default(F5Rect);
            }
            else
            {
                resizeCornerRect = new F5Rect(Bounds.Right - gripSize, Bounds.Bottom - gripSize, gripSize, gripSize);
                float rightEdgeHeight = Math.Max(0f, Bounds.Height - titleH - gripSize);
                resizeRightRect = new F5Rect(Bounds.Right - edgeThickness, Bounds.Y + titleH, edgeThickness, rightEdgeHeight);
                float bottomEdgeWidth = Math.Max(0f, Bounds.Width - gripSize - edgeThickness);
                resizeBottomRect = new F5Rect(Bounds.X + edgeThickness, Bounds.Bottom - edgeThickness, bottomEdgeWidth, edgeThickness);
            }

            // F5-matched native Terraria 9-slice rounded panel chrome
            Texture2D skin = TextureAssets.InventoryBack?.Value;
            UiSurface.Panel(batch, pixel, Bounds, skin, WindowTint, roundedOuter: true);

            // Title bar
            DrawText(batch, font, "数值统计", x + padX, y + 5f * sy, TitleTextColor, tScale);
            string btnLabel = host.SavedBuildBaseline != null ? "更新基准" : "存基准";
            float bFont = 0.72f * sFont;
            Vector2 bSz = font.MeasureString(btnLabel) * bFont;
            float btnW = Math.Max((host.SavedBuildBaseline != null ? 86f : 72f) * sFont, bSz.X + 18f * sFont);
            float btnH = 22f * sy;
            float titleW = font.MeasureString("数值统计").X * tScale;
            float btnX = x + padX + titleW + 10f * sx;
            float btnY = y + (titleH - btnH) * 0.5f;
            saveBaselineBtnRect = new F5Rect(btnX, btnY, btnW, btnH);
            bool saveHot = saveBaselineBtnRect.Contains(hoverMx, hoverMy);
            UiTheme.DrawGlassPanel(batch, pixel, saveBaselineBtnRect,
                saveHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg,
                saveHot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, false, true);
            DrawText(batch, font, btnLabel, btnX + (btnW - bSz.X) * 0.5f, btnY + (btnH - bSz.Y) * 0.5f + 1f * sy,
                saveHot ? TitleTextColor : ValueCyan, bFont);

            if (host.SavedBuildBaseline != null)
            {
                Vector2 cSz = font.MeasureString("清除") * bFont;
                float clrW = Math.Max(48f * sFont, cSz.X + 14f * sFont);
                float clrX = saveBaselineBtnRect.Right + 6f * sx;
                clearBaselineBtnRect = new F5Rect(clrX, btnY, clrW, btnH);
                bool clrHot = clearBaselineBtnRect.Contains(hoverMx, hoverMy);
                UiTheme.DrawGlassPanel(batch, pixel, clearBaselineBtnRect,
                    clrHot ? UiTheme.BtnOffBg : UiTheme.BtnIdleBg,
                    clrHot ? UiTheme.BtnOffBorder : UiTheme.BtnIdleBorder, false, true);
                DrawText(batch, font, "清除", clrX + (clrW - cSz.X) * 0.5f, btnY + (btnH - cSz.Y) * 0.5f + 1f * sy,
                    clrHot ? ValueOrange : HintTextColor, bFont);
            }

            string hint = collapsed ? "L展开 · 中键拖动" : "L收缩 · 中键拖动 · 拖边缘缩放";
            DrawRightText(batch, font, hint, x + panelW - padX, y + 6f * sy, HintTextColor, sScale);

            if (collapsed)
            {
                return;
            }

            float cursorY = y + titleH;
            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 5f * sy;

            // Inner content surface matching F5's ContentPanel
            float contentBottom = Bounds.Bottom - 35f * sy;
            if (contentBottom > cursorY + 20f * sy)
            {
                UiSurface.Panel(batch, pixel, new F5Rect(x + 6f * sx, cursorY - 2f * sy, panelW - 12f * sx, contentBottom - cursorY + 4f * sy), skin, ContentTint);
            }

            // 1. Weapon Header & Prefix Effects
            if (model.HasWeapon && model.WeaponIconType > 0)
            {
                DrawItemIcon(batch, model.WeaponIconType, x + padX, cursorY + 1f * sy, iconWeapon);
                DrawText(batch, font, model.WeaponHeaderText, x + padX + 24f * sFont, cursorY, ValueWhite, tScale);
            }
            else
            {
                DrawText(batch, font, model.WeaponHeaderText, x + padX, cursorY, HintTextColor, tScale);
            }
            cursorY += rowH;

            DrawText(batch, font, "武器前缀效果", x + padX, cursorY, LabelColor, sScale);
            DrawRightText(batch, font, string.IsNullOrEmpty(model.WeaponPrefixEffectText) ? "无" : model.WeaponPrefixEffectText,
                x + panelW - padX, cursorY, ValueCyan, sScale);
            cursorY += rowH + 2f * sy;

            if (host.SavedBuildBaseline != null)
            {
                DrawBuildComparisonRows(batch, pixel, font, model, host.SavedBuildBaseline, x, panelW, padX, sx, sy, sScale, rowH, ref cursorY);
            }

            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 4f * sy;

            // 2. Attack Speed Section (攻速)
            AttackSpeedResult spd = model.AttackSpeed;
            string spdSummary = !spd.SpeedUnaffected && spd.CurrentThresholdOverflowSpeedPercent >= 4.0f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.000}x · {1}帧 · {2:0.00}/秒 · 溢出{3:0.0}%",
                    spd.EffectiveMultiplier, spd.RoundedUseTimeFrames, spd.AttacksPerSecond, spd.CurrentThresholdOverflowSpeedPercent)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.000}x · {1}帧 · {2:0.00}/秒",
                    spd.EffectiveMultiplier, spd.RoundedUseTimeFrames, spd.AttacksPerSecond);
            DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                ref cursorY, "攻速", speedCollapsed, spdSummary, hoverMx, hoverMy, out speedHeaderRect);

            if (!speedCollapsed)
            {
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "累计攻速倍率",
                    string.Format(CultureInfo.InvariantCulture, "{0:0.000}x", spd.CumulativeMultiplier), ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "攻速加成",
                    FormatSignedPercent(spd.CumulativeBonusPercent, 1), spd.CumulativeBonusPercent >= 0f ? ValueGreen : ValueOrange);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "当前武器攻速系数",
                    spd.SpeedUnaffected ? "不受攻速加成" : string.Format(CultureInfo.InvariantCulture, "×{0:0.##}", spd.WeaponCoefficient),
                    spd.SpeedUnaffected ? HintTextColor : ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "该武器实际吃到",
                    string.Format(CultureInfo.InvariantCulture, "{0:0.000}x  {1}", spd.EffectiveMultiplier, FormatSignedPercent(spd.EffectiveBonusPercent, 1)),
                    ValueCyan);

                string framesValue = spd.ShowSwingFrames
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} (取整 {1})  (实际挥砍帧 {2})", spd.RawUseTimeFrames, spd.RoundedUseTimeFrames, spd.ActualSwingFrames)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0.00} (取整 {1})", spd.RawUseTimeFrames, spd.RoundedUseTimeFrames);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "使用时间/帧", framesValue, ValueWhite);

                string thresholdText;
                Color thresholdColor;
                if (spd.SpeedUnaffected)
                {
                    thresholdText = "无攻速阈值";
                    thresholdColor = HintTextColor;
                }
                else if (spd.IsAtMinimumFrame)
                {
                    thresholdText = "已达最快 1 帧上限";
                    thresholdColor = ValueGold;
                }
                else if (spd.HasNextThreshold)
                {
                    thresholdText = spd.NextThresholdDpsGainPercent >= 0.1f
                        ? string.Format(CultureInfo.InvariantCulture, "再 +{0:0.0}% 攻速 → {1:0.00} (取整 {2}, +{3:0.0}%)",
                            spd.NextThresholdExtraSpeedPercent, spd.NextThresholdRawFrames, spd.NextThresholdRoundedFrames, spd.NextThresholdDpsGainPercent)
                        : string.Format(CultureInfo.InvariantCulture, "再 +{0:0.0}% 攻速 → {1:0.00} (取整 {2})",
                            spd.NextThresholdExtraSpeedPercent, spd.NextThresholdRawFrames, spd.NextThresholdRoundedFrames);
                    thresholdColor = ValueCyan;
                }
                else
                {
                    thresholdText = "-";
                    thresholdColor = HintTextColor;
                }
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "下一阈值", thresholdText, thresholdColor);

                string overflowText;
                Color overflowColor;
                if (spd.SpeedUnaffected || !spd.HasCurrentThresholdFloor)
                {
                    overflowText = "无攻速阈值";
                    overflowColor = HintTextColor;
                }
                else if (spd.CurrentThresholdOverflowSpeedPercent < 0.1f)
                {
                    overflowText = string.Format(CultureInfo.InvariantCulture, "无溢出 (刚好卡住当前 {0} 帧)", spd.RoundedUseTimeFrames);
                    overflowColor = ValueGreen;
                }
                else if (spd.OverflowViolentEquivalents > 0)
                {
                    if (spd.EquippedViolentCount > 0)
                    {
                        int swapCount = Math.Min(spd.OverflowViolentEquivalents, spd.EquippedViolentCount);
                        overflowText = string.Format(
                            CultureInfo.InvariantCulture,
                            "溢出 {0:0.0}% (保底 +{1:0.0}% · 可换{2}个暴力)",
                            spd.CurrentThresholdOverflowSpeedPercent,
                            spd.CurrentThresholdMinSpeedPercent,
                            swapCount);
                        overflowColor = swapCount >= 2 ? ValueOrange : ValueGold;
                    }
                    else
                    {
                        overflowText = string.Format(
                            CultureInfo.InvariantCulture,
                            "溢出 {0:0.0}% (保底 +{1:0.0}% · 约{2}个暴力)",
                            spd.CurrentThresholdOverflowSpeedPercent,
                            spd.CurrentThresholdMinSpeedPercent,
                            spd.OverflowViolentEquivalents);
                        overflowColor = ValueGold;
                    }
                }
                else
                {
                    overflowText = string.Format(
                        CultureInfo.InvariantCulture,
                        "溢出 {0:0.0}% (保底 +{1:0.0}% 不掉帧)",
                        spd.CurrentThresholdOverflowSpeedPercent,
                        spd.CurrentThresholdMinSpeedPercent);
                    overflowColor = LabelColor;
                }
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "当前溢出", overflowText, overflowColor);

                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "每秒攻击次数",
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00}", spd.AttacksPerSecond), ValueWhite);
            }

            cursorY += 2f * sy;
            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 4f * sy;

            // 3. Damage Section (伤害)
            DamageResult dmg = model.Damage;
            string dmgSummary = string.Format(CultureInfo.InvariantCulture, "单发 {0}-{1} · 暴击 {2}%",
                dmg.MinDamage, dmg.MaxDamage, dmg.CritChancePercent);
            DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                ref cursorY, "伤害", damageCollapsed, dmgSummary, hoverMx, hoverMy, out damageHeaderRect);

            if (!damageCollapsed)
            {
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "总伤害倍率",
                    string.Format(CultureInfo.InvariantCulture, "{0:0.000}x", dmg.TotalDamageMultiplier), ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "伤害加成",
                    FormatSignedPercent(dmg.DamageBonusPercent, 1), dmg.DamageBonusPercent >= 0f ? ValueGreen : ValueOrange);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "单次伤害(0.85-1.15)",
                    string.Format(CultureInfo.InvariantCulture, "{0} - {1}", dmg.MinDamage, dmg.MaxDamage), ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "暴击率",
                    string.Format(CultureInfo.InvariantCulture, "{0}%", dmg.CritChancePercent), ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "每秒伤害(原版)",
                    dmg.VanillaDps.ToString(CultureInfo.InvariantCulture), ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "每秒伤害(插件)",
                    dmg.PluginDps.ToString(CultureInfo.InvariantCulture), ValueWhite);
            }

            cursorY += 2f * sy;
            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 4f * sy;

            // 4. DoT Section (减益伤害)
            string dotSummary = string.Format(CultureInfo.InvariantCulture, "当前 {0} · 平均 {1}",
                Math.Round(model.Dot.CurrentDps), Math.Round(model.Dot.AverageDps));
            DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                ref cursorY, "减益伤害 (DoT)", dotCollapsed, dotSummary, hoverMx, hoverMy, out dotHeaderRect);
            if (!dotCollapsed)
            {
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "当前秒伤",
                    Math.Round(model.Dot.CurrentDps).ToString(CultureInfo.InvariantCulture), ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "平均秒伤",
                    Math.Round(model.Dot.AverageDps).ToString(CultureInfo.InvariantCulture), ValueGold);
            }

            cursorY += 2f * sy;
            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 4f * sy;

            // 5. Sources Breakdown Section (加成来源明细)
            string srcSummary = string.Format(CultureInfo.InvariantCulture, "共 {0} 项 (点此或按 I 展开)", model.Sources.Count);
            DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                ref cursorY, "加成来源明细", !sourcesExpanded, srcSummary, hoverMx, hoverMy, out sourcesHeaderRect);

            if (sourcesExpanded)
            {
                sourcesToggleRect = new F5Rect(x + padX, cursorY - 2f * sy, panelW - padX * 2f, rowH);
                string toggleLabel = string.Format(CultureInfo.InvariantCulture, "… 明细共 {0} 项 (点此或按 I 收起)", model.Sources.Count);
                DrawText(batch, font, toggleLabel, x + padX, cursorY, HintTextColor, sScale);
                cursorY += rowH;

                if (model.Sources.Count == 0)
                {
                    DrawText(batch, font, "当前无生效的装备/药水加成", x + padX + 8f * sx, cursorY, HintTextColor, sScale);
                    cursorY += rowH;
                }
                else
                {
                    int maxVisible = Math.Min(model.Sources.Count, 18);
                    for (int i = 0; i < maxVisible; i++)
                    {
                        DrawSourceRowScaled(batch, font, x, panelW, padX, sy, sFont, sScale, iconSmall, cursorY, model.Sources[i]);
                        cursorY += rowH;
                    }
                    if (model.Sources.Count > maxVisible)
                    {
                        DrawText(batch, font, string.Format(CultureInfo.InvariantCulture, "… 另有 {0} 项未显示", model.Sources.Count - maxVisible),
                            x + padX + 20f * sFont, cursorY, HintTextColor, sScale);
                        cursorY += rowH;
                    }
                }
            }

            // 6. Summon Section (召唤类加成)
            if (showSummon && model.Summon != null)
            {
                cursorY += 2f * sy;
                DrawDivider(batch, pixel, x, cursorY, panelW, sx);
                cursorY += 4f * sy;

                string summonSummary = string.Format(CultureInfo.InvariantCulture, "栏位 {0:0.##}/{1} · 仆从伤 {2}",
                    model.Summon.UsedMinionSlots, model.Summon.MaxMinions, FormatSignedPercent(model.Summon.MinionDamageBonusPercent, 1));
                DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                    ref cursorY, "召唤类加成", summonCollapsed, summonSummary, hoverMx, hoverMy, out summonHeaderRect);

                if (!summonCollapsed)
                {
                    DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "最大生效标记数",
                        model.Summon.TagSlots.ToString(CultureInfo.InvariantCulture), ValueWhite);
                    DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "标记持续时间",
                        string.Format(CultureInfo.InvariantCulture, "×{0:0.##} ({1:0.#} 秒)", model.Summon.TagDurationMultiplier, model.Summon.TagDurationSeconds), ValueWhite);
                    DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "鞭子范围",
                        FormatSignedPercent(model.Summon.WhipRangeBonusPercent, 1), ValueWhite);
                    DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "仆从伤害加成",
                        FormatSignedPercent(model.Summon.MinionDamageBonusPercent, 1), ValueGreen);

                    string slotRatio = string.Format(CultureInfo.InvariantCulture, "{0:0.##} / {1}",
                        model.Summon.UsedMinionSlots, model.Summon.MaxMinions);
                    Color slotColor = model.Summon.UsedMinionSlots >= model.Summon.MaxMinions - 0.001f
                        ? ValueGold
                        : (model.Summon.UsedMinionSlots > 0.001f ? ValueCyan : ValueWhite);
                    DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, "仆从栏位 (已用/上限)", slotRatio, slotColor);

                    // Itemized minion slot sources
                    DrawText(batch, font, "栏位来源明细", x + padX, cursorY, HintTextColor, sScale);
                    cursorY += rowH;
                    int maxSlotSrc = Math.Min(model.Summon.SlotSources.Count, 10);
                    for (int i = 0; i < maxSlotSrc; i++)
                    {
                        MinionSlotSourceEntry src = model.Summon.SlotSources[i];
                        float nameX = x + padX;
                        if (src.IsBuffIcon && src.IconId > 0)
                        {
                            DrawBuffIcon(batch, src.IconId, nameX, cursorY + 1f * sy, iconSmall);
                        }
                        else if (!src.IsBuffIcon && src.IconId > 0)
                        {
                            DrawItemIcon(batch, src.IconId, nameX, cursorY + 1f * sy, iconSmall);
                        }
                        DrawText(batch, font, src.DisplayName, nameX + 20f * sFont, cursorY, ValueWhite, sScale);
                        DrawRightText(batch, font, string.Format(CultureInfo.InvariantCulture, "仆从栏位 +{0}", src.SlotsBonus),
                            x + panelW - padX, cursorY, ValueGreen, sScale);
                        cursorY += rowH;
                    }

                    // Active summoned minions and per-minion slot usage
                    if (model.Summon.ActiveMinions.Count > 0)
                    {
                        DrawText(batch, font, "当前召唤物占用", x + padX, cursorY, HintTextColor, sScale);
                        cursorY += rowH;
                        int maxMinionsShown = Math.Min(model.Summon.ActiveMinions.Count, 8);
                        for (int i = 0; i < maxMinionsShown; i++)
                        {
                            ActiveMinionUsageEntry m = model.Summon.ActiveMinions[i];
                            string left = m.Count > 1
                                ? string.Format(CultureInfo.InvariantCulture, "· {0} ×{1}", m.DisplayName, m.Count)
                                : ("· " + m.DisplayName);
                            string right = Math.Abs(m.SlotsPerUnit - 1f) > 0.01f
                                ? string.Format(CultureInfo.InvariantCulture, "占用 {0:0.##} 栏 ({1:0.##}/只)", m.TotalSlots, m.SlotsPerUnit)
                                : string.Format(CultureInfo.InvariantCulture, "占用 {0:0.##} 栏", m.TotalSlots);
                            DrawText(batch, font, left, x + padX + 8f * sx, cursorY, ValueWhite, sScale);
                            DrawRightText(batch, font, right, x + panelW - padX, cursorY, ValueCyan, sScale);
                            cursorY += rowH;
                        }
                    }
                }
            }

            // 7. 防御与生存 (含 Boss 承伤详情 + 防御加成来源明细)
            cursorY += 2f * sy;
            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 4f * sy;
            string defCollapsedSummary = string.Format(
                CultureInfo.InvariantCulture,
                "防御 {0} · 免伤 {1:0.#}% · 血量 {2}",
                dmg.PlayerDefense,
                dmg.PlayerEndurancePercent,
                dmg.PlayerMaxLife);
            DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                ref cursorY, "防御与生存", defenseCollapsed, defCollapsedSummary, hoverMx, hoverMy, out defenseHeaderRect);

            if (!defenseCollapsed)
            {
                string defSummaryLabel = string.Format(
                    CultureInfo.InvariantCulture,
                    "当前防御 / 免伤 (系数 ×{0:0.##})",
                    dmg.DefenseEffectiveness > 0.1f ? dmg.DefenseEffectiveness : 0.5f);
                string defSummaryVal = string.Format(
                    CultureInfo.InvariantCulture,
                    "防御 {0} · 免伤 {1:0.#}% · 回血 +{2:0.0}/秒",
                    dmg.PlayerDefense,
                    dmg.PlayerEndurancePercent,
                    dmg.PlayerLifeRegenPerSecond);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, defSummaryLabel, defSummaryVal, ValueGreen);

                defenseSourcesToggleRect = new F5Rect(x + padX, cursorY - 2f * sy, panelW - padX * 2f, rowH);
                string defToggleLabel = defenseSourcesExpanded
                    ? string.Format(CultureInfo.InvariantCulture, "… 防御来源明细共 {0} 项 (点此收起)", model.DefenseSources.Count)
                    : string.Format(CultureInfo.InvariantCulture, "… 防御来源明细已收起 ({0} 项，点此展开)", model.DefenseSources.Count);
                DrawText(batch, font, defToggleLabel, x + padX, cursorY, HintTextColor, sScale);
                cursorY += rowH;

                if (defenseSourcesExpanded)
                {
                    if (model.DefenseSources.Count == 0)
                    {
                        DrawText(batch, font, "当前无生效的防御/免伤/回血来源", x + padX + 8f * sx, cursorY, HintTextColor, sScale);
                        cursorY += rowH;
                    }
                    else
                    {
                        int maxDefSrc = Math.Min(model.DefenseSources.Count, 14);
                        for (int i = 0; i < maxDefSrc; i++)
                        {
                            DrawDefenseSourceRowScaled(batch, font, x, panelW, padX, sy, sFont, sScale, iconSmall, cursorY, model.DefenseSources[i]);
                            cursorY += rowH;
                        }
                        if (model.DefenseSources.Count > maxDefSrc)
                        {
                            DrawText(batch, font, string.Format(CultureInfo.InvariantCulture, "… 另有 {0} 项未显示", model.DefenseSources.Count - maxDefSrc),
                                x + padX + 20f * sFont, cursorY, HintTextColor, sScale);
                            cursorY += rowH;
                        }
                    }
                }
            }

            // 8. 其他 (幸运伤害期望 + 实时魔力回复)
            cursorY += 2f * sy;
            DrawDivider(batch, pixel, x, cursorY, panelW, sx);
            cursorY += 4f * sy;
            string otherSummary = string.Format(CultureInfo.InvariantCulture, "幸运 {0} · 回蓝 +{1:0.0}/秒",
                FormatSignedPercent(dmg.LuckDamageBonusPercent, 1), dmg.ManaRegenPerSecond);
            DrawCollapsibleSectionHeader(batch, pixel, font, x, panelW, padX, secH, sx, sy, tScale, sScale,
                ref cursorY, "其他", otherCollapsed, otherSummary, hoverMx, hoverMy, out otherHeaderRect);

            if (!otherCollapsed)
            {
                string luckSign = dmg.PlayerLuck >= 0f ? "+" : string.Empty;
                string luckLabel = string.Format(CultureInfo.InvariantCulture, "幸运伤害期望 (幸运 {0}{1:0.00})", luckSign, dmg.PlayerLuck);
                string luckValue = string.Format(CultureInfo.InvariantCulture, "预计 {0}", FormatSignedPercent(dmg.LuckDamageBonusPercent, 1));
                Color luckColor = dmg.LuckDamageBonusPercent > 0.05f ? ValueGreen : (dmg.LuckDamageBonusPercent < -0.05f ? ValueOrange : ValueWhite);
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, luckLabel, luckValue, luckColor);

                string manaLabel = string.Format(
                    CultureInfo.InvariantCulture,
                    "魔力回复 (蓝量 {0}/{1} · 耗蓝 {2:0}%)",
                    dmg.StatMana,
                    dmg.StatManaMax,
                    dmg.ManaCostPercent > 0.1f ? dmg.ManaCostPercent : 100f);
                string manaValue = string.Format(CultureInfo.InvariantCulture, "+{0:0.0}/秒", dmg.ManaRegenPerSecond);
                Color manaColor = dmg.ManaRegenPerSecond > 0.05f ? ValueCyan : HintTextColor;
                DrawKeyValueScaled(batch, font, x, panelW, padX, rowH, sScale, ref cursorY, manaLabel, manaValue, manaColor);
            }

            // 8. Footer (当前武器合计加成)
            float footerY = Bounds.Bottom - 31f * sy;
            UiSurface.Panel(batch, pixel, new F5Rect(x + 6f * sx, footerY, panelW - 12f * sx, 26f * sy), skin, FooterTint);
            DrawText(batch, font, "当前武器合计加成", x + padX, footerY + 4f * sy, ValueWhite, sScale);

            string footerSummary = string.Format(
                CultureInfo.InvariantCulture,
                "伤害 {0}   攻速 {1}   暴击 {2}",
                FormatSignedPercent(model.TotalNonWeaponDamagePercent, 1),
                FormatSignedPercent(model.TotalNonWeaponSpeedPercent, 1),
                FormatSignedPercent(model.TotalNonWeaponCritPercent, 1));
            DrawRightText(batch, font, footerSummary, x + panelW - padX - 8f * sx, footerY + 4f * sy, ValueGold, sScale);

            // Edge & bottom-right resize indicators
            MouseState curMouse = PlayerInput.MouseInfo;
            float curMx = curMouse.X / matrix.M11;
            float curMy = curMouse.Y / matrix.M22;

            bool cornerHot = resizeMode == ResizeMode.Both || resizeCornerRect.Contains(curMx, curMy);
            bool rightHot = resizeMode == ResizeMode.Horizontal || (resizeMode == ResizeMode.None && resizeRightRect.Contains(curMx, curMy));
            bool bottomHot = resizeMode == ResizeMode.Vertical || (resizeMode == ResizeMode.None && resizeBottomRect.Contains(curMx, curMy));

            if (rightHot && resizeRightRect.Height > 4f)
            {
                batch.Draw(pixel, new Rectangle((int)(Bounds.Right - 3f), (int)resizeRightRect.Y, 2, (int)resizeRightRect.Height), ValueGold * 0.85f);
            }
            if (bottomHot && resizeBottomRect.Width > 4f)
            {
                batch.Draw(pixel, new Rectangle((int)resizeBottomRect.X, (int)(Bounds.Bottom - 3f), (int)resizeBottomRect.Width, 2), ValueGold * 0.85f);
            }

            Color gripColor = cornerHot ? ValueGold : (Color.White * 0.55f);
            DrawResizeGrip(batch, pixel, Bounds.Right - 4f, Bounds.Bottom - 4f, gripColor);
        }


        private static bool IsOverVanillaInventoryUi(float mx, float my, float uiW)
        {
            if (Main.editSign || Main.editChest) return true;
            if (!Main.playerInventory) return false;
            if (Main.mouseItem != null && !Main.mouseItem.IsAir) return true;
            if (Main.HoverItem != null && !Main.HoverItem.IsAir) return true;
            if (Main.LocalPlayer != null && Main.LocalPlayer.mouseInterface) return true;

            // Main inventory grid (rows 0-4 + coins/ammo)
            if (mx >= 16f && mx <= 575f && my >= 16f && my <= 262f) return true;
            // Trash / sort / quick-stack buttons just below inventory right side
            if (mx >= 430f && mx <= 575f && my > 262f && my <= 316f) return true;

            // Chest or NPC shop grid + right-side chest action buttons (only when actually open)
            bool hasChestOrShop = (Main.LocalPlayer != null && Main.LocalPlayer.chest != -1) || Main.npcShop > 0;
            if (hasChestOrShop && mx >= 65f && mx <= 640f && my >= 255f && my <= 468f) return true;

            // Guide crafting / Goblin reforge slot area (only when open)
            if ((Main.InGuideCraftMenu || Main.InReforgeMenu) && mx >= 40f && mx <= 245f && my >= 255f && my <= 430f) return true;

            // Right-side equipment / accessory / housing column
            if (mx >= uiW - 210f && my >= 250f) return true;
            return false;
        }

        private bool IsOverInteractiveControl(float mx, float my)
        {
            return resizeCornerRect.Contains(mx, my) ||
                resizeRightRect.Contains(mx, my) ||
                resizeBottomRect.Contains(mx, my) ||
                saveBaselineBtnRect.Contains(mx, my) ||
                clearBaselineBtnRect.Contains(mx, my) ||
                speedHeaderRect.Contains(mx, my) ||
                damageHeaderRect.Contains(mx, my) ||
                dotHeaderRect.Contains(mx, my) ||
                sourcesHeaderRect.Contains(mx, my) ||
                sourcesToggleRect.Contains(mx, my) ||
                summonHeaderRect.Contains(mx, my) ||
                defenseHeaderRect.Contains(mx, my) ||
                defenseSourcesToggleRect.Contains(mx, my) ||
                otherHeaderRect.Contains(mx, my);
        }

        private static void DrawCollapsibleSectionHeader(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            float panelX,
            float panelW,
            float padX,
            float secH,
            float sx,
            float sy,
            float titleScale,
            float summaryScale,
            ref float y,
            string title,
            bool isCollapsed,
            string collapsedSummary,
            float mouseX,
            float mouseY,
            out F5Rect hitRect)
        {
            hitRect = new F5Rect(panelX + 8f * sx, y - 1f * sy, panelW - 16f * sx, secH);
            if (hitRect.Contains(mouseX, mouseY))
            {
                batch.Draw(pixel, new Rectangle((int)hitRect.X, (int)hitRect.Y, (int)hitRect.Width, (int)hitRect.Height), Color.White * 0.08f);
            }
            string headerText = (isCollapsed ? "[+] " : "[-] ") + title;
            DrawText(batch, font, headerText, panelX + padX, y, SectionTitleColor, titleScale);
            if (isCollapsed && !string.IsNullOrEmpty(collapsedSummary))
            {
                DrawRightText(batch, font, collapsedSummary, panelX + panelW - padX, y + 1f * sy, HintTextColor, summaryScale);
            }
            y += secH;
        }

        private float MeasurePanelHeight(WeaponStatsViewModel model, bool collapsed, bool sourcesExpanded, bool showSummon, int sectionMask)
        {
            if (collapsed) return TitleBarHeight + 2f;

            bool speedCollapsed = (sectionMask & WeaponStatsPreferences.SectionSpeed) != 0;
            bool damageCollapsed = (sectionMask & WeaponStatsPreferences.SectionDamage) != 0;
            bool dotCollapsed = (sectionMask & WeaponStatsPreferences.SectionDot) != 0;
            bool summonCollapsed = (sectionMask & WeaponStatsPreferences.SectionSummon) != 0;
            bool defenseCollapsed = (sectionMask & WeaponStatsPreferences.SectionDefense) != 0;
            bool defenseSourcesExpanded = (sectionMask & WeaponStatsPreferences.SectionDefenseSources) == 0;
            bool otherCollapsed = (sectionMask & WeaponStatsPreferences.SectionOther) != 0;

            float h = TitleBarHeight + 5f;
            h += RowHeight * 2f + 6f; // weapon header + prefix line + divider
            if (host != null && host.SavedBuildBaseline != null)
            {
                h += RowHeight * 2f + 6f; // build snapshot comparison 2-row block
            }
            h += SectionHeaderHeight + (speedCollapsed ? 0f : RowHeight * 8f) + 6f; // attack speed section
            h += SectionHeaderHeight + (damageCollapsed ? 0f : RowHeight * 6f) + 6f; // damage section
            h += SectionHeaderHeight + (dotCollapsed ? 0f : RowHeight * 2f) + 6f; // DoT section
            h += SectionHeaderHeight; // sources header
            if (sourcesExpanded)
            {
                int count = model.Sources.Count == 0 ? 1 : Math.Min(model.Sources.Count, 18) + (model.Sources.Count > 18 ? 1 : 0);
                h += RowHeight + count * RowHeight;
            }
            if (showSummon && model.Summon != null)
            {
                h += 6f + SectionHeaderHeight;
                if (!summonCollapsed)
                {
                    int slotRows = Math.Min(model.Summon.SlotSources.Count, 10);
                    int minionRows = model.Summon.ActiveMinions.Count > 0 ? (1 + Math.Min(model.Summon.ActiveMinions.Count, 8)) : 0;
                    h += RowHeight * (6 + slotRows + minionRows);
                }
            }
            // 防御与生存 section
            h += 6f + SectionHeaderHeight;
            if (!defenseCollapsed)
            {
                h += RowHeight * 2f;
                if (defenseSourcesExpanded)
                {
                    int defCount = model.DefenseSources.Count == 0 ? 1 : Math.Min(model.DefenseSources.Count, 14) + (model.DefenseSources.Count > 14 ? 1 : 0);
                    h += defCount * RowHeight;
                }
            }
            h += 6f + SectionHeaderHeight + (otherCollapsed ? 0f : RowHeight * 2f); // 其他 section
            h += 34f; // footer (1 row)
            return h;
        }

        private static void DrawKeyValueScaled(SpriteBatch batch, DynamicSpriteFont font, float panelX, float panelW, float padX, float rowH, float scale, ref float y, string label, string value, Color valueColor)
        {
            DrawText(batch, font, label, panelX + padX, y, LabelColor, scale);
            DrawRightText(batch, font, value, panelX + panelW - padX, y, valueColor, scale);
            y += rowH;
        }


        private void DrawDefenseSourceRowScaled(SpriteBatch batch, DynamicSpriteFont font, float panelX, float panelW, float padX, float sy, float sFont, float scale, float iconSize, float y, DefenseSourceEntry entry)
        {
            float nameX = panelX + padX;
            if (entry.IsBuffIcon && entry.IconId > 0)
            {
                DrawBuffIcon(batch, entry.IconId, nameX, y + 1f * sy, iconSize);
            }
            else if (!entry.IsBuffIcon && entry.Kind != StatSourceKind.AccessoryPrefix && entry.IconId > 0)
            {
                DrawItemIcon(batch, entry.IconId, nameX, y + 1f * sy, iconSize);
            }
            nameX += 20f * sFont;

            DrawText(batch, font, entry.DisplayName, nameX, y, ValueWhite, scale);

            var partTexts = new List<string>(3);
            var partColors = new List<Color>(3);
            if (entry.DefenseBonus != 0)
            {
                string sign = entry.DefenseBonus > 0 ? "+" : "";
                partTexts.Add(string.Format(CultureInfo.InvariantCulture, "防御 {0}{1}", sign, entry.DefenseBonus));
                partColors.Add(entry.DefenseBonus > 0 ? ValueGreen : ValueOrange);
            }
            if (Math.Abs(entry.EnduranceBonusPercent) > 0.05f)
            {
                string sign = entry.EnduranceBonusPercent > 0f ? "+" : "";
                partTexts.Add(string.Format(CultureInfo.InvariantCulture, "免伤 {0}{1:0.#}%", sign, entry.EnduranceBonusPercent));
                partColors.Add(entry.EnduranceBonusPercent > 0f ? ValueCyan : ValueOrange);
            }
            if (Math.Abs(entry.LifeRegenBonusPerSec) >= 0.2f)
            {
                string sign = entry.LifeRegenBonusPerSec > 0f ? "+" : "";
                partTexts.Add(string.Format(CultureInfo.InvariantCulture, "回血 {0}{1:0.0}/秒", sign, entry.LifeRegenBonusPerSec));
                partColors.Add(entry.LifeRegenBonusPerSec > 0f ? ValueGreen : ValueOrange);
            }

            float rightX = panelX + panelW - padX;
            for (int i = partTexts.Count - 1; i >= 0; i--)
            {
                string text = partTexts[i];
                Vector2 sz = font.MeasureString(text) * scale;
                rightX -= sz.X;
                DrawText(batch, font, text, rightX, y, partColors[i], scale);
                if (i > 0)
                {
                    rightX -= 10f * sFont;
                }
            }
        }

        private void DrawSourceRowScaled(SpriteBatch batch, DynamicSpriteFont font, float panelX, float panelW, float padX, float sy, float sFont, float scale, float iconSize, float y, StatSourceEntry entry)
        {
            float nameX = panelX + padX;
            if (entry.IsBuffIcon && entry.IconId > 0)
            {
                DrawBuffIcon(batch, entry.IconId, nameX, y + 1f * sy, iconSize);
            }
            else if (!entry.IsBuffIcon && entry.Kind != StatSourceKind.AccessoryPrefix && entry.IconId > 0)
            {
                DrawItemIcon(batch, entry.IconId, nameX, y + 1f * sy, iconSize);
            }
            nameX += 20f * sFont;

            DrawText(batch, font, entry.DisplayName, nameX, y, ValueWhite, scale);

            var partTexts = new List<string>(3);
            var partColors = new List<Color>(3);
            if (Math.Abs(entry.DamageBonus) > 0.0005f)
            {
                if (entry.IsMultiplicative)
                {
                    float factor = entry.MultiplicativeFactor > 1.001f ? entry.MultiplicativeFactor : 1.10f;
                    partTexts.Add(string.Format(CultureInfo.InvariantCulture, "{0} ×{1:0.00} ({2})", entry.DamageLabel, factor, FormatSignedPercent(entry.DamageBonus * 100f, 1)));
                }
                else
                {
                    partTexts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", entry.DamageLabel, FormatSignedPercent(entry.DamageBonus * 100f, 1)));
                }
                partColors.Add(entry.DamageBonus >= 0f ? ValueGreen : ValueOrange);
            }
            if (Math.Abs(entry.SpeedBonus) > 0.0005f)
            {
                partTexts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", entry.SpeedLabel, FormatSignedPercent(entry.SpeedBonus * 100f, 1)));
                partColors.Add(entry.SpeedBonus >= 0f ? ValueGreen : ValueOrange);
            }
            if (Math.Abs(entry.CritBonus) > 0.05f)
            {
                partTexts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", entry.CritLabel, FormatSignedPercent(entry.CritBonus, 1)));
                partColors.Add(entry.CritBonus >= 0f ? ValueGreen : ValueOrange);
            }

            if (partTexts.Count > 0)
            {
                float rightCursor = panelX + panelW - padX;
                float gap = font.MeasureString("   ").X * scale;
                for (int i = partTexts.Count - 1; i >= 0; i--)
                {
                    string seg = partTexts[i];
                    DrawRightText(batch, font, seg, rightCursor, y, partColors[i], scale);
                    rightCursor -= font.MeasureString(seg).X * scale + gap;
                }
            }
        }

        private static void DrawResizeGrip(SpriteBatch batch, Texture2D pixel, float rightX, float bottomY, Color color)
        {
            for (int line = 0; line < 3; line++)
            {
                int span = 3 + line * 3;
                for (int step = 0; step < span; step++)
                {
                    batch.Draw(pixel, new Rectangle((int)(rightX - step), (int)(bottomY - (span - 1 - step)), 1, 1), color);
                }
            }
        }

        private void DrawItemIcon(SpriteBatch batch, int itemType, float x, float y, float boxSize)
        {
            if (itemType <= 0 || itemType >= TextureAssets.Item.Length) return;
            Texture2D tex;
            if (!itemIconCache.TryGetValue(itemType, out tex) || tex == null || tex.IsDisposed)
            {
                Main.instance.LoadItem(itemType);
                tex = TextureAssets.Item[itemType]?.Value;
                itemIconCache[itemType] = tex;
            }
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;

            Rectangle src = Main.itemAnimations != null && itemType < Main.itemAnimations.Length && Main.itemAnimations[itemType] != null
                ? Main.itemAnimations[itemType].GetFrame(tex)
                : new Rectangle(0, 0, tex.Width, tex.Height);

            float scale = Math.Min(boxSize / Math.Max(1, src.Width), boxSize / Math.Max(1, src.Height));
            float dw = src.Width * scale;
            float dh = src.Height * scale;
            batch.Draw(tex, new Vector2(x + (boxSize - dw) * 0.5f, y + (boxSize - dh) * 0.5f), src, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private void DrawBuffIcon(SpriteBatch batch, int buffType, float x, float y, float boxSize)
        {
            if (buffType <= 0 || buffType >= TextureAssets.Buff.Length) return;
            Texture2D tex;
            if (!buffIconCache.TryGetValue(buffType, out tex) || tex == null || tex.IsDisposed)
            {
                tex = TextureAssets.Buff[buffType]?.Value;
                buffIconCache[buffType] = tex;
            }
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;

            float scale = Math.Min(boxSize / tex.Width, boxSize / tex.Height);
            float dw = tex.Width * scale;
            float dh = tex.Height * scale;
            batch.Draw(tex, new Vector2(x + (boxSize - dw) * 0.5f, y + (boxSize - dh) * 0.5f), null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static void DrawBuildComparisonRows(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            WeaponStatsViewModel model,
            BuildComparisonSnapshot baseline,
            float panelX,
            float panelW,
            float padX,
            float sx,
            float sy,
            float scale,
            float rowH,
            ref float cursorY)
        {
            BuildComparisonSnapshot current = BuildComparisonSnapshot.FromViewModel(model);
            BuildComparisonDelta delta = BuildComparisonDelta.Compare(baseline, current);
            if (delta == null) return;

            float boxX = panelX + 8f * sx;
            float boxW = panelW - 16f * sx;
            float boxH = rowH * 2f + 2f * sy;
            batch.Draw(pixel, new Rectangle((int)boxX, (int)cursorY, Math.Max(1, (int)boxW), Math.Max(1, (int)boxH)), new Rectangle(0, 0, 1, 1), UiTheme.RowBg);

            // Row 1: Baseline name + Theoretical DPS % delta
            string baseName = baseline.WeaponName ?? "基准";
            if (baseName.Length > 18) baseName = baseName.Substring(0, 18) + "..";
            DrawText(batch, font, "对比基准: " + baseName, panelX + padX, cursorY + 1f * sy, UiTheme.Gold, scale);

            string dpsStr = Math.Abs(delta.DpsDeltaPercent) < 0.05f
                ? "理论DPS ±0.0%"
                : string.Format(CultureInfo.InvariantCulture, "理论DPS {0}{1:0.0}%", delta.DpsDeltaPercent >= 0f ? "+" : "-", Math.Abs(delta.DpsDeltaPercent));
            Color dpsCol = Math.Abs(delta.DpsDeltaPercent) < 0.05f
                ? HintTextColor
                : (delta.DpsDeltaPercent > 0f ? ValueGreen : ValueOrange);
            DrawRightText(batch, font, dpsStr, panelX + panelW - padX, cursorY + 1f * sy, dpsCol, scale);
            cursorY += rowH;

            // Row 2: Speed frames transition · Crit · Defense · EHP · (Minions)
            string speedPart = delta.UseTimeTicksDelta == 0
                ? string.Format(CultureInfo.InvariantCulture, "攻速 {0}帧(持平)", delta.CurrentUseTimeTicks)
                : string.Format(CultureInfo.InvariantCulture, "攻速 {0}→{1}帧", delta.BaselineUseTimeTicks, delta.CurrentUseTimeTicks);

            string critPart = delta.CritDeltaPercent == 0
                ? "暴击±0%"
                : string.Format(CultureInfo.InvariantCulture, "暴击{0}{1}%", delta.CritDeltaPercent > 0 ? "+" : "", delta.CritDeltaPercent);

            string defPart = delta.DefenseDelta == 0
                ? "防±0"
                : string.Format(CultureInfo.InvariantCulture, "防{0}{1}", delta.DefenseDelta > 0 ? "+" : "", delta.DefenseDelta);

            string ehpPart = Math.Abs(delta.EhpDeltaPercent) < 0.1f
                ? "EHP±0%"
                : string.Format(CultureInfo.InvariantCulture, "EHP{0}{1:0.0}%", delta.EhpDeltaPercent > 0f ? "+" : "-", Math.Abs(delta.EhpDeltaPercent));

            string summary = speedPart + " · " + critPart + " · " + defPart + " · " + ehpPart;
            if (delta.MaxMinionsDelta != 0)
            {
                summary += string.Format(CultureInfo.InvariantCulture, " · 仆从{0}{1}", delta.MaxMinionsDelta > 0 ? "+" : "", delta.MaxMinionsDelta);
            }

            Color line2Col = delta.DpsDeltaPercent >= 0f && delta.EhpDeltaPercent >= 0f ? ValueWhite : ValueCyan;
            DrawText(batch, font, summary, panelX + padX, cursorY + 1f * sy, line2Col, scale * 0.94f);
            cursorY += rowH + 4f * sy;
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (scale < 0.75f)
            {
                // At small scales / low resolutions, 4-way 2px borders swallow '+' strokes.
                // Use a crisp 1px drop-shadow so '+'/'-' and CJK glyphs remain sharp.
                batch.DrawString(font, text, new Vector2(x + 1f, y + 1f), Color.Black * 0.85f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                batch.DrawString(font, text, new Vector2(x, y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                return;
            }
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static void DrawRightText(SpriteBatch batch, DynamicSpriteFont font, string text, float rightX, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Vector2 size = font.MeasureString(text) * scale;
            DrawText(batch, font, text, rightX - size.X, y, color, scale);
        }

        private static void DrawDivider(SpriteBatch batch, Texture2D pixel, float x, float y, float width, float sx)
        {
            float margin = 6f * sx;
            int w = Math.Max(1, (int)(width - margin * 2f));
            batch.Draw(pixel, new Rectangle((int)(x + margin), (int)y, w, 1), DividerColor);
        }

        private static string FormatSignedPercent(float value, int decimals)
        {
            string format = decimals == 1 ? "0.0" : "0";
            string sign = value >= 0f ? "+ " : "- ";
            return sign + Math.Abs(value).ToString(format, CultureInfo.InvariantCulture) + "%";
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (max < min) return min;
            return value < min ? min : (value > max ? max : value);
        }
    }
}
