using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.Text;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Two-part Quite Enough Recipes (QER) inspired crafting encyclopedia & persistent Top-Right Pin Checklist:
    //   1) Top-Right Pinned Checklist (docked cleanly below vanilla minimap, Alt+Drag / Alt+RightClick reset):
    //      Tracks up to 8 pinned items simultaneously during gameplay with live missing materials, craftable-now
    //      banners, Shimmer transmutation tips, and Main.ItemDropsDB best drop sources.
    //   2) Full QER Recipe Explorer window (652x446, native Chinese IME search, 8 category filters, 42-slot icon grid,
    //      and 4 bidirectional tabs: Craft Tree / How to Craft / Uses / Drops & Shimmer; Right-Click any icon to pin!).
    internal sealed class CraftTreeTrackerHud : ITextEditSession
    {
        private enum ExplorerTab : byte
        {
            CraftTree = 0,
            HowToCraft = 1,
            Uses = 2,
            DropsAndShimmer = 3
        }

        private enum HitKind : byte
        {
            None = 0,
            PinHeaderToggleFold = 1,
            PinHeaderOpenExplorer = 2,
            PinHeaderPinHover = 3,
            PinHeaderClose = 4,
            PinItemInspect = 5,
            PinItemFold = 6,
            PinItemUnpin = 7,
            ExplorerClose = 8,
            ExplorerSearchBox = 9,
            ExplorerSearchClear = 10,
            ExplorerInspectHover = 11,
            ExplorerCategory = 12,
            ExplorerGridItem = 13,
            ExplorerBack = 14,
            ExplorerTogglePin = 15,
            ExplorerTab = 16,
            ExplorerDetailItem = 17,
            ExplorerSearchChests = 18,
            PinLeafSearch = 19,
            ExplorerSearchMap = 20
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        // Top-right persistent pinned checklist geometry
        private const float PinPanelW = 292f;
        private const float PinPadX = 8f;
        private const float PinPadY = 6f;
        private const float PinHeaderH = 22f;
        private const float PinItemHeaderH = 22f;
        private const float PinRowH = 20f;
        private const int PinMaxVisibleRows = 12;

        // Full QER Recipe Explorer geometry
        private const float ExpW = 656f;
        private const float ExpH = 452f;
        private const float ExpPad = 12f;
        private const float ExpTitleH = 28f;
        private const float LeftPaneW = 252f;
        private const int GridCols = 6;
        private const int GridRows = 7;
        private const float GridCell = 36f;
        private const float GridGap = 3f;
        private const float DetailRowH = 24f;
        private const int DetailMaxRows = 11;
        private const float ScreenMargin = 8f;

        private static Color PinBg { get { return UiTheme.WinBg; } }
        private static Color PinBorder { get { return UiTheme.WinBorder; } }
        private static readonly Color WindowTint = new Color(235, 235, 235);
        private static readonly Color ContentTint = new Color(205, 205, 205);
        private static Color DividerColor { get { return UiTheme.Divider; } }
        private static Color TitleColor { get { return UiTheme.Gold; } }
        private static Color ReadyColor { get { return UiTheme.BtnOnText; } }
        private static Color MissingColor { get { return UiTheme.BtnOffText; } }
        private static readonly Color ShimmerColor = new Color(216, 164, 255);
        private static Color DropRateColor { get { return UiTheme.TopAccent; } }
        private static Color FallbackSourceColor { get { return UiTheme.Gold; } }
        private static Color MutedColor { get { return UiTheme.TextMuted; } }
        private static Color PillBg { get { return UiTheme.BtnIdleBg; } }
        private static Color PillActiveBg { get { return UiTheme.NavActiveBg; } }
        private static Color PillHoverBg { get { return UiTheme.BtnHoverBg; } }
        private static Color TooltipBg { get { return UiTheme.TooltipBg; } }
        private static Color TooltipBorder { get { return UiTheme.TooltipBorder; } }

        private static readonly CraftItemCategory[] FilterRow1 =
        {
            CraftItemCategory.Classic,
            CraftItemCategory.All,
            CraftItemCategory.Weapon,
            CraftItemCategory.Accessory
        };
        private static readonly CraftItemCategory[] FilterRow2 =
        {
            CraftItemCategory.Armor,
            CraftItemCategory.ToolPotion,
            CraftItemCategory.Material,
            CraftItemCategory.CraftableOnly
        };

        private readonly HostWeaponStats host;
        private readonly TextEditInput searchInput;
        private TextEditBuffer searchBuffer = new TextEditBuffer(string.Empty, true, 48, 192, "搜索关键词最多 48 字");
        private readonly List<HitTarget> pinHits = new List<HitTarget>(32);
        private readonly List<HitTarget> expHits = new List<HitTarget>(96);
        private readonly Dictionary<int, int> ownedBuffer = new Dictionary<int, int>(160);
        private readonly Dictionary<int, CraftTreePlan> cachedPinPlans = new Dictionary<int, CraftTreePlan>(8);
        private readonly HashSet<int> foldedPinItems = new HashSet<int>();
        private readonly List<int> filteredItemIds = new List<int>(256);
        private readonly List<int> inspectHistory = new List<int>(16);

        private bool explorerOpen;
        private bool searchFocused;
        private CraftItemCategory activeCategory = CraftItemCategory.Classic;
        private ExplorerTab activeTab = ExplorerTab.CraftTree;
        private string lastFilterQuery = null;
        private CraftItemCategory lastFilterCategory = (CraftItemCategory)255;
        private int lastFilterCatalogRevision = -1;
        private int gridScrollRow;
        private int detailScrollRow;
        private int pinScrollRow;
        private int pinTotalContentRows;
        private int detailTotalRows;
        private CraftTreePlan inspectedPlan;
        private int lastEvaluatedInspectId;
        private uint lastScanTick;
        private int liveHoverItemId;
        private int recentHoverItemId;
        private uint recentHoverTick;
        private const uint RecentHoverTtlTicks = 360u; // 6 seconds memory for clicking [+悬停] / [查悬停] buttons

        private bool pinCollapsed;
        private bool draggingPin;
        private bool draggingExp;
        private bool hasCustomExpPos;
        private float expCustomX;
        private float expCustomY;
        private Vector2 dragOffset;
        private F5Rect pinBounds;
        private F5Rect expBounds;
        private F5Rect gridAreaBounds;
        private F5Rect detailAreaBounds;

        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevMiddleDown;
        private bool prevEscDown;
        private int prevWheel;
        private bool leftTail;
        private bool rightTail;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private string toastText;
        private uint toastUntilTick;

        internal bool Visible { get { return explorerOpen || pinBounds.Width > 0f; } }
        internal bool ExplorerVisible { get { return explorerOpen; } }
        internal bool IsDragging { get { return draggingPin; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool OwnsTextToken { get { return searchInput.OwnsTextToken; } }

        internal bool IsItemNeededByPinnedCraft(int itemId)
        {
            if (itemId <= 0 || host == null) return false;
            int norm = CraftTreePlanner.NormalizeTargetItemId(itemId);
            List<int> pinnedIds = CraftPinListCodec.Parse(host.Preferences.Value.CraftTreePinnedIds);
            if (pinnedIds.Contains(norm)) return true;

            foreach (KeyValuePair<int, CraftTreePlan> kv in cachedPinPlans)
            {
                CraftTreePlan plan = kv.Value;
                if (plan == null) continue;
                for (int i = 0; i < plan.MissingLeaves.Count; i++)
                {
                    CraftMissingLeaf leaf = plan.MissingLeaves[i];
                    if (leaf != null && leaf.MissingCount > 0 &&
                        (leaf.ItemId == itemId || leaf.ItemId == norm || leaf.ShimmerSourceItemId == itemId))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // ITextEditSession implementation for native Chinese IME search box
        public TextEditBuffer Editor { get { return explorerOpen && searchFocused ? searchBuffer : null; } }
        public bool RequestFinish()
        {
            searchFocused = false;
            searchInput.Release(false);
            return true;
        }
        public void CancelEdit()
        {
            searchFocused = false;
            searchInput.Release(false);
        }
        public void PreserveUncommittedInput(TextEditBuffer editor) { }

        internal CraftTreeTrackerHud(HostWeaponStats host)
        {
            this.host = host;
            searchInput = new TextEditInput(this, new NotesClipboard(() => Main.instance.Window.Handle));
        }

        internal void BeforeInput(bool active)
        {
            searchInput.BeforeSample(active && explorerOpen && searchFocused);
        }

        internal void OpenExplorer(int? inspectItemId = null)
        {
            if (host != null && !host.CraftTreeEnabled)
            {
                host.SetCraftTreeEnabled(true);
            }
            if (inspectItemId.HasValue && inspectItemId.Value > 0 && host != null)
            {
                SelectInspectedItem(inspectItemId.Value, false);
                int norm = CraftTreePlanner.NormalizeTargetItemId(inspectItemId.Value);
                List<CraftRecipeSpec> directRecipes;
                if (!CraftTreeSharedData.Recipes.TryGetRecipes(norm, out directRecipes) || directRecipes.Count == 0)
                {
                    activeTab = ExplorerTab.DropsAndShimmer;
                }
            }
            explorerOpen = true;
            prevLeftDown = true;
            leftTail = true;
        }

        internal void CloseExplorer()
        {
            explorerOpen = false;
            searchFocused = false;
            searchInput.Release(false);
            draggingExp = false;
            expHits.Clear();
            expBounds = default(F5Rect);
        }

        internal void ToggleExplorerOrFeature()
        {
            if (host == null || !host.CanConfigure) return;
            if (!host.CraftTreeEnabled)
            {
                host.SetCraftTreeEnabled(true);
                explorerOpen = true;
                return;
            }
            if (explorerOpen)
            {
                CloseExplorer();
            }
            else
            {
                OpenExplorer();
            }
        }

        // Called every tick from HostWeaponStats.Update() even when the panel is closed,
        // so Main.HoverItem is always captured accurately for hotkeys and [查悬停]/[+悬停] buttons.
        internal void ObserveHoverTick()
        {
            Item hover = Main.HoverItem;
            if (hover != null && !hover.IsAir && hover.type > 0)
            {
                liveHoverItemId = hover.type;
                bool overOwnPanel = (explorerOpen && expBounds.Width > 0f && expBounds.Contains(lastMouseUiX, lastMouseUiY)) ||
                                    (pinBounds.Width > 0f && pinBounds.Contains(lastMouseUiX, lastMouseUiY));
                if (!overOwnPanel)
                {
                    recentHoverItemId = hover.type;
                    recentHoverTick = Main.GameUpdateCount;
                }
            }
            else
            {
                liveHoverItemId = 0;
            }
        }

        internal int ResolveHoveredItemIdForExternal(bool allowWorldLookup)
        {
            string unused;
            return ResolveHoveredItemId(allowWorldLookup, out unused);
        }

        internal void PinHoveredOrShowFeedback()
        {
            if (host == null || !host.CanConfigure) return;
            string sourceTag;
            int itemId = ResolveHoveredItemId(true, out sourceTag);
            if (itemId <= 0)
            {
                ShowToast("未检测到悬停物品（请打开背包悬停物品或对准地面物品/方块）");
                return;
            }
            bool pinnedNow = host.ToggleCraftTreePin(itemId);
            if (pinnedNow && !host.CraftTreeEnabled)
            {
                host.SetCraftTreeEnabled(true);
            }
            if (pinnedNow)
            {
                foldedPinItems.Remove(CraftTreePlanner.NormalizeTargetItemId(itemId));
                pinCollapsed = false;
                ShowToast("已钉到右上角(" + sourceTag + "): " + CraftTreeSharedData.GetItemName(itemId));
            }
            else
            {
                ShowToast("已取消钉选: " + CraftTreeSharedData.GetItemName(itemId));
            }
            lastScanTick = 0;
        }

        internal void Clear()
        {
            CloseExplorer();
            draggingPin = false;
            prevLeftDown = false;
            prevRightDown = false;
            prevEscDown = false;
            leftTail = false;
            rightTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            pinBounds = default(F5Rect);
            pinHits.Clear();
            cachedPinPlans.Clear();
            inspectedPlan = null;
            lastScanTick = 0;
            toastText = null;
        }

        internal void UpdateInteraction(bool canInteract, KeyboardState keyboardSample, bool sampleFocused)
        {
            searchInput.AfterSample(canInteract && explorerOpen && searchFocused, null, keyboardSample, sampleFocused);

            if (!canInteract || host == null || (!host.CraftTreeEnabled && !explorerOpen))
            {
                if (draggingPin)
                {
                    draggingPin = false;
                    host?.SaveCraftTreePosition(new WindowPosition((int)Math.Round(pinBounds.X), (int)Math.Round(pinBounds.Y)));
                }
                if (searchFocused)
                {
                    searchFocused = false;
                    searchInput.Release(false);
                }
                draggingExp = false;
                prevLeftDown = false;
                prevRightDown = false;
                prevMiddleDown = PlayerInput.MouseInfo.MiddleButton == ButtonState.Pressed;
                prevEscDown = false;
                leftTail = false;
                rightTail = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                ConsumeWheel = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            // Capture live Main.HoverItem right after vanilla Inventory draws (before ClearHoverItem on next frame)
            if (Main.HoverItem != null && !Main.HoverItem.IsAir && Main.HoverItem.type > 0)
            {
                liveHoverItemId = Main.HoverItem.type;
                bool overOwn = (explorerOpen && expBounds.Width > 0f && expBounds.Contains(lastMouseUiX, lastMouseUiY)) ||
                               (pinBounds.Width > 0f && pinBounds.Contains(lastMouseUiX, lastMouseUiY));
                if (!overOwn)
                {
                    recentHoverItemId = Main.HoverItem.type;
                    recentHoverTick = Main.GameUpdateCount;
                }
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            bool insideExp = explorerOpen && expBounds.Width > 0f && expBounds.Contains(mx, my);
            bool insidePin = pinBounds.Width > 0f && pinBounds.Contains(mx, my);
            bool insideAny = insideExp || insidePin;

            if (Main.HoverItem != null && !Main.HoverItem.IsAir && Main.HoverItem.type > 0 && !insideAny)
            {
                liveHoverItemId = Main.HoverItem.type;
                recentHoverItemId = Main.HoverItem.type;
                recentHoverTick = Main.GameUpdateCount;
            }

            bool escDown = Main.keyState.IsKeyDown(Keys.Escape) || keyboardSample.IsKeyDown(Keys.Escape);
            bool escPressed = escDown && !prevEscDown;
            prevEscDown = escDown;
            if (escPressed && explorerOpen && !searchFocused && !searchInput.HasComposition)
            {
                CloseExplorer();
                OwnsPointer = true;
                return;
            }

            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);
            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            bool middleJustPressed = middleDown && !prevMiddleDown;
            prevMiddleDown = middleDown;
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool rightPressed = rightDown && !prevRightDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;

            int wheel = mouse.ScrollWheelValue;
            int wheelDelta = wheel - prevWheel;
            prevWheel = wheel;
            ConsumeWheel = insideAny;

            if (insideExp)
            {
                if (gridAreaBounds.Contains(mx, my))
                {
                    int totalGridRows = (filteredItemIds.Count + GridCols - 1) / GridCols;
                    int maxGridScroll = Math.Max(0, totalGridRows - GridRows);
                    if (maxGridScroll > 0 && wheelDelta != 0)
                    {
                        gridScrollRow = Math.Max(0, Math.Min(maxGridScroll, gridScrollRow + (wheelDelta > 0 ? -1 : 1)));
                    }
                }
                else if (detailAreaBounds.Contains(mx, my))
                {
                    int maxDetailScroll = Math.Max(0, detailTotalRows - DetailMaxRows);
                    if (maxDetailScroll > 0 && wheelDelta != 0)
                    {
                        detailScrollRow = Math.Max(0, Math.Min(maxDetailScroll, detailScrollRow + (wheelDelta > 0 ? -1 : 1)));
                    }
                }
            }
            else if (insidePin)
            {
                int maxPinScroll = Math.Max(0, pinTotalContentRows - PinMaxVisibleRows);
                if (maxPinScroll > 0 && wheelDelta != 0)
                {
                    pinScrollRow = Math.Max(0, Math.Min(maxPinScroll, pinScrollRow + (wheelDelta > 0 ? -1 : 1)));
                }
            }

            bool dragHold = middleDown || (altDown && leftDown);
            bool dragStart = middleJustPressed || (altDown && leftPressed);

            // Active dragging handlers
            if (draggingExp)
            {
                if (!leftDown && !middleDown)
                {
                    draggingExp = false;
                }
                else
                {
                    hasCustomExpPos = true;
                    expCustomX = Clamp(mx - dragOffset.X, ScreenMargin, Math.Max(ScreenMargin, uiW - expBounds.Width - ScreenMargin));
                    expCustomY = Clamp(my - dragOffset.Y, ScreenMargin, Math.Max(ScreenMargin, uiH - expBounds.Height - ScreenMargin));
                }
                ConsumeLeft = leftDown;
                OwnsPointer = true;
                return;
            }

            if (draggingPin)
            {
                if (!dragHold)
                {
                    draggingPin = false;
                    host.SaveCraftTreePosition(new WindowPosition((int)Math.Round(pinBounds.X), (int)Math.Round(pinBounds.Y)));
                }
                else
                {
                    float nx = Clamp(mx - dragOffset.X, ScreenMargin, Math.Max(ScreenMargin, uiW - pinBounds.Width - ScreenMargin));
                    float ny = Clamp(my - dragOffset.Y, ScreenMargin, Math.Max(ScreenMargin, uiH - pinBounds.Height - ScreenMargin));
                    host.SetDraftCraftTreePosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
                ConsumeLeft = leftDown;
                OwnsPointer = true;
                return;
            }

            // Alt+RightClick on pinned checklist resets it back to top-right below minimap
            if (insidePin && !insideExp && rightPressed && altDown)
            {
                host.ResetCraftTreePosition();
                rightTail = true;
                ConsumeRight = true;
                OwnsPointer = true;
                return;
            }

            // Start drag on Explorer (middle or Alt+left) or Pin panel (middle or Alt+left ONLY, matching legacy HUD convention)
            if (insideExp && dragStart)
            {
                CancelEdit();
                draggingExp = true;
                dragOffset = new Vector2(mx - expBounds.X, my - expBounds.Y);
                ConsumeLeft = leftDown;
                OwnsPointer = true;
                return;
            }
            if (insidePin && !insideExp && dragStart)
            {
                draggingPin = true;
                dragOffset = new Vector2(mx - pinBounds.X, my - pinBounds.Y);
                ConsumeLeft = leftDown;
                OwnsPointer = true;
                return;
            }

            // Left / Right click dispatch
            if (leftPressed)
            {
                bool clickedSearchBox = false;
                if (insideExp)
                {
                    leftTail = true;
                    HitTarget hit;
                    if (FindHit(expHits, mx, my, out hit))
                    {
                        if (hit.Kind == HitKind.ExplorerSearchBox)
                        {
                            clickedSearchBox = true;
                            searchFocused = true;
                            searchInput.PrepareEditor();
                            searchInput.BeforeSample(true);
                        }
                        else
                        {
                            if (hit.Kind == HitKind.ExplorerSearchClear && searchFocused) clickedSearchBox = true;
                            HandleLeftClick(hit);
                        }
                    }
                    else if (my >= expBounds.Y && my <= expBounds.Y + ExpTitleH + 4f)
                    {
                        draggingExp = true;
                        dragOffset = new Vector2(mx - expBounds.X, my - expBounds.Y);
                    }
                }
                else if (insidePin)
                {
                    leftTail = true;
                    HitTarget hit;
                    if (FindHit(pinHits, mx, my, out hit))
                    {
                        HandleLeftClick(hit);
                    }
                }

                if (!clickedSearchBox && searchFocused)
                {
                    searchFocused = false;
                    searchInput.Release(false);
                }
            }
            else if (rightPressed)
            {
                if (insideExp)
                {
                    rightTail = true;
                    HitTarget hit;
                    if (FindHit(expHits, mx, my, out hit))
                    {
                        // Right-click any icon in the QER grid or detail rows -> instant pin/unpin to Top-Right!
                        if (hit.Kind == HitKind.ExplorerGridItem || hit.Kind == HitKind.ExplorerDetailItem)
                        {
                            TogglePinWithFeedback(hit.Arg);
                        }
                    }
                }
                else if (insidePin && !altDown)
                {
                    rightTail = true;
                    HitTarget hit;
                    if (FindHit(pinHits, mx, my, out hit))
                    {
                        if (hit.Kind == HitKind.PinItemInspect || hit.Kind == HitKind.PinLeafSearch)
                        {
                            host.ChestSearchHud.SearchItem(hit.Arg);
                        }
                    }
                }
            }

            if (!leftDown) leftTail = false;
            if (!rightDown) rightTail = false;

            ConsumeLeft = leftTail || (insideAny && leftDown);
            ConsumeRight = rightTail || ((insideExp || insidePin) && rightDown);
            OwnsPointer = insideAny || leftTail || rightTail || draggingPin || draggingExp || searchFocused;
        }

        private void HandleLeftClick(HitTarget hit)
        {
            if (host == null) return;
            switch (hit.Kind)
            {
                case HitKind.PinHeaderToggleFold:
                    pinCollapsed = !pinCollapsed;
                    break;
                case HitKind.PinHeaderOpenExplorer:
                    if (explorerOpen) CloseExplorer();
                    else OpenExplorer();
                    break;
                case HitKind.PinHeaderPinHover:
                    PinHoveredOrShowFeedback();
                    break;
                case HitKind.PinHeaderClose:
                    CloseExplorer();
                    host.SetCraftTreeEnabled(false);
                    break;
                case HitKind.PinItemInspect:
                    OpenExplorer(hit.Arg);
                    break;
                case HitKind.PinItemFold:
                    if (!foldedPinItems.Add(hit.Arg)) foldedPinItems.Remove(hit.Arg);
                    break;
                case HitKind.PinItemUnpin:
                    host.RemoveCraftTreePin(hit.Arg);
                    lastScanTick = 0;
                    break;
                case HitKind.ExplorerClose:
                    CloseExplorer();
                    break;
                case HitKind.ExplorerSearchClear:
                    // Mutate existing buffer in place so TextEditInput keeps its bound editor reference & IME lease.
                    searchBuffer.SelectAll();
                    searchBuffer.DeleteSelection();
                    gridScrollRow = 0;
                    break;
                case HitKind.ExplorerInspectHover:
                    string inspectSource;
                    int hv = ResolveHoveredItemId(false, out inspectSource);
                    if (hv > 0)
                    {
                        SelectInspectedItem(hv, true);
                        ShowToast("已定位(" + inspectSource + "): " + CraftTreeSharedData.GetItemName(hv));
                    }
                    else
                    {
                        ShowToast("未检测到悬停物品（请先打开背包悬停物品，或拿起物品在光标上）");
                    }
                    break;
                case HitKind.ExplorerCategory:
                    activeCategory = (CraftItemCategory)hit.Arg;
                    gridScrollRow = 0;
                    break;
                case HitKind.ExplorerGridItem:
                    SelectInspectedItem(hit.Arg, true);
                    break;
                case HitKind.ExplorerBack:
                    if (inspectHistory.Count > 0)
                    {
                        int prevId = inspectHistory[inspectHistory.Count - 1];
                        inspectHistory.RemoveAt(inspectHistory.Count - 1);
                        SelectInspectedItem(prevId, false);
                    }
                    break;
                case HitKind.ExplorerTogglePin:
                    TogglePinWithFeedback(hit.Arg);
                    break;
                case HitKind.ExplorerSearchChests:
                    host.ChestSearchHud.SearchItem(hit.Arg);
                    CloseExplorer();
                    break;
                case HitKind.ExplorerSearchMap:
                    // Release IME/text token BEFORE handing off to upstream MapSearchSession.FromItem,
                    // which requires Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText.
                    searchFocused = false;
                    searchInput.Release(false);
                    if (host.SearchMap == null || !host.SearchMap(hit.Arg))
                    {
                        ShowToast("大地图定位暂不可用（请先进入世界且地图已就绪）");
                    }
                    break;
                case HitKind.PinLeafSearch:
                    OpenExplorer(hit.Arg);
                    break;
                case HitKind.ExplorerTab:
                    activeTab = (ExplorerTab)hit.Arg;
                    detailScrollRow = 0;
                    break;
                case HitKind.ExplorerDetailItem:
                    SelectInspectedItem(hit.Arg, true);
                    break;
            }
        }

        internal void TogglePinWithFeedback(int itemId)
        {
            if (host == null || itemId <= 0) return;
            bool pinned = host.ToggleCraftTreePin(itemId);
            if (pinned)
            {
                foldedPinItems.Remove(CraftTreePlanner.NormalizeTargetItemId(itemId));
                pinCollapsed = false;
                ShowToast("★ 已钉到右上角: " + CraftTreeSharedData.GetItemName(itemId));
            }
            else
            {
                ShowToast("已从右上角移除: " + CraftTreeSharedData.GetItemName(itemId));
            }
            lastScanTick = 0;
        }

        private void SelectInspectedItem(int itemId, bool pushHistory)
        {
            if (host == null || itemId <= 0) return;
            int norm = CraftTreePlanner.NormalizeTargetItemId(itemId);
            int cur = CraftTreePlanner.NormalizeTargetItemId(host.Preferences.Value.CraftTreeTargetItemId);
            if (pushHistory && cur > 0 && cur != norm)
            {
                if (inspectHistory.Count >= 20) inspectHistory.RemoveAt(0);
                inspectHistory.Add(cur);
            }
            host.SetCraftTreeTargetItemId(norm);
            detailScrollRow = 0;
            lastEvaluatedInspectId = 0;
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || (!host.CraftTreeEnabled && !explorerOpen))
            {
                pinBounds = default(F5Rect);
                expBounds = default(F5Rect);
                return;
            }

            if (Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                pinBounds = default(F5Rect);
                expBounds = default(F5Rect);
                return;
            }

            Player player = Main.LocalPlayer;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            Texture2D skin = TextureAssets.InventoryBack != null ? TextureAssets.InventoryBack.Value : null;
            if (player == null || !player.active || font == null || pixel == null || skin == null)
            {
                pinBounds = default(F5Rect);
                expBounds = default(F5Rect);
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            CraftTreeSharedData.EnsureRecipeCatalogLoaded();
            CraftTreeSharedData.PumpDropDatabaseIndexSlice();
            if (explorerOpen)
            {
                CraftTreeSharedData.PumpItemCatalogSlice();
            }

            WeaponStatsPreferences prefs = host.Preferences.Value;
            List<int> pinnedIds = CraftPinListCodec.Parse(prefs.CraftTreePinnedIds);
            int inspectId = CraftTreePlanner.NormalizeTargetItemId(prefs.CraftTreeTargetItemId);

            uint now = Main.GameUpdateCount;
            bool needRefresh = (now - lastScanTick) >= 18u || lastScanTick == 0;
            if (needRefresh)
            {
                CraftTreeSharedData.ScanOwnedItems(player, ownedBuffer);
                cachedPinPlans.Clear();
                for (int i = 0; i < pinnedIds.Count; i++)
                {
                    cachedPinPlans[pinnedIds[i]] = CraftTreePlanner.Evaluate(pinnedIds[i], CraftTreeSharedData.Recipes, ownedBuffer);
                }
                inspectedPlan = CraftTreePlanner.Evaluate(inspectId, CraftTreeSharedData.Recipes, ownedBuffer);
                lastEvaluatedInspectId = inspectId;
                lastScanTick = now;
            }
            else if (inspectedPlan == null || lastEvaluatedInspectId != inspectId)
            {
                inspectedPlan = CraftTreePlanner.Evaluate(inspectId, CraftTreeSharedData.Recipes, ownedBuffer);
                lastEvaluatedInspectId = inspectId;
            }

            // Capture live Main.HoverItem right after vanilla Inventory draws (before ClearHoverItem on next frame)
            if (Main.HoverItem != null && !Main.HoverItem.IsAir && Main.HoverItem.type > 0)
            {
                liveHoverItemId = Main.HoverItem.type;
                bool overOwn = (explorerOpen && expBounds.Width > 0f && expBounds.Contains(lastMouseUiX, lastMouseUiY)) ||
                               (pinBounds.Width > 0f && pinBounds.Contains(lastMouseUiX, lastMouseUiY));
                if (!overOwn)
                {
                    recentHoverItemId = Main.HoverItem.type;
                    recentHoverTick = Main.GameUpdateCount;
                }
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            // 1. Always render Top-Right Pinned Checklist when feature is enabled (even when Explorer is closed!)
            if (host.CraftTreeEnabled)
            {
                DrawTopRightPinChecklist(batch, pixel, font, pinnedIds, uiW, uiH, now);
            }
            else
            {
                pinBounds = default(F5Rect);
                pinHits.Clear();
            }

            // 2. Render QER Full Recipe Explorer modal when open
            if (explorerOpen)
            {
                DrawQerExplorer(batch, pixel, skin, font, pinnedIds, inspectId, uiW, uiH, now);
            }
            else
            {
                expBounds = default(F5Rect);
                expHits.Clear();
            }
        }

        // ==================== VIEW A: TOP-RIGHT PERSISTENT PINNED CHECKLIST ====================

        private void DrawTopRightPinChecklist(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            List<int> pinnedIds,
            float uiW,
            float uiH,
            uint now)
        {
            pinHits.Clear();

            // Build flattened virtual rows for clean scrolling across multiple pinned items
            var rows = new List<PinRenderRow>(24);
            if (!pinCollapsed)
            {
                for (int i = 0; i < pinnedIds.Count; i++)
                {
                    int pid = pinnedIds[i];
                    CraftTreePlan plan;
                    if (!cachedPinPlans.TryGetValue(pid, out plan) || plan == null)
                    {
                        plan = CraftTreePlanner.Evaluate(pid, CraftTreeSharedData.Recipes, ownedBuffer);
                        cachedPinPlans[pid] = plan;
                    }
                    bool itemFolded = foldedPinItems.Contains(pid);
                    rows.Add(new PinRenderRow { Kind = 1, ItemId = pid, Plan = plan, Folded = itemFolded });
                    if (itemFolded) continue;

                    if (plan.CraftableSteps.Count > 0)
                    {
                        rows.Add(new PinRenderRow { Kind = 2, ItemId = pid, Plan = plan });
                    }
                    if (plan.MissingLeaves.Count == 0)
                    {
                        rows.Add(new PinRenderRow { Kind = 4, ItemId = pid, Plan = plan });
                    }
                    else
                    {
                        for (int m = 0; m < plan.MissingLeaves.Count; m++)
                        {
                            rows.Add(new PinRenderRow { Kind = 3, ItemId = plan.MissingLeaves[m].ItemId, Leaf = plan.MissingLeaves[m] });
                        }
                    }
                }
            }

            pinTotalContentRows = rows.Count;
            int maxPinScroll = Math.Max(0, pinTotalContentRows - PinMaxVisibleRows);
            if (pinScrollRow > maxPinScroll) pinScrollRow = maxPinScroll;
            int visibleRows = pinCollapsed ? 0 : (pinnedIds.Count == 0 ? 1 : Math.Min(PinMaxVisibleRows, rows.Count));

            bool showToast = !explorerOpen && !string.IsNullOrEmpty(toastText) && now < toastUntilTick;
            float panelH = PinPadY * 2f + PinHeaderH;
            if (!pinCollapsed)
            {
                panelH += 5f + visibleRows * PinRowH + 4f;
                if (showToast) panelH += 16f;
            }

            WindowPosition saved = host.CurrentCraftTreePosition;
            int minimapBottom = CraftTreeSharedData.ReadVanillaMinimapOffset();
            float defaultX = uiW - PinPanelW - 12f;
            float defaultY = Math.Max(48f, minimapBottom + 18f);
            float x = saved != null ? saved.X : defaultX;
            float y = saved != null ? saved.Y : defaultY;
            x = Clamp(x, ScreenMargin, Math.Max(ScreenMargin, uiW - PinPanelW - ScreenMargin));
            y = Clamp(y, ScreenMargin, Math.Max(ScreenMargin, uiH - panelH - ScreenMargin));

            pinBounds = new F5Rect(x, y, PinPanelW, panelH);
            DrawTranslucentFrame(batch, pixel, (int)x, (int)y, (int)PinPanelW, (int)panelH, PinBg, PinBorder);

            float innerX = x + PinPadX;
            float innerW = PinPanelW - PinPadX * 2f;
            float curY = y + PinPadY;

            // Header bar: ★ 合成清单 (N) + [+悬停] [百科] [-/+] [×]
            string headerTitle = pinnedIds.Count > 0
                ? ("★ 合成清单 (" + pinnedIds.Count.ToString(CultureInfo.InvariantCulture) + ")")
                : "★ 合成清单";
            DrawText(batch, font, headerTitle, innerX, curY + 2f, TitleColor, 0.65f);

            float bx = innerX + innerW - 18f;
            DrawSmallPill(batch, pixel, font, new F5Rect(bx, curY + 1f, 18f, 19f), "×", false, pinHits, HitKind.PinHeaderClose, 0);
            bx -= 21f;
            DrawSmallPill(batch, pixel, font, new F5Rect(bx, curY + 1f, 18f, 19f), pinCollapsed ? "+" : "-", false, pinHits, HitKind.PinHeaderToggleFold, 0);
            bx -= 41f;
            DrawSmallPill(batch, pixel, font, new F5Rect(bx, curY + 1f, 38f, 19f), "百科", explorerOpen, pinHits, HitKind.PinHeaderOpenExplorer, 0);
            bx -= 49f;
            DrawSmallPill(batch, pixel, font, new F5Rect(bx, curY + 1f, 46f, 19f), "+悬停", false, pinHits, HitKind.PinHeaderPinHover, 0);

            if (pinCollapsed) return;

            curY += PinHeaderH + 2f;
            batch.Draw(pixel, new Rectangle((int)innerX, (int)curY, (int)innerW, 1), new Rectangle(0, 0, 1, 1), DividerColor);
            curY += 3f;

            if (showToast)
            {
                DrawText(batch, font, TrimToWidth(font, toastText, 0.54f, innerW), innerX + 2f, curY, TitleColor, 0.54f);
                curY += 16f;
            }

            if (pinnedIds.Count == 0)
            {
                DrawText(batch, font, "暂无钉选 · 点[百科]搜索或[+悬停]钉住物品", innerX + 2f, curY + 2f, MutedColor, 0.55f);
                return;
            }

            CraftMissingLeaf hoveredLeaf = null;
            float hoveredRowY = 0f;

            for (int r = 0; r < visibleRows; r++)
            {
                int idx = pinScrollRow + r;
                if (idx >= rows.Count) break;
                PinRenderRow row = rows[idx];

                if (row.Kind == 1)
                {
                    // Pinned item header row
                    UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(innerX, curY, innerW, PinRowH - 1f), UiTheme.RowBg, UiTheme.RowBorder, topAccent: false, chamfered: false);
                    bool itemDone = row.Plan.IsCompleted || row.Plan.MissingLeaves.Count == 0;
                    UiTheme.Fill(batch, pixel, innerX + 1f, curY + 2f, 2f, PinRowH - 5f, itemDone ? UiTheme.StatusOnBar : UiTheme.TopAccent);
                    CraftTreeSharedData.DrawItemSprite(batch, row.ItemId, innerX + 4f, curY + 1f, 17f);

                    var inspectRect = new F5Rect(innerX, curY, innerW - 40f, PinRowH - 1f);
                    pinHits.Add(new HitTarget { Rect = inspectRect, Kind = HitKind.PinItemInspect, Arg = row.ItemId });

                    string name = TrimToWidth(font, CraftTreeSharedData.GetItemName(row.ItemId), 0.59f, innerW - 116f);
                    DrawText(batch, font, name, innerX + 21f, curY + 2f, inspectRect.Contains(lastMouseUiX, lastMouseUiY) ? TitleColor : Color.White, 0.59f);

                    string statusTxt = row.Plan.IsCompleted
                        ? "✓已有"
                        : (row.Plan.MissingLeaves.Count == 0
                            ? "✓可合"
                            : (row.Plan.CompletedLeaves.ToString(CultureInfo.InvariantCulture) + "/" + row.Plan.TotalLeaves.ToString(CultureInfo.InvariantCulture)));
                    Color statusCol = (row.Plan.IsCompleted || row.Plan.MissingLeaves.Count == 0) ? ReadyColor : DropRateColor;
                    Vector2 sSz = font.MeasureString(statusTxt) * 0.54f;
                    DrawText(batch, font, statusTxt, innerX + innerW - 42f - sSz.X, curY + 3f, statusCol, 0.54f);

                    DrawSmallPill(batch, pixel, font, new F5Rect(innerX + innerW - 38f, curY + 1f, 17f, 17f), row.Folded ? "▸" : "▾", false, pinHits, HitKind.PinItemFold, row.ItemId);
                    DrawSmallPill(batch, pixel, font, new F5Rect(innerX + innerW - 19f, curY + 1f, 17f, 17f), "×", false, pinHits, HitKind.PinItemUnpin, row.ItemId);
                }
                else if (row.Kind == 2)
                {
                    // Craftable-now sub-banner
                    var names = new List<string>(2);
                    int lim = Math.Min(row.Plan.CraftableSteps.Count, 2);
                    for (int k = 0; k < lim; k++) names.Add(CraftTreeSharedData.GetItemName(row.Plan.CraftableSteps[k].OutputItemId));
                    string msg = "▸ 可合成: " + string.Join(" · ", names.ToArray());
                    DrawText(batch, font, TrimToWidth(font, msg, 0.54f, innerW - 8f), innerX + 8f, curY + 2f, ReadyColor, 0.54f);
                }
                else if (row.Kind == 4)
                {
                    string doneTxt = row.Plan.IsCompleted ? "  已持有该物品" : "  底层材料齐全，可前往制作站合成";
                    DrawText(batch, font, doneTxt, innerX + 6f, curY + 2f, ReadyColor, 0.54f);
                }
                else if (row.Kind == 3 && row.Leaf != null)
                {
                    CraftMissingLeaf leaf = row.Leaf;
                    var rowRect = new F5Rect(innerX + 4f, curY, innerW - 8f, PinRowH - 1f);
                    pinHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.PinLeafSearch, Arg = leaf.ItemId });
                    bool hot = !explorerOpen && rowRect.Contains(lastMouseUiX, lastMouseUiY);
                    if (hot)
                    {
                        batch.Draw(pixel, new Rectangle((int)rowRect.X, (int)rowRect.Y, (int)rowRect.Width, (int)rowRect.Height), new Rectangle(0, 0, 1, 1), Color.White * 0.10f);
                        hoveredLeaf = leaf;
                        hoveredRowY = curY;
                    }
                    pinHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.PinItemInspect, Arg = leaf.ItemId });

                    CraftTreeSharedData.DrawItemSprite(batch, leaf.ItemId, innerX + 8f, curY + 1f, 16f);
                    string matTxt = CraftTreeSharedData.GetItemName(leaf.ItemId) + " " +
                                    leaf.OwnedCount.ToString(CultureInfo.InvariantCulture) + "/" +
                                    leaf.RequiredCount.ToString(CultureInfo.InvariantCulture);
                    DrawText(batch, font, TrimToWidth(font, matTxt, 0.54f, 132f), innerX + 26f, curY + 2f, new Color(235, 240, 250), 0.54f);

                    Color srcCol;
                    string src = CraftTreeSharedData.BuildSourceSummary(leaf, out srcCol);
                    string trimmedSrc = TrimToWidth(font, src, 0.51f, innerW - 166f);
                    Vector2 srcSz = font.MeasureString(trimmedSrc) * 0.51f;
                    DrawText(batch, font, trimmedSrc, innerX + innerW - 6f - srcSz.X, curY + 3f, srcCol, 0.51f);
                }

                curY += PinRowH;
            }

            // Scrollbar thumb for pinned checklist
            if (pinTotalContentRows > PinMaxVisibleRows)
            {
                float listTop = y + PinPadY + PinHeaderH + 5f + (showToast ? 16f : 0f);
                float trackH = visibleRows * PinRowH;
                float thumbH = Math.Max(14f, trackH * ((float)PinMaxVisibleRows / pinTotalContentRows));
                float thumbY = listTop + (trackH - thumbH) * ((float)pinScrollRow / Math.Max(1, maxPinScroll));
                batch.Draw(pixel, new Rectangle((int)(x + PinPanelW - 4f), (int)thumbY, 2, (int)thumbH), new Rectangle(0, 0, 1, 1), DropRateColor * 0.85f);
            }

            if (hoveredLeaf != null && !explorerOpen)
            {
                DrawLeafTooltip(batch, pixel, font, hoveredLeaf, x, hoveredRowY, uiW, uiH);
            }
        }

        // ==================== VIEW B: QER FULL RECIPE EXPLORER ====================

        private void DrawQerExplorer(
            SpriteBatch batch,
            Texture2D pixel,
            Texture2D skin,
            DynamicSpriteFont font,
            List<int> pinnedIds,
            int inspectId,
            float uiW,
            float uiH,
            uint now)
        {
            expHits.Clear();

            float x = hasCustomExpPos ? expCustomX : (uiW - ExpW) * 0.5f;
            float y = hasCustomExpPos ? expCustomY : (uiH - ExpH) * 0.5f;
            x = Clamp(x, ScreenMargin, Math.Max(ScreenMargin, uiW - ExpW - ScreenMargin));
            y = Clamp(y, ScreenMargin, Math.Max(ScreenMargin, uiH - ExpH - ScreenMargin));

            expBounds = new F5Rect(x, y, ExpW, ExpH);
            UiSurface.Panel(batch, pixel, expBounds, skin, WindowTint, true);

            // Title bar
            DrawText(batch, font, "合成百科与配方浏览器 (QER)", x + ExpPad, y + 7f, TitleColor, 0.78f);
            if (!string.IsNullOrEmpty(toastText) && now < toastUntilTick)
            {
                DrawText(batch, font, TrimToWidth(font, toastText, 0.60f, 220f), x + 240f, y + 9f, ReadyColor, 0.60f);
            }
            else if (!CraftTreeSharedData.ItemCatalogReady)
            {
                DrawText(batch, font, "正在索引全物品图鉴...", x + 240f, y + 9f, MutedColor, 0.60f);
            }

            DrawSmallPill(batch, pixel, font, new F5Rect(x + ExpW - ExpPad - 118f, y + 5f, 60f, 22f), "查悬停", false, expHits, HitKind.ExplorerInspectHover, 0);
            DrawSmallPill(batch, pixel, font, new F5Rect(x + ExpW - ExpPad - 52f, y + 5f, 52f, 22f), "关闭", false, expHits, HitKind.ExplorerClose, 0);

            float bodyY = y + ExpTitleH + 4f;
            batch.Draw(pixel, new Rectangle((int)(x + ExpPad), (int)bodyY, (int)(ExpW - ExpPad * 2f), 1), new Rectangle(0, 0, 1, 1), DividerColor);
            bodyY += 7f;
            float bodyH = y + ExpH - bodyY - ExpPad;

            // --- LEFT PANE: Search + Categories + All-Items Icon Grid ---
            var leftRect = new F5Rect(x + ExpPad, bodyY, LeftPaneW, bodyH);
            UiSurface.Panel(batch, pixel, leftRect, skin, ContentTint);

            float lx = leftRect.X + 8f;
            float lw = leftRect.Width - 16f;
            float ly = leftRect.Y + 8f;

            // Search box (native IME via TextEditInput + SetIMEPanelAnchor + Pinyin search)
            var searchRect = new F5Rect(lx, ly, lw - 24f, 24f);
            expHits.Add(new HitTarget { Rect = searchRect, Kind = HitKind.ExplorerSearchBox, Arg = 0 });
            Color sBorder = searchFocused ? UiTheme.TopAccent : (searchRect.Contains(lastMouseUiX, lastMouseUiY) ? UiTheme.BtnHoverBorder : UiTheme.FieldBorder);
            UiTheme.DrawGlassPanel(batch, pixel, searchRect, UiTheme.FieldBg, sBorder, topAccent: false, chamfered: true);

            string qText = searchBuffer.Text ?? string.Empty;
            string comp = searchFocused ? (searchInput.Composition ?? string.Empty) : string.Empty;
            string displaySearch = qText + comp;
            const float searchScale = 0.60f;
            float textPadX = 6f;
            float maxTextW = searchRect.Width - 12f;
            if (string.IsNullOrEmpty(displaySearch) && !searchFocused)
            {
                DrawText(batch, font, "搜索物品名 / 拼音 / #ID...", searchRect.X + textPadX, searchRect.Y + 4f, MutedColor * 0.78f, 0.56f);
            }
            else
            {
                int caretIdx = Math.Max(0, Math.Min(qText.Length, searchBuffer.Caret));
                string beforeCaret = qText.Substring(0, caretIdx);
                string afterCaret = qText.Substring(caretIdx);
                string combined = beforeCaret + comp + afterCaret;
                int caretVisualPos = beforeCaret.Length + comp.Length;

                // Scroll view horizontally so the caret + active IME composition stay visible inside the box
                string visibleBefore = beforeCaret;
                string visibleComp = comp;
                string visibleAfter = afterCaret;
                if (font.MeasureString(combined).X * searchScale > maxTextW)
                {
                    string upToCaret = beforeCaret + comp;
                    string trimmedHead = TrimFromRight(font, upToCaret, searchScale, maxTextW - 4f);
                    if (comp.Length > 0 && trimmedHead.EndsWith(comp, StringComparison.Ordinal))
                    {
                        visibleBefore = trimmedHead.Substring(0, trimmedHead.Length - comp.Length);
                        visibleComp = comp;
                    }
                    else
                    {
                        visibleBefore = trimmedHead;
                        visibleComp = string.Empty;
                    }
                    visibleAfter = string.Empty;
                }

                float tx = searchRect.X + textPadX;
                float ty = searchRect.Y + 4f;
                float beforeW = visibleBefore.Length > 0 ? font.MeasureString(visibleBefore).X * searchScale : 0f;
                float compW = visibleComp.Length > 0 ? font.MeasureString(visibleComp).X * searchScale : 0f;

                // Selection highlight (e.g. Ctrl+A or Shift+Arrow)
                if (searchFocused && searchBuffer.HasSelection && string.IsNullOrEmpty(comp))
                {
                    float totalSelW = Math.Min(maxTextW, font.MeasureString(visibleBefore + visibleAfter).X * searchScale);
                    if (totalSelW > 1f)
                    {
                        batch.Draw(pixel, new Rectangle((int)tx, (int)(searchRect.Y + 3f), (int)Math.Ceiling(totalSelW), (int)(searchRect.Height - 6f)),
                            new Rectangle(0, 0, 1, 1), new Color(70, 108, 168, 190));
                    }
                }

                if (visibleBefore.Length > 0)
                {
                    DrawText(batch, font, visibleBefore, tx, ty, Color.White, searchScale);
                }
                if (visibleComp.Length > 0)
                {
                    batch.Draw(pixel, new Rectangle((int)(tx + beforeW), (int)(searchRect.Y + 3f), (int)Math.Ceiling(compW + 2f), (int)(searchRect.Height - 6f)),
                        new Rectangle(0, 0, 1, 1), new Color(54, 48, 22, 210));
                    DrawText(batch, font, visibleComp, tx + beforeW, ty, new Color(255, 224, 118), searchScale);
                }
                if (visibleAfter.Length > 0)
                {
                    string fitAfter = TrimToWidth(font, visibleAfter, searchScale, Math.Max(0f, maxTextW - beforeW - compW));
                    if (fitAfter.Length > 0)
                    {
                        DrawText(batch, font, fitAfter, tx + beforeW + compW, ty, Color.White, searchScale);
                    }
                }

                float caretX = Math.Min(searchRect.Right - 4f, tx + beforeW + compW);
                if (searchFocused && ((now / 24u) % 2u == 0u))
                {
                    batch.Draw(pixel, new Rectangle((int)caretX, (int)(searchRect.Y + 4f), 1, (int)(searchRect.Height - 8f)),
                        new Rectangle(0, 0, 1, 1), Color.White);
                }

                // Anchor Terraria's native Windows IME candidate panel right below the search box caret.
                // Vanilla DrawIMEPanel subtracts 32 logical units from the anchor Y coordinate.
                if (searchFocused && (searchInput.HasCurrentEditorLease || caretVisualPos >= 0))
                {
                    Main.instance.SetIMEPanelAnchor(new Vector2(caretX, searchRect.Bottom + 32f), 0f);
                }
            }
            DrawSmallPill(batch, pixel, font, new F5Rect(searchRect.Right + 3f, ly, 21f, 24f), "×", false, expHits, HitKind.ExplorerSearchClear, 0);
            ly += 29f;

            // Category filter pills (2 rows of 4)
            DrawFilterRow(batch, pixel, font, lx, ly, lw, FilterRow1);
            ly += 23f;
            DrawFilterRow(batch, pixel, font, lx, ly, lw, FilterRow2);
            ly += 26f;

            // Rebuild filtered item list only when query / category / catalog revision changes
            EnsureFilteredItems(qText);

            // Scrollable 6x7 icon grid
            float gridH = GridRows * (GridCell + GridGap) - GridGap;
            gridAreaBounds = new F5Rect(lx, ly, lw, gridH);
            int totalGridRows = (filteredItemIds.Count + GridCols - 1) / GridCols;
            int maxGridScroll = Math.Max(0, totalGridRows - GridRows);
            if (gridScrollRow > maxGridScroll) gridScrollRow = maxGridScroll;

            int hoveredGridItemId = 0;
            for (int r = 0; r < GridRows; r++)
            {
                for (int c = 0; c < GridCols; c++)
                {
                    int idx = (gridScrollRow + r) * GridCols + c;
                    if (idx >= filteredItemIds.Count) break;
                    int itemId = filteredItemIds[idx];
                    float cx = lx + c * (GridCell + GridGap);
                    float cy = ly + r * (GridCell + GridGap);
                    var cellRect = new F5Rect(cx, cy, GridCell, GridCell);
                    bool selected = itemId == inspectId;
                    bool hot = cellRect.Contains(lastMouseUiX, lastMouseUiY);
                    bool pinned = pinnedIds.Contains(itemId);
                    bool owned = CraftTreeSharedData.CountOwned(ownedBuffer, itemId) > 0;

                    Color cellBg = selected
                        ? new Color(68, 102, 176, 236)
                        : (hot ? new Color(46, 66, 122, 230) : new Color(22, 32, 64, 216));
                    batch.Draw(pixel, new Rectangle((int)cx, (int)cy, (int)GridCell, (int)GridCell), new Rectangle(0, 0, 1, 1), cellBg);
                    DrawBorder(batch, pixel, cellRect, selected ? TitleColor : (pinned ? TitleColor * 0.75f : Color.White * 0.22f));

                    CraftTreeSharedData.DrawItemSprite(batch, itemId, cx + 4f, cy + 4f, GridCell - 8f);

                    if (pinned)
                    {
                        DrawText(batch, font, "★", cx + 1f, cy - 1f, TitleColor, 0.44f);
                    }
                    if (owned)
                    {
                        batch.Draw(pixel, new Rectangle((int)(cx + GridCell - 6f), (int)(cy + GridCell - 6f), 4, 4), new Rectangle(0, 0, 1, 1), ReadyColor);
                    }

                    expHits.Add(new HitTarget { Rect = cellRect, Kind = HitKind.ExplorerGridItem, Arg = itemId });
                    if (hot) hoveredGridItemId = itemId;
                }
            }

            if (totalGridRows > GridRows)
            {
                float thumbH = Math.Max(16f, gridH * ((float)GridRows / totalGridRows));
                float thumbY = ly + (gridH - thumbH) * ((float)gridScrollRow / Math.Max(1, maxGridScroll));
                batch.Draw(pixel, new Rectangle((int)(lx + lw - 3f), (int)thumbY, 2, (int)thumbH), new Rectangle(0, 0, 1, 1), DropRateColor * 0.85f);
            }

            float gridFooterY = ly + gridH + 5f;
            string gridHint = "共 " + filteredItemIds.Count.ToString(CultureInfo.InvariantCulture) + " 项 · 左键查看 / 右键钉到右上角";
            DrawText(batch, font, TrimToWidth(font, gridHint, 0.50f, lw), lx, gridFooterY, MutedColor * 0.92f, 0.50f);

            // --- RIGHT PANE: Selected Item Header + 4 QER Tabs + Detail Viewport ---
            float rightX = leftRect.Right + 10f;
            float rightW = x + ExpW - ExpPad - rightX;
            var rightRect = new F5Rect(rightX, bodyY, rightW, bodyH);
            UiSurface.Panel(batch, pixel, rightRect, skin, ContentTint);

            float rx = rightRect.X + 9f;
            float rw = rightRect.Width - 18f;
            float ry = rightRect.Y + 8f;

            // Selected item header
            CraftTreeSharedData.DrawItemSprite(batch, inspectId, rx, ry + 1f, 28f);
            int ownedInspected = CraftTreeSharedData.CountOwned(ownedBuffer, inspectId);

            bool isPinned = pinnedIds.Contains(inspectId);
            bool canMapLocate = host.CanSearchMap != null && host.CanSearchMap(inspectId);
            float pinBtnW = 74f;
            float findBtnW = 56f;
            float mapBtnW = 48f;
            float backBtnW = 38f;
            float rightCursor = rx + rw;

            rightCursor -= pinBtnW;
            DrawSmallPill(batch, pixel, font, new F5Rect(rightCursor, ry + 3f, pinBtnW, 24f), isPinned ? "★ 已钉" : "★ 钉右上", isPinned, expHits, HitKind.ExplorerTogglePin, inspectId);

            rightCursor -= (findBtnW + 4f);
            DrawSmallPill(batch, pixel, font, new F5Rect(rightCursor, ry + 3f, findBtnW, 24f), "箱内寻物", false, expHits, HitKind.ExplorerSearchChests, inspectId);

            if (canMapLocate)
            {
                rightCursor -= (mapBtnW + 4f);
                DrawSmallPill(batch, pixel, font, new F5Rect(rightCursor, ry + 3f, mapBtnW, 24f), "大地图", false, expHits, HitKind.ExplorerSearchMap, inspectId);
            }
            if (inspectHistory.Count > 0)
            {
                rightCursor -= (backBtnW + 4f);
                DrawSmallPill(batch, pixel, font, new F5Rect(rightCursor, ry + 3f, backBtnW, 24f), "←返回", false, expHits, HitKind.ExplorerBack, 0);
            }

            float titleMaxW = Math.Max(48f, rightCursor - (rx + 33f) - 6f);
            string itemTitle = TrimToWidth(font, CraftTreeSharedData.GetItemName(inspectId), 0.72f, titleMaxW);
            DrawText(batch, font, itemTitle, rx + 33f, ry, TitleColor, 0.72f);
            DrawText(batch, font, "ID #" + inspectId.ToString(CultureInfo.InvariantCulture) + " · 仓库已有 " + ownedInspected.ToString(CultureInfo.InvariantCulture), rx + 33f, ry + 17f, ownedInspected > 0 ? ReadyColor : MutedColor, 0.54f);
            ry += 35f;

            // 4 QER Tabs
            List<CraftRecipeSpec> directRecipes;
            int recipeCnt = CraftTreeSharedData.Recipes.TryGetRecipes(inspectId, out directRecipes) ? directRecipes.Count : 0;
            List<CraftRecipeSpec> usesRecipes;
            int usesCnt = CraftTreeSharedData.Recipes.TryGetUses(inspectId, out usesRecipes) ? usesRecipes.Count : 0;
            List<CraftDropSourceInfo> itemDrops;
            int dropCnt = CraftTreeSharedData.TryGetDrops(inspectId, out itemDrops) ? itemDrops.Count : 0;
            string inspectShopVendor;
            string inspectShopPrice;
            bool hasInspectShop = CraftTreeSharedData.TryGetNpcShopSource(inspectId, out inspectShopVendor, out inspectShopPrice);
            List<CraftContainerSourceInfo> inspectContainers;
            int containerCnt = CraftTreeSharedData.TryGetContainerSources(inspectId, out inspectContainers) ? inspectContainers.Count : 0;
            List<CraftFishingSourceInfo> inspectFishing;
            int fishingCnt = CraftTreeSharedData.TryGetFishingSources(inspectId, out inspectFishing) ? inspectFishing.Count : 0;
            List<CraftShimmerLinkInfo> inspectShimIn;
            int shimInCnt = CraftTreeSharedData.TryGetShimmerIncoming(inspectId, out inspectShimIn) ? inspectShimIn.Count : 0;
            List<CraftShimmerLinkInfo> inspectShimOut;
            int shimOutCnt = CraftTreeSharedData.TryGetShimmerOutgoing(inspectId, out inspectShimOut) ? inspectShimOut.Count : 0;
            string inspectCurated;
            bool hasInspectCurated = CraftTreeSharedData.TryGetCuratedHint(inspectId, out inspectCurated) &&
                                     (!hasInspectShop || (inspectCurated.IndexOf("商店", StringComparison.Ordinal) < 0 &&
                                                          inspectCurated.IndexOf("旅商", StringComparison.Ordinal) < 0));
            int sourceCnt = dropCnt + (hasInspectShop ? 1 : 0) + containerCnt + fishingCnt + shimInCnt + shimOutCnt + (hasInspectCurated ? 1 : 0);

            float tabGap = 4f;
            float tabW = (rw - tabGap * 3f) / 4f;
            DrawSmallPill(batch, pixel, font, new F5Rect(rx, ry, tabW, 22f), "合成路线", activeTab == ExplorerTab.CraftTree, expHits, HitKind.ExplorerTab, (int)ExplorerTab.CraftTree);
            DrawSmallPill(batch, pixel, font, new F5Rect(rx + (tabW + tabGap), ry, tabW, 22f), "怎么合成(" + recipeCnt.ToString(CultureInfo.InvariantCulture) + ")", activeTab == ExplorerTab.HowToCraft, expHits, HitKind.ExplorerTab, (int)ExplorerTab.HowToCraft);
            DrawSmallPill(batch, pixel, font, new F5Rect(rx + (tabW + tabGap) * 2f, ry, tabW, 22f), "能做什么(" + usesCnt.ToString(CultureInfo.InvariantCulture) + ")", activeTab == ExplorerTab.Uses, expHits, HitKind.ExplorerTab, (int)ExplorerTab.Uses);
            DrawSmallPill(batch, pixel, font, new F5Rect(rx + (tabW + tabGap) * 3f, ry, tabW, 22f), "来源/微光(" + sourceCnt.ToString(CultureInfo.InvariantCulture) + ")", activeTab == ExplorerTab.DropsAndShimmer, expHits, HitKind.ExplorerTab, (int)ExplorerTab.DropsAndShimmer);
            ry += 27f;

            float detailH = rightRect.Bottom - ry - 8f;
            detailAreaBounds = new F5Rect(rx, ry, rw, detailH);
            batch.Draw(pixel, new Rectangle((int)rx, (int)ry, (int)rw, (int)detailH), new Rectangle(0, 0, 1, 1), new Color(16, 22, 46, 178));
            DrawBorder(batch, pixel, detailAreaBounds, Color.White * 0.18f);

            CraftMissingLeaf hoveredDetailLeaf = null;
            float hoveredDetailY = 0f;

            switch (activeTab)
            {
                case ExplorerTab.CraftTree:
                    DrawTabCraftTree(batch, pixel, font, inspectedPlan, rx + 6f, ry + 5f, rw - 12f, out hoveredDetailLeaf, out hoveredDetailY);
                    break;
                case ExplorerTab.HowToCraft:
                    DrawTabHowToCraft(batch, pixel, font, directRecipes, rx + 6f, ry + 5f, rw - 12f);
                    break;
                case ExplorerTab.Uses:
                    DrawTabUses(batch, pixel, font, usesRecipes, rx + 6f, ry + 5f, rw - 12f);
                    break;
                case ExplorerTab.DropsAndShimmer:
                    DrawTabDropsAndShimmer(batch, pixel, font, inspectId, itemDrops, rx + 6f, ry + 5f, rw - 12f);
                    break;
            }

            if (detailTotalRows > DetailMaxRows)
            {
                int maxDet = Math.Max(1, detailTotalRows - DetailMaxRows);
                float thumbH = Math.Max(16f, (detailH - 8f) * ((float)DetailMaxRows / detailTotalRows));
                float thumbY = ry + 4f + (detailH - 8f - thumbH) * ((float)Math.Min(detailScrollRow, maxDet) / maxDet);
                batch.Draw(pixel, new Rectangle((int)(rx + rw - 4f), (int)thumbY, 2, (int)thumbH), new Rectangle(0, 0, 1, 1), DropRateColor * 0.85f);
            }

            if (hoveredDetailLeaf != null)
            {
                DrawLeafTooltip(batch, pixel, font, hoveredDetailLeaf, x, hoveredDetailY, uiW, uiH);
            }
            else if (hoveredGridItemId > 0)
            {
                DrawSimpleItemTooltip(batch, pixel, font, hoveredGridItemId, pinnedIds.Contains(hoveredGridItemId), uiW, uiH);
            }
        }

        private void DrawTabCraftTree(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            CraftTreePlan plan,
            float x,
            float y,
            float w,
            out CraftMissingLeaf hoveredLeaf,
            out float hoveredY)
        {
            hoveredLeaf = null;
            hoveredY = 0f;
            if (plan == null)
            {
                detailTotalRows = 0;
                return;
            }

            float curY = y;
            string progLine = plan.IsCompleted
                ? "✓ 已持有目标物品!"
                : ("进度: " + plan.CompletedLeaves.ToString(CultureInfo.InvariantCulture) + "/" +
                   plan.TotalLeaves.ToString(CultureInfo.InvariantCulture) + " (" +
                   plan.ProgressPercent.ToString(CultureInfo.InvariantCulture) + "%) · 缺口 " +
                   plan.MissingLeaves.Count.ToString(CultureInfo.InvariantCulture) + " 种底层材料");
            DrawText(batch, font, TrimToWidth(font, progLine, 0.58f, w), x, curY, plan.IsCompleted ? ReadyColor : TitleColor, 0.58f);
            curY += 19f;

            if (plan.CraftableSteps.Count > 0)
            {
                var names = new List<string>(3);
                int lim = Math.Min(plan.CraftableSteps.Count, 3);
                for (int i = 0; i < lim; i++)
                {
                    CraftableNowStep s = plan.CraftableSteps[i];
                    names.Add(CraftTreeSharedData.GetItemName(s.OutputItemId) + "(" + CraftTreeSharedData.ResolveStationName(s.RequiredTileId) + ")");
                }
                batch.Draw(pixel, new Rectangle((int)x, (int)curY, (int)w, 19), new Rectangle(0, 0, 1, 1), new Color(24, 64, 46, 210));
                DrawText(batch, font, TrimToWidth(font, "可立即合成: " + string.Join(" · ", names.ToArray()), 0.55f, w - 8f), x + 4f, curY + 2f, ReadyColor, 0.55f);
                curY += 22f;
            }

            detailTotalRows = plan.MissingLeaves.Count;
            if (detailTotalRows == 0)
            {
                DrawText(batch, font, plan.IsCompleted ? "该物品已在仓库中。" : "全部底层材料已齐，可直接合成！", x + 2f, curY + 4f, ReadyColor, 0.60f);
                return;
            }

            int maxRowsHere = plan.CraftableSteps.Count > 0 ? DetailMaxRows - 2 : DetailMaxRows - 1;
            int maxScroll = Math.Max(0, detailTotalRows - maxRowsHere);
            if (detailScrollRow > maxScroll) detailScrollRow = maxScroll;

            for (int r = 0; r < maxRowsHere; r++)
            {
                int idx = detailScrollRow + r;
                if (idx >= detailTotalRows) break;
                CraftMissingLeaf leaf = plan.MissingLeaves[idx];
                var rowRect = new F5Rect(x, curY, w - 4f, DetailRowH - 1f);
                bool hot = rowRect.Contains(lastMouseUiX, lastMouseUiY);
                if (hot)
                {
                    batch.Draw(pixel, new Rectangle((int)rowRect.X, (int)rowRect.Y, (int)rowRect.Width, (int)rowRect.Height), new Rectangle(0, 0, 1, 1), Color.White * 0.10f);
                    hoveredLeaf = leaf;
                    hoveredY = curY;
                }
                expHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.ExplorerDetailItem, Arg = leaf.ItemId });

                CraftTreeSharedData.DrawItemSprite(batch, leaf.ItemId, x + 2f, curY + 2f, 18f);
                string label = CraftTreeSharedData.GetItemName(leaf.ItemId) + " " +
                               leaf.OwnedCount.ToString(CultureInfo.InvariantCulture) + "/" +
                               leaf.RequiredCount.ToString(CultureInfo.InvariantCulture);
                DrawText(batch, font, TrimToWidth(font, label, 0.58f, 152f), x + 24f, curY + 3f, Color.White, 0.58f);

                Color srcCol;
                string src = CraftTreeSharedData.BuildSourceSummary(leaf, out srcCol);
                string trimmedSrc = TrimToWidth(font, src, 0.54f, w - 186f);
                Vector2 srcSz = font.MeasureString(trimmedSrc) * 0.54f;
                DrawText(batch, font, trimmedSrc, x + w - 8f - srcSz.X, curY + 4f, srcCol, 0.54f);
                curY += DetailRowH;
            }
        }

        private void DrawTabHowToCraft(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            List<CraftRecipeSpec> recipes,
            float x,
            float y,
            float w)
        {
            if (recipes == null || recipes.Count == 0)
            {
                detailTotalRows = 0;
                DrawText(batch, font, "该物品无直接合成配方，请切换「来源/微光」查看获取来源。", x + 2f, y + 6f, MutedColor, 0.58f);
                return;
            }

            // Flatten each recipe into header + ingredient rows
            var rows = new List<RecipeLineRow>(24);
            for (int i = 0; i < recipes.Count; i++)
            {
                CraftRecipeSpec r = recipes[i];
                rows.Add(new RecipeLineRow { IsHeader = true, RecipeIndex = i + 1, Recipe = r });
                for (int j = 0; j < r.Ingredients.Count; j++)
                {
                    rows.Add(new RecipeLineRow { IsHeader = false, Ingredient = r.Ingredients[j] });
                }
            }

            detailTotalRows = rows.Count;
            int maxScroll = Math.Max(0, detailTotalRows - DetailMaxRows);
            if (detailScrollRow > maxScroll) detailScrollRow = maxScroll;

            float curY = y;
            for (int r = 0; r < DetailMaxRows; r++)
            {
                int idx = detailScrollRow + r;
                if (idx >= rows.Count) break;
                RecipeLineRow line = rows[idx];
                if (line.IsHeader)
                {
                    batch.Draw(pixel, new Rectangle((int)x, (int)curY, (int)w - 4, (int)DetailRowH - 2), new Rectangle(0, 0, 1, 1), new Color(34, 48, 92, 180));
                    string hdr = "配方 #" + line.RecipeIndex.ToString(CultureInfo.InvariantCulture) +
                                 (line.Recipe.OutputStack > 1 ? (" (产出×" + line.Recipe.OutputStack.ToString(CultureInfo.InvariantCulture) + ")") : string.Empty) +
                                 " · " + CraftTreeSharedData.FormatRecipeConditions(line.Recipe);
                    DrawText(batch, font, TrimToWidth(font, hdr, 0.56f, w - 12f), x + 4f, curY + 3f, TitleColor, 0.56f);
                }
                else
                {
                    CraftIngredientSpec ing = line.Ingredient;
                    var rowRect = new F5Rect(x, curY, w - 4f, DetailRowH - 1f);
                    if (rowRect.Contains(lastMouseUiX, lastMouseUiY))
                    {
                        batch.Draw(pixel, new Rectangle((int)rowRect.X, (int)rowRect.Y, (int)rowRect.Width, (int)rowRect.Height), new Rectangle(0, 0, 1, 1), Color.White * 0.10f);
                    }
                    expHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.ExplorerDetailItem, Arg = ing.ItemId });

                    int have = CraftTreeSharedData.CountOwned(ownedBuffer, ing.ItemId, ing.AcceptedItemIds);
                    bool enough = have >= ing.Count;
                    CraftTreeSharedData.DrawItemSprite(batch, ing.ItemId, x + 8f, curY + 2f, 18f);
                    string name = CraftTreeSharedData.GetItemName(ing.ItemId) + (ing.AcceptedItemIds != null ? " (同类通用)" : string.Empty);
                    DrawText(batch, font, TrimToWidth(font, name, 0.58f, w - 108f), x + 30f, curY + 3f, Color.White, 0.58f);

                    string cntTxt = have.ToString(CultureInfo.InvariantCulture) + "/" + ing.Count.ToString(CultureInfo.InvariantCulture);
                    Vector2 cSz = font.MeasureString(cntTxt) * 0.58f;
                    DrawText(batch, font, cntTxt, x + w - 10f - cSz.X, curY + 3f, enough ? ReadyColor : MissingColor, 0.58f);
                }
                curY += DetailRowH;
            }
        }

        private void DrawTabUses(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            List<CraftRecipeSpec> uses,
            float x,
            float y,
            float w)
        {
            if (uses == null || uses.Count == 0)
            {
                detailTotalRows = 0;
                DrawText(batch, font, "该物品当前没有作为合成材料的后续配方。", x + 2f, y + 6f, MutedColor, 0.58f);
                return;
            }

            detailTotalRows = uses.Count;
            int maxScroll = Math.Max(0, detailTotalRows - DetailMaxRows);
            if (detailScrollRow > maxScroll) detailScrollRow = maxScroll;

            float curY = y;
            for (int r = 0; r < DetailMaxRows; r++)
            {
                int idx = detailScrollRow + r;
                if (idx >= uses.Count) break;
                CraftRecipeSpec rec = uses[idx];
                var rowRect = new F5Rect(x, curY, w - 4f, DetailRowH - 1f);
                if (rowRect.Contains(lastMouseUiX, lastMouseUiY))
                {
                    batch.Draw(pixel, new Rectangle((int)rowRect.X, (int)rowRect.Y, (int)rowRect.Width, (int)rowRect.Height), new Rectangle(0, 0, 1, 1), Color.White * 0.10f);
                }
                expHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.ExplorerDetailItem, Arg = rec.OutputItemId });

                CraftTreeSharedData.DrawItemSprite(batch, rec.OutputItemId, x + 2f, curY + 2f, 18f);
                string outName = CraftTreeSharedData.GetItemName(rec.OutputItemId);
                DrawText(batch, font, TrimToWidth(font, outName, 0.58f, 160f), x + 24f, curY + 3f, Color.White, 0.58f);

                string cond = CraftTreeSharedData.ResolveStationName(rec.RequiredTileId) + " · " + rec.Ingredients.Count.ToString(CultureInfo.InvariantCulture) + "料";
                Vector2 cSz = font.MeasureString(cond) * 0.53f;
                DrawText(batch, font, cond, x + w - 10f - cSz.X, curY + 4f, MutedColor, 0.53f);
                curY += DetailRowH;
            }
        }

        private void DrawTabDropsAndShimmer(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            int itemId,
            List<CraftDropSourceInfo> drops,
            float x,
            float y,
            float w)
        {
            var lines = new List<DropDetailLine>(16);
            Color specialSeedCol = new Color(255, 190, 108);
            Color containerCol = new Color(172, 236, 178);
            Color fishingCol = new Color(122, 222, 255);

            // 1. NPC vendor purchase source
            string shopVendor;
            string shopPrice;
            string shopCond;
            bool isSpecialSeedShop;
            bool hasShop = CraftTreeSharedData.TryGetNpcShopSource(itemId, out shopVendor, out shopPrice, out shopCond, out isSpecialSeedShop);
            if (hasShop)
            {
                string prefix = isSpecialSeedShop ? "NPC 出售 [特殊种子]: " : "NPC 出售: ";
                string shopLine = prefix + shopVendor + (string.IsNullOrEmpty(shopPrice) ? string.Empty : (" (" + shopPrice + ")"));
                if (!string.IsNullOrEmpty(shopCond))
                {
                    shopLine += " — " + shopCond;
                }
                lines.Add(new DropDetailLine { Text = shopLine, Color = isSpecialSeedShop ? specialSeedCol : FallbackSourceColor });
            }

            // 2. Shimmer incoming (direct transform / moon-phase / customShimmerResults -> this item)
            List<CraftShimmerLinkInfo> shimIn;
            if (CraftTreeSharedData.TryGetShimmerIncoming(itemId, out shimIn))
            {
                for (int i = 0; i < shimIn.Count; i++)
                {
                    CraftShimmerLinkInfo s = shimIn[i];
                    string srcName = CraftTreeSharedData.GetItemName(s.ItemId);
                    string condSuffix = string.IsNullOrEmpty(s.ConditionText) ? string.Empty : (" [" + s.ConditionText + "]");
                    string text;
                    if (s.IsDecraft)
                    {
                        string qty = FormatShimmerStackRange(s.OutputMin, s.OutputMax);
                        text = "✦ 微光拆解获得: 拆解 [" + srcName + "] → ×" + qty + condSuffix;
                    }
                    else
                    {
                        text = "✦ 微光获得: 将 [" + srcName + "] 投入微光" + condSuffix;
                    }
                    lines.Add(new DropDetailLine
                    {
                        Text = text,
                        Color = ShimmerColor,
                        LinkItemId = s.ItemId
                    });
                }
            }

            // 3. Shimmer outgoing (direct transform / moon-phase OR decrafting results of this item)
            List<CraftShimmerLinkInfo> shimOut;
            if (CraftTreeSharedData.TryGetShimmerOutgoing(itemId, out shimOut))
            {
                for (int i = 0; i < shimOut.Count; i++)
                {
                    CraftShimmerLinkInfo s = shimOut[i];
                    string dstName = CraftTreeSharedData.GetItemName(s.ItemId);
                    string condSuffix = string.IsNullOrEmpty(s.ConditionText) ? string.Empty : (" [" + s.ConditionText + "]");
                    string text;
                    if (s.IsDecraft)
                    {
                        string inPrefix = s.InputCount > 1 ? ("(每×" + s.InputCount.ToString(CultureInfo.InvariantCulture) + ") ") : string.Empty;
                        string qty = FormatShimmerStackRange(s.OutputMin, s.OutputMax);
                        text = "✦ 微光拆解: " + inPrefix + "→ [" + dstName + "] ×" + qty + condSuffix;
                    }
                    else
                    {
                        text = "✦ 投入微光: 转化为 [" + dstName + "]" + condSuffix;
                    }
                    lines.Add(new DropDetailLine
                    {
                        Text = text,
                        Color = ShimmerColor,
                        LinkItemId = s.ItemId
                    });
                }
            }

            // 4. Container / Treasure Bag / Fishing Crate / Lock Box / Extractinator sources (clickable!)
            List<CraftContainerSourceInfo> containers;
            if (CraftTreeSharedData.TryGetContainerSources(itemId, out containers))
            {
                for (int i = 0; i < containers.Count; i++)
                {
                    CraftContainerSourceInfo c = containers[i];
                    string containerName = CraftTreeSharedData.GetItemName(c.SourceItemId);
                    string condSuffix = string.IsNullOrEmpty(c.ConditionText) ? string.Empty : (" [" + c.ConditionText + "]");
                    string notePart = string.IsNullOrEmpty(c.Note) ? string.Empty : (" — " + c.Note);
                    string prefix = c.IsSpecialSeedOnly ? "开启容器 [特殊种子]: [" : "开启容器: [";
                    lines.Add(new DropDetailLine
                    {
                        Text = prefix + containerName + "]" + notePart + condSuffix,
                        Color = c.IsSpecialSeedOnly ? specialSeedCol : containerCol,
                        LinkItemId = c.SourceItemId
                    });
                }
            }

            // 5. Vanilla Fishing sources (runtime GameContentFishDropPopulator rules)
            List<CraftFishingSourceInfo> fishing;
            if (CraftTreeSharedData.TryGetFishingSources(itemId, out fishing))
            {
                for (int i = 0; i < fishing.Count; i++)
                {
                    CraftFishingSourceInfo f = fishing[i];
                    string prefix = f.IsSpecialSeedOnly ? "钓鱼 [特殊种子]: " : "钓鱼: ";
                    lines.Add(new DropDetailLine
                    {
                        Text = prefix + f.ConditionText,
                        Color = f.IsSpecialSeedOnly ? specialSeedCol : fishingCol
                    });
                }
            }

            // 6. Curated world chest / special obtain hint
            string curated;
            if (CraftTreeSharedData.TryGetCuratedHint(itemId, out curated))
            {
                if (!hasShop || (curated.IndexOf("商店", StringComparison.Ordinal) < 0 && curated.IndexOf("旅商", StringComparison.Ordinal) < 0))
                {
                    lines.Add(new DropDetailLine { Text = "常规获取: " + curated, Color = FallbackSourceColor });
                }
            }

            // 7. NPC / Global drop rules (includes negative NetID variants)
            if (drops != null && drops.Count > 0)
            {
                for (int i = 0; i < drops.Count; i++)
                {
                    CraftDropSourceInfo d = drops[i];
                    string condSuffix = string.IsNullOrEmpty(d.ConditionText) ? string.Empty : (" [" + d.ConditionText + "]");
                    string label = d.IsSpecialSeedOnly
                        ? ("掉落#" + (i + 1).ToString(CultureInfo.InvariantCulture) + " [特殊种子]: " + d.NpcName + " — " + CraftTreeSharedData.FormatRatePercent(d.DropRate) + condSuffix)
                        : ("掉落#" + (i + 1).ToString(CultureInfo.InvariantCulture) + ": " + d.NpcName + " — " + CraftTreeSharedData.FormatRatePercent(d.DropRate) + condSuffix);
                    lines.Add(new DropDetailLine
                    {
                        Text = label,
                        Color = d.IsSpecialSeedOnly ? specialSeedCol : DropRateColor
                    });
                }
            }
            else if (lines.Count == 0)
            {
                lines.Add(new DropDetailLine
                {
                    Text = CraftTreeSharedData.DropIndexReady
                        ? "无直接掉落/开袋/钓鱼/微光记录（可能来自世界生成宝箱、采集或合成）。"
                        : "正在索引原版掉落库 Main.ItemDropsDB...",
                    Color = MutedColor
                });
            }

            detailTotalRows = lines.Count;
            int maxScroll = Math.Max(0, detailTotalRows - DetailMaxRows);
            if (detailScrollRow > maxScroll) detailScrollRow = maxScroll;

            float curY = y;
            for (int r = 0; r < DetailMaxRows; r++)
            {
                int idx = detailScrollRow + r;
                if (idx >= lines.Count) break;
                DropDetailLine ln = lines[idx];
                var rowRect = new F5Rect(x, curY, w - 4f, DetailRowH - 1f);
                if (ln.LinkItemId > 0)
                {
                    if (rowRect.Contains(lastMouseUiX, lastMouseUiY))
                    {
                        batch.Draw(pixel, new Rectangle((int)rowRect.X, (int)rowRect.Y, (int)rowRect.Width, (int)rowRect.Height), new Rectangle(0, 0, 1, 1), Color.White * 0.10f);
                    }
                    expHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.ExplorerDetailItem, Arg = ln.LinkItemId });
                    CraftTreeSharedData.DrawItemSprite(batch, ln.LinkItemId, x + 2f, curY + 2f, 18f);
                    DrawText(batch, font, TrimToWidth(font, ln.Text, 0.56f, w - 30f), x + 24f, curY + 3f, ln.Color, 0.56f);
                }
                else
                {
                    DrawText(batch, font, TrimToWidth(font, ln.Text, 0.57f, w - 8f), x + 4f, curY + 3f, ln.Color, 0.57f);
                }
                curY += DetailRowH;
            }
        }

        private static string FormatShimmerStackRange(int min, int max)
        {
            if (min < 0) min = 0;
            if (max < min) max = min;
            if (min == max) return max.ToString(CultureInfo.InvariantCulture);
            return min.ToString(CultureInfo.InvariantCulture) + "~" + max.ToString(CultureInfo.InvariantCulture);
        }

        private void DrawFilterRow(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float x, float y, float w, CraftItemCategory[] cats)
        {
            float gap = 3f;
            float btnW = (w - gap * (cats.Length - 1)) / cats.Length;
            for (int i = 0; i < cats.Length; i++)
            {
                CraftItemCategory cat = cats[i];
                var rect = new F5Rect(x + i * (btnW + gap), y, btnW, 20f);
                DrawSmallPill(batch, pixel, font, rect, GetCategoryLabel(cat), activeCategory == cat, expHits, HitKind.ExplorerCategory, (int)cat);
            }
        }

        private void EnsureFilteredItems(string rawQuery)
        {
            string query = (rawQuery ?? string.Empty).Trim();
            int rev = CraftTreeSharedData.ItemCatalogRevision;
            if (string.Equals(query, lastFilterQuery, StringComparison.Ordinal) &&
                activeCategory == lastFilterCategory &&
                rev == lastFilterCatalogRevision)
            {
                return;
            }

            lastFilterQuery = query;
            lastFilterCategory = activeCategory;
            lastFilterCatalogRevision = rev;
            filteredItemIds.Clear();

            // Classic preset view when query is empty and Classic tab is active
            if (activeCategory == CraftItemCategory.Classic && query.Length == 0)
            {
                for (int i = 0; i < CraftTreePlanner.Presets.Length; i++)
                {
                    filteredItemIds.Add(CraftTreePlanner.Presets[i].ItemId);
                }
                return;
            }

            int exactIdQuery = 0;
            if (query.Length > 0)
            {
                string numStr = query.StartsWith("#", StringComparison.Ordinal) ? query.Substring(1) : query;
                int parsed;
                if (int.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                {
                    exactIdQuery = parsed;
                }
            }
            string lowerQuery = query.ToLowerInvariant();
            string pinyinQuery = ChinesePinyinHelper.NormalizePinyinQuery(lowerQuery);
            bool hasQuery = lowerQuery.Length > 0;
            bool hasPinyinQuery = pinyinQuery.Length > 0;

            IReadOnlyList<CraftCatalogItemEntry> all = CraftTreeSharedData.AllItems;
            for (int i = 0; i < all.Count; i++)
            {
                CraftCatalogItemEntry e = all[i];
                if (!hasQuery)
                {
                    if (activeCategory == CraftItemCategory.CraftableOnly)
                    {
                        if (!e.HasRecipe) continue;
                    }
                    else if (activeCategory != CraftItemCategory.All && activeCategory != CraftItemCategory.Classic)
                    {
                        if (e.PrimaryCategory != activeCategory) continue;
                    }
                }
                else
                {
                    bool match = (exactIdQuery > 0 && e.ItemId == exactIdQuery) ||
                                 (e.NameLower != null && e.NameLower.IndexOf(lowerQuery, StringComparison.Ordinal) >= 0) ||
                                 (hasPinyinQuery && e.NamePinyinFull != null && e.NamePinyinFull.IndexOf(pinyinQuery, StringComparison.Ordinal) >= 0) ||
                                 (hasPinyinQuery && e.NamePinyinInitials != null && e.NamePinyinInitials.IndexOf(pinyinQuery, StringComparison.Ordinal) >= 0);
                    if (!match) continue;
                    if (activeCategory == CraftItemCategory.CraftableOnly && !e.HasRecipe) continue;
                    if (activeCategory != CraftItemCategory.All && activeCategory != CraftItemCategory.Classic &&
                        activeCategory != CraftItemCategory.CraftableOnly && e.PrimaryCategory != activeCategory)
                    {
                        continue;
                    }
                }
                filteredItemIds.Add(e.ItemId);
            }
        }

        private void DrawSimpleItemTooltip(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, int itemId, bool pinned, float uiW, float uiH)
        {
            string l1 = CraftTreeSharedData.GetItemName(itemId) + " (#" + itemId.ToString(CultureInfo.InvariantCulture) + ")";
            string l2 = "左键查看配方 · 右键" + (pinned ? "取消钉选" : "钉到右上角");
            const float sc = 0.56f;
            float w = Math.Max(font.MeasureString(l1).X, font.MeasureString(l2).X) * sc + 14f;
            int boxW = (int)Math.Ceiling(w);
            int boxH = 36;
            float tx = Clamp(lastMouseUiX + 14f, ScreenMargin, Math.Max(ScreenMargin, uiW - boxW - ScreenMargin));
            float ty = Clamp(lastMouseUiY + 14f, ScreenMargin, Math.Max(ScreenMargin, uiH - boxH - ScreenMargin));
            DrawTranslucentFrame(batch, pixel, (int)tx, (int)ty, boxW, boxH, TooltipBg, TooltipBorder);
            DrawText(batch, font, l1, tx + 7f, ty + 4f, TitleColor, sc);
            DrawText(batch, font, l2, tx + 7f, ty + 19f, MutedColor, sc * 0.94f);
        }

        private void DrawLeafTooltip(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            CraftMissingLeaf leaf,
            float panelX,
            float rowY,
            float uiW,
            float uiH)
        {
            var lines = new List<string>(6);
            lines.Add(CraftTreeSharedData.GetItemName(leaf.ItemId) + "  (已有 " +
                      leaf.OwnedCount.ToString(CultureInfo.InvariantCulture) + " / 需要 " +
                      leaf.RequiredCount.ToString(CultureInfo.InvariantCulture) + ")");

            if (leaf.ParentItemIds.Count > 0)
            {
                var parents = new List<string>(3);
                int pLim = Math.Min(leaf.ParentItemIds.Count, 3);
                for (int i = 0; i < pLim; i++) parents.Add(CraftTreeSharedData.GetItemName(leaf.ParentItemIds[i]));
                lines.Add("用于合成: " + string.Join(" / ", parents.ToArray()));
            }

            if (leaf.ShimmerSourceItemId > 0)
            {
                lines.Add("✦ 已有富余配件可微光转化: " + CraftTreeSharedData.GetItemName(leaf.ShimmerSourceItemId) + " → " + CraftTreeSharedData.GetItemName(leaf.ItemId));
            }

            string shopVendor;
            string shopPrice;
            string shopCond;
            bool isSpecialSeedShop;
            bool hasShop = CraftTreeSharedData.TryGetNpcShopSource(leaf.ItemId, out shopVendor, out shopPrice, out shopCond, out isSpecialSeedShop);
            if (hasShop)
            {
                string shopText = (isSpecialSeedShop ? "NPC 出售 [特殊种子]: " : "NPC 出售: ") +
                    shopVendor + (string.IsNullOrEmpty(shopPrice) ? string.Empty : (" (" + shopPrice + ")"));
                if (!string.IsNullOrEmpty(shopCond)) shopText += " — " + shopCond;
                lines.Add(shopText);
            }

            List<CraftDropSourceInfo> drops;
            if (CraftTreeSharedData.TryGetDrops(leaf.ItemId, out drops))
            {
                int show = Math.Min(drops.Count, 3);
                for (int i = 0; i < show; i++)
                {
                    CraftDropSourceInfo d = drops[i];
                    string condSuffix = string.IsNullOrEmpty(d.ConditionText) ? string.Empty : (" [" + d.ConditionText + "]");
                    lines.Add("掉落#" + (i + 1).ToString(CultureInfo.InvariantCulture) +
                              (d.IsSpecialSeedOnly ? " [特殊种子]: " : ": ") +
                              d.NpcName + " (" + CraftTreeSharedData.FormatRatePercent(d.DropRate) + ")" + condSuffix);
                }
            }

            List<CraftContainerSourceInfo> containers;
            if (CraftTreeSharedData.TryGetContainerSources(leaf.ItemId, out containers))
            {
                int show = Math.Min(containers.Count, 2);
                for (int i = 0; i < show; i++)
                {
                    CraftContainerSourceInfo c = containers[i];
                    string condSuffix = string.IsNullOrEmpty(c.ConditionText) ? string.Empty : (" [" + c.ConditionText + "]");
                    string notePart = string.IsNullOrEmpty(c.Note) ? string.Empty : (" (" + c.Note + ")");
                    lines.Add((c.IsSpecialSeedOnly ? "开启容器 [特殊种子]: " : "开启容器: ") +
                              CraftTreeSharedData.GetItemName(c.SourceItemId) + notePart + condSuffix);
                }
            }

            List<CraftFishingSourceInfo> fishing;
            if (CraftTreeSharedData.TryGetFishingSources(leaf.ItemId, out fishing))
            {
                int show = Math.Min(fishing.Count, 2);
                for (int i = 0; i < show; i++)
                {
                    CraftFishingSourceInfo f = fishing[i];
                    lines.Add((f.IsSpecialSeedOnly ? "钓鱼 [特殊种子]: " : "钓鱼: ") + f.ConditionText);
                }
            }

            string curated;
            if (CraftTreeSharedData.TryGetCuratedHint(leaf.ItemId, out curated))
            {
                if (!hasShop || (curated.IndexOf("商店", StringComparison.Ordinal) < 0 && curated.IndexOf("旅商", StringComparison.Ordinal) < 0))
                {
                    lines.Add("常规获取: " + curated);
                }
            }

            if (leaf.ShimmerSourceItemId <= 0)
            {
                List<CraftShimmerLinkInfo> shimIn;
                if (CraftTreeSharedData.TryGetShimmerIncoming(leaf.ItemId, out shimIn))
                {
                    CraftShimmerLinkInfo s = shimIn[0];
                    string condSuffix = string.IsNullOrEmpty(s.ConditionText) ? string.Empty : (" [" + s.ConditionText + "]");
                    lines.Add("✦ 微光转化: " + CraftTreeSharedData.GetItemName(s.ItemId) + " → " + CraftTreeSharedData.GetItemName(leaf.ItemId) + condSuffix);
                }
            }
            string footerHint = (host != null && host.CanSearchMap != null && host.CanSearchMap(leaf.ItemId))
                ? "左键查看配方(支持大地图定位) · 右键箱内寻物"
                : "左键查看配方 · 右键箱内寻物导航";
            lines.Add(footerHint);

            const float sc = 0.57f;
            float maxW = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                float w = font.MeasureString(lines[i]).X * sc;
                if (w > maxW) maxW = w;
            }
            int boxW = (int)Math.Ceiling(maxW) + 16;
            int boxH = lines.Count * 16 + 10;

            float tx = panelX - boxW - 8f;
            if (tx < ScreenMargin) tx = panelX + PinPanelW + 8f;
            tx = Clamp(tx, ScreenMargin, Math.Max(ScreenMargin, uiW - boxW - ScreenMargin));
            float ty = Clamp(rowY - 6f, ScreenMargin, Math.Max(ScreenMargin, uiH - boxH - ScreenMargin));

            DrawTranslucentFrame(batch, pixel, (int)tx, (int)ty, boxW, boxH, TooltipBg, TooltipBorder);

            float ly = ty + 5f;
            for (int i = 0; i < lines.Count; i++)
            {
                Color c = i == 0
                    ? TitleColor
                    : (lines[i].StartsWith("✦", StringComparison.Ordinal)
                        ? ShimmerColor
                        : (lines[i].IndexOf("[特殊种子]", StringComparison.Ordinal) >= 0
                            ? new Color(255, 190, 108)
                            : (lines[i].StartsWith("开启容器", StringComparison.Ordinal)
                                ? new Color(172, 236, 178)
                                : (lines[i].StartsWith("钓鱼", StringComparison.Ordinal)
                                    ? new Color(122, 222, 255)
                                    : (lines[i].StartsWith("NPC 出售", StringComparison.Ordinal) || lines[i].StartsWith("常规获取:", StringComparison.Ordinal)
                                        ? FallbackSourceColor
                                        : (lines[i].StartsWith("掉落#", StringComparison.Ordinal) ? DropRateColor : new Color(224, 232, 248)))))));
                DrawText(batch, font, lines[i], tx + 8f, ly, c, sc);
                ly += 16f;
            }
        }

        private void DrawSmallPill(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            F5Rect rect,
            string text,
            bool active,
            List<HitTarget> targetList,
            HitKind kind,
            int arg)
        {
            bool hot = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = active ? PillActiveBg : (hot ? PillHoverBg : PillBg);
            Color bd = active ? UiTheme.NavActiveBorder : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, topAccent: false, chamfered: true);

            const float sc = 0.54f;
            Vector2 sz = font.MeasureString(text) * sc;
            DrawText(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, active ? UiTheme.TitleText : (hot ? Color.White : UiTheme.TextNormal), sc);
            targetList.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
        }

        private int ResolveHoveredItemId(bool allowWorldLookup, out string sourceTag)
        {
            // 1. Item currently picked up on mouse cursor
            if (Main.mouseItem != null && !Main.mouseItem.IsAir && Main.mouseItem.type > 0)
            {
                sourceTag = "光标";
                return Main.mouseItem.type;
            }

            // 2. Live UI slot hover (backpack, chest, shop, crafting bar, Guide, Reforge, armor/accessories)
            if (Main.HoverItem != null && !Main.HoverItem.IsAir && Main.HoverItem.type > 0)
            {
                sourceTag = "悬停";
                return Main.HoverItem.type;
            }
            if (liveHoverItemId > 0)
            {
                sourceTag = "悬停";
                return liveHoverItemId;
            }

            // 3. World hover (dropped item on ground OR placed tile/station under mouse) when invoked via hotkey in-world
            if (allowWorldLookup && !Main.playerInventory)
            {
                bool overOwn = (explorerOpen && expBounds.Width > 0f && expBounds.Contains(lastMouseUiX, lastMouseUiY)) ||
                               (pinBounds.Width > 0f && pinBounds.Contains(lastMouseUiX, lastMouseUiY));
                if (!overOwn)
                {
                    int worldItem = TryFindWorldHoveredItemId();
                    if (worldItem > 0)
                    {
                        sourceTag = "世界";
                        return worldItem;
                    }
                }
            }

            // 4. Recent UI hover within last 6 seconds (supports hovering in bag then moving cursor to click [+悬停]/[查悬停])
            if (recentHoverItemId > 0 && (Main.GameUpdateCount - recentHoverTick) <= RecentHoverTtlTicks)
            {
                sourceTag = "最近悬停";
                return recentHoverItemId;
            }

            sourceTag = string.Empty;
            return 0;
        }

        private static int TryFindWorldHoveredItemId()
        {
            Vector2 mw = Main.MouseWorld;
            // Check dropped items near cursor first
            if (Main.item != null)
            {
                int bestId = 0;
                float bestDistSq = 28f * 28f;
                int limit = Math.Min(Main.maxItems, Main.item.Length);
                for (int i = 0; i < limit; i++)
                {
                    WorldItem it = Main.item[i];
                    if (it == null || !it.active || it.IsAir || it.type <= 0) continue;
                    Vector2 d = it.Center - mw;
                    float dSq = d.X * d.X + d.Y * d.Y;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestId = it.type;
                    }
                }
                if (bestId > 0) return bestId;
            }

            // Check placed tile directly under cursor
            if (Main.tile != null)
            {
                int tx = (int)(mw.X / 16f);
                int ty = (int)(mw.Y / 16f);
                if (tx >= 1 && tx < Main.maxTilesX - 1 && ty >= 1 && ty < Main.maxTilesY - 1)
                {
                    Tile t = Main.tile[tx, ty];
                    int tileItemId;
                    if (t != null && t.active() && CraftTreeSharedData.TryGetItemForTile(t, out tileItemId))
                    {
                        return tileItemId;
                    }
                }
            }
            return 0;
        }

        private void ShowToast(string text)
        {
            toastText = text;
            toastUntilTick = Main.GameUpdateCount + 150u;
        }

        private static bool FindHit(List<HitTarget> list, float mx, float my, out HitTarget result)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Rect.Contains(mx, my))
                {
                    result = list[i];
                    return true;
                }
            }
            result = default(HitTarget);
            return false;
        }

        private static string GetCategoryLabel(CraftItemCategory cat)
        {
            switch (cat)
            {
                case CraftItemCategory.Classic: return "经典";
                case CraftItemCategory.All: return "全部";
                case CraftItemCategory.Weapon: return "武器";
                case CraftItemCategory.Accessory: return "饰品";
                case CraftItemCategory.Armor: return "护甲";
                case CraftItemCategory.ToolPotion: return "工具/药";
                case CraftItemCategory.Material: return "材料";
                case CraftItemCategory.CraftableOnly: return "可合成";
                default: return "全部";
            }
        }

        private static void DrawTranslucentFrame(SpriteBatch batch, Texture2D pixel, int x, int y, int w, int h, Color bg, Color border)
        {
            bool showAccent = w >= 200 && h >= 44 && bg == PinBg;
            UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(x, y, w, h), bg, border, topAccent: showAccent, chamfered: true);
        }

        private static void DrawBorder(SpriteBatch batch, Texture2D pixel, F5Rect r, Color border)
        {
            int x = (int)r.X;
            int y = (int)r.Y;
            int w = (int)r.Width;
            int h = (int)r.Height;
            batch.Draw(pixel, new Rectangle(x, y, w, 1), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x, y + h - 1, w, 1), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x, y, 1, h), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x + w - 1, y, 1, h), new Rectangle(0, 0, 1, 1), border);
        }

        private static string TrimToWidth(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 20f) return text ?? string.Empty;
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

        private static string TrimFromRight(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 20f) return text ?? string.Empty;
            if (font.MeasureString(text).X * scale <= maxWidth) return text;
            for (int start = 1; start < text.Length; start++)
            {
                string sub = text.Substring(start);
                if (font.MeasureString(sub).X * scale <= maxWidth) return sub;
            }
            return text.Substring(text.Length - 1);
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

        private struct PinRenderRow
        {
            internal int Kind; // 1=ItemHeader, 2=CraftableBanner, 3=MissingLeaf, 4=AllDone
            internal int ItemId;
            internal CraftTreePlan Plan;
            internal CraftMissingLeaf Leaf;
            internal bool Folded;
        }

        private struct RecipeLineRow
        {
            internal bool IsHeader;
            internal int RecipeIndex;
            internal CraftRecipeSpec Recipe;
            internal CraftIngredientSpec Ingredient;
        }

        private struct DropDetailLine
        {
            internal string Text;
            internal Color Color;
            internal int LinkItemId;
        }
    }
}
