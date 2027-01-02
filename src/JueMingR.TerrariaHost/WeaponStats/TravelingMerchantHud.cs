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
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Compact Traveling Merchant Presence Timer & Live Shop Preview Capsule:
    //   - Invisible with zero scan cost whenever no Traveling Merchant is currently in the world.
    //   - Shows remaining stay countdown until 18:00 (Main.dayTime && Main.time < 54000) + total/notable items.
    //   - Hover or click to pin the live shelf card listing every item, price, and [清单]/[热门] tags;
    //     clicking any listed item opens it directly in the QER Crafting Explorer!
    //   - Supports middle-click / Alt+left-click drag and Alt+right-click position reset.
    internal sealed class TravelingMerchantHud
    {
        private const float PillW = 248f;
        private const float PillH = 34f;
        private const float PopupW = 284f;
        private const float RowH = 22f;
        private const float ScreenMargin = 8f;

        private struct ShopEntry
        {
            internal int ItemId;
            internal string Name;
            internal int PriceCopper;
            internal string PriceText;
            internal int OwnedCount;
            internal bool NeededByCraft;
            internal bool IsNotable;
        }

        private struct RowHit
        {
            internal F5Rect Rect;
            internal int ItemId;
        }

        // Popular/utility items sold by the Traveling Merchant
        private static readonly HashSet<int> NotableIds = new HashSet<int>
        {
            2219, // Celestial Magnet
            3099, // Stopwatch
            3118, // Lifeform Analyzer
            3119, // DPS Meter
            2214, // Brick Layer
            2215, // Extendo Grip
            2216, // Portable Cement Mixer
            2217, // Paint Sprayer
            2294, // Sitting Duck's Fishing Pole
            4347, // Gray Zapinator
            4348, // Orange Zapinator
            2223, // Pulse Bow
            2270, // Gatligator
            3628, // Companion Cube
            2273, // Katana
            2269, // Revolver
            3262, // Counterweight variants
            3287, 3288, 3289, 3290,
            2296, // Gi
            3624, // Halo
            4869  // Bamboo / Dynasty / Team blocks
        };

        private readonly HostWeaponStats host;
        private readonly List<ShopEntry> entries = new List<ShopEntry>(16);
        private readonly List<RowHit> rowHits = new List<RowHit>(16);
        private readonly Dictionary<int, int> ownedCounts = new Dictionary<int, int>(128);
        private readonly Item scratchItem = new Item();

        private bool merchantPresent;
        private double remainingSeconds;
        private int notableCount;
        private int craftNeedCount;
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

        internal TravelingMerchantHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            merchantPresent = false;
            remainingSeconds = 0;
            entries.Clear();
            rowHits.Clear();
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
            if (host == null || !host.TravelingMerchantHudEnabled || player == null || !player.active)
            {
                if (merchantPresent) Clear();
                return;
            }

            uint now = Main.GameUpdateCount;
            if (now - lastSampleTick < 15u && merchantPresent) return;
            lastSampleTick = now;

            bool found = false;
            if (Main.npc != null)
            {
                int limit = Math.Min(Main.npc.Length, 200);
                for (int i = 0; i < limit; i++)
                {
                    NPC n = Main.npc[i];
                    if (n != null && n.active && n.type == NPCID.TravellingMerchant)
                    {
                        found = true;
                        break;
                    }
                }
            }

            merchantPresent = found;
            if (!found)
            {
                entries.Clear();
                pinnedOpen = false;
                pillBounds = default(F5Rect);
                popupBounds = default(F5Rect);
                return;
            }

            remainingSeconds = Main.dayTime && Main.time < 54000.0
                ? Math.Max(0.0, (54000.0 - Main.time) / 60.0)
                : 0.0;

            entries.Clear();
            notableCount = 0;
            craftNeedCount = 0;
            CraftTreeSharedData.ScanOwnedItems(player, ownedCounts);

            int[] shop = Main.travelShop;
            if (shop != null)
            {
                for (int i = 0; i < shop.Length; i++)
                {
                    int itemId = shop[i];
                    if (itemId <= 0 || itemId >= ItemID.Count) continue;

                    int buyCopper = 0;
                    string itemName = CraftTreeSharedData.GetItemName(itemId);
                    try
                    {
                        scratchItem.SetDefaults(itemId);
                        buyCopper = Math.Max(0, scratchItem.GetStoreValue());
                        if (string.IsNullOrEmpty(itemName)) itemName = scratchItem.Name;
                    }
                    catch
                    {
                    }

                    int owned = CraftTreeSharedData.CountOwned(ownedCounts, itemId);
                    bool needCraft = host.CraftTreeHud != null && host.CraftTreeHud.IsItemNeededByPinnedCraft(itemId);
                    bool notable = NotableIds.Contains(itemId);
                    if (needCraft) craftNeedCount++;
                    if (notable) notableCount++;

                    entries.Add(new ShopEntry
                    {
                        ItemId = itemId,
                        Name = itemName ?? ("物品#" + itemId.ToString(CultureInfo.InvariantCulture)),
                        PriceCopper = buyCopper,
                        PriceText = FormatCoins(buyCopper),
                        OwnedCount = owned,
                        NeededByCraft = needCraft,
                        IsNotable = notable
                    });
                }
            }
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || host == null || !merchantPresent || pillBounds.Width <= 0f)
            {
                if (dragging && host != null)
                {
                    host.SaveTravelingMerchantPosition(new WindowPosition((int)Math.Round(pillBounds.X), (int)Math.Round(pillBounds.Y)));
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
            if (host.TravelingMerchantLocked)
            {
                if (dragging)
                {
                    host.SaveTravelingMerchantPosition(new WindowPosition((int)Math.Round(pillBounds.X), (int)Math.Round(pillBounds.Y)));
                }
                dragging = false;
                leftTail = false;
                prevLeftDown = false;
                if (insidePill && rightPressed && !altDown)
                {
                    host.SetTravelingMerchantLocked(false);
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
                    if (host != null)
                    {
                        host.SaveTravelingMerchantPosition(new WindowPosition((int)Math.Round(pillBounds.X), (int)Math.Round(pillBounds.Y)));
                    }
                }
                else if (host != null)
                {
                    float nx = Math.Max(ScreenMargin, Math.Min(uiW - pillBounds.Width - ScreenMargin, mx - dragOffset.X));
                    float ny = Math.Max(ScreenMargin, Math.Min(uiH - pillBounds.Height - ScreenMargin, my - dragOffset.Y));
                    host.SetDraftTravelingMerchantPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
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
                            host?.SetTravelingMerchantLocked(true);
                        }
                        else
                        {
                            for (int i = 0; i < rowHits.Count; i++)
                            {
                                if (rowHits[i].Rect.Contains(mx, my))
                                {
                                    host?.CraftTreeHud.OpenExplorer(rowHits[i].ItemId);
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
                else if (insidePopup && rightPressed && !altDown && host != null)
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
                else if (insidePill && rightPressed && !altDown && host != null)
                {
                    rightConsumed = true;
                    host.SetTravelingMerchantLocked(true);
                }
                else if (insidePill && rightPressed && altDown && host != null)
                {
                    rightConsumed = true;
                    host.ResetTravelingMerchantPosition();
                }
            }

            if (!leftDown) leftTail = false;
            ConsumeLeft = leftTail || (dragging && leftDown) || (insideAny && leftDown);
            ConsumeRight = rightConsumed || (insidePopup && rightDown && !altDown) || (insidePill && rightDown);
            OwnsPointer = insideAny || leftTail || dragging;
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.TravelingMerchantHudEnabled || !merchantPresent ||
                Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                pillBounds = default(F5Rect);
                popupBounds = default(F5Rect);
                lockBtnRect = default(F5Rect);
                rowHits.Clear();
                return;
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

            WindowPosition saved = host.CurrentTravelingMerchantPosition;
            float x = saved != null ? saved.X : Math.Min(uiW - PillW - 18f, 456f);
            float y = saved != null ? saved.Y : 16f;
            x = Math.Max(ScreenMargin, Math.Min(uiW - PillW - ScreenMargin, x));
            y = Math.Max(ScreenMargin, Math.Min(uiH - PillH - ScreenMargin, y));
            pillBounds = new F5Rect(x, y, PillW, PillH);

            bool locked = host.TravelingMerchantLocked;
            bool hoveredPill = !locked && pillBounds.Contains(lastMouseUiX, lastMouseUiY);
            bool hoveredPopup = !locked && popupBounds.Width > 0f && popupBounds.Contains(lastMouseUiX, lastMouseUiY);
            bool showPopup = locked ? pinnedOpen : (!dragging && (pinnedOpen || hoveredPill || hoveredPopup));

            int totalSec = (int)Math.Ceiling(remainingSeconds);
            int min = totalSec / 60;
            int sec = totalSec % 60;
            string timerTxt = min.ToString("00", CultureInfo.InvariantCulture) + ":" + sec.ToString("00", CultureInfo.InvariantCulture);
            bool urgent = totalSec <= 60;
            float pulse = 0.65f + 0.35f * (float)Math.Sin(Main.GameUpdateCount * 0.16);

            Color borderCol = locked
                ? (urgent ? UiTheme.BtnOffBorder * pulse : UiTheme.WinBorder)
                : (dragging ? UiTheme.Gold : (urgent ? UiTheme.BtnOffBorder * pulse : ((hoveredPill || pinnedOpen) ? UiTheme.TopAccent : UiTheme.WinBorder)));
            UiTheme.DrawGlassPanel(batch, pixel, pillBounds, UiTheme.WinBg, borderCol, topAccent: true, chamfered: true);

            // Merchant hat icon / Peddler's Hat (2275) or Gold Coin badge
            CraftTreeSharedData.DrawItemSprite(batch, ItemID.PeddlersHat, x + 7f, y + 6f, 22f);

            string topLine = "旅商在场 · 剩 " + timerTxt;
            Color timerCol = urgent ? UiTheme.BtnOffText : UiTheme.Gold;
            Utils.DrawBorderStringFourWay(batch, font, topLine, x + 33f, y + 3f, timerCol, Color.Black, Vector2.Zero, 0.56f);

            string subLine;
            Color subCol;
            if (locked)
            {
                subLine = "共" + entries.Count + "件 · 已锁定 · 右键解锁";
                subCol = UiTheme.Gold * 0.78f;
            }
            else if (craftNeedCount > 0)
            {
                subLine = "共" + entries.Count + "件 · 含" + craftNeedCount + "件清单所需!";
                subCol = UiTheme.BtnOnText;
            }
            else if (notableCount > 0)
            {
                subLine = "共" + entries.Count + "件 · 含" + notableCount + "件热门商品";
                subCol = UiTheme.TopAccent;
            }
            else
            {
                subLine = entries.Count > 0 ? ("共" + entries.Count + "件 · 悬停查看货架") : "正在读取旅商货架...";
                subCol = UiTheme.TextMuted;
            }
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, subLine, 0.48f, PillW - 50f), x + 33f, y + 18f, subCol, Color.Black, Vector2.Zero, 0.48f);

            string pinMark = locked ? "锁" : (pinnedOpen ? "▼" : "▸");
            Color pinCol = locked ? UiTheme.Gold * 0.85f : (pinnedOpen ? UiTheme.TopAccent : UiTheme.TextMuted);
            Utils.DrawBorderStringFourWay(batch, font, pinMark, pillBounds.Right - (locked ? 17f : 14f), y + 10f, pinCol, Color.Black, Vector2.Zero, locked ? 0.48f : 0.52f);

            rowHits.Clear();
            lockBtnRect = default(F5Rect);
            if (showPopup && entries.Count > 0)
            {
                float popH = 26f + entries.Count * RowH + 22f;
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

                string headerTxt = locked ? "今日旅商货架（已锁定）" : "今日旅商货架（左键百科·右键查箱）";
                float maxHeaderW = locked ? (PopupW - 18f) : (PopupW - 56f);
                Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, headerTxt, 0.52f, maxHeaderW), popX + 9f, cy, locked ? UiTheme.Gold : UiTheme.TitleText, Color.Black, Vector2.Zero, 0.52f);
                cy += 20f;

                for (int i = 0; i < entries.Count; i++)
                {
                    ShopEntry e = entries[i];
                    var rRect = new F5Rect(popX + 6f, cy, PopupW - 12f, RowH - 2f);
                    if (!locked)
                    {
                        rowHits.Add(new RowHit { Rect = rRect, ItemId = e.ItemId });
                    }

                    bool rHot = !locked && rRect.Contains(lastMouseUiX, lastMouseUiY);
                    Color rowBg = rHot ? UiTheme.BtnHoverBg : (e.NeededByCraft ? UiTheme.Premul(22, 54, 42, 185) : UiTheme.RowBg);
                    Color rowBd = rHot ? UiTheme.BtnHoverBorder : (e.NeededByCraft ? UiTheme.BtnOnBorder : UiTheme.RowBorder);
                    UiTheme.DrawGlassPanel(batch, pixel, rRect, rowBg, rowBd, false, false);

                    CraftTreeSharedData.DrawItemSprite(batch, e.ItemId, rRect.X + 4f, rRect.Y + 1f, 17f);

                    string priceTxt = e.PriceText;
                    float pScale = 0.48f;
                    Vector2 pSz = font.MeasureString(priceTxt) * pScale;
                    float rightEdge = rRect.Right - pSz.X - 6f;
                    Utils.DrawBorderStringFourWay(batch, font, priceTxt, rightEdge, rRect.Y + 3f, UiTheme.Gold, Color.Black, Vector2.Zero, pScale);

                    if (e.OwnedCount > 0)
                    {
                        string ownTxt = "已有×" + e.OwnedCount.ToString(CultureInfo.InvariantCulture);
                        float oScale = 0.44f;
                        Vector2 oSz = font.MeasureString(ownTxt) * oScale;
                        rightEdge -= oSz.X + 6f;
                        Utils.DrawBorderStringFourWay(batch, font, ownTxt, rightEdge, rRect.Y + 4f, UiTheme.BtnOnText, Color.Black, Vector2.Zero, oScale);
                    }

                    string tag = e.NeededByCraft ? "[清单] " : (e.IsNotable ? "[热门] " : string.Empty);
                    Color tagCol = e.NeededByCraft ? UiTheme.BtnOnText : UiTheme.TopAccent;
                    float tx = rRect.X + 25f;
                    if (tag.Length > 0)
                    {
                        Utils.DrawBorderStringFourWay(batch, font, tag, tx, rRect.Y + 3f, tagCol, Color.Black, Vector2.Zero, 0.48f);
                        tx += font.MeasureString(tag).X * 0.48f;
                    }

                    float maxNameW = Math.Max(24f, rightEdge - tx - 6f);
                    string nameTxt = TrimToWidth(font, e.Name, 0.52f, maxNameW);
                    Color nameCol = rHot
                        ? UiTheme.TitleText
                        : ((e.OwnedCount > 0 && !e.NeededByCraft) ? UiTheme.TextMuted : UiTheme.TextNormal);
                    Utils.DrawBorderStringFourWay(batch, font, nameTxt, tx, rRect.Y + 2f, nameCol, Color.Black, Vector2.Zero, 0.52f);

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

        private static string FormatCoins(int copperTotal)
        {
            if (copperTotal <= 0) return "免费";
            int p = copperTotal / 1000000;
            int g = (copperTotal / 10000) % 100;
            int s = (copperTotal / 100) % 100;
            int c = copperTotal % 100;
            string res = string.Empty;
            if (p > 0) res += p.ToString(CultureInfo.InvariantCulture) + "铂";
            if (g > 0) res += g.ToString(CultureInfo.InvariantCulture) + "金";
            if (s > 0 && p == 0) res += s.ToString(CultureInfo.InvariantCulture) + "银";
            if (c > 0 && p == 0 && g == 0) res += c.ToString(CultureInfo.InvariantCulture) + "铜";
            return res.Length > 0 ? res : "1铜";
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
