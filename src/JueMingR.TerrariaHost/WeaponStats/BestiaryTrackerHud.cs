using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using JueMingR.Features.Text;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Bestiary Missing Tracker — reads live Main.BestiaryDB and Main.BestiaryTracker progress,
    // supports Chinese/Pinyin search, category & progression filtering, drop links to CraftTree,
    // and one-click pinning into RareDropRadarHud for live in-world NPC radar tracking.
    internal sealed class BestiaryTrackerHud : ITextEditSession
    {
        private enum FilterMode : byte
        {
            LockedOnly = 0,
            IncompleteKills = 1,
            All = 2,
            Bosses = 3,
            Critters = 4,
            TownNpcs = 5
        }

        private enum EntryCategory : byte
        {
            Enemy = 0,
            Boss = 1,
            Critter = 2,
            TownNpc = 3
        }

        private enum HitKind : byte
        {
            Close,
            Refresh,
            SearchBox,
            SearchClear,
            FilterTab,
            ToggleProgression,
            SelectRow,
            DropRow,
            ToggleRadarPin,
            ClearRadarPins
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        private sealed class DropEntry
        {
            internal int ItemId;
            internal float Rate;
        }

        private sealed class BestiaryRow
        {
            internal int NetId;
            internal int DisplayIndex;
            internal string Name = string.Empty;
            internal string FullPinyin = string.Empty;
            internal string Initials = string.Empty;
            internal EntryCategory Category;
            internal BestiaryEntryUnlockState UnlockState;
            internal int KillCount;
            internal int KillNeeded;
            internal int RarityStars;
            internal bool IsEvent;
            internal bool IsHardmodeOnly;
            internal readonly List<string> Tags = new List<string>(6);
            internal readonly List<DropEntry> Drops = new List<DropEntry>(8);
        }

        private const float PanelW = 790f;
        private const float PanelH = 516f;
        private const float HeaderH = 30f;
        private const float ScreenMargin = 8f;
        private const float RowH = 26f;
        private const int MaxVisibleRows = 14;

        private static readonly FieldInfo DropRateField = typeof(ItemDropBestiaryInfoElement).GetField(
            "_droprateInfo",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly HostWeaponStats host;
        private readonly TextEditInput searchInput;
        private readonly TextEditBuffer searchBuffer = new TextEditBuffer(string.Empty, true, 40, 160, "搜索关键词最多 40 字");
        private readonly List<BestiaryRow> allRows = new List<BestiaryRow>(640);
        private readonly List<BestiaryRow> filteredRows = new List<BestiaryRow>(640);
        private readonly List<HitTarget> hits = new List<HitTarget>(96);

        private bool visible;
        private bool searchFocused;
        private bool currentProgressOnly = true;
        private FilterMode filterMode = FilterMode.LockedOnly;
        private int selectedNetId;
        private int scrollOffset;
        private int totalEntries;
        private int unlockedEntries;
        private uint lastRefreshTick;
        private string lastSearchText = string.Empty;

        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private int prevWheel;
        private bool leftTail;
        private bool draggingWindow;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private string toastText = string.Empty;
        private uint toastUntil;

        private F5Rect panelBounds;
        private F5Rect headerBounds;
        private F5Rect listBounds;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool OwnsTextToken { get { return searchInput.OwnsTextToken; } }

        // ITextEditSession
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

        internal BestiaryTrackerHud(HostWeaponStats host)
        {
            this.host = host;
            searchInput = new TextEditInput(this, new NotesClipboard(() => Main.instance.Window.Handle));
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
            draggingWindow = false;
            searchFocused = false;
            searchInput.Release(false);
            RefreshDatabase();
            ClampWindow();
        }

        internal void Close()
        {
            visible = false;
            draggingWindow = false;
            leftTail = false;
            searchFocused = false;
            searchInput.Release(false);
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            panelBounds = default(F5Rect);
            headerBounds = default(F5Rect);
            listBounds = default(F5Rect);
            hits.Clear();
        }

        internal void Clear()
        {
            Close();
            allRows.Clear();
            filteredRows.Clear();
            totalEntries = 0;
            unlockedEntries = 0;
            selectedNetId = 0;
            scrollOffset = 0;
            lastRefreshTick = 0;
        }

        internal void UpdateInteraction(bool allowInput, KeyboardState keyboard, bool focused)
        {
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            OwnsPointer = false;

            if (!visible)
            {
                draggingWindow = false;
                return;
            }

            if (Main.GameUpdateCount - lastRefreshTick >= 120u)
            {
                RefreshDatabase();
            }

            searchInput.AfterSample(allowInput && visible && searchFocused, null, keyboard, focused);

            string curText = searchBuffer.Text ?? string.Empty;
            if (!string.Equals(curText, lastSearchText, StringComparison.Ordinal))
            {
                lastSearchText = curText;
                ApplyFilter();
            }

            MouseState mouse = Mouse.GetState();
            float uiScale = Math.Max(0.5f, Main.UIScale);
            float mx = mouse.X / uiScale;
            float my = mouse.Y / uiScale;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool midDown = mouse.MiddleButton == ButtonState.Pressed;
            bool escDown = keyboard.IsKeyDown(Keys.Escape);

            bool leftPressed = leftDown && !prevLeftDown;
            bool rightPressed = rightDown && !prevRightDown;
            bool escPressed = escDown && !prevEscDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;
            prevEscDown = escDown;

            int wheelVal = PlayerInput.MouseInfo.ScrollWheelValue;
            int wheelDelta = wheelVal - prevWheel;
            prevWheel = wheelVal;

            if (!allowInput)
            {
                draggingWindow = false;
                leftTail = false;
                return;
            }

            if (escPressed && !searchInput.HasComposition)
            {
                if (searchFocused)
                {
                    searchFocused = false;
                    searchInput.Release(false);
                }
                else
                {
                    Close();
                }
                ConsumeLeft = true;
                return;
            }

            ClampWindow();
            bool inside = panelBounds.Contains(mx, my);

            if (draggingWindow)
            {
                if (leftDown || midDown)
                {
                    winX = mx - dragOffset.X;
                    winY = my - dragOffset.Y;
                    ClampWindow();
                    OwnsPointer = true;
                    ConsumeLeft = true;
                    return;
                }
                draggingWindow = false;
            }

            if (leftTail)
            {
                if (!leftDown) leftTail = false;
                OwnsPointer = true;
                ConsumeLeft = true;
                return;
            }

            if (inside)
            {
                OwnsPointer = true;
                if (Main.LocalPlayer != null) Main.LocalPlayer.mouseInterface = true;
                if (wheelDelta != 0 || PlayerInput.ScrollWheelDeltaForUI != 0)
                {
                    ConsumeWheel = true;
                    if (listBounds.Contains(mx, my) && filteredRows.Count > MaxVisibleRows)
                    {
                        int step = (wheelDelta != 0 ? wheelDelta : PlayerInput.ScrollWheelDeltaForUI) > 0 ? -3 : 3;
                        int maxScroll = Math.Max(0, filteredRows.Count - MaxVisibleRows);
                        scrollOffset = Math.Max(0, Math.Min(maxScroll, scrollOffset + step));
                    }
                }
            }

            if (inside && midDown)
            {
                draggingWindow = true;
                dragOffset = new Vector2(mx - winX, my - winY);
                ConsumeLeft = true;
                return;
            }

            if (rightPressed && inside)
            {
                ConsumeRight = true;
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my) && hits[i].Kind == HitKind.DropRow)
                    {
                        if (host != null && host.CraftTreeHud != null)
                        {
                            host.CraftTreeHud.TogglePinWithFeedback(hits[i].Arg);
                            SetToast("已切换钉选到右上角清单");
                        }
                        return;
                    }
                }
                return;
            }

            if (leftPressed)
            {
                if (!inside)
                {
                    if (searchFocused)
                    {
                        searchFocused = false;
                        searchInput.Release(false);
                    }
                    return;
                }
                ConsumeLeft = true;
                leftTail = true;
                bool hitSearch = false;
                bool hitButton = false;
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my))
                    {
                        hitButton = true;
                        if (hits[i].Kind == HitKind.SearchBox) hitSearch = true;
                        HandleHit(hits[i]);
                        break;
                    }
                }
                if (!hitSearch && searchFocused)
                {
                    searchFocused = false;
                    searchInput.Release(false);
                }
                if (!hitButton && headerBounds.Contains(mx, my))
                {
                    draggingWindow = true;
                    dragOffset = new Vector2(mx - winX, my - winY);
                }
            }
        }

        private void HandleHit(HitTarget h)
        {
            switch (h.Kind)
            {
                case HitKind.Close:
                    Close();
                    break;
                case HitKind.Refresh:
                    RefreshDatabase();
                    SetToast("已刷新图鉴进度");
                    break;
                case HitKind.SearchBox:
                    searchFocused = true;
                    searchInput.PrepareEditor();
                    searchInput.BeforeSample(true);
                    break;
                case HitKind.SearchClear:
                    searchBuffer.SelectAll();
                    searchBuffer.DeleteSelection();
                    lastSearchText = string.Empty;
                    ApplyFilter();
                    break;
                case HitKind.FilterTab:
                    filterMode = (FilterMode)h.Arg;
                    scrollOffset = 0;
                    ApplyFilter();
                    break;
                case HitKind.ToggleProgression:
                    currentProgressOnly = !currentProgressOnly;
                    scrollOffset = 0;
                    ApplyFilter();
                    break;
                case HitKind.SelectRow:
                    selectedNetId = h.Arg;
                    break;
                case HitKind.DropRow:
                    if (host != null && host.CraftTreeHud != null)
                    {
                        host.CraftTreeHud.OpenExplorer(h.Arg);
                    }
                    break;
                case HitKind.ToggleRadarPin:
                    if (host != null && host.RareDropRadarHud != null)
                    {
                        bool pinned = host.RareDropRadarHud.ToggleBestiaryNpcPin(h.Arg);
                        SetToast(pinned ? "已加入稀有掉落雷达追踪（自动开启雷达）" : "已取消雷达追踪");
                    }
                    break;
                case HitKind.ClearRadarPins:
                    if (host != null && host.RareDropRadarHud != null)
                    {
                        host.RareDropRadarHud.ClearBestiaryNpcPins();
                        SetToast("已清除全部图鉴追踪目标");
                    }
                    break;
            }
        }

        private void RefreshDatabase()
        {
            lastRefreshTick = Main.GameUpdateCount;
            allRows.Clear();
            totalEntries = 0;
            unlockedEntries = 0;

            BestiaryDatabase db = Main.BestiaryDB;
            BestiaryUnlocksTracker trk = Main.BestiaryTracker;
            if (db == null || db.Entries == null) return;

            for (int i = 0; i < db.Entries.Count; i++)
            {
                BestiaryEntry entry = db.Entries[i];
                if (entry == null || entry.Info == null) continue;

                NPCNetIdBestiaryInfoElement idElem = null;
                for (int j = 0; j < entry.Info.Count; j++)
                {
                    idElem = entry.Info[j] as NPCNetIdBestiaryInfoElement;
                    if (idElem != null) break;
                }
                if (idElem == null) continue;

                int netId = idElem.NetId;
                totalEntries++;

                BestiaryEntryUnlockState state = BestiaryEntryUnlockState.NotKnownAtAll_0;
                if (entry.UIInfoProvider != null)
                {
                    try { state = entry.UIInfoProvider.GetEntryUICollectionInfo().UnlockState; } catch { }
                }
                if (state > BestiaryEntryUnlockState.NotKnownAtAll_0) unlockedEntries++;

                string persistentId = string.Empty;
                if (ContentSamples.NpcBestiaryCreditIdsByNpcNetIds != null)
                {
                    ContentSamples.NpcBestiaryCreditIdsByNpcNetIds.TryGetValue(netId, out persistentId);
                }
                if (string.IsNullOrEmpty(persistentId) && ContentSamples.NpcPersistentIdsByNetIds != null)
                {
                    ContentSamples.NpcPersistentIdsByNetIds.TryGetValue(netId, out persistentId);
                }

                int killCount = 0;
                if (trk != null && trk.Kills != null && !string.IsNullOrEmpty(persistentId))
                {
                    try { killCount = trk.Kills.GetKillCount(persistentId); } catch { }
                }

                int killNeeded = 1;
                CommonEnemyUICollectionInfoProvider commonProv = entry.UIInfoProvider as CommonEnemyUICollectionInfoProvider;
                if (commonProv != null && !string.IsNullOrEmpty(persistentId))
                {
                    try { killNeeded = Math.Max(1, CommonEnemyUICollectionInfoProvider.GetKillCountNeeded(persistentId)); } catch { killNeeded = 50; }
                }

                EntryCategory cat = EntryCategory.Enemy;
                NPC sampleNpc = null;
                if (ContentSamples.NpcsByNetId != null) ContentSamples.NpcsByNetId.TryGetValue(netId, out sampleNpc);
                if (sampleNpc != null && sampleNpc.boss) cat = EntryCategory.Boss;
                else if (entry.UIInfoProvider is TownNPCUICollectionInfoProvider) cat = EntryCategory.TownNpc;
                else if (entry.UIInfoProvider is CritterUICollectionInfoProvider) cat = EntryCategory.Critter;

                int stars = 0;
                if (ContentSamples.NpcBestiaryRarityStars != null)
                {
                    ContentSamples.NpcBestiaryRarityStars.TryGetValue(netId, out stars);
                }

                string name = Lang.GetNPCNameValue(netId);
                if (string.IsNullOrEmpty(name)) name = "NPC #" + netId.ToString(CultureInfo.InvariantCulture);

                string fullPy, initials;
                ChinesePinyinHelper.BuildPinyinKeys(name, out fullPy, out initials);

                BestiaryRow row = new BestiaryRow
                {
                    NetId = netId,
                    DisplayIndex = idElem.BestiaryDisplayIndex,
                    Name = name,
                    FullPinyin = fullPy ?? string.Empty,
                    Initials = initials ?? string.Empty,
                    Category = cat,
                    UnlockState = state,
                    KillCount = killCount,
                    KillNeeded = killNeeded,
                    RarityStars = stars
                };

                HashSet<string> seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<int> seenDrops = new HashSet<int>();
                for (int j = 0; j < entry.Info.Count; j++)
                {
                    IBestiaryInfoElement elem = entry.Info[j];
                    FilterProviderInfoElement fpe = elem as FilterProviderInfoElement;
                    if (fpe != null)
                    {
                        string key = fpe.GetDisplayNameKey();
                        if (!string.IsNullOrEmpty(key))
                        {
                            if (IsEventKey(key)) row.IsEvent = true;
                            if (IsHardmodeKey(key)) row.IsHardmodeOnly = true;
                            string text = Language.GetTextValue(key);
                            if (!string.IsNullOrEmpty(text) && !string.Equals(text, key, StringComparison.Ordinal) && seenTags.Add(text) && row.Tags.Count < 6)
                            {
                                row.Tags.Add(text);
                            }
                        }
                    }
                    else if (DropRateField != null && elem is ItemDropBestiaryInfoElement && row.Drops.Count < 8)
                    {
                        try
                        {
                            object boxed = DropRateField.GetValue(elem);
                            if (boxed is DropRateInfo)
                            {
                                DropRateInfo info = (DropRateInfo)boxed;
                                if (info.itemId > 0 && seenDrops.Add(info.itemId))
                                {
                                    row.Drops.Add(new DropEntry { ItemId = info.itemId, Rate = info.dropRate });
                                }
                            }
                        }
                        catch { }
                    }
                }

                if (!Main.hardMode && stars >= 4) row.IsHardmodeOnly = true;
                allRows.Add(row);
            }

            allRows.Sort((a, b) => a.DisplayIndex.CompareTo(b.DisplayIndex));
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            filteredRows.Clear();
            string rawQuery = (searchBuffer.Text ?? string.Empty).Trim().ToLowerInvariant();
            string pyQuery = ChinesePinyinHelper.NormalizePinyinQuery(rawQuery);
            bool hasIdPrefix = rawQuery.StartsWith("#", StringComparison.Ordinal);
            string idQuery = hasIdPrefix ? rawQuery.Substring(1) : rawQuery;

            for (int i = 0; i < allRows.Count; i++)
            {
                BestiaryRow r = allRows[i];
                if (currentProgressOnly && !Main.hardMode && r.IsHardmodeOnly) continue;

                switch (filterMode)
                {
                    case FilterMode.LockedOnly:
                        if (r.UnlockState > BestiaryEntryUnlockState.NotKnownAtAll_0) continue;
                        break;
                    case FilterMode.IncompleteKills:
                        if (r.UnlockState > BestiaryEntryUnlockState.NotKnownAtAll_0 && r.KillCount >= r.KillNeeded) continue;
                        break;
                    case FilterMode.Bosses:
                        if (r.Category != EntryCategory.Boss) continue;
                        break;
                    case FilterMode.Critters:
                        if (r.Category != EntryCategory.Critter) continue;
                        break;
                    case FilterMode.TownNpcs:
                        if (r.Category != EntryCategory.TownNpc) continue;
                        break;
                }

                if (rawQuery.Length > 0)
                {
                    bool match = r.Name.ToLowerInvariant().IndexOf(rawQuery, StringComparison.Ordinal) >= 0 ||
                                 (pyQuery.Length > 0 && r.FullPinyin.IndexOf(pyQuery, StringComparison.Ordinal) >= 0) ||
                                 (pyQuery.Length > 0 && r.Initials.IndexOf(pyQuery, StringComparison.Ordinal) >= 0) ||
                                 r.NetId.ToString(CultureInfo.InvariantCulture).IndexOf(idQuery, StringComparison.Ordinal) >= 0;
                    if (!match) continue;
                }

                filteredRows.Add(r);
            }

            int maxScroll = Math.Max(0, filteredRows.Count - MaxVisibleRows);
            if (scrollOffset > maxScroll) scrollOffset = maxScroll;
            if (filteredRows.Count > 0)
            {
                bool found = false;
                for (int i = 0; i < filteredRows.Count; i++)
                {
                    if (filteredRows[i].NetId == selectedNetId) { found = true; break; }
                }
                if (!found) selectedNetId = filteredRows[0].NetId;
            }
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (!visible || batch == null) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || font == null) return;

            hits.Clear();
            ClampWindow();
            panelBounds = new F5Rect(winX, winY, PanelW, PanelH);
            headerBounds = new F5Rect(winX, winY, PanelW, HeaderH);

            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, UiTheme.WinBorder, true, true);
            DrawText(batch, font, "怪物图鉴缺漏追踪器 · Bestiary", winX + 12f, winY + 6f, UiTheme.TitleText, 0.80f);

            DrawButton(batch, pixel, font, new F5Rect(winX + PanelW - 88f, winY + 5f, 48f, 20f), "刷新", false, HitKind.Refresh, 0);
            DrawButton(batch, pixel, font, new F5Rect(winX + PanelW - 32f, winY + 5f, 24f, 20f), "X", false, HitKind.Close, 0);
            batch.Draw(pixel, new Rectangle((int)winX + 10, (int)(winY + HeaderH), (int)PanelW - 20, 1), UiTheme.Divider);

            float x = winX + 12f;
            float y = winY + HeaderH + 8f;
            float innerW = PanelW - 24f;

            float pct = totalEntries > 0 ? (unlockedEntries * 100f / totalEntries) : 0f;
            int remain = Math.Max(0, totalEntries - unlockedEntries);
            F5Rect progBg = new F5Rect(x, y, innerW, 22f);
            batch.Draw(pixel, new Rectangle((int)progBg.X, (int)progBg.Y, (int)progBg.Width, (int)progBg.Height), UiTheme.FieldBg);
            batch.Draw(pixel, new Rectangle((int)progBg.X, (int)progBg.Y, (int)(progBg.Width * (pct / 100f)), (int)progBg.Height), UiTheme.TopAccent * 0.35f);
            string progTxt = "已解锁 " + unlockedEntries.ToString(CultureInfo.InvariantCulture) + " / " + totalEntries.ToString(CultureInfo.InvariantCulture) +
                             " (" + pct.ToString("0.0", CultureInfo.InvariantCulture) + "%) · 距万能晶塔差 " + remain.ToString(CultureInfo.InvariantCulture) + " 种";
            DrawText(batch, font, progTxt, progBg.X + 10f, progBg.Y + 3f, UiTheme.TextNormal, 0.70f);
            y += 28f;

            F5Rect searchRect = new F5Rect(x, y, 290f, 26f);
            hits.Add(new HitTarget { Rect = searchRect, Kind = HitKind.SearchBox });
            UiTheme.DrawGlassPanel(batch, pixel, searchRect, UiTheme.FieldBg, searchFocused ? UiTheme.TopAccent : UiTheme.FieldBorder, false, searchFocused);
            string dispSearch = string.IsNullOrEmpty(searchBuffer.Text) ? "搜索怪物名 / 拼音 / #ID…" : searchBuffer.Text;
            Color sCol = string.IsNullOrEmpty(searchBuffer.Text) ? UiTheme.TextMuted : UiTheme.TextNormal;
            DrawText(batch, font, dispSearch + (searchFocused && (Main.GameUpdateCount / 20) % 2 == 0 ? "|" : ""), searchRect.X + 8f, searchRect.Y + 5f, sCol, 0.68f);

            DrawButton(batch, pixel, font, new F5Rect(searchRect.X + searchRect.Width + 6f, y, 26f, 26f), "×", false, HitKind.SearchClear, 0);

            string progLabel = currentProgressOnly ? "✓ 仅当前进度" : "含困难模式";
            DrawButton(batch, pixel, font, new F5Rect(searchRect.X + searchRect.Width + 40f, y, 108f, 26f), progLabel, currentProgressOnly, HitKind.ToggleProgression, 0);

            int pinCnt = host != null && host.RareDropRadarHud != null ? host.RareDropRadarHud.PinnedBestiaryNpcCount : 0;
            if (pinCnt > 0)
            {
                DrawButton(batch, pixel, font, new F5Rect(x + innerW - 112f, y, 112f, 26f), "清雷达追踪(" + pinCnt.ToString(CultureInfo.InvariantCulture) + ")", false, HitKind.ClearRadarPins, 0);
            }
            y += 32f;

            string[] tabLabels = { "未解锁", "未满击杀", "全部", "Boss", "小动物", "城镇NPC" };
            float tx = x;
            for (int i = 0; i < tabLabels.Length; i++)
            {
                F5Rect tb = new F5Rect(tx, y, 78f, 24f);
                DrawButton(batch, pixel, font, tb, tabLabels[i], (int)filterMode == i, HitKind.FilterTab, i);
                tx += 84f;
            }
            DrawText(batch, font, "匹配 " + filteredRows.Count.ToString(CultureInfo.InvariantCulture) + " 条", x + innerW - 86f, y + 4f, UiTheme.TextMuted, 0.66f);
            y += 30f;

            float leftW = 330f;
            float bodyH = MaxVisibleRows * RowH + 4f;
            listBounds = new F5Rect(x, y, leftW, bodyH);
            UiTheme.DrawGlassPanel(batch, pixel, listBounds, UiTheme.PaneBg, UiTheme.PaneBorder, false, false);

            BestiaryRow selectedRow = null;
            for (int i = 0; i < MaxVisibleRows; i++)
            {
                int idx = scrollOffset + i;
                if (idx >= filteredRows.Count) break;
                BestiaryRow r = filteredRows[idx];
                if (r.NetId == selectedNetId) selectedRow = r;

                F5Rect rr = new F5Rect(listBounds.X + 2f, listBounds.Y + 2f + i * RowH, leftW - 4f, RowH - 1f);
                hits.Add(new HitTarget { Rect = rr, Kind = HitKind.SelectRow, Arg = r.NetId });
                bool isSel = r.NetId == selectedNetId;
                bool hover = rr.Contains(lastMouseUiX, lastMouseUiY);
                if (isSel) batch.Draw(pixel, new Rectangle((int)rr.X, (int)rr.Y, (int)rr.Width, (int)rr.Height), UiTheme.NavActiveBg);
                else if (hover) batch.Draw(pixel, new Rectangle((int)rr.X, (int)rr.Y, (int)rr.Width, (int)rr.Height), UiTheme.RowHoverBg);

                Color dotCol = r.UnlockState == BestiaryEntryUnlockState.NotKnownAtAll_0
                    ? new Color(240, 95, 95)
                    : (r.KillCount < r.KillNeeded ? UiTheme.Gold : new Color(100, 225, 130));
                batch.Draw(pixel, new Rectangle((int)rr.X + 7, (int)rr.Y + 9, 8, 8), dotCol);

                bool pinned = host != null && host.RareDropRadarHud != null && host.RareDropRadarHud.IsBestiaryNpcPinned(r.NetId);
                string dispName = r.Name.Length > 10 ? r.Name.Substring(0, 10) : r.Name;
                DrawText(batch, font, dispName, rr.X + 20f, rr.Y + 5f, isSel ? UiTheme.TopAccent : UiTheme.TextNormal, 0.66f);

                string tail = (pinned ? "[雷达] " : string.Empty) + r.KillCount.ToString(CultureInfo.InvariantCulture) + "/" + r.KillNeeded.ToString(CultureInfo.InvariantCulture);
                Vector2 tSz = font.MeasureString(tail) * 0.62f;
                DrawText(batch, font, tail, rr.X + rr.Width - tSz.X - 8f, rr.Y + 6f, pinned ? UiTheme.TopAccent : UiTheme.TextMuted, 0.62f);
            }

            if (filteredRows.Count == 0)
            {
                DrawText(batch, font, "当前筛选无结果", listBounds.X + 108f, listBounds.Y + 140f, UiTheme.TextMuted, 0.72f);
            }
            if (selectedRow == null && filteredRows.Count > 0)
            {
                for (int i = 0; i < filteredRows.Count; i++)
                {
                    if (filteredRows[i].NetId == selectedNetId) { selectedRow = filteredRows[i]; break; }
                }
            }

            F5Rect detailRect = new F5Rect(x + leftW + 10f, y, innerW - leftW - 10f, bodyH);
            DrawDetailPane(batch, pixel, font, detailRect, selectedRow);

            string footer = Main.GameUpdateCount < toastUntil ? toastText : "提示：点[雷达追踪]会在游戏世界内高亮并箭头指引该生物；左键掉落查百科，右键钉选清单。";
            DrawText(batch, font, footer, x + 2f, y + bodyH + 6f, UiTheme.TextMuted, 0.64f);
        }

        private void DrawDetailPane(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect area, BestiaryRow row)
        {
            UiTheme.DrawGlassPanel(batch, pixel, area, UiTheme.RowBg, UiTheme.PaneBorder, false, false);
            if (row == null)
            {
                DrawText(batch, font, "请在左侧选择一个图鉴条目", area.X + 115f, area.Y + 150f, UiTheme.TextMuted, 0.72f);
                return;
            }

            float cx = area.X + 14f;
            float cw = area.Width - 28f;
            float cy = area.Y + 12f;

            string stars = new string('★', Math.Max(0, Math.Min(5, row.RarityStars)));
            DrawText(batch, font, row.Name, cx, cy, UiTheme.TopAccent, 0.90f);
            DrawText(batch, font, "#" + row.NetId.ToString(CultureInfo.InvariantCulture) + "  " + stars, cx + cw - 120f, cy + 4f, UiTheme.Gold, 0.68f);
            cy += 28f;

            string stageText = GetUnlockStageText(row.UnlockState);
            DrawText(batch, font, "解锁阶段：" + stageText + (row.IsEvent ? "  [事件限定]" : string.Empty), cx, cy, UiTheme.TextMuted, 0.66f);
            cy += 22f;

            float kp = row.KillNeeded > 0 ? Math.Min(1f, row.KillCount / (float)row.KillNeeded) : 1f;
            F5Rect kBar = new F5Rect(cx, cy, cw, 20f);
            batch.Draw(pixel, new Rectangle((int)kBar.X, (int)kBar.Y, (int)kBar.Width, (int)kBar.Height), UiTheme.FieldBg);
            batch.Draw(pixel, new Rectangle((int)kBar.X, (int)kBar.Y, (int)(kBar.Width * kp), (int)kBar.Height), new Color(100, 225, 130) * 0.38f);
            int toBanner = Math.Max(0, 50 - row.KillCount);
            string kTxt = "击杀 " + row.KillCount.ToString(CultureInfo.InvariantCulture) + " / " + row.KillNeeded.ToString(CultureInfo.InvariantCulture) +
                          (row.Category == EntryCategory.Enemy && toBanner > 0 ? (" · 距旗帜差 " + toBanner.ToString(CultureInfo.InvariantCulture)) : "");
            DrawText(batch, font, kTxt, kBar.X + 8f, kBar.Y + 2f, UiTheme.TextNormal, 0.64f);
            cy += 28f;

            DrawText(batch, font, "出没条件：", cx, cy, UiTheme.TextMuted, 0.64f);
            cy += 18f;
            if (row.Tags.Count == 0)
            {
                DrawText(batch, font, "通用 / 特殊触发", cx, cy, UiTheme.TextNormal, 0.64f);
                cy += 20f;
            }
            else
            {
                float tagX = cx;
                for (int i = 0; i < row.Tags.Count; i++)
                {
                    string t = row.Tags[i];
                    float tw = font.MeasureString(t).X * 0.62f + 14f;
                    if (tagX + tw > cx + cw)
                    {
                        tagX = cx;
                        cy += 22f;
                    }
                    F5Rect chip = new F5Rect(tagX, cy, tw, 18f);
                    UiTheme.DrawGlassPanel(batch, pixel, chip, UiTheme.BtnIdleBg, UiTheme.BtnIdleBorder, false, false);
                    DrawText(batch, font, t, chip.X + 7f, chip.Y + 2f, UiTheme.TextNormal, 0.62f);
                    tagX += tw + 6f;
                }
                cy += 26f;
            }

            DrawText(batch, font, "掉落清单（左键查百科 / 右键钉选）：", cx, cy, UiTheme.TextMuted, 0.64f);
            cy += 18f;
            if (row.Drops.Count == 0)
            {
                DrawText(batch, font, "无常规掉落记录", cx, cy, UiTheme.TextMuted, 0.64f);
            }
            else
            {
                float dw = (cw - 8f) * 0.5f;
                float startY = cy;
                for (int i = 0; i < row.Drops.Count && i < 8; i++)
                {
                    DropEntry d = row.Drops[i];
                    int rIdx = i / 2;
                    int col = i % 2;
                    F5Rect dr = new F5Rect(cx + col * (dw + 8f), startY + rIdx * 28f, dw, 24f);
                    hits.Add(new HitTarget { Rect = dr, Kind = HitKind.DropRow, Arg = d.ItemId });
                    bool hover = dr.Contains(lastMouseUiX, lastMouseUiY);
                    UiTheme.DrawGlassPanel(batch, pixel, dr, hover ? UiTheme.BtnHoverBg : UiTheme.FieldBg, UiTheme.FieldBorder, false, false);
                    DrawItemIcon(batch, new F5Rect(dr.X + 4f, dr.Y + 2f, 20f, 20f), d.ItemId);
                    string iName = CraftTreeSharedData.GetItemName(d.ItemId);
                    if (iName.Length > 7) iName = iName.Substring(0, 7);
                    string rateStr = (d.Rate * 100f).ToString("0.##", CultureInfo.InvariantCulture) + "%";
                    DrawText(batch, font, iName, dr.X + 27f, dr.Y + 4f, UiTheme.TextNormal, 0.62f);
                    Vector2 rSz = font.MeasureString(rateStr) * 0.58f;
                    DrawText(batch, font, rateStr, dr.X + dr.Width - rSz.X - 6f, dr.Y + 5f, UiTheme.Gold, 0.58f);
                }
            }

            bool isPinned = host != null && host.RareDropRadarHud != null && host.RareDropRadarHud.IsBestiaryNpcPinned(row.NetId);
            F5Rect pinBtn = new F5Rect(cx, area.Y + area.Height - 36f, cw, 26f);
            DrawButton(batch, pixel, font, pinBtn, isPinned ? "取消雷达追踪此生物" : "雷达追踪此生物（世界高亮 + 方向箭头）", isPinned, HitKind.ToggleRadarPin, row.NetId);
        }

        private static void DrawItemIcon(SpriteBatch batch, F5Rect rect, int itemId)
        {
            if (itemId <= 0) return;
            try
            {
                Main.instance.LoadItem(itemId);
                if (TextureAssets.Item != null && itemId < TextureAssets.Item.Length && TextureAssets.Item[itemId] != null)
                {
                    Texture2D tex = TextureAssets.Item[itemId].Value;
                    if (tex != null && tex.Width > 0 && tex.Height > 0)
                    {
                        Rectangle src = Main.itemAnimations[itemId] != null
                            ? Main.itemAnimations[itemId].GetFrame(tex)
                            : tex.Bounds;
                        float maxDim = Math.Max(src.Width, src.Height);
                        float scale = Math.Min(1f, rect.Width / Math.Max(1f, maxDim));
                        float dw = src.Width * scale;
                        float dh = src.Height * scale;
                        Rectangle dst = new Rectangle(
                            (int)(rect.X + (rect.Width - dw) * 0.5f),
                            (int)(rect.Y + (rect.Height - dh) * 0.5f),
                            Math.Max(1, (int)dw),
                            Math.Max(1, (int)dh));
                        batch.Draw(tex, dst, src, Color.White);
                    }
                }
            }
            catch { }
        }

        private void DrawButton(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string text, bool active, HitKind kind, int arg)
        {
            hits.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = active ? UiTheme.BtnOnBg : (hover ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg);
            Color bd = active ? UiTheme.BtnOnBorder : (hover ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
            Color tc = active ? UiTheme.BtnOnText : UiTheme.TextNormal;
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, active);
            Vector2 sz = font.MeasureString(text) * 0.66f;
            DrawText(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, tc, 0.66f);
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            Utils.DrawBorderStringFourWay(batch, font, text ?? string.Empty, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private void ClampWindow()
        {
            float uiScale = Math.Max(0.5f, Main.UIScale);
            float sw = Main.screenWidth / uiScale;
            float sh = Main.screenHeight / uiScale;
            if (winX < 0f || winY < 0f)
            {
                winX = (sw - PanelW) * 0.5f;
                winY = (sh - PanelH) * 0.5f;
            }
            if (winX > sw - PanelW - ScreenMargin) winX = sw - PanelW - ScreenMargin;
            if (winY > sh - PanelH - ScreenMargin) winY = sh - PanelH - ScreenMargin;
            if (winX < ScreenMargin) winX = ScreenMargin;
            if (winY < ScreenMargin) winY = ScreenMargin;
        }

        private void SetToast(string text)
        {
            toastText = text;
            toastUntil = Main.GameUpdateCount + 210u;
        }

        private static string GetUnlockStageText(BestiaryEntryUnlockState state)
        {
            switch (state)
            {
                case BestiaryEntryUnlockState.CanShowPortraitOnly_1: return "已遇见 (1/4)";
                case BestiaryEntryUnlockState.CanShowStats_2: return "可见属性 (2/4)";
                case BestiaryEntryUnlockState.CanShowDropsWithoutDropRates_3: return "可见掉落 (3/4)";
                case BestiaryEntryUnlockState.CanShowDropsWithDropRates_4: return "完全解锁 (4/4)";
                default: return "未解锁 (0/4)";
            }
        }

        private static bool IsEventKey(string key)
        {
            return key.IndexOf("Events", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Invasion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("BloodMoon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Eclipse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Rain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Sandstorm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Blizzard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Halloween", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Christmas", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsHardmodeKey(string key)
        {
            return key.IndexOf("Hallow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Eclipse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("FrostMoon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("PumpkinMoon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Martian", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Lunar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   key.IndexOf("Pillar", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
