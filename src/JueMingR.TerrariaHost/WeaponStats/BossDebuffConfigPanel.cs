using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
    // Floating configuration window styled identically to JueMingR's native F5 panels:
    // InventoryBack deep-navy surface, rounded outer frame, crisp 4-way outlined white text,
    // and bright green/red bottom underline indicators.
    internal sealed class BossDebuffConfigPanel
    {
        private enum ActionKind
        {
            None = 0,
            Close = 1,
            ToggleEnable = 2,
            SelectSlot = 3,
            ToggleTargetBuff = 4,
            ToggleAutoRefresh = 5,
            DecThreshold = 6,
            IncThreshold = 7,
            ToggleWhipTags = 8,
            ToggleMultiPartMode = 9,
            ToggleRegularMobs = 10,
            ToggleFollowBossHead = 11,
            DecScale = 12,
            IncScale = 13,
            DecOpacity = 14,
            IncOpacity = 15,
            ToggleShowFrame = 16
        }

        private struct HitButton
        {
            internal F5Rect Rect;
            internal ActionKind Kind;
            internal int Arg;
        }

        private const float PanelWidth = 516f;
        private const float PadX = 14f;
        private const float TitleBarHeight = 32f;
        private const float ButtonHeight = 26f;

        // Exact tints matching F5Renderer.cs & F5ControlRenderer.cs
        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color ContentTint = new Color(205, 205, 205);
        private static readonly Color RowTint = new Color(232, 232, 232);
        private static Color DividerColor { get { return UiTheme.Divider; } }

        private readonly HostWeaponStats host;
        private readonly List<HitButton> buttons = new List<HitButton>(32);
        private readonly Dictionary<int, Texture2D> iconCache = new Dictionary<int, Texture2D>();

        private bool open;
        private bool prevLeftDown;
        private bool prevEscDown;
        private bool leftTail;
        private bool dragging;
        private Vector2 dragOffset;
        private bool hasCustomPos;
        private float customX;
        private float customY;
        private F5Rect bounds;

        internal bool Visible { get { return open; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal BossDebuffConfigPanel(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Open()
        {
            open = true;
            prevLeftDown = true;
            leftTail = true;
        }

        internal void Close()
        {
            open = false;
            dragging = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            leftTail = false;
            buttons.Clear();
            bounds = default(F5Rect);
        }

        internal void UpdateInteraction(bool canInteract, bool pointerBlockedByHud = false)
        {
            OwnsPointer = false;
            ConsumeLeft = false;
            if (!open) return;

            if (!canInteract || Main.gameMenu || Main.dedServ || Main.mapFullscreen || Main.ingameOptionsWindow)
            {
                Close();
                return;
            }

            bool escDown = Main.keyState.IsKeyDown(Keys.Escape);
            bool escJustPressed = escDown && !prevEscDown;
            prevEscDown = escDown;

            if (escJustPressed)
            {
                Close();
                return;
            }

            if (pointerBlockedByHud)
            {
                dragging = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);
            bool leftJustPressed = leftDown && !prevLeftDown;
            prevLeftDown = leftDown;

            bool inside = bounds.Width > 0f && bounds.Contains(mx, my);
            bool dragHold = middleDown || leftDown;

            if (dragging)
            {
                OwnsPointer = true;
                ConsumeLeft = leftDown;
                if (!dragHold)
                {
                    dragging = false;
                }
                else
                {
                    hasCustomPos = true;
                    customX = Math.Max(8f, Math.Min(Math.Max(8f, uiW - bounds.Width - 8f), mx - dragOffset.X));
                    customY = Math.Max(8f, Math.Min(Math.Max(8f, uiH - bounds.Height - 8f), my - dragOffset.Y));
                }
                return;
            }

            if (leftTail)
            {
                ConsumeLeft = true;
                OwnsPointer = true;
                if (!leftDown) leftTail = false;
                return;
            }

            if (inside)
            {
                OwnsPointer = true;
                if (leftDown) ConsumeLeft = true;
            }

            if (inside && (middleDown || (leftJustPressed && altDown)))
            {
                dragging = true;
                dragOffset = new Vector2(mx - bounds.X, my - bounds.Y);
                return;
            }

            if (leftJustPressed && inside)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].Rect.Contains(mx, my))
                    {
                        Execute(buttons[i].Kind, buttons[i].Arg);
                        leftTail = true;
                        ConsumeLeft = true;
                        OwnsPointer = true;
                        return;
                    }
                }

                // Drag config panel by title bar
                if (my >= bounds.Y && my <= bounds.Y + TitleBarHeight)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - bounds.X, my - bounds.Y);
                }
            }
        }

        internal void Draw(SpriteBatch batch)
        {
            if (!open || batch == null || host == null) return;
            DynamicSpriteFont font = FontAssets.MouseText == null ? null : FontAssets.MouseText.Value;
            Texture2D pixel = TextureAssets.MagicPixel == null ? null : TextureAssets.MagicPixel.Value;
            Texture2D skin = TextureAssets.InventoryBack == null ? null : TextureAssets.InventoryBack.Value;
            if (font == null || pixel == null || skin == null) return;

            buttons.Clear();

            WeaponStatsPreferences prefs = host.Preferences.Value;
            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            const float panelHeight = 422f;
            Matrix drawMatrix = Main.UIScaleMatrix;
            if (drawMatrix.M11 <= 0f || drawMatrix.M22 <= 0f) return;
            Vector2 screen = ScreenSize();
            float uiW = screen.X / drawMatrix.M11;
            float uiH = screen.Y / drawMatrix.M22;
            float x = hasCustomPos ? customX : (uiW - PanelWidth) * 0.5f;
            float y = hasCustomPos ? customY : (uiH - panelHeight) * 0.5f;
            x = Math.Max(8f, Math.Min(Math.Max(8f, uiW - PanelWidth - 8f), x));
            y = Math.Max(8f, Math.Min(Math.Max(8f, uiH - panelHeight - 8f), y));

            bounds = new F5Rect(x, y, PanelWidth, panelHeight);
            MouseState drawMouse = PlayerInput.MouseInfo;
            float mx = drawMatrix.M11 > 0f ? drawMouse.X / drawMatrix.M11 : drawMouse.X;
            float my = drawMatrix.M22 > 0f ? drawMouse.Y / drawMatrix.M22 : drawMouse.Y;

            // Main F5-style deep-navy window with rounded outer corners
            UiSurface.Panel(batch, pixel, bounds, skin, WindowTint, true);

            // Title bar
            DrawText(batch, font, "Boss 减益倒计时与副手补挂配置", x + PadX, y + 7f, Color.White, 0.80f);
            DrawButton(batch, pixel, skin, font, new F5Rect(x + PanelWidth - PadX - 52f, y + 5f, 52f, 22f), "关闭", Color.White, mx, my, ActionKind.Close, 0, null);

            float curY = y + TitleBarHeight + 2f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
            curY += 8f;

            // Inner content surface matching F5 ContentPanel
            float contentW = PanelWidth - PadX * 2f;
            var contentRect = new F5Rect(x + PadX, curY, contentW, panelHeight - (curY - y) - 12f);
            UiSurface.Panel(batch, pixel, contentRect, skin, ContentTint);

            float innerX = contentRect.X + 10f;
            float innerW = contentRect.Width - 20f;
            curY = contentRect.Y + 10f;

            // Row 1: Enable switch + Whip tag toggle + Regular mobs toggle
            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX, curY, 146f, ButtonHeight),
                prefs.BossDebuffEnabled ? "监控面板: 开启" : "监控面板: 关闭",
                Color.White,
                mx, my, ActionKind.ToggleEnable, 0,
                prefs.BossDebuffEnabled ? Color.LightGreen : Color.IndianRed);

            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX + 154f, curY, 146f, ButtonHeight),
                prefs.BossDebuffTrackWhipTags ? "鞭子标记: 显示" : "鞭子标记: 隐藏",
                Color.White,
                mx, my, ActionKind.ToggleWhipTags, 0,
                prefs.BossDebuffTrackWhipTags ? Color.LightGreen : Color.IndianRed);

            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX + 308f, curY, 160f, ButtonHeight),
                prefs.BossDebuffTrackRegularMobs ? "小怪监控: 开启" : "小怪监控: 仅Boss/迷你",
                Color.White,
                mx, my, ActionKind.ToggleRegularMobs, 0,
                prefs.BossDebuffTrackRegularMobs ? Color.LightGreen : Color.IndianRed);

            curY += ButtonHeight + 8f;

            // Row 2: Multi-part Boss evaluation mode + Display position mode (Follow Boss Head / Free Position)
            bool allParts = prefs.BossDebuffMultiPartMode == (int)BossDebuffMultiPartMode.AllParts;
            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX, curY, 224f, ButtonHeight),
                allParts ? "多部位Boss: 全部位(任一缺失即补)" : "多部位Boss: 仅当前锁定部位",
                Color.White,
                mx, my, ActionKind.ToggleMultiPartMode, 0,
                allParts ? (Color?)Color.LightGreen : Color.LightSkyBlue);

            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX + 232f, curY, 236f, ButtonHeight),
                prefs.BossDebuffFollowBossHead ? "显示位置: 跟随Boss头顶" : "显示位置: 任意位置",
                Color.White,
                mx, my, ActionKind.ToggleFollowBossHead, 0,
                prefs.BossDebuffFollowBossHead ? (Color?)Color.LightGreen : Color.LightSkyBlue);

            curY += ButtonHeight + 8f;

            // Row 3: Size scale, Opacity, and Backdrop Frame visibility
            DrawText(batch, font, "大小:", innerX, curY + 4f, Color.White, 0.70f);
            DrawButton(batch, pixel, skin, font, new F5Rect(innerX + 36f, curY, 24f, ButtonHeight), "-", Color.White, mx, my, ActionKind.DecScale, 0, null);
            string scaleText = prefs.BossDebuffScalePercent.ToString(CultureInfo.InvariantCulture) + "%";
            Vector2 scaleSz = font.MeasureString(scaleText) * 0.72f;
            DrawText(batch, font, scaleText, innerX + 60f + (42f - scaleSz.X) * 0.5f, curY + 4f, Color.Gold, 0.72f);
            DrawButton(batch, pixel, skin, font, new F5Rect(innerX + 102f, curY, 24f, ButtonHeight), "+", Color.White, mx, my, ActionKind.IncScale, 0, null);

            DrawText(batch, font, "透明度:", innerX + 138f, curY + 4f, Color.White, 0.70f);
            DrawButton(batch, pixel, skin, font, new F5Rect(innerX + 188f, curY, 24f, ButtonHeight), "-", Color.White, mx, my, ActionKind.DecOpacity, 0, null);
            string opacityText = prefs.BossDebuffOpacityPercent.ToString(CultureInfo.InvariantCulture) + "%";
            Vector2 opacitySz = font.MeasureString(opacityText) * 0.72f;
            DrawText(batch, font, opacityText, innerX + 212f + (42f - opacitySz.X) * 0.5f, curY + 4f, Color.Gold, 0.72f);
            DrawButton(batch, pixel, skin, font, new F5Rect(innerX + 254f, curY, 24f, ButtonHeight), "+", Color.White, mx, my, ActionKind.IncOpacity, 0, null);

            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX + 292f, curY, 176f, ButtonHeight),
                prefs.BossDebuffShowFrame ? "面板边框: 显示" : "面板边框: 隐藏",
                Color.White,
                mx, my, ActionKind.ToggleShowFrame, 0,
                prefs.BossDebuffShowFrame ? (Color?)Color.LightGreen : Color.IndianRed);

            curY += ButtonHeight + 10f;

            // Section: Multi-select Target Debuffs
            DrawText(batch, font, "补挂目标减益 (可多选，自动识别武器与装有对应弹药的射手武器)", innerX, curY, Color.Gold, 0.70f);
            curY += 20f;
            float buffX = innerX;
            float buffW = (innerW - 18f) / 4f;
            for (int i = 0; i < BossDebuffCatalog.MultiSelectBuffIds.Length; i++)
            {
                int buffId = BossDebuffCatalog.MultiSelectBuffIds[i];
                bool selected = BossDebuffCatalog.IsBuffSelectedInMask(prefs.OffhandDebuffMask, buffId);
                string label = BossDebuffCatalog.GetTargetBuffDisplayName(buffId);
                DrawButton(
                    batch, pixel, skin, font,
                    new F5Rect(buffX, curY, buffW, ButtonHeight),
                    label,
                    selected ? Color.Gold : Color.White,
                    mx, my, ActionKind.ToggleTargetBuff, buffId,
                    selected ? (Color?)Color.LightGreen : null);
                buffX += buffW + 6f;
            }
            curY += ButtonHeight + 10f;

            // Section: Fallback / Fixed Offhand Slot
            List<OffhandRefreshCandidate> candidates = BossDebuffTracker.CollectCandidates(player, prefs.OffhandDebuffSlot, prefs.OffhandDebuffMask);

            string slotSummary = prefs.OffhandDebuffSlot == WeaponStatsPreferences.AutoOffhandSlot
                ? "备用副手槽位: 自动识别 (武器 / 灵液等弹药射手武器)"
                : "备用副手槽位: 固定 [" + DisplaySlot(prefs.OffhandDebuffSlot) + "] (仅单选未匹配武器时兜底)";
            DrawText(batch, font, slotSummary, innerX, curY, Color.Gold, 0.70f);
            curY += 20f;

            float slotX = innerX;
            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(slotX, curY, 54f, ButtonHeight),
                "自动",
                prefs.OffhandDebuffSlot == WeaponStatsPreferences.AutoOffhandSlot ? Color.Gold : Color.White,
                mx, my, ActionKind.SelectSlot, WeaponStatsPreferences.AutoOffhandSlot,
                prefs.OffhandDebuffSlot == WeaponStatsPreferences.AutoOffhandSlot ? (Color?)Color.LightGreen : null);
            slotX += 58f;
            float singleW = 37f;
            for (int slot = 0; slot < 10; slot++)
            {
                bool selected = prefs.OffhandDebuffSlot == slot;
                var rect = new F5Rect(slotX, curY, singleW, ButtonHeight);
                DrawButton(
                    batch, pixel, skin, font, rect,
                    DisplaySlot(slot),
                    selected ? Color.Gold : Color.White,
                    mx, my, ActionKind.SelectSlot, slot,
                    selected ? (Color?)Color.LightGreen : null);
                slotX += singleW + 4f;
            }
            curY += ButtonHeight + 8f;

            // Preview box of matched vs missing weapons
            var previewRect = new F5Rect(innerX, curY, innerW, 28f);
            UiSurface.Panel(batch, pixel, previewRect, skin, RowTint);
            int firstItemId = 0;
            var readySb = new StringBuilder();
            var missingSb = new StringBuilder();
            for (int i = 0; i < candidates.Count; i++)
            {
                OffhandRefreshCandidate c = candidates[i];
                if (c.HotbarSlot >= 0)
                {
                    if (firstItemId == 0) firstItemId = c.WeaponItemId;
                    if (readySb.Length > 0) readySb.Append(" | ");
                    readySb.Append(c.BuffName);
                    readySb.Append(":[");
                    readySb.Append(DisplaySlot(c.HotbarSlot));
                    readySb.Append("]");
                    readySb.Append(TrimName(c.WeaponName, 6));
                    if (c.SourceKind == "弹药") readySb.Append("(弹)");
                }
                else
                {
                    if (missingSb.Length > 0) missingSb.Append("/");
                    missingSb.Append(c.BuffName);
                }
            }
            if (readySb.Length > 0)
            {
                DrawItemIcon(batch, firstItemId, previewRect.X + 8f, previewRect.Y + 4f, 20f);
                string summary = "已就绪: " + readySb.ToString();
                if (missingSb.Length > 0) summary += "  (未持有: " + missingSb.ToString() + ")";
                DrawText(batch, font, summary, previewRect.X + 34f, previewRect.Y + 6f, Color.White, 0.68f);
            }
            else
            {
                DrawText(batch, font, "未检测到匹配副手: 请放入黄金雨/双足翼龙怒气/诅咒焰，或携带灵液/咒火/毒液弹药与枪弓", previewRect.X + 8f, previewRect.Y + 6f, new Color(255, 215, 145), 0.65f);
            }
            curY += 36f;

            // Section: Trigger mode + Threshold
            DrawButton(
                batch, pixel, skin, font,
                new F5Rect(innerX, curY, 212f, ButtonHeight),
                prefs.OffhandAutoRefresh ? "补挂模式: 攻击时自动补挂" : "补挂模式: 仅快捷键手动",
                Color.White,
                mx, my, ActionKind.ToggleAutoRefresh, 0,
                prefs.OffhandAutoRefresh ? Color.LightGreen : Color.IndianRed);

            DrawText(batch, font, "补挂阈值:", innerX + 224f, curY + 4f, Color.White, 0.72f);
            DrawButton(batch, pixel, skin, font, new F5Rect(innerX + 296f, curY, 28f, ButtonHeight), "-", Color.White, mx, my, ActionKind.DecThreshold, 0, null);
            DrawText(batch, font, prefs.OffhandThresholdSeconds.ToString(CultureInfo.InvariantCulture) + " 秒", innerX + 332f, curY + 4f, Color.Gold, 0.76f);
            DrawButton(batch, pixel, skin, font, new F5Rect(innerX + 374f, curY, 28f, ButtonHeight), "+", Color.White, mx, my, ActionKind.IncThreshold, 0, null);

            curY += ButtonHeight + 12f;
            batch.Draw(pixel, new Rectangle((int)innerX, (int)curY, (int)innerW, 1), DividerColor);
            curY += 8f;

            DrawText(batch, font, "快捷键: 在 F5「战斗 -> Boss减益补挂」最右侧小键盘图标绑定一键补挂热键", innerX, curY, new Color(215, 228, 248), 0.66f);
            curY += 18f;
            DrawText(batch, font, "位置调整: 任意位置下 Alt+左键/中键拖动，Alt+右键归位血条右侧（开配置时左键可拖）", innerX, curY, new Color(195, 210, 232), 0.65f);
        }

        private void Execute(ActionKind kind, int arg)
        {
            if (host == null || !host.CanConfigure) return;
            WeaponStatsPreferences prefs = host.Preferences.Value;
            switch (kind)
            {
                case ActionKind.Close:
                    Close();
                    break;
                case ActionKind.ToggleEnable:
                    host.SetBossDebuffEnabled(!prefs.BossDebuffEnabled);
                    break;
                case ActionKind.SelectSlot:
                    host.SetOffhandDebuffSlot(arg);
                    break;
                case ActionKind.ToggleTargetBuff:
                    host.ToggleOffhandDebuffMask(arg);
                    break;
                case ActionKind.ToggleAutoRefresh:
                    host.SetOffhandAutoRefresh(!prefs.OffhandAutoRefresh);
                    break;
                case ActionKind.DecThreshold:
                    host.SetOffhandThresholdSeconds(prefs.OffhandThresholdSeconds - 1);
                    break;
                case ActionKind.IncThreshold:
                    host.SetOffhandThresholdSeconds(prefs.OffhandThresholdSeconds + 1);
                    break;
                case ActionKind.ToggleWhipTags:
                    host.SetBossDebuffTrackWhipTags(!prefs.BossDebuffTrackWhipTags);
                    break;
                case ActionKind.ToggleMultiPartMode:
                    host.SetBossDebuffMultiPartMode(prefs.BossDebuffMultiPartMode == 1 ? 0 : 1);
                    break;
                case ActionKind.ToggleRegularMobs:
                    host.SetBossDebuffTrackRegularMobs(!prefs.BossDebuffTrackRegularMobs);
                    break;
                case ActionKind.ToggleFollowBossHead:
                    host.SetBossDebuffFollowBossHead(!prefs.BossDebuffFollowBossHead);
                    break;
                case ActionKind.DecScale:
                    host.SetBossDebuffScalePercent(prefs.BossDebuffScalePercent - 10);
                    break;
                case ActionKind.IncScale:
                    host.SetBossDebuffScalePercent(prefs.BossDebuffScalePercent + 10);
                    break;
                case ActionKind.DecOpacity:
                    host.SetBossDebuffOpacityPercent(prefs.BossDebuffOpacityPercent - 10);
                    break;
                case ActionKind.IncOpacity:
                    host.SetBossDebuffOpacityPercent(prefs.BossDebuffOpacityPercent + 10);
                    break;
                case ActionKind.ToggleShowFrame:
                    host.SetBossDebuffShowFrame(!prefs.BossDebuffShowFrame);
                    break;
            }
        }

        private void DrawButton(
            SpriteBatch batch,
            Texture2D pixel,
            Texture2D skin,
            DynamicSpriteFont font,
            F5Rect rect,
            string text,
            Color color,
            float mx,
            float my,
            ActionKind kind,
            int arg,
            Color? underlineColor)
        {
            bool hot = rect.Contains(mx, my);
            bool isOn = underlineColor.HasValue && underlineColor.Value == Color.LightGreen;
            bool isOff = underlineColor.HasValue && underlineColor.Value == Color.IndianRed;
            Color bg = isOn ? (hot ? UiTheme.BtnOnHoverBg : UiTheme.BtnOnBg)
                : (isOff ? (hot ? UiTheme.BtnOffHoverBg : UiTheme.BtnOffBg)
                : (underlineColor.HasValue ? UiTheme.NavActiveBg : (hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg)));
            Color bd = isOn ? UiTheme.BtnOnBorder
                : (isOff ? UiTheme.BtnOffBorder
                : (underlineColor.HasValue ? underlineColor.Value : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder)));
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, topAccent: false, chamfered: true);
            buttons.Add(new HitButton { Rect = rect, Kind = kind, Arg = arg });

            Vector2 sz = font.MeasureString(text) * 0.72f;
            float tx = rect.X + (rect.Width - sz.X) * 0.5f;
            float ty = rect.Y + (rect.Height - sz.Y) * 0.5f + 1f;
            DrawText(batch, font, text, tx, ty, isOn ? UiTheme.BtnOnText : (isOff ? UiTheme.BtnOffText : color), 0.72f);

            if (underlineColor.HasValue)
            {
                float uw = Math.Max(14f, Math.Min(rect.Width - 14f, sz.X));
                float ux = rect.X + (rect.Width - uw) * 0.5f;
                float uy = rect.Bottom - 3f;
                batch.Draw(pixel, new Vector2(ux, uy), new Rectangle(0, 0, 1, 1), bd,
                    0f, Vector2.Zero, new Vector2(uw, 2f), SpriteEffects.None, 0f);
            }
        }

        private void DrawItemIcon(SpriteBatch batch, int itemType, float x, float y, float boxSize)
        {
            if (itemType <= 0 || TextureAssets.Item == null || itemType >= TextureAssets.Item.Length) return;
            Texture2D tex;
            if (!iconCache.TryGetValue(itemType, out tex) || tex == null || tex.IsDisposed)
            {
                Main.instance.LoadItem(itemType);
                tex = TextureAssets.Item[itemType]?.Value;
                iconCache[itemType] = tex;
            }
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;
            float scale = Math.Min(boxSize / Math.Max(1, tex.Width), boxSize / Math.Max(1, tex.Height));
            float dw = tex.Width * scale;
            float dh = tex.Height * scale;
            batch.Draw(tex, new Vector2(x + (boxSize - dw) * 0.5f, y + (boxSize - dh) * 0.5f), null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static string DisplaySlot(int slot)
        {
            return slot == 9 ? "0" : (slot + 1).ToString(CultureInfo.InvariantCulture);
        }

        private static string TrimName(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Length > maxLen ? text.Substring(0, maxLen) : text;
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
