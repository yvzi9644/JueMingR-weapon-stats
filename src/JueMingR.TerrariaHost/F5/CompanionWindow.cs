using System;
using System.Collections.Generic;
using JueMingR.Features.Text;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.F5
{
    // The window owns selection, creation drafts and physical gestures. Item
    // previews and atomic commits belong to the Host, which revalidates current
    // native inventories; this surface never owns a detached consumable Item.
    internal sealed partial class CompanionWindow : ITextEditSession
    {
        internal const string ActionId = "companions.manage";
        private sealed class Control
        {
            internal string Key, Text, HotkeyId, ManualActionBaseKey, ManualActionReason;
            internal F5Rect Rect;
            internal bool Enabled = true, Selected, Off;
            internal Action Execute;
            internal int ItemType, Stack, Prefix=-1;
            internal ZoneKind TintKind;
            internal Player Portrait;
            internal F5Element Element;
            internal string Hint, Placeholder, StackText, Availability, StateText;
            internal bool Locked, Favorited;
            internal int LoadoutIcon = -1;
            internal int SwitchLoadout = -1;
            internal bool IsSlot, Owner;
            internal bool WeaponCandidate, ActiveWeapon;
            internal bool ActorOverlay,ActorState,ManualRecall,ManualRevive,ManualActionEnabled;
            internal long ActionVersion, ManualActionSession, ManualActionActivation, ManualActionEpoch;
            internal bool ManualActionMode;
            internal Func<bool,Action> ManualActionFactory;
            internal Player ManualActionBody;
            internal bool ModelSelector, TextOnly;
            internal int TeamIcon=-1;
            internal CompanionInventoryArea Area;
            internal int Slot;
            internal int EmptyIcon=-1, InventoryIcon;
            internal Guid ProfileId;
            internal bool Joined;
        }
        private readonly HostCompanions host;
        private readonly HostInputState input;
        private readonly Func<string, float, F5Size> measure;
        private readonly Func<string, float, F5Size> measureSource;
        private readonly Dictionary<string, F5Size> sizes70 = new Dictionary<string, F5Size>();
        private readonly Dictionary<string, F5Size> sizes65 = new Dictionary<string, F5Size>();
        private readonly ItemsRenderer renderer = new ItemsRenderer { ScaledTextOutline = true };
        private readonly PreparedItemIcons icons = new PreparedItemIcons();
        private readonly Terraria.Graphics.Renderers.LegacyPlayerRenderer portraits = new Terraria.Graphics.Renderers.LegacyPlayerRenderer();
        private readonly List<Control> controls = new List<Control>();
        private readonly List<F5Element> labels = new List<F5Element>();
        private readonly TextEditInput textInput;
        private readonly SingleLineEditView editView = new SingleLineEditView();
        private readonly F5HintLayout hint = new F5HintLayout();
        private readonly List<string> visibleStatuses = new List<string>();
        private readonly List<Guid> visibleIds = new List<Guid>();
        private readonly List<string> visibleNames = new List<string>();
        private readonly List<Player> visibleBodies = new List<Player>();
        private IReadOnlyList<CompanionProfile> shownNameProfiles;
        private int preparedGeneration = -1, previousProfileCount = -1, maximumLife, maximumMana;
        private long profileRevision, buybackRevision;
        private bool editing,memberJoined,memberRetiring,selectedTransfer,saveFailed;
        private long memberActivation;
        private string selectedUnavailable;
        private string displayedNotice;
        private F5Rect drawnNotice;
        private Vector2 armedPoint, repeatPoint;
        private HostCompanions.FishNotice fishNotice;
        private readonly System.Diagnostics.Stopwatch fishNoticeClock=new System.Diagnostics.Stopwatch();
        private string observedFeedback;
        private readonly System.Diagnostics.Stopwatch noticeClock = new System.Diagnostics.Stopwatch();
        private Player presentedOwner;
        private string presentedOwnerName;
        private Player selectedBody;
        private float rowHeight;
        private long viewDataEpoch, viewSession, hotkeyAnchorSession;
        private bool viewHasArchive;
        private string selectedLabel;
        private long editRevision = -1, caretRevision = -1;
        private string editComposition;
        private float editWidth = -1;
        private F5Element editElement;
        private TextEditBuffer editor;
        private string armedKey, notice;
        private Action armedExecute;
        private long armedActionVersion, manualActionVersion;
        private F5Rect panel, listView, bodyView, field;
        private F5Rect titleBar, ownerView, companionView;
        private int ownerOffset, ownerMaximum, ownerGearPage, companionGearPage;
        private bool hideOwner, toolbarOccupied;
        private bool OwnerHidden => SettingsPage || page == InventoryPage && hideOwner;
        private bool HandOccupied => host.HasItemGesture || Main.mouseItem?.IsAir == false;
        private float collapseShift;
        private readonly Dictionary<Guid,CompanionPreview> railPreviews=new Dictionary<Guid,CompanionPreview>();
        private bool previousRight;
        private int rightRepeat;
        private int splitDelay, splitCounter, splitSteps;
        private string rightSlot;
        private int ownerLifeMax, ownerManaMax;
        private string resourceStyle;
        private readonly CompanionPreview ownerPreview = new CompanionPreview(), companionPreview = new CompanionPreview();
        private readonly CompanionResourceDisplay resourceDisplay = new CompanionResourceDisplay();
        private F5Rect ownerHero, companionHero,ownerShowcase,companionShowcase,ownerShowcasePanel,companionShowcasePanel;
        private float sharedHeroHeight, sharedEquipmentHeight, sharedLifeHeight;
        private readonly List<F5Rect> actorHeaders=new List<F5Rect>();
        private readonly List<F5Rect> groups = new List<F5Rect>();
        private int selectedStatusLabel=-1,respawnLabel=-1, fishingPowerLabel=-1, displayedFishingPower=-1;
        private bool fishingPowerRow;
        private bool contentInvalidated;
        private const float AvatarSize=54, AvatarStep=62;
        private Vector2 requestedPosition, grabOffset, dragStartPosition;
        private bool dragging, userPositioned, dragStartPositioned;
        private Matrix matrix;
        private Vector2 screen, pointer;
        private Guid selected,pendingCreatedId;
        private string pendingCreatedName;
        private long pendingCreationToken;
        private bool archiveRetry, archiveCreate;
        private int backpackOffset;
        private int page, listOffset, bodyOffset, listMaximum, bodyMaximum, generation, armedGeneration, skin;
        private bool previousLeft, leftTail, rightTail, ready, confirmingReset;
        public TextEditBuffer Editor => editor ?? rename.Editor ?? aiInput.Editor ?? autoTeleportPopup.Editor ?? fishingPane?.Editor;
        // The shell sees any child editor. The password input adapter can
        // acquire only its own masked buffer.
        TextEditBuffer ITextEditSession.Editor => editor;
        internal bool Visible { get; private set; }
        internal bool Captured => dragging || armedKey != null || leftTail || rightTail || ModelDropdownOpen ||
            fishingPane?.Captured == true || nursePaymentPopup?.Captured == true || tintPopup.HasCapture;
        // A retired auto-teleport click is already filtered by physical source.
        // Retain its pointer tail without blanking co-bound keyboard actions.
        internal bool ClaimsMappedPointer => dragging || armedKey != null || leftTail && !autoTeleportLeftTail ||
            rightTail && !autoTeleportRightTail || ModelDropdownOpen || fishingPane?.Captured == true;
        internal bool BlocksOpenBagUse => Captured || Visible && (PasswordPromptVisible || SupplyPopupVisible ||
            autoTeleportPopup.Visible || nursePaymentPopup.Visible || tintPopup.Visible || fishingPane?.Visible == true ||
            Editor != null || weaponDraft != null || onceSelection.HasValue || rightSlot != null);
        internal bool Independent { get; private set; }
        internal bool Dragging { get { return dragging; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool OwnsTextToken => textInput.OwnsTextToken || rename.Input.OwnsTextToken || aiInput.OwnsTextToken ||
            autoTeleportPopup.OwnsTextToken || tintPopup.TextInput.OwnsTextToken || fishingPane?.OwnsTextToken == true;
        internal int LayoutBuilds { get; private set; }
        internal int ItemPresentationUpdates { get; private set; }
        internal Action<string, F5Rect> HotkeyClicked;
        internal Action<F5Rect> DrawKeyboard;
        internal Guid HotkeyProfile => Visible && SettingsPage ? selected : Guid.Empty;
        internal int HotkeyGeneration => generation;
        internal bool HasHotkeyAnchor(string id, F5Rect bounds) => Visible && ready && SettingsPage && !PasswordPromptVisible && !SupplyPopupVisible &&
            !autoTeleportPopup.Visible && !nursePaymentPopup.Visible && !tintPopup.Visible && fishingPane?.Visible != true &&
            hotkeyAnchorSession != 0 && hotkeyAnchorSession == host.DeletionViewSession &&
            (CurrentProfile()?.DataEpoch ?? 0) == viewDataEpoch &&
            controls.Exists(c => c.Enabled && c.HotkeyId == id && c.Rect.Equals(bounds));
        internal void BlockForHotkeyPopup(Vector2 point, int wheel)
        {
            rename.CancelEdit();
            pointer = point; OwnsPointer = true; ConsumeWheel = wheel != 0;
            armedKey = null; armedExecute = null; armedActionVersion = 0; rightSlot = null; rightRepeat = 0;
            previousLeft = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed;
            previousRight = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed;
            leftTail |= previousLeft; rightTail |= previousRight;
            ReleaseTails(previousLeft, previousRight, input.SampleFocused);
            hint.Hide();
        }
        private readonly bool showCompanionAiPages;
        internal CompanionWindow(HostCompanions host, HostInputState input, Func<string, float, F5Size> measure, bool showCompanionAiPages)
        {
            this.host = host; this.input = input; measureSource = measure; this.measure = MeasureCached;
            this.showCompanionAiPages = showCompanionAiPages;
            textInput = new TextEditInput(this, new PasswordClipboard());
            rename = new RenameInput(this);
            aiInput = new CompanionAiInput(this);
            autoTeleportPopup = new AutoTeleportPopup(this);
            nursePaymentPopup = new NursePaymentPopup(this);
            tintPopup = new EntityLabels.StylePopup(null, input);
        }
        internal void Toggle(F5Rect anchor)
        { ToggleCore(false); }
        internal void ToggleIndependent(HotkeyChord chord)
        {
            // Only an admitted mouse-primary opener owns that physical tail.
            // Keyboard open never steals an already-held world mouse gesture.
            if (chord?.MainKey == 256) leftTail = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed;
            if (chord?.MainKey == 257) rightTail = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed;
            ToggleCore(true);
        }
        private void ToggleCore(bool independent)
        {
            if (Visible) { if (PasswordPromptVisible) CancelPasswordPrompt(); else Close(); return; }
            Visible = true; Independent = independent; ready = false; notice = null; observedFeedback = host.Feedback;
            // The entry's release belongs to the entry. A held button cannot
            // become a fresh slot press when this upper surface appears.
            previousLeft = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed;
            previousRight = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed; rightRepeat=0; rightSlot=null;
            armedKey = null; armedExecute = null; armedActionVersion = 0; generation++;
        }
        internal bool Contains(float x, float y) => Visible && ready &&
            (panel.Contains(x, y) || SupplyPopupVisible && supplyPanel.Contains(x, y) || autoTeleportPopup.Contains(x, y) ||
                tintPopup.ContainsPointer(x, y) || fishingPane?.Contains(x, y) == true);
        internal void BeforeInput(bool active)
        {
            SyncViewSession();
            if (!active && editor != null) Close();
            RetireInvalidPasswordOwner();
            if (active && (!textInput.OtherTextOwner || rename.Input.OwnsTextToken || aiInput.OwnsTextToken ||
                autoTeleportPopup.OwnsTextToken || tintPopup.TextInput.OwnsTextToken)) SyncPasswordPrompt();
            rename.BeforeSample(active && Visible && !PasswordPromptVisible);
            textInput.BeforeSample(active && Visible);
            aiInput.BeforeSample(active && Visible && !PasswordPromptVisible);
            autoTeleportPopup.BeforeInput(active && Visible && !PasswordPromptVisible);
            if (tintPopup.Visible) tintPopup.BeforeInput(active && Visible && !PasswordPromptVisible);
            fishingPane?.BeforeInput(active && FishingPageVisible);
        }

        private void SyncViewSession()
        {
            long session = host.CreationSessionToken;
            bool hasArchive = host.ArchiveIdentityCurrent();
            if (viewSession == session && viewHasArchive == hasArchive) return;
            viewSession = session;
            viewHasArchive = hasArchive;

            // The shared roster and its selection can survive this transition.
            // Retire unsent UI work before sampling or dispatch, even before the
            // Host advances its token after the native file identity has changed.
            if (PasswordPromptVisible) RetirePasswordPrompt();
            CancelDrag();
            RetireConfigurationInput();
            rename.ForgetReceipts();
            SelectStorage(CompanionInventoryArea.Inventory, false);
            if (showCompanionAiPages)
            {
                RetireChatSession();
                RetireModelSession();
            }
            if (!hasArchive || pendingCreationToken != session)
            {
                pendingCreatedId = Guid.Empty;
                pendingCreatedName = null;
            }
            hotkeyAnchorSession = 0;
            fishNotice=null;
            drawnNotice=default;
            fishNoticeClock.Reset();
            notice = displayedNotice = null;
            observedFeedback = host.Feedback;
            noticeClock.Reset();
            hint.Hide();
            // Cancel the old press without inventing a release or dropping its tails.
            Invalidate();
        }

        internal void CloseWithParent() { if (!Independent) Close(); }
        internal void CancelForFocusLoss() { Close(); }
        private void CancelDrag()
        {
            if (!dragging) return;
            requestedPosition = dragStartPosition; userPositioned = dragStartPositioned;
            dragging = false;
        }
        internal void Close()
        {
            ClearConstructionView();
            CloseTint();
            shownZones = null;
            rename.CancelEdit();
            if (!Visible && !ready && editor == null) return;
            CancelDrag();
            CloseAiPresentation();
            RetireFishingPane();
            autoTeleportPopup.Close();
            nursePaymentPopup.Close();
            drawnNotice=default;
            Visible = false; ready = false; armedKey = null; armedExecute = null; armedActionVersion = 0; confirmingReset = false; deletionTarget = null; CloseSupplyPopup();
            CancelSelectionModes();
            SelectStorage(CompanionInventoryArea.Inventory, false);
            ResetPasswordPresentation();
            host.CancelItemGesture(); rightSlot=null; rightRepeat=0; ownerPreview.Clear(); companionPreview.Clear(); railPreviews.Clear(); resourceDisplay.ClearNumbers(); CancelEdit(); icons.Clear(); renderer.Dispose(); controls.Clear(); labels.Clear(); generation++;
            // Keep already owned physical tails until the shared trusted sample
            // observes release, including close, lost focus and world departure.
        }
        internal void RetireFailedInput()
        {
            // Unlike normal Close, the failed window no longer receives
            // Process samples. Its actual held tail moved to HostInputState.
            Close();
            leftTail=rightTail=autoTeleportLeftTail=autoTeleportRightTail=false;
            OwnsPointer=ConsumeLeft=ConsumeRight=ConsumeWheel=false;
            previousLeft=previousRight=true;
        }
        internal void PrepareLayout(Matrix transform, Vector2 physical) { PrepareCore(transform, physical, false); }
        internal void Prepare(Matrix transform, Vector2 physical) { PrepareCore(transform, physical, true); }
        private void PrepareCore(Matrix transform, Vector2 physical, bool resources)
        {
            PrepareWindow(transform, physical, resources);
            if (Visible && ready && page == GeneralPage) rename.Prepare();
            if (Visible && ready && !PasswordPromptVisible && IsAiPage(page)) PrepareAiInput();
            if (SupplyPopupVisible) PrepareSupplyPopup(resources);
            autoTeleportPopup.Prepare();
            nursePaymentPopup.Prepare();
            if (tintPopup.Visible) PrepareTint();
            PrepareFishingPane(transform, physical, resources);
        }
        private void PrepareWindow(Matrix transform, Vector2 physical, bool resources)
        {
            if (!Visible) return;
            SyncViewSession();
            RetireInvalidPasswordOwner();
            if (!Visible) return;
            if (PasswordPromptVisible)
            {
                if ((!resources || renderer.Refresh()) && transform.M11 > 0 && transform.M22 > 0) PreparePassword(transform, physical);
                return;
            }
            UpdateWeaponDraft();
            UpdateOnceSelection();
            if (SettingsPage && ready && (CurrentProfile()?.DataEpoch ?? 0) != viewDataEpoch) RetireConfigurationInput();
            if (resources && !renderer.Refresh() || transform.M11 <= 0 || transform.M22 <= 0) { Close(); return; }
            if (IsAiPage(page)) ObserveAiPage();
            Vector2 logical = physical / transform.M11;
            if (skin != renderer.Generation) { sizes70.Clear(); sizes65.Clear(); hint.Clear(); editRevision = -1; }
            if (skin != renderer.Generation || rowHeight == 0) rowHeight = Math.Max(34, measure("选择主要武器", .7f).Height + 14);
            // A readable native ten-slot row fixes the desired column width;
            // actual native segment rows and slot groups determine the height.
            // Current life, countdowns, item counts and saves never resize it.
            float width=Math.Min(104+2*Math.Max(10*CellStep+24,ToolbarWidth(false)+24),logical.X-24);
            float height=Math.Min(PreferredHeight(width,rowHeight),logical.Y-24);
            if (width < 520 || height < 270) { Close(); return; }
            // Keep the AI column anchored. The saved drag position is expressed
            // in expanded coordinates. Settings never write the backpack preference.
            collapseShift = OwnerHidden ? (width - 80) / 2 : 0;
            width -= collapseShift;
            // A change in viewport retires the unconfirmed grab. Clamp the
            // previous position in the new geometry, not the drag preview.
            if (dragging && (matrix != transform || screen != physical || skin != renderer.Generation)) CancelDrag();
            Vector2 origin = userPositioned ? requestedPosition : new Vector2((logical.X - width - collapseShift) / 2, (logical.Y - height) / 2);
            origin.X += collapseShift;
            var next = new F5Rect(Math.Max(12, Math.Min(logical.X - width - 12, origin.X)),
                Math.Max(12, Math.Min(logical.Y - height - 12, origin.Y)), width, height);
            if (ready && panel.Width == width && panel.Height == height && matrix == transform && screen == physical && skin == renderer.Generation && !ViewChanged() &&
                (panel.X != next.X || panel.Y != next.Y))
            {
                // A title drag translates the prepared cells without remeasuring
                // text, rebuilding inventory controls or changing either scroll.
                drawnNotice=default;
                Translate(next.X - panel.X, next.Y - panel.Y);
                generation++; preparedGeneration = generation;
                RefreshItemPresentation(resources); RefreshDynamicPresentation(); RefreshNotice(); return;
            }
            if (!panel.Equals(next) || matrix != transform || screen != physical || skin != renderer.Generation)
            { drawnNotice=default; armedKey = null; armedExecute = null; armedActionVersion = 0; rightSlot = null; generation++; }
            panel = next; matrix = transform; screen = physical; skin = renderer.Generation;
            float row = rowHeight;
            titleBar = new F5Rect(panel.X + 8, panel.Y + 4, width - 56, row);
            listView = new F5Rect(panel.X + 10, panel.Y + row + 8, AvatarSize, height - row - AvatarSize - 26);
            bodyView = new F5Rect(listView.Right + 12, listView.Y, panel.Right - listView.Right - 28, panel.Bottom - listView.Y - 12);
            float half = (bodyView.Width - 12) / 2;
            ownerView = OwnerHidden ? default : new F5Rect(bodyView.X, bodyView.Y, half, bodyView.Height);
            companionView = OwnerHidden ? bodyView : new F5Rect(bodyView.X + half + 12, bodyView.Y, half, bodyView.Height);
            RefreshStorage();
            if (ready && !ViewChanged()) { RefreshItemPresentation(resources); RefreshDynamicPresentation(); RefreshNotice(); PrepareEditPresentation(); return; }
            // Only a structural projection/identity change retires an armed button.
            // Visible item values refresh in place on the fast path above.
            var pressed=armedKey==null?null:controls.Find(c=>c.Key==armedKey);
            controls.Clear(); labels.Clear(); groups.Clear(); actorHeaders.Clear(); supplyAnchor=null; autoTeleportAnchor=null; nursePaymentAnchor=null;
            configurationNameRect=default(F5Rect); configurationViewport=bodyView; selectedStatusLabel=respawnLabel=-1; icons.BeginVisibleSet();
            Button("close", "×", new F5Rect(panel.Right - 40, panel.Y + 4, 30, row), Close);
            BuildList(row);
            viewDataEpoch = CurrentProfile()?.DataEpoch ?? 0;
            Button("create", "＋", new F5Rect(listView.X, panel.Bottom - AvatarSize - 12, AvatarSize, AvatarSize), StartCreation, host.CanCreate);
            DrawPageButtons(row);
            float titleRoom = titleBar.Width - 4;
            float toggleX = titleBar.Right - 30;
            if (page == InventoryPage)
            {
                toggleX = Math.Min(panel.X + 88, toggleX);
                titleRoom = toggleX - panel.X - 14;
            }
            if (titleRoom >= measure("AI 队友", .7f).Width)
                Text("AI 队友", new F5Rect(panel.X + 12, panel.Y + 4, titleRoom, row));
            if (page == InventoryPage)
            {
                var collapse = Button("toggle-owner", OwnerHidden ? "»" : "«", new F5Rect(toggleX, panel.Y + 4, 30, row),
                    () => { hideOwner = !hideOwner; rightSlot = null; Invalidate(); });
                collapse.Hint = OwnerHidden ? "展开玩家背包" : "收起玩家背包";
            }
            var retiredHeads=new List<Guid>();foreach(var id in railPreviews.Keys)if(!controls.Exists(c=>c.ProfileId==id))retiredHeads.Add(id);foreach(var id in retiredHeads)railPreviews.Remove(id);
            int bodyControlStart = controls.Count, bodyLabelStart = labels.Count;
            bodyOffsetClamped = false;
            fishingPowerLabel = displayedFishingPower = -1;
            BuildSelected(row);
            if (bodyOffsetClamped)
            {
                // Content height is independent of the scroll offset. Shrinking
                // content can clamp that offset only after the first projection;
                // replace those cells now, before hit testing or caching its epoch.
                controls.RemoveRange(bodyControlStart, controls.Count - bodyControlStart);
                labels.RemoveRange(bodyLabelStart, labels.Count - bodyLabelStart);
                icons.BeginVisibleSet(); groups.Clear(); actorHeaders.Clear(); supplyAnchor=null; autoTeleportAnchor=null; nursePaymentAnchor=null;
                selectedStatusLabel=respawnLabel=-1; bodyOffsetClamped = false;
                fishingPowerLabel = displayedFishingPower = -1;
                BuildSelected(row);
            }
            if (host.CanRetryArchive)
            {
                const string retryText="重试读取";
                float retryWidth=ConfigurationWidth(retryText);
                float retryX = panel.X + (page == InventoryPage ? 124 : 102);
                var retry = Button("retry-archive",retryText,new F5Rect(retryX + retryWidth <= titleBar.Right ? retryX : bodyView.X,
                    retryX + retryWidth <= titleBar.Right ? panel.Y + 4 : bodyView.Y,retryWidth,row),
                    host.RetryArchive);
                retry.Hint = host.ArchiveNotice;
            }
            icons.EndVisibleSet(); if (resources) icons.Prepare(); if(pressed!=null) { var replacement=controls.Find(c=>c.Key==pressed.Key); if(replacement==null||!replacement.Enabled||!replacement.Rect.Equals(pressed.Rect)){armedKey=null;armedExecute=null;armedActionVersion=0;generation++;} }
            ready = true; LayoutBuilds++; contentInvalidated=false; CaptureView(); RefreshDynamicPresentation(); RefreshNotice(); PrepareEditPresentation();
        }
        private void BuildList(float row)
        {
            var profiles = host.Profiles;
            if(pendingCreatedId!=Guid.Empty) {
                if(pendingCreationToken!=host.CreationSessionToken){pendingCreatedId=Guid.Empty;pendingCreatedName=null;}
                else {selected=pendingCreatedId;for(int i=0;i<profiles.Count;i++)if(profiles[i].Id==pendingCreatedId){pendingCreatedId=Guid.Empty;pendingCreatedName=null;break;}}
            }
            int visible = Math.Max(1, (int)(listView.Height / AvatarStep));
            listMaximum = Math.Max(0, profiles.Count - visible); listOffset = Math.Max(0, Math.Min(listOffset, listMaximum));
            if (profiles.Count == 0)
            {
                if (pendingCreatedId == Guid.Empty && selected != Guid.Empty)
                {
                    RetireConfigurationInput(); CancelSelectionModes(); RetireChatTarget();
                    selected = Guid.Empty; SelectStorage(CompanionInventoryArea.Inventory, false);
                }
                return;
            }
            bool found = false; for (int i = 0; i < profiles.Count; i++) if (profiles[i].Id == selected) found = true;
            if (!found && pendingCreatedId==Guid.Empty)
            {
                RetireConfigurationInput(); CancelSelectionModes(); RetireChatTarget();
                selected = profiles[0].Id; SelectStorage(CompanionInventoryArea.Inventory, false);
            }
            for (int i = listOffset; i < Math.Min(profiles.Count, listOffset + visible); i++)
            {
                var profile = profiles[i]; Guid id = profile.Id;
                var rect = new F5Rect(listView.X, listView.Y + (i - listOffset) * AvatarStep, AvatarSize, AvatarSize);
                string label = host.ProfileLabel(profile);
                var c = Button("profile:" + id, label, rect, () => SelectProfile(id), true, selected == id);
                c.Portrait = host.GetBody(id); c.ProfileId=id; c.Joined=host.IsJoined(id);
                c.Hint = label + "\n" + host.Status(id);
                c.Element = null;

            }
        }
        private void SelectProfile(Guid id)
        { host.CancelItemGesture(); CancelSelectionModes(); RetireConfigurationInput(); RetireChatTarget(); pendingCreatedId=Guid.Empty;pendingCreatedName=null; selected = id; backpackOffset = 0; rightSlot = null; rightRepeat = 0; SelectStorage(CompanionInventoryArea.Inventory, false); bodyOffset = 0; notice = null; Invalidate(); }
        private void SelectPage(int value)
        {
            // This also covers direct navigation from another view. Hidden
            // pages must stay unreachable through the window's page selector.
            if (page == value || !PageAvailable(value)) return;
            if (page == InventoryPage) backpackOffset = bodyOffset;
            if (IsAiPage(page) || IsAiPage(value)) host.CancelItemGesture();
            rightSlot = null; rightRepeat = 0;
            CancelSelectionModes(); RetireConfigurationInput(); LeaveAiPage(); page = value; bodyOffset = value == InventoryPage ? backpackOffset : 0; notice = null; Invalidate();
        }
        private void Invalidate() { armedKey = null; armedExecute = null; armedActionVersion = 0; generation++; }
        private void Translate(float x, float y)
        {
            panel = panel.Offset(x, y); listView = listView.Offset(x, y); bodyView = bodyView.Offset(x, y);
            titleBar = titleBar.Offset(x, y); field = field.Offset(x, y); contentY += y;
            ownerView = ownerView.Offset(x,y); companionView = companionView.Offset(x,y); ownerHero = ownerHero.Offset(x,y); companionHero = companionHero.Offset(x,y);
            ownerShowcase=ownerShowcase.Offset(x,y);companionShowcase=companionShowcase.Offset(x,y);
            ownerShowcasePanel=ownerShowcasePanel.Offset(x,y);companionShowcasePanel=companionShowcasePanel.Offset(x,y);
            configurationViewport=configurationViewport.Offset(x,y);
            configurationNameRect=configurationNameRect.Offset(x,y);
            if (IsAiPage(page)) TranslateAiPage(x, y);
            ownerToolbarView=ownerToolbarView.Offset(x,y);companionToolbarView=companionToolbarView.Offset(x,y);
            for(int i=0;i<actorHeaders.Count;i++)actorHeaders[i]=actorHeaders[i].Offset(x,y);
            for(int i=0;i<groups.Count;i++) groups[i]=groups[i].Offset(x,y);
            foreach (var c in controls) { c.Rect = c.Rect.Offset(x, y); if (c.Element != null) c.Element = Move(c.Element, x, y); }
            for (int i = 0; i < labels.Count; i++) labels[i] = Move(labels[i], x, y);
            if (editElement != null) editElement = Move(editElement, x, y);
            hint.Hide();
        }
        private static F5Element Move(F5Element element, float x, float y)
        { return new F5Element(element.Kind, element.Rect.Offset(x, y), element.Text, element.TextSize, element.TextScale,
            element.Command, element.HotkeyTarget, element.Description, element.HintRect.Offset(x, y)); }
        private F5Size MeasureCached(string text, float scale)
        {
            if (scale != .7f && scale != .65f) return MeasureOutlined(text, scale);
            var cache = scale == .7f ? sizes70 : sizes65; F5Size size;
            if (!cache.TryGetValue(text, out size))
            { if (cache.Count >= 256) cache.Clear(); cache[text] = size = MeasureOutlined(text, scale); }
            return size;
        }
        private F5Size MeasureOutlined(string text, float scale)
        {
            // The shell measure includes the old fixed two-logical-pixel border.
            // Keep the same glyph bounds, replacing only that local expansion;
            // buttons, password caret/selection and hints then agree with Draw.
            var size = measureSource(text, scale);
            return new F5Size(size.Width - 4 + 2 * scale, size.Height - 4 + 2 * scale,
                size.OffsetX + 2 - scale, size.OffsetY + 2 - scale);
        }
        // Structural facts alone invalidate geometry. Slot values and current
        // resource values have independent presentation updates; neither an
        // unrelated count change nor a save message retires an armed button.
        private bool ViewChanged()
        {
            if (page == InventoryPage && (toolbarOccupied != HandOccupied || buybackRevision != host.BuybackRevision)) return true;
            if (contentInvalidated || preparedGeneration != generation || editing != (editor != null) || !ReferenceEquals(presentedOwner,Main.LocalPlayer) ||
                presentedOwnerName != Main.LocalPlayer?.name || archiveRetry != host.CanRetryArchive || archiveCreate != host.CanCreate) return true;
            var deletions = host.Deletions;
            bool deletionsChanged = !ReferenceEquals(shownDeletions, deletions);
            if (SettingsPage && (deletionsChanged || page == ActionPage && (ZonesChanged || ConstructionViewChanged()))) return true;
            var profiles = host.Profiles;
            if (profiles.Count != previousProfileCount) return true;
            // Labels depend on offscreen profiles and tombstones. Only a new
            // snapshot can change these captions; never scan names on steady frames.
            bool checkLabels = deletionsChanged || !ReferenceEquals(shownNameProfiles, profiles);
            for (int i = 0; i < visibleIds.Count; i++)
            {
                int index = listOffset + i;
                if (index >= profiles.Count || profiles[index].Id != visibleIds[i] ||
                    checkLabels && host.ProfileLabel(profiles[index]) != visibleNames[i] ||
                    !ReferenceEquals(host.GetBody(profiles[index].Id), visibleBodies[i])) return true;
            }
            var profile = CurrentProfile(); var body = host.GetBody(selected);
            if (checkLabels && (profile == null ? null : host.ProfileLabel(profile)) != selectedLabel) return true;
            if (page == InventoryPage && fishingPowerRow != (profile != null && host.IsFishing(profile.OwnerId, selected))) return true;
            if (SettingsPage && profile != null &&
                (shownRenameBlock != host.RenameBlock(profile) || shownFishing != host.IsFishing(profile.OwnerId, profile.Id) ||
                    fishingPage && shownFishingReady != host.CanStartFishing(profile.OwnerId, profile.Id))) return true;
            bool retiring=host.RecallPending(selected);
            if ((profile?.DataEpoch??0)!=viewDataEpoch || page != InventoryPage && (profile?.Revision ?? 0) != profileRevision ||
                (page != InventoryPage||retiring) && host.SaveFailed(selected)!=saveFailed || retiring!=memberRetiring ||
                !ReferenceEquals(body, selectedBody) || host.IsJoined(selected)!=memberJoined ||
                host.ActivationGeneration(selected)!=memberActivation || selectedTransfer != host.CanTransfer(selected)) return true;
            if (resourceStyle != (Main.ResourceSetsManager?.ActiveSetKeyName??"Default") || ownerLifeMax != (Main.LocalPlayer?.statLifeMax2??0) || ownerManaMax != (Main.LocalPlayer?.statManaMax2??0) || body != null && (maximumLife != body.statLifeMax2 || maximumMana != body.statManaMax2)) return true;
            shownNameProfiles = profiles;
            shownDeletions = deletions;
            return false;
        }
        private void ShowNotice(string message)
        {
            if (String.IsNullOrEmpty(message)) return;
            notice = message;
            noticeClock.Restart();
        }
        // A normal action result has its own short lifetime. Let it finish
        // and let overlapping popups close before acknowledging a stored event.
        private bool CanDisplayFishNotice() => fishNotice!=null && String.IsNullOrEmpty(displayedNotice) &&
            !ModelDropdownOpen && !SupplyPopupVisible && !autoTeleportPopup.Visible && !nursePaymentPopup.Visible && !tintPopup.Visible &&
            fishingPane?.Visible!=true && !PasswordPromptVisible && Editor==null && !hint.Visible &&
            (fishNoticeClock.IsRunning ? host.FishNoticeVisible(fishNotice) : ReferenceEquals(fishNotice,host.PendingFishNotice()));

        private F5Rect NoticeBounds(bool fish)
        {
            if(fish)return new F5Rect(panel.X+12,bodyView.Bottom-58,panel.Width-24,54);
            if(String.IsNullOrEmpty(displayedNotice))return default;
            float width = Math.Min(bodyView.Width - 12, measure(displayedNotice, .65f).Width + 24);
            return new F5Rect(bodyView.X + (bodyView.Width - width) / 2, bodyView.Bottom - 34, width, 30);
        }

        private void CancelCoveredPress()
        {
            // A pointer can leave the button and come back after a notice
            // has already expired. Check both origins even between samples.
            bool covered=drawnNotice.Contains(pointer.X,pointer.Y);
            if(covered || drawnNotice.Contains(armedPoint.X,armedPoint.Y))
            { armedKey=null; armedExecute=null; armedActionVersion=0; }
            if(covered || drawnNotice.Contains(repeatPoint.X,repeatPoint.Y))
            { rightSlot=null; rightRepeat=0; }
            if(covered)hint.Hide();
        }

        private void RefreshNotice()
        {
            if (observedFeedback != host.Feedback)
            {
                observedFeedback = host.Feedback;
                ShowNotice(observedFeedback);
            }
            if (noticeClock.ElapsedMilliseconds >= 3500) { notice = null; noticeClock.Reset(); }
            displayedNotice = notice;
            if(fishNoticeClock.ElapsedMilliseconds>=3500)
            {
                fishNotice=null;
                fishNoticeClock.Reset();
            }
            if(!fishNoticeClock.IsRunning)fishNotice=host.PendingFishNotice();
        }
        private void CaptureView()
        {
            resourceStyle=Main.ResourceSetsManager?.ActiveSetKeyName??"Default"; ownerLifeMax=Main.LocalPlayer?.statLifeMax2??0; ownerManaMax=Main.LocalPlayer?.statManaMax2??0; presentedOwner=Main.LocalPlayer;presentedOwnerName=Main.LocalPlayer?.name; preparedGeneration = generation; editing = editor != null;
            toolbarOccupied = HandOccupied;
            buybackRevision = host.BuybackRevision;
            archiveRetry=host.CanRetryArchive;archiveCreate=host.CanCreate;
            shownDeletions = host.Deletions;
            var profiles = host.Profiles; shownNameProfiles = profiles; previousProfileCount = profiles.Count;
            visibleIds.Clear(); visibleNames.Clear(); visibleStatuses.Clear(); visibleBodies.Clear();
            int count = Math.Max(1, (int)(listView.Height / AvatarStep));
            for (int i = listOffset; i < Math.Min(profiles.Count, listOffset + count); i++)
            { var p = profiles[i]; visibleIds.Add(p.Id); visibleNames.Add(host.ProfileLabel(p)); visibleStatuses.Add(host.Status(p.Id)); visibleBodies.Add(host.GetBody(p.Id)); }
            var profile = CurrentProfile();
            selectedLabel = profile == null ? null : host.ProfileLabel(profile);
            profileRevision = profile?.Revision ?? 0; selectedBody = host.GetBody(selected); memberJoined=host.IsJoined(selected);
            shownFishing = SettingsPage && profile != null && host.IsFishing(profile.OwnerId, profile.Id);
            shownFishingReady = SettingsPage && fishingPage && profile != null && host.CanStartFishing(profile.OwnerId, profile.Id);
            memberRetiring=host.RecallPending(selected);memberActivation=host.ActivationGeneration(selected);saveFailed=host.SaveFailed(selected);
            if (selectedBody != null) { maximumLife = selectedBody.statLifeMax2; maximumMana = selectedBody.statManaMax2; }
        }
        private Control Button(string key, string text, F5Rect rect, Action action, bool enabled = true, bool selectedValue = false, bool off = false)
        {
            var c = new Control { Key = key + "/" + selected + "/" + viewDataEpoch, Text = text, Rect = rect, Execute = action, Enabled = enabled, Selected = selectedValue, Off = off,
                Element = new F5Element(F5ElementKind.Button, rect, text, measure(text, .7f), .7f, F5Command.None) };
            controls.Add(c); return c;
        }
        private void Text(string text, F5Rect rect, float scale = .7f)
        {
            if (string.IsNullOrEmpty(text)) return;
            labels.Add(new F5Element(F5ElementKind.Text, rect, text, default(F5Size), scale, F5Command.None));
        }
        internal void Process(bool active, KeyboardState keys, Vector2 point, Matrix transform, Vector2 physical, bool focused, int wheel)
        { ProcessCore(active, keys, point, transform, physical, focused, wheel, true); }
        internal void ProcessLayoutInput(bool active, KeyboardState keys, Vector2 point, Matrix transform, Vector2 physical, bool focused, int wheel)
        { ProcessCore(active, keys, point, transform, physical, focused, wheel, false); }
        private void ProcessCore(bool active, KeyboardState keys, Vector2 point, Matrix transform, Vector2 physical, bool focused, int wheel, bool resources)
        {
            SyncViewSession();
            RetireInvalidPasswordOwner();
            pointer = point; OwnsPointer = ConsumeWheel = false;
            bool left = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed, right = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed;
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            bool wasEditing = editor != null || rename.Editor != null || aiInput.Editor != null;
            if (page == ChatPage) chatInputShift = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
            if ((!active || !focused) && editor != null) CancelEdit();
            textInput.AfterSample(active && Visible && focused, null, keys, focused);
            rename.Input.AfterSampleForImportName(active && Visible && focused && !PasswordPromptVisible, keys, focused, input);
            aiInput.AfterSample(active && Visible && focused && !PasswordPromptVisible, keys, focused);
            if (!active || !focused)
            {
                if (!focused) CancelForFocusLoss(); else Close();
                autoTeleportPopup.SampleInactive(keys, focused);
                previousLeft = focused ? left : true; ReleaseTails(left, right, focused); return;
            }
            if (!Visible) { autoTeleportPopup.SampleInactive(keys, focused); previousLeft = left; ReleaseTails(left, right, true); return; }
            if (PasswordPromptVisible)
            {
                PrepareCore(transform, physical, resources);
                ProcessPasswordInput(point, left, right, wheel);
                return;
            }
            bool hadSupplyPopup = SupplyPopupVisible;
            if (hadSupplyPopup)
            {
                PrepareCore(transform, physical, resources);
                if (ProcessSupplyPopup(point, left, right, wheel, resources)) return;
            }
            host.ValidateItemGesture();
            host.ValidateResearchView();
            if (!panel.Contains(point.X, point.Y)) rightSlot = null;
            bool hadModelDropdown = ModelDropdownOpen;
            if (!hadSupplyPopup) PrepareCore(transform, physical, resources);
            if (tintPopup.Visible && ProcessTint(point, left, right, wheel)) return;
            if (autoTeleportPopup.Process(keys, point, left, right, wheel) ||
                nursePaymentPopup.Process(point, left, right, wheel)) return;
            if (ProcessFishingPane(keys, point, focused, wheel, left, right)) return;
            bool escape = !wasEditing && Editor == null && input.Hotkeys.IsNew((int)Keys.Escape);
            if (ProcessModelDropdown(point, left, right, wheel, escape))
            { if (Visible) PrepareCore(transform, physical, resources); return; }
            if (hadModelDropdown)
            {
                // An invalidated anchor still owns the dismissal sample.
                ConsumeWheel = wheel != 0;
                OwnsPointer = true;
                if (left) { leftTail = true; input.ClaimUiMousePress(256); }
                if (right) { rightTail = true; input.ClaimUiMousePress(257); }
                ReleaseTails(left, right, true); previousLeft = left; previousRight = right;
                return;
            }
            if (escape)
            {
                input.ConsumeCancellation((int)Keys.Escape);
                if (host.HasItemGesture)
                {
                    host.CancelItemGesture();
                    rightSlot = null;
                    Invalidate();
                    previousLeft = left; previousRight = right;
                }
                else Close();
                ReleaseTails(left, right, true);
                return;
            }
            bool wasDragging = dragging;
            if (dragging)
            {
                leftTail = true;
                if (left) { requestedPosition = point - grabOffset - new Vector2(collapseShift, 0); PrepareCore(transform, physical, resources); }
                else { dragging = false; requestedPosition = new Vector2(panel.X - collapseShift, panel.Y); }
            }
            OwnsPointer = Captured || Contains(point.X, point.Y);
            if (OwnsPointer) { if (left) leftTail = true; if (right) rightTail = true; }
            // Input can run more often than drawing. Only the last submitted
            // notice occludes controls, not the unread queue or its timer.
            // Retire the covered press/repeat, preserving any real item draft.
            if (drawnNotice.Contains(point.X,point.Y))
            {
                CancelCoveredPress();
                ConsumeWheel = wheel != 0;
                ReleaseTails(left,right,true); previousLeft=left; previousRight=right;
                return;
            }
            if (wheel != 0 && Contains(point.X, point.Y))
            {
                if (rename.Editor != null) rename.CancelEdit();
                if (!dragging && (page != InventoryPage || !ScrollToolbar(point, wheel)))
                {
                    if (listView.Contains(point.X, point.Y)) listOffset = Math.Max(0, Math.Min(listMaximum, listOffset - Math.Sign(wheel)));
                    else if (page == InventoryPage && ownerView.Contains(point.X, point.Y)) ownerOffset = Math.Max(0, Math.Min(ownerMaximum, ownerOffset - Math.Sign(wheel) * 48));
                    else if (IsAiPage(page)) ScrollAiPage(point, wheel);
                    else if ((page == InventoryPage?bodyView:ConfigurationScrollView).Contains(point.X, point.Y)) bodyOffset = Math.Max(0, Math.Min(bodyMaximum, bodyOffset - Math.Sign(wheel) * 48));
                }
                ConsumeWheel = true; Invalidate(); PrepareCore(transform, physical, resources);
            }
            Control hit = null;
            if (ready) foreach (var c in controls) if (c.Enabled && c.Rect.Contains(point.X, point.Y)) { hit = c; break; }
            if (hit == null && ready && page == ChatPage) hit = HitChatProcess(point);
            ProcessItemInput(hit, keys, left, right, wasDragging,resources);
            if (left && !previousLeft && !wasDragging && !(hit?.IsSlot ?? false))
            {
                if (hit != null && (hit == renameField || hit == renameConfirm)) input.ClaimUiMousePress(256);
                if (rename.Editor != null && hit != renameField && (hit == null || hit != renameConfirm) && !(hit == null && titleBar.Contains(point.X, point.Y)))
                {
                    // Dismissal cannot also arm a destructive control underneath.
                    rename.CancelEdit();
                    if (hit != null && !hit.Key.StartsWith("profile:", StringComparison.Ordinal) &&
                        !hit.Key.StartsWith("inventory/", StringComparison.Ordinal) && !hit.Key.StartsWith("close/", StringComparison.Ordinal) &&
                        !hit.Key.StartsWith("configuration-", StringComparison.Ordinal)) hit = null;
                }
                if (hit != null && (ReferenceEquals(hit, autoTeleportAnchor) || hit.ManualRecall || hit.TintKind != ZoneKind.None))
                    ClaimAutoTeleportClick(left, right);
                if (hit?.ModelSelector == true) input.ClaimUiMousePress(256);
                if (hit == null && ready && titleBar.Contains(point.X, point.Y))
                {
                    dragStartPosition = requestedPosition; dragStartPositioned = userPositioned;
                    requestedPosition = new Vector2(panel.X - collapseShift, panel.Y); grabOffset = point - new Vector2(panel.X, panel.Y);
                    dragging = userPositioned = true; armedKey = null; armedExecute = null; armedActionVersion = 0;
                }
                else
                {
                    armedPoint=point;
                    armedKey = hit?.Key; armedGeneration = generation;
                    armedExecute = hit?.Execute;
                    armedActionVersion = hit?.ActionVersion ?? 0;
                    if (hit == null && aiInput.Editor != null) BlurAiInput();
                }
            }
            if (!wasDragging && !left && previousLeft && armedKey != null && armedGeneration == generation &&
                hit?.Key == armedKey && hit.ActionVersion == armedActionVersion)
            {
                var execute = armedExecute; armedKey = null; armedExecute = null; armedActionVersion = 0;
                execute?.Invoke();
                if (Visible) PrepareCore(transform, physical, resources);
            }
            ReleaseTails(left, right, true); previousLeft = left; previousRight = right; PrepareHint();
        }
        private void ReleaseTails(bool left, bool right, bool focused)
        {
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            if (!focused) return;
            if (!left) { leftTail = autoTeleportLeftTail = false; armedKey = null; armedExecute = null; armedActionVersion = 0; }
            if (!right) rightTail = autoTeleportRightTail = false;
        }
        public bool RequestFinish()
        {
            if (editor == null) return true;
            return textInput.Submit(SubmitPassword);
        }
        private bool SubmitPassword()
        {
            if (!host.SubmitPassword(passwordToken, editor.Text))
            { passwordError = host.Feedback; return false; }
            RetirePasswordPrompt();
            return true;
        }
        public void CancelEdit()
        {
            textInput.Release(true);
            editor = null;
            textInput.ForgetRetiredDraft();
            editComposition = null; editRevision = -1; editElement = null;
        }
        public void PreserveUncommittedInput(TextEditBuffer value) { }
        private void PrepareEditPresentation()
        {
            if (editor == null || field.Width <= 0) { editElement = null; return; }
            string composition = new string('•', textInput.Composition.Length);
            if (editRevision == editor.Revision && caretRevision == editor.CaretRevision && editComposition == composition && editWidth == field.Width &&
                editElement != null && editElement.Rect.X == field.X + 6 && editElement.Rect.Y == field.Y + (field.Height - editView.Size.Height) / 2) return;
            // The prepared view and text metrics cache retain only mask glyphs,
            // including the native IME composition preview.
            var display = new TextEditBuffer(new string('•', editor.Text.Length), true, 1024, 1024, "");
            display.MoveTo(editor.Anchor); display.MoveTo(editor.Caret, true);
            editView.Prepare(display, composition, field.Width - 12, measure);
            editElement = new F5Element(F5ElementKind.Text, new F5Rect(field.X + 6, field.Y + (field.Height - editView.Size.Height) / 2,
                editView.Size.Width, editView.Size.Height), editView.Text, editView.Size, .7f, F5Command.None);
            editRevision = editor.Revision; caretRevision = editor.CaretRevision; editComposition = composition; editWidth = field.Width;
        }
        private void PrepareHint()
        {
            if (ModelDropdownOpen || SupplyPopupVisible && supplyPanel.Contains(pointer.X, pointer.Y) ||
                autoTeleportPopup.Contains(pointer.X, pointer.Y) || tintPopup.ContainsPointer(pointer.X, pointer.Y)) { hint.Hide(); return; }
            string hintText = null; F5Rect target = default(F5Rect);
            if (fishingPane?.Visible == true) hintText = fishingPane.Hint(pointer.X, pointer.Y, out target);
            if (Visible && ready && Editor == null && !Captured && fishingPane?.Visible != true) foreach (var c in controls)
                if (c.Hint != null && c.Rect.Contains(pointer.X, pointer.Y)) { hintText = c.Hint; target = c.Rect; break; }
            if (Visible && ready && SettingsPage && hintText == null && Editor == null && !Captured)
                foreach (var label in labels)
                    if (label.Description != null && label.HintRect.Contains(pointer.X, pointer.Y))
                    { hintText = label.Description.Text; target = label.HintRect; break; }
            if (hintText == null && Editor == null && !Captured && fishingPane != null)
                hintText = fishingPane.Hint(pointer.X, pointer.Y, out target);
            hint.Prepare(hintText, target, new F5Rect(8, 8, screen.X / matrix.M11 - 16, screen.Y / matrix.M11 - 16), renderer, measure);
        }
        internal void Draw() => DrawWithPopup(false);
        internal void DrawWithPopup(bool hotkeyPopup)
        {
            drawnNotice=default;
            if (!Visible || !ready || !renderer.ResourcesCurrent) return;
            if (PasswordPromptVisible) { DrawPassword(); return; }
            if (page == InventoryPage)
            { if (!OwnerHidden) ownerPreview.Prepare(Main.LocalPlayer,CreationShell,"owner",renderer.Generation); companionPreview.Prepare(host.GetBody(selected),CreationShell,"companion",renderer.Generation); resourceDisplay.Prepare(); }

            bool noticeHover=NoticeBounds(CanDisplayFishNotice()).Contains(pointer.X,pointer.Y) || tintPopup.ContainsPointer(pointer.X, pointer.Y);
            renderer.Pass(matrix, panel, () =>
            {
                UiSurface.Panel(Main.spriteBatch,Terraria.GameContent.TextureAssets.MagicPixel.Value,panel,Terraria.GameContent.TextureAssets.InventoryBack.Value,new Color(165,180,205),roundedOuter:true);
                Fill(new F5Rect(listView.X,listView.Y,listView.Width,listView.Height),Color.Black*.12f);
                foreach(var header in actorHeaders)UiSurface.Panel(Main.spriteBatch,Terraria.GameContent.TextureAssets.MagicPixel.Value,header,Terraria.GameContent.TextureAssets.InventoryBack.Value,new Color(220,225,245),roundedOuter:true);
                foreach(var group in groups) {Fill(group,Color.Black*.12f);DrawFrame(group,Color.White*.15f);}
                foreach (var c in controls)
                {
                    if(c.ActorOverlay)continue;
                    bool hover = !noticeHover && c.Rect.Contains(pointer.X, pointer.Y);
                    if (c.HotkeyId != null)
                    {
                        DrawKeyboard?.Invoke(c.Rect);
                        if (!c.Enabled) Fill(c.Rect, Color.Black * .45f);
                    }
                    else if (c.TextOnly)
                    {
                        if (hover) Fill(c.Rect, Color.White * .10f);
                        renderer.Text(c.Text, c.Rect, Color.White, .75f);
                    }
                    else if (c.InventoryIcon != 0) DrawInventoryIcon(c, hover);
                    else if (c.Element != null) renderer.Button(c.Element, c.Selected, c.Enabled, c.Off, hover,hover&&armedKey==c.Key);
                    else if (c.IsSlot)
                    {
                        renderer.CompactItemButton(c.Rect, c.Enabled, hover);
                        if (c.Favorited) DrawFavoriteBackground(c);
                    }
                    else renderer.ItemButton(c.Rect, c.Enabled, hover);
                    if(c.IsSlot)DrawWeaponMarkers(c);
                    if (c.Portrait != null) {CompanionPreview head;if(!railPreviews.TryGetValue(c.ProfileId,out head))railPreviews[c.ProfileId]=head=new CompanionPreview();head.Prepare(c.Portrait,CreationShell,"roster",renderer.Generation);head.DrawHead(portraits,c.Rect,matrix,renderer.Generation);}
                    if(c.ProfileId!=Guid.Empty) { if(c.Selected) DrawAvatarSelection(c.Rect); if(c.Joined) DrawJoinedUnderline(c.Rect); }
                    else if (c.Selected && c.Element == null) renderer.Selection(c.Rect);
                    if(c.Placeholder!=null) DrawCentered(c.Placeholder,c.Rect,new Color(160,180,210),.7f);
                }
                PointDraw(()=> {
                    foreach(var c in controls) {
                        if(c.EmptyIcon>=0) DrawEmptyIcon(c.EmptyIcon,c.Rect);
                        if(c.IsSlot && c.Area==CompanionInventoryArea.Trash && c.ItemType==0) DrawInventoryIcon(c, false);
                        if(c.ItemType>0)
                        {
                            renderer.PreparedItemTinted(c.ItemType,icons.Get(c.ItemType),c.Rect,c.LoadoutIcon>=313?Color.White*.6f:Color.White);
                            if(c.LoadoutIcon>=0) DrawLoadoutMark(c);
                            if(c.Stack>1)DrawStack(c.StackText,c.Rect);
                        }
                    }
                });
                foreach (var e in labels)
                {
                    if (e.Kind == F5ElementKind.Divider) renderer.Divider(e.Rect);
                    else if (e.TextSize.Width > 0) renderer.Label(e);
                    else renderer.Text(e.Text, e.Rect, Color.White, e.TextScale);
                }
                if (editor != null && field.Width > 0) DrawEditor();
                if (page == GeneralPage && !PasswordPromptVisible) rename.Draw();
                ScrollIndicator(listView, listOffset, listMaximum);
                if (page == InventoryPage) { if (!OwnerHidden) ScrollIndicator(ownerView, ownerOffset, ownerMaximum); ScrollIndicator(companionView, bodyOffset, bodyMaximum); }
                else if (SettingsPage) ScrollIndicator(ConfigurationScrollView, bodyOffset, bodyMaximum);
            });
            if (IsAiPage(page)) DrawAiPage();
            if (page == InventoryPage)
            {
                if (!OwnerHidden) DrawHero(ownerView, ownerHero,ownerShowcase,ownerShowcasePanel, ownerPreview, Main.LocalPlayer);
                DrawHero(companionView, companionHero,companionShowcase,companionShowcasePanel, companionPreview, host.GetBody(selected));
                renderer.Pass(matrix,bodyView,()=>{foreach(var c in controls)if(c.ActorOverlay)DrawActorControl(c);});
            }
            fishingPane?.Draw(null);

            if (host.HasItemGesture && !host.HeldSlotOccupied && host.CursorItem != null && !host.CursorItem.IsAir)
                renderer.Pass(matrix,new F5Rect(0, 0, screen.X / matrix.M11, screen.Y / matrix.M22),()=>PointDraw(()=> {var r=new F5Rect(pointer.X+10,pointer.Y+10,40,40);renderer.Item(host.CursorItem.type,r);if(host.CursorItem.stack>1)DrawStack(host.CursorItem.stack.ToString(),r);}));
            DrawNotice(hotkeyPopup);
            if (SupplyPopupVisible) DrawSupplyPopup();
            autoTeleportPopup.Draw();
            nursePaymentPopup.Draw();
            if (tintPopup.Visible) DrawTintPopup();
            fishingPane?.DrawPopup(null);
            if (page == ModelPage) DrawModelDropdown();
            if (hint.Visible && Editor == null && !Captured) renderer.Pass(matrix, hint.Panel, () => { renderer.Panel(hint.Panel); foreach (var line in hint.Lines) renderer.Label(new F5Element(F5ElementKind.Text,line.Rect.Offset(hint.Panel.X+8,hint.Panel.Y+8),line.Text,line.TextSize,line.TextScale,F5Command.None)); });
        }
        private void DrawNotice(bool hotkeyPopup)
        {
            drawnNotice=default;
            var ticket=!hotkeyPopup && CanDisplayFishNotice() ? fishNotice : null;
            var rect=NoticeBounds(ticket!=null);
            if(rect.Width<=0)return;
            // Capture the exact event drawn, then acknowledge only after
            // End and the outer renderer's restoration have both succeeded.
            renderer.Pass(matrix,panel,()=>
            {
                renderer.Panel(rect);
                if(ticket!=null)
                {
                    renderer.Text(ticket.Name,new F5Rect(rect.X+10,rect.Y+2,rect.Width-20,24),Color.Gold,.65f);
                    renderer.Text(ticket.Message,new F5Rect(rect.X+10,rect.Y+26,rect.Width-20,24),Color.White,.65f);
                }
                else renderer.Text(displayedNotice,new F5Rect(rect.X+10,rect.Y,rect.Width-20,rect.Height),Color.White,.65f);
            });
            drawnNotice=rect;
            CancelCoveredPress();
            if(ticket!=null && !fishNoticeClock.IsRunning)
            {
                host.FishNoticeDisplayed(ticket);
                fishNoticeClock.Restart();
            }
        }
        private void DrawEditor()
        {
            if (editElement == null) return;
            var pixel = Terraria.GameContent.TextureAssets.MagicPixel.Value;
            if (editView.SelectionRight > editView.SelectionLeft)
                Main.spriteBatch.Draw(pixel, new Vector2(field.X + 6 + editView.SelectionLeft, field.Y + 4), new Rectangle(0, 0, 1, 1), Color.CornflowerBlue, 0,
                    Vector2.Zero, new Vector2(editView.SelectionRight - editView.SelectionLeft, field.Height - 8), Microsoft.Xna.Framework.Graphics.SpriteEffects.None, 0);
            renderer.Label(editElement);
            Main.spriteBatch.Draw(pixel, new Vector2(field.X + 6 + editView.Caret, field.Y + 5), new Rectangle(0, 0, 1, 1), Color.White, 0,
                Vector2.Zero, new Vector2(1, field.Height - 10), Microsoft.Xna.Framework.Graphics.SpriteEffects.None, 0);
            Main.instance.SetIMEPanelAnchor(new Vector2(field.X + 6 + editView.Caret, field.Bottom + 32), 0);
        }
        private void ScrollIndicator(F5Rect view, int offset, int maximum)
        {
            if (maximum <= 0) return;
            renderer.Divider(new F5Rect(view.Right + 2, view.Y, 2, view.Height));
            renderer.Divider(new F5Rect(view.Right + 1, view.Y + (view.Height - 18) * offset / maximum, 4, 18));
        }
    }
}
