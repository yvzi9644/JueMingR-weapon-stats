using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Rendering;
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
    // Native vanilla Housing UI (Main.playerInventory && Main.EquipPage == 1) assistant:
    //   1) Docked "待入住 NPC 缺口清单" panel aligned cleanly to the left of the vanilla NPC portrait grid.
    //   2) World-space pre-move NPC happiness preview whenever dragging an NPC housing banner
    //      (25-tile neighbor circle, exact ShopHelper price/pylon delta, and neighbor impact).
    //   3) World-space Top-3 best-fit existing Town NPC recommendations when hovering with the
    //      vanilla Housing Query ("?") cursor.
    // Zero per-frame cost outside vanilla Housing UI / housing banner drag.
    internal sealed class VanillaHousingAssistantHud
    {
        private const float PanelWidth = 304f;
        private const float PadX = 10f;
        private const float PadY = 7f;
        private const float RowH = 17f;
        private const float HeaderH = 24f;
        private const float FooterH = 16f;
        private const float ScreenMargin = 8f;
        private const float TileSize = 16f;
        private const float NeighborRadiusTiles = 25f;
        private const int MaxActionableRows = 8;
        private const int MaxLockedRows = 8;

        private static readonly Color WindowTint = new Color(224, 232, 248);
        private static Color DividerColor { get { return UiTheme.Divider; } }
        private static Color TitleColor { get { return UiTheme.Gold; } }
        private static Color ReadyColor { get { return UiTheme.BtnOnText; } }
        private static Color ActionableNameColor { get { return UiTheme.TopAccent; } }
        private static Color ActionableHintColor { get { return UiTheme.TextNormal; } }
        private static Color LockedColor { get { return UiTheme.TextMuted; } }
        private static Color HintColor { get { return UiTheme.TextMuted; } }
        private static Color PillBg { get { return UiTheme.BtnIdleBg; } }
        private static Color PillActiveBg { get { return UiTheme.NavActiveBg; } }

        private static bool mainFieldInit;
        private static FieldInfo mainMhField;
        private static FieldInfo mainHidePvpField;

        private readonly TownNpcHousingObserver observer = new TownNpcHousingObserver();
        private bool collapsed;
        private bool showPylonTab;
        private bool showLockedExpanded;
        private bool prevLeftDown;
        private bool leftTail;
        private F5Rect lastBounds;
        private F5Rect headerToggleRect;
        private F5Rect lockedToggleRect;
        private F5Rect npcTabRect;
        private F5Rect pylonTabRect;

        internal bool Visible { get; private set; }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }

        internal void Clear()
        {
            Visible = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            prevLeftDown = false;
            leftTail = false;
            lastBounds = default(F5Rect);
            headerToggleRect = default(F5Rect);
            lockedToggleRect = default(F5Rect);
            npcTabRect = default(F5Rect);
            pylonTabRect = default(F5Rect);
            observer.Clear();
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || !Visible || lastBounds.Width <= 0f)
            {
                prevLeftDown = false;
                leftTail = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            prevLeftDown = leftDown;

            bool inside = lastBounds.Contains(mx, my);
            if (leftPressed && inside)
            {
                leftTail = true;
                if (npcTabRect.Width > 0f && npcTabRect.Contains(mx, my))
                {
                    showPylonTab = false;
                    collapsed = false;
                }
                else if (pylonTabRect.Width > 0f && pylonTabRect.Contains(mx, my))
                {
                    showPylonTab = true;
                    collapsed = false;
                }
                else if (!showPylonTab && lockedToggleRect.Width > 0f && lockedToggleRect.Contains(mx, my))
                {
                    showLockedExpanded = !showLockedExpanded;
                }
                else if (headerToggleRect.Width > 0f && headerToggleRect.Contains(mx, my))
                {
                    collapsed = !collapsed;
                }
            }

            if (!leftDown)
            {
                leftTail = false;
            }

            ConsumeLeft = leftTail || (inside && leftDown);
            OwnsPointer = inside || leftTail;
        }

        // Called in InterfaceScaleType.Game (world-space transform already active).
        // Renders pre-move NPC happiness preview (banner drag) and best-fit recommendations (Housing Query "?").
        internal void DrawWorld()
        {
            if (!WorldPresentation.CanDraw || Main.spriteBatch == null) return;

            int draggingNpcIdx;
            bool draggingBanner = TownNpcHousingObserver.TryGetDraggingHousingNpcIndex(out draggingNpcIdx);
            bool queryActive = !draggingBanner && TownNpcHousingObserver.IsHousingQueryCursorActive();
            if (!draggingBanner && !queryActive)
            {
                observer.ClearMovePreview();
                observer.ClearRoomCandidates();
                return;
            }

            Player player = Main.LocalPlayer;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || player == null || !player.active || player.mouseInterface)
            {
                return;
            }

            Vector2 mw = Main.MouseWorld;
            int tx = (int)(mw.X / TileSize);
            int ty = (int)(mw.Y / TileSize);
            if (tx < 6 || tx >= Main.maxTilesX - 6 || ty < 6 || ty >= Main.maxTilesY - 6)
            {
                return;
            }

            float gravity = player.gravDir == -1 ? -1f : 1f;
            float zoom = GetCurrentZoomScale();
            int lineThick = Math.Max(2, Math.Min(6, (int)Math.Round(2.2f / zoom)));
            float labelScale = Math.Max(0.72f, Math.Min(1.35f, 0.72f / zoom));

            if (draggingBanner)
            {
                observer.ClearRoomCandidates();
                NpcMovePreviewResult preview = observer.RefreshMovePreview(player, draggingNpcIdx, tx, ty, true);
                if (preview != null && preview.Valid)
                {
                    DrawMovePreviewCard(Main.spriteBatch, pixel, font, preview, mw, lineThick, gravity, labelScale);
                }
            }
            else if (queryActive)
            {
                observer.ClearMovePreview();
                IReadOnlyList<NpcRoomCandidate> candidates = observer.RefreshRoomCandidates(player, tx, ty, 3);
                string hoveredPylonStatus;
                TownNpcHousingObserver.TryFindHoveredPylonStatus(tx, ty, player, out hoveredPylonStatus);
                DrawQueryRecommendationCard(Main.spriteBatch, pixel, font, tx, ty, mw, candidates, observer.CachedCandidateBiome, observer.CachedCandidateIsEvil, hoveredPylonStatus, lineThick, gravity, labelScale);
            }
        }

        // Called in InterfaceScaleType.UI.
        // Renders the docked "待入住 NPC 缺口清单" panel strictly when the vanilla Housing UI tab is open.
        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || !Main.playerInventory || Main.EquipPage != 1 ||
                Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                Visible = false;
                return;
            }

            Player player = Main.LocalPlayer;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            Texture2D skin = TextureAssets.InventoryBack != null ? TextureAssets.InventoryBack.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (player == null || !player.active || pixel == null || skin == null || font == null)
            {
                Visible = false;
                return;
            }

            Matrix uiMatrix = Main.UIScaleMatrix;
            if (uiMatrix.M11 <= 0f || uiMatrix.M22 <= 0f)
            {
                Visible = false;
                return;
            }

            TownNpcChecklistSummary summary = observer.RefreshChecklist(player);
            PylonNetworkSummary pylonSummary = observer.RefreshPylonNetwork(player);
            if (summary == null)
            {
                Visible = false;
                return;
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / uiMatrix.M11;
            float uiH = screen.Y / uiMatrix.M22;

            // Compute exact vanilla Housing UI geometry so we dock neatly to its left without overlap
            int mhOffset = ReadVanillaMinimapOffset();
            float housingTopY = 174f + mhOffset;
            int totalHousingIcons = CountActiveVanillaHousingIcons();
            int iconsPerCol = Math.Max(1, (int)((uiH - 80f - housingTopY) / 48f) + 1);
            int colCount = Math.Max(1, (totalHousingIcons + iconsPerCol - 1) / iconsPerCol);
            bool hidePvp = ReadVanillaHidePvpIcons() || colCount >= 4;
            float vanillaLeftX = uiW - 92f - (colCount - 1) * 48f - (hidePvp ? 0f : 44f);

            // Build display lines
            var readyLines = BuildReadyLines(summary, font, PanelWidth - PadX * 2f);
            int actionableShow = Math.Min(summary.ActionableEntries.Count, MaxActionableRows);
            int actionableMore = summary.ActionableEntries.Count - actionableShow;
            int lockedShow = showLockedExpanded ? Math.Min(summary.LockedEntries.Count, MaxLockedRows) : 0;
            int lockedMore = summary.LockedEntries.Count - lockedShow;

            float panelH;
            if (collapsed)
            {
                panelH = HeaderH + PadY * 2f - 4f;
            }
            else if (showPylonTab)
            {
                int pRows = pylonSummary != null ? pylonSummary.Rows.Count : 0;
                panelH = PadY + HeaderH + 26f + 6f + pRows * RowH + 8f + RowH + 5f + FooterH + PadY;
            }
            else
            {
                float h = PadY + HeaderH + 26f + 6f;
                // Ready section
                h += Math.Max(1, readyLines.Count) * RowH + 4f;
                // Actionable section
                if (summary.ActionableEntries.Count > 0)
                {
                    h += RowH; // section label
                    h += actionableShow * RowH;
                    if (actionableMore > 0) h += RowH;
                    h += 4f;
                }
                // Locked section
                if (summary.LockedEntries.Count > 0)
                {
                    h += RowH; // summary or header row
                    if (showLockedExpanded)
                    {
                        h += lockedShow * RowH;
                        if (lockedMore > 0) h += RowH;
                    }
                    h += 4f;
                }
                // Footer tip
                h += 5f + FooterH + PadY;
                panelH = h;
            }

            float x = Math.Max(ScreenMargin, Math.Min(uiW - PanelWidth - ScreenMargin, vanillaLeftX - PanelWidth - 12f));
            float y = Math.Max(ScreenMargin, Math.Min(uiH - panelH - ScreenMargin, housingTopY));

            lastBounds = new F5Rect(x, y, PanelWidth, panelH);
            Visible = true;

            UiSurface.Panel(batch, pixel, lastBounds, skin, WindowTint, true);

            // Header bar: title (click to collapse) + [后续] toggle pill
            string foldGlyph = collapsed ? "[+] " : "[-] ";
            string title = showPylonTab
                ? (foldGlyph + "晶塔网络 (" + (pylonSummary != null ? pylonSummary.WorkingBiomeCount : 0).ToString(CultureInfo.InvariantCulture) + "/8)")
                : (foldGlyph + "房屋与NPC (" + summary.PresentCount.ToString(CultureInfo.InvariantCulture) + "/" + summary.TotalStandardCount.ToString(CultureInfo.InvariantCulture) + ")");
            DrawText(batch, font, title, x + PadX, y + PadY + 1f, TitleColor, 0.70f);

            if (!collapsed && !showPylonTab && summary.LockedEntries.Count > 0)
            {
                string lockBtnTxt = showLockedExpanded
                    ? ("隐藏后续(" + summary.LockedEntries.Count.ToString(CultureInfo.InvariantCulture) + ")")
                    : ("后续(" + summary.LockedEntries.Count.ToString(CultureInfo.InvariantCulture) + ")");
                Vector2 lsz = font.MeasureString(lockBtnTxt) * 0.56f;
                float bw = lsz.X + 10f;
                float bh = 17f;
                lockedToggleRect = new F5Rect(x + PanelWidth - PadX - bw, y + PadY, bw, bh);
                headerToggleRect = new F5Rect(x, y, lockedToggleRect.X - x - 4f, HeaderH + 4f);

                UiTheme.DrawGlassPanel(batch, pixel, lockedToggleRect, showLockedExpanded ? PillActiveBg : PillBg, showLockedExpanded ? UiTheme.NavActiveBorder : UiTheme.BtnIdleBorder, false, true);
                DrawText(batch, font, lockBtnTxt, lockedToggleRect.X + 5f, lockedToggleRect.Y + 2f, showLockedExpanded ? UiTheme.TitleText : LockedColor, 0.56f);
            }
            else
            {
                lockedToggleRect = default(F5Rect);
                headerToggleRect = new F5Rect(x, y, PanelWidth, HeaderH + 4f);
            }

            if (collapsed)
            {
                npcTabRect = default(F5Rect);
                pylonTabRect = default(F5Rect);
                return;
            }

            // Mode switch tabs: [待入住 NPC] / [晶塔配对 (X/8)]
            float innerW = PanelWidth - PadX * 2f;
            float tabY = y + PadY + HeaderH;
            float tabGap = 6f;
            float tabW = (innerW - tabGap) * 0.5f;
            npcTabRect = new F5Rect(x + PadX, tabY, tabW, 20f);
            pylonTabRect = new F5Rect(npcTabRect.Right + tabGap, tabY, tabW, 20f);

            UiTheme.DrawGlassPanel(batch, pixel, npcTabRect, !showPylonTab ? PillActiveBg : PillBg, !showPylonTab ? UiTheme.NavActiveBorder : UiTheme.BtnIdleBorder, false, true);
            string npcTabTxt = "待入住 (" + summary.PresentCount.ToString(CultureInfo.InvariantCulture) + "/" + summary.TotalStandardCount.ToString(CultureInfo.InvariantCulture) + ")";
            Vector2 ntSz = font.MeasureString(npcTabTxt) * 0.56f;
            DrawText(batch, font, npcTabTxt, npcTabRect.X + (tabW - ntSz.X) * 0.5f, npcTabRect.Y + 3f, !showPylonTab ? UiTheme.TitleText : LockedColor, 0.56f);

            int pWork = pylonSummary != null ? pylonSummary.WorkingBiomeCount : 0;
            int pBroken = pylonSummary != null ? pylonSummary.BrokenCount : 0;
            string pyTabTxt = "晶塔配对 (" + pWork.ToString(CultureInfo.InvariantCulture) + "/8" + (pBroken > 0 ? "!" : string.Empty) + ")";
            UiTheme.DrawGlassPanel(batch, pixel, pylonTabRect, showPylonTab ? PillActiveBg : PillBg, showPylonTab ? UiTheme.NavActiveBorder : (pBroken > 0 ? UiTheme.BtnOffBorder : UiTheme.BtnIdleBorder), false, true);
            Vector2 ptSz = font.MeasureString(pyTabTxt) * 0.56f;
            DrawText(batch, font, pyTabTxt, pylonTabRect.X + (tabW - ptSz.X) * 0.5f, pylonTabRect.Y + 3f, showPylonTab ? UiTheme.TitleText : (pBroken > 0 ? UiTheme.Gold : LockedColor), 0.56f);

            float curY = tabY + 24f;
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)innerW, 1), new Rectangle(0, 0, 1, 1), DividerColor);
            curY += 5f;

            if (showPylonTab)
            {
                DrawPylonTabBody(batch, pixel, font, pylonSummary, x + PadX, curY, innerW);
                return;
            }

            // Section 1: Ready to move in (missing empty house)
            if (readyLines.Count > 0)
            {
                for (int i = 0; i < readyLines.Count; i++)
                {
                    DrawText(batch, font, readyLines[i], x + PadX, curY, ReadyColor, 0.60f);
                    curY += RowH;
                }
            }
            else if (summary.ActionableEntries.Count == 0 && summary.LockedEntries.Count == 0)
            {
                DrawText(batch, font, "✓ 全部标准城镇 NPC 已入住", x + PadX, curY, ReadyColor, 0.60f);
                curY += RowH;
            }
            else
            {
                DrawText(batch, font, "可入住(缺房): 暂无", x + PadX, curY, HintColor, 0.58f);
                curY += RowH;
            }
            curY += 4f;

            // Section 2: Actionable now (missing concrete item/rescue/bestiary condition)
            if (summary.ActionableEntries.Count > 0)
            {
                DrawText(batch, font, "当前可补齐 (" + summary.ActionableEntries.Count.ToString(CultureInfo.InvariantCulture) + "位):", x + PadX, curY, TitleColor * 0.92f, 0.58f);
                curY += RowH;

                for (int i = 0; i < actionableShow; i++)
                {
                    TownNpcGapEntry e = summary.ActionableEntries[i];
                    string namePart = e.Name + ": ";
                    DrawText(batch, font, namePart, x + PadX + 4f, curY, ActionableNameColor, 0.58f);
                    float nameW = font.MeasureString(namePart).X * 0.58f;
                    string hint = TrimToWidth(font, e.Hint, 0.57f, innerW - nameW - 4f);
                    DrawText(batch, font, hint, x + PadX + 4f + nameW, curY, ActionableHintColor, 0.57f);
                    curY += RowH;
                }

                if (actionableMore > 0)
                {
                    DrawText(batch, font, "... 另有 " + actionableMore.ToString(CultureInfo.InvariantCulture) + " 位可补齐", x + PadX + 4f, curY, HintColor, 0.56f);
                    curY += RowH;
                }
                curY += 4f;
            }

            // Section 3: Progression-locked NPCs (compact or expanded)
            if (summary.LockedEntries.Count > 0)
            {
                if (!showLockedExpanded)
                {
                    var previewNames = new List<string>(4);
                    int pCount = Math.Min(summary.LockedEntries.Count, 4);
                    for (int i = 0; i < pCount; i++) previewNames.Add(summary.LockedEntries[i].Name);
                    string line = "后续进度: " + string.Join("·", previewNames.ToArray()) +
                        (summary.LockedEntries.Count > pCount ? " 等" : string.Empty);
                    DrawText(batch, font, TrimToWidth(font, line, 0.56f, innerW), x + PadX, curY, LockedColor, 0.56f);
                    curY += RowH;
                }
                else
                {
                    DrawText(batch, font, "后续进度 (需推 Boss / 阶段):", x + PadX, curY, LockedColor, 0.58f);
                    curY += RowH;
                    for (int i = 0; i < lockedShow; i++)
                    {
                        TownNpcGapEntry e = summary.LockedEntries[i];
                        string rowTxt = TrimToWidth(font, e.Name + ": " + e.Hint, 0.56f, innerW - 4f);
                        DrawText(batch, font, rowTxt, x + PadX + 4f, curY, LockedColor, 0.56f);
                        curY += RowH;
                    }
                    if (lockedMore > 0)
                    {
                        DrawText(batch, font, "... 另有 " + lockedMore.ToString(CultureInfo.InvariantCulture) + " 位", x + PadX + 4f, curY, HintColor, 0.55f);
                        curY += RowH;
                    }
                }
                curY += 4f;
            }

            // Footer usage hint
            batch.Draw(pixel, new Rectangle((int)(x + PadX), (int)curY, (int)innerW, 1), new Rectangle(0, 0, 1, 1), DividerColor);
            curY += 4f;
            DrawText(batch, font, "拖旗悬停: 预览搬家与偏好 · 选\"?\": 推荐NPC/查晶塔", x + PadX, curY, HintColor * 0.92f, 0.52f);
        }

        private static void DrawPylonTabBody(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            PylonNetworkSummary pylon,
            float x,
            float curY,
            float innerW)
        {
            if (pylon == null) return;

            for (int i = 0; i < pylon.Rows.Count; i++)
            {
                PylonPlanRow row = pylon.Rows[i];
                string badge;
                Color badgeCol;
                Color hintCol;
                if (row.Status == PylonSlotStatus.Working)
                {
                    badge = "✓";
                    badgeCol = ReadyColor;
                    hintCol = ReadyColor * 0.90f;
                }
                else if (row.Status == PylonSlotStatus.NeedsNpc)
                {
                    badge = "!";
                    badgeCol = new Color(255, 170, 82);
                    hintCol = new Color(255, 178, 96);
                }
                else
                {
                    badge = "·";
                    badgeCol = row.PairReadyNow ? TitleColor : LockedColor;
                    hintCol = row.PairReadyNow ? ActionableNameColor : LockedColor;
                }

                string leftTxt = badge + " " + row.BiomeName;
                DrawText(batch, font, leftTxt, x + 2f, curY, badgeCol, 0.56f);
                string rightTxt = TrimToWidth(font, row.ActionHint, 0.54f, innerW - 72f);
                Vector2 rSz = font.MeasureString(rightTxt) * 0.54f;
                DrawText(batch, font, rightTxt, x + innerW - rSz.X, curY, hintCol, 0.54f);
                curY += RowH;
            }

            curY += 4f;
            batch.Draw(pixel, new Rectangle((int)x, (int)curY, (int)innerW, 1), new Rectangle(0, 0, 1, 1), DividerColor);
            curY += 4f;
            if (!string.IsNullOrEmpty(pylon.NextRelocationTip))
            {
                DrawText(batch, font, TrimToWidth(font, pylon.NextRelocationTip, 0.54f, innerW), x, curY, TitleColor, 0.54f);
                curY += RowH;
            }
            DrawText(batch, font, "提示: 拖NPC旗可实时看25格近邻、偏好与晶塔门槛", x, curY + 2f, HintColor * 0.92f, 0.51f);
        }

        private static void DrawMovePreviewCard(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            NpcMovePreviewResult preview,
            Vector2 mouseWorld,
            int lineThick,
            float gravity,
            float labelScale)
        {
            // Lock crosshair and preview ring center directly onto Main.MouseWorld so the "+" stays pixel-aligned with the cursor tip.
            Vector2 targetWorld = mouseWorld;
            float r25 = NeighborRadiusTiles * TileSize;
            Color ringColor = preview.IsEvilBlocked
                ? new Color(255, 92, 92)
                : (preview.PreviewCanSellPylon
                    ? new Color(255, 226, 98)
                    : (preview.PreviewOvercrowded ? new Color(255, 138, 92) : new Color(102, 232, 255)));

            DrawWorldDashedCircle(batch, pixel, targetWorld, r25, ringColor * 0.88f, Math.Max(2, lineThick), 64, gravity);

            Vector2 anchorScreen = WorldToScreen(targetWorld.X, targetWorld.Y, gravity);
            int cx = (int)Math.Round(anchorScreen.X);
            int cy = (int)Math.Round(anchorScreen.Y);
            batch.Draw(pixel, new Rectangle(cx - 7, cy - 1, 14, 2), new Rectangle(0, 0, 1, 1), ringColor);
            batch.Draw(pixel, new Rectangle(cx - 1, cy - 7, 2, 14), new Rectangle(0, 0, 1, 1), ringColor);

            if (font == null) return;

            string deltaStr = preview.DeltaPercent == 0
                ? "持平"
                : (preview.DeltaPercent < 0
                    ? preview.DeltaPercent.ToString(CultureInfo.InvariantCulture) + "%"
                    : "+" + preview.DeltaPercent.ToString(CultureInfo.InvariantCulture) + "%");
            string line1 = "搬家预览: " + preview.NpcName + " " +
                preview.CurrentPricePercent.ToString(CultureInfo.InvariantCulture) + "%→" +
                preview.PreviewPricePercent.ToString(CultureInfo.InvariantCulture) + "% (" + deltaStr + " · " + preview.VerdictLabel + ")";
            string line2 = "群系:" + preview.BiomeLabel +
                " · 25格近邻 " + preview.PreviewNeighbors25.ToString(CultureInfo.InvariantCulture) + "/2" +
                " · 120格远邻 " + preview.PreviewFarNeighbors120.ToString(CultureInfo.InvariantCulture) + "/3";

            string line3 = null;
            if (preview.NeighborImpacts.Count > 0)
            {
                var imp = new List<string>(3);
                int show = Math.Min(preview.NeighborImpacts.Count, 3);
                for (int i = 0; i < show; i++)
                {
                    NpcMoveNeighborImpact ni = preview.NeighborImpacts[i];
                    string tag = ni.BecameOvercrowded ? "拥挤!" : (ni.NewCanSellPylon && !ni.OldCanSellPylon ? "★" : string.Empty);
                    imp.Add(ni.NpcName + " " + ni.OldPricePercent.ToString(CultureInfo.InvariantCulture) + "%→" + ni.NewPricePercent.ToString(CultureInfo.InvariantCulture) + "%" + tag);
                }
                line3 = "邻居影响: " + string.Join(" · ", imp.ToArray());
            }

            string prefSummary = PylonNetworkPlanner.GetNpcPreferenceSummary(preview.NpcType);
            string line4 = !string.IsNullOrEmpty(prefSummary) ? ("偏好: " + prefSummary) : null;
            DrawWorldFloatingCard(batch, pixel, font, targetWorld, ringColor, line1, line2, line3, line4, gravity, labelScale);
        }

        private static void DrawQueryRecommendationCard(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int tileX,
            int tileY,
            Vector2 mouseWorld,
            IReadOnlyList<NpcRoomCandidate> candidates,
            string biomeLabel,
            bool isEvil,
            string hoveredPylonStatus,
            int lineThick,
            float gravity,
            float labelScale)
        {
            Vector2 targetWorld = mouseWorld;
            int near25;
            int far120;
            TownNpcHousingObserver.CountNeighborsAtTile(tileX, tileY, out near25, out far120);

            Color ringColor = isEvil
                ? new Color(255, 92, 92)
                : (near25 > 2 ? new Color(255, 148, 92) : new Color(255, 226, 110));

            DrawWorldDashedCircle(batch, pixel, targetWorld, NeighborRadiusTiles * TileSize, ringColor * 0.72f, Math.Max(2, lineThick), 64, gravity);

            if (font == null) return;

            string biome = string.IsNullOrEmpty(biomeLabel) ? "森林" : biomeLabel;
            string line1;
            if (isEvil)
            {
                line1 = "此位置不可入住: [" + biome + "] 邪恶/地牢群系";
            }
            else if (candidates != null && candidates.Count > 0)
            {
                var items = new List<string>(3);
                int show = Math.Min(candidates.Count, 3);
                for (int i = 0; i < show; i++)
                {
                    NpcRoomCandidate c = candidates[i];
                    items.Add(c.NpcName + " " + c.PreviewPricePercent.ToString(CultureInfo.InvariantCulture) + "%" + (c.PreviewCanSellPylon ? "★" : string.Empty));
                }
                line1 = "此位置推荐入住 [" + biome + "]: " + string.Join(" · ", items.ToArray());
            }
            else
            {
                line1 = "此位置群系: [" + biome + "] (暂无可比较城镇NPC)";
            }

            string line2 = "25格近邻 " + near25.ToString(CultureInfo.InvariantCulture) + "/2" +
                (near25 > 2 ? " (拥挤!)" : string.Empty) +
                " · 120格远邻 " + far120.ToString(CultureInfo.InvariantCulture) + "/3";

            DrawWorldFloatingCard(batch, pixel, font, targetWorld, ringColor, line1, line2, hoveredPylonStatus, null, gravity, labelScale);
        }

        private static void DrawWorldFloatingCard(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Vector2 targetWorld,
            Color accentColor,
            string line1,
            string line2,
            string line3,
            string line4,
            float gravity,
            float labelScale)
        {
            float sc = Math.Max(0.60f, Math.Min(0.80f, labelScale * 0.92f));
            Vector2 s1 = font.MeasureString(line1) * sc;
            Vector2 s2 = !string.IsNullOrEmpty(line2) ? font.MeasureString(line2) * (sc * 0.92f) : Vector2.Zero;
            Vector2 s3 = !string.IsNullOrEmpty(line3) ? font.MeasureString(line3) * (sc * 0.90f) : Vector2.Zero;
            Vector2 s4 = !string.IsNullOrEmpty(line4) ? font.MeasureString(line4) * (sc * 0.88f) : Vector2.Zero;

            float maxW = Math.Max(Math.Max(s1.X, s2.X), Math.Max(s3.X, s4.X));
            float lineH = Math.Max(15f, s1.Y + 2f);
            int rows = 1 + (!string.IsNullOrEmpty(line2) ? 1 : 0) + (!string.IsNullOrEmpty(line3) ? 1 : 0) + (!string.IsNullOrEmpty(line4) ? 1 : 0);
            int boxW = (int)Math.Ceiling(maxW) + 14;
            int boxH = (int)Math.Ceiling(rows * lineH) + 8;

            Vector2 cardPos = WorldToScreen(targetWorld.X, targetWorld.Y - 34f, gravity);
            int bx = (int)(cardPos.X - boxW * 0.5f);
            int by = (int)(cardPos.Y - boxH);

            UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(bx, by, boxW, boxH), UiTheme.TooltipBg, accentColor * 0.85f, false, true);
            batch.Draw(pixel, new Rectangle(bx + 1, by + 1, boxW - 2, 2), new Rectangle(0, 0, 1, 1), accentColor * 0.92f);

            float y = by + 4f;
            DrawText(batch, font, line1, bx + 7f, y, accentColor, sc);
            if (!string.IsNullOrEmpty(line2))
            {
                y += lineH;
                DrawText(batch, font, line2, bx + 7f, y, UiTheme.TextNormal, sc * 0.92f);
            }
            if (!string.IsNullOrEmpty(line3))
            {
                y += lineH;
                DrawText(batch, font, line3, bx + 7f, y, new Color(255, 206, 130), sc * 0.90f);
            }
            if (!string.IsNullOrEmpty(line4))
            {
                y += lineH;
                DrawText(batch, font, line4, bx + 7f, y, UiTheme.TopAccent, sc * 0.88f);
            }
        }

        private static List<string> BuildReadyLines(TownNpcChecklistSummary summary, DynamicSpriteFont font, float maxWidth)
        {
            var lines = new List<string>(3);
            if (summary == null || summary.ReadyEntries.Count == 0) return lines;

            string current = "可入住(缺房): ";
            for (int i = 0; i < summary.ReadyEntries.Count; i++)
            {
                string sep = i == 0 ? string.Empty : "·";
                string candidate = current + sep + summary.ReadyEntries[i].Name;
                if (i > 0 && font.MeasureString(candidate).X * 0.60f > maxWidth)
                {
                    lines.Add(current);
                    current = "  " + summary.ReadyEntries[i].Name;
                }
                else
                {
                    current = candidate;
                }
            }
            if (!string.IsNullOrEmpty(current)) lines.Add(current);
            return lines;
        }

        private static int CountActiveVanillaHousingIcons()
        {
            int count = 1; // Housing Query "?" icon
            if (Main.npc == null) return count;
            var seenTypes = new HashSet<int>();
            int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
            for (int i = 0; i < limit; i++)
            {
                NPC n = Main.npc[i];
                if (n == null || !n.active || !n.townNPC) continue;
                if (n.type == NPCID.TravellingMerchant || n.type == NPCID.SkeletonMerchant || n.type == NPCID.OldMan) continue;
                if (seenTypes.Add(n.type)) count++;
            }
            return count;
        }

        private static void EnsureMainFields()
        {
            if (mainFieldInit) return;
            mainFieldInit = true;
            try
            {
                BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
                mainMhField = typeof(Main).GetField("mH", flags);
                mainHidePvpField = typeof(Main).GetField("hidePVPAndTeamIcons", flags);
            }
            catch
            {
            }
        }

        private static int ReadVanillaMinimapOffset()
        {
            EnsureMainFields();
            try
            {
                if (mainMhField != null)
                {
                    return (int)mainMhField.GetValue(null);
                }
            }
            catch
            {
            }
            return (Main.mapEnabled && !Main.mapFullscreen && Main.mapStyle == 1) ? 256 : 0;
        }

        private static bool ReadVanillaHidePvpIcons()
        {
            EnsureMainFields();
            try
            {
                if (mainHidePvpField != null)
                {
                    return (bool)mainHidePvpField.GetValue(null);
                }
            }
            catch
            {
            }
            return false;
        }

        private static void DrawWorldDashedCircle(SpriteBatch batch, Texture2D pixel, Vector2 centerWorld, float radiusPx, Color color, int thickness, int segments, float gravity)
        {
            if (radiusPx <= 1f || segments < 12) return;
            float step = (float)(Math.PI * 2.0 / segments);
            for (int i = 0; i < segments; i += 2)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                Vector2 p0 = WorldToScreen(centerWorld.X + (float)Math.Cos(a0) * radiusPx, centerWorld.Y + (float)Math.Sin(a0) * radiusPx, gravity);
                Vector2 p1 = WorldToScreen(centerWorld.X + (float)Math.Cos(a1) * radiusPx, centerWorld.Y + (float)Math.Sin(a1) * radiusPx, gravity);
                Vector2 delta = p1 - p0;
                float len = delta.Length();
                if (len < 0.5f) continue;
                float rot = (float)Math.Atan2(delta.Y, delta.X);
                batch.Draw(pixel, p0, new Rectangle(0, 0, 1, 1), color, rot, new Vector2(0f, 0.5f), new Vector2(len, thickness), SpriteEffects.None, 0f);
            }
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
                if (font.MeasureString(text.Substring(0, mid) + "...").X * scale <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return text.Substring(0, Math.Max(1, lo)) + "...";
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
