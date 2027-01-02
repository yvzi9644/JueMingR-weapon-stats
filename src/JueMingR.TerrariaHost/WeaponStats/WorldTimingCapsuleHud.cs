using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Events;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Zero-clutter Herb Bloom & World Timing Capsule (modeled after TravelingMerchantHud):
    //   - Off by default (zero overhead when disabled).
    //   - Collapsed pill displays blooming herb count, moon phase, fishing power multiplier, and active events.
    //   - Hover or click to expand the 7-herb status board; left-click opens Craft Tree Encyclopedia,
    //     right-click triggers Chest Search Navigation.
    //   - Supports middle-click / Alt+left-click drag and Alt+right-click position reset.
    internal sealed class WorldTimingCapsuleHud
    {
        private const float PillW = 248f;
        private const float PillH = 34f;
        private const float PopupW = 296f;
        private const float RowH = 21f;
        private const float ScreenMargin = 8f;

        private static readonly string[] MoonNames =
        {
            "满月", "亏凸月", "下弦月", "残月", "新月", "蛾眉月", "上弦月", "盈凸月"
        };

        private static readonly string[] MoonShortNames =
        {
            "满月", "亏凸", "下弦", "残月", "新月", "蛾眉", "上弦", "盈凸"
        };

        private struct HerbRow
        {
            internal int ItemId;
            internal string Name;
            internal string ConditionText;
            internal string StatusTag;
            internal Color StatusColor;
            internal bool IsBlooming;
        }

        private struct RowHit
        {
            internal F5Rect Rect;
            internal int ItemId;
        }

        private readonly HostWeaponStats host;
        private readonly List<HerbRow> herbRows = new List<HerbRow>(7);
        private readonly List<RowHit> rowHits = new List<RowHit>(7);

        private int conditionalBloomCount;
        private string moonName = "满月";
        private string moonShort = "满月";
        private int fishMultPercent = 100;
        private string eventSummary = string.Empty;
        private string envDetailLine = string.Empty;
        private uint lastSampleTick;

        private bool pinnedOpen;
        private bool dragging;
        private Vector2 dragOffset;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevMiddleDown;
        private bool leftTail;
        private float lastMouseUiX;
        private float lastMouseUiY;

        private F5Rect pillBounds;
        private F5Rect popupBounds;
        private F5Rect lockBtnRect;

        internal bool Visible { get { return pillBounds.Width > 0f; } }
        internal bool IsDragging { get { return dragging; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }

        internal WorldTimingCapsuleHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            herbRows.Clear();
            rowHits.Clear();
            conditionalBloomCount = 0;
            eventSummary = string.Empty;
            envDetailLine = string.Empty;
            pinnedOpen = false;
            dragging = false;
            prevLeftDown = false;
            prevRightDown = false;
            leftTail = false;
            pillBounds = default(F5Rect);
            popupBounds = default(F5Rect);
            lockBtnRect = default(F5Rect);
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
        }

        internal void SampleTick(Player player)
        {
            if (host == null || !host.WorldTimingCapsuleEnabled || player == null || !player.active)
            {
                if (herbRows.Count > 0 || pillBounds.Width > 0f) Clear();
                return;
            }

            uint now = Main.GameUpdateCount;
            if (herbRows.Count > 0 && now - lastSampleTick < 15u) return;
            lastSampleTick = now;

            int phase = Main.moonPhase;
            if (phase < 0 || phase >= MoonNames.Length) phase = 0;
            moonName = MoonNames[phase];
            moonShort = MoonShortNames[phase];

            bool day = Main.dayTime;
            double time = Main.time;
            bool raining = Main.IsItRaining;
            bool bloodMoon = Main.bloodMoon;
            bool eclipse = Main.eclipse;
            bool slimeRain = Main.slimeRain;
            bool windy = Main.IsItAHappyWindyDay;
            bool lantern = LanternNight.LanternsUp;

            // Compute Terraria 1.4.x fishing environmental multiplier
            float fishMult = 1.0f;
            if (day)
            {
                // Dawn: 4:30-6:00 (0..5400), Midday: 9:00-15:00 (16200..37800)
                if (time < 5400.0) fishMult *= 1.3f;
                else if (time >= 16200.0 && time <= 37800.0) fishMult *= 0.8f;
            }
            else
            {
                // Dusk: 19:30-21:00 (0..5400), Midnight: 21:18-02:42 (6480..25920)
                if (time < 5400.0) fishMult *= 1.3f;
                else if (time >= 6480.0 && time <= 25920.0) fishMult *= 0.8f;
            }
            if (raining) fishMult *= 1.2f;
            else if (Main.cloudBGActive > 0f || Main.numClouds > 40) fishMult *= 1.1f;

            switch (phase)
            {
                case 0: fishMult *= 1.10f; break;
                case 1:
                case 7: fishMult *= 1.05f; break;
                case 3:
                case 5: fishMult *= 0.95f; break;
                case 4: fishMult *= 0.90f; break;
            }
            fishMultPercent = (int)Math.Round(fishMult * 100f);

            var events = new List<string>(6);
            if (eclipse) events.Add("日食");
            if (bloodMoon) events.Add("血月");
            if (slimeRain) events.Add("史莱姆雨");
            if (raining) events.Add("下雨");
            if (windy) events.Add("大风天");
            if (lantern) events.Add("灯笼夜");
            eventSummary = events.Count > 0 ? string.Join(" · ", events.ToArray()) : string.Empty;

            string clockText = FormatInGameClock(day, time);
            envDetailLine = clockText + " · " + moonName + " · 渔力" + fishMultPercent.ToString(CultureInfo.InvariantCulture) + "%";
            if (eventSummary.Length > 0)
            {
                envDetailLine += " · " + eventSummary;
            }

            // Evaluate the 7 vanilla herbs
            bool bloomDay = day;
            bool bloomMoon = !day;
            bool bloomFire = day && time >= 41400.0 && !raining;
            bool bloomDeath = !day && (bloodMoon || phase == 0);
            bool bloomWater = raining;

            conditionalBloomCount = 0;
            if (bloomDay) conditionalBloomCount++;
            if (bloomMoon) conditionalBloomCount++;
            if (bloomFire) conditionalBloomCount++;
            if (bloomDeath) conditionalBloomCount++;
            if (bloomWater) conditionalBloomCount++;

            herbRows.Clear();
            AddHerb(ItemID.Daybloom, "太阳花", "白天", bloomDay ? 1 : 0);
            AddHerb(ItemID.Moonglow, "月光草", "夜晚", bloomMoon ? 1 : 0);
            AddHerb(ItemID.Fireblossom, "火焰花", "15:45~19:30 非雨", bloomFire ? 1 : 0);
            AddHerb(ItemID.Deathweed, "死亡草", "血月 / 满月夜", bloomDeath ? 1 : 0);
            AddHerb(ItemID.Waterleaf, "水叶草", "下雨天", bloomWater ? 1 : 0);
            AddHerb(ItemID.Blinkroot, "闪耀根", "随机闪烁", 2);
            AddHerb(ItemID.Shiverthorn, "寒颤棘", "成熟即常开", 3);
        }

        private void AddHerb(int itemId, string name, string cond, int state)
        {
            string tag;
            Color col;
            bool blooming = false;
            switch (state)
            {
                case 1:
                    tag = "开花中";
                    col = UiTheme.BtnOnText;
                    blooming = true;
                    break;
                case 2:
                    tag = "随机";
                    col = UiTheme.Gold;
                    break;
                case 3:
                    tag = "常开";
                    col = UiTheme.TopAccent;
                    blooming = true;
                    break;
                default:
                    tag = "休眠";
                    col = UiTheme.TextMuted;
                    break;
            }
            herbRows.Add(new HerbRow
            {
                ItemId = itemId,
                Name = name,
                ConditionText = cond,
                StatusTag = tag,
                StatusColor = col,
                IsBlooming = blooming
            });
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || host == null || !host.WorldTimingCapsuleEnabled || pillBounds.Width <= 0f)
            {
                if (dragging && host != null)
                {
                    host.SaveWorldTimingPosition(new WindowPosition((int)Math.Round(pillBounds.X), (int)Math.Round(pillBounds.Y)));
                }
                dragging = false;
                leftTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                prevMiddleDown = PlayerInput.MouseInfo.MiddleButton == ButtonState.Pressed;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;

            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool rightPressed = rightDown && !prevRightDown;
            prevRightDown = rightDown;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool middleJustPressed = middleDown && !prevMiddleDown;
            prevMiddleDown = middleDown;

            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);

            bool insidePill = pillBounds.Contains(mx, my);
            if (host.WorldTimingCapsuleLocked)
            {
                if (dragging)
                {
                    host.SaveWorldTimingPosition(new WindowPosition((int)Math.Round(pillBounds.X), (int)Math.Round(pillBounds.Y)));
                }
                dragging = false;
                leftTail = false;
                prevLeftDown = false;
                if (insidePill && rightPressed && !altDown)
                {
                    host.SetWorldTimingCapsuleLocked(false);
                    ConsumeLeft = false;
                    ConsumeRight = true;
                    OwnsPointer = true;
                    return;
                }
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                return;
            }

            lastMouseUiX = mx;
            lastMouseUiY = my;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            prevLeftDown = leftDown;

            bool dragHold = middleDown || (altDown && leftDown);
            bool dragStart = middleJustPressed || (altDown && leftPressed);

            bool insidePopup = popupBounds.Width > 0f && popupBounds.Contains(mx, my);
            bool insideAny = insidePill || insidePopup;
            bool rightConsumed = false;

            if (dragging)
            {
                if (!dragHold)
                {
                    dragging = false;
                    host.SaveWorldTimingPosition(new WindowPosition((int)Math.Round(pillBounds.X), (int)Math.Round(pillBounds.Y)));
                }
                else
                {
                    float nx = Math.Max(ScreenMargin, Math.Min(uiW - pillBounds.Width - ScreenMargin, mx - dragOffset.X));
                    float ny = Math.Max(ScreenMargin, Math.Min(uiH - pillBounds.Height - ScreenMargin, my - dragOffset.Y));
                    host.SetDraftWorldTimingPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }
            else if (insideAny)
            {
                if (insidePill && dragStart)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - pillBounds.X, my - pillBounds.Y);
                }
                else if (leftPressed)
                {
                    leftTail = true;
                    if (insidePopup)
                    {
                        if (lockBtnRect.Width > 0f && lockBtnRect.Contains(mx, my))
                        {
                            host.SetWorldTimingCapsuleLocked(true);
                        }
                        else
                        {
                            for (int i = 0; i < rowHits.Count; i++)
                            {
                                if (rowHits[i].Rect.Contains(mx, my))
                                {
                                    host.CraftTreeHud.OpenExplorer(rowHits[i].ItemId);
                                    break;
                                }
                            }
                        }
                    }
                    else if (insidePill)
                    {
                        pinnedOpen = !pinnedOpen;
                    }
                }
                else if (insidePopup && rightPressed && !altDown)
                {
                    for (int i = 0; i < rowHits.Count; i++)
                    {
                        if (rowHits[i].Rect.Contains(mx, my))
                        {
                            rightConsumed = true;
                            host.ChestSearchHud.SearchItem(rowHits[i].ItemId);
                            break;
                        }
                    }
                }
                else if (insidePill && rightPressed && !altDown)
                {
                    rightConsumed = true;
                    host.SetWorldTimingCapsuleLocked(true);
                }
                else if (insidePill && rightPressed && altDown)
                {
                    rightConsumed = true;
                    host.ResetWorldTimingPosition();
                }
            }

            if (!leftDown) leftTail = false;
            ConsumeLeft = leftTail || (dragging && leftDown) || (insideAny && leftDown);
            ConsumeRight = rightConsumed || (insidePopup && rightDown && !altDown) || (insidePill && rightDown);
            OwnsPointer = insideAny || leftTail || dragging;
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.WorldTimingCapsuleEnabled ||
                Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                pillBounds = default(F5Rect);
                popupBounds = default(F5Rect);
                lockBtnRect = default(F5Rect);
                rowHits.Clear();
                return;
            }

            if (herbRows.Count == 0 && Main.LocalPlayer != null)
            {
                SampleTick(Main.LocalPlayer);
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Matrix matrix = Main.UIScaleMatrix;
            if (pixel == null || font == null || matrix.M11 <= 0f || matrix.M22 <= 0f)
            {
                pillBounds = default(F5Rect);
                popupBounds = default(F5Rect);
                return;
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            WindowPosition saved = host.CurrentWorldTimingPosition;
            float x = saved != null ? saved.X : Math.Min(uiW - PillW - 18f, 456f);
            float y = saved != null ? saved.Y : 54f;
            x = Math.Max(ScreenMargin, Math.Min(uiW - PillW - ScreenMargin, x));
            y = Math.Max(ScreenMargin, Math.Min(uiH - PillH - ScreenMargin, y));
            pillBounds = new F5Rect(x, y, PillW, PillH);

            bool locked = host.WorldTimingCapsuleLocked;
            bool hoveredPill = !locked && pillBounds.Contains(lastMouseUiX, lastMouseUiY);
            bool hoveredPopup = !locked && popupBounds.Width > 0f && popupBounds.Contains(lastMouseUiX, lastMouseUiY);
            bool showPopup = locked ? pinnedOpen : (!dragging && (pinnedOpen || hoveredPill || hoveredPopup));

            Color borderCol = locked
                ? UiTheme.WinBorder
                : (dragging ? UiTheme.Gold : ((hoveredPill || pinnedOpen) ? UiTheme.TopAccent : UiTheme.WinBorder));
            UiTheme.DrawGlassPanel(batch, pixel, pillBounds, UiTheme.WinBg, borderCol, topAccent: true, chamfered: true);

            CraftTreeSharedData.DrawItemSprite(batch, ItemID.Daybloom, x + 7f, y + 6f, 22f);

            string topLine = "开花草药 " + conditionalBloomCount.ToString(CultureInfo.InvariantCulture) + "/5 · " + moonShort + " · 渔力" + fishMultPercent.ToString(CultureInfo.InvariantCulture) + "%";
            Color fishCol = fishMultPercent >= 120 ? UiTheme.BtnOnText : (fishMultPercent >= 100 ? UiTheme.Gold : UiTheme.TextNormal);
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, topLine, 0.52f, PillW - 50f), x + 33f, y + 4f, fishCol, Color.Black, Vector2.Zero, 0.52f);

            string subLine = eventSummary.Length > 0
                ? ("事件: " + eventSummary)
                : (locked ? "已锁定（光标穿透）· 右键解锁" : "悬停/点击展开草药与时机详情");
            Color subCol = eventSummary.Length > 0 ? UiTheme.TopAccent : (locked ? UiTheme.Gold * 0.78f : UiTheme.TextMuted);
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, subLine, 0.47f, PillW - 50f), x + 33f, y + 19f, subCol, Color.Black, Vector2.Zero, 0.47f);

            string pinMark = locked ? "锁" : (pinnedOpen ? "▼" : "▸");
            Color pinCol = locked ? UiTheme.Gold * 0.85f : (pinnedOpen ? UiTheme.TopAccent : UiTheme.TextMuted);
            Utils.DrawBorderStringFourWay(batch, font, pinMark, pillBounds.Right - (locked ? 17f : 14f), y + 10f, pinCol, Color.Black, Vector2.Zero, locked ? 0.48f : 0.52f);

            rowHits.Clear();
            lockBtnRect = default(F5Rect);
            if (showPopup && herbRows.Count > 0)
            {
                float popH = 44f + herbRows.Count * RowH + 20f;
                float popX = Math.Max(ScreenMargin, Math.Min(uiW - PopupW - ScreenMargin, x));
                float popY = y + PillH + 4f;
                if (popY + popH > uiH - ScreenMargin)
                {
                    popY = Math.Max(ScreenMargin, y - popH - 4f);
                }

                popupBounds = new F5Rect(popX, popY, PopupW, popH);
                UiTheme.DrawGlassPanel(batch, pixel, popupBounds, UiTheme.WinBg, UiTheme.WinBorder, topAccent: true, chamfered: true);

                float cy = popY + 6f;
                if (!locked)
                {
                    float lW = 34f;
                    float lH = 15f;
                    lockBtnRect = new F5Rect(popX + PopupW - 6f - lW, cy - 1f, lW, lH);
                    bool lHot = lockBtnRect.Contains(lastMouseUiX, lastMouseUiY);
                    UiTheme.DrawGlassPanel(
                        batch,
                        pixel,
                        lockBtnRect,
                        lHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg,
                        lHot ? UiTheme.Gold : UiTheme.BtnIdleBorder,
                        false,
                        true);
                    Vector2 lSz = font.MeasureString("锁定") * 0.45f;
                    Utils.DrawBorderStringFourWay(
                        batch,
                        font,
                        "锁定",
                        lockBtnRect.X + (lockBtnRect.Width - lSz.X) * 0.5f,
                        lockBtnRect.Y + (lockBtnRect.Height - lSz.Y) * 0.5f + 0.5f,
                        lHot ? UiTheme.Gold : UiTheme.TextNormal,
                        Color.Black,
                        Vector2.Zero,
                        0.45f);
                }

                string headerTxt = locked ? "草药开花与世界时机（已锁定）" : "草药开花与世界时机（左键百科·右键查箱）";
                float maxHeaderW = locked ? (PopupW - 18f) : (PopupW - 56f);
                Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, headerTxt, 0.50f, maxHeaderW), popX + 9f, cy, locked ? UiTheme.Gold : UiTheme.TitleText, Color.Black, Vector2.Zero, 0.50f);
                cy += 17f;

                var envRect = new F5Rect(popX + 6f, cy, PopupW - 12f, 17f);
                UiTheme.DrawGlassPanel(batch, pixel, envRect, UiTheme.RowBg, UiTheme.RowBorder, false, false);
                Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, envDetailLine, 0.47f, envRect.Width - 10f), envRect.X + 5f, envRect.Y + 2f, UiTheme.TopAccent, Color.Black, Vector2.Zero, 0.47f);
                cy += 21f;

                for (int i = 0; i < herbRows.Count; i++)
                {
                    HerbRow h = herbRows[i];
                    var rRect = new F5Rect(popX + 6f, cy, PopupW - 12f, RowH - 2f);
                    if (!locked)
                    {
                        rowHits.Add(new RowHit { Rect = rRect, ItemId = h.ItemId });
                    }

                    bool rHot = !locked && rRect.Contains(lastMouseUiX, lastMouseUiY);
                    Color rowBg = rHot ? UiTheme.BtnHoverBg : (h.IsBlooming ? UiTheme.Premul(22, 54, 42, 165) : UiTheme.RowBg);
                    Color rowBd = rHot ? UiTheme.BtnHoverBorder : (h.IsBlooming ? UiTheme.BtnOnBorder * 0.75f : UiTheme.RowBorder);
                    UiTheme.DrawGlassPanel(batch, pixel, rRect, rowBg, rowBd, false, false);

                    CraftTreeSharedData.DrawItemSprite(batch, h.ItemId, rRect.X + 4f, rRect.Y + 1f, 16f);

                    string statusTxt = "[" + h.StatusTag + "]";
                    Vector2 sSz = font.MeasureString(statusTxt) * 0.47f;
                    float statusX = rRect.Right - sSz.X - 6f;
                    Utils.DrawBorderStringFourWay(batch, font, statusTxt, statusX, rRect.Y + 2f, h.StatusColor, Color.Black, Vector2.Zero, 0.47f);

                    Utils.DrawBorderStringFourWay(batch, font, h.Name, rRect.X + 24f, rRect.Y + 2f, rHot ? UiTheme.TitleText : (h.IsBlooming ? Color.White : UiTheme.TextMuted), Color.Black, Vector2.Zero, 0.50f);

                    float condX = rRect.X + 76f;
                    float maxCondW = Math.Max(20f, statusX - condX - 6f);
                    Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, h.ConditionText, 0.46f, maxCondW), condX, rRect.Y + 3f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.46f);

                    cy += RowH;
                }

                string footerTxt = locked ? "已锁定 · 右键胶囊或 F5 解锁" : "右键胶囊锁定 · 中键/Alt+左键拖动 · Alt+右键复位";
                Utils.DrawBorderStringFourWay(batch, font, footerTxt, popX + 9f, cy + 2f, locked ? UiTheme.Gold * 0.78f : UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.45f);
            }
            else
            {
                popupBounds = default(F5Rect);
            }
        }

        private static string FormatInGameClock(bool day, double time)
        {
            double totalMinutes = day ? (270.0 + time / 60.0) : (1170.0 + time / 60.0);
            int mins = ((int)Math.Floor(totalMinutes)) % 1440;
            if (mins < 0) mins += 1440;
            int hh = mins / 60;
            int mm = mins % 60;
            return hh.ToString("00", CultureInfo.InvariantCulture) + ":" + mm.ToString("00", CultureInfo.InvariantCulture);
        }

        private static string TrimToWidth(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 16f) return text ?? string.Empty;
            if (font.MeasureString(text).X * scale <= maxWidth) return text;
            int lo = 1;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (font.MeasureString(text.Substring(0, mid) + "..").X * scale <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return text.Substring(0, Math.Max(1, lo)) + "..";
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
