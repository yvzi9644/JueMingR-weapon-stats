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
    // Compact high-contrast Boss debuff countdown HUD with missing/low alerts
    // and offhand weapon readiness readout. Supports Alt+LeftClick or MiddleClick drag.
    internal sealed class BossDebuffHud
    {
        private const float PanelWidth = 276f;
        private const float PadX = 10f;
        private const float TitleHeight = 24f;
        private const float EntryHeight = 22f;
        private const float FooterHeight = 20f;
        private const float ScreenMargin = 6f;

        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color DividerColor = Color.White * 0.30f;
        private static readonly Color BarBgColor = new Color(20, 24, 36) * 0.85f;
        private static readonly Color DefenseBarColor = new Color(255, 206, 70);
        private static readonly Color DotBarColor = new Color(110, 215, 130);
        private static readonly Color WhipTagBarColor = new Color(135, 195, 255);
        private static readonly Color LowBarColor = new Color(255, 130, 60);
        private static readonly Color MissingBarColor = new Color(235, 70, 70);
        private static readonly Color ImmuneTextColor = new Color(165, 175, 195);

        private readonly HostWeaponStats host;
        private readonly Dictionary<int, Texture2D> buffIconCache = new Dictionary<int, Texture2D>();
        private readonly Dictionary<int, Texture2D> itemIconCache = new Dictionary<int, Texture2D>();

        private bool dragging;
        private bool leftTail;
        private Vector2 dragOffset;
        private F5Rect lastBounds;
        private bool visible;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal BossDebuffHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            dragging = false;
            leftTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            visible = false;
            lastBounds = default(F5Rect);
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || !visible || lastBounds.Width <= 0f)
            {
                if (dragging)
                {
                    dragging = false;
                    host.SaveDebuffPosition(new WindowPosition((int)Math.Round(lastBounds.X), (int)Math.Round(lastBounds.Y)));
                }
                leftTail = false;
                OwnsPointer = false;
                ConsumeLeft = false;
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

            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);
            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool previewMode = host != null && host.BossDebuffConfigPanel != null && host.BossDebuffConfigPanel.Visible;
            bool dragButtonDown = middleDown || (leftDown && (altDown || previewMode));
            bool inside = lastBounds.Contains(mx, my);

            if (!dragging)
            {
                if (inside && dragButtonDown)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - lastBounds.X, my - lastBounds.Y);
                }
            }
            else
            {
                if (!dragButtonDown)
                {
                    dragging = false;
                    host.SaveDebuffPosition(new WindowPosition((int)Math.Round(lastBounds.X), (int)Math.Round(lastBounds.Y)));
                }
                else
                {
                    float nx = Clamp(mx - dragOffset.X, ScreenMargin, Math.Max(ScreenMargin, uiW - lastBounds.Width - ScreenMargin));
                    float ny = Clamp(my - dragOffset.Y, ScreenMargin, Math.Max(ScreenMargin, uiH - lastBounds.Height - ScreenMargin));
                    host.SetDraftDebuffPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }

            if (!leftDown)
            {
                leftTail = false;
            }
            else if (dragging || (inside && (previewMode || altDown)))
            {
                leftTail = true;
            }

            ConsumeLeft = leftTail || (dragging && leftDown) || (inside && leftDown && (previewMode || altDown));
            OwnsPointer = dragging || leftTail || (inside && (previewMode || dragButtonDown));
        }

        internal void Draw(SpriteBatch batch)
        {
            if (batch == null || host == null)
            {
                visible = false;
                return;
            }

            bool previewMode = host.BossDebuffConfigPanel.Visible;
            if (!host.BossDebuffEnabled && !previewMode)
            {
                visible = false;
                return;
            }

            if (Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                visible = false;
                return;
            }

            BossDebuffViewModel vm = host.CurrentDebuffViewModel;
            bool hasLiveTarget = vm != null && vm.HasTarget && (vm.Entries.Count > 0 || vm.IsBoss);
            if (!hasLiveTarget && !previewMode)
            {
                visible = false;
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText.Value;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Texture2D skin = TextureAssets.InventoryBack == null ? null : TextureAssets.InventoryBack.Value;
            if (font == null || pixel == null || skin == null)
            {
                visible = false;
                return;
            }

            if (!hasLiveTarget)
            {
                vm = BuildPreviewModel(host.Preferences.Value, vm);
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f)
            {
                visible = false;
                return;
            }

            int rowCount = Math.Min(vm.Entries.Count, 10);
            float height = TitleHeight + 6f + Math.Max(1, rowCount) * EntryHeight + 8f + FooterHeight + 6f;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            WindowPosition saved = host.ActiveDebuffPosition;
            float x = saved != null ? saved.X : (uiW - PanelWidth) * 0.5f;
            float y = saved != null ? saved.Y : 28f;
            x = Clamp(x, ScreenMargin, Math.Max(ScreenMargin, uiW - PanelWidth - ScreenMargin));
            y = Clamp(y, ScreenMargin, Math.Max(ScreenMargin, uiH - height - ScreenMargin));

            lastBounds = new F5Rect(x, y, PanelWidth, height);
            visible = true;

            UiSurface.Panel(batch, pixel, lastBounds, skin, WindowTint, true);

            // Header
            string title = vm.TargetName;
            if (title.Length > 14) title = title.Substring(0, 14) + "...";
            if (!hasLiveTarget) title = title + " (预览)";
            DrawText(batch, font, title, x + PadX, y + 5f, Color.Gold, 0.78f);

            if (!string.IsNullOrEmpty(vm.TriggerStatusText))
            {
                Vector2 stSz = font.MeasureString(vm.TriggerStatusText) * 0.70f;
                DrawText(batch, font, vm.TriggerStatusText, x + PanelWidth - PadX - stSz.X, y + 6f, Color.LightSkyBlue, 0.70f);
            }
            else if (vm.NeedsRefresh && hasLiveTarget)
            {
                string warn = "需补挂!";
                Vector2 wSz = font.MeasureString(warn) * 0.72f;
                float pulse = 0.65f + 0.35f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 10.0);
                DrawText(batch, font, warn, x + PanelWidth - PadX - wSz.X, y + 6f, new Color(255, 95, 95) * pulse, 0.72f);
            }

            float curY = y + TitleHeight + 2f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
            curY += 4f;

            if (rowCount == 0)
            {
                DrawText(batch, font, "当前无受监控减益", x + PadX, curY + 2f, ImmuneTextColor, 0.72f);
                curY += EntryHeight;
            }
            else
            {
                for (int i = 0; i < rowCount; i++)
                {
                    DrawEntryRow(batch, pixel, font, vm.Entries[i], x + PadX, curY, PanelWidth - PadX * 2f);
                    curY += EntryHeight;
                }
            }

            curY += 3f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)(PanelWidth - PadX * 2f), 1), DividerColor);
            curY += 4f;

            // Footer: offhand readiness
            string slotText = vm.OffhandSlot >= 0
                ? "副手[" + (vm.OffhandSlot == 9 ? "0" : (vm.OffhandSlot + 1).ToString(CultureInfo.InvariantCulture)) + "]: " + TrimName(vm.OffhandWeaponName, 9)
                : "副手: 未检测到武器";
            string modeText = vm.AutoRefreshEnabled
                ? ("自动:" + vm.ThresholdSeconds + "s" + (vm.IsMultiplayerEstimated && hasLiveTarget ? "·估算" : string.Empty))
                : (vm.IsMultiplayerEstimated && hasLiveTarget ? "手动·估算" : "手动快捷键");
            DrawText(batch, font, slotText, x + PadX, curY, vm.OffhandSlot >= 0 ? new Color(210, 224, 245) : new Color(255, 165, 110), 0.68f);
            Vector2 mSz = font.MeasureString(modeText) * 0.68f;
            DrawText(batch, font, modeText, x + PanelWidth - PadX - mSz.X, curY, vm.AutoRefreshEnabled ? Color.LightGreen : new Color(185, 198, 220), 0.68f);
        }

        private void DrawEntryRow(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, BossDebuffEntry entry, float x, float y, float width)
        {
            const float iconSize = 16f;
            DrawBuffIcon(batch, entry.BuffId, x, y + 2f, iconSize);

            float barX = x + iconSize + 5f;
            float barW = width - iconSize - 5f;
            float barH = EntryHeight - 4f;

            batch.Draw(pixel, new Rectangle((int)barX, (int)(y + 1f), (int)barW, (int)barH), BarBgColor);

            Color fillColor = ResolveBarColor(entry);
            if (!entry.IsMissingWarning && !entry.IsImmune)
            {
                int fillW = (int)Math.Round(barW * entry.FillRatio);
                if (fillW > 0)
                {
                    batch.Draw(pixel, new Rectangle((int)barX, (int)(y + 1f), fillW, (int)barH), fillColor * 0.42f);
                }
            }
            else if (entry.IsMissingWarning)
            {
                float pulse = 0.28f + 0.18f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 8.0);
                batch.Draw(pixel, new Rectangle((int)barX, (int)(y + 1f), (int)barW, (int)barH), MissingBarColor * pulse);
            }

            string leftLabel = string.IsNullOrEmpty(entry.EffectTag)
                ? entry.ShortName
                : entry.ShortName + " (" + entry.EffectTag + ")";
            Color leftColor = entry.IsImmune
                ? ImmuneTextColor
                : (entry.IsMissingWarning ? new Color(255, 145, 145) : Color.White);
            DrawText(batch, font, leftLabel, barX + 5f, y + 2f, leftColor, 0.72f);

            string rightText;
            Color rightColor;
            if (entry.IsImmune)
            {
                rightText = "免疫";
                rightColor = ImmuneTextColor;
            }
            else if (entry.IsMissingWarning)
            {
                rightText = "缺失!";
                rightColor = new Color(255, 105, 105);
            }
            else
            {
                string secText = entry.RemainingSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s";
                rightText = entry.IsEstimated ? ("~" + secText) : secText;
                rightColor = entry.IsLowWarning ? LowBarColor : Color.White;
            }

            Vector2 rSz = font.MeasureString(rightText) * 0.74f;
            DrawText(batch, font, rightText, barX + barW - rSz.X - 5f, y + 2f, rightColor, 0.74f);
        }

        private static Color ResolveBarColor(BossDebuffEntry entry)
        {
            if (entry.IsMissingWarning) return MissingBarColor;
            if (entry.IsLowWarning) return LowBarColor;
            if (entry.Category == BossDebuffCategory.DefenseShred) return DefenseBarColor;
            if (entry.Category == BossDebuffCategory.WhipTag) return WhipTagBarColor;
            return DotBarColor;
        }

        private void DrawBuffIcon(SpriteBatch batch, int buffId, float x, float y, float size)
        {
            if (buffId < 0)
            {
                int itemType = -buffId;
                if (TextureAssets.Item == null || itemType >= TextureAssets.Item.Length) return;
                Texture2D itemTex;
                if (!itemIconCache.TryGetValue(itemType, out itemTex) || itemTex == null || itemTex.IsDisposed)
                {
                    Main.instance.LoadItem(itemType);
                    itemTex = TextureAssets.Item[itemType]?.Value;
                    itemIconCache[itemType] = itemTex;
                }
                if (itemTex == null || itemTex.IsDisposed || itemTex.Width <= 0 || itemTex.Height <= 0) return;
                float itemScale = Math.Min(size / itemTex.Width, size / itemTex.Height);
                float dw = itemTex.Width * itemScale;
                float dh = itemTex.Height * itemScale;
                batch.Draw(itemTex, new Vector2(x + (size - dw) * 0.5f, y + (size - dh) * 0.5f), null, Color.White, 0f, Vector2.Zero, itemScale, SpriteEffects.None, 0f);
                return;
            }
            if (buffId == 0 || TextureAssets.Buff == null || buffId >= TextureAssets.Buff.Length) return;
            Texture2D tex;
            if (!buffIconCache.TryGetValue(buffId, out tex) || tex == null || tex.IsDisposed)
            {
                tex = TextureAssets.Buff[buffId]?.Value;
                buffIconCache[buffId] = tex;
            }
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;
            float scale = Math.Min(size / tex.Width, size / tex.Height);
            batch.Draw(tex, new Vector2(x, y), null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static BossDebuffViewModel BuildPreviewModel(WeaponStatsPreferences prefs, BossDebuffViewModel live)
        {
            var preview = new BossDebuffViewModel
            {
                HasTarget = true,
                TargetName = "Boss 减益监控",
                IsBoss = true,
                OffhandSlot = live != null ? live.OffhandSlot : -1,
                OffhandWeaponName = live != null ? live.OffhandWeaponName : string.Empty,
                AutoRefreshEnabled = prefs != null && prefs.OffhandAutoRefresh,
                ThresholdSeconds = prefs != null ? prefs.OffhandThresholdSeconds : 2
            };
            preview.Entries.Add(new BossDebuffEntry
            {
                BuffId = BossDebuffCatalog.BuffIchor,
                ShortName = "灵液",
                EffectTag = "-15防",
                Category = BossDebuffCategory.DefenseShred,
                RemainingTicks = 450,
                MaxObservedTicks = 600,
                IsPrimaryTarget = true
            });
            preview.Entries.Add(new BossDebuffEntry
            {
                BuffId = BossDebuffCatalog.BuffBetsysCurse,
                ShortName = "贝特西",
                EffectTag = "-40防",
                Category = BossDebuffCategory.DefenseShred,
                RemainingTicks = 96,
                MaxObservedTicks = 600,
                IsLowWarning = true
            });
            return preview;
        }

        private static string TrimName(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return "未配置";
            return text.Length > maxLen ? text.Substring(0, maxLen) + ".." : text;
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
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
