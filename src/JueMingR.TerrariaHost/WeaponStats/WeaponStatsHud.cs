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
    // itemized buff/equipment sources, and Middle-click or Alt+Left-click drag.
    internal sealed class WeaponStatsHud
    {
        private const float PanelWidth = 560f;
        private const float PadX = 12f;
        private const float TitleBarHeight = 26f;
        private const float RowHeight = 20f;
        private const float SectionHeaderHeight = 22f;
        private const float TextScale = 0.78f;
        private const float SmallScale = 0.72f;

        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color ContentTint = new Color(200, 205, 218);
        private static readonly Color FooterTint = new Color(215, 220, 235);
        private static readonly Color DividerColor = Color.White * 0.35f;

        private static readonly Color TitleTextColor = Color.White;
        private static readonly Color HintTextColor = new Color(205, 215, 232);
        private static readonly Color SectionTitleColor = Color.Gold;
        private static readonly Color LabelColor = new Color(225, 232, 244);
        private static readonly Color ValueWhite = Color.White;
        private static readonly Color ValueGreen = Color.LightGreen;
        private static readonly Color ValueCyan = Color.LightSkyBlue;
        private static readonly Color ValueGold = Color.Gold;
        private static readonly Color ValueOrange = Color.IndianRed;

        private readonly HostWeaponStats host;
        private readonly Dictionary<int, Texture2D> itemIconCache = new Dictionary<int, Texture2D>();
        private readonly Dictionary<int, Texture2D> buffIconCache = new Dictionary<int, Texture2D>();

        private bool dragging;
        private Vector2 dragOffset;
        private bool prevLDown;
        private bool prevIDown;
        private bool prevLeftDown;
        private F5Rect sourcesToggleRect;

        internal F5Rect Bounds { get; private set; }
        internal bool Visible { get; private set; }
        internal bool OwnsPointer { get; private set; }

        internal WeaponStatsHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            Visible = false;
            dragging = false;
            OwnsPointer = false;
            Bounds = default(F5Rect);
            sourcesToggleRect = default(F5Rect);
        }

        internal void UpdateInteraction(bool canProcessHotkeys)
        {
            if (!host.Enabled || Main.hideUI || Main.mapFullscreen || Main.gameMenu || Main.dedServ)
            {
                Clear();
                return;
            }

            // Never hold drag state, edge triggers, or pointer ownership when the
            // game loses focus, is paused, or has modal/options/text UI active.
            if ((Main.instance == null || !Main.instance.IsActive) || !FocusHelper.IsSelectedApplication || Main.gamePaused || Main.ingameOptionsWindow || Main.inFancyUI || Main.blockInput)
            {
                if (dragging)
                {
                    dragging = false;
                    host.SavePosition(new WindowPosition((int)Math.Round(Bounds.X), (int)Math.Round(Bounds.Y)));
                }
                OwnsPointer = false;
                prevLDown = false;
                prevIDown = false;
                prevLeftDown = false;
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
                OwnsPointer = false;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / uiMatrix.M11;
            float my = mouse.Y / uiMatrix.M22;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt);
            bool dragTrigger = middleDown || (altDown && leftDown);

            bool inside = Bounds.Contains(mx, my);
            bool clickedToggle = false;

            if (!dragging)
            {
                if (inside && dragTrigger)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - Bounds.X, my - Bounds.Y);
                }
                else if (inside && leftDown && !prevLeftDown && !altDown && sourcesToggleRect.Contains(mx, my))
                {
                    clickedToggle = true;
                    host.ToggleSourcesExpanded();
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
                    float nx = Clamp(mx - dragOffset.X, 4f, Math.Max(4f, uiW - Bounds.Width - 4f));
                    float ny = Clamp(my - dragOffset.Y, 4f, Math.Max(4f, uiH - Bounds.Height - 4f));
                    host.SetDraftPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            prevLeftDown = leftDown;
            OwnsPointer = dragging || clickedToggle;
            // Never mutate Main.LocalPlayer.mouseInterface from Update() to avoid input lockouts.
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

            float totalHeight = MeasurePanelHeight(model, collapsed, sourcesExpanded, showSummon);
            WindowPosition pos = host.ActivePosition;
            float x = pos != null ? pos.X : Math.Max(12f, uiW - PanelWidth - 18f);
            float y = pos != null ? pos.Y : 48f;
            x = Clamp(x, 4f, Math.Max(4f, uiW - PanelWidth - 4f));
            y = Clamp(y, 4f, Math.Max(4f, uiH - totalHeight - 4f));

            Bounds = new F5Rect(x, y, PanelWidth, totalHeight);
            Visible = true;
            sourcesToggleRect = default(F5Rect);

            // F5-matched native Terraria 9-slice rounded panel chrome
            Texture2D skin = TextureAssets.InventoryBack?.Value;
            UiSurface.Panel(batch, pixel, Bounds, skin, WindowTint, roundedOuter: true);

            // Title bar (matches F5 header style)
            DrawText(batch, font, "伤害类数值面板 v1.0", x + PadX, y + 4f, TitleTextColor, TextScale);
            string hint = collapsed ? "L展开 · 拖动: 中键 或 Alt+左键" : "L收缩 · 拖动: 中键 或 Alt+左键";
            DrawRightText(batch, font, hint, x + PanelWidth - PadX, y + 5f, HintTextColor, SmallScale);

            if (collapsed)
            {
                return;
            }

            float cursorY = y + TitleBarHeight;
            DrawDivider(batch, pixel, x, cursorY, PanelWidth);
            cursorY += 5f;

            // Inner content surface matching F5's ContentPanel
            float contentBottom = Bounds.Bottom - 32f;
            if (contentBottom > cursorY + 20f)
            {
                UiSurface.Panel(batch, pixel, new F5Rect(x + 6f, cursorY - 2f, PanelWidth - 12f, contentBottom - cursorY + 4f), skin, ContentTint);
            }

            // 1. Weapon Header & Prefix Effects
            if (model.HasWeapon && model.WeaponIconType > 0)
            {
                DrawItemIcon(batch, model.WeaponIconType, x + PadX, cursorY + 1f, 18f);
                DrawText(batch, font, model.WeaponHeaderText, x + PadX + 24f, cursorY, ValueWhite, TextScale);
            }
            else
            {
                DrawText(batch, font, model.WeaponHeaderText, x + PadX, cursorY, HintTextColor, TextScale);
            }
            cursorY += RowHeight;

            DrawText(batch, font, "武器前缀效果", x + PadX, cursorY, LabelColor, SmallScale);
            DrawRightText(batch, font, string.IsNullOrEmpty(model.WeaponPrefixEffectText) ? "无" : model.WeaponPrefixEffectText,
                x + PanelWidth - PadX, cursorY, ValueCyan, SmallScale);
            cursorY += RowHeight + 2f;

            DrawDivider(batch, pixel, x, cursorY, PanelWidth);
            cursorY += 4f;

            // 2. Attack Speed Section (攻速)
            AttackSpeedResult spd = model.AttackSpeed;
            DrawText(batch, font, "攻速", x + PadX, cursorY, SectionTitleColor, TextScale);
            cursorY += SectionHeaderHeight;

            DrawKeyValue(batch, font, x, ref cursorY, "累计攻速倍率",
                string.Format(CultureInfo.InvariantCulture, "{0:0.000}x", spd.CumulativeMultiplier), ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "攻速加成",
                FormatSignedPercent(spd.CumulativeBonusPercent, 1), spd.CumulativeBonusPercent >= 0f ? ValueGreen : ValueOrange);
            DrawKeyValue(batch, font, x, ref cursorY, "当前武器攻速系数",
                spd.SpeedUnaffected ? "不受攻速加成" : string.Format(CultureInfo.InvariantCulture, "×{0:0.##}", spd.WeaponCoefficient),
                spd.SpeedUnaffected ? HintTextColor : ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "该武器实际吃到",
                string.Format(CultureInfo.InvariantCulture, "{0:0.000}x  {1}", spd.EffectiveMultiplier, FormatSignedPercent(spd.EffectiveBonusPercent, 1)),
                ValueCyan);

            string framesValue = spd.ShowSwingFrames
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} (取整 {1})  (实际挥砍帧 {2})", spd.RawUseTimeFrames, spd.RoundedUseTimeFrames, spd.ActualSwingFrames)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.00} (取整 {1})", spd.RawUseTimeFrames, spd.RoundedUseTimeFrames);
            DrawKeyValue(batch, font, x, ref cursorY, "使用时间/帧", framesValue, ValueWhite);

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
                thresholdText = string.Format(CultureInfo.InvariantCulture, "再 +{0:0.0}% 攻速 → {1:0.00} (取整 {2})",
                    spd.NextThresholdExtraSpeedPercent, spd.NextThresholdRawFrames, spd.NextThresholdRoundedFrames);
                thresholdColor = ValueCyan;
            }
            else
            {
                thresholdText = "-";
                thresholdColor = HintTextColor;
            }
            DrawKeyValue(batch, font, x, ref cursorY, "下一阈值", thresholdText, thresholdColor);

            DrawKeyValue(batch, font, x, ref cursorY, "每秒攻击次数",
                string.Format(CultureInfo.InvariantCulture, "{0:0.00}", spd.AttacksPerSecond), ValueWhite);

            cursorY += 2f;
            DrawDivider(batch, pixel, x, cursorY, PanelWidth);
            cursorY += 4f;

            // 3. Damage Section (伤害)
            DamageResult dmg = model.Damage;
            DrawText(batch, font, "伤害", x + PadX, cursorY, SectionTitleColor, TextScale);
            cursorY += SectionHeaderHeight;

            DrawKeyValue(batch, font, x, ref cursorY, "总伤害倍率",
                string.Format(CultureInfo.InvariantCulture, "{0:0.000}x", dmg.TotalDamageMultiplier), ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "伤害加成",
                FormatSignedPercent(dmg.DamageBonusPercent, 1), dmg.DamageBonusPercent >= 0f ? ValueGreen : ValueOrange);
            DrawKeyValue(batch, font, x, ref cursorY, "单次伤害(0.85-1.15)",
                string.Format(CultureInfo.InvariantCulture, "{0} - {1}", dmg.MinDamage, dmg.MaxDamage), ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "暴击率",
                string.Format(CultureInfo.InvariantCulture, "{0}%", dmg.CritChancePercent), ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "每秒伤害(原版)",
                dmg.VanillaDps.ToString(CultureInfo.InvariantCulture), ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "每秒伤害(插件)",
                dmg.PluginDps.ToString(CultureInfo.InvariantCulture), ValueWhite);

            cursorY += 2f;
            DrawDivider(batch, pixel, x, cursorY, PanelWidth);
            cursorY += 4f;

            // 4. DoT Section (减益伤害)
            DrawText(batch, font, "减益伤害 (DoT)", x + PadX, cursorY, SectionTitleColor, TextScale);
            cursorY += SectionHeaderHeight;
            DrawKeyValue(batch, font, x, ref cursorY, "当前秒伤",
                Math.Round(model.Dot.CurrentDps).ToString(CultureInfo.InvariantCulture), ValueWhite);
            DrawKeyValue(batch, font, x, ref cursorY, "平均秒伤",
                Math.Round(model.Dot.AverageDps).ToString(CultureInfo.InvariantCulture), ValueGold);

            cursorY += 2f;
            DrawDivider(batch, pixel, x, cursorY, PanelWidth);
            cursorY += 4f;

            // 5. Sources Breakdown Section (加成来源明细)
            DrawText(batch, font, "加成来源明细", x + PadX, cursorY, SectionTitleColor, TextScale);
            cursorY += SectionHeaderHeight;

            sourcesToggleRect = new F5Rect(x + PadX, cursorY - 2f, PanelWidth - PadX * 2f, RowHeight);
            string toggleLabel = sourcesExpanded
                ? string.Format(CultureInfo.InvariantCulture, "… 明细共 {0} 项 (点此或按 I 收起)", model.Sources.Count)
                : string.Format(CultureInfo.InvariantCulture, "… 明细已收起 ({0} 项，点此或按 I 展开)", model.Sources.Count);
            DrawText(batch, font, toggleLabel, x + PadX, cursorY, HintTextColor, SmallScale);
            cursorY += RowHeight;

            if (sourcesExpanded)
            {
                if (model.Sources.Count == 0)
                {
                    DrawText(batch, font, "当前无生效的装备/药水加成", x + PadX + 8f, cursorY, HintTextColor, SmallScale);
                    cursorY += RowHeight;
                }
                else
                {
                    int maxVisible = Math.Min(model.Sources.Count, 18);
                    for (int i = 0; i < maxVisible; i++)
                    {
                        DrawSourceRow(batch, font, x, cursorY, model.Sources[i]);
                        cursorY += RowHeight;
                    }
                    if (model.Sources.Count > maxVisible)
                    {
                        DrawText(batch, font, string.Format(CultureInfo.InvariantCulture, "… 另有 {0} 项未显示", model.Sources.Count - maxVisible),
                            x + PadX + 20f, cursorY, HintTextColor, SmallScale);
                        cursorY += RowHeight;
                    }
                }
            }

            // 6. Summon Section (召唤类加成)
            if (showSummon && model.Summon != null)
            {
                cursorY += 2f;
                DrawDivider(batch, pixel, x, cursorY, PanelWidth);
                cursorY += 4f;

                DrawText(batch, font, "召唤类加成", x + PadX, cursorY, SectionTitleColor, TextScale);
                cursorY += SectionHeaderHeight;

                DrawKeyValue(batch, font, x, ref cursorY, "召唤标记效果栏数量",
                    string.Format(CultureInfo.InvariantCulture, "{0} 格", model.Summon.TagSlots), ValueWhite);
                DrawKeyValue(batch, font, x, ref cursorY, "栏位来源", model.Summon.TagSlotSource, HintTextColor);
                DrawKeyValue(batch, font, x, ref cursorY, "标记持续时间",
                    string.Format(CultureInfo.InvariantCulture, "×{0:0.##} ({1:0.#} 秒)", model.Summon.TagDurationMultiplier, model.Summon.TagDurationSeconds), ValueWhite);
                DrawKeyValue(batch, font, x, ref cursorY, "鞭子范围",
                    FormatSignedPercent(model.Summon.WhipRangeBonusPercent, 1), ValueWhite);
                DrawKeyValue(batch, font, x, ref cursorY, "仆从伤害加成",
                    FormatSignedPercent(model.Summon.MinionDamageBonusPercent, 1), ValueGreen);
                DrawKeyValue(batch, font, x, ref cursorY, "仆从栏位",
                    string.Format(CultureInfo.InvariantCulture, "{0} 个", model.Summon.MaxMinions), ValueWhite);
            }

            // 7. Footer (合计 - 与武器无关)
            cursorY += 3f;
            float footerY = Bounds.Bottom - 28f;
            UiSurface.Panel(batch, pixel, new F5Rect(x + 6f, footerY, PanelWidth - 12f, 23f), skin, FooterTint);
            DrawText(batch, font, "合计 (与武器无关)", x + PadX, footerY + 4f, ValueWhite, SmallScale);

            string footerSummary = string.Format(
                CultureInfo.InvariantCulture,
                "伤害 {0}   攻速 {1}   暴击 {2}",
                FormatSignedPercent(model.TotalNonWeaponDamagePercent, 1),
                FormatSignedPercent(model.TotalNonWeaponSpeedPercent, 1),
                FormatSignedPercent(model.TotalNonWeaponCritPercent, 1));
            DrawRightText(batch, font, footerSummary, x + PanelWidth - PadX, footerY + 4f, ValueGold, SmallScale);
        }

        private float MeasurePanelHeight(WeaponStatsViewModel model, bool collapsed, bool sourcesExpanded, bool showSummon)
        {
            if (collapsed) return TitleBarHeight + 2f;

            float h = TitleBarHeight + 5f;
            h += RowHeight * 2f + 6f; // weapon header + prefix line + divider
            h += SectionHeaderHeight + RowHeight * 7f + 6f; // attack speed section
            h += SectionHeaderHeight + RowHeight * 6f + 6f; // damage section
            h += SectionHeaderHeight + RowHeight * 2f + 6f; // DoT section
            h += SectionHeaderHeight + RowHeight; // sources header + toggle line
            if (sourcesExpanded)
            {
                int count = model.Sources.Count == 0 ? 1 : Math.Min(model.Sources.Count, 18) + (model.Sources.Count > 18 ? 1 : 0);
                h += count * RowHeight;
            }
            if (showSummon)
            {
                h += 6f + SectionHeaderHeight + RowHeight * 6f;
            }
            h += 30f; // footer
            return h;
        }

        private void DrawKeyValue(SpriteBatch batch, DynamicSpriteFont font, float panelX, ref float y, string label, string value, Color valueColor)
        {
            DrawText(batch, font, label, panelX + PadX, y, LabelColor, SmallScale);
            DrawRightText(batch, font, value, panelX + PanelWidth - PadX, y, valueColor, SmallScale);
            y += RowHeight;
        }

        private void DrawSourceRow(SpriteBatch batch, DynamicSpriteFont font, float panelX, float y, StatSourceEntry entry)
        {
            float nameX = panelX + PadX;
            if (entry.IsBuffIcon && entry.IconId > 0)
            {
                DrawBuffIcon(batch, entry.IconId, nameX, y + 1f, 16f);
                nameX += 20f;
            }
            else if (!entry.IsBuffIcon && entry.Kind != StatSourceKind.AccessoryPrefix && entry.IconId > 0)
            {
                DrawItemIcon(batch, entry.IconId, nameX, y + 1f, 16f);
                nameX += 20f;
            }
            else
            {
                nameX += 20f;
            }

            DrawText(batch, font, entry.DisplayName, nameX, y, ValueWhite, SmallScale);

            // Build right-aligned stat summary for this source
            var parts = new List<string>(3);
            if (Math.Abs(entry.DamageBonus) > 0.0005f)
            {
                if (entry.IsMultiplicative)
                {
                    float factor = entry.MultiplicativeFactor > 1.001f ? entry.MultiplicativeFactor : 1.10f;
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} ×{1:0.00} ({2})", entry.DamageLabel, factor, FormatSignedPercent(entry.DamageBonus * 100f, 1)));
                }
                else
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", entry.DamageLabel, FormatSignedPercent(entry.DamageBonus * 100f, 1)));
            }
            if (Math.Abs(entry.SpeedBonus) > 0.0005f)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", entry.SpeedLabel, FormatSignedPercent(entry.SpeedBonus * 100f, 1)));
            }
            if (Math.Abs(entry.CritBonus) > 0.05f)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", entry.CritLabel, FormatSignedPercent(entry.CritBonus, 1)));
            }

            if (parts.Count > 0)
            {
                string summary = string.Join("   ", parts.ToArray());
                DrawRightText(batch, font, summary, panelX + PanelWidth - PadX, y, ValueWhite, SmallScale);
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

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static void DrawRightText(SpriteBatch batch, DynamicSpriteFont font, string text, float rightX, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Vector2 size = font.MeasureString(text) * scale;
            Utils.DrawBorderStringFourWay(batch, font, text, rightX - size.X, y, color, Color.Black, Vector2.Zero, scale);
        }

        private static void DrawDivider(SpriteBatch batch, Texture2D pixel, float x, float y, float width)
        {
            batch.Draw(pixel, new Rectangle((int)(x + 6f), (int)y, (int)(width - 12f), 1), DividerColor);
        }

        private static string FormatSignedPercent(float value, int decimals)
        {
            string format = decimals == 1 ? "0.0" : "0";
            string sign = value >= 0f ? "+" : string.Empty;
            return sign + value.ToString(format, CultureInfo.InvariantCulture) + "%";
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }
    }
}
