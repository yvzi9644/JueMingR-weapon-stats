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
    // Compact native-styled floating DPS delta preview card shown beside the
    // cursor when hovering accessories, armor, or weapons (including Goblin Reforge).
    internal sealed class HoverDpsPreviewHud
    {
        private const float PanelWidth = 340f;
        private const float PadX = 10f;
        private const float ScreenMargin = 8f;

        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color SubPanelTint = new Color(205, 210, 224);
        private static readonly Color DividerColor = Color.White * 0.30f;
        private static readonly Color PositiveColor = Color.LightGreen;
        private static readonly Color NegativeColor = new Color(255, 110, 110);
        private static readonly Color NeutralColor = new Color(200, 210, 228);
        private static readonly Color MutedColor = new Color(180, 194, 216);

        private readonly HostWeaponStats host;
        private readonly Dictionary<int, Texture2D> itemIconCache = new Dictionary<int, Texture2D>();

        internal HoverDpsPreviewHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
        }

        internal void Draw(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.HoverDpsPreviewEnabled) return;
            if (Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                return;
            }

            HoverDpsPreviewViewModel vm = host.CurrentHoverPreview;
            if (vm == null || !vm.Visible) return;

            DynamicSpriteFont font = FontAssets.MouseText == null ? null : FontAssets.MouseText.Value;
            Texture2D pixel = TextureAssets.MagicPixel == null ? null : TextureAssets.MagicPixel.Value;
            Texture2D skin = TextureAssets.InventoryBack == null ? null : TextureAssets.InventoryBack.Value;
            if (font == null || pixel == null || skin == null) return;

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            float panelW = Clamp(uiW * 0.28f, 300f, PanelWidth);
            bool hasSummary = !string.IsNullOrEmpty(vm.StatDeltaSummary);
            bool hasPrefixes = vm.PrefixComparisons.Count > 0;
            bool hasMinions = vm.MinionSlotDelta != 0;
            bool hasMana = vm.HasManaCostChange;
            bool hasDef = vm.HasDefenseChange;
            bool hasSwaps = vm.EquippedSwapComparisons.Count > 0;
            float swapRowH = uiH < 700f ? 16f : 18f;

            float height = 10f + 22f + 16f + 6f + 24f + 18f;
            if (hasSummary) height += 18f;
            if (hasMinions) height += 18f;
            if (hasMana) height += 18f;
            if (hasDef) height += 54f;
            if (hasPrefixes) height += 8f + 16f + 26f;
            if (hasSwaps) height += 8f + 16f + vm.EquippedSwapComparisons.Count * swapRowH;
            height += 8f;

            // Smart near-cursor docking that stays close to the player's gaze, avoids the
            // equipment column, vanilla tooltip, inventory/chest, and actively dodges the
            // WeaponStatsHud panel so the two cards never overlap.
            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;

            float maxX = Math.Max(ScreenMargin, uiW - panelW - ScreenMargin);
            float maxY = Math.Max(ScreenMargin, uiH - height - ScreenMargin);

            float x;
            float y;
            if (mx > uiW * 0.52f)
            {
                // Hovering right-side equipment/social slots: place strictly to the left of the
                // vanilla/detailed tooltip (~385px from right edge) and vertically aligned near
                // the cursor so tall tooltips clamped upward never clip the preview card.
                float tooltipReserve = Math.Min(395f, uiW * 0.34f);
                float preferredX = uiW - tooltipReserve - panelW;
                float preferredY = my - height * 0.45f;
                x = Clamp(preferredX, ScreenMargin, maxX);
                y = Clamp(preferredY, 24f, maxY);
            }
            else
            {
                // Hovering left-side inventory/chest/shop/reforge: dock cleanly to the left of
                // the minimap / equipment column so it never collides with inventory or tooltip.
                float rightReserve = Main.mapEnabled ? 290f : 220f;
                float dockX = uiW - rightReserve - panelW;
                if (dockX < uiW * 0.50f)
                {
                    dockX = uiW - 215f - panelW;
                }
                float dockY = Math.Max(140f, uiH * 0.20f);
                x = Clamp(dockX, ScreenMargin, maxX);
                y = Clamp(dockY, ScreenMargin, maxY);
            }

            // Actively avoid overlapping WeaponStatsHud if it is visible nearby
            if (host.Hud != null && host.Hud.Visible)
            {
                F5Rect statsBounds = host.Hud.Bounds;
                var candidate = new F5Rect(x, y, panelW, height);
                if (RectsOverlap(candidate, statsBounds))
                {
                    float rightOfStats = statsBounds.Right + 10f;
                    float leftOfStats = statsBounds.X - panelW - 10f;
                    bool canRight = rightOfStats + panelW <= uiW - ScreenMargin;
                    bool canLeft = leftOfStats >= ScreenMargin;
                    if (mx > uiW * 0.52f)
                    {
                        if (canLeft) x = leftOfStats;
                        else if (canRight) x = rightOfStats;
                    }
                    else
                    {
                        if (canRight) x = rightOfStats;
                        else if (canLeft) x = leftOfStats;
                    }
                    x = Clamp(x, ScreenMargin, maxX);
                }
            }

            var bounds = new F5Rect(x, y, panelW, height);
            UiSurface.Panel(batch, pixel, bounds, skin, WindowTint, true);

            float curY = y + 7f;
            float innerW = panelW - PadX * 2f;

            // Header: Icon + Title + Action badge
            DrawItemIcon(batch, vm.ItemType, x + PadX, curY + 1f, 18f);
            string title = TrimText(vm.HeaderTitle, 15);
            DrawText(batch, font, title, x + PadX + 22f, curY, Color.Gold, 0.76f);

            if (!string.IsNullOrEmpty(vm.ActionLabel))
            {
                Vector2 bSz = font.MeasureString(vm.ActionLabel) * 0.66f;
                DrawText(batch, font, vm.ActionLabel, x + panelW - PadX - bSz.X, curY + 2f, Color.LightSkyBlue, 0.66f);
            }
            curY += 20f;

            // Compare target subtitle
            DrawText(batch, font, TrimText(vm.CompareTargetLabel, 34), x + PadX, curY, MutedColor, 0.64f);
            curY += 16f;

            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)innerW, 1), DividerColor);
            curY += 5f;

            // Main DPS delta row
            Color deltaColor = vm.DpsDeltaPercent > 0.05f
                ? PositiveColor
                : (vm.DpsDeltaPercent < -0.05f ? NegativeColor : NeutralColor);
            string pctText = (vm.DpsDeltaPercent > 0.05f ? "+" : "") +
                vm.DpsDeltaPercent.ToString("0.0", CultureInfo.InvariantCulture) + "% DPS";
            DrawText(batch, font, pctText, x + PadX, curY, deltaColor, 0.86f);

            string dpsRange = string.Format(
                CultureInfo.InvariantCulture,
                "理论: {0} -> {1}",
                Math.Round(vm.BaselineDps),
                Math.Round(vm.NewDps));
            Vector2 dSz = font.MeasureString(dpsRange) * 0.68f;
            DrawText(batch, font, dpsRange, x + panelW - PadX - dSz.X, curY + 3f, Color.White, 0.68f);
            curY += 23f;

            // Breakdown row: Damage, Crit, Speed/Frames
            string frameText;
            Color frameColor = Color.White;
            if (vm.SpeedUnaffected)
            {
                frameText = "攻速: 不受影响";
                frameColor = MutedColor;
            }
            else if (vm.FramesAfter < vm.FramesBefore)
            {
                frameText = string.Format(CultureInfo.InvariantCulture, "帧数: {0}->{1} (降{2}帧!)", vm.FramesBefore, vm.FramesAfter, vm.FramesBefore - vm.FramesAfter);
                frameColor = Color.Gold;
            }
            else if (vm.FramesAfter > vm.FramesBefore)
            {
                frameText = string.Format(CultureInfo.InvariantCulture, "帧数: {0}->{1} (慢{2}帧)", vm.FramesBefore, vm.FramesAfter, vm.FramesAfter - vm.FramesBefore);
                frameColor = NegativeColor;
            }
            else
            {
                frameText = string.Format(CultureInfo.InvariantCulture, "帧数: {0}帧(不变)", vm.FramesAfter);
                frameColor = MutedColor;
            }

            string detailLeft = string.Format(
                CultureInfo.InvariantCulture,
                "单发 {0}->{1}  暴击 {2}%->{3}%",
                vm.DamageBefore, vm.DamageAfter, vm.CritBefore, vm.CritAfter);
            DrawText(batch, font, detailLeft, x + PadX, curY, new Color(225, 232, 244), 0.66f);
            Vector2 fSz = font.MeasureString(frameText) * 0.66f;
            DrawText(batch, font, frameText, x + panelW - PadX - fSz.X, curY, frameColor, 0.66f);
            curY += 18f;

            if (hasSummary)
            {
                DrawText(batch, font, "属性变化: " + vm.StatDeltaSummary, x + PadX, curY, new Color(210, 224, 245), 0.66f);
                curY += 18f;
            }

            if (hasMinions)
            {
                string sign = vm.MinionSlotDelta > 0 ? "+" : "";
                string mText = string.Format(
                    CultureInfo.InvariantCulture,
                    "召唤栏位: {0}->{1} ({2}{3}栏{4})",
                    vm.MinionSlotsBefore,
                    vm.MinionSlotsAfter,
                    sign,
                    vm.MinionSlotDelta,
                    vm.MinionSlotsFoldedIntoDps ? ", 已折算入DPS" : "");
                DrawText(batch, font, mText, x + PadX, curY, vm.MinionSlotDelta > 0 ? Color.LightSkyBlue : NegativeColor, 0.66f);
                curY += 18f;
            }

            if (hasMana)
            {
                string manaLine = string.Format(
                    CultureInfo.InvariantCulture,
                    "蓝量消耗: {0}->{1}/次 ({2:0.0}->{3:0.0}/秒)",
                    vm.ManaCostBefore,
                    vm.ManaCostAfter,
                    vm.ManaPerSecBefore,
                    vm.ManaPerSecAfter);
                Color manaCol = vm.ManaCostDeltaPercent < -0.1f ? Color.LightSkyBlue : (vm.ManaCostDeltaPercent > 0.1f ? NegativeColor : new Color(190, 220, 255));
                DrawText(batch, font, manaLine, x + PadX, curY, manaCol, 0.66f);
                curY += 18f;
            }

            if (hasDef)
            {
                string hitsB = vm.HitsToDieBefore > 99 ? "99+" : vm.HitsToDieBefore.ToString(CultureInfo.InvariantCulture);
                string hitsA = vm.HitsToDieAfter > 99 ? "99+" : vm.HitsToDieAfter.ToString(CultureInfo.InvariantCulture);
                string hHitsB = vm.HeavyHitsToDieBefore > 99 ? "99+" : vm.HeavyHitsToDieBefore.ToString(CultureInfo.InvariantCulture);
                string hHitsA = vm.HeavyHitsToDieAfter > 99 ? "99+" : vm.HeavyHitsToDieAfter.ToString(CultureInfo.InvariantCulture);
                if (vm.DamageTakenBefore != vm.DamageTakenAfter || vm.HeavyDamageTakenBefore != vm.HeavyDamageTakenAfter)
                {
                    string defSign = vm.DamageTakenDeltaPercent > 0.05f ? "+" : "";
                    string defLine1 = string.Format(
                        CultureInfo.InvariantCulture,
                        "弹幕({0}·{1}): {2}->{3} 上限{4}->{5} ({6}{7:0.0}%)",
                        vm.BossRefLabel,
                        vm.BossRefHitDamage,
                        vm.DamageTakenBefore,
                        vm.DamageTakenAfter,
                        vm.DamageTakenBeforeMax,
                        vm.DamageTakenAfterMax,
                        defSign,
                        vm.DamageTakenDeltaPercent);
                    Color defCol = vm.DamageTakenDeltaPercent < -0.05f
                        ? PositiveColor
                        : (vm.DamageTakenDeltaPercent > 0.05f ? NegativeColor : Color.LightSkyBlue);
                    DrawText(batch, font, defLine1, x + PadX, curY, defCol, 0.62f);
                    curY += 18f;

                    string hSafeB = vm.HeavySafeHitsBefore > 99 ? "99+" : vm.HeavySafeHitsBefore.ToString(CultureInfo.InvariantCulture);
                    string hSafeA = vm.HeavySafeHitsAfter > 99 ? "99+" : vm.HeavySafeHitsAfter.ToString(CultureInfo.InvariantCulture);
                    bool lethalAfter = vm.PlayerMaxLife > 0 && vm.HeavyDamageTakenAfterMax >= vm.PlayerMaxLife;
                    string hSign = vm.HeavyDamageTakenDeltaPercent > 0.05f ? "+" : "";
                    string defLine2 = lethalAfter
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "大招({0}·{1}): {2}->{3} 上限{4} ⚠秒杀 ({5}{6:0.0}%)",
                            vm.BossRefHeavyLabel,
                            vm.BossRefHeavyHitDamage,
                            vm.HeavyDamageTakenBefore,
                            vm.HeavyDamageTakenAfter,
                            vm.HeavyDamageTakenAfterMax,
                            hSign,
                            vm.HeavyDamageTakenDeltaPercent)
                        : string.Format(
                            CultureInfo.InvariantCulture,
                            "大招({0}·{1}): {2}->{3} 保底抗{4}->{5}下 ({6}{7:0.0}%)",
                            vm.BossRefHeavyLabel,
                            vm.BossRefHeavyHitDamage,
                            vm.HeavyDamageTakenBefore,
                            vm.HeavyDamageTakenAfter,
                            hSafeB,
                            hSafeA,
                            hSign,
                            vm.HeavyDamageTakenDeltaPercent);
                    Color hCol = lethalAfter
                        ? NegativeColor
                        : (vm.HeavyDamageTakenDeltaPercent < -0.05f
                            ? PositiveColor
                            : (vm.HeavyDamageTakenDeltaPercent > 0.05f ? NegativeColor : new Color(255, 185, 130)));
                    DrawText(batch, font, defLine2, x + PadX, curY, hCol, 0.62f);
                    curY += 18f;

                    string ehpSign = vm.EhpDeltaPercent > 0.05f ? "+" : "";
                    string defLine3 = string.Format(
                        CultureInfo.InvariantCulture,
                        "中击 {0}->{1} · 有效血量 {2}->{3} ({4}{5:0.0}%)",
                        vm.MedDamageTakenBefore,
                        vm.MedDamageTakenAfter,
                        vm.EhpBefore,
                        vm.EhpAfter,
                        ehpSign,
                        vm.EhpDeltaPercent);
                    Color ehpCol = vm.EhpDeltaPercent > 0.05f
                        ? new Color(170, 235, 255)
                        : (vm.EhpDeltaPercent < -0.05f ? NegativeColor : MutedColor);
                    DrawText(batch, font, defLine3, x + PadX, curY, ehpCol, 0.62f);
                    curY += 18f;
                }
                else
                {
                    string regenSign = vm.LifeRegenDeltaPerSec >= 0f ? "+" : "";
                    string defLine1 = string.Format(
                        CultureInfo.InvariantCulture,
                        "生命回复: {0}{1:0.0}/秒 (单次承伤不变)",
                        regenSign,
                        vm.LifeRegenDeltaPerSec);
                    DrawText(batch, font, defLine1, x + PadX, curY, vm.LifeRegenDeltaPerSec >= 0f ? PositiveColor : NegativeColor, 0.62f);
                    curY += 18f;

                    string defLine2 = string.Format(
                        CultureInfo.InvariantCulture,
                        "参考({0}): 弹幕{1}(抗{2}下) · 重击{3}(抗{4}下)",
                        vm.BossRefLabel,
                        vm.DamageTakenBefore,
                        hitsB,
                        vm.HeavyDamageTakenBefore,
                        hHitsB);
                    DrawText(batch, font, defLine2, x + PadX, curY, MutedColor, 0.62f);
                    curY += 18f;

                    string defLine3 = string.Format(
                        CultureInfo.InvariantCulture,
                        "有效血量(弹幕基准): {0}",
                        vm.EhpBefore);
                    DrawText(batch, font, defLine3, x + PadX, curY, MutedColor, 0.62f);
                    curY += 18f;
                }
            }

            if (hasPrefixes)
            {
                curY += 2f;
                batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)innerW, 1), DividerColor);
                curY += 5f;

                DrawText(batch, font, "词缀重铸收益对比 (相对当前词缀):", x + PadX, curY, MutedColor, 0.64f);
                curY += 16f;

                float gap = 5f;
                float chipW = (innerW - gap * 2f) / 3f;
                for (int i = 0; i < vm.PrefixComparisons.Count && i < 3; i++)
                {
                    PrefixCompareEntry entry = vm.PrefixComparisons[i];
                    var chipRect = new F5Rect(x + PadX + i * (chipW + gap), curY, chipW, 24f);
                    UiSurface.Panel(batch, pixel, chipRect, skin, SubPanelTint, false);

                    string pDelta = entry.IsCurrentPrefix
                        ? "当前"
                        : ((entry.DpsDeltaPercent > 0.05f ? "+" : "") + entry.DpsDeltaPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%");
                    if (entry.BreaksFrameThreshold && !entry.IsCurrentPrefix)
                    {
                        pDelta = pDelta + "*";
                    }

                    Color nameCol = entry.IsBest ? Color.Gold : Color.White;
                    Color valCol = entry.IsCurrentPrefix
                        ? Color.LightSkyBlue
                        : (entry.DpsDeltaPercent > 0.05f ? PositiveColor : (entry.DpsDeltaPercent < -0.05f ? NegativeColor : MutedColor));

                    string line = entry.PrefixName + " " + pDelta;
                    Vector2 lSz = font.MeasureString(line) * 0.66f;
                    float tx = chipRect.X + (chipRect.Width - lSz.X) * 0.5f;
                    float ty = chipRect.Y + 4f;
                    DrawText(batch, font, entry.PrefixName + " ", tx, ty, nameCol, 0.66f);
                    float nameW = font.MeasureString(entry.PrefixName + " ").X * 0.66f;
                    DrawText(batch, font, pDelta, tx + nameW, ty, valCol, 0.66f);

                    if (entry.IsBest)
                    {
                        batch.Draw(pixel, new Rectangle((int)(chipRect.X + 6f), (int)(chipRect.Bottom - 3f), (int)(chipRect.Width - 12f), 2), Color.Gold);
                    }
                }
                curY += 26f;
            }

            if (hasSwaps)
            {
                curY += 2f;
                batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)innerW, 1), DividerColor);
                curY += 5f;

                DrawText(batch, font, "替换已装备饰品对比 (跨饰品):", x + PadX, curY, MutedColor, 0.64f);
                curY += 16f;

                for (int i = 0; i < vm.EquippedSwapComparisons.Count; i++)
                {
                    AccessorySwapCompareEntry swap = vm.EquippedSwapComparisons[i];
                    if (swap.DpsDeltaPercent > 0.05f)
                    {
                        batch.Draw(pixel, new Rectangle((int)(x + PadX - 2f), (int)(curY - 1f), (int)(innerW + 4f), 17), PositiveColor * 0.08f);
                    }

                    DrawItemIcon(batch, swap.EquippedItemType, x + PadX, curY + 1f, 15f);

                    string eqLabel = string.IsNullOrEmpty(swap.EquippedPrefixName)
                        ? swap.EquippedName
                        : (swap.EquippedPrefixName + " " + swap.EquippedName);
                    if (swap.IsSameType)
                    {
                        eqLabel = eqLabel + "(同款)";
                    }
                    DrawText(batch, font, "换 " + TrimText(eqLabel, 15), x + PadX + 19f, curY, new Color(225, 232, 244), 0.65f);

                    string valText = (swap.DpsDeltaPercent > 0.05f ? "+" : "") +
                        swap.DpsDeltaPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                    if (swap.BreaksFrameThreshold)
                    {
                        valText = valText + "*";
                    }
                    if (swap.MinionSlotDelta != 0)
                    {
                        valText = valText + (swap.MinionSlotDelta > 0 ? " +" : " ") +
                            swap.MinionSlotDelta.ToString(CultureInfo.InvariantCulture) + "栏";
                    }
                    if (Math.Abs(swap.ManaCostDeltaPercent) >= 0.5f)
                    {
                        valText = valText + (swap.ManaCostDeltaPercent > 0f ? " +" : " ") +
                            swap.ManaCostDeltaPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%蓝";
                    }
                    if (Math.Abs(swap.DamageTakenDeltaPercent) >= 0.5f)
                    {
                        valText = valText + " 伤" + (swap.DamageTakenDeltaPercent > 0f ? "+" : "") +
                            swap.DamageTakenDeltaPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
                    }

                    Color valCol = swap.DpsDeltaPercent > 0.05f
                        ? PositiveColor
                        : (swap.DpsDeltaPercent < -0.05f ? NegativeColor : NeutralColor);
                    Vector2 vSz = font.MeasureString(valText) * 0.66f;
                    DrawText(batch, font, valText, x + panelW - PadX - vSz.X, curY, valCol, 0.66f);

                    curY += swapRowH;
                }
            }
        }

        private void DrawItemIcon(SpriteBatch batch, int itemType, float x, float y, float size)
        {
            if (itemType <= 0 || TextureAssets.Item == null || itemType >= TextureAssets.Item.Length) return;
            Texture2D tex;
            if (!itemIconCache.TryGetValue(itemType, out tex) || tex == null || tex.IsDisposed)
            {
                Main.instance.LoadItem(itemType);
                tex = TextureAssets.Item[itemType]?.Value;
                itemIconCache[itemType] = tex;
            }
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;
            float scale = Math.Min(size / Math.Max(1, tex.Width), size / Math.Max(1, tex.Height));
            float dw = tex.Width * scale;
            float dh = tex.Height * scale;
            batch.Draw(tex, new Vector2(x + (size - dw) * 0.5f, y + (size - dh) * 0.5f), null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static string TrimText(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Length > maxLen ? text.Substring(0, maxLen) + ".." : text;
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }


        private static bool RectsOverlap(F5Rect a, F5Rect b)
        {
            return a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
