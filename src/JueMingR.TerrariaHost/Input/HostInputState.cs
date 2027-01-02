using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using JueMingR.Platform.Hotkeys;

namespace JueMingR.TerrariaHost.Input
{
    // One game-thread input epoch. Window activation is not a Session boundary:
    // native receipts keep their original generation while new actions wait.
    internal sealed class HostInputState
    {
        private readonly Func<IntPtr> gameWindow, foregroundWindow;
        private bool observed, rearming, quarantine, mapped, finalized, nativePermission, nativeUiOwnsFrame;
        private int quarantineFocusedTicks;
        internal enum ExternalModalPhase { None, ModalOwned, AwaitFocusedNeutral }
        internal enum InventoryMouseClick { Native, Interface, CloseMenu }
        private Guid externalModalRequest;
        internal ExternalModalPhase ExternalModalState { get; private set; }
        internal bool ExternalModalBusy { get { return ExternalModalState != ExternalModalPhase.None; } }
        internal IntPtr CaptureGameWindow() { return gameWindow(); }
        internal bool TryAcquireExternalModal(Guid requestId)
        {
            if (requestId == Guid.Empty || ExternalModalBusy) return false;
            externalModalRequest = requestId; ExternalModalState = ExternalModalPhase.ModalOwned;
            // The accepted button is consumed before another native consumer can
            // see it. Physical ownership stays until trusted samples retire it.
            Hotkeys.SuppressHeld(); quarantine = true; ConsumeMappedInput();
            return true;
        }
        internal void ReturnExternalModal(Guid requestId)
        {
            if (externalModalRequest != requestId || ExternalModalState != ExternalModalPhase.ModalOwned) return;
            // Explicitly rearm even when Windows never produced an observable
            // unfocused epoch. Returning a path is not physical release proof.
            ExternalModalState = ExternalModalPhase.AwaitFocusedNeutral; rearming = quarantine = true;
            Hotkeys.SuppressHeld(); ConsumeMappedInput();
        }
        private uint worldAtBegin;
        private Dictionary<string, bool> mappedKeys;
        private string[] keys = new string[0];
        private readonly bool[] physical = new bool[HotkeyChord.KeyCount];
        private bool consumeInventoryOnNextMapping, inventoryHasUnownedMouseMapping;
        private bool importNameEnterHeld, importNameEscapeHeld;
        private int uiMouseTail;
        private static readonly Dictionary<string, Keys> keyboardCodes = BuildKeyboardCodes();
        private static Dictionary<string, Keys> BuildKeyboardCodes()
        {
            var result = new Dictionary<string, Keys>(StringComparer.Ordinal);
            foreach (Keys key in Enum.GetValues(typeof(Keys))) result[key.ToString()] = key;
            return result;
        }
        internal readonly HotkeyInput Hotkeys = new HotkeyInput();
        internal readonly HotkeyUseGesture UseGesture = new HotkeyUseGesture();
        internal long ManualSelectionFrame=-1;
        internal bool CompanionWindowVisible;
        private List<Vector4> nativeSlots;
        internal bool RecordingSlots { get; private set; }
        // mouseInterface describes the previous Draw's pointer. The next
        // press may already have moved into a native slot. Retain geometry
        // only, never slot contents or an authorization to move an item.
        internal void BeginSlots()
        {
            nativeSlots?.Clear();
            RecordingSlots=Main.playerInventory && (CompanionWindowVisible || UseGesture.Enabled);
            if(RecordingSlots && nativeSlots==null) nativeSlots=new List<Vector4>(144);
        }
        internal void EndSlots(bool success)
        {
            RecordingSlots=false;
            if(!success)nativeSlots?.Clear();
        }
        internal void RecordSlot(Vector2 point,float width,float height)
        {
            if(RecordingSlots) nativeSlots.Add(new Vector4(point.X,point.Y,point.X+width,point.Y+height));
        }
        internal bool NativeSlotAtPointer()
        {
            if(!Main.playerInventory || nativeSlots==null || nativeSlots.Count==0)return false;
            var point=Vector2.Transform(new Vector2(PlayerInput.MouseInfo.X,PlayerInput.MouseInfo.Y) *
                PlayerInput.RawMouseScale,Matrix.Invert(Main.UIScaleMatrix));
            for(int i=nativeSlots.Count-1;i>=0;i--)
            {
                var b=nativeSlots[i];
                if(point.X>=b.X && point.Y>=b.Y && point.X<b.Z && point.Y<b.W)return true;
            }
            return false;
        }
        internal void ClaimUseGesture(HotkeyChord chord)
        { if (CanStartActions) UseGesture.Claim(chord, Hotkeys, physical); }
        internal KeyboardState KeyboardSample { get; private set; }
        // A private early sample admits only read-only mouse ownership. Vanilla
        // keeps its cached keyboard mapping and its later final refresh intact.
        internal Func<KeyboardState> ReadOnlyKeyboardSource { get; set; }
        internal HotkeyModifiers ReadOnlyModifiers { get; private set; }
        internal bool ReadOnlySystemModifier { get; private set; }
        internal long MouseSample { get; private set; }
        // Current update only, before any UI or hotkey owner removes buttons.
        // A masked press or a synthetic unfocused all-up is never a release.
        internal bool TrustedMouseNeutral { get; private set; }
        internal long FocusGeneration { get; private set; }
        internal int MapMouseX { get; private set; }
        internal int MapMouseY { get; private set; }
        internal bool HotkeyCapture { get; set; }
        internal Func<bool> ClaimsHotkeyPointer { get; set; }
        internal Func<bool> ClaimsMapPointer { get; set; }
        internal Func<int, int> ClaimsUiMouse { get; set; }
        internal Func<int, int, int> ClaimsReadOnlyGesture { get; set; }
        internal Func<bool> ReadOnlyGestureDemand { get; set; }
        internal int ReadOnlyMouseMask { get; private set; }
        private int readOnlyTail;
        internal int MapWheel { get; private set; }
        internal int PhysicalMapX { get; private set; }
        internal int PhysicalMapY { get; private set; }
        internal bool RawMouseLeft { get; private set; }
        internal bool RawMouseRight { get; private set; }
        // ItemSlot may run in Draw, after the selection and use hooks. Its
        // first physical press (including an already filtered UI press) must
        // win here. A mapped use action is checked separately after removing
        // only the shortcut's own contribution, including held modifiers.
        internal bool ManualItemInput(bool shortcut, bool combatHandoff)
        {
            if (!IsFocused) return false;
            if (MapPointerOwned || ReadOnlyMouseMask != 0 || uiMouseTail != 0 ||
                MapWheel != 0 || PlayerInput.ScrollWheelDelta != 0 || NativeUiTransitionRequest) return true;
            if (!combatHandoff && (physical[256] && !(shortcut && UseGesture.Owns(256)) ||
                physical[257] && !(shortcut && UseGesture.Owns(257)))) return true;
            var t = PlayerInput.Triggers.Current;
            return t.Throw || t.Inventory || t.Loadout1 || t.Loadout2 || t.Loadout3 || t.PreviousLoadout || t.NextLoadout ||
                t.QuickHeal || t.QuickMana || t.QuickBuff || t.QuickMount || t.HotbarMinus || t.HotbarPlus ||
                t.Hotbar1 || t.Hotbar2 || t.Hotbar3 || t.Hotbar4 || t.Hotbar5 ||
                t.Hotbar6 || t.Hotbar7 || t.Hotbar8 || t.Hotbar9 || t.Hotbar10;
        }
        internal bool NativeUseItemRequest { get; private set; }
        internal bool NativeUseTileRequest { get; private set; }
        internal bool NativeUiTransitionRequest { get; private set; }
        internal Action BlueprintMapping;
        // Armed only by a pending/claimed gesture. These receivers just retire
        // its state, even when runtime dispatch and owner cleanup have stopped.
        internal Action ProcessingLeftRelease, ProcessingRightRelease;
        // Native slots run in Draw. A second Update may replace the edge
        // before then. The observer may remember an unclaimed physical
        // press, but never obtains the right to replay it as a hotkey.
        internal Action<bool> NativeLeftSample;
        internal bool NativeLeftAvailable => ((uiMouseTail | ReadOnlyMouseMask | OwnedMouseMask) & 1) == 0;
        internal int OwnedMouseMask { get; private set; }
        internal bool MapPointerOwned { get { return OwnedMouseMask != 0 || mapWheelOwned; } }
        private int mouseTail, previousMouse;
        private bool mapWheelOwned, mouseSampleDenied;
        internal void AfterNativeMouse(List<string> mouseKeys)
        {
            // MouseInput already used RestrictNativePermission with the prior
            // focus. Regaining the window in this postfix cannot turn its
            // synthetic all-up snapshot into proof of release or neutrality.
            mouseSampleDenied = !IsFocused || !FocusHelper.IsSelectedApplication;
            RefreshFocus(); MouseState sample = PlayerInput.MouseInfo;
            MouseSample++;
            RawMouseLeft = sample.LeftButton == ButtonState.Pressed;
            RawMouseRight = sample.RightButton == ButtonState.Pressed;
            PhysicalMapX = (int)(sample.X * PlayerInput.RawMouseScale.X); PhysicalMapY = (int)(sample.Y * PlayerInput.RawMouseScale.Y);
            int down = (sample.LeftButton == ButtonState.Pressed ? 1 : 0) | (sample.RightButton == ButtonState.Pressed ? 2 : 0) |
                (sample.MiddleButton == ButtonState.Pressed ? 4 : 0) | (sample.XButton1 == ButtonState.Pressed ? 8 : 0) | (sample.XButton2 == ButtonState.Pressed ? 16 : 0);
            bool reliable = !mouseSampleDenied && IsFocused && !rearming && !ExternalModalBusy;
            TrustedMouseNeutral = reliable && !quarantine && down == 0;
            bool claims = reliable && ClaimsMapPointer != null && ClaimsMapPointer();
            int pressed = down & ~previousMouse;
            if (claims) mouseTail |= pressed;
            int uiPresses = 0;
            if (reliable && !claims && !HotkeyCapture && pressed != 0 && ClaimsUiMouse != null)
            {
                // Filter only the control's physical source before the mapper
                // merges bindings. The UI still reads its raw mouse sample.
                uiPresses = ClaimsUiMouse(pressed) & pressed;
                uiMouseTail |= uiPresses;
            }
            if (reliable && !claims && ClaimsReadOnlyGesture != null && (ReadOnlyGestureDemand == null || ReadOnlyGestureDemand()))
            {
                int readOnlyPresses = pressed & ~uiPresses;
                if (readOnlyPresses != 0)
                {
                    KeyboardState early = ReadOnlyKeyboardSource();
                    ReadOnlyModifiers = Modifiers(early);
                    ReadOnlySystemModifier = early.IsKeyDown(Keys.LeftWindows) || early.IsKeyDown(Keys.RightWindows);
                }
                readOnlyTail |= ClaimsReadOnlyGesture(down & ~uiPresses, readOnlyPresses) & readOnlyPresses & 31;
            }
            OwnedMouseMask = mouseTail; mapWheelOwned = claims;
            ReadOnlyMouseMask = readOnlyTail;
            FilterOwnedMouseSources(mouseKeys);
            // A popup can claim Escape later in this same mapping. Keep an
            // independent, unfiltered mouse source even without a delayed key.
            if (mouseKeys != null && mouseKeys.Count != 0 && GetInventoryBindings() is List<string> bindings)
                foreach (string token in mouseKeys) inventoryHasUnownedMouseMapping |= bindings.Contains(token);
            if (reliable) { mouseTail &= down; readOnlyTail &= down; uiMouseTail &= down; previousMouse = down; }
        }
        internal void FilterOwnedMouseSources(List<string> mouseKeys)
        {
            // MouseInput only staged these tokens; keyboard and gamepad mappings
            // have not merged yet. Consult the live tails, even if a claim
            // threw before this sample's public masks were published.
            int excludedMouse = mouseTail | readOnlyTail | uiMouseTail;
            if (Hotkeys.HasSuppressedKeys)
                for (int i = 0; i < 5; i++) if (Hotkeys.IsSuppressed(256+i)) excludedMouse |= 1 << i;
            if (mouseKeys == null || excludedMouse == 0) return;
            for (int i = mouseKeys.Count - 1; i >= 0; i--)
            {
                string key = mouseKeys[i];
                if (key != null && key.Length == 6 && key.StartsWith("Mouse", StringComparison.Ordinal) && key[5] >= '1' && key[5] <= '5' && (excludedMouse & 1 << (key[5] - '1')) != 0) mouseKeys.RemoveAt(i);
            }
        }
        internal void RetainFailedMousePress(int key)
        {
            // Dispatch already consumed this exact edge. Do not require a
            // second edge or let ordinary controls claim arbitrary held keys.
            if (key >= 256 && key < HotkeyChord.KeyCount && Hotkeys.Reliable && Hotkeys.IsDown(key))
                uiMouseTail |= 1 << (key - 256);
        }
        internal void ClaimUiMousePress(int key)
        {
            if (!Hotkeys.IsNew(key)) return;
            // The control owns this sample. Retain only its physical mouse
            // source for later mappings, even if the view closes first.
            // A merged action can still arrive from an independent key.
            uiMouseTail |= 1 << (key - 256);
            Hotkeys.ConsumePress(key);
        }
        internal void ConsumeOwnedMouseEdges()
        { for (int i = 0; i < 5; i++) if ((OwnedMouseMask & 1 << i) != 0) Hotkeys.ConsumePress(256 + i); }
        private bool hotkeyTailSample;
        private bool SuppressedPointer
        {
            get
            {
                if (Hotkeys.HasSuppressedKeys)
                    for (int key = 256; key < 261; key++) if (Hotkeys.IsSuppressed(key)) return true;
                return false;
            }
        }
        internal bool HotkeyPointerOwned { get { return HotkeyCapture || SuppressedPointer || hotkeyTailSample; } }
        internal bool IsFocused { get; private set; }
        internal bool SampleFocused { get { return mapped && IsFocused && nativePermission; } }
        internal bool CanUseInput { get { return SampleFocused && finalized && !quarantine && !ExternalModalBusy; } }
        internal bool CanStartActions { get { return CanUseInput && !nativeUiOwnsFrame; } }
        // UpdateViewZoomKeys runs after mapping but before keyboard finalization.
        // Its only source is the already-filtered native triggers; this grants
        // no permission to later action consumers or to reread physical keys.
        internal bool CanUseMappedViewInput { get { return SampleFocused && !quarantine && !rearming && !ExternalModalBusy && !HotkeyPointerOwned && !HotkeyCapture; } }
        // Automation observes game state, not an OS gesture. A background
        // simulation may continue, but it never proves a physical release or
        // rearms hotkeys. An empty outer Update cannot start work: the native
        // world stage must arrive in this epoch even without physical input.
        // Input runs before native pause/step checks, so sampling alone is not
        // proof. This gates new consumers, never receipts or retained ownership.
        // Equality also handles the native uint counter wrapping naturally.
        internal bool CanRunAutomaticActions { get { return !ExternalModalBusy && !nativeUiOwnsFrame && CanRunOwnedContinuation; } }
        // Only an existing exact owner may use this outlet for finite cleanup.
        // It preserves the original gameplay-step gate while a native modal
        // blocks all NEW targets. It is not a general automation permission.
        internal bool CanRunOwnedContinuation { get { return mapped && finalized && Main.CanUpdateGameplay && !Main.gamePaused && Main.GameUpdateCount != worldAtBegin && (ExternalModalBusy || !IsFocused || CanStartActions); } }
        // Native single-player auto-pause still runs its inventory UI tail.
        // This epoch proof belongs exclusively to an already-held inventory
        // endpoint path; it proves neither a world step nor physical release.
        internal bool CanContinueModalInventory { get { return ExternalModalBusy && mapped && finalized && Main.CanUpdateGameplay; } }
        internal bool CanRetainAutomaticIntent { get { return IsFocused ? CanRetainIntent : Main.CanUpdateGameplay && !Main.gamePaused; } }
        // Main.Update can finish without DoUpdate sampling input (frame skip
        // off). That revokes execution for this epoch, not an existing intent.
        // Ordinary focus loss/reactivation still revokes both permissions. An
        // explicit external modal instead retains the accepted owner while its
        // separate new-action barrier and trusted-neutral tail remain closed.
        internal bool CanRetainIntent { get { return IsFocused && (ExternalModalBusy || !rearming && !quarantine); } }
        internal long Frame { get; private set; }
        internal long Mapping { get; private set; }
#if JMR_AIM_LIGHT || JMR_INPUT_DIAGNOSTIC
        // The existing input diagnostic's cached boundary bits. Consumers may
        // read them without refreshing focus, devices or mapped ownership.
        internal int DiagnosticBoundaryState {get{return (IsFocused?1:0)|(nativePermission?2:0)|(mapped?4:0)|(finalized?8:0)|(rearming?16:0)|(quarantine?32:0)|
            (HotkeyCapture?64:0)|(Hotkeys.HasSuppressedKeys?128:0)|(hotkeyTailSample?256:0)|(Main.blockInput?512:0)|
            (PlayerInput.WritingText?1024:0)|(CanUseInput?2048:0)|(Main.gameMenu?4096:0)|(Main.CurrentInputTextTakerOverride!=null?8192:0)|(MapPointerOwned?16384:0);}}
#endif
#if JMR_BLUEPRINT_DIAGNOSTIC
        // Only the already-sampled scalar epoch; no focus refresh or permission
        // evaluation is allowed through this diagnostic outlet.
        internal long BlueprintDiagnosticState { get { return (IsFocused?1:0)|(observed?2:0)|(mapped?4:0)|(finalized?8:0)|(nativePermission?16:0)|
            (quarantine?32:0)|(rearming?64:0)|(RawMouseLeft?128:0)|(RawMouseRight?256:0)|(HotkeyCapture?512:0)|(OwnedMouseMask!=0?1024:0); } }
        internal uint BlueprintDiagnosticWorldAtBegin { get { return worldAtBegin; } }
#endif
        internal bool CanPrepareText { get { return IsFocused && !rearming && !quarantine && !ExternalModalBusy; } }
        internal HostInputState() : this(() => Main.instance == null ? IntPtr.Zero : Main.instance.Window.Handle, GetForegroundWindow)
        { ReadOnlyKeyboardSource = Keyboard.GetState; }
        internal HostInputState(Func<IntPtr> gameWindow, Func<IntPtr> foregroundWindow)
        {
            this.gameWindow = gameWindow; this.foregroundWindow = foregroundWindow;
            // Controlled component fixtures supply their keyboard through this
            // seam; they never call the machine's OS input provider.
            ReadOnlyKeyboardSource = () => Main.keyState;
        }

        internal Action<string, Exception> Report { get; set; }
        internal bool SampleFaulted { get; private set; }

        // Never reconstruct a partial sample or return a consumed edge. An
        // authentic neutral refresh must retire the old gesture before rearming.
        internal void RejectSample(string phase, Exception error)
        {
            RetireSample();
            Report?.Invoke(phase, error);
        }

        internal void RetireSample()
        {
            SampleFaulted = rearming = quarantine = true;
            mapped = finalized = nativePermission = false;
            Hotkeys.SuppressHeld();
        }

        internal void BeginUpdate()
        {
            SampleFaulted = false;
            mouseSampleDenied = false;
            TrustedMouseNeutral = false;
            Frame++;
            worldAtBegin = Main.GameUpdateCount;
            UseGesture.BeginUpdate();
            mapped = finalized = nativePermission = false;
            nativeUiOwnsFrame = false;
            NativeUiTransitionRequest = false;
            inventoryHasUnownedMouseMapping = false;
            RefreshFocus();
            quarantine = !IsFocused || rearming || ExternalModalBusy;
            // .8's F7-F11/Alt+Enter precede its current keyboard refresh. A stale
            // cached sample must not operate the game on loss or reactivation.
            if (quarantine || HotkeyCapture)
            {
                Main.keyState = default(KeyboardState);
                ClearTextActions();
            }
            else FilterOwnedKeyboard();
#if JMR_INPUT_DIAGNOSTIC
            ObserveDiagnostics(0);
#endif
        }
        private void RefreshFocus()
        {
            bool focused;
            try { IntPtr window = gameWindow(); focused = window != IntPtr.Zero && foregroundWindow() == window; }
            catch (Exception error) { focused = false; Report?.Invoke("focus", error); }
            if (observed && focused != IsFocused) FocusGeneration++;
            if (!focused || observed && !IsFocused && focused) rearming = true;
            IsFocused = focused; observed = true;
        }
        internal static HotkeyModifiers Modifiers(KeyboardState sample)
        {
            HotkeyModifiers value = HotkeyModifiers.None;
            for (int i = 0; i < 6; i++) if (sample.IsKeyDown((Keys)HotkeyChord.ModifierCode(i))) value |= (HotkeyModifiers)(1 << i);
            return value;
        }
        internal bool RestrictNativePermission(bool permitted)
        { return permitted && IsFocused; }

        internal bool ConsumeInventoryKeyPress(bool f5Only, InventoryMouseClick mouseClick)
        {
            if (!CanStartActions || HotkeyPointerOwned || !string.IsNullOrEmpty(PlayerInput.ListeningTrigger)) return false;
            var bindings = GetInventoryBindings();
            if (bindings == null) return false;
            bool keyboardPress = false;
            foreach (string token in bindings)
            {
                if (string.IsNullOrEmpty(token) || !keyboardCodes.TryGetValue(token, out Keys key) || key == Keys.None || (int)key >= 256 ||
                    (f5Only && key != Keys.F5) || !Hotkeys.IsNew((int)key) || token == Main.blockKey) continue;
                // Terraria reserves Alt+Tab and Steam's Shift+Tab before binding lookup.
                if (key == Keys.Tab && (KeyboardSample.IsKeyDown(Keys.LeftAlt) || KeyboardSample.IsKeyDown(Keys.RightAlt) ||
                    Terraria.Social.SocialAPI.Mode == Terraria.Social.SocialMode.Steam && KeyboardSample.PressingShift())) continue;
                Hotkeys.ConsumePress((int)key);
                keyboardPress = true;
            }
            if (keyboardPress) consumeInventoryOnNextMapping = true;
            if (f5Only || !MappedKeyboardInventory) return keyboardPress;

            int mousePresses = 0;
            bool mouseClosesMenu = false;
            for (int button = mouseClick == InventoryMouseClick.Native ? 2 : 0; button < 5; button++)
            {
                int key = 256 + button;
                int bit = 1 << button;
                if (((OwnedMouseMask | ReadOnlyMouseMask | uiMouseTail) & bit) != 0 ||
                    !Hotkeys.IsNew(key) || !bindings.Contains(HotkeyChord.KeyName(key))) continue;
                if (button >= 2 || mouseClick == InventoryMouseClick.CloseMenu)
                {
                    // The same physical button can also be bound to use. Preserve
                    // independent use bindings through the existing gesture owner.
                    if (HotkeyChord.TryCreate(key, HotkeyModifiers.None, out var chord, out _)) ClaimUseGesture(chord);
                    Hotkeys.ConsumePress(key);
                    mouseClosesMenu = true;
                }
                mousePresses |= bit;
            }
            if (mousePresses == 0) return keyboardPress;

            // Mouse tokens have already mapped in this frame. Own their held
            // buttons at the existing pre-mapping filter from the next sample.
            uiMouseTail |= mousePresses;
            ConsumeMappedInventory();
            return keyboardPress || mouseClosesMenu;
        }

        private static bool MappedKeyboardInventory => PlayerInput.Triggers.Current.Inventory &&
            PlayerInput.Triggers.Current.LatestInputMode["Inventory"] == InputMode.Keyboard;

        private static List<string> GetInventoryBindings()
        {
            var profile = PlayerInput.CurrentProfile;
            return profile != null && profile.InputModes.TryGetValue(InputMode.Keyboard, out var keyboard) && keyboard != null &&
                keyboard.KeyStatus.TryGetValue("Inventory", out var bindings) ? bindings : null;
        }

        private static void ConsumeMappedInventory()
        { PlayerInput.Triggers.Current.Inventory = PlayerInput.Triggers.JustPressed.Inventory = false; }

        internal void AfterMapping()
        {
            Mapping++;
            // This seam precedes UpdateViewZoomKeys and UILinkPointNavigator.
            // Keep MouseInfo and the absolute wheel owned by Terraria; they are
            // observations, not values to restore after consuming an action.
            RefreshFocus(); mapped = true;
            UseGesture.AfterMapping();
            MapMouseX = PlayerInput.MouseX; MapMouseY = PlayerInput.MouseY;
            MapWheel = PlayerInput.ScrollWheelDeltaForUI;
            if (MapPointerOwned) PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
            // Do not depend on interception of the tiny native getter: a caller
            // may have inlined it before patching. Mapping is independently
            // guarded below; this native field only distinguishes its synthetic
            // mouse sample from a focused physical sample for release proof.
            nativePermission = !mouseSampleDenied && (FocusHelper.IsSelectedApplication || (Main.instance != null && Main.instance.IsActive));
            if (consumeInventoryOnNextMapping)
            {
                consumeInventoryOnNextMapping = false;
                // Terraria maps the previous keyboard sample, then copies the
                // mapped value for held keys. Clear its first Inventory mapping
                // before navigation and CopyInto, leaving other actions intact.
                if (MappedKeyboardInventory && !inventoryHasUnownedMouseMapping) ConsumeMappedInventory();
            }
            // Blueprint consumes semantic world requests only. Freeze them
            // before general UI/focus suppression; retain Mouse1/2 and all
            // native triggers so remapped Jump and inventory clicks still work.
            NativeUseItemRequest = PlayerInput.Triggers.Current.MouseLeft;
            NativeUseTileRequest = PlayerInput.Triggers.Current.MouseRight;
            // Map/camera intent must cancel stale UI controls even when the
            // same owned pointer or hotkey tail consumes its native trigger.
            // This is one mapping's observation, never permission to restore
            // input or open the map; BeginUpdate retires it before any sample.
            NativeUiTransitionRequest = PlayerInput.Triggers.Current.MapFull || PlayerInput.Triggers.Current.ToggleCameraMode;
            BlueprintMapping?.Invoke();
            quarantine |= !IsFocused || rearming || ExternalModalBusy;
            if (quarantine) { ConsumeMappedInput(); ClearTextActions(); }
            else if (HotkeyCapture) ConsumeHotkeyActions();
#if JMR_INPUT_DIAGNOSTIC
            ObserveDiagnostics(1);
#endif
        }
        internal void AfterKeyboardRefresh()
        {
            finalized = mapped;
            // Freeze before any consumer clears vanilla input. Keep the raw
            // sample for text/IME and give hotkeys only native operation keys.
            KeyboardSample = Main.keyState;
            bool heldOperationKey = false;
            for (int code = 0; code < 256; code++)
            {
                var key = (Keys)code;
                bool held = HostKeyboardActions.IsOperationKey(key) && KeyboardSample.IsKeyDown(key);
                physical[code] = held;
                heldOperationKey |= held;
            }
            MouseState physicalMouse = PlayerInput.MouseInfo;
            physical[256] = physicalMouse.LeftButton == ButtonState.Pressed; physical[257] = physicalMouse.RightButton == ButtonState.Pressed;
            physical[258] = physicalMouse.MiddleButton == ButtonState.Pressed; physical[259] = physicalMouse.XButton1 == ButtonState.Pressed; physical[260] = physicalMouse.XButton2 == ButtonState.Pressed;
            // Keep the final release frame owned even though Update retires its
            // held bit. Independent UI consumers also read physical MouseInfo.
            hotkeyTailSample = SuppressedPointer;
            bool priorLeftEdge = Hotkeys.IsNew(256);
            bool observeLeft = physical[256] || Hotkeys.IsDown(256);
            Hotkeys.Update(physical, SampleFocused);
            // Only the focused native refresh can release a text-owned key.
            // An empty cache, a skipped mapping and an unfocused sample do not
            // prove release, even if the editor or world has already closed.
            if (SampleFocused)
            {
                importNameEnterHeld &= KeyboardSample.IsKeyDown(Keys.Enter);
                importNameEscapeHeld &= KeyboardSample.IsKeyDown(Keys.Escape);
            }
            FilterOwnedKeyboard();
            if (observeLeft) NativeLeftSample?.Invoke(priorLeftEdge);
            if (UseGesture.HasTail) UseGesture.AfterSample(physical, SampleFocused,
                CanUseInput && !HotkeyPointerOwned && (ClaimsHotkeyPointer == null || !ClaimsHotkeyPointer()));
            if (HotkeyCapture) ConsumeHotkeyActions();
            if (SampleFocused)
            {
                if (physicalMouse.LeftButton == ButtonState.Released) ProcessingLeftRelease?.Invoke();
                if (physicalMouse.RightButton == ButtonState.Released) ProcessingRightRelease?.Invoke();
            }
            if (!quarantine)
            {
                quarantineFocusedTicks = 0;
#if JMR_INPUT_DIAGNOSTIC
                ObserveDiagnostics(2);
#endif
                return;
            }
            Main.keyState = default(KeyboardState);
            MouseState mouse = PlayerInput.MouseInfo;
            bool mouseNeutral = mouse.LeftButton == ButtonState.Released && mouse.RightButton == ButtonState.Released &&
                mouse.MiddleButton == ButtonState.Released && mouse.XButton1 == ButtonState.Released && mouse.XButton2 == ButtonState.Released;
            if (SampleFocused && ExternalModalState != ExternalModalPhase.ModalOwned)
                quarantineFocusedTicks++;
            else
                quarantineFocusedTicks = 0;
            // Release quarantine immediately on a clean neutral sample, or after a brief
            // focused grace period (4 ticks, ~67ms) even if mouse buttons or ghost Alt/Tab
            // keys are held, so clicking back into the game (especially in multiplayer)
            // never locks out keyboard and mouse input.
            bool cleanRelease = mouseNeutral && !heldOperationKey;
            bool graceRelease = quarantineFocusedTicks >= 4;
            if (SampleFocused && (cleanRelease || graceRelease) &&
                ExternalModalState != ExternalModalPhase.ModalOwned)
            {
                // The early mapping still ran inside the rearm barrier. This
                // trusted neutral sample retires every held source and the
                // press history. Leave the release frame's public masks intact.
                mouseTail = readOnlyTail = uiMouseTail = previousMouse = 0;
                rearming = false;
                quarantineFocusedTicks = 0;
                if (ExternalModalState == ExternalModalPhase.AwaitFocusedNeutral)
                { ExternalModalState = ExternalModalPhase.None; externalModalRequest = Guid.Empty; }
            }
            // The neutral/activation sample itself remains consumed. Next fresh
            // input can act, without replaying a key, wheel delta or old target.
#if JMR_INPUT_DIAGNOSTIC
            ObserveDiagnostics(2);
#endif
        }
        internal void ConsumeImportNameKey(Keys key) => ConsumeTextCommandKey(key);
        internal void ConsumeTextCommandKey(Keys key)
        {
            if (!CanUseInput) return;
            // Text can return its lease before Shell dispatch in this frame.
            // Own the actual key even after that return, with no global hotkey
            // suppression. A queued character alone cannot prove a held key.
            Hotkeys.ConsumePress((int)key);
            if (key == Keys.Enter) importNameEnterHeld |= KeyboardSample.IsKeyDown(key);
            else if (key == Keys.Escape) importNameEscapeHeld |= KeyboardSample.IsKeyDown(key);
            FilterOwnedKeyboard();
        }
        internal void FilterOwnedKeyboard()
        {
            if (!importNameEnterHeld && !importNameEscapeHeld && !Hotkeys.HasSuppressedKeys) return;
            // Vanilla suppresses chat while Esc and Enter overlap. Removing
            // our Esc must not turn that same Enter into a fresh chat command,
            // including a held Enter on the following native refresh.
            if ((importNameEscapeHeld || Hotkeys.IsSuppressed((int)Keys.Escape)) &&
                Main.keyState.IsKeyDown(Keys.Escape) && Main.keyState.IsKeyDown(Keys.Enter) &&
                !Main.keyState.IsKeyDown(Keys.LeftAlt) && !Main.keyState.IsKeyDown(Keys.RightAlt))
                importNameEnterHeld = true;
            // Alt+Enter and PlayerInput.KeyboardInput read this cached state
            // before the next refresh. Remove only our sources, preserving
            // other keys even if they map to the same native action.
            Keys[] pressed = Main.keyState.GetPressedKeys();
            int index = 0;
            foreach (Keys key in pressed)
                if (!(importNameEnterHeld && key == Keys.Enter) && !(importNameEscapeHeld && key == Keys.Escape) &&
                    !Hotkeys.IsSuppressed((int)key)) pressed[index++] = key;
            if (index == pressed.Length) return;
            Array.Resize(ref pressed, index);
            Main.keyState = new KeyboardState(pressed);
        }
#if JMR_INPUT_DIAGNOSTIC
        internal bool DiagnosticGameplayActive {get;set;}
        internal void ObserveDiagnostics(int point)
        {
            try
            {
                if(!InputDiagnosticTrace.ShouldObserve(point,DiagnosticGameplayActive,IsFocused))return;
                int state=DiagnosticBoundaryState;
                int held=-1,mouse=-1;
                // Only Final/Consumers contain a current, trusted sample.
                // Background/native-synthetic zeros are unknown, never release.
                if(point>=2 && SampleFocused && FocusHelper.IsSelectedApplication)
                {held=0;mouse=0;for(int k=0;k<256;k++)if(physical[k]){held=1;break;}for(int k=0;k<5;k++)if(physical[256+k])mouse|=1<<k;}
                int actions=point<2?-1:(Main.mouseLeft?1:0)|(Main.mouseRight?2:0)|(Main.mouseLeftRelease?4:0)|(Main.mouseRightRelease?8:0);
                InputDiagnosticTrace.Observe(point,Frame,state,held,mouse,actions);
            }
            catch { InputDiagnosticTrace.Fail(); }
        }
#endif
        private void ConsumeMappedInput()
        {
            ConsumeHotkeyActions();
            PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
        }
        // The owned native creator is dispatched after this epoch's final
        // sample. Its text/IME Draw still needs the trusted keyboard, but no
        // trigger from that dispatch may reach world CopyInto or another action.
        // This also owns a callback's closing frame after its UI state is gone.
        internal void ConsumeNativeUiActions()
        {
            nativeUiOwnsFrame = true;
            var pack = PlayerInput.Triggers;
            var currentKeys = pack.Current.KeyStatus;
            if (!ReferenceEquals(mappedKeys, currentKeys) || keys.Length != currentKeys.Count)
            { mappedKeys = currentKeys; keys = new string[currentKeys.Count]; currentKeys.Keys.CopyTo(keys, 0); }
            Clear(pack.Current); Clear(pack.Old); Clear(pack.JustPressed); Clear(pack.JustReleased);
            Main.mouseLeft = Main.mouseRight = false;
            PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = 0;
            for (int key = 1; key < HotkeyChord.KeyCount; key++) Hotkeys.ConsumePress(key);
        }
        internal void RetainNativeUiTail()
        {
            // Only the normal game-thread modal retirement uses this outlet.
            // Held keyboard/mouse keys stay suppressed through physical release;
            // CLR shutdown must never inspect native UI or physical input.
            Hotkeys.SuppressHeld();
            ConsumeNativeUiActions();
        }
        internal void ConsumeCancellation(int key)
        {
            // Cancellation is observed after the native keyboard refresh.
            // Current.Inventory already belongs to an earlier keyboard sample
            // or this mapping's mouse/gamepad. Filter the actual cancellation
            // key from the cache before it maps, never erase those sources.
            ConsumeUiCommand(key);
        }
        internal void ConsumeUiCommand(int key)
        {
            // An accepted shortcut or cancellation owns this frame across all
            // dispatch admissions. Only its actual primary owns a release tail.
            if (key >= 256) ClaimUiMousePress(key);
            else Hotkeys.SuppressKey(key);
            for (int i = 1; i < HotkeyChord.KeyCount; i++) Hotkeys.ConsumePress(i);
            FilterOwnedKeyboard();
        }
        // Reserved for full keyboard capture, native modal input and focus
        // quarantine. Clearing the pack on hover would rearm held loadouts.
        internal void ConsumeHotkeyActions()
        {
            var pack = PlayerInput.Triggers;
            var currentKeys = pack.Current.KeyStatus;
            if (!ReferenceEquals(mappedKeys, currentKeys) || keys.Length != currentKeys.Count)
            { mappedKeys = currentKeys; keys = new string[currentKeys.Count]; currentKeys.Keys.CopyTo(keys, 0); }
            Clear(pack.Current); Clear(pack.Old); Clear(pack.JustPressed); Clear(pack.JustReleased);
            Main.mouseLeft = Main.mouseRight = false;
            Main.keyState = default(KeyboardState);
            ClearTextActions();
        }
        private void Clear(TriggersSet set)
        { foreach (string key in keys) if (set.KeyStatus.ContainsKey(key)) set.KeyStatus[key] = false; }
        internal static void ClearTextActions()
        {
            // Chat reads Escape before GetInputText. These are per-call action
            // outputs, not chat content, text queues, IME or ownership leases.
            Main.inputTextEnter = Main.inputTextEscape = false;
        }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    }
}
