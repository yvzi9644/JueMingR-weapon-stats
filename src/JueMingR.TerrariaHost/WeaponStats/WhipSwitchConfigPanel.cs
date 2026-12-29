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
    // Floating native-styled configuration window for customizing the per-whip
    // attack-count rotation cycle.
    internal sealed class WhipSwitchConfigPanel
    {
        private enum ActionKind
        {
            None = 0,
            Close = 1,
            ToggleEnable = 2,
            AutoFill = 3,
            ClearAll = 4,
            AddHotbarWhip = 5,
            StepDecHits = 6,
            StepIncHits = 7,
            StepMoveUp = 8,
            StepMoveDown = 9,
            StepRemove = 10,
            ToggleReturnToFirst = 11,
            StepToggleRole = 12,
            CycleRetryCooldownFrames = 13,
            ToggleSmartUseCustomList = 14,
            CycleRefreshFrames = 15,
            ToggleSingleSlotSpeedBuff = 16,
            ToggleSkipSpeedWhipWhileBuffActive = 17
        }

        private struct HitButton
        {
            internal F5Rect Rect;
            internal ActionKind Kind;
            internal int Arg;
        }

        private const float PanelWidth = 556f;
        private const float PadX = 14f;
        private const float TitleBarHeight = 32f;
        private const float StrategyHeight = 62f;
        private const float RowHeight = 28f;
        private const float ButtonHeight = 22f;

        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color ContentTint = new Color(200, 205, 218);
        private static readonly Color ButtonTint = new Color(180, 190, 212);
        private static readonly Color ButtonHoverTint = new Color(235, 218, 150);
        private static Color DividerColor { get { return UiTheme.Divider; } }

        private readonly HostWeaponStats host;
        private readonly List<HitButton> buttons = new List<HitButton>(48);
        private readonly Dictionary<int, Texture2D> iconCache = new Dictionary<int, Texture2D>();

        private bool open;
        private bool prevLeftDown;
        private bool prevEscDown;
        private bool leftTail;
        private F5Rect bounds;

        internal bool Visible { get { return open; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal WhipSwitchConfigPanel(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Open()
        {
            open = true;
            prevLeftDown = true; // consume the click that opened this panel
            leftTail = true;
        }

        internal void Close()
        {
            open = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            leftTail = false;
            buttons.Clear();
            bounds = default(F5Rect);
        }

        internal void UpdateInteraction(bool inputActive)
        {
            if (!open)
            {
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                return;
            }

            if (!inputActive || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.gamePaused ||
                (Main.instance == null || !Main.instance.IsActive) || !FocusHelper.IsSelectedApplication)
            {
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                prevLeftDown = false;
                prevEscDown = false;
                return;
            }

            bool escDown = Main.keyState.IsKeyDown(Keys.Escape);
            if (escDown && !prevEscDown)
            {
                Close();
                prevEscDown = true;
                return;
            }
            prevEscDown = escDown;

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool inside = bounds.Contains(mx, my);

            if (inside && leftDown && !prevLeftDown)
            {
                for (int i = buttons.Count - 1; i >= 0; i--)
                {
                    if (buttons[i].Rect.Contains(mx, my))
                    {
                        ExecuteAction(buttons[i].Kind, buttons[i].Arg);
                        break;
                    }
                }
            }

            if (!leftDown)
            {
                leftTail = false;
            }
            else if (inside)
            {
                leftTail = true;
            }

            prevLeftDown = leftDown;
            ConsumeLeft = leftTail || (inside && leftDown);
            OwnsPointer = inside || leftTail;
        }

        internal void Draw(SpriteBatch batch)
        {
            if (!open || batch == null || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI || Main.gamePaused)
            {
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText?.Value;
            Texture2D pixel = TextureAssets.MagicPixel?.Value;
            Texture2D skin = TextureAssets.InventoryBack?.Value;
            if (font == null || pixel == null || pixel.IsDisposed) return;

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            List<int> hotbarWhips = CollectHotbarWhips(player);
            List<WhipCycleStep> steps = WhipCycleCodec.Parse(host.WhipCycle);

            int hotbarRows = hotbarWhips.Count == 0 ? 1 : (hotbarWhips.Count + 1) / 2;
            int stepRows = Math.Max(1, steps.Count);
            float totalH = TitleBarHeight + 8f + StrategyHeight + 8f + 22f + hotbarRows * RowHeight + 12f + 22f + stepRows * RowHeight + 48f;
            float panelW = Math.Min(PanelWidth, Math.Max(340f, uiW - 24f));
            float x = Math.Max(12f, (uiW - panelW) * 0.5f);
            float y = Math.Max(12f, (uiH - totalH) * 0.5f);
            bounds = new F5Rect(x, y, panelW, totalH);
            buttons.Clear();

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;

            UiTheme.DrawGlassPanel(batch, pixel, bounds, UiTheme.WinBg, UiTheme.WinBorder, topAccent: true, chamfered: true);

            // Title bar
            DrawText(batch, font, "自动切鞭配置（逐鞭自定义 轮切 / 补标）", x + PadX, y + 6f, Color.Gold, 0.82f);
            int maxTags = player != null && player.active ? Math.Max(1, player.maxTagEffects) : 1;
            DrawText(batch, font, "标记位: " + maxTags.ToString(CultureInfo.InvariantCulture), x + panelW - PadX - 134f, y + 8f, UiTheme.TopAccent, 0.72f);
            F5Rect closeRect = new F5Rect(x + panelW - PadX - 52f, y + 5f, 52f, ButtonHeight);
            DrawButton(batch, pixel, skin, font, closeRect, "关闭", Color.White, mx, my, ActionKind.Close, 0);

            float cursorY = y + TitleBarHeight;
            batch.Draw(pixel, new Rectangle((int)(x + 8f), (int)cursorY, (int)(panelW - 16f), 1), DividerColor);
            cursorY += 8f;

            // Inner content area
            float contentH = totalH - TitleBarHeight - 48f;
            UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(x + 8f, cursorY - 2f, panelW - 16f, contentH), UiTheme.RowBg, UiTheme.RowBorder, topAccent: false, chamfered: true);

            // Global Strategy Block (2 rows)
            string srcTxt = host.WhipSmartUseCustomList ? "未列鞭: 忽略" : "未列鞭: 自动补标";
            string refSec = (host.WhipSmartRefreshFrames / 60f).ToString("0.0", CultureInfo.InvariantCulture) + "秒";
            string refTxt = "提前补标: " + refSec;
            int cdFrames = host.WhipSmartRetryCooldownFrames;
            string cdTxt = cdFrames <= 0
                ? "未标中CD: 无CD"
                : ("未标中CD: " + (cdFrames / 60f).ToString("0.0", CultureInfo.InvariantCulture) + "秒");

            DrawChoiceButton(batch, pixel, font, new F5Rect(x + PadX, cursorY + 1f, 146f, ButtonHeight + 2f), srcTxt, !host.WhipSmartUseCustomList, mx, my, ActionKind.ToggleSmartUseCustomList);
            DrawChoiceButton(batch, pixel, font, new F5Rect(x + PadX + 154f, cursorY + 1f, 134f, ButtonHeight + 2f), refTxt, true, mx, my, ActionKind.CycleRefreshFrames);
            DrawChoiceButton(batch, pixel, font, new F5Rect(x + PadX + 296f, cursorY + 1f, 140f, ButtonHeight + 2f), cdTxt, cdFrames > 0, mx, my, ActionKind.CycleRetryCooldownFrames);
            cursorY += 30f;

            string spdTxt = host.WhipSmartSingleSlotSpeedBuff ? "1槽续攻速: 开" : "1槽续攻速: 关";
            string retText = host.WhipReturnToFirst ? "停攻回首鞭: 开" : "停攻回首鞭: 关";
            string skipSpdTxt = host.WhipSmartSkipSpeedWhipWhileBuffActive ? "攻速期不补鞭: 开" : "攻速期不补鞭: 关";
            DrawChoiceButton(batch, pixel, font, new F5Rect(x + PadX, cursorY + 1f, 128f, ButtonHeight + 2f), spdTxt, host.WhipSmartSingleSlotSpeedBuff, mx, my, ActionKind.ToggleSingleSlotSpeedBuff);
            DrawChoiceButton(batch, pixel, font, new F5Rect(x + PadX + 136f, cursorY + 1f, 134f, ButtonHeight + 2f), retText, host.WhipReturnToFirst, mx, my, ActionKind.ToggleReturnToFirst);
            DrawChoiceButton(batch, pixel, font, new F5Rect(x + PadX + 278f, cursorY + 1f, 158f, ButtonHeight + 2f), skipSpdTxt, host.WhipSmartSkipSpeedWhipWhileBuffActive, mx, my, ActionKind.ToggleSkipSpeedWhipWhileBuffActive);
            cursorY += 32f;
            batch.Draw(pixel, new Rectangle((int)(x + 12f), (int)cursorY, (int)(panelW - 24f), 1), DividerColor);
            cursorY += 8f;

            // Section 1: Hotbar whips (click to append)
            DrawText(batch, font, "快捷栏中的鞭子（点击加入下方列表，最多 8 个）", x + PadX, cursorY + 2f, Color.LightSkyBlue, 0.75f);
            cursorY += 22f;

            if (hotbarWhips.Count == 0)
            {
                DrawText(batch, font, "当前快捷栏（1-0 格）未检测到鞭子，请先将鞭子放入快捷栏。", x + PadX + 6f, cursorY + 4f, new Color(210, 215, 228), 0.74f);
                cursorY += RowHeight;
            }
            else
            {
                float colW = (panelW - PadX * 2f - 8f) * 0.5f;
                for (int i = 0; i < hotbarWhips.Count; i++)
                {
                    int slot = hotbarWhips[i];
                    int col = i % 2;
                    int row = i / 2;
                    float bx = x + PadX + col * (colW + 8f);
                    float by = cursorY + row * RowHeight;
                    F5Rect btnRect = new F5Rect(bx, by, colW, ButtonHeight + 2f);
                    bool hot = btnRect.Contains(mx, my);
                    UiTheme.DrawGlassPanel(batch, pixel, btnRect, hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, topAccent: false, chamfered: true);
                    buttons.Add(new HitButton { Rect = btnRect, Kind = ActionKind.AddHotbarWhip, Arg = slot });

                    Item item = player.inventory[slot];
                    DrawItemIcon(batch, item.type, bx + 5f, by + 3f, 18f);
                    string label = string.Format(CultureInfo.InvariantCulture, "[{0}格] {1}", DisplaySlotNumber(slot), Lang.GetItemNameValue(item.type));
                    DrawText(batch, font, label, bx + 26f, by + 4f, Color.White, 0.74f);
                }
                cursorY += hotbarRows * RowHeight;
            }

            cursorY += 10f;
            batch.Draw(pixel, new Rectangle((int)(x + 12f), (int)cursorY, (int)(panelW - 24f), 1), DividerColor);
            cursorY += 6f;

            // Section 2: Per-whip unified list
            DrawText(batch, font, "鞭子顺序与角色（轮切 = 主轴循环挥砍；补标 = 仅标记/Buff快断时插队补1鞭）", x + PadX, cursorY + 2f, Color.Gold, 0.74f);
            cursorY += 22f;

            if (steps.Count == 0)
            {
                DrawText(batch, font, "尚未添加鞭子（默认持有主鞭输出，其余快捷栏鞭子按「未列鞭」规则自动补标）。", x + PadX + 6f, cursorY + 4f, new Color(210, 215, 228), 0.70f);
                cursorY += RowHeight;
            }
            else
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    WhipCycleStep step = steps[i];
                    Item slotItem = player != null && player.inventory != null && step.Slot < player.inventory.Length
                        ? player.inventory[step.Slot]
                        : null;
                    bool isWhipNow = WhipAutoSwitcher.IsWhip(slotItem);
                    string itemName = isWhipNow
                        ? Lang.GetItemNameValue(slotItem.type)
                        : "当前格位非鞭子";
                    Color nameColor = isWhipNow ? Color.White : new Color(255, 130, 130);

                    string stepPrefix = string.Format(CultureInfo.InvariantCulture, "{0}. [{1}格] ", i + 1, DisplaySlotNumber(step.Slot));
                    DrawText(batch, font, stepPrefix, x + PadX, cursorY + 4f, Color.LightSkyBlue, 0.75f);
                    float iconX = x + PadX + 62f;
                    if (isWhipNow)
                    {
                        DrawItemIcon(batch, slotItem.type, iconX, cursorY + 2f, 18f);
                    }
                    DrawText(batch, font, itemName, iconX + 22f, cursorY + 4f, nameColor, 0.75f);

                    // Fixed-column per-whip role toggle pill: [轮切] / [补标]
                    float roleX = x + panelW - PadX - 244f;
                    var roleRect = new F5Rect(roleX, cursorY + 1f, 50f, ButtonHeight);
                    bool roleHot = roleRect.Contains(mx, my);
                    Color roleBg = step.IsTagRefresh ? UiTheme.Premul(18, 44, 62, 220) : UiTheme.BtnOnBg;
                    Color roleBd = roleHot ? UiTheme.BtnHoverBorder : (step.IsTagRefresh ? UiTheme.TopAccent : UiTheme.BtnOnBorder);
                    Color roleFg = step.IsTagRefresh ? UiTheme.TopAccent : UiTheme.BtnOnText;
                    UiTheme.DrawGlassPanel(batch, pixel, roleRect, roleBg, roleBd, topAccent: false, chamfered: true);
                    buttons.Add(new HitButton { Rect = roleRect, Kind = ActionKind.StepToggleRole, Arg = i });
                    string roleTxt = step.IsTagRefresh ? "补标" : "轮切";
                    Vector2 rSz = font.MeasureString(roleTxt) * 0.72f;
                    DrawText(batch, font, roleTxt, roleRect.X + (roleRect.Width - rSz.X) * 0.5f, roleRect.Y + (roleRect.Height - rSz.Y) * 0.5f + 1f, roleFg, 0.72f);

                    // Right-side controls
                    float rx = x + panelW - PadX;
                    F5Rect delRect = new F5Rect(rx - 24f, cursorY + 1f, 24f, ButtonHeight); rx -= 28f;
                    F5Rect downRect = new F5Rect(rx - 24f, cursorY + 1f, 24f, ButtonHeight); rx -= 28f;
                    F5Rect upRect = new F5Rect(rx - 24f, cursorY + 1f, 24f, ButtonHeight); rx -= 34f;

                    if (step.IsTagRefresh)
                    {
                        DrawText(batch, font, "智能补1鞭", rx - 70f, cursorY + 4f, UiTheme.TopAccent, 0.72f);
                    }
                    else
                    {
                        F5Rect incRect = new F5Rect(rx - 24f, cursorY + 1f, 24f, ButtonHeight); rx -= 26f;
                        float hitsCenterX = rx - 22f; rx -= 46f;
                        F5Rect decRect = new F5Rect(rx - 24f, cursorY + 1f, 24f, ButtonHeight);

                        DrawButton(batch, pixel, skin, font, decRect, "-", Color.White, mx, my, ActionKind.StepDecHits, i);
                        string hitsLabel = string.Format(CultureInfo.InvariantCulture, "{0} 下", step.Hits);
                        Vector2 hs = font.MeasureString(hitsLabel) * 0.76f;
                        DrawText(batch, font, hitsLabel, hitsCenterX - hs.X * 0.5f, cursorY + 4f, Color.LightGreen, 0.76f);
                        DrawButton(batch, pixel, skin, font, incRect, "+", Color.White, mx, my, ActionKind.StepIncHits, i);
                    }
                    DrawButton(batch, pixel, skin, font, upRect, "↑", Color.White, mx, my, ActionKind.StepMoveUp, i);
                    DrawButton(batch, pixel, skin, font, downRect, "↓", Color.White, mx, my, ActionKind.StepMoveDown, i);
                    DrawButton(batch, pixel, skin, font, delRect, "×", new Color(255, 130, 130), mx, my, ActionKind.StepRemove, i);

                    cursorY += RowHeight;
                }
            }

            // Bottom action bar
            float barY = bounds.Bottom - 34f;
            string toggleText = host.WhipSwitchEnabled ? "状态: 开" : "状态: 关";
            Color toggleColor = host.WhipSwitchEnabled ? Color.LightGreen : new Color(255, 130, 130);
            DrawButton(batch, pixel, skin, font, new F5Rect(x + PadX, barY, 86f, ButtonHeight + 2f), toggleText, toggleColor, mx, my, ActionKind.ToggleEnable, 0);
            DrawButton(batch, pixel, skin, font, new F5Rect(x + PadX + 94f, barY, 86f, ButtonHeight + 2f), "自动填充", Color.LightSkyBlue, mx, my, ActionKind.AutoFill, 0);
            DrawButton(batch, pixel, skin, font, new F5Rect(x + PadX + 188f, barY, 60f, ButtonHeight + 2f), "清空", Color.White, mx, my, ActionKind.ClearAll, 0);
            DrawButton(batch, pixel, skin, font, new F5Rect(x + panelW - PadX - 66f, barY, 66f, ButtonHeight + 2f), "完成", Color.Gold, mx, my, ActionKind.Close, 0);
        }

        private void ExecuteAction(ActionKind kind, int arg)
        {
            if (kind == ActionKind.Close)
            {
                Close();
                return;
            }
            if (kind == ActionKind.ToggleEnable)
            {
                host.SetWhipSwitchEnabled(!host.WhipSwitchEnabled);
                return;
            }
            if (kind == ActionKind.ToggleSmartUseCustomList)
            {
                host.SetWhipSmartUseCustomList(!host.WhipSmartUseCustomList);
                return;
            }
            if (kind == ActionKind.CycleRefreshFrames)
            {
                int cur = host.WhipSmartRefreshFrames;
                int next = cur < 50 ? 60 : (cur < 80 ? 90 : (cur < 110 ? 120 : 30));
                host.SetWhipSmartRefreshFrames(next);
                return;
            }
            if (kind == ActionKind.CycleRetryCooldownFrames)
            {
                int cur = host.WhipSmartRetryCooldownFrames;
                int next = cur < 15 ? 30 : (cur < 45 ? 60 : (cur < 75 ? 90 : (cur < 105 ? 120 : (cur < 150 ? 180 : 0))));
                host.SetWhipSmartRetryCooldownFrames(next);
                return;
            }
            if (kind == ActionKind.ToggleSingleSlotSpeedBuff)
            {
                host.SetWhipSmartSingleSlotSpeedBuff(!host.WhipSmartSingleSlotSpeedBuff);
                return;
            }
            if (kind == ActionKind.ToggleSkipSpeedWhipWhileBuffActive)
            {
                host.SetWhipSmartSkipSpeedWhipWhileBuffActive(!host.WhipSmartSkipSpeedWhipWhileBuffActive);
                return;
            }
            if (kind == ActionKind.ToggleReturnToFirst)
            {
                host.SetWhipReturnToFirst(!host.WhipReturnToFirst);
                return;
            }

            List<WhipCycleStep> steps = WhipCycleCodec.Parse(host.WhipCycle);
            if (kind == ActionKind.ClearAll)
            {
                steps.Clear();
                host.SetWhipCycle(string.Empty);
                return;
            }
            if (kind == ActionKind.AutoFill)
            {
                Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                    ? Main.player[Main.myPlayer]
                    : null;
                List<int> whips = CollectHotbarWhips(player);
                steps.Clear();
                for (int i = 0; i < whips.Count && steps.Count < WhipCycleCodec.MaxSteps; i++)
                {
                    steps.Add(i == 0
                        ? new WhipCycleStep(whips[i], 2, isTagRefresh: false)
                        : new WhipCycleStep(whips[i], 1, isTagRefresh: true));
                }
                host.SetWhipCycle(WhipCycleCodec.Format(steps));
                return;
            }
            if (kind == ActionKind.AddHotbarWhip)
            {
                if (steps.Count < WhipCycleCodec.MaxSteps)
                {
                    bool asTag = steps.Count > 0;
                    steps.Add(new WhipCycleStep(arg, 1, asTag));
                    host.SetWhipCycle(WhipCycleCodec.Format(steps));
                }
                return;
            }
            if (arg < 0 || arg >= steps.Count) return;

            if (kind == ActionKind.StepToggleRole)
            {
                WhipCycleStep cur = steps[arg];
                steps[arg] = new WhipCycleStep(cur.Slot, cur.IsTagRefresh ? 1 : cur.Hits, !cur.IsTagRefresh);
            }
            else if (kind == ActionKind.StepDecHits)
            {
                steps[arg] = new WhipCycleStep(steps[arg].Slot, steps[arg].Hits - 1, false);
            }
            else if (kind == ActionKind.StepIncHits)
            {
                steps[arg] = new WhipCycleStep(steps[arg].Slot, steps[arg].Hits + 1, false);
            }
            else if (kind == ActionKind.StepMoveUp && arg > 0)
            {
                WhipCycleStep tmp = steps[arg - 1];
                steps[arg - 1] = steps[arg];
                steps[arg] = tmp;
            }
            else if (kind == ActionKind.StepMoveDown && arg + 1 < steps.Count)
            {
                WhipCycleStep tmp = steps[arg + 1];
                steps[arg + 1] = steps[arg];
                steps[arg] = tmp;
            }
            else if (kind == ActionKind.StepRemove)
            {
                steps.RemoveAt(arg);
            }
            host.SetWhipCycle(WhipCycleCodec.Format(steps));
        }

        private void DrawChoiceButton(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string text, bool active, float mx, float my, ActionKind kind)
        {
            bool hot = rect.Contains(mx, my);
            Color bg = active ? UiTheme.BtnOnBg : (hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg);
            Color bd = active ? UiTheme.BtnOnBorder : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
            Color fg = active ? UiTheme.BtnOnText : (hot ? UiTheme.TitleText : UiTheme.TextNormal);
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, topAccent: false, chamfered: true);
            buttons.Add(new HitButton { Rect = rect, Kind = kind, Arg = 0 });
            Vector2 sz = font.MeasureString(text) * 0.72f;
            DrawText(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, fg, 0.72f);
        }

        private void DrawButton(SpriteBatch batch, Texture2D pixel, Texture2D skin, DynamicSpriteFont font, F5Rect rect, string text, Color color, float mx, float my, ActionKind kind, int arg)
        {
            bool hot = rect.Contains(mx, my);
            UiTheme.DrawGlassPanel(batch, pixel, rect, hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, topAccent: false, chamfered: true);
            buttons.Add(new HitButton { Rect = rect, Kind = kind, Arg = arg });
            Vector2 sz = font.MeasureString(text) * 0.74f;
            DrawText(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, color, 0.74f);
        }

        private void DrawItemIcon(SpriteBatch batch, int itemType, float x, float y, float boxSize)
        {
            if (itemType <= 0 || itemType >= TextureAssets.Item.Length) return;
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

        private static List<int> CollectHotbarWhips(Player player)
        {
            var result = new List<int>(10);
            if (player == null || player.inventory == null || player.inventory.Length < 10) return result;
            for (int slot = 0; slot < 10; slot++)
            {
                if (WhipAutoSwitcher.IsWhip(player.inventory[slot]))
                {
                    result.Add(slot);
                }
            }
            return result;
        }

        private static string DisplaySlotNumber(int slot)
        {
            return slot == 9 ? "0" : (slot + 1).ToString(CultureInfo.InvariantCulture);
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            batch.DrawString(font, text, new Vector2(x + 1f, y + 1f), Color.Black * 0.85f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            batch.DrawString(font, text, new Vector2(x, y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
