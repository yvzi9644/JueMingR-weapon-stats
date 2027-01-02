using System;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.UI;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Magic-Storage-inspired In-Chest Item Finder & World Chest Highlight Navigation:
    //   - Highlights every chest containing the target item with a pulsing luminous frame + count tag.
    //   - Draws a directional compass arrow circling the player pointing toward the nearest (or cycled) chest.
    //   - Displays a compact top-center Obsidian Glass banner with total counts across chests & portable banks,
    //     [下一口] chest cycler, and [×] clear button; auto-clears cleanly when opening the target chest.
    internal sealed class ChestSearchHud
    {
        private const float TileSize = 16f;
        private const float BannerW = 368f;
        private const float BannerH = 44f;
        private const float ScreenMargin = 8f;

        private readonly HostWeaponStats host;
        private readonly ChestSearchService service;

        private int activeItemId;
        private int lastMissingItemId;
        private int openHighlightItemId;
        private int openHighlightChestId = -1;
        private int selectedMatchIndex;
        private uint lastRefreshTick;
        private ChestSearchResult cachedResult;
        private string transientNotice;
        private uint transientUntilTick;

        private F5Rect bannerBounds;
        private F5Rect nextBtnRect;
        private F5Rect wikiBtnRect;
        private F5Rect clearCacheBtnRect;
        private F5Rect missingMapBtnRect;
        private F5Rect closeBtnRect;
        private F5Rect resizeCornerRect;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevMiddleDown;
        private bool leftTail;
        private bool dragging;
        private bool resizing;
        private Vector2 dragOffset;
        private float lastMouseUiX;
        private float lastMouseUiY;

        internal bool HasActiveSearch { get { return activeItemId > 0; } }
        internal bool Visible { get { return bannerBounds.Width > 0f; } }
        internal bool IsDragging { get { return dragging || resizing; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal ChestSearchHud(HostWeaponStats host)
        {
            this.host = host;
            this.service = new ChestSearchService(host != null ? host.GameDirectory : null);
        }

        internal int QueryStockTotal(Player player, int itemId)
        {
            return service.QueryTotalStock(player, itemId);
        }

        internal void Clear()
        {
            activeItemId = 0;
            lastMissingItemId = 0;
            openHighlightItemId = 0;
            openHighlightChestId = -1;
            selectedMatchIndex = 0;
            cachedResult = null;
            transientNotice = null;
            transientUntilTick = 0;
            bannerBounds = default(F5Rect);
            nextBtnRect = default(F5Rect);
            wikiBtnRect = default(F5Rect);
            clearCacheBtnRect = default(F5Rect);
            missingMapBtnRect = default(F5Rect);
            closeBtnRect = default(F5Rect);
            resizeCornerRect = default(F5Rect);
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            prevLeftDown = false;
            prevRightDown = false;
            prevMiddleDown = false;
            leftTail = false;
            dragging = false;
            resizing = false;
            service.Clear();
        }

        internal void ClearActiveTarget()
        {
            activeItemId = 0;
            openHighlightItemId = 0;
            openHighlightChestId = -1;
            selectedMatchIndex = 0;
            cachedResult = null;
            bannerBounds = default(F5Rect);
            nextBtnRect = default(F5Rect);
            wikiBtnRect = default(F5Rect);
            clearCacheBtnRect = default(F5Rect);
            missingMapBtnRect = default(F5Rect);
            closeBtnRect = default(F5Rect);
            resizeCornerRect = default(F5Rect);
            dragging = false;
            resizing = false;
        }

        internal void ObserveTick(Player player)
        {
            service.ObserveOpenChestTick(player);

            if (openHighlightItemId > 0)
            {
                if (player == null || !Main.playerInventory || player.chest == -1 || player.chest != openHighlightChestId)
                {
                    openHighlightItemId = 0;
                    openHighlightChestId = -1;
                }
            }

            if (activeItemId <= 0 || player == null) return;

            // When the player opens a matching world chest or portable bank, latch in-chest slot highlight
            // and clear the world navigation arrow/banner cleanly!
            int openIdx = player.chest;
            if (openIdx != -1)
            {
                bool matched = false;
                if (openIdx >= 0 && Main.chest != null && openIdx < Main.chest.Length && cachedResult != null)
                {
                    Chest openChest = Main.chest[openIdx];
                    if (openChest != null)
                    {
                        for (int i = 0; i < cachedResult.Matches.Count; i++)
                        {
                            ChestMatchEntry m = cachedResult.Matches[i];
                            if (m.ChestX == openChest.x && m.ChestY == openChest.y)
                            {
                                matched = true;
                                break;
                            }
                        }
                    }
                }
                if (!matched && ContainerContainsItem(GetOpenChestItems(player), activeItemId))
                {
                    matched = true;
                }

                if (matched)
                {
                    int foundId = activeItemId;
                    string itemName = CraftTreeSharedData.GetItemName(foundId);
                    ClearActiveTarget();
                    lastMissingItemId = 0;
                    openHighlightItemId = foundId;
                    openHighlightChestId = openIdx;
                    ShowNotice("✓ 已打开目标箱子：" + itemName + "（箱内已高亮标出）", 150u);
                    return;
                }
            }

            uint now = Main.GameUpdateCount;
            if (cachedResult == null || (now - lastRefreshTick) >= 20u)
            {
                RefreshSearch(player);
            }
        }

        internal void SearchItem(int itemId)
        {
            if (itemId <= 0)
            {
                ShowNotice("未检测到悬停物品（请悬停背包/箱子/商店/百科物品或对准地面方块）", 150u);
                return;
            }
            Player player = Main.LocalPlayer;
            if (player == null || !player.active) return;

            if (host != null && !host.ChestSearchEnabled)
            {
                host.SetChestSearchEnabled(true);
            }

            openHighlightItemId = 0;
            openHighlightChestId = -1;
            activeItemId = itemId;
            selectedMatchIndex = 0;
            RefreshSearch(player);

            // If the currently open chest/bank already holds this item, highlight its slots immediately!
            if (Main.playerInventory && player.chest != -1 && ContainerContainsItem(GetOpenChestItems(player), itemId))
            {
                openHighlightItemId = itemId;
                openHighlightChestId = player.chest;
            }

            string name = CraftTreeSharedData.GetItemName(itemId);
            if (cachedResult != null && cachedResult.Matches.Count == 0 && cachedResult.TotalInBanks == 0 && cachedResult.TotalInBackpack == 0)
            {
                string extra = cachedResult.IsMultiplayerClient
                    ? ("（联机已缓存 " + cachedResult.CachedChestCount.ToString(CultureInfo.InvariantCulture) + " 口箱子）")
                    : string.Empty;
                ClearActiveTarget();
                lastMissingItemId = itemId;
                ShowNotice("箱内未找到 [" + name + "]" + extra, 240u);
            }
            else
            {
                lastMissingItemId = 0;
                transientNotice = null;
                transientUntilTick = 0;
            }
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || bannerBounds.Width <= 0f)
            {
                if (dragging && host != null)
                {
                    host.SaveChestSearchPosition(new WindowPosition((int)Math.Round(bannerBounds.X), (int)Math.Round(bannerBounds.Y)));
                }
                if (resizing && host != null)
                {
                    host.SaveChestSearchScale(host.ActiveChestSearchScalePercent);
                }
                MouseState blockedMouse = PlayerInput.MouseInfo;
                prevLeftDown = false;
                prevRightDown = false;
                prevMiddleDown = blockedMouse.MiddleButton == ButtonState.Pressed;
                leftTail = false;
                dragging = false;
                resizing = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                ConsumeWheel = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            prevLeftDown = leftDown;

            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool rightPressed = rightDown && !prevRightDown;
            prevRightDown = rightDown;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool middleJustPressed = middleDown && !prevMiddleDown;
            prevMiddleDown = middleDown;
            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);
            bool dragHold = middleDown || (altDown && leftDown);
            bool dragStart = middleJustPressed || (altDown && leftPressed);

            bool inside = bannerBounds.Contains(mx, my);
            bool wheelConsumed = false;
            bool rightConsumed = false;

            if (resizing)
            {
                if (!leftDown)
                {
                    resizing = false;
                    if (host != null)
                    {
                        host.SaveChestSearchScale(host.ActiveChestSearchScalePercent);
                    }
                }
                else if (host != null)
                {
                    float availW = Math.Max(120f, uiW - bannerBounds.X - ScreenMargin);
                    float maxW = Math.Min(BannerW * (WeaponStatsPreferences.MaxChestSearchScalePercent / 100f), availW);
                    float minW = Math.Min(BannerW * (WeaponStatsPreferences.MinChestSearchScalePercent / 100f), maxW);
                    float targetW = Math.Max(minW, Math.Min(maxW, mx - bannerBounds.X));
                    int nextScale = WeaponStatsPreferences.ClampChestSearchScalePercent((int)Math.Round(targetW / BannerW * 100f));
                    host.SetDraftChestSearchScale(nextScale);
                }
            }
            else if (dragging)
            {
                if (!dragHold)
                {
                    dragging = false;
                    if (host != null)
                    {
                        host.SaveChestSearchPosition(new WindowPosition((int)Math.Round(bannerBounds.X), (int)Math.Round(bannerBounds.Y)));
                    }
                }
                else if (host != null)
                {
                    float nx = Math.Max(ScreenMargin, Math.Min(uiW - bannerBounds.Width - ScreenMargin, mx - dragOffset.X));
                    float ny = Math.Max(ScreenMargin, Math.Min(uiH - bannerBounds.Height - ScreenMargin, my - dragOffset.Y));
                    host.SetDraftChestSearchPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }
            else if (inside)
            {
                if (dragStart)
                {
                    // Legacy HUD convention: middle-click or Alt+left-click drags anywhere on the bar
                    dragging = true;
                    dragOffset = new Vector2(mx - bannerBounds.X, my - bannerBounds.Y);
                }
                else if (leftPressed)
                {
                    leftTail = true;
                    if (closeBtnRect.Width > 0f && closeBtnRect.Contains(mx, my))
                    {
                        ClearActiveTarget();
                        lastMissingItemId = 0;
                        transientNotice = null;
                        transientUntilTick = 0;
                    }
                    else if (clearCacheBtnRect.Width > 0f && clearCacheBtnRect.Contains(mx, my))
                    {
                        service.ClearPersistedCache();
                        cachedResult = null;
                        transientNotice = "已清空本世界箱子缓存";
                        transientUntilTick = Main.GameUpdateCount + 150u;
                    }
                    else if (wikiBtnRect.Width > 0f && wikiBtnRect.Contains(mx, my) && host != null)
                    {
                        int targetId = activeItemId > 0 ? activeItemId : lastMissingItemId;
                        if (targetId > 0)
                        {
                            if (activeItemId <= 0)
                            {
                                lastMissingItemId = 0;
                                transientNotice = null;
                                transientUntilTick = 0;
                            }
                            host.CraftTreeHud.OpenExplorer(targetId);
                        }
                    }
                    else if (missingMapBtnRect.Width > 0f && missingMapBtnRect.Contains(mx, my) && host != null && lastMissingItemId > 0)
                    {
                        int targetId = lastMissingItemId;
                        lastMissingItemId = 0;
                        transientNotice = null;
                        transientUntilTick = 0;
                        host.SearchMap?.Invoke(targetId);
                    }
                    else if (nextBtnRect.Width > 0f && nextBtnRect.Contains(mx, my) && cachedResult != null && cachedResult.Matches.Count > 1)
                    {
                        selectedMatchIndex = (selectedMatchIndex + 1) % cachedResult.Matches.Count;
                    }
                    else if (resizeCornerRect.Width > 0f && resizeCornerRect.Contains(mx, my))
                    {
                        resizing = true;
                    }
                }
                else if (rightPressed && altDown && activeItemId > 0 && host != null)
                {
                    // Alt+Right-click on banner resets position & scale back to default
                    rightConsumed = true;
                    host.ResetChestSearchPosition();
                    host.SaveChestSearchScale(WeaponStatsPreferences.DefaultChestSearchScalePercent);
                }

                // Hovering scroll wheel adjusts scale by 5% steps
                int wheel = PlayerInput.ScrollWheelDeltaForUI;
                if (wheel != 0 && activeItemId > 0 && host != null)
                {
                    wheelConsumed = true;
                    int step = wheel > 0 ? 5 : -5;
                    int nextScale = WeaponStatsPreferences.ClampChestSearchScalePercent(host.ActiveChestSearchScalePercent + step);
                    host.SaveChestSearchScale(nextScale);
                }
            }

            if (!leftDown) leftTail = false;
            ConsumeLeft = leftTail || (dragging && leftDown) || resizing || (inside && leftDown);
            ConsumeRight = rightConsumed || (inside && rightDown && altDown && activeItemId > 0);
            ConsumeWheel = wheelConsumed || (inside && activeItemId > 0 && PlayerInput.ScrollWheelDeltaForUI != 0);
            OwnsPointer = inside || leftTail || dragging || resizing;
        }

        // World-space chest highlight boxes + directional compass arrow around player.
        internal void DrawWorld()
        {
            if (host == null || !host.ChestSearchEnabled || activeItemId <= 0 || cachedResult == null || cachedResult.Matches.Count == 0)
            {
                return;
            }
            if (!WorldPresentation.CanDraw || Main.spriteBatch == null) return;

            Player player = Main.LocalPlayer;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (player == null || !player.active || pixel == null) return;

            SpriteBatch batch = Main.spriteBatch;
            float gravity = player.gravDir == -1 ? -1f : 1f;
            float zoom = GetCurrentZoomScale();
            float pulse = 0.68f + 0.32f * (float)Math.Sin(Main.GameUpdateCount * 0.14);

            int focusIdx = Math.Max(0, Math.Min(selectedMatchIndex, cachedResult.Matches.Count - 1));

            for (int i = 0; i < cachedResult.Matches.Count; i++)
            {
                ChestMatchEntry m = cachedResult.Matches[i];
                bool isFocus = i == focusIdx;
                float worldLeft = m.ChestX * TileSize;
                float worldTop = m.ChestY * TileSize;
                Vector2 topLeft = WorldToScreen(worldLeft, gravity == -1f ? worldTop + 32f : worldTop, gravity);

                // Skip chests completely off-screen for highlight boxes
                if (topLeft.X + 48f < 0f || topLeft.X - 48f > Main.screenWidth ||
                    topLeft.Y + 48f < 0f || topLeft.Y - 48f > Main.screenHeight)
                {
                    continue;
                }

                Color accent = isFocus ? UiTheme.Gold : UiTheme.TopAccent;
                int x = (int)Math.Round(topLeft.X);
                int y = (int)Math.Round(topLeft.Y);

                // Subtle glowing tint + pulsing 2px crisp border around the 2x2 chest
                batch.Draw(pixel, new Rectangle(x, y, 32, 32), new Rectangle(0, 0, 1, 1), accent * (isFocus ? 0.22f * pulse : 0.14f));
                int t = isFocus ? 2 : 1;
                Color border = accent * (isFocus ? pulse : 0.85f);
                batch.Draw(pixel, new Rectangle(x - t, y - t, 32 + t * 2, t), new Rectangle(0, 0, 1, 1), border);
                batch.Draw(pixel, new Rectangle(x - t, y + 32, 32 + t * 2, t), new Rectangle(0, 0, 1, 1), border);
                batch.Draw(pixel, new Rectangle(x - t, y, t, 32), new Rectangle(0, 0, 1, 1), border);
                batch.Draw(pixel, new Rectangle(x + 32, y, t, 32), new Rectangle(0, 0, 1, 1), border);

                // Outer breathing halo on focused chest
                if (isFocus)
                {
                    int halo = 3 + (int)Math.Round(pulse * 2f);
                    Color haloCol = accent * (0.45f * pulse);
                    batch.Draw(pixel, new Rectangle(x - halo, y - halo, 32 + halo * 2, 1), new Rectangle(0, 0, 1, 1), haloCol);
                    batch.Draw(pixel, new Rectangle(x - halo, y + 32 + halo - 1, 32 + halo * 2, 1), new Rectangle(0, 0, 1, 1), haloCol);
                    batch.Draw(pixel, new Rectangle(x - halo, y - halo, 1, 32 + halo * 2), new Rectangle(0, 0, 1, 1), haloCol);
                    batch.Draw(pixel, new Rectangle(x + 32 + halo - 1, y - halo, 1, 32 + halo * 2), new Rectangle(0, 0, 1, 1), haloCol);
                }

                // Floating item badge above chest
                if (font != null)
                {
                    string countTxt = "×" + m.Count.ToString(CultureInfo.InvariantCulture);
                    float sc = Math.Max(0.56f, Math.Min(0.80f, 0.64f / zoom));
                    Vector2 sz = font.MeasureString(countTxt) * sc;
                    int bw = (int)Math.Ceiling(sz.X) + 22;
                    int bh = 18;
                    int bx = x + 16 - bw / 2;
                    int by = y - bh - 6;
                    UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(bx, by, bw, bh), UiTheme.TooltipBg, accent * 0.90f, false, true);
                    CraftTreeSharedData.DrawItemSprite(batch, activeItemId, bx + 2f, by + 1f, 15f);
                    Utils.DrawBorderStringFourWay(batch, font, countTxt, bx + 18f, by + 2f, accent, Color.Black, Vector2.Zero, sc);
                }
            }

            // Directional compass arrow circling player toward the focused chest when > 6 tiles away
            ChestMatchEntry focus = cachedResult.Matches[focusIdx];
            if (focus.DistanceTiles > 6f)
            {
                Vector2 targetCenter = new Vector2((focus.ChestX + 1f) * TileSize, (focus.ChestY + 1f) * TileSize);
                Vector2 pScreen = WorldToScreen(player.Center.X, player.Center.Y, gravity);
                Vector2 tScreen = WorldToScreen(targetCenter.X, targetCenter.Y, gravity);
                Vector2 delta = tScreen - pScreen;
                float len = delta.Length();
                if (len > 4f)
                {
                    Vector2 dir = delta / len;
                    float radius = Math.Min(len - 24f, 68f / Math.Max(0.5f, zoom));
                    if (radius > 24f)
                    {
                        Vector2 tip = pScreen + dir * radius;
                        Vector2 perp = new Vector2(-dir.Y, dir.X);
                        Color arrowCol = UiTheme.Gold * (0.78f + 0.22f * pulse);

                        // Draw crisp chevron pointer
                        Vector2 backLeft = tip - dir * 10f + perp * 6f;
                        Vector2 backRight = tip - dir * 10f - perp * 6f;
                        DrawLine(batch, pixel, tip, backLeft, arrowCol, 3f);
                        DrawLine(batch, pixel, tip, backRight, arrowCol, 3f);
                        DrawLine(batch, pixel, tip - dir * 14f, tip - dir * 3f, UiTheme.TopAccent * 0.85f, 2f);

                        if (font != null)
                        {
                            string distTxt = ((int)Math.Round(focus.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "格";
                            float sc = Math.Max(0.54f, Math.Min(0.74f, 0.60f / zoom));
                            Vector2 dSz = font.MeasureString(distTxt) * sc;
                            Vector2 lblPos = tip + dir * 10f - dSz * 0.5f;
                            Utils.DrawBorderStringFourWay(batch, font, distTxt, lblPos.X, lblPos.Y, UiTheme.Gold, Color.Black, Vector2.Zero, sc);
                        }
                    }
                }
            }
        }

        // UI-space sleek top-center navigation banner (Obsidian Glass theme-synced).
        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen)
            {
                bannerBounds = default(F5Rect);
                return;
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            if (pixel != null && host != null && host.ChestSearchEnabled)
            {
                DrawOpenChestHighlights(batch, pixel);
            }

            uint now = Main.GameUpdateCount;
            bool showTransient = !string.IsNullOrEmpty(transientNotice) && now < transientUntilTick;
            bool showActive = host != null && host.ChestSearchEnabled && activeItemId > 0 && cachedResult != null;
            if (!showActive && !showTransient)
            {
                bannerBounds = default(F5Rect);
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Matrix matrix = Main.UIScaleMatrix;
            if (pixel == null || font == null || matrix.M11 <= 0f || matrix.M22 <= 0f)
            {
                bannerBounds = default(F5Rect);
                return;
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            int scalePct = host != null ? host.ActiveChestSearchScalePercent : WeaponStatsPreferences.DefaultChestSearchScalePercent;
            float scale = scalePct / 100f;
            WindowPosition savedPos = host != null ? host.CurrentChestSearchPosition : null;

            if (!showActive)
            {
                float nTextScale = 0.60f * scale;
                Vector2 nSz = font.MeasureString(transientNotice) * nTextScale;
                bool hasMissingActions = lastMissingItemId > 0 && host != null;
                bool canMapFind = hasMissingActions && host.CanSearchMap != null && host.CanSearchMap(lastMissingItemId);
                float mWikiW = hasMissingActions ? 52f * scale : 0f;
                float mMapW = canMapFind ? 52f * scale : 0f;
                float extraBtnsW = (hasMissingActions ? (mWikiW + 8f * scale) : 0f) + (canMapFind ? (mMapW + 4f * scale) : 0f);
                float nw = Math.Min(uiW - 32f, nSz.X + 24f * scale + extraBtnsW);
                float nh = 28f * scale;
                float nx = savedPos != null ? savedPos.X : (uiW - nw) * 0.5f;
                float ny = savedPos != null ? savedPos.Y : 70f;
                nx = Math.Max(ScreenMargin, Math.Min(uiW - nw - ScreenMargin, nx));
                ny = Math.Max(ScreenMargin, Math.Min(uiH - nh - ScreenMargin, ny));
                bannerBounds = new F5Rect(nx, ny, nw, nh);
                nextBtnRect = default(F5Rect);
                closeBtnRect = default(F5Rect);
                resizeCornerRect = default(F5Rect);
                wikiBtnRect = default(F5Rect);
                clearCacheBtnRect = default(F5Rect);
                missingMapBtnRect = default(F5Rect);

                // Keep missing-item notice alive while hovered so player can click [查百科] or [大地图]
                if (hasMissingActions && bannerBounds.Contains(lastMouseUiX, lastMouseUiY) && transientUntilTick < now + 30u)
                {
                    transientUntilTick = now + 30u;
                }

                UiTheme.DrawGlassPanel(batch, pixel, bannerBounds, UiTheme.TooltipBg, UiTheme.TooltipBorder, false, true);
                Utils.DrawBorderStringFourWay(batch, font, transientNotice, nx + 10f * scale, ny + 6f * scale, UiTheme.Gold, Color.Black, Vector2.Zero, nTextScale);

                if (hasMissingActions)
                {
                    float mbH = 19f * scale;
                    float mbY = ny + (nh - mbH) * 0.5f;
                    float rightX = nx + nw - 6f * scale;
                    float bScale = 0.50f * scale;
                    if (canMapFind)
                    {
                        rightX -= mMapW;
                        missingMapBtnRect = new F5Rect(rightX, mbY, mMapW, mbH);
                        bool mapHot = missingMapBtnRect.Contains(lastMouseUiX, lastMouseUiY);
                        UiTheme.DrawGlassPanel(batch, pixel, missingMapBtnRect, mapHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, mapHot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, false, true);
                        Vector2 ms = font.MeasureString("大地图") * bScale;
                        Utils.DrawBorderStringFourWay(batch, font, "大地图", missingMapBtnRect.X + (missingMapBtnRect.Width - ms.X) * 0.5f, missingMapBtnRect.Y + (missingMapBtnRect.Height - ms.Y) * 0.5f + 1f * scale, mapHot ? UiTheme.TitleText : UiTheme.TopAccent, Color.Black, Vector2.Zero, bScale);
                        rightX -= 4f * scale;
                    }
                    rightX -= mWikiW;
                    wikiBtnRect = new F5Rect(rightX, mbY, mWikiW, mbH);
                    bool wikiHot = wikiBtnRect.Contains(lastMouseUiX, lastMouseUiY);
                    UiTheme.DrawGlassPanel(batch, pixel, wikiBtnRect, wikiHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, wikiHot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, false, true);
                    Vector2 ws = font.MeasureString("查百科") * bScale;
                    Utils.DrawBorderStringFourWay(batch, font, "查百科", wikiBtnRect.X + (wikiBtnRect.Width - ws.X) * 0.5f, wikiBtnRect.Y + (wikiBtnRect.Height - ws.Y) * 0.5f + 1f * scale, wikiHot ? UiTheme.TitleText : UiTheme.Gold, Color.Black, Vector2.Zero, bScale);
                }
                return;
            }

            float curW = Math.Min(uiW - ScreenMargin * 2f, BannerW * scale);
            float curH = BannerH * scale;
            float bx = savedPos != null ? savedPos.X : (uiW - curW) * 0.5f;
            float by = savedPos != null ? savedPos.Y : 66f;
            bx = Math.Max(ScreenMargin, Math.Min(uiW - curW - ScreenMargin, bx));
            by = Math.Max(ScreenMargin, Math.Min(uiH - curH - ScreenMargin, by));
            bannerBounds = new F5Rect(bx, by, curW, curH);

            bool bannerHovered = bannerBounds.Contains(lastMouseUiX, lastMouseUiY) || dragging || resizing;
            Color frameBorder = (dragging || resizing) ? UiTheme.Gold : (bannerHovered ? UiTheme.TopAccent : UiTheme.WinBorder);
            UiTheme.DrawGlassPanel(batch, pixel, bannerBounds, UiTheme.WinBg, frameBorder, topAccent: true, chamfered: true);

            // Item icon
            CraftTreeSharedData.DrawItemSprite(batch, activeItemId, bx + 10f * scale, by + 10f * scale, 24f * scale);

            string itemName = CraftTreeSharedData.GetItemName(activeItemId);
            string summary;
            if (cachedResult.Matches.Count > 0)
            {
                summary = "箱内寻物: " + itemName + " · " + cachedResult.Matches.Count.ToString(CultureInfo.InvariantCulture) + "口箱子(共×" + cachedResult.TotalInChests.ToString(CultureInfo.InvariantCulture) + ")";
            }
            else
            {
                summary = "箱内寻物: " + itemName + " · 世界箱子未找到";
            }

            string subLine;
            if (cachedResult.Matches.Count > 0)
            {
                int focusIdx = Math.Max(0, Math.Min(selectedMatchIndex, cachedResult.Matches.Count - 1));
                ChestMatchEntry focus = cachedResult.Matches[focusIdx];
                string chestLabel = string.IsNullOrEmpty(focus.ChestName) ? string.Empty : ("[" + focus.ChestName + "] ");
                subLine = "当前目标(" + (focusIdx + 1).ToString(CultureInfo.InvariantCulture) + "/" + cachedResult.Matches.Count.ToString(CultureInfo.InvariantCulture) + "): " +
                          chestLabel + ((int)Math.Round(focus.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "格 " + focus.DirectionLabel +
                          " (×" + focus.Count.ToString(CultureInfo.InvariantCulture) + ")";
                if (!string.IsNullOrEmpty(cachedResult.BankSummary))
                {
                    subLine += " · " + cachedResult.BankSummary;
                }
            }
            else if (!string.IsNullOrEmpty(cachedResult.BankSummary))
            {
                subLine = "便携存储: " + cachedResult.BankSummary + (cachedResult.TotalInBackpack > 0 ? (" · 背包×" + cachedResult.TotalInBackpack) : string.Empty);
            }
            else
            {
                subLine = "背包已有 ×" + cachedResult.TotalInBackpack.ToString(CultureInfo.InvariantCulture);
            }

            bool showClearCache = cachedResult.IsMultiplayerClient && cachedResult.CachedChestCount > 0;
            float rightButtonsW = (cachedResult.Matches.Count > 1 ? 114f : 68f) * scale + (showClearCache ? 48f * scale : 0f);
            float maxTextW = Math.Max(40f, curW - 46f * scale - rightButtonsW);
            float titleScale = 0.60f * scale;
            float subScale = 0.54f * scale;
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, summary, titleScale, maxTextW), bx + 40f * scale, by + 6f * scale, UiTheme.Gold, Color.Black, Vector2.Zero, titleScale);
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, subLine, subScale, maxTextW), bx + 40f * scale, by + 24f * scale, UiTheme.TopAccent, Color.Black, Vector2.Zero, subScale);

            // Right buttons: [百科], [下一口], and [×]
            missingMapBtnRect = default(F5Rect);
            float btnH = 20f * scale;
            float btnY = by + (curH - btnH) * 0.5f - 1f * scale;
            float closeW = 20f * scale;
            closeBtnRect = new F5Rect(bx + curW - closeW - 8f * scale, btnY, closeW, btnH);
            bool closeHot = closeBtnRect.Contains(lastMouseUiX, lastMouseUiY);
            UiTheme.DrawGlassPanel(batch, pixel, closeBtnRect, closeHot ? UiTheme.BtnOffBg : UiTheme.BtnIdleBg, closeHot ? UiTheme.BtnOffBorder : UiTheme.BtnIdleBorder, false, true);
            float xScale = 0.58f * scale;
            Vector2 xSz = font.MeasureString("×") * xScale;
            Utils.DrawBorderStringFourWay(batch, font, "×", closeBtnRect.X + (closeBtnRect.Width - xSz.X) * 0.5f, closeBtnRect.Y + (closeBtnRect.Height - xSz.Y) * 0.5f + 1f * scale, closeHot ? UiTheme.BtnOffText : UiTheme.TextMuted, Color.Black, Vector2.Zero, xScale);

            float btnCursorX = closeBtnRect.X;
            if (cachedResult.Matches.Count > 1)
            {
                float nextW = 44f * scale;
                btnCursorX -= nextW + 4f * scale;
                nextBtnRect = new F5Rect(btnCursorX, btnY, nextW, btnH);
                bool nextHot = nextBtnRect.Contains(lastMouseUiX, lastMouseUiY);
                UiTheme.DrawGlassPanel(batch, pixel, nextBtnRect, nextHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, nextHot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, false, true);
                float nScale = 0.52f * scale;
                Vector2 nSz = font.MeasureString("下一口") * nScale;
                Utils.DrawBorderStringFourWay(batch, font, "下一口", nextBtnRect.X + (nextBtnRect.Width - nSz.X) * 0.5f, nextBtnRect.Y + (nextBtnRect.Height - nSz.Y) * 0.5f + 1f * scale, nextHot ? UiTheme.TitleText : UiTheme.TextNormal, Color.Black, Vector2.Zero, nScale);
            }
            else
            {
                nextBtnRect = default(F5Rect);
            }

            float wikiW = 36f * scale;
            btnCursorX -= wikiW + 4f * scale;
            wikiBtnRect = new F5Rect(btnCursorX, btnY, wikiW, btnH);
            bool activeWikiHot = wikiBtnRect.Contains(lastMouseUiX, lastMouseUiY);
            UiTheme.DrawGlassPanel(batch, pixel, wikiBtnRect, activeWikiHot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg, activeWikiHot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder, false, true);
            float wScale = 0.52f * scale;
            Vector2 wSz = font.MeasureString("百科") * wScale;
            Utils.DrawBorderStringFourWay(batch, font, "百科", wikiBtnRect.X + (wikiBtnRect.Width - wSz.X) * 0.5f, wikiBtnRect.Y + (wikiBtnRect.Height - wSz.Y) * 0.5f + 1f * scale, activeWikiHot ? UiTheme.TitleText : UiTheme.Gold, Color.Black, Vector2.Zero, wScale);

            if (showClearCache)
            {
                float ccW = 44f * scale;
                btnCursorX -= ccW + 4f * scale;
                clearCacheBtnRect = new F5Rect(btnCursorX, btnY, ccW, btnH);
                bool ccHot = clearCacheBtnRect.Contains(lastMouseUiX, lastMouseUiY);
                UiTheme.DrawGlassPanel(batch, pixel, clearCacheBtnRect, ccHot ? UiTheme.BtnOffBg : UiTheme.BtnIdleBg, ccHot ? UiTheme.BtnOffBorder : UiTheme.BtnIdleBorder, false, true);
                Vector2 ccSz = font.MeasureString("清缓存") * wScale;
                Utils.DrawBorderStringFourWay(batch, font, "清缓存", clearCacheBtnRect.X + (clearCacheBtnRect.Width - ccSz.X) * 0.5f, clearCacheBtnRect.Y + (clearCacheBtnRect.Height - ccSz.Y) * 0.5f + 1f * scale, ccHot ? UiTheme.BtnOffText : UiTheme.TextMuted, Color.Black, Vector2.Zero, wScale);
            }
            else
            {
                clearCacheBtnRect = default(F5Rect);
            }

            // Bottom-right diagonal resize grip
            float gripSize = Math.Max(10f, 12f * scale);
            resizeCornerRect = new F5Rect(bx + curW - gripSize, by + curH - gripSize, gripSize, gripSize);
            bool gripHot = resizing || resizeCornerRect.Contains(lastMouseUiX, lastMouseUiY);
            Color gripCol = gripHot ? UiTheme.Gold : (bannerHovered ? UiTheme.TopAccent * 0.85f : UiTheme.TextMuted * 0.55f);
            float gx = bx + curW - 3f;
            float gy = by + curH - 3f;
            DrawLine(batch, pixel, new Vector2(gx - 7f, gy), new Vector2(gx, gy - 7f), gripCol, 1.5f);
            DrawLine(batch, pixel, new Vector2(gx - 3.5f, gy), new Vector2(gx, gy - 3.5f), gripCol, 1.5f);

            // Subtle interactive hint pill underneath while hovered / dragging / resizing
            if (bannerHovered)
            {
                string hint = resizing
                    ? ("正在缩放: " + scalePct.ToString(CultureInfo.InvariantCulture) + "%")
                    : (dragging
                        ? ("正在移动: (" + ((int)Math.Round(bx)).ToString(CultureInfo.InvariantCulture) + ", " + ((int)Math.Round(by)).ToString(CultureInfo.InvariantCulture) + ")")
                        : ("中键 / Alt+左键拖动 · 拖右下角/滚轮缩放(" + scalePct.ToString(CultureInfo.InvariantCulture) + "%) · Alt+右键复位"));
                float hScale = 0.50f;
                Vector2 hSz = font.MeasureString(hint) * hScale;
                float hw = hSz.X + 12f;
                float hh = 17f;
                float hx = bx + (curW - hw) * 0.5f;
                hx = Math.Max(ScreenMargin, Math.Min(uiW - hw - ScreenMargin, hx));
                float hy = by + curH + 4f;
                if (hy + hh > uiH - ScreenMargin) hy = by - hh - 4f;
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(hx, hy, hw, hh), UiTheme.TooltipBg, UiTheme.TooltipBorder, false, true);
                Utils.DrawBorderStringFourWay(batch, font, hint, hx + 6f, hy + 2f, (dragging || resizing) ? UiTheme.Gold : UiTheme.TextMuted, Color.Black, Vector2.Zero, hScale);
            }
        }

        private void DrawOpenChestHighlights(SpriteBatch batch, Texture2D pixel)
        {
            int targetId = openHighlightItemId > 0 ? openHighlightItemId : activeItemId;
            if (targetId <= 0 || !Main.playerInventory || Main.instance == null) return;

            Player player = Main.LocalPlayer;
            if (player == null || !player.active || player.chest == -1) return;

            Item[] items = GetOpenChestItems(player);
            if (items == null || items.Length == 0) return;

            // Exact vanilla Terraria 1.4.6.2 ChestUI.DrawSlots layout
            const float chestScale = 0.755f;
            int startRow = Math.Max(0, ChestUI.StartingRowForDrawing);
            float texW = TextureAssets.InventoryBack != null && TextureAssets.InventoryBack.Value != null
                ? TextureAssets.InventoryBack.Value.Width
                : 52f;
            float texH = TextureAssets.InventoryBack != null && TextureAssets.InventoryBack.Value != null
                ? TextureAssets.InventoryBack.Value.Height
                : 52f;
            int slotW = (int)Math.Round(texW * chestScale);
            int slotH = (int)Math.Round(texH * chestScale);
            float step = 56f * chestScale;
            float baseX = 73f;
            float baseY = Main.instance.invBottom;

            float pulse = 0.65f + 0.35f * (float)Math.Sin(Main.GameUpdateCount * 0.16);
            Color fillCol = UiTheme.Gold * (0.20f * pulse);
            Color borderCol = UiTheme.Gold * (0.82f + 0.18f * pulse);
            Color cornerCol = Color.White * (0.85f * pulse);
            const int b = 2;
            const int arm = 7;

            for (int rowOffset = 0; rowOffset < 4; rowOffset++)
            {
                int absRow = startRow + rowOffset;
                for (int col = 0; col < 10; col++)
                {
                    int slotIdx = col + absRow * 10;
                    if (slotIdx < 0 || slotIdx >= items.Length) continue;
                    Item item = items[slotIdx];
                    if (item == null || item.IsAir || item.type != targetId) continue;

                    int sx = (int)Math.Round(baseX + col * step);
                    int sy = (int)Math.Round(baseY + rowOffset * step);

                    // Soft translucent golden wash (keeps sprite and stack count crisp)
                    batch.Draw(pixel, new Rectangle(sx + 1, sy + 1, slotW - 2, slotH - 2), new Rectangle(0, 0, 1, 1), fillCol);

                    // Pulsing 2px luminous outer frame
                    batch.Draw(pixel, new Rectangle(sx - 1, sy - 1, slotW + 2, b), new Rectangle(0, 0, 1, 1), borderCol);
                    batch.Draw(pixel, new Rectangle(sx - 1, sy + slotH - 1, slotW + 2, b), new Rectangle(0, 0, 1, 1), borderCol);
                    batch.Draw(pixel, new Rectangle(sx - 1, sy - 1, b, slotH + 2), new Rectangle(0, 0, 1, 1), borderCol);
                    batch.Draw(pixel, new Rectangle(sx + slotW - 1, sy - 1, b, slotH + 2), new Rectangle(0, 0, 1, 1), borderCol);

                    // Bright corner brackets for instant visual lock-on
                    // Top-left
                    batch.Draw(pixel, new Rectangle(sx - 1, sy - 1, arm, 2), new Rectangle(0, 0, 1, 1), cornerCol);
                    batch.Draw(pixel, new Rectangle(sx - 1, sy - 1, 2, arm), new Rectangle(0, 0, 1, 1), cornerCol);
                    // Top-right
                    batch.Draw(pixel, new Rectangle(sx + slotW + 1 - arm, sy - 1, arm, 2), new Rectangle(0, 0, 1, 1), cornerCol);
                    batch.Draw(pixel, new Rectangle(sx + slotW - 1, sy - 1, 2, arm), new Rectangle(0, 0, 1, 1), cornerCol);
                    // Bottom-left
                    batch.Draw(pixel, new Rectangle(sx - 1, sy + slotH - 1, arm, 2), new Rectangle(0, 0, 1, 1), cornerCol);
                    batch.Draw(pixel, new Rectangle(sx - 1, sy + slotH + 1 - arm, 2, arm), new Rectangle(0, 0, 1, 1), cornerCol);
                    // Bottom-right
                    batch.Draw(pixel, new Rectangle(sx + slotW + 1 - arm, sy + slotH - 1, arm, 2), new Rectangle(0, 0, 1, 1), cornerCol);
                    batch.Draw(pixel, new Rectangle(sx + slotW - 1, sy + slotH + 1 - arm, 2, arm), new Rectangle(0, 0, 1, 1), cornerCol);
                }
            }
        }

        private static Item[] GetOpenChestItems(Player player)
        {
            if (player == null) return null;
            int idx = player.chest;
            if (idx >= 0)
            {
                return Main.chest != null && idx < Main.chest.Length && Main.chest[idx] != null
                    ? Main.chest[idx].item
                    : null;
            }
            if (idx == -2) return player.bank != null ? player.bank.item : null;
            if (idx == -3) return player.bank2 != null ? player.bank2.item : null;
            if (idx == -4) return player.bank3 != null ? player.bank3.item : null;
            if (idx == -5) return player.bank4 != null ? player.bank4.item : null;
            return null;
        }

        private static bool ContainerContainsItem(Item[] items, int itemId)
        {
            if (items == null || itemId <= 0) return false;
            for (int i = 0; i < items.Length; i++)
            {
                Item it = items[i];
                if (it != null && !it.IsAir && it.type == itemId) return true;
            }
            return false;
        }

        private void RefreshSearch(Player player)
        {
            lastRefreshTick = Main.GameUpdateCount;
            cachedResult = service.Search(player, activeItemId);
            if (cachedResult.Matches.Count > 0 && selectedMatchIndex >= cachedResult.Matches.Count)
            {
                selectedMatchIndex = 0;
            }
        }

        private void ShowNotice(string text, uint durationTicks)
        {
            transientNotice = text;
            transientUntilTick = Main.GameUpdateCount + durationTicks;
        }

        private static void DrawLine(SpriteBatch batch, Texture2D pixel, Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 d = b - a;
            float len = d.Length();
            if (len < 0.5f) return;
            float rot = (float)Math.Atan2(d.Y, d.X);
            batch.Draw(pixel, a, new Rectangle(0, 0, 1, 1), color, rot, new Vector2(0f, 0.5f), new Vector2(len, thickness), SpriteEffects.None, 0f);
        }

        private static Vector2 WorldToScreen(float wx, float wy, float gravity)
        {
            float sx = wx - Main.screenPosition.X;
            float sy = gravity == -1f ? Main.screenHeight - (wy - Main.screenPosition.Y) : (wy - Main.screenPosition.Y);
            return new Vector2(sx, sy);
        }

        private static float GetCurrentZoomScale()
        {
            if (Main.GameViewMatrix == null) return 1f;
            float zx = Main.GameViewMatrix.Zoom.X;
            float zy = Main.GameViewMatrix.Zoom.Y;
            float z = Math.Min(zx > 0.05f ? zx : 1f, zy > 0.05f ? zy : 1f);
            return z < 0.1f ? 0.1f : z;
        }

        private static string TrimToWidth(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 20f) return text ?? string.Empty;
            if (font.MeasureString(text).X * scale <= maxWidth) return text;
            int lo = 2;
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
