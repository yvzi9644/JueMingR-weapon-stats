using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Standalone floating HUD for Boss Damage Reference (18 vanilla progression Bosses,
    // itemized per-attack damage breakdown, +-15% max-roll variance, guaranteed safe hits,
    // EHP, stage tabs, live Boss auto-detection, and For the Worthy (FTW) seed impact).
    internal sealed class BossDamageRefHud
    {
        private const float PanelWidth = 616f;
        private const float PadX = 11f;
        private const float TitleHeight = 28f;
        private const float RowHeight = 19f;

        private static Color PanelBg { get { return UiTheme.WinBg; } }
        private static Color TitleBg { get { return UiTheme.FieldBg; } }
        private static Color PanelBorder { get { return UiTheme.WinBorder; } }
        private static Color DividerColor { get { return UiTheme.Divider; } }
        private static Color PillBg { get { return UiTheme.BtnIdleBg; } }
        private static Color PillHoverBg { get { return UiTheme.BtnHoverBg; } }
        private static Color PillActiveBg { get { return UiTheme.NavActiveBg; } }
        private static Color FtwActiveBg { get { return UiTheme.BtnOffBg; } }
        private static Color FtwBoxBg { get { return UiTheme.DangerBg; } }
        private static Color HintColor { get { return UiTheme.TextMuted; } }
        private static Color MutedColor { get { return UiTheme.TextMuted; } }
        private static Color LabelColor { get { return UiTheme.TextNormal; } }
        private static Color ValueWhite { get { return UiTheme.TitleText; } }
        private static Color ValueGreen { get { return UiTheme.BtnOnText; } }
        private static Color ValueCyan { get { return UiTheme.TopAccent; } }
        private static Color ValueGold { get { return UiTheme.Gold; } }
        private static readonly Color ValueOrange = new Color(255, 148, 116);
        private static Color ValueRed { get { return UiTheme.BtnOffText; } }
        private static readonly Color FtwTagColor = new Color(255, 178, 92);

        private static readonly string[] StageLabels = new[] { "肉前 (1-8)", "肉后 (9-12)", "花后 (13-16)", "月前 (17-18)" };
        private static readonly string[] StageTags = new[] { "肉前", "肉后", "花后", "月前" };
        private static readonly int[] StageStartIds = new[] { 1, 9, 13, 17 };
        private static readonly int[] StageEndIds = new[] { 8, 12, 16, 18 };

        private readonly HostWeaponStats host;
        private bool dragging;
        private Vector2 dragOffset;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevMiddleDown;
        private bool leftTail;

        private F5Rect titleBarRect;
        private F5Rect prevBtnRect;
        private F5Rect nextBtnRect;
        private F5Rect autoBtnRect;
        private F5Rect ftwBtnRect;
        private readonly F5Rect[] stageTabRects = new F5Rect[4];

        internal F5Rect Bounds { get; private set; }
        internal bool Visible { get; private set; }
        internal bool IsDragging { get { return dragging; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal BossDamageRefHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            Visible = false;
            dragging = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            leftTail = false;
            prevLeftDown = false;
            prevRightDown = false;
            Bounds = default(F5Rect);
            ClearControlRects();
        }

        private void ClearControlRects()
        {
            titleBarRect = default(F5Rect);
            prevBtnRect = default(F5Rect);
            nextBtnRect = default(F5Rect);
            autoBtnRect = default(F5Rect);
            ftwBtnRect = default(F5Rect);
            for (int i = 0; i < stageTabRects.Length; i++)
            {
                stageTabRects[i] = default(F5Rect);
            }
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!host.BossRefHudEnabled || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                Clear();
                return;
            }

            if (!canInteract || (Main.instance == null || !Main.instance.IsActive) || !FocusHelper.IsSelectedApplication ||
                Main.gamePaused || Main.ingameOptionsWindow || Main.inFancyUI || Main.blockInput || !Visible)
            {
                dragging = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                leftTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                prevMiddleDown = PlayerInput.MouseInfo.MiddleButton == ButtonState.Pressed;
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
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            bool dragHold = middleDown || (altDown && leftDown);
            bool dragStart = middleJustPressed || (altDown && leftPressed);

            Vector2 screenNow = ScreenSize();
            float curUiW = screenNow.X / uiMatrix.M11;
            float curUiH = screenNow.Y / uiMatrix.M22;
            bool inside = Bounds.Contains(mx, my);
            bool yieldToVanillaUi = !dragging && IsOverVanillaInventoryUi(mx, my, curUiW);
            bool clickedControl = false;

            if (!dragging)
            {
                if (!yieldToVanillaUi && inside && dragStart)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - Bounds.X, my - Bounds.Y);
                }
                else if (!yieldToVanillaUi && inside && !altDown && leftPressed)
                {
                    if (titleBarRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleBossRefHudCollapsed();
                    }
                    else if (prevBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.CycleBossRefPreset(-1);
                    }
                    else if (nextBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.CycleBossRefPreset(1);
                    }
                    else if (autoBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ResetBossRefPresetAuto();
                    }
                    else if (ftwBtnRect.Contains(mx, my))
                    {
                        clickedControl = true;
                        host.ToggleBossRefFtwMode(Main.getGoodWorld);
                    }
                    else
                    {
                        for (int i = 0; i < stageTabRects.Length; i++)
                        {
                            if (stageTabRects[i].Contains(mx, my))
                            {
                                clickedControl = true;
                                JumpOrCycleStage(i);
                                break;
                            }
                        }
                    }
                }
                else if (!yieldToVanillaUi && inside && !altDown && rightDown && !prevRightDown && autoBtnRect.Contains(mx, my))
                {
                    clickedControl = true;
                    host.ResetBossRefPresetAuto();
                }
            }
            else
            {
                if (!dragHold)
                {
                    dragging = false;
                    host.SaveBossRefPosition(new WindowPosition((int)Math.Round(Bounds.X), (int)Math.Round(Bounds.Y)));
                }
                else
                {
                    float nx = Math.Max(8f, Math.Min(curUiW - Bounds.Width - 8f, mx - dragOffset.X));
                    float ny = Math.Max(8f, Math.Min(curUiH - Bounds.Height - 8f, my - dragOffset.Y));
                    host.SetDraftBossRefPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            bool overInteractive = !yieldToVanillaUi && IsOverInteractiveControl(mx, my);
            if (!leftDown)
            {
                leftTail = false;
            }
            else if (clickedControl || dragging)
            {
                leftTail = true;
            }

            prevLeftDown = leftDown;
            prevRightDown = rightDown;
            ConsumeLeft = leftTail || clickedControl || (dragging && leftDown) || (overInteractive && leftDown && !altDown);
            OwnsPointer = dragging || leftTail || clickedControl || overInteractive;
        }

        private void JumpOrCycleStage(int stageIndex)
        {
            int startId = StageStartIds[stageIndex];
            int endId = StageEndIds[stageIndex];
            int cur = host.Preferences.Value.BossRefPresetIndex;
            if (cur >= startId && cur < endId)
            {
                host.SetBossRefPresetIndex(cur + 1);
            }
            else
            {
                host.SetBossRefPresetIndex(startId);
            }
        }

        private bool IsOverInteractiveControl(float mx, float my)
        {
            if (titleBarRect.Contains(mx, my) ||
                prevBtnRect.Contains(mx, my) ||
                nextBtnRect.Contains(mx, my) ||
                autoBtnRect.Contains(mx, my) ||
                ftwBtnRect.Contains(mx, my))
            {
                return true;
            }
            for (int i = 0; i < stageTabRects.Length; i++)
            {
                if (stageTabRects[i].Contains(mx, my)) return true;
            }
            return false;
        }

        internal void Draw(SpriteBatch batch)
        {
            if (!host.BossRefHudEnabled || batch == null || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                Visible = false;
                ClearControlRects();
                return;
            }

            WeaponStatsViewModel model = host.CurrentViewModel;
            if (model == null || model.Damage == null)
            {
                Visible = false;
                ClearControlRects();
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            if (font == null || pixel == null)
            {
                Visible = false;
                ClearControlRects();
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f) return;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / uiMatrix.M11;
            float uiH = screen.Y / uiMatrix.M22;

            DamageResult dmg = model.Damage;
            BossAttackDamageRow[] rows = dmg.BossAttackRows ?? new BossAttackDamageRow[0];
            bool collapsed = host.BossRefHudCollapsed;
            float panelW = PanelWidth;
            float innerW = panelW - PadX * 2f;

            string ftwSummaryText = string.IsNullOrEmpty(dmg.BossRefFtwSummary)
                ? "FTW影响: 传奇近战/召唤伤×1.78，多数弹幕伤害不变。"
                : "FTW影响: " + dmg.BossRefFtwSummary;
            List<string> ftwLines = WrapText(font, ftwSummaryText, innerW - 12f, 0.58f);
            float ftwBoxH = ftwLines.Count * 16f + 8f;

            float panelH = collapsed
                ? TitleHeight + 4f
                : TitleHeight + 6f + RowHeight + 24f + 26f + 6f + 17f + rows.Length * RowHeight + 6f + ftwBoxH + 8f;

            WindowPosition saved = host.CurrentBossRefPosition;
            float x = saved != null ? saved.X : Math.Min(uiW - panelW - 16f, 456f);
            float y = saved != null ? saved.Y : 86f;
            x = Math.Max(8f, Math.Min(uiW - panelW - 8f, x));
            y = Math.Max(8f, Math.Min(uiH - panelH - 8f, y));

            Bounds = new F5Rect(x, y, panelW, panelH);
            Visible = true;
            ClearControlRects();

            MouseState mouse = PlayerInput.MouseInfo;
            float hoverMx = mouse.X / uiMatrix.M11;
            float hoverMy = mouse.Y / uiMatrix.M22;

            DrawPanel(batch, pixel, Bounds, PanelBg, PanelBorder);
            titleBarRect = new F5Rect(x + 2f, y + 2f, panelW - 4f, TitleHeight);
            bool titleHover = titleBarRect.Contains(hoverMx, hoverMy);
            batch.Draw(pixel, new Rectangle((int)titleBarRect.X, (int)titleBarRect.Y, (int)titleBarRect.Width, (int)titleBarRect.Height),
                titleHover ? new Color(46, 56, 118, 245) : TitleBg);

            if (collapsed)
            {
                string ftwMark = dmg.BossRefFtwActive ? " [FTW]" : string.Empty;
                string collapsedTitle = string.Format(
                    CultureInfo.InvariantCulture,
                    "[+] Boss 承伤参考 · {0}{1}",
                    string.IsNullOrEmpty(dmg.BossRefShortName) ? "Boss" : dmg.BossRefShortName,
                    ftwMark);
                string collapsedRight = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}招式 · 轻{1} / 重{2}",
                    rows.Length,
                    dmg.CurrentBossDamageTaken,
                    dmg.CurrentBossHeavyTaken);
                DrawText(batch, font, collapsedTitle, x + PadX, y + 6f, ValueGold, 0.72f);
                DrawRightText(batch, font, collapsedRight, x + panelW - PadX, y + 6f, ValueCyan, 0.66f);
                return;
            }

            string ftwTierTag = dmg.BossRefFtwActive
                ? (dmg.IsWorldFtw
                    ? (dmg.IsWorldLegendary ? "传奇(大师+FTW)" : (dmg.DefenseEffectiveness >= 0.99f ? "大师(专家+FTW)" : (dmg.DefenseEffectiveness >= 0.74f ? "专家(经典+FTW)" : "经典(旅途+FTW)")))
                    : "FTW预览")
                : string.Empty;
            string titleLeft = dmg.BossRefFtwActive ? "[-] Boss 承伤参考 · " + ftwTierTag : "[-] Boss 承伤参考";
            DrawText(batch, font, titleLeft, x + PadX, y + 6f, dmg.BossRefFtwActive ? FtwTagColor : ValueGold, 0.73f);
            DrawRightText(batch, font, "中键/Alt拖动 · 点标题收缩", x + panelW - PadX, y + 7f, HintColor, 0.58f);

            float cursorY = y + TitleHeight + 6f;

            // Row 1: Player survival baseline
            string defLeft = string.Format(
                CultureInfo.InvariantCulture,
                "防御 {0} (系数×{1:0.##}) · 免伤 {2:0.#}%",
                dmg.PlayerDefense,
                dmg.DefenseEffectiveness > 0.1f ? dmg.DefenseEffectiveness : 0.5f,
                dmg.PlayerEndurancePercent);
            string defRight = string.Format(
                CultureInfo.InvariantCulture,
                "血量 {0} · 回血 +{1:0.0}/秒 · 有效血量 {2}~{3}",
                dmg.PlayerMaxLife,
                dmg.PlayerLifeRegenPerSecond,
                dmg.CurrentHeavyEhp,
                dmg.CurrentEhp);
            DrawText(batch, font, defLeft, x + PadX, cursorY, ValueGreen, 0.63f);
            DrawRightText(batch, font, defRight, x + panelW - PadX, cursorY, ValueWhite, 0.61f);
            cursorY += RowHeight;

            // Row 2: Stage quick-jump tabs
            float tabGap = 5f;
            float tabW = (innerW - tabGap * 3f) / 4f;
            float tabH = 20f;
            for (int i = 0; i < 4; i++)
            {
                F5Rect rect = new F5Rect(x + PadX + i * (tabW + tabGap), cursorY, tabW, tabH);
                stageTabRects[i] = rect;
                bool activeStage = string.Equals(dmg.BossRefStageTag, StageTags[i], StringComparison.Ordinal);
                bool hover = rect.Contains(hoverMx, hoverMy);
                Color bg = activeStage ? PillActiveBg : (hover ? PillHoverBg : PillBg);
                Color border = activeStage ? ValueGold : DividerColor;
                DrawPill(batch, pixel, rect, bg, border);
                DrawCenteredText(batch, font, StageLabels[i], rect, activeStage ? ValueGold : (hover ? ValueWhite : HintColor), 0.58f);
            }
            cursorY += 24f;

            // Row 3: Boss selector bar: [<] [Name] [>] [自动] [FTW:关/预览/实]
            float navW = 26f;
            float autoW = 48f;
            float ftwW = 74f;
            float gap = 5f;
            float nameW = innerW - navW * 2f - autoW - ftwW - gap * 4f;
            float barH = 22f;

            prevBtnRect = new F5Rect(x + PadX, cursorY, navW, barH);
            F5Rect nameRect = new F5Rect(prevBtnRect.Right + gap, cursorY, nameW, barH);
            nextBtnRect = new F5Rect(nameRect.Right + gap, cursorY, navW, barH);
            autoBtnRect = new F5Rect(nextBtnRect.Right + gap, cursorY, autoW, barH);
            ftwBtnRect = new F5Rect(autoBtnRect.Right + gap, cursorY, ftwW, barH);

            bool prevHover = prevBtnRect.Contains(hoverMx, hoverMy);
            bool nextHover = nextBtnRect.Contains(hoverMx, hoverMy);
            bool autoHover = autoBtnRect.Contains(hoverMx, hoverMy);
            bool ftwHover = ftwBtnRect.Contains(hoverMx, hoverMy);

            DrawPill(batch, pixel, prevBtnRect, prevHover ? PillHoverBg : PillBg, prevHover ? ValueGold : DividerColor);
            DrawCenteredText(batch, font, "<", prevBtnRect, prevHover ? ValueGold : ValueWhite, 0.70f);

            DrawPill(batch, pixel, nameRect, new Color(22, 28, 62, 235), dmg.BossRefIsLiveBoss ? ValueOrange : DividerColor);
            string idxTag = dmg.BossRefPresetId > 0
                ? string.Format(CultureInfo.InvariantCulture, "[{0}/{1}] ", dmg.BossRefPresetId, dmg.BossRefPresetCount > 0 ? dmg.BossRefPresetCount : 18)
                : string.Empty;
            string bossCenter = idxTag + (string.IsNullOrEmpty(dmg.BossRefDisplayName) ? "自动 · Boss" : dmg.BossRefDisplayName);
            DrawCenteredText(batch, font, bossCenter, nameRect, dmg.BossRefIsLiveBoss ? ValueOrange : ValueCyan, 0.63f);

            DrawPill(batch, pixel, nextBtnRect, nextHover ? PillHoverBg : PillBg, nextHover ? ValueGold : DividerColor);
            DrawCenteredText(batch, font, ">", nextBtnRect, nextHover ? ValueGold : ValueWhite, 0.70f);

            bool isAuto = dmg.BossRefIsAuto;
            DrawPill(batch, pixel, autoBtnRect, isAuto ? new Color(34, 88, 62, 240) : (autoHover ? PillHoverBg : PillBg), isAuto ? ValueGreen : (autoHover ? ValueGold : DividerColor));
            DrawCenteredText(batch, font, isAuto ? (dmg.BossRefIsLiveBoss ? "实战" : "自动") : "切自动", autoBtnRect, isAuto ? ValueGreen : (autoHover ? ValueGold : HintColor), 0.58f);

            string ftwBtnLabel = dmg.BossRefFtwActive
                ? (dmg.IsWorldFtw ? (dmg.IsWorldLegendary ? "FTW:传奇" : "FTW:实装") : "FTW:预览")
                : (dmg.IsWorldFtw ? "FTW:对照" : "FTW:关闭");
            DrawPill(batch, pixel, ftwBtnRect,
                dmg.BossRefFtwActive ? FtwActiveBg : (ftwHover ? PillHoverBg : PillBg),
                dmg.BossRefFtwActive ? FtwTagColor : (ftwHover ? ValueGold : DividerColor));
            DrawCenteredText(batch, font, ftwBtnLabel, ftwBtnRect, dmg.BossRefFtwActive ? FtwTagColor : (ftwHover ? ValueWhite : HintColor), 0.57f);

            cursorY += 26f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)cursorY, (int)innerW, 1), DividerColor);
            cursorY += 5f;

            // Table column header
            DrawText(batch, font, "招式 [类型] (原始伤) · FTW标注", x + PadX, cursorY, HintColor, 0.56f);
            DrawRightText(batch, font, "实伤 下~上(均) · 减伤 · 抗几下(保底)", x + panelW - PadX, cursorY, HintColor, 0.56f);
            cursorY += 17f;

            // Itemized attack rows
            for (int i = 0; i < rows.Length; i++)
            {
                BossAttackDamageRow row = rows[i];
                string catShort = string.IsNullOrEmpty(row.Category) ? "攻" : row.Category.Substring(0, 1);
                string leftText;
                if (row.IsInstantKill || row.IsUnavailableInDifficulty)
                {
                    leftText = string.Format(CultureInfo.InvariantCulture, "[{0}] {1}", catShort, row.Name);
                }
                else
                {
                    leftText = string.Format(CultureInfo.InvariantCulture, "[{0}] {1} ({2})", catShort, row.Name, row.RawDamage);
                }

                Color leftColor = row.IsUnavailableInDifficulty
                    ? MutedColor
                    : (row.IsInstantKill ? ValueRed : (row.Category == "近战" ? ValueGold : LabelColor));

                DrawText(batch, font, leftText, x + PadX, cursorY, leftColor, 0.61f);

                if (!string.IsNullOrEmpty(row.FtwTag))
                {
                    Vector2 leftSize = font.MeasureString(leftText) * 0.61f;
                    bool isExempt = row.FtwTag.IndexOf("免", StringComparison.Ordinal) >= 0;
                    string tagStr = " [" + row.FtwTag + "]";
                    Color tagColor = isExempt ? ValueCyan : (dmg.BossRefFtwActive ? FtwTagColor : HintColor);
                    DrawText(batch, font, tagStr, x + PadX + leftSize.X, cursorY + 1f, tagColor, 0.54f);
                }

                if (row.IsUnavailableInDifficulty)
                {
                    DrawRightText(batch, font, "专家/大师限定", x + panelW - PadX, cursorY, MutedColor, 0.60f);
                }
                else if (row.IsInstantKill)
                {
                    DrawRightText(batch, font, "⚠ 即死秒杀 (不可硬抗)", x + panelW - PadX, cursorY, ValueRed, 0.61f);
                }
                else
                {
                    string hitsStr = FormatHits(row.HitsToDie);
                    string safeStr = FormatHits(row.SafeHitsToDie);
                    string rightVal = row.IsOneShot
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}~{1}(均{2}) · 减{3:0.#}% · ⚠上限秒杀",
                            row.DamageTakenMin,
                            row.DamageTakenMax,
                            row.DamageTaken,
                            row.MitigationPercent)
                        : string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}~{1}(均{2}) · 减{3:0.#}% · 抗{4}(保{5})",
                            row.DamageTakenMin,
                            row.DamageTakenMax,
                            row.DamageTaken,
                            row.MitigationPercent,
                            hitsStr,
                            safeStr);
                    Color rightColor = row.IsOneShot
                        ? ValueRed
                        : (row.SafeHitsToDie <= 2 ? ValueOrange : (row.Category == "近战" ? ValueGold : ValueCyan));
                    DrawRightText(batch, font, rightVal, x + panelW - PadX, cursorY, rightColor, 0.61f);
                }

                cursorY += RowHeight;
            }

            cursorY += 4f;

            // Bottom FTW impact summary box
            F5Rect ftwBox = new F5Rect(x + PadX, cursorY, innerW, ftwBoxH);
            DrawPill(batch, pixel, ftwBox, dmg.BossRefFtwActive ? FtwBoxBg : new Color(24, 30, 68, 200),
                dmg.BossRefFtwActive ? FtwTagColor : DividerColor);
            float ftwTextY = cursorY + 4f;
            for (int i = 0; i < ftwLines.Count; i++)
            {
                DrawText(batch, font, ftwLines[i], x + PadX + 6f, ftwTextY, dmg.BossRefFtwActive ? FtwTagColor : HintColor, 0.58f);
                ftwTextY += 16f;
            }
        }

        private static List<string> WrapText(DynamicSpriteFont font, string text, float maxWidth, float scale)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                result.Add(string.Empty);
                return result;
            }

            string current = string.Empty;
            for (int i = 0; i < text.Length; i++)
            {
                string next = current + text[i];
                if (current.Length > 0 && font.MeasureString(next).X * scale > maxWidth)
                {
                    result.Add(current);
                    current = text[i].ToString();
                }
                else
                {
                    current = next;
                }
            }
            if (current.Length > 0)
            {
                result.Add(current);
            }
            return result;
        }

        private static string FormatHits(int hits)
        {
            return hits > 99 ? "99+" : Math.Max(1, hits).ToString(CultureInfo.InvariantCulture);
        }

        private static bool IsOverVanillaInventoryUi(float mx, float my, float uiW)
        {
            if (!Main.playerInventory) return false;
            if (mx >= 14f && mx <= 575f && my >= 14f && my <= 262f) return true;
            if (mx >= 430f && mx <= 575f && my >= 260f && my <= 316f) return true;
            Player p = Main.LocalPlayer;
            if (p != null && (p.chest != -1 || Main.npcShop != 0))
            {
                if (mx >= 65f && mx <= 645f && my >= 252f && my <= 462f) return true;
            }
            if (Main.InGuideCraftMenu || Main.InReforgeMenu)
            {
                if (mx >= 14f && mx <= 260f && my >= 260f && my <= 430f) return true;
            }
            if (mx >= uiW - 210f && my >= 250f) return true;
            return false;
        }

        private static Vector2 ScreenSize()
        {
            if (Main.graphics != null && Main.graphics.GraphicsDevice != null)
            {
                Viewport vp = Main.graphics.GraphicsDevice.Viewport;
                if (vp.Width > 0 && vp.Height > 0) return new Vector2(vp.Width, vp.Height);
            }
            return new Vector2(Math.Max(1, Main.screenWidth), Math.Max(1, Main.screenHeight));
        }

        private static void DrawPanel(SpriteBatch batch, Texture2D pixel, F5Rect rect, Color bg, Color border)
        {
            int x = (int)rect.X;
            int y = (int)rect.Y;
            int w = (int)rect.Width;
            int h = (int)rect.Height;
            batch.Draw(pixel, new Rectangle(x, y, w, h), border);
            batch.Draw(pixel, new Rectangle(x + 2, y + 2, Math.Max(0, w - 4), Math.Max(0, h - 4)), bg);
        }

        private static void DrawPill(SpriteBatch batch, Texture2D pixel, F5Rect rect, Color bg, Color border)
        {
            int x = (int)rect.X;
            int y = (int)rect.Y;
            int w = (int)rect.Width;
            int h = (int)rect.Height;
            batch.Draw(pixel, new Rectangle(x, y, w, h), border);
            batch.Draw(pixel, new Rectangle(x + 1, y + 1, Math.Max(0, w - 2), Math.Max(0, h - 2)), bg);
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            batch.DrawString(font, text, new Vector2(x + 1f, y + 1f), Color.Black * 0.78f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            batch.DrawString(font, text, new Vector2(x, y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static void DrawRightText(SpriteBatch batch, DynamicSpriteFont font, string text, float rightX, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Vector2 size = font.MeasureString(text) * scale;
            DrawText(batch, font, text, rightX - size.X, y, color, scale);
        }

        private static void DrawCenteredText(SpriteBatch batch, DynamicSpriteFont font, string text, F5Rect rect, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Vector2 size = font.MeasureString(text) * scale;
            float tx = rect.X + (rect.Width - size.X) * 0.5f;
            float ty = rect.Y + (rect.Height - size.Y) * 0.5f + 1f;
            DrawText(batch, font, text, tx, ty, color, scale);
        }
    }
}
