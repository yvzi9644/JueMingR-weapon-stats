using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using JueMingR.Features.Text;
using JueMingR.Features.WeaponStats;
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
    // "泰拉暖暖" — Pure client-side live vanity & dye dressing room modal.
    // Renders a private preview Player using Main.PlayerRenderer without mutating Main.LocalPlayer or save data.
    // Supports full Chinese IME + Pinyin search, 8 cosmetic/accessory slots + 8 dye slots, 4 poses, 4 stage backdrops,
    // random outfit generator, sync from worn gear, saved outfit wishlist JSON, and direct CraftTree / ChestSearch links.
    internal sealed class VanityWardrobeHud : ITextEditSession
    {
        private enum RightTab : byte
        {
            Vanity = 0,
            Dyes = 1,
            Outfits = 2
        }

        private enum ItemFilter : byte
        {
            All = 0,
            VanityOnly = 1,
            ArmorOnly = 2
        }

        private enum PreviewPose : byte
        {
            Idle = 0,
            Walk = 1,
            Fly = 2,
            Glide = 3
        }

        private enum StageBackdrop : byte
        {
            Night = 0,
            Day = 1,
            Starry = 2,
            White = 3
        }

        private enum HitKind : byte
        {
            Close,
            StageBg,
            ZoomCycle,
            Flip,
            Pose,
            Randomize,
            SyncPlayer,
            ClearAll,
            SelectSlot,
            SelectSlotDye,
            LinkCraft,
            LinkChest,
            ApplyDyeAll,
            ClearAllDyes,
            Tab,
            SearchBox,
            SearchClear,
            Filter,
            ClearSlotItem,
            ClearSlotDye,
            GridItem,
            PrevPage,
            NextPage,
            SaveOutfit,
            LoadOutfit,
            DeleteOutfit
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        private const float PanelW = 720f;
        private const float PanelH = 494f;
        private const float HeaderH = 28f;
        private const float ScreenMargin = 8f;
        private const int GridCols = 8;
        private const int GridRows = 6;
        private const int GridPerPage = GridCols * GridRows;
        private const int OutfitPerPage = 6;
        private static readonly RasterizerState StageScissorRasterizer = new RasterizerState
        {
            CullMode = CullMode.CullCounterClockwiseFace,
            ScissorTestEnable = true
        };

        private readonly HostWeaponStats host;
        private readonly TextEditInput searchInput;
        private readonly TextEditBuffer searchBuffer = new TextEditBuffer(string.Empty, true, 48, 192, "搜索关键词最多 48 字");
        private readonly List<HitTarget> hits = new List<HitTarget>(128);
        private readonly List<VanityCatalogItem> filteredItems = new List<VanityCatalogItem>(512);
        private readonly Random rng = new Random();

        // Private preview character and cached slot Items (zero mutation of Main.LocalPlayer)
        private Player previewPlayer;
        private readonly int[] slotItemIds = new int[VanityWardrobeModel.SlotCount];
        private readonly int[] slotDyeIds = new int[VanityWardrobeModel.SlotCount];
        private readonly int[] cachedAppliedItems = new int[VanityWardrobeModel.SlotCount];
        private readonly int[] cachedAppliedDyes = new int[VanityWardrobeModel.SlotCount];
        private readonly Item[] previewArmorItems = new Item[VanityWardrobeModel.SlotCount];
        private readonly Item[] previewDyeItems = new Item[VanityWardrobeModel.SlotCount];
        private bool previewInitialized;
        private uint lastAnimUpdateTick;
        private bool previewDirty = true;

        // UI state
        private bool visible;
        private bool searchFocused;
        private bool dragging;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private F5Rect panelBounds;
        private F5Rect headerBounds;
        private F5Rect gridAreaBounds;
        private float lastMouseUiX;
        private float lastMouseUiY;

        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private int prevWheel;
        private bool leftTail;
        private bool rightTail;

        private VanitySlotKind selectedSlot = VanitySlotKind.Head;
        private RightTab activeTab = RightTab.Vanity;
        private ItemFilter itemFilter = ItemFilter.All;
        private PreviewPose pose = PreviewPose.Idle;
        private StageBackdrop backdrop = StageBackdrop.Night;
        private int facingDir = 1;
        private int zoomScale = 3;
        private int pageIndex;
        private int outfitPageIndex;

        private string lastFilterKey = null;
        private RightTab lastFilterTab = RightTab.Vanity;
        private VanitySlotKind lastFilterSlot = VanitySlotKind.Head;
        private ItemFilter lastFilterMode = ItemFilter.All;

        private List<VanityOutfitRecord> savedOutfits;
        private string toastText = "左键试穿 · 右键查百科 · 所有操作纯本地预览，不改存档";
        private Color toastColor = Color.LightGray;
        private uint toastUntilTick;
        private int hoveredItemId;
        private int hoveredDyeId;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool OwnsTextToken { get { return searchInput.OwnsTextToken; } }

        // ITextEditSession implementation for native Chinese IME search
        public TextEditBuffer Editor { get { return visible && searchFocused ? searchBuffer : null; } }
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

        internal VanityWardrobeHud(HostWeaponStats host)
        {
            this.host = host;
            searchInput = new TextEditInput(this, new NotesClipboard(() => Main.instance.Window.Handle));
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                cachedAppliedItems[i] = -1;
                cachedAppliedDyes[i] = -1;
                previewArmorItems[i] = new Item();
                previewDyeItems[i] = new Item();
            }
        }

        internal void BeforeInput(bool active)
        {
            searchInput.BeforeSample(active && visible && searchFocused);
        }

        internal void Open()
        {
            visible = true;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            prevWheel = PlayerInput.MouseInfo.ScrollWheelValue;
            leftTail = false;
            rightTail = false;
            dragging = false;
            searchFocused = false;
            searchInput.Release(false);

            VanityWardrobeCatalog.EnsureBuilt();
            EnsureOutfitsLoaded();

            // Seed from currently worn outfit on very first open if all slots are empty
            if (!previewInitialized)
            {
                previewInitialized = true;
                SyncFromLocalPlayer(false);
            }
            previewDirty = true;
            lastAnimUpdateTick = 0u;
            InvalidateFilter();
        }

        internal void Close()
        {
            visible = false;
            dragging = false;
            leftTail = false;
            rightTail = false;
            searchFocused = false;
            searchInput.Release(false);
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            panelBounds = default(F5Rect);
            headerBounds = default(F5Rect);
            gridAreaBounds = default(F5Rect);
            hits.Clear();
        }

        internal void Clear()
        {
            Close();
            previewPlayer = null;
            previewInitialized = false;
            previewDirty = true;
            lastAnimUpdateTick = 0u;
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                slotItemIds[i] = 0;
                slotDyeIds[i] = 0;
                cachedAppliedItems[i] = -1;
                cachedAppliedDyes[i] = -1;
            }
        }

        private string GetOutfitsFilePath()
        {
            string gameDir = host != null && !string.IsNullOrEmpty(host.GameDirectory)
                ? host.GameDirectory
                : AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(gameDir, "JueMingRData", "wardrobe_outfits.json");
        }

        private void EnsureOutfitsLoaded()
        {
            if (savedOutfits != null) return;
            savedOutfits = VanityOutfitCodec.LoadFromFile(GetOutfitsFilePath());
        }

        private void PersistOutfits()
        {
            try
            {
                if (savedOutfits != null)
                {
                    VanityOutfitCodec.SaveToFile(GetOutfitsFilePath(), savedOutfits);
                }
            }
            catch (Exception ex)
            {
                ShowToast("保存穿搭失败：" + ex.Message, UiTheme.BtnOffText);
            }
        }

        private void ShowToast(string text, Color color)
        {
            toastText = text ?? string.Empty;
            toastColor = color;
            toastUntilTick = Main.GameUpdateCount + 210u;
        }

        private void InvalidateFilter()
        {
            lastFilterKey = null;
        }

        internal void UpdateInteraction(bool canInteract, KeyboardState keyboardSample, bool sampleFocused)
        {
            searchInput.AfterSample(canInteract && visible && searchFocused, null, keyboardSample, sampleFocused);

            if (!visible || !canInteract)
            {
                if (searchFocused && (!visible || !canInteract))
                {
                    searchFocused = false;
                    searchInput.Release(false);
                }
                dragging = false;
                leftTail = false;
                rightTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                prevEscDown = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                ConsumeWheel = false;
                return;
            }

            KeyboardState keys = Keyboard.GetState();
            bool escDown = keys.IsKeyDown(Keys.Escape) || Main.keyState.IsKeyDown(Keys.Escape) || keyboardSample.IsKeyDown(Keys.Escape);
            bool escPressed = escDown && !prevEscDown;
            prevEscDown = escDown;
            if (escPressed && !searchFocused && !searchInput.HasComposition)
            {
                Close();
                OwnsPointer = true;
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
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            bool rightPressed = rightDown && !prevRightDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;

            int wheel = mouse.ScrollWheelValue;
            int wheelDelta = wheel - prevWheel;
            prevWheel = wheel;

            bool inside = panelBounds.Width > 0f && panelBounds.Contains(mx, my);
            bool insideHeader = headerBounds.Width > 0f && headerBounds.Contains(mx, my);

            if (inside && wheelDelta != 0 && gridAreaBounds.Contains(mx, my))
            {
                if (activeTab == RightTab.Outfits)
                {
                    int total = savedOutfits != null ? savedOutfits.Count : 0;
                    int maxPage = Math.Max(0, (total - 1) / OutfitPerPage);
                    outfitPageIndex = Math.Max(0, Math.Min(maxPage, outfitPageIndex + (wheelDelta > 0 ? -1 : 1)));
                }
                else
                {
                    int maxPage = Math.Max(0, (filteredItems.Count - 1) / GridPerPage);
                    pageIndex = Math.Max(0, Math.Min(maxPage, pageIndex + (wheelDelta > 0 ? -1 : 1)));
                }
            }

            if (dragging)
            {
                if (!leftDown)
                {
                    dragging = false;
                }
                else
                {
                    winX = Math.Max(ScreenMargin, Math.Min(uiW - PanelW - ScreenMargin, mx - dragOffset.X));
                    winY = Math.Max(ScreenMargin, Math.Min(uiH - PanelH - ScreenMargin, my - dragOffset.Y));
                }
            }
            else if (inside && leftPressed)
            {
                leftTail = true;
                bool clickedSearch = false;
                bool hitAny = false;
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my))
                    {
                        HitTarget h = hits[i];
                        if (h.Kind == HitKind.SearchBox)
                        {
                            clickedSearch = true;
                            searchFocused = true;
                            searchInput.PrepareEditor();
                            searchInput.BeforeSample(true);
                        }
                        else
                        {
                            HandleLeftHit(h);
                        }
                        hitAny = true;
                        break;
                    }
                }
                if (!clickedSearch && searchFocused)
                {
                    searchFocused = false;
                    searchInput.Release(false);
                }
                if (!hitAny && insideHeader)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - panelBounds.X, my - panelBounds.Y);
                }
            }
            else if (inside && rightPressed)
            {
                rightTail = true;
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my))
                    {
                        HandleRightHit(hits[i]);
                        break;
                    }
                }
            }
            else if (!inside && leftPressed && searchFocused)
            {
                searchFocused = false;
                searchInput.Release(false);
            }

            if (!leftDown) leftTail = false;
            if (!rightDown) rightTail = false;

            ConsumeLeft = leftTail || dragging || (inside && leftDown);
            ConsumeRight = rightTail || (inside && rightDown);
            ConsumeWheel = inside && wheelDelta != 0;
            OwnsPointer = inside || leftTail || rightTail || dragging;
        }

        private void HandleLeftHit(HitTarget h)
        {
            int sIdx = (int)selectedSlot;
            switch (h.Kind)
            {
                case HitKind.Close:
                    Close();
                    break;
                case HitKind.StageBg:
                    backdrop = (StageBackdrop)h.Arg;
                    break;
                case HitKind.ZoomCycle:
                    zoomScale = zoomScale >= 4 ? 2 : (zoomScale + 1);
                    break;
                case HitKind.Flip:
                    facingDir = -facingDir;
                    previewDirty = true;
                    break;
                case HitKind.Pose:
                    pose = (PreviewPose)h.Arg;
                    previewDirty = true;
                    lastAnimUpdateTick = 0u;
                    break;
                case HitKind.Randomize:
                    RandomizeOutfit();
                    previewDirty = true;
                    break;
                case HitKind.SyncPlayer:
                    SyncFromLocalPlayer(true);
                    previewDirty = true;
                    break;
                case HitKind.ClearAll:
                    for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
                    {
                        slotItemIds[i] = 0;
                        slotDyeIds[i] = 0;
                    }
                    previewDirty = true;
                    ShowToast("已清空全部试穿槽位", UiTheme.Gold);
                    break;
                case HitKind.SelectSlot:
                    selectedSlot = (VanitySlotKind)h.Arg;
                    activeTab = RightTab.Vanity;
                    pageIndex = 0;
                    InvalidateFilter();
                    break;
                case HitKind.SelectSlotDye:
                    selectedSlot = (VanitySlotKind)h.Arg;
                    activeTab = RightTab.Dyes;
                    pageIndex = 0;
                    InvalidateFilter();
                    break;
                case HitKind.LinkCraft:
                    {
                        int target = activeTab == RightTab.Dyes ? slotDyeIds[sIdx] : slotItemIds[sIdx];
                        if (target <= 0) target = slotItemIds[sIdx] > 0 ? slotItemIds[sIdx] : slotDyeIds[sIdx];
                        if (target > 0 && host != null)
                        {
                            searchFocused = false;
                            searchInput.Release(false);
                            Close();
                            host.CraftTreeHud.OpenExplorer(target);
                        }
                        else
                        {
                            ShowToast("当前槽位为空，请先选一件时装或染料", UiTheme.Gold);
                        }
                        break;
                    }
                case HitKind.LinkChest:
                    {
                        int target = activeTab == RightTab.Dyes ? slotDyeIds[sIdx] : slotItemIds[sIdx];
                        if (target <= 0) target = slotItemIds[sIdx] > 0 ? slotItemIds[sIdx] : slotDyeIds[sIdx];
                        if (target > 0 && host != null)
                        {
                            searchFocused = false;
                            searchInput.Release(false);
                            Close();
                            host.ChestSearchHud.SearchItem(target);
                        }
                        else
                        {
                            ShowToast("当前槽位为空，请先选一件时装或染料", UiTheme.Gold);
                        }
                        break;
                    }
                case HitKind.ApplyDyeAll:
                    {
                        int dyeId = slotDyeIds[sIdx];
                        for (int i = 0; i < VanityWardrobeModel.SlotCount; i++) slotDyeIds[i] = dyeId;
                        previewDirty = true;
                        if (dyeId > 0)
                        {
                            VanityCatalogItem d = VanityWardrobeCatalog.FindById(dyeId);
                            ShowToast("已将「" + (d != null ? d.Name : ("#" + dyeId)) + "」同步到全部 8 槽", UiTheme.BtnOnText);
                        }
                        else
                        {
                            ShowToast("已清空全部 8 槽染料", UiTheme.Gold);
                        }
                        break;
                    }
                case HitKind.ClearAllDyes:
                    for (int i = 0; i < VanityWardrobeModel.SlotCount; i++) slotDyeIds[i] = 0;
                    previewDirty = true;
                    ShowToast("已清除全部染料", UiTheme.Gold);
                    break;
                case HitKind.Tab:
                    activeTab = (RightTab)h.Arg;
                    pageIndex = 0;
                    InvalidateFilter();
                    break;
                case HitKind.SearchClear:
                    searchBuffer.SelectAll();
                    searchBuffer.DeleteSelection();
                    pageIndex = 0;
                    InvalidateFilter();
                    break;
                case HitKind.Filter:
                    itemFilter = (ItemFilter)h.Arg;
                    pageIndex = 0;
                    InvalidateFilter();
                    break;
                case HitKind.ClearSlotItem:
                    slotItemIds[sIdx] = 0;
                    previewDirty = true;
                    ShowToast("已卸下 " + VanityWardrobeModel.SlotLabel(selectedSlot), UiTheme.TextNormal);
                    break;
                case HitKind.ClearSlotDye:
                    slotDyeIds[sIdx] = 0;
                    previewDirty = true;
                    ShowToast("已清除 " + VanityWardrobeModel.SlotLabel(selectedSlot) + " 染料", UiTheme.TextNormal);
                    break;
                case HitKind.GridItem:
                    if (activeTab == RightTab.Dyes)
                    {
                        slotDyeIds[sIdx] = h.Arg;
                        previewDirty = true;
                        VanityCatalogItem entry = VanityWardrobeCatalog.FindById(h.Arg);
                        ShowToast(VanityWardrobeModel.SlotLabel(selectedSlot) + " 染色：" + (entry != null ? entry.Name : ("#" + h.Arg)), UiTheme.TopAccent);
                    }
                    else
                    {
                        slotItemIds[sIdx] = h.Arg;
                        previewDirty = true;
                        VanityCatalogItem entry = VanityWardrobeCatalog.FindById(h.Arg);
                        ShowToast("试穿 " + VanityWardrobeModel.SlotLabel(selectedSlot) + "：" + (entry != null ? entry.Name : ("#" + h.Arg)), UiTheme.BtnOnText);
                    }
                    break;
                case HitKind.PrevPage:
                    if (activeTab == RightTab.Outfits) outfitPageIndex = Math.Max(0, outfitPageIndex - 1);
                    else pageIndex = Math.Max(0, pageIndex - 1);
                    break;
                case HitKind.NextPage:
                    if (activeTab == RightTab.Outfits)
                    {
                        int total = savedOutfits != null ? savedOutfits.Count : 0;
                        int maxPage = Math.Max(0, (total - 1) / OutfitPerPage);
                        outfitPageIndex = Math.Min(maxPage, outfitPageIndex + 1);
                    }
                    else
                    {
                        int maxPage = Math.Max(0, (filteredItems.Count - 1) / GridPerPage);
                        pageIndex = Math.Min(maxPage, pageIndex + 1);
                    }
                    break;
                case HitKind.SaveOutfit:
                    SaveCurrentOutfit();
                    break;
                case HitKind.LoadOutfit:
                    LoadOutfit(h.Arg);
                    break;
                case HitKind.DeleteOutfit:
                    DeleteOutfit(h.Arg);
                    break;
            }
        }

        private void HandleRightHit(HitTarget h)
        {
            switch (h.Kind)
            {
                case HitKind.SelectSlot:
                    slotItemIds[h.Arg] = 0;
                    previewDirty = true;
                    ShowToast("已卸下 " + VanityWardrobeModel.SlotLabel((VanitySlotKind)h.Arg), UiTheme.TextNormal);
                    break;
                case HitKind.SelectSlotDye:
                    slotDyeIds[h.Arg] = 0;
                    previewDirty = true;
                    ShowToast("已清除 " + VanityWardrobeModel.SlotLabel((VanitySlotKind)h.Arg) + " 染料", UiTheme.TextNormal);
                    break;
                case HitKind.GridItem:
                    if (h.Arg > 0 && host != null)
                    {
                        searchFocused = false;
                        searchInput.Release(false);
                        Close();
                        host.CraftTreeHud.OpenExplorer(h.Arg);
                    }
                    break;
            }
        }

        private void RandomizeOutfit()
        {
            VanityWardrobeCatalog.EnsureBuilt();
            slotItemIds[(int)VanitySlotKind.Head] = PickRandomId(VanityWardrobeCatalog.Heads, 0.95);
            slotItemIds[(int)VanitySlotKind.Body] = PickRandomId(VanityWardrobeCatalog.Bodies, 1.0);
            slotItemIds[(int)VanitySlotKind.Legs] = PickRandomId(VanityWardrobeCatalog.Legs, 1.0);
            slotItemIds[(int)VanitySlotKind.Wings] = PickRandomId(VanityWardrobeCatalog.Wings, 0.85);
            slotItemIds[(int)VanitySlotKind.Back] = PickRandomId(VanityWardrobeCatalog.Backs, 0.45);
            slotItemIds[(int)VanitySlotKind.Face] = PickRandomId(VanityWardrobeCatalog.Faces, 0.45);
            slotItemIds[(int)VanitySlotKind.Acc1] = PickRandomId(VanityWardrobeCatalog.AllAccessories, 0.4);
            slotItemIds[(int)VanitySlotKind.Acc2] = 0;

            bool unifiedDye = rng.NextDouble() < 0.45;
            int mainDye = PickRandomId(VanityWardrobeCatalog.Dyes, 0.78);
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                slotDyeIds[i] = unifiedDye ? mainDye : PickRandomId(VanityWardrobeCatalog.Dyes, 0.65);
            }
            ShowToast("已生成一套随机整活穿搭！", UiTheme.Gold);
        }

        private int PickRandomId(List<VanityCatalogItem> pool, double chance)
        {
            if (pool == null || pool.Count == 0 || rng.NextDouble() > chance) return 0;
            return pool[rng.Next(pool.Count)].ItemId;
        }

        private void SyncFromLocalPlayer(bool showNotice)
        {
            Player p = Main.LocalPlayer;
            if (p == null) return;

            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                slotItemIds[i] = 0;
                slotDyeIds[i] = 0;
            }

            // Head/Body/Legs: prefer vanity slot (10..12), fallback to functional armor (0..2)
            for (int i = 0; i < 3; i++)
            {
                Item worn = GetEffectiveArmorSafe(p, i + 10);
                if (worn == null || worn.IsAir) worn = GetEffectiveArmorSafe(p, i);
                if (worn != null && !worn.IsAir) slotItemIds[i] = worn.type;

                Item dye = GetEffectiveDyeSafe(p, i);
                if (dye != null && !dye.IsAir) slotDyeIds[i] = dye.type;
            }

            // Accessories: scan vanity accessories (13..19) then functional accessories (3..9)
            int accPlaced = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                int baseIdx = pass == 0 ? 13 : 3;
                for (int i = 0; i < 7; i++)
                {
                    Item item = GetEffectiveArmorSafe(p, baseIdx + i);
                    if (item == null || item.IsAir) continue;
                    Item dye = GetEffectiveDyeSafe(p, 3 + i);
                    int dyeId = (dye != null && !dye.IsAir) ? dye.type : 0;

                    if (item.wingSlot > 0 && slotItemIds[(int)VanitySlotKind.Wings] == 0)
                    {
                        slotItemIds[(int)VanitySlotKind.Wings] = item.type;
                        slotDyeIds[(int)VanitySlotKind.Wings] = dyeId;
                    }
                    else if ((item.backSlot > 0 || item.frontSlot > 0 || item.shieldSlot > 0) && slotItemIds[(int)VanitySlotKind.Back] == 0)
                    {
                        slotItemIds[(int)VanitySlotKind.Back] = item.type;
                        slotDyeIds[(int)VanitySlotKind.Back] = dyeId;
                    }
                    else if ((item.faceSlot > 0 || item.neckSlot > 0 || item.beardSlot > 0) && slotItemIds[(int)VanitySlotKind.Face] == 0)
                    {
                        slotItemIds[(int)VanitySlotKind.Face] = item.type;
                        slotDyeIds[(int)VanitySlotKind.Face] = dyeId;
                    }
                    else if (accPlaced < 2 &&
                             (item.waistSlot > 0 || item.shoeSlot > 0 || item.balloonSlot > 0 || item.handOnSlot > 0 || item.handOffSlot > 0))
                    {
                        int slot = accPlaced == 0 ? (int)VanitySlotKind.Acc1 : (int)VanitySlotKind.Acc2;
                        slotItemIds[slot] = item.type;
                        slotDyeIds[slot] = dyeId;
                        accPlaced++;
                    }
                }
            }

            if (showNotice)
            {
                ShowToast("已同步当前角色身上的时装、配饰与染料", UiTheme.BtnOnText);
            }
        }

        private static Item GetEffectiveArmorSafe(Player p, int slot)
        {
            try { return p.GetEffectiveArmor(slot); }
            catch { return (p.armor != null && slot >= 0 && slot < p.armor.Length) ? p.armor[slot] : null; }
        }

        private static Item GetEffectiveDyeSafe(Player p, int slot)
        {
            try { return p.GetEffectiveDye(slot); }
            catch { return (p.dye != null && slot >= 0 && slot < p.dye.Length) ? p.dye[slot] : null; }
        }

        private void SaveCurrentOutfit()
        {
            EnsureOutfitsLoaded();
            bool any = false;
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                if (slotItemIds[i] > 0) { any = true; break; }
            }
            if (!any)
            {
                ShowToast("当前没有试穿任何物品，无法保存", UiTheme.Gold);
                return;
            }

            string tag = "套装";
            int head = slotItemIds[(int)VanitySlotKind.Head];
            int body = slotItemIds[(int)VanitySlotKind.Body];
            int mainId = head > 0 ? head : body;
            if (mainId > 0)
            {
                VanityCatalogItem info = VanityWardrobeCatalog.FindById(mainId);
                if (info != null && !string.IsNullOrEmpty(info.Name))
                {
                    tag = info.Name.Length > 10 ? info.Name.Substring(0, 10) : info.Name;
                }
            }

            var rec = new VanityOutfitRecord
            {
                Name = "穿搭 #" + (savedOutfits.Count + 1) + " · " + tag,
                SavedTicks = DateTime.UtcNow.Ticks
            };
            Array.Copy(slotItemIds, rec.ItemIds, VanityWardrobeModel.SlotCount);
            Array.Copy(slotDyeIds, rec.DyeIds, VanityWardrobeModel.SlotCount);
            savedOutfits.Insert(0, rec);
            outfitPageIndex = 0;
            PersistOutfits();
            ShowToast("已收藏：" + rec.Name, UiTheme.BtnOnText);
        }

        private void LoadOutfit(int idx)
        {
            EnsureOutfitsLoaded();
            if (idx < 0 || idx >= savedOutfits.Count) return;
            VanityOutfitRecord rec = savedOutfits[idx];
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                slotItemIds[i] = (rec.ItemIds != null && i < rec.ItemIds.Length) ? rec.ItemIds[i] : 0;
                slotDyeIds[i] = (rec.DyeIds != null && i < rec.DyeIds.Length) ? rec.DyeIds[i] : 0;
            }
            previewDirty = true;
            ShowToast("已换上收藏：" + rec.Name, UiTheme.TopAccent);
        }

        private void DeleteOutfit(int idx)
        {
            EnsureOutfitsLoaded();
            if (idx < 0 || idx >= savedOutfits.Count) return;
            string name = savedOutfits[idx].Name;
            savedOutfits.RemoveAt(idx);
            int maxPage = Math.Max(0, (savedOutfits.Count - 1) / OutfitPerPage);
            if (outfitPageIndex > maxPage) outfitPageIndex = maxPage;
            PersistOutfits();
            ShowToast("已删除收藏：" + name, UiTheme.TextNormal);
        }

        private void EnsureFilteredList()
        {
            string rawQuery = (searchBuffer.Text ?? string.Empty).Trim();
            if (rawQuery == lastFilterKey && activeTab == lastFilterTab && selectedSlot == lastFilterSlot && itemFilter == lastFilterMode)
            {
                return;
            }
            lastFilterKey = rawQuery;
            lastFilterTab = activeTab;
            lastFilterSlot = selectedSlot;
            lastFilterMode = itemFilter;

            filteredItems.Clear();
            if (activeTab == RightTab.Outfits) return;

            VanityWardrobeCatalog.EnsureBuilt();
            List<VanityCatalogItem> source = activeTab == RightTab.Dyes
                ? VanityWardrobeCatalog.Dyes
                : VanityWardrobeCatalog.ListForSlot(selectedSlot);

            string lower = rawQuery.ToLowerInvariant();
            string py = ChinesePinyinHelper.NormalizePinyinQuery(lower);

            for (int i = 0; i < source.Count; i++)
            {
                VanityCatalogItem entry = source[i];
                if (activeTab == RightTab.Vanity)
                {
                    if (itemFilter == ItemFilter.VanityOnly && !entry.IsVanity) continue;
                    if (itemFilter == ItemFilter.ArmorOnly && entry.IsVanity) continue;
                }
                if (VanityWardrobeCatalog.MatchesQuery(entry, lower, py))
                {
                    filteredItems.Add(entry);
                }
            }

            int maxPage = Math.Max(0, (filteredItems.Count - 1) / GridPerPage);
            if (pageIndex > maxPage) pageIndex = maxPage;
        }

        private void PreparePreviewPlayer()
        {
            uint curTick = Main.GameUpdateCount;
            bool tickChanged = curTick != lastAnimUpdateTick;
            // Lock animation stepping to the game's 60 Hz update tick so high-refresh displays never speed it up.
            if (previewPlayer != null && !previewDirty && !tickChanged)
            {
                return;
            }

            if (previewPlayer == null) previewPlayer = new Player();
            Player local = Main.LocalPlayer;
            if (local != null)
            {
                previewPlayer.CopyVisuals(local);
            }

            // Ensure our private armor/dye arrays reflect cached slot Items without mutating Main.LocalPlayer
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                int targetItem = slotItemIds[i];
                if (cachedAppliedItems[i] != targetItem)
                {
                    cachedAppliedItems[i] = targetItem;
                    if (targetItem > 0)
                    {
                        previewArmorItems[i].SetDefaults(targetItem);
                    }
                    else
                    {
                        previewArmorItems[i].TurnToAir();
                    }
                }

                int targetDye = slotDyeIds[i];
                if (cachedAppliedDyes[i] != targetDye)
                {
                    cachedAppliedDyes[i] = targetDye;
                    if (targetDye > 0)
                    {
                        previewDyeItems[i].SetDefaults(targetDye);
                    }
                    else
                    {
                        previewDyeItems[i].TurnToAir();
                    }
                }
            }

            // Clear functional armor slots 0..9 and populate vanity/accessory slots 10..17 + dyes 0..7
            if (previewPlayer.armor != null)
            {
                for (int i = 0; i < previewPlayer.armor.Length; i++)
                {
                    if (i < 10)
                    {
                        if (previewPlayer.armor[i] == null) previewPlayer.armor[i] = new Item();
                        previewPlayer.armor[i].TurnToAir();
                    }
                    else if (i < 10 + VanityWardrobeModel.SlotCount)
                    {
                        previewPlayer.armor[i] = previewArmorItems[i - 10];
                    }
                    else if (previewPlayer.armor[i] != null)
                    {
                        previewPlayer.armor[i].TurnToAir();
                    }
                }
            }

            if (previewPlayer.dye != null)
            {
                for (int i = 0; i < previewPlayer.dye.Length; i++)
                {
                    if (i < VanityWardrobeModel.SlotCount)
                    {
                        previewPlayer.dye[i] = previewDyeItems[i];
                    }
                    else if (previewPlayer.dye[i] != null)
                    {
                        previewPlayer.dye[i].TurnToAir();
                    }
                }
            }

            if (previewPlayer.hideVisibleAccessory != null)
            {
                for (int i = 0; i < previewPlayer.hideVisibleAccessory.Length; i++)
                {
                    previewPlayer.hideVisibleAccessory[i] = false;
                }
            }

            previewPlayer.direction = facingDir;
            previewPlayer.gravDir = 1f;
            previewPlayer.invis = false;
            previewPlayer.dead = false;
            previewPlayer.ghost = false;
            previewPlayer.mount.Dismount(previewPlayer);
            previewPlayer.ResetEffects();
            previewPlayer.ResetVisibleAccessories();
            previewPlayer.UpdateDyes();
            // ResetEffects() clears these flags, so re-apply after ResetEffects()
            previewPlayer.isFullbright = true;
            previewPlayer.socialIgnoreLight = true;

            if (tickChanged)
            {
                lastAnimUpdateTick = curTick;
                previewPlayer.UpdateMiscCounter();
                switch (pose)
                {
                    case PreviewPose.Walk:
                        previewPlayer.velocity = new Vector2(2.4f * facingDir, 0f);
                        break;
                    case PreviewPose.Fly:
                        previewPlayer.velocity = new Vector2(2f * facingDir, -2.5f);
                        break;
                    case PreviewPose.Glide:
                        previewPlayer.velocity = new Vector2(2f * facingDir, 1.5f);
                        break;
                    default:
                        previewPlayer.velocity = Vector2.Zero;
                        break;
                }

                previewPlayer.PlayerFrame();
                // Call WingFrame exactly once per 60 Hz game tick (avoids double-speed flapping).
                if (pose == PreviewPose.Fly) previewPlayer.WingFrame(true);
                else if (pose == PreviewPose.Glide) previewPlayer.WingFrame(false);
            }
            else
            {
                Rectangle savedLegFrame = previewPlayer.legFrame;
                double savedLegCounter = previewPlayer.legFrameCounter;
                int savedWingFrame = previewPlayer.wingFrame;
                int savedWingCounter = previewPlayer.wingFrameCounter;
                previewPlayer.PlayerFrame();
                previewPlayer.legFrame = savedLegFrame;
                previewPlayer.legFrameCounter = savedLegCounter;
                previewPlayer.wingFrame = savedWingFrame;
                previewPlayer.wingFrameCounter = savedWingCounter;
            }

            previewPlayer.isFullbright = true;
            previewPlayer.socialIgnoreLight = true;
            previewDirty = false;
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (!visible || batch == null || Main.gameMenu || Main.dedServ || Main.hideUI)
            {
                panelBounds = default(F5Rect);
                headerBounds = default(F5Rect);
                gridAreaBounds = default(F5Rect);
                hits.Clear();
                return;
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Matrix matrix = Main.UIScaleMatrix;
            if (pixel == null || font == null || matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            if (winX < 0f || winY < 0f)
            {
                winX = Math.Max(ScreenMargin, (uiW - PanelW) * 0.5f);
                winY = Math.Max(ScreenMargin, (uiH - PanelH) * 0.5f);
            }
            winX = Math.Max(ScreenMargin, Math.Min(uiW - PanelW - ScreenMargin, winX));
            winY = Math.Max(ScreenMargin, Math.Min(uiH - PanelH - ScreenMargin, winY));

            panelBounds = new F5Rect(winX, winY, PanelW, PanelH);
            headerBounds = new F5Rect(winX, winY, PanelW, HeaderH);
            hits.Clear();
            hoveredItemId = 0;
            hoveredDyeId = 0;

            EnsureFilteredList();
            PreparePreviewPlayer();

            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, UiTheme.TopAccent, topAccent: true, chamfered: true);

            // Title bar
            DrawButton(batch, pixel, font, new F5Rect(winX + PanelW - 28f, winY + 5f, 20f, 18f), "×", HitKind.Close, 0, false, true);
            Utils.DrawBorderStringFourWay(batch, font, "泰拉暖暖 · 全时装与染料实时试衣间", winX + 12f, winY + 6f, UiTheme.Gold, Color.Black, Vector2.Zero, 0.60f);
            batch.Draw(pixel, new Rectangle((int)(winX + 8f), (int)(winY + HeaderH), (int)(PanelW - 16f), 1), new Rectangle(0, 0, 1, 1), UiTheme.Divider);

            DrawLeftPane(batch, pixel, font, matrix, winX + 12f, winY + HeaderH + 10f);
            DrawRightPane(batch, pixel, font, winX + 274f, winY + HeaderH + 10f, PanelW - 286f);

            // Bottom status bar
            var statusRect = new F5Rect(winX + 12f, winY + PanelH - 30f, PanelW - 24f, 20f);
            UiTheme.DrawGlassPanel(batch, pixel, statusRect, UiTheme.RowBg, UiTheme.RowBorder, false, false);
            string sText = toastText;
            Color sColor = toastColor;
            if (hoveredItemId > 0)
            {
                VanityCatalogItem info = VanityWardrobeCatalog.FindById(hoveredItemId);
                if (info != null)
                {
                    string tag = info.IsDye ? "染料" : (info.IsVanity ? "时装" : ("防御 " + info.Defense));
                    sText = info.Name + " #" + info.ItemId + " · " + tag + " · 左键试穿 / 右键查百科";
                    sColor = UiTheme.TitleText;
                }
            }
            else if (hoveredDyeId > 0)
            {
                VanityCatalogItem dInfo = VanityWardrobeCatalog.FindById(hoveredDyeId);
                if (dInfo != null)
                {
                    sText = "染料：" + dInfo.Name + " #" + dInfo.ItemId + " · 左键选染 / 右键清除";
                    sColor = UiTheme.TopAccent;
                }
            }
            else if (Main.GameUpdateCount > toastUntilTick)
            {
                sText = "左键试穿 · 右键查百科 · 所有操作纯本地预览，不改存档";
                sColor = UiTheme.TextMuted;
            }
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, sText, 0.46f, statusRect.Width - 14f), statusRect.X + 7f, statusRect.Y + 3f, sColor, Color.Black, Vector2.Zero, 0.46f);
        }

        private void DrawLeftPane(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, Matrix matrix, float lx, float ly)
        {
            const float leftW = 250f;
            const float stageH = 208f;
            var stageRect = new F5Rect(lx, ly, leftW, stageH);

            // Stage backdrop
            DrawStageBackdrop(batch, pixel, stageRect);

            // Render live preview character using exact vanilla PlayerRenderer pipeline,
            // clipped to the stage box so tall hats, huge wings, and 4x zoom never overflow.
            if (previewPlayer != null && Main.PlayerRenderer != null && Main.Camera != null)
            {
                GraphicsDevice gd = batch.GraphicsDevice;
                Rectangle oldScissor = gd != null ? gd.ScissorRectangle : Rectangle.Empty;
                try
                {
                    // DrawPlayer_ScaleDrawData scales around feet-center (Position.X + width * 0.5f, Position.Y + height).
                    // Anchor feet squarely onto the stage floor strip, cleanly above the bottom pose bar.
                    float feetY = stageRect.Bottom - 30f;
                    float posX = stageRect.X + stageRect.Width * 0.5f - (previewPlayer.width * 0.5f);
                    float posY = feetY - previewPlayer.height;
                    Vector2 worldPos = new Vector2(posX, posY) + Main.screenPosition;

                    batch.End();
                    if (gd != null)
                    {
                        Rectangle vp = gd.Viewport.Bounds;
                        int cx = (int)Math.Floor((stageRect.X + 1f) * matrix.M11);
                        int cy = (int)Math.Floor((stageRect.Y + 1f) * matrix.M22);
                        int cw = (int)Math.Ceiling((stageRect.Width - 2f) * matrix.M11);
                        int ch = (int)Math.Ceiling((stageRect.Height - 2f) * matrix.M22);
                        Rectangle clip = Rectangle.Intersect(vp, new Rectangle(cx, cy, Math.Max(0, cw), Math.Max(0, ch)));
                        gd.ScissorRectangle = clip;
                    }
                    batch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, StageScissorRasterizer, null, matrix);
                    Main.PlayerRenderer.DrawPlayer(Main.Camera, previewPlayer, worldPos, 0f, Vector2.Zero, 0f, zoomScale);
                    batch.End();
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, null, matrix);
                }
                catch
                {
                    try { batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, null, matrix); } catch { }
                }
                finally
                {
                    if (gd != null) gd.ScissorRectangle = oldScissor;
                }
            }

            // Stage frame border + overlay controls drawn on top so large wings never hide buttons
            UiTheme.DrawGlassPanel(batch, pixel, stageRect, Color.Transparent, UiTheme.RowBorder, false, false);

            // Top-left backdrop switchers
            string[] bgNames = { "夜", "昼", "星", "白" };
            for (int i = 0; i < bgNames.Length; i++)
            {
                DrawButton(batch, pixel, font, new F5Rect(lx + 5f + i * 24f, ly + 5f, 22f, 18f), bgNames[i], HitKind.StageBg, i, (int)backdrop == i, false);
            }

            // Top-right zoom & flip
            DrawButton(batch, pixel, font, new F5Rect(lx + leftW - 73f, ly + 5f, 30f, 18f), zoomScale + "×", HitKind.ZoomCycle, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(lx + leftW - 40f, ly + 5f, 35f, 18f), "转向", HitKind.Flip, 0, false, false);

            // Bottom pose buttons overlaid cleanly at bottom of stage
            string[] poses = { "站立", "奔跑", "飞行", "滑翔" };
            float poseW = (leftW - 16f - 9f) / 4f;
            float poseY = stageRect.Bottom - 23f;
            for (int i = 0; i < poses.Length; i++)
            {
                DrawButton(batch, pixel, font, new F5Rect(lx + 8f + i * (poseW + 3f), poseY, poseW, 18f), poses[i], HitKind.Pose, i, (int)pose == i, false);
            }

            // Quick action row
            float qy = stageRect.Bottom + 7f;
            float qw3 = (leftW - 8f) / 3f;
            DrawButton(batch, pixel, font, new F5Rect(lx, qy, qw3, 21f), "随机穿搭", HitKind.Randomize, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(lx + qw3 + 4f, qy, qw3, 21f), "同步身上", HitKind.SyncPlayer, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(lx + (qw3 + 4f) * 2f, qy, qw3, 21f), "清空全部", HitKind.ClearAll, 0, false, false);

            // 8 Slot Cards (2 cols x 4 rows)
            float sy = qy + 28f;
            float cardW = (leftW - 6f) * 0.5f;
            float cardH = 34f;
            for (int i = 0; i < VanityWardrobeModel.SlotCount; i++)
            {
                int col = i & 1;
                int row = i >> 1;
                float cx = lx + col * (cardW + 6f);
                float cy = sy + row * (cardH + 5f);
                var cardRect = new F5Rect(cx, cy, cardW, cardH);
                var dyeRect = new F5Rect(cx + cardW - 26f, cy + 4f, 22f, 26f);

                bool isSlotActive = (int)selectedSlot == i && activeTab != RightTab.Dyes;
                bool isDyeActive = (int)selectedSlot == i && activeTab == RightTab.Dyes;
                bool hotCard = cardRect.Contains(lastMouseUiX, lastMouseUiY) && !dyeRect.Contains(lastMouseUiX, lastMouseUiY);
                bool hotDye = dyeRect.Contains(lastMouseUiX, lastMouseUiY);

                Color cBg = isSlotActive ? UiTheme.BtnOnBg : (hotCard ? UiTheme.BtnHoverBg : UiTheme.RowBg);
                Color cBd = isSlotActive ? UiTheme.BtnOnBorder : (hotCard ? UiTheme.BtnHoverBorder : UiTheme.RowBorder);
                UiTheme.DrawGlassPanel(batch, pixel, cardRect, cBg, cBd, false, true);

                int itemId = slotItemIds[i];
                int dyeId = slotDyeIds[i];
                if (itemId > 0)
                {
                    DrawItemIcon(batch, itemId, new F5Rect(cx + 4f, cy + 4f, 26f, 26f));
                    VanityCatalogItem info = VanityWardrobeCatalog.FindById(itemId);
                    string nm = info != null ? info.Name : ("#" + itemId);
                    Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, nm, 0.42f, cardW - 60f), cx + 32f, cy + 12f, UiTheme.TitleText, Color.Black, Vector2.Zero, 0.42f);
                    if (hotCard) hoveredItemId = itemId;
                }
                else
                {
                    Utils.DrawBorderStringFourWay(batch, font, VanityWardrobeModel.SlotLabel((VanitySlotKind)i), cx + 8f, cy + 10f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.46f);
                }

                // Dye chip on right of card
                Color dBg = isDyeActive ? UiTheme.BtnOnBg : (hotDye ? UiTheme.BtnHoverBg : UiTheme.FieldBg);
                Color dBd = isDyeActive ? UiTheme.TopAccent : (dyeId > 0 ? UiTheme.Gold : UiTheme.FieldBorder);
                UiTheme.DrawGlassPanel(batch, pixel, dyeRect, dBg, dBd, false, false);
                if (dyeId > 0)
                {
                    DrawItemIcon(batch, dyeId, new F5Rect(dyeRect.X + 2f, dyeRect.Y + 4f, 18f, 18f));
                    if (hotDye) hoveredDyeId = dyeId;
                }
                else
                {
                    Utils.DrawBorderStringFourWay(batch, font, "染", dyeRect.X + 6f, dyeRect.Y + 6f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.42f);
                }

                hits.Add(new HitTarget { Rect = cardRect, Kind = HitKind.SelectSlot, Arg = i });
                hits.Add(new HitTarget { Rect = dyeRect, Kind = HitKind.SelectSlotDye, Arg = i });
            }

            // Bottom linkage buttons (百科 / 查箱 / 全槽同染)
            float linkY = sy + 4 * (cardH + 5f) + 4f;
            DrawButton(batch, pixel, font, new F5Rect(lx, linkY, qw3, 22f), "查百科", HitKind.LinkCraft, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(lx + qw3 + 4f, linkY, qw3, 22f), "查箱子", HitKind.LinkChest, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(lx + (qw3 + 4f) * 2f, linkY, qw3, 22f), "全槽同染", HitKind.ApplyDyeAll, 0, false, false);
        }

        private void DrawRightPane(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float rx, float ry, float rw)
        {
            // Mode tabs
            float tabW = (rw - 8f) / 3f;
            DrawButton(batch, pixel, font, new F5Rect(rx, ry, tabW, 24f), "时装库 · " + VanityWardrobeModel.SlotLabel(selectedSlot), HitKind.Tab, (int)RightTab.Vanity, activeTab == RightTab.Vanity, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + tabW + 4f, ry, tabW, 24f), "全染料库", HitKind.Tab, (int)RightTab.Dyes, activeTab == RightTab.Dyes, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + (tabW + 4f) * 2f, ry, tabW, 24f), "心愿穿搭", HitKind.Tab, (int)RightTab.Outfits, activeTab == RightTab.Outfits, false);
            ry += 30f;

            if (activeTab == RightTab.Outfits)
            {
                DrawOutfitsPane(batch, pixel, font, rx, ry, rw);
                return;
            }

            // Search box (native IME + Pinyin)
            var searchRect = new F5Rect(rx, ry, rw - 28f, 23f);
            hits.Add(new HitTarget { Rect = searchRect, Kind = HitKind.SearchBox, Arg = 0 });
            Color sBd = searchFocused ? UiTheme.TopAccent : (searchRect.Contains(lastMouseUiX, lastMouseUiY) ? UiTheme.BtnHoverBorder : UiTheme.FieldBorder);
            UiTheme.DrawGlassPanel(batch, pixel, searchRect, UiTheme.FieldBg, sBd, false, true);
            DrawSearchText(batch, pixel, font, searchRect);
            DrawButton(batch, pixel, font, new F5Rect(rx + rw - 24f, ry, 24f, 23f), "×", HitKind.SearchClear, 0, false, false);
            ry += 29f;

            // Filter row
            if (activeTab == RightTab.Vanity)
            {
                float fw = 64f;
                DrawButton(batch, pixel, font, new F5Rect(rx, ry, fw, 20f), "全部", HitKind.Filter, (int)ItemFilter.All, itemFilter == ItemFilter.All, false);
                DrawButton(batch, pixel, font, new F5Rect(rx + fw + 4f, ry, fw, 20f), "仅时装", HitKind.Filter, (int)ItemFilter.VanityOnly, itemFilter == ItemFilter.VanityOnly, false);
                DrawButton(batch, pixel, font, new F5Rect(rx + (fw + 4f) * 2f, ry, fw, 20f), "仅护甲", HitKind.Filter, (int)ItemFilter.ArmorOnly, itemFilter == ItemFilter.ArmorOnly, false);
                DrawButton(batch, pixel, font, new F5Rect(rx + rw - 78f, ry, 78f, 20f), "清空本槽", HitKind.ClearSlotItem, 0, false, false);
            }
            else
            {
                float bw = 90f;
                DrawButton(batch, pixel, font, new F5Rect(rx, ry, bw, 20f), "清空本槽染料", HitKind.ClearSlotDye, 0, false, false);
                DrawButton(batch, pixel, font, new F5Rect(rx + bw + 4f, ry, bw, 20f), "应用到全槽", HitKind.ApplyDyeAll, 0, false, false);
                DrawButton(batch, pixel, font, new F5Rect(rx + (bw + 4f) * 2f, ry, bw, 20f), "清除全部染料", HitKind.ClearAllDyes, 0, false, false);
            }
            ry += 26f;

            // 8x6 Paginated Item Icon Grid
            float gap = 5f;
            float cellW = (rw - gap * (GridCols - 1)) / GridCols;
            float cellH = 44f;
            float gridH = GridRows * cellH + (GridRows - 1) * gap;
            gridAreaBounds = new F5Rect(rx, ry, rw, gridH);

            int equippedId = activeTab == RightTab.Dyes ? slotDyeIds[(int)selectedSlot] : slotItemIds[(int)selectedSlot];
            int startIdx = pageIndex * GridPerPage;
            int endIdx = Math.Min(filteredItems.Count, startIdx + GridPerPage);

            for (int slot = 0; slot < GridPerPage; slot++)
            {
                int dataIdx = startIdx + slot;
                int col = slot % GridCols;
                int row = slot / GridCols;
                float cx = rx + col * (cellW + gap);
                float cy = ry + row * (cellH + gap);
                var cellRect = new F5Rect(cx, cy, cellW, cellH);

                if (dataIdx >= endIdx)
                {
                    UiTheme.DrawGlassPanel(batch, pixel, cellRect, UiTheme.RowBg * 0.45f, UiTheme.RowBorder * 0.5f, false, false);
                    continue;
                }

                VanityCatalogItem entry = filteredItems[dataIdx];
                bool isEq = entry.ItemId == equippedId;
                bool hot = cellRect.Contains(lastMouseUiX, lastMouseUiY);
                Color bg = isEq ? UiTheme.BtnOnBg : (hot ? UiTheme.BtnHoverBg : UiTheme.RowBg);
                Color bd = isEq ? UiTheme.BtnOnBorder : (hot ? UiTheme.Gold : UiTheme.RowBorder);
                UiTheme.DrawGlassPanel(batch, pixel, cellRect, bg, bd, false, false);
                DrawItemIcon(batch, entry.ItemId, new F5Rect(cx + (cellW - 30f) * 0.5f, cy + (cellH - 30f) * 0.5f, 30f, 30f));
                if (hot) hoveredItemId = entry.ItemId;

                hits.Add(new HitTarget { Rect = cellRect, Kind = HitKind.GridItem, Arg = entry.ItemId });
            }

            // Pagination footer
            float py = ry + gridH + 10f;
            int totalPages = Math.Max(1, (filteredItems.Count + GridPerPage - 1) / GridPerPage);
            DrawButton(batch, pixel, font, new F5Rect(rx, py, 64f, 22f), "上一页", HitKind.PrevPage, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + rw - 64f, py, 64f, 22f), "下一页", HitKind.NextPage, 0, false, false);
            string pgTxt = "第 " + (pageIndex + 1) + " / " + totalPages + " 页 · 共 " + filteredItems.Count + " 件";
            Vector2 pSz = font.MeasureString(pgTxt) * 0.48f;
            Utils.DrawBorderStringFourWay(batch, font, pgTxt, rx + (rw - pSz.X) * 0.5f, py + 4f, UiTheme.TextNormal, Color.Black, Vector2.Zero, 0.48f);
        }

        private void DrawOutfitsPane(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float rx, float ry, float rw)
        {
            EnsureOutfitsLoaded();
            DrawButton(batch, pixel, font, new F5Rect(rx, ry, 132f, 24f), "+ 收藏当前穿搭", HitKind.SaveOutfit, 0, true, false);
            Utils.DrawBorderStringFourWay(batch, font, "保存至 JueMingRData\\wardrobe_outfits.json", rx + 140f, ry + 5f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.44f);
            ry += 32f;

            float listH = 310f;
            gridAreaBounds = new F5Rect(rx, ry, rw, listH);

            if (savedOutfits == null || savedOutfits.Count == 0)
            {
                var emptyRect = new F5Rect(rx, ry, rw, 84f);
                UiTheme.DrawGlassPanel(batch, pixel, emptyRect, UiTheme.RowBg, UiTheme.RowBorder, false, false);
                Utils.DrawBorderStringFourWay(batch, font, "还没有收藏任何穿搭，搭配好后点上方「+ 收藏当前穿搭」", rx + 14f, ry + 33f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
                return;
            }

            int start = outfitPageIndex * OutfitPerPage;
            int end = Math.Min(savedOutfits.Count, start + OutfitPerPage);
            float rowH = 46f;
            for (int i = start; i < end; i++)
            {
                VanityOutfitRecord rec = savedOutfits[i];
                float oy = ry + (i - start) * (rowH + 6f);
                var rowRect = new F5Rect(rx, oy, rw, rowH);
                UiTheme.DrawGlassPanel(batch, pixel, rowRect, UiTheme.RowBg, UiTheme.RowBorder, false, true);

                Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, rec.Name, 0.46f, 160f), rx + 8f, oy + 5f, UiTheme.Gold, Color.Black, Vector2.Zero, 0.46f);
                float ix = rx + 8f;
                for (int s = 0; s < VanityWardrobeModel.SlotCount; s++)
                {
                    int id = (rec.ItemIds != null && s < rec.ItemIds.Length) ? rec.ItemIds[s] : 0;
                    if (id > 0)
                    {
                        DrawItemIcon(batch, id, new F5Rect(ix, oy + 21f, 20f, 20f));
                        ix += 22f;
                    }
                }

                DrawButton(batch, pixel, font, new F5Rect(rx + rw - 104f, oy + 12f, 54f, 22f), "试穿", HitKind.LoadOutfit, i, false, false);
                DrawButton(batch, pixel, font, new F5Rect(rx + rw - 44f, oy + 12f, 36f, 22f), "删", HitKind.DeleteOutfit, i, false, true);
            }

            float py = ry + listH + 10f;
            int totalPages = Math.Max(1, (savedOutfits.Count + OutfitPerPage - 1) / OutfitPerPage);
            DrawButton(batch, pixel, font, new F5Rect(rx, py, 64f, 22f), "上一页", HitKind.PrevPage, 0, false, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + rw - 64f, py, 64f, 22f), "下一页", HitKind.NextPage, 0, false, false);
            string pgTxt = "第 " + (outfitPageIndex + 1) + " / " + totalPages + " 页 · 共 " + savedOutfits.Count + " 套";
            Vector2 pSz = font.MeasureString(pgTxt) * 0.48f;
            Utils.DrawBorderStringFourWay(batch, font, pgTxt, rx + (rw - pSz.X) * 0.5f, py + 4f, UiTheme.TextNormal, Color.Black, Vector2.Zero, 0.48f);
        }

        private void DrawSearchText(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect)
        {
            string qText = searchBuffer.Text ?? string.Empty;
            string comp = searchFocused ? (searchInput.Composition ?? string.Empty) : string.Empty;
            string display = qText + comp;
            const float ts = 0.52f;
            if (string.IsNullOrEmpty(display) && !searchFocused)
            {
                Utils.DrawBorderStringFourWay(batch, font, "搜索名称 / 拼音 / #ID…", rect.X + 7f, rect.Y + 4f, UiTheme.TextMuted * 0.85f, Color.Black, Vector2.Zero, 0.48f);
                return;
            }

            int caret = Math.Max(0, Math.Min(qText.Length, searchBuffer.Caret));
            string before = qText.Substring(0, caret);
            string after = qText.Substring(caret);
            string shown = before + comp + after;
            float beforeW = before.Length > 0 ? font.MeasureString(before).X * ts : 0f;
            float compW = comp.Length > 0 ? font.MeasureString(comp).X * ts : 0f;
            float tx = rect.X + 7f;
            float ty = rect.Y + 4f;
            if (before.Length > 0) Utils.DrawBorderStringFourWay(batch, font, before, tx, ty, UiTheme.TitleText, Color.Black, Vector2.Zero, ts);
            if (comp.Length > 0) Utils.DrawBorderStringFourWay(batch, font, comp, tx + beforeW, ty, UiTheme.Gold, Color.Black, Vector2.Zero, ts);
            if (after.Length > 0) Utils.DrawBorderStringFourWay(batch, font, after, tx + beforeW + compW, ty, UiTheme.TitleText, Color.Black, Vector2.Zero, ts);

            float caretX = Math.Min(rect.Right - 6f, tx + beforeW + compW);
            if (searchFocused && (Main.GameUpdateCount / 30u) % 2u == 0u)
            {
                batch.Draw(pixel, new Rectangle((int)caretX, (int)(rect.Y + 4f), 1, (int)(rect.Height - 8f)), new Rectangle(0, 0, 1, 1), UiTheme.TopAccent);
            }
            if (searchFocused && (searchInput.HasCurrentEditorLease || shown.Length >= 0))
            {
                try { Main.instance.SetIMEPanelAnchor(new Vector2(caretX, rect.Bottom + 32f), 0f); } catch { }
            }
        }

        private void DrawStageBackdrop(SpriteBatch batch, Texture2D pixel, F5Rect rect)
        {
            var src = new Rectangle(0, 0, 1, 1);
            var dst = new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
            switch (backdrop)
            {
                case StageBackdrop.Day:
                    batch.Draw(pixel, dst, src, new Color(115, 178, 228));
                    batch.Draw(pixel, new Rectangle(dst.X, dst.Bottom - 44, dst.Width, 44), src, new Color(76, 152, 82));
                    break;
                case StageBackdrop.White:
                    batch.Draw(pixel, dst, src, new Color(235, 238, 242));
                    break;
                case StageBackdrop.Starry:
                    batch.Draw(pixel, dst, src, new Color(10, 12, 28));
                    for (int i = 0; i < 24; i++)
                    {
                        int sx = dst.X + ((i * 73 + 19) % Math.Max(1, dst.Width - 4));
                        int sy = dst.Y + ((i * 41 + 11) % Math.Max(1, dst.Height - 4));
                        batch.Draw(pixel, new Rectangle(sx, sy, 2, 2), src, (i & 1) == 0 ? Color.White * 0.8f : new Color(170, 220, 255) * 0.7f);
                    }
                    break;
                default:
                    batch.Draw(pixel, dst, src, new Color(18, 24, 38));
                    batch.Draw(pixel, new Rectangle(dst.X, dst.Bottom - 40, dst.Width, 40), src, new Color(26, 36, 52));
                    break;
            }
        }

        private static void DrawItemIcon(SpriteBatch batch, int itemId, F5Rect rect)
        {
            if (itemId <= 0 || Main.instance == null) return;
            try
            {
                Main.instance.LoadItem(itemId);
                if (TextureAssets.Item == null || itemId >= TextureAssets.Item.Length) return;
                var asset = TextureAssets.Item[itemId];
                if (asset == null || !asset.IsLoaded || asset.Value == null) return;
                Texture2D tex = asset.Value;
                Rectangle frame = Main.itemAnimations != null && itemId < Main.itemAnimations.Length && Main.itemAnimations[itemId] != null
                    ? Main.itemAnimations[itemId].GetFrame(tex)
                    : new Rectangle(0, 0, tex.Width, tex.Height);
                if (frame.Width <= 0 || frame.Height <= 0) return;

                float scale = Math.Min(rect.Width / frame.Width, rect.Height / frame.Height);
                float dw = frame.Width * scale;
                float dh = frame.Height * scale;
                batch.Draw(tex, new Rectangle((int)Math.Round(rect.X + (rect.Width - dw) * 0.5f), (int)Math.Round(rect.Y + (rect.Height - dh) * 0.5f), Math.Max(1, (int)Math.Round(dw)), Math.Max(1, (int)Math.Round(dh))), frame, Color.White);
            }
            catch { }
        }

        private void DrawButton(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string label, HitKind kind, int arg, bool active, bool danger)
        {
            bool hot = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = active ? UiTheme.BtnOnBg : (danger && hot ? UiTheme.BtnOffBg : (hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg));
            Color bd = active ? UiTheme.BtnOnBorder : (danger && hot ? UiTheme.BtnOffBorder : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder));
            Color fg = active ? UiTheme.BtnOnText : (danger && hot ? UiTheme.BtnOffText : (hot ? UiTheme.TitleText : UiTheme.TextNormal));
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, true);
            float ts = 0.45f;
            Vector2 baseSz = font.MeasureString(label);
            float maxTextW = rect.Width - 6f;
            if (baseSz.X > 0f && baseSz.X * ts > maxTextW && maxTextW > 4f)
            {
                ts = Math.Max(0.34f, maxTextW / baseSz.X);
            }
            Vector2 sz = baseSz * ts;
            Utils.DrawBorderStringFourWay(batch, font, label, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, fg, Color.Black, Vector2.Zero, ts);
            hits.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
        }

        private static string TrimToWidth(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 4f) return string.Empty;
            if (font.MeasureString(text).X * scale <= maxWidth) return text;
            const string ell = "…";
            float ellW = font.MeasureString(ell).X * scale;
            int len = text.Length;
            while (len > 1 && font.MeasureString(text.Substring(0, len)).X * scale + ellW > maxWidth) len--;
            return text.Substring(0, len) + ell;
        }

        private static Vector2 ScreenSize()
        {
            if (PlayerInput.OriginalScreenSize.X > 0 && PlayerInput.OriginalScreenSize.Y > 0)
            {
                return new Vector2(PlayerInput.OriginalScreenSize.X, PlayerInput.OriginalScreenSize.Y);
            }
            return new Vector2(Main.screenWidth, Main.screenHeight);
        }
    }
}
