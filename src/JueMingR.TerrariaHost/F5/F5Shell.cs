using System;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.Settings;
using JueMingR.TerrariaHost.Notes;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.Hotkeys;
using JueMingR.TerrariaHost.EntityLabels;
using JueMingR.Features.HiddenFeatures;

namespace JueMingR.TerrariaHost.F5
{
    // The shell combines its current UI owners. Leases remember values changed
    // by that decision; they are not a separate source of pointer ownership.
    internal sealed partial class F5Shell
    {
        internal readonly F5Interaction State = new F5Interaction();
        private readonly F5Renderer renderer = new F5Renderer();
        private readonly Phase0TBiomeRuntime biome;
        private readonly HostPreferences preferences;
        private readonly NotesPresentation notes;
        private readonly ItemsPresentation items;
        internal IBrowserPage Browser { get; private set; }
        internal Func<bool> TargetGestureBusy { get; set; }
        internal Func<bool> NativeTargetControlOwnsPointer { get; set; }
        private readonly HostItems hostItems;
        private readonly Input.HostInputState inputState;
        internal Feedback.LocalShortFeedback ShortFeedback;
        private readonly HostHotkeys hotkeys;
        private readonly HiddenFeatureAccess hiddenAccess;
        private IJourneyControls journey;
        private bool journeyLeavePending;
        internal void AttachJourney(IJourneyControls owner)
        { journey = owner; renderer.JourneyControls = owner == null ? null : new JourneyControls(owner); }

        private IMovementControls movement;
        private SmartFallConfigurationPopup smartFallPopup;
        private long smartFallPopupSession;
        private Blueprint.HostBlueprint blueprint;
        private long blueprintLeaveRequest;
        private bool blueprintLeavePending;
        private string blueprintLeaveAction;
        private readonly Func<HotkeyAction, HotkeyChord, bool> admitHotkey;
        private bool dispatchGameplay, dispatchOrdinaryKeyboard, dispatchBlueprint, dispatchJourneyClose, dispatchTarget, dispatchMap, dispatchCompanion;
        internal BlueprintLibraryPresentation BlueprintUi { get; private set; }
        internal BlueprintMaterialsPresentation BlueprintMaterialsUi { get; private set; }
        internal BlueprintPlacedListPresentation BlueprintPlacedUi { get; private set; }
        private bool blueprintPlacedLeavePending;
        // Both independent content views share the shell's one content slot.
        // The selected view, static-row suppression and dispatch all use this fact.
        internal BlueprintContentMode BlueprintContent { get { return BlueprintPlacedUi?.Opened == true ? BlueprintContentMode.PlacedList : BlueprintUi?.Submenu == true ? BlueprintContentMode.Library : BlueprintContentMode.None; } }
        internal BlueprintReplacementPopup BlueprintReplacementPopup { get; private set; }
        internal void AttachBlueprint(Blueprint.HostBlueprint owner)
        {
            blueprint = owner;
            renderer.BlueprintControls = owner == null ? null : new BlueprintControls(owner);
            BlueprintUi = owner == null ? null : new BlueprintLibraryPresentation(owner, State);
            BlueprintMaterialsUi = owner == null ? null : new BlueprintMaterialsPresentation(owner, State);
            BlueprintPlacedUi = owner == null ? null : new BlueprintPlacedListPresentation(owner, State);
            BlueprintReplacementPopup = owner == null ? null : new BlueprintReplacementPopup(owner, State.Layout.TextSize);
            renderer.BlueprintReplacementPopup = BlueprintReplacementPopup;
            var beforeBlueprintLeave = State.BeforeLeave;
            State.BeforeLeave = page => {
                if (beforeBlueprintLeave != null && !beforeBlueprintLeave(page)) return false;
                BlueprintMaterialsUi?.Close();
                if (BlueprintUi != null && !BlueprintUi.RequestLeave()) return false;
                BlueprintPlacedUi?.Close();
                CloseBlueprintReplacementConfiguration(); return true;
            };
            State.Layout.BlueprintAttached = owner != null;
            State.Layout.SetBlueprintMode(owner != null && owner.State.Active);
        }
        internal void OpenBlueprintReplacementConfiguration()
        {
            if (!State.Visible || State.Page != 6 || blueprint == null || !blueprint.ControlsEnabled ||
                BlueprintUi != null && !BlueprintUi.RequestLeave()) return;
            BlueprintPlacedUi?.Close(); BlueprintMaterialsUi?.Close(); HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close();
            FishingUi?.CloseOverlay(); CaptureUi?.Close(); CompanionUi?.Close(); RecoveryUi?.PotionPopup.Close(); CombatInterval?.Cancel(); CombatRadius?.Cancel(); ViewZoom?.Cancel(); HoikOpacity?.Cancel();
            State.Layout.SetBlueprintLibraryVisible(false);
            renderer.Prepare(State, PlayerInput.OriginalScreenSize.X, PlayerInput.OriginalScreenSize.Y, Main.UIScaleMatrix.M11);
            var anchor = PopupAnchor(F5Command.BlueprintSubstitutionConfigure);
            State.CancelControlCapture();
            BlueprintReplacementPopup.Open(anchor);
            PrepareBlueprintReplacement(Main.UIScaleMatrix, PlayerInput.OriginalScreenSize, false);
        }
        internal void CloseBlueprintReplacementConfiguration()
        { BlueprintReplacementPopup?.Close(); }
        private void PrepareBlueprintReplacement(Matrix transform, Vector2 screen, bool resources)
        {
            if (BlueprintReplacementPopup?.Visible != true) return;
            foreach (var element in State.Layout.Elements)
                if (element.Command == F5Command.BlueprintSubstitutionConfigure)
                {
                    BlueprintReplacementPopup.Prepare(transform, screen, ControlRect(element), renderer.FontIdentity,
                        renderer.SkinGeneration, State.Layout.Generation, resources);
                    return;
                }
            CloseBlueprintReplacementConfiguration();
        }
        private void RefreshBlueprintPageState()
        {
            if (!State.Visible || State.Page != 6 || BlueprintContent != BlueprintContentMode.None || BlueprintMaterialsUi?.Visible == true || HotkeyPopup?.Visible == true ||
                StylePopup?.Visible == true || DeathPopup?.Visible == true || MapPopup?.Visible == true || FootprintPopup?.Visible == true ||
                RecoveryUi?.Selecting == true || CaptureUi?.Visible == true || FishingUi?.Visible == true)
                CloseBlueprintReplacementConfiguration();
            BlueprintReplacementPopup?.CheckSession();
            State.Layout.SetBlueprintLibraryVisible(BlueprintContent != BlueprintContentMode.None);
        }
        // Host has admitted the original input and retains the edit transaction
        // identity. Notes alone finishes its save; its callback may run in an
        // outer Update without a fresh input sample, so no key is replayed here.
        internal void RequestBlueprintEditLeave(string actionId, Action acceptedExecute)
        {
            if (blueprint == null || blueprintLeavePending || acceptedExecute == null ||
                actionId != BlueprintControls.MirrorAction && actionId != BlueprintControls.TrimAction) return;
            var owner = blueprint;
            long session = owner.UiSession, request = ++blueprintLeaveRequest;
            blueprintLeavePending = true; blueprintLeaveAction = actionId;
            inputState.Hotkeys.SuppressHeld(); inputState.ConsumeHotkeyActions();
            Action<bool> completed = success =>
            {
                if (!blueprintLeavePending || request != blueprintLeaveRequest || blueprintLeaveAction != actionId) return;
                blueprintLeavePending = false; blueprintLeaveAction = null;
                if (!success || failed || !ReferenceEquals(owner, blueprint) || !owner.HasSession ||
                    owner.UiSession != session || !CanPresentNow) return;
                CloseAndSubmitPosition();
                acceptedExecute();
            };
            if (State.Visible && State.Page == 4)
            {
                if (!notes.RequestSafeLeave(completed)) completed(false);
            }
            else completed(!State.Visible || State.BeforeLeave == null || State.BeforeLeave(-1));
        }
        internal void AttachMovement(IMovementControls owner)
        {
            movement = owner;
            renderer.MovementControls = new MovementControls(owner);
            smartFallPopup = renderer.SmartFallPopup = new SmartFallConfigurationPopup(renderer.MovementControls, renderer.SmartFallMeasure);
            inputState.ClaimsSmartFallMouse = ClaimSmartFallMouse;
            State.Layout.MovementAttached = true;
        }
        private int ClaimSmartFallMouse(int pressed)
        {
            if (pressed == 0 || smartFallPopup?.Visible != true || failed || !SmartFallParentCurrent || !CanPresentNow ||
                SecondaryModalVisible || inputState.HotkeyCapture) return 0;
            // Mouse1 outside still dismisses; Mouse2 outside is unowned unless
            // a gesture is captured. Filter only these newly owned native
            // sources, before a co-bound action (e.g. zoom) can consume them.
            if ((pressed & 1) != 0 || smartFallPopup.Captured) return pressed;
            var transform = Main.UIScaleMatrix;
            var screen = PlayerInput.OriginalScreenSize;
            if (!State.Layout.Matches(screen.X, screen.Y, transform.M11, State.Page) ||
                !smartFallPopup.Matches(MovementFallAnchor(), transform, screen, renderer.FontIdentity, renderer.SkinGeneration, State.Layout.Generation)) return pressed;
            var mouse = PlayerInput.MouseInfo;
            var raw = new Vector2(mouse.X * PlayerInput.RawMouseScale.X, mouse.Y * PlayerInput.RawMouseScale.Y);
            var point = Vector2.Transform(raw, Matrix.Invert(transform));
            return smartFallPopup.Contains(point) ? pressed : 0;
        }
        private bool SmartFallParentCurrent => State.Ready && State.Visible && State.Page == 11 &&
            biome.SharedRuntime.IsSessionActive && smartFallPopupSession == biome.SharedRuntime.Generation;
        private F5Rect MovementFallAnchor()
        {
            var elements = State.Layout.Elements;
            for (int i = 0; i < elements.Count; i++)
                if (elements[i].Command == F5Command.MovementFallConfigure) return ControlRect(elements[i]);
            return default(F5Rect);
        }
        private void PrepareSmartFallPopup(Matrix transform, Vector2 physical)
        {
            if (smartFallPopup?.Visible != true) return;
            if (!SmartFallParentCurrent) { smartFallPopup.Close(); return; }
            smartFallPopup.Prepare(MovementFallAnchor(), transform, physical, renderer.FontIdentity,
                renderer.SkinGeneration, State.Layout.Generation);
        }
        private bool ProcessSmartFallPopup(bool inputActive, bool f5, Vector2 pointer, Vector2 screen)
        {
            if (smartFallPopup == null) return false;
            var mouse = PlayerInput.MouseInfo;
            var keys = inputState.Hotkeys;
            bool active = inputActive && SmartFallParentCurrent;
            bool visible = active && smartFallPopup.Visible;
            // Only the final parent projection may bring a changed popup back
            // into use. Never release against a reflowed, not-yet-presented hit.
            bool current = visible && State.Layout.Matches(screen.X, screen.Y, matrix.M11, State.Page) && renderer.RefreshResources() &&
                smartFallPopup.Matches(MovementFallAnchor(), matrix, screen, renderer.FontIdentity, renderer.SkinGeneration, State.Layout.Generation);
            bool escape = visible && keys.IsNew((int)Keys.Escape);
            bool newLeft = visible && keys.IsNew(256), newRight = visible && keys.IsNew(257);
            smartFallPopup.Process(active, inputState.SampleFocused, current, pointer,
                mouse.LeftButton == ButtonState.Pressed, mouse.RightButton == ButtonState.Pressed,
                newLeft, newRight, escape || f5, PlayerInput.ScrollWheelDeltaForUI);
            if (escape)
            {
                // Retire only Escape's physical/cached keyboard source. A
                // pointer overlay must not clear independent mapped movement.
                inputState.ConsumeTextCommandKey(Keys.Escape);
                keys.ConsumePress((int)Keys.F5);
            }
            return escape || smartFallPopup.OwnsPointer;
        }
        internal bool CanMovementInput { get { return CompanionUi?.Visible != true && !failed && !NativeJourneyInputBusy && !inputState.HotkeyCapture &&
            BlueprintMaterialsUi?.Visible != true && BlueprintReplacementPopup?.Visible != true &&
            !(HotkeyPopup != null && HotkeyPopup.Visible) && !(StylePopup != null && StylePopup.Visible) && !(DeathPopup != null && DeathPopup.Visible) &&
            !(MapPopup != null && MapPopup.Visible) && !(FootprintPopup != null && FootprintPopup.Visible) && !(information != null && information.Adjustment.Active) && !adjustmentPending; } }
        private IViewControls view;
        internal ViewZoomControl ViewZoom { get; private set; }
        internal void AttachView(IViewControls owner)
        {
            ViewZoom?.Cancel(); view = owner;
            renderer.ViewControls = owner == null ? null : new ViewControls(owner);
            ViewZoom = owner == null ? null : new ViewZoomControl(owner, State); renderer.ViewZoom = ViewZoom;
            var prior = State.BeforeLeave;
            State.BeforeLeave = page => { if (prior != null && !prior(page)) return false; ViewZoom?.Cancel(); return true; };
        }

        internal void ToggleJourneyFromHotkey() { RequestJourneyCommand(F5Command.None, true); }
        private void RequestJourneyCommand(F5Command command, bool hotkey)
        {
            if (journey == null || hiddenAccess == null || !hiddenAccess.IsUnlocked || journeyLeavePending) return;
            bool opens = command == F5Command.EnableJourney || command == F5Command.None && !journey.IsActive;
            if (opens && !journey.CanEnable) return;
            // Own the accepted gesture now, including when Notes must await a
            // save. Delayed navigation must not leak its original native key.
            inputState.Hotkeys.SuppressHeld(); inputState.ConsumeHotkeyActions();
            // Close/recovery is not coupled to F5 visibility or enable readiness.
            if (!opens) { ExecuteJourneyCommand(command, hotkey); return; }
            if (State.Visible && State.Page == 4)
            {
                journeyLeavePending = true;
                if (!notes.RequestSafeLeave(success =>
                {
                    journeyLeavePending = false;
                    if (!success || failed || !CanPresentNow) return;
                    // Notes completes its safe save/navigation first. Restore the
                    // shell in this same callback until the native open succeeds;
                    // a failed open leaves the original editor reachable.
                    State.RestoreVisible();
                    ExecuteJourneyCommand(command, hotkey);
                })) journeyLeavePending = false;
                return;
            }
            if (State.Visible && State.BeforeLeave != null && !State.BeforeLeave(-1)) return;
            ExecuteJourneyCommand(command, hotkey);
        }
        private void ExecuteJourneyCommand(F5Command command, bool hotkey)
        {
            bool succeeded = false;
            Action execute = () =>
            {
                // Retain the full opening chord/release. This is an explicit UI
                // handoff, never a blanket native CreativeUI input filter.
                inputState.Hotkeys.SuppressHeld(); inputState.ConsumeHotkeyActions();
                // Repeated Enable delegates to the same owner's Open path;
                // it must not stop/reactivate and replace the captured baseline.
                succeeded = command == F5Command.None ? journey.Toggle() : journey.SetEnabled(command == F5Command.EnableJourney);
            };
            if (hotkey && hotkeys?.Feedback != null)
                hotkeys.Feedback.Immediate(JourneyControls.ActionId, "旅行菜单", execute, () => journey.IsActive ? 1 : 0,
                    () => succeeded && hiddenAccess.IsUnlocked)();
            else execute();
            if (!succeeded)
            {
                string message = journey.LastFailure ?? journey.UnavailableReason;
                if (!string.IsNullOrEmpty(message))
                    try { ShortFeedback?.Show("journey.failure", message, false, () => journey.LastFailure == message || journey.UnavailableReason == message, ShortFeedback.Capture()); } catch { }
                return;
            }
            if (journey.IsMenuOpen)
            {
                CloseAndSubmitPosition(); RestoreLeases();
            }
        }
        internal QuickItems.HostQuickItems QuickItems { get; set; }
        private CoinDeposit.HostCoinDeposit coinDeposit;
        private Processing.HostProcessing processing;
        private Tools.HostTools tools;
        private Fishing.HostFishing fishing;
        private Combat.HostCombat combat;
        private Combat.HostCombatObservation combatObservation;
        private Combat.HostCombatExperiments combatExperiments;
        private WeaponStats.HostWeaponStats weaponStats;
        internal HoikOpacityDrag HoikOpacity { get; private set; }
        internal ThemePickerPopup ThemePicker { get; private set; }
        internal void AttachWeaponStats(WeaponStats.HostWeaponStats owner)
        {
            weaponStats = owner;
            renderer.WeaponStatsControls = owner == null ? null : new WeaponStats.WeaponStatsControls(owner);
            HoikOpacity = owner == null ? null : new HoikOpacityDrag(owner, State);
            renderer.HoikOpacity = HoikOpacity;
            ThemePicker = owner == null ? null : new ThemePickerPopup(State);
            ThemePicker?.AttachWeaponStats(owner);
            renderer.ThemePicker = ThemePicker;
            if (HoikOpacity != null)
            {
                var prior = State.BeforeLeave;
                State.BeforeLeave = page => { if (prior != null && !prior(page)) return false; HoikOpacity?.Cancel(); ThemePicker?.Close(); return true; };
            }
        }
        internal void AttachCombatExperiments(Combat.HostCombatExperiments owner){combatExperiments=owner;renderer.CombatExperimentControls=owner==null?null:new CombatExperimentControls(owner);}
        internal CombatRadiusDrag CombatRadius {get;private set;}
        internal void AttachCombatObservation(Combat.HostCombatObservation owner)
        {
            combatObservation=owner;renderer.CombatObservationControls=new CombatObservationControls(owner);
            CombatRadius=new CombatRadiusDrag(owner,State);renderer.CombatRadius=CombatRadius;
            var prior=State.BeforeLeave;State.BeforeLeave=page=>{if(prior!=null && !prior(page))return false;CombatRadius.Cancel();return true;};
        }
        internal CombatIntervalDrag CombatInterval {get;private set;}
        internal void AttachCombat(Combat.HostCombat owner)
        {
            combat=owner;renderer.CombatControls=new CombatControls(owner,new CombatWhipTagSlots());CombatInterval=new CombatIntervalDrag(owner,State);renderer.CombatInterval=CombatInterval;
            var prior=State.BeforeLeave;State.BeforeLeave=page=>{if(prior!=null && !prior(page))return false;CombatInterval.Cancel();return true;};
        }
        internal Fishing.FishingPresentation FishingUi {get;private set;}
        internal void AttachFishing(Fishing.HostFishing owner)
        {
            fishing=owner;FishingUi=new Fishing.FishingPresentation(owner,State){HotkeyClicked=OpenHotkey};renderer.FishingUi=FishingUi;State.Layout.FishingAttached=true;
            owner.CanEquipmentInterface=()=>CanFishingEquipmentInput;
            owner.Tools.CanFishingInterface=()=>!State.Visible;
            FishingUi.Opened=()=>{CloseBlueprintReplacementConfiguration();CaptureUi?.Close(); CompanionUi?.Close();RecoveryUi?.PotionPopup.Close();HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();FootprintPopup?.Close();};
        }
        internal Tools.CaptureWindow CaptureUi {get;private set;}
        internal Tools.MiningPanel MiningUi {get;private set;}
        internal MiscAutomationPanel MiscUi {get;private set;}
        private Companions.HostCompanions companions;
        private readonly bool showCompanionAiPages;
        internal CompanionWindow CompanionUi {get;private set;}
        internal Companions.HostCompanions Companions
        {
            get{return companions;}
            set
            {
                CompanionUi?.Close();companions=value;
                CompanionUi=value==null?null:new CompanionWindow(value,inputState,State.Layout.DynamicTextSize,showCompanionAiPages) { CreationShell=this };
                if (CompanionUi != null && hotkeys?.CompanionSettings != null)
                {
                    CompanionUi.HotkeyClicked = OpenCompanionHotkey;
                    CompanionUi.DrawKeyboard = drawKeyboard;
                }
                EnsureMiscUi().AttachCompanions(value==null?(Action<F5Rect>)null:OpenCompanions);
                var prior=State.BeforeLeave;
                State.BeforeLeave=p=>{if(prior!=null && !prior(p))return false;CompanionUi?.CloseWithParent();return true;};
            }
        }
        private void OpenCompanions(F5Rect anchor)
        {
            if(CompanionUi==null)return;
            if(CompanionUi.Visible){CompanionUi.Close();return;}
            ToggleCompanionWindow(null);
            // A narrow viewport or unavailable resources can reject the open.
            // Commit the parent departure only after the independent view survives preparation.
            if(CompanionUi.Visible) CloseShellAndSubmitPosition(keepCompanion:true);
        }
        // Notes hover may coexist with this keyboard action. An existing drag
        // and its final consumed release sample must finish before a new window.
        internal bool CanToggleCompanionsFromHotkey
        {
            get{return CompanionUi!=null && !failed && LayersReady && biome.SharedRuntime.IsSessionActive && CanPresentNow && inputState.CanUseInput &&
                !NativeJourneyInputBusy && !inputState.NativeUiTransitionRequest && !(TargetGestureBusy?.Invoke()??false) &&
                !inputState.HotkeyCapture && !Main.blockInput && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest &&
                Main.CurrentInputTextTakerOverride==null && !PlayerInput.WritingText && !notes.OtherTextOwner &&
                !notes.CapturesPointer && !notes.ConsumeLeft && !notes.ConsumeRight &&
                CompanionUi.Editor==null && !CompanionUi.Captured && !CompanionUi.ConsumeLeft && !CompanionUi.ConsumeRight &&
                !State.ConsumeLeft && !State.ConsumeRight && !State.DraggingScroll &&
                !(information!=null && information.Adjustment.Active) && !adjustmentPending &&
                HotkeyPopup?.Visible!=true && StylePopup?.Visible!=true && DeathPopup?.Visible!=true && MapPopup?.Visible!=true && FootprintPopup?.Visible!=true &&
                BlueprintMaterialsUi?.Visible!=true && BlueprintReplacementPopup?.Visible!=true && FishingUi?.Visible!=true && CaptureUi?.Visible!=true &&
                RecoveryUi?.Selecting!=true && RecoveryUi?.PotionPopup.Visible!=true && items?.Selecting!=true &&
                CombatInterval?.OwnsPointer!=true && CombatRadius?.OwnsPointer!=true && ViewZoom?.OwnsPointer!=true && HoikOpacity?.OwnsPointer!=true && ThemePicker?.OwnsPointer!=true;}
        }
        internal void ToggleCompanionsFromHotkey(HotkeyChord chord)
        {
            if(!CanToggleCompanionsFromHotkey || !CompanionHotkeyPointerFree(chord))return;
            // Keep shared physical history intact: one accepted edge clears this
            // epoch, without suppressing unrelated held movement until release.
            inputState.ConsumeHotkeyActions();
            ToggleCompanionWindow(chord);
        }
        private bool CompanionHotkeyPointerFree(HotkeyChord chord)
        {
            if(chord==null || chord.MainKey<256)return true;
            if(OwnsPointer || inputState.HotkeyPointerOwned)return false;
            var player=Main.LocalPlayer;
            if(player==null || player.mouseInterface || player.lastMouseInterface)return false;
            // Native slot hit-testing runs in DrawInventory. A first click
            // can reach the inventory before the previous Draw reported hover.
            const HotkeyModifiers control=HotkeyModifiers.LeftControl|HotkeyModifiers.RightControl;
            return !Main.playerInventory || chord.MainKey!=256 || (chord.Modifiers&control)==0;
        }
        private void ToggleCompanionWindow(HotkeyChord chord)
        {
            if(CompanionUi==null)return;
            if(CompanionUi.Visible){CompanionUi.ToggleIndependent(chord);return;}
            CloseBlueprintReplacementConfiguration();CaptureUi?.Close();FishingUi?.CloseOverlay();RecoveryUi?.PotionPopup.Close();
            smartFallPopup?.Close();
            HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();MapPopup?.Suspend();FootprintPopup?.Close();
            renderer.RefreshResources();
            renderer.Prepare(State,PlayerInput.OriginalScreenSize.X,PlayerInput.OriginalScreenSize.Y,Main.UIScaleMatrix.M11);
            State.CancelControlCapture();
            CompanionUi.ToggleIndependent(chord);
            CompanionUi.Prepare(Main.UIScaleMatrix,PlayerInput.OriginalScreenSize);
        }
        private MiscAutomationPanel EnsureMiscUi()
        {
            if(MiscUi==null)
            {
                MiscUi=new MiscAutomationPanel(State){HotkeyClicked=OpenHotkey};renderer.MiscUi=MiscUi;
                var prior=State.BeforeLeave;State.BeforeLeave=p=>{if(prior!=null && !prior(p))return false;MiscUi.Suspend();return true;};
            }
            return MiscUi;
        }
        internal void AttachTools(Tools.HostTools owner)
        {
            tools=owner;CaptureUi=new Tools.CaptureWindow(owner,State.Layout.TextSize);MiningUi=new Tools.MiningPanel(owner,State,hotkeys?.Bindings){HotkeyClicked=OpenHotkey};
            EnsureMiscUi().AttachTools(owner,CaptureUi.Open);renderer.MiningUi=MiningUi;renderer.CaptureUi=CaptureUi;
            CaptureUi.Opened=()=>{CloseBlueprintReplacementConfiguration();CompanionUi?.Close();FishingUi?.CloseOverlay();RecoveryUi?.PotionPopup.Close();HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();FootprintPopup?.Close();};
            var prior=State.BeforeLeave;State.BeforeLeave=p=>{if(prior!=null && !prior(p))return false;CaptureUi.Close();MiningUi.Suspend();return true;};
        }
        internal Processing.ReforgePanel ReforgeUi {get;private set;}
        internal void AttachProcessing(Processing.HostProcessing owner)
        {processing=owner;items?.AttachProcessing(owner);ReforgeUi=new Processing.ReforgePanel(owner,State){HotkeyClicked=OpenHotkey};renderer.ReforgeUi=ReforgeUi;if(RecoveryUi!=null)RecoveryUi.SharedMiscHeight=true;}
        private Recovery.HostRecovery recovery;
        internal Recovery.RecoveryPresentation RecoveryUi {get;private set;}
        internal void AttachRecovery(Recovery.HostRecovery owner)
        {
            recovery=owner;RecoveryUi=new Recovery.RecoveryPresentation(owner,State){HotkeyClicked=OpenHotkey};renderer.RecoveryUi=RecoveryUi;RecoveryUi.SharedMiscHeight=true;
            RecoveryUi.PotionPopup.Opened=()=>{CloseBlueprintReplacementConfiguration();FishingUi?.CloseOverlay();CaptureUi?.Close(); CompanionUi?.Close();HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();FootprintPopup?.Close();};
        }
        internal Onboarding.HostOnboarding Onboarding { get; private set; }
        internal void AttachOnboarding(Onboarding.HostOnboarding owner)
        {
            Onboarding = owner;
            owner.CanPresent = () => CanTargetInput && !notes.OwnsPointer && !Main.LocalPlayer.mouseInterface;
            owner.Overlaps = onboardingOverlap;
        }
        private readonly Func<F5Rect, bool> onboardingOverlap;
        private bool OverlapsOnboarding(F5Rect rect)
        {
            var hud = information?.Hud;
            var b = hud == null ? default(F5Rect) : hud.Bounds;
            return hud != null && hud.Visible && b.X < rect.Right && b.Right > rect.X && b.Y < rect.Bottom && b.Bottom > rect.Y || notes.Overlaps(rect);
        }
        internal void AttachQuickItems(QuickItems.HostQuickItems owner) { QuickItems = owner; items?.AttachQuick(owner); }
        internal void AttachCoinDeposit(CoinDeposit.HostCoinDeposit owner) { coinDeposit = owner; EnsureMiscUi().AttachCoins(owner); }
        internal void AttachAfk(AfkMode.HostAfkMode owner)
        {
            EnsureMiscUi().AttachAfk(owner);
            // AFK alone treats every visible operation interface as a standby
            // boundary. Existing automatic features retain their own gates.
            owner.OperationInterfaceOpen = () => State.Visible || SecondaryModalVisible ||
                information?.Adjustment.Active == true || adjustmentPending;
        }
        internal readonly HotkeyPopup HotkeyPopup;
        private const int CompanionHotkeyPage = -2;
        private bool companionHotkeyPopup;
        private F5Rect companionHotkeyAnchor;
        internal readonly StylePopup StylePopup;
        internal readonly DeathHistoryPopup DeathPopup;
        private readonly IDeathControls deaths;
        private readonly IMapControls maps;
        internal readonly MapManagementPopup MapPopup;
        private F5Command mapPopupAnchor,deathPopupAnchor;
        internal readonly FootprintPopup FootprintPopup;
        private readonly IFootprintControls footprints;
        private readonly HostEntityLabels labels;
        private readonly WorldTargets.HostWorldTargets worldTargets;
        private readonly WorldObjectText.HostWorldObjectText worldObjects;
        private readonly Information.HostInformation information;
        private readonly Guidance.HostGuidance guidance;
        private long labelSession = -1;
        private string reportedStyleFailure;
        private readonly System.Diagnostics.Stopwatch clickClock = System.Diagnostics.Stopwatch.StartNew();
        private readonly Action<F5Rect> drawKeyboard;
        private static readonly Action<string> displayPreferenceFeedback = message => Main.NewText(message, 255, 180, 90);
        private Player leasedPlayer;
        private bool priorMouseInterface, hoverLease, priorMouseText;
        private Item companionSlotHover;
        private Player nativeControlPlayer;
        private bool nativeControlPriorInterface;
        private bool failed, failureNotified, positionRestored, failureCleanupAttempted;
        internal Exception CleanupFailure { get; private set; }
        internal F5FailureReport FailureReport { get; set; }
        internal bool OwnsCompanionCreation => !failed && !biome.SharedRuntime.HasFailed && biome.SharedRuntime.IsSessionActive;
        private bool adjustmentPending;
        private long adjustmentRequest;
        private Matrix matrix;
        internal bool LayersReady { get; set; }
        internal bool Failed { get { return failed; } }

        internal F5Shell(Phase0TBiomeRuntime biome, HostPreferences preferences, HostNotes hostNotes)
            : this(biome, preferences, hostNotes, null) { }
        internal F5Shell(Phase0TBiomeRuntime biome, HostPreferences preferences, HostNotes hostNotes, HostItems hostItems, Input.HostInputState inputState = null, HostHotkeys hotkeys = null, HostEntityLabels labels = null, WorldTargets.HostWorldTargets worldTargets = null, WorldObjectText.HostWorldObjectText worldObjects = null, Information.HostInformation information = null, Guidance.HostGuidance guidance = null, IDeathControls deaths = null, IMapControls maps = null, IFootprintControls footprints = null, IAnnouncementControls announcements = null, HiddenFeatureAccess hiddenAccess = null, Func<long> hiddenMilliseconds = null, bool showCompanionAiPages = true)
        { this.biome = biome; this.preferences = preferences; this.hostItems = hostItems; notes = new NotesPresentation(hostNotes.Workspace); notes.Attach(State);
            this.inputState = inputState ?? new Input.HostInputState();
            this.hiddenAccess = hiddenAccess;
            this.showCompanionAiPages = showCompanionAiPages;
            State.Layout.About.AttachHidden(hiddenAccess);
            State.TitleGestureCancelled = State.Layout.About.CancelGesture;
            if (hiddenMilliseconds != null) State.TitleMilliseconds = hiddenMilliseconds;
            onboardingOverlap = OverlapsOnboarding;
            State.Layout.About.Attach(new NotesClipboard(() => Main.instance.Window.Handle).TryCopy);
            this.hotkeys = hotkeys;
            admitHotkey = AdmitHotkey;
            this.labels = labels;
            this.worldTargets = worldTargets;
            this.worldObjects = worldObjects;
            this.information = information;
            this.guidance = guidance;
            this.deaths = deaths; this.maps = maps;
            this.footprints = footprints;
            if (footprints != null) { renderer.FootprintControls = new FootprintControls(footprints); FootprintPopup = new FootprintPopup(footprints, this.inputState); }
            if (maps != null) { renderer.MapControls = new MapControls(maps); MapPopup = new MapManagementPopup(maps, this.inputState); }
            if (deaths != null) { renderer.DeathControls = new DeathControls(deaths); DeathPopup = new DeathHistoryPopup(deaths, this.inputState); }
            if (guidance != null) renderer.GuidanceControls = new GuidanceControls(guidance);
            if (labels != null || worldTargets != null || worldObjects != null || information != null || guidance != null) StylePopup = new StylePopup(labels, this.inputState, worldTargets: worldTargets, worldObjects: worldObjects, information: information, guidance: guidance);
            if (information != null) renderer.InformationControls = new Information.InformationControls(information);
            if (labels != null) renderer.EntityControls = new EntityLabelControls(labels);
            if (worldTargets != null) renderer.WorldControls = new WorldTargetControls(worldTargets);
            if (worldObjects != null) renderer.ObjectControls = new WorldObjectControls(worldObjects);
            if (hotkeys != null)
            {
                HotkeyPopup = new HotkeyPopup(hotkeys.Bindings, hotkeys.Registry, this.inputState);
            }
            if (hotkeys != null || labels != null || worldTargets != null || worldObjects != null || information != null || deaths != null || maps != null || footprints != null) this.inputState.ClaimsHotkeyPointer = ClaimsPopupPointer;
            drawKeyboard = rect => renderer.Keyboard(Main.spriteBatch, rect);
            if (hostItems != null) { items = new ItemsPresentation(hostItems, State); items.HotkeyClicked = OpenHotkey; }
            if (announcements != null) renderer.AnnouncementControls = new AnnouncementControls(announcements, hotkeys?.Bindings);
            Func<int, bool> prior = State.BeforeLeave;
            State.BeforeLeave = page => { long intent=++secondaryNavigation, session=maps?.Session??0; int from=State.Page, layout=State.Layout.Generation; long focus=this.inputState.FocusGeneration; if (MapPopup != null && !MapPopup.TryLeave(() => { if(intent!=secondaryNavigation || failed || !State.Visible || State.Page!=from || State.Layout.Generation!=layout || (maps?.Session??0)!=session || focus!=this.inputState.FocusGeneration || !CanResumeSecondaryNavigation)return; if (page < 0) State.Close(); else State.Navigate(page); })) return false; if (prior != null && !prior(page)) return false; if (Browser != null && !Browser.RequestFinish()) return false; Browser?.Suspend(); HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); FootprintPopup?.Close(); State.Layout.About.Leave(); return true; };
        }
        internal void AttachBrowser(IBrowserPage page) { if (Browser != null) throw new InvalidOperationException("Browser already attached."); Browser = page; }
        internal F5Rect BlueprintMaterialsAnchor()
        {
            if (!renderer.RefreshResources()) return State.Layout.Viewport.Offset(State.X, State.Y);
            var screen = PlayerInput.OriginalScreenSize; renderer.Prepare(State, screen.X, screen.Y, Main.UIScaleMatrix.M11);
            foreach (var element in State.Layout.Elements) if (element.Command == F5Command.BlueprintMaterials) return ControlRect(element);
            // An independent key can open this modal before page 6 was visited.
            // Use the same standard rows and text metrics without navigating or
            // leaving the user's current page/capture/editor.
            var rows = new System.Collections.Generic.List<F5Element>(); float y = 0;
            BlueprintControls.AddRows(rows, State.Layout.DynamicTextSize, ref y, blueprint.State.Active,
                renderer.BlueprintControls.OperationMode);
            foreach (var element in rows) if (element.Command == F5Command.BlueprintMaterials)
                return element.Rect.Offset(State.X + State.Layout.Viewport.X, State.Y + State.Layout.Viewport.Y);
            return State.Layout.Viewport.Offset(State.X, State.Y);
        }
        private void CloseMaterials(){bool visible=BlueprintMaterialsUi?.Visible==true;BlueprintMaterialsUi?.Close();if(visible)BlueprintPlacedUi?.ResumeAfterMaterials();}
        internal void OpenBlueprintMaterials(BlueprintMaterialsSource source, F5Rect anchor)
        {
            if (BlueprintMaterialsUi == null) return;
            if(BlueprintMaterialsUi.SameWorld(source)){CloseMaterials();return;}
            CloseBlueprintReplacementConfiguration();
            matrix = Main.UIScaleMatrix;
            HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close();
            FishingUi?.CloseOverlay(); CaptureUi?.Close(); CompanionUi?.Close(); RecoveryUi?.PotionPopup.Close();
            // Ordinary materials is also a new view intent. Revoke old import
            // positioning without cancelling file work or leaving its parent.
            BlueprintUi?.RetireExchangeIntent();
            if (BlueprintPlacedUi?.Visible == true) BlueprintPlacedUi.PauseForMaterials();
            BlueprintUi?.PauseForMaterials(); CombatInterval?.Cancel(); CombatRadius?.Cancel(); ViewZoom?.Cancel(); HoikOpacity?.Cancel(); ThemePicker?.Close();
            BlueprintMaterialsUi.OpenWorld(source, anchor);
        }
        internal void OpenBlueprintTemplateMaterials(Features.Blueprint.LibraryEntry entry, F5Rect anchor)
        {
            if (BlueprintMaterialsUi == null || entry == null) return;
            if(BlueprintMaterialsUi.SameAsset(entry)){CloseMaterials();return;}
            CloseBlueprintReplacementConfiguration();
            matrix = Main.UIScaleMatrix;
            HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close();
            // Accepting this template's materials is a newer view intent. Keep
            // its parent location; retire only older import positioning, never
            // the already accepted file operation or its success feedback.
            BlueprintUi?.RetireExchangeIntent();
            BlueprintUi?.PauseForMaterials(); BlueprintMaterialsUi.OpenAsset(entry, anchor);
        }
        internal void BeforeBlueprintLibraryOpen() { BlueprintPlacedUi?.Close(); }
        internal void OpenBlueprintPlacedList(HotkeyChord gesture)
        {
            if (blueprint == null || BlueprintPlacedUi == null || blueprintPlacedLeavePending || !blueprint.CanOpenPlacedList) return;
            var owner = blueprint; long session = owner.UiSession;
            // The toolbar/F5 already owns its click. A bound opener retains
            // its primary until release, even if Notes postpones navigation.
            if (gesture != null) inputState.ConsumeUiCommand(gesture.MainKey);
            else inputState.ConsumeHotkeyActions();
            Action<bool> open = success =>
            {
                blueprintPlacedLeavePending = false;
                if (!success || failed || !ReferenceEquals(owner, blueprint) || !owner.HasSession || owner.UiSession != session || !owner.CanOpenPlacedList || !CanPresentNow) return;
                BlueprintUi?.RequestLeave(); BlueprintMaterialsUi?.Close(); CloseBlueprintReplacementConfiguration();
                HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close();
                CombatInterval?.Cancel(); CombatRadius?.Cancel(); ViewZoom?.Cancel(); HoikOpacity?.Cancel(); ThemePicker?.Close();
                State.RestoreVisible(); State.Navigate(6); State.CancelControlCapture(); BlueprintPlacedUi.Open();
                State.Layout.SetBlueprintLibraryVisible(true);
            };
            // Toolbar navigation observes the same Notes safe-leave boundary as
            // existing world editor navigation; it never drops an in-flight save.
            if (State.Visible && State.Page == 4)
            {
                blueprintPlacedLeavePending = true;
                if (!notes.RequestSafeLeave(open)) { blueprintPlacedLeavePending = false; }
            }
            else open(!State.Visible || State.BeforeLeave == null || State.BeforeLeave(6));
        }
        internal bool OpenBlueprintPlacedMaterials(long session, long instance, F5Rect anchor)
        {
            if (BlueprintMaterialsUi == null || BlueprintPlacedUi?.Visible != true || !blueprint.PlacedInstanceExists(session, instance)) return false;
            if(BlueprintMaterialsUi.SameInstance(session,instance)){CloseMaterials();return true;}
            if (!BlueprintMaterialsUi.OpenWorldInstance(anchor, session, instance)) return false;
            BlueprintPlacedUi.PauseForMaterials(); State.CancelControlCapture(); return true;
        }
        internal bool CanTargetInput { get { return CanTargetActions(true); } }
        internal bool CanAutomaticTargetInput { get { return CanTargetActions(false) && CanAutomaticMouseInterface; } }
        // Processing evaluates native shops/reforge per business. This shared
        // permission excludes public UI owners without banning those contexts.
        internal bool CanProcessingInput {get{return CanProcessingActions(true) && !OwnsPointer;}}
        internal bool CanAutomaticProcessingInput {get{return CanProcessingActions(false) && CanAutomaticMouseInterface;}}
        // Only the exact already-owned ItemSlot preparation asks this gate.
        // Native inventory hover is not proof about mouseInterface's writer;
        // retain every real shell/text/overlay owner and grant no gameplay use.
        internal bool CanInventoryPreparationInput {get{return (CanProcessingActions(false) || CanInventoryReturnAfterFailure) && !OwnsPointer &&
            Main.CurrentInputTextTakerOverride==null && !PlayerInput.WritingText && !notes.OtherTextOwner &&
            !(HotkeyPopup?.Visible??false) && !(StylePopup?.Visible??false) && !(DeathPopup?.Visible??false) &&
            !(MapPopup?.Visible??false) && !(FootprintPopup?.Visible??false) &&
            !(FishingUi?.BlockPointer??false) && !(CaptureUi?.Captured??false);}}
        private bool CanInventoryReturnAfterFailure
        {
            get
            {
                // ItemMaterialPreparation alone consumes this exception for
                // its exact Returning receipt. Rendering readiness and a
                // closed shell cannot strand that native inverse duty; every
                // real UI/text owner still vetoes it, including failed cleanup.
                return biome.SharedRuntime.HasFailed && biome.SharedRuntime.HasRetainedSession && NativePresentationAvailable(false,false) &&
                    !State.Visible && !State.OwnsPointer && !OtherPointerOwner && !NativeJourneyInputBusy && !inputState.HotkeyCapture &&
                    !(information!=null && information.Adjustment.Active) && !adjustmentPending && !Main.clothesWindow && !Main.hairWindow;
            }
        }
        private bool CanProcessingActions(bool requireFocus){return !failed && LayersReady && biome.SharedRuntime.IsSessionActive && CanPresent(false,requireFocus) && !NativeJourneyInputBusy &&
            !inputState.HotkeyCapture && !(information!=null && information.Adjustment.Active) && !adjustmentPending && !Main.clothesWindow && !Main.hairWindow;}
        // Opening F5 is not a gameplay barrier. Only its actual text/gesture
        // owners may conflict. While focused, automatic work may coexist with
        // our proven hover lease, never a foreign one. In the background that
        // Draw-owned flag can be stale; actual owners have separate gates.
        internal bool CanAutomaticMouseInterface {get{return !NativeJourneyInputBusy && (!inputState.IsFocused || Main.LocalPlayer!=null &&
            (!Main.LocalPlayer.mouseInterface || ReferenceEquals(leasedPlayer,Main.LocalPlayer) && !priorMouseInterface));}}
        // Vanilla clears mouseInterface at the start of Draw and keeps its last
        // value for consumers. Respect real creative hover/text/item ownership
        // even in the background; an active session with a closed window has no
        // input claim. These gates only admit new work, never retire receipts.
        private bool NativeJourneyInputBusy
        {
            get
            {
                Player player = Main.LocalPlayer;
                return journey != null && journey.IsMenuOpen && (Main.CurrentInputTextTakerOverride != null || PlayerInput.WritingText ||
                    Main.mouseItem != null && Main.mouseItem.stack > 0 || player != null &&
                    (player.mouseInterface && !(ReferenceEquals(leasedPlayer, player) && !priorMouseInterface) || player.lastMouseInterface && !State.Visible));
            }
        }
        internal bool CanStartJourneyItemOperation { get { return !failed && biome.SharedRuntime.IsSessionActive && !NativeJourneyInputBusy; } }
        private bool CanFishingEquipmentInput {get{return CanAutomaticProcessingInput;}}
        internal bool CanAutomaticBuff {get{return CanAutomaticTargetInput;}}
        private bool CanTargetActions(bool requireFocus)
        { return !failed && LayersReady && biome.SharedRuntime.IsSessionActive && CanPresent(false,requireFocus) && !NativeJourneyInputBusy && !Main.blockInput && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText && !inputState.HotkeyCapture && Main.LocalPlayer != null && Main.LocalPlayer.talkNPC < 0 && Main.LocalPlayer.sign < 0 && Main.npcShop == 0 && string.IsNullOrEmpty(Main.npcChatText) && !Main.clothesWindow && !Main.hairWindow && !(information != null && information.Adjustment.Active) && !adjustmentPending; }
        internal bool BlocksMapInput { get { return failed || State.Visible || BlueprintMaterialsUi?.Visible == true || notes.OwnsPointer || HotkeyPopup != null && HotkeyPopup.Visible || StylePopup != null && StylePopup.Visible || MapPopup != null && MapPopup.Visible; } }
        internal void CloseForMapLocate() { CloseBlueprintReplacementConfiguration(); smartFallPopup?.Close(); CombatInterval?.Cancel(); CombatRadius?.Cancel(); ViewZoom?.Cancel(); HoikOpacity?.Cancel(); ThemePicker?.Close(); BlueprintMaterialsUi?.Close(); BlueprintPlacedUi?.Close(); BlueprintUi?.Suspend(); MiscUi?.Suspend(); FishingUi?.Suspend(); CaptureUi?.Close(); CompanionUi?.Close(); MiningUi?.Suspend(); MapPopup?.Suspend(); State.Close(); notes.Suspend(); items?.Suspend(); RecoveryUi?.Suspend(); ReforgeUi?.Suspend(); Browser?.Suspend(); }
        internal void OpenHotkey(string id, F5Rect rect)
        {
            if(HotkeyPopup==null)return;
            if (companionHotkeyPopup) { HotkeyPopup.Close(); companionHotkeyPopup = false; }
            long now=clickClock.ElapsedMilliseconds;int generation=State.Layout.Generation,page=State.Page;
            // Do not submit a map draft or switch its content for the first
            // half of another binding entry's required double click.
            if(!HotkeyPopup.WillNavigate(id,rect,generation,page,now))
            {HotkeyPopup.Click(id,rect,generation,page,now);return;}
            LeaveMapForSecondary(()=>
            {
                HotkeyPopup.Click(id,rect,generation,page,now);
                if(HotkeyPopup.Visible)
                {CloseBlueprintReplacementConfiguration();CloseMaterials();FishingUi?.CloseOverlay();CaptureUi?.Close(); CompanionUi?.Close();RecoveryUi?.PotionPopup.Close();StylePopup?.Close();DeathPopup?.Close();FootprintPopup?.Close();}
            });
        }
        private void OpenCompanionHotkey(string id, F5Rect rect)
        {
            if (HotkeyPopup == null) return;
            hotkeys.CompanionSettings.Refresh(companions, hotkeys.Bindings, CompanionUi.HotkeyProfile);
            if (!companionHotkeyPopup) HotkeyPopup.Close();
            HotkeyPopup.Click(id, rect, CompanionUi.HotkeyGeneration, CompanionHotkeyPage, clickClock.ElapsedMilliseconds);
            // The first click belongs to this window too. Otherwise hidden
            // main F5 would discard the shared recorder's double-click history.
            companionHotkeyPopup = HotkeyPopup.TrackingTarget == id;
            companionHotkeyAnchor = rect;
        }

        private void ValidateCompanionHotkeyAnchor()
        {
            if (!companionHotkeyPopup) return;
            string target = HotkeyPopup.TrackingTarget;
            if (target != null && CompanionUi?.HasHotkeyAnchor(target, companionHotkeyAnchor) == true) return;
            HotkeyPopup.Close();
            companionHotkeyPopup = false;
        }

        private bool ProcessHotkeyPopupInput(bool active, Vector2 pointer, bool geometryCurrent, int wheel, bool mainEntry)
        {
            bool companionOwnedSample = companionHotkeyPopup && HotkeyPopup?.Visible == true;
            ValidateCompanionHotkeyAnchor();
            bool companionEscape = companionOwnedSample && inputState.Hotkeys.IsNew((int)Keys.Escape);
            bool companionCapturing = companionOwnedSample && HotkeyPopup.Capturing;
            if (HotkeyPopup != null) HotkeyPopup.EntryGesture = !companionHotkeyPopup && mainEntry;
            HotkeyPopup?.Process(active && (companionHotkeyPopup ? CompanionUi?.Visible == true : State.Visible),
                companionHotkeyPopup ? CompanionHotkeyPage : State.Page, pointer.X, pointer.Y, geometryCurrent, wheel);
            if (companionEscape)
            {
                if (!companionCapturing) HotkeyPopup.Close();
                inputState.ConsumeCancellation((int)Keys.Escape);
            }
            // The popup owned this sample even when a release closed it.
            // Keep the parent's physical history current without dispatch.
            if (companionOwnedSample && active) CompanionUi?.BlockForHotkeyPopup(pointer, wheel);
            return companionOwnedSample;
        }
        private bool ClaimsPopupPointer()
        {
            // MouseInfo is already this tick's native sample at AfterMapping.
            // Claim visible popup buttons/body before native zoom/navigation;
            // do not sample or advance physical edges here. The later popup
            // handles the same geometry and retains the complete gesture tail.
            MouseState mouse = PlayerInput.MouseInfo;
            Vector2 raw = new Vector2(mouse.X * PlayerInput.RawMouseScale.X, mouse.Y * PlayerInput.RawMouseScale.Y);
            Vector2 point = Vector2.Transform(raw, Matrix.Invert(Main.UIScaleMatrix));
            return ClaimsPopupPoint(point);
        }
        private bool ClaimsPopupPoint(Vector2 point)
        {
            if (failed || !State.Visible && CompanionUi?.Visible != true && CompanionUi?.Captured != true && BlueprintMaterialsUi?.Visible != true && BlueprintReplacementPopup?.Captured != true || !CanPresentNow) return false;
            if (companionHotkeyPopup && HotkeyPopup?.Visible == true) return true;
            return CompanionUi != null && (CompanionUi.ClaimsMappedPointer || CompanionUi.Contains(point.X,point.Y)) || BlueprintReplacementPopup != null && (BlueprintReplacementPopup.Captured || BlueprintReplacementPopup.Contains(point.X, point.Y)) || BlueprintMaterialsUi != null && (BlueprintMaterialsUi.Captured || BlueprintMaterialsUi.Contains(point.X, point.Y)) || (CombatInterval?.OwnsPointer==true || CombatRadius?.OwnsPointer==true || ViewZoom?.OwnsPointer==true || HoikOpacity?.OwnsPointer==true || ThemePicker?.OwnsPointer==true) || FishingUi != null && (FishingUi.Captured || FishingUi.Contains(point.X,point.Y)) || CaptureUi != null && (CaptureUi.Captured || CaptureUi.Contains(point.X,point.Y)) || RecoveryUi != null && (RecoveryUi.PotionPopup.Captured || RecoveryUi.PotionPopup.Contains(point.X,point.Y)) || StylePopup != null && (StylePopup.HasCapture || StylePopup.ContainsPointer(point.X, point.Y)) || HotkeyPopup != null && HotkeyPopup.ContainsPointer(point.X, point.Y) || DeathPopup != null && (DeathPopup.Pressed >= 0 || DeathPopup.ContainsPointer(point.X, point.Y)) || MapPopup != null && (MapPopup.Pressed >= 0 || MapPopup.ContainsPointer(point.X, point.Y)) || FootprintPopup != null && (FootprintPopup.Pressed >= 0 || FootprintPopup.ContainsPointer(point.X, point.Y));
        }
        private bool OtherBasePointerOwner { get { return CompanionUi?.OwnsPointer == true || information != null && information.Adjustment.Dragging || BlueprintReplacementPopup?.BlockPointer == true || inputState.HotkeyPointerOwned || BlueprintMaterialsUi != null && BlueprintMaterialsUi.OwnsPointer || (CombatInterval?.OwnsPointer==true || CombatRadius?.OwnsPointer==true || ViewZoom?.OwnsPointer==true || HoikOpacity?.OwnsPointer==true || ThemePicker?.OwnsPointer==true) || BlueprintPlacedUi?.OwnsPointer == true || BlueprintUi != null && BlueprintUi.OwnsPointer || FishingUi != null && FishingUi.OwnsPointer || CaptureUi != null && CaptureUi.OwnsPointer || MiningUi != null && MiningUi.OwnsPointer || MiscUi != null && MiscUi.OwnsPointer || Browser != null && Browser.OwnsPointer || notes.OwnsPointer || ReforgeUi != null && ReforgeUi.OwnsPointer || RecoveryUi != null && RecoveryUi.OwnsPointer || items != null && items.OwnsPointer || HotkeyPopup != null && HotkeyPopup.OwnsPointer || StylePopup != null && StylePopup.OwnsPointer || DeathPopup != null && DeathPopup.OwnsPointer || MapPopup != null && MapPopup.OwnsPointer || FootprintPopup != null && FootprintPopup.OwnsPointer || smartFallPopup?.OwnsPointer == true; } }
        private bool OtherPointerOwner { get { return OtherBasePointerOwner || weaponStats?.Hud.OwnsPointer == true || weaponStats?.WhipConfigPanel.OwnsPointer == true || weaponStats?.BossDebuffHud.OwnsPointer == true || weaponStats?.BossDebuffConfigPanel.OwnsPointer == true || weaponStats?.BossDamageRefHud.OwnsPointer == true || weaponStats?.SpawnZoneHud.OwnsPointer == true || weaponStats?.FarmStatsHud.OwnsPointer == true || weaponStats?.BossTacticalHud.OwnsPointer == true || weaponStats?.HousingAssistantHud.OwnsPointer == true || weaponStats?.CraftTreeHud.OwnsPointer == true || weaponStats?.ChestSearchHud.OwnsPointer == true || weaponStats?.PartyStatusHud.OwnsPointer == true || weaponStats?.TravelingMerchantHud.OwnsPointer == true; } }
        internal bool OwnsPointer { get { return !failed && CanPresentNow && (State.OwnsPointer || OtherPointerOwner); } }
        internal bool TargetPointerOwned
        {
            get
            {
                if (failed || !CanPresentNow) return true;
                Vector2 raw = new Vector2(PlayerInput.MouseInfo.X * PlayerInput.RawMouseScale.X, PlayerInput.MouseInfo.Y * PlayerInput.RawMouseScale.Y);
                Vector2 point = Vector2.Transform(raw, Matrix.Invert(Main.UIScaleMatrix));
                return TargetPointOwned(point, false);
            }
        }
        internal bool TargetPointOwned(Vector2 point) { return TargetPointOwned(point, true); }
        private bool TargetPointOwned(Vector2 point, bool pure)
        {
                if (failed || !CanPresentNow) return true;
                Vector2 screen = PlayerInput.OriginalScreenSize;
                // Page hover getters describe the previous ProcessInput point.
                // Their rectangles live inside the fresh main window above;
                // retain only actual text/capture/tails outside that rectangle.
                // The toolbar owner validates its own presented geometry and
                // business revision without refreshing layout or reading R.
                bool toolbar = pure ? blueprint?.Toolbar.OwnsPoint(point) == true : blueprint?.Toolbar.HitCurrent() == true;
                return State.OwnsCurrentPointer(screen.X, screen.Y, Main.UIScaleMatrix.M11, point.X, point.Y) || ClaimsPopupPoint(point) || toolbar ||
                    inputState.HotkeyPointerOwned || notes.CapturesPointer || notes.Overlaps(new F5Rect(point.X, point.Y, 1, 1)) ||
                    information?.Adjustment.Dragging == true || BlueprintReplacementPopup?.BlockPointer == true ||
                    smartFallPopup?.Contains(point) == true || smartFallPopup?.Captured == true ||
                    smartFallPopup?.ConsumeLeft == true || smartFallPopup?.ConsumeRight == true ||
                    BlueprintPlacedUi?.ConsumeLeft == true || BlueprintPlacedUi?.ConsumeRight == true ||
                    BlueprintUi?.ConsumeLeft == true || BlueprintUi?.ConsumeRight == true || BlueprintUi?.OwnsTextToken == true ||
                    FishingUi?.ConsumeLeft == true || FishingUi?.ConsumeRight == true || FishingUi?.OwnsTextToken == true ||
                    CompanionUi?.ConsumeLeft == true || CompanionUi?.ConsumeRight == true || CompanionUi?.OwnsTextToken == true || CaptureUi?.ConsumeLeft == true || CaptureUi?.ConsumeRight == true ||
                    MiningUi?.ConsumeLeft == true || MiningUi?.ConsumeRight == true || MiscUi?.ConsumeLeft == true || MiscUi?.ConsumeRight == true || MiscUi?.OwnsTextToken == true ||
                    Browser?.ConsumeLeft == true || Browser?.ConsumeRight == true || Browser?.OwnsTextToken == true ||
                    ReforgeUi?.ConsumeLeft == true || ReforgeUi?.ConsumeRight == true || ReforgeUi?.OwnsTextToken == true ||
                    weaponStats?.CraftTreeHud.OwnsTextToken == true ||
                    RecoveryUi?.ConsumeLeft == true || RecoveryUi?.ConsumeRight == true || RecoveryUi?.Selecting == true ||
                    items?.ConsumeLeft == true || items?.ConsumeRight == true || items?.Selecting == true;
        }
        internal Func<bool> FreezeTargetUi()
        {
            bool visible = State.Visible; int page = State.Page, generation = State.Layout.Generation;
            float x = State.X, y = State.Y, scroll = State.Scroll;
            bool hotkey = HotkeyPopup?.Visible == true, style = StylePopup?.Visible == true, death = DeathPopup?.Visible == true,
                map = MapPopup?.Visible == true, footprint = FootprintPopup?.Visible == true, materials = BlueprintMaterialsUi?.Visible == true,
                replacement = BlueprintReplacementPopup?.Visible == true, fishing = FishingUi?.Visible == true, capture = CaptureUi?.Visible == true,
                companion = CompanionUi?.Visible == true;
            // This request-local closure watches actual UI context, never a
            // camera or a shared proof/owner from another capability.
            return () => State.Visible == visible && State.Page == page && State.Layout.Generation == generation && State.X == x && State.Y == y && State.Scroll == scroll &&
                (HotkeyPopup?.Visible == true) == hotkey && (StylePopup?.Visible == true) == style && (DeathPopup?.Visible == true) == death &&
                (MapPopup?.Visible == true) == map && (FootprintPopup?.Visible == true) == footprint && (BlueprintMaterialsUi?.Visible == true) == materials &&
                (BlueprintReplacementPopup?.Visible == true) == replacement && (FishingUi?.Visible == true) == fishing && (CaptureUi?.Visible == true) == capture && (CompanionUi?.Visible == true) == companion;
        }

        internal bool CanAdjustInformation { get { return information != null && information.PositionReady && biome.SharedRuntime.IsSessionActive && !failed && CanPresentNow && inputState.CanUseInput; } }
        internal void RequestInformationAdjustment()
        {
            if (!CanAdjustInformation || information.Adjustment.Active || adjustmentPending ||
                HotkeyPopup != null && HotkeyPopup.Capturing || StylePopup != null && StylePopup.HasCapture || DeathPopup != null && DeathPopup.Visible || MapPopup != null && MapPopup.Visible || FootprintPopup != null && FootprintPopup.Visible || items != null && items.Selecting) return;
            long request = ++adjustmentRequest, session = information.Session;
            bool returnToF5 = State.Visible;
            Action<bool> completed = success =>
            {
                if (request != adjustmentRequest) return;
                adjustmentPending = false;
                if (!success || information.Session != session || !information.PositionReady || !CanPresentNow || failed) return;
                HotkeyPopup?.Close(); StylePopup?.Close(); State.Close();
                information.Adjustment.Begin(information.Position.Value, returnToF5, session, information.NativeEpoch, inputState.SampleFocused && NeutralAdjustmentInput());
                information.Pointer.Invalidate(); information.PrepareHud();
                if (!information.Hud.Visible) { information.Adjustment.Cancel(); if (returnToF5) State.RestoreVisible(); return; }
                // Entry is one action. Its whole physical chord must end before
                // the HUD can acquire a new press; no binding is replayed.
                inputState.Hotkeys.SuppressHeld(); inputState.ConsumeHotkeyActions();
            };
            if (State.Visible && State.Page == 4)
            {
                adjustmentPending = true;
                if (!notes.RequestSafeLeave(completed)) adjustmentPending = false;
            }
            else completed(State.BeforeLeave == null || !State.Visible || State.BeforeLeave(-1));
        }
        private void CancelInformationAdjustment(bool restore)
        {
            adjustmentRequest++; adjustmentPending = false;
            if (information == null) return;
            bool returnToF5 = information.Adjustment.Active && information.Adjustment.ReturnToF5;
            information.Adjustment.Cancel(); information.Pointer.Invalidate();
            information.Hud.Project(information.Position.Value);
            if (restore && returnToF5 && CanPresentNow && !failed) State.RestoreVisible();
        }
        private bool NeutralAdjustmentInput()
        {
            for (int key = 0; key < HotkeyChord.KeyCount; key++) if (inputState.Hotkeys.IsDown(key)) return false;
            return true;
        }

        private bool CanPresentNow
        {
            get { return CanPresent(false); }
        }
        private bool CanPresent(bool allowMap)
        {return CanPresent(allowMap,true);}
        private bool CanPresent(bool allowMap,bool requireFocus)
        { return !biome.SharedRuntime.HasFailed && NativePresentationAvailable(allowMap,requireFocus); }
        private bool NativePresentationAvailable(bool allowMap,bool requireFocus)
            {
                Player player = Main.LocalPlayer;
                var capture = Terraria.Graphics.Capture.CaptureManager.Instance;
                return !Main.gameMenu && !Main.dedServ && (Main.netMode == 0 || Main.netMode == 1) && player != null && player.active &&
                    (!requireFocus || inputState.IsFocused) && !PlayerInput.UsingGamepad && !PlayerInput.ShouldFastUseItem &&
                    (!Main.mapFullscreen || allowMap) && !Main.hideUI && !Main.onlyDrawFancyUI && !Main.ingameOptionsWindow &&
                    !Main.inFancyUI && capture != null && !capture.Active &&
                    (!notes.OtherTextOwner || (CompanionUi?.OwnsTextToken == true || BlueprintUi != null && BlueprintUi.OwnsTextToken || FishingUi != null && FishingUi.OwnsTextToken || ReforgeUi != null && ReforgeUi.OwnsTextToken || MiscUi?.OwnsTextToken == true || Browser != null && Browser.OwnsTextToken || StylePopup != null && StylePopup.TextInput.OwnsTextToken || MapPopup != null && MapPopup.TextInput.OwnsTextToken || weaponStats?.CraftTreeHud.OwnsTextToken == true) && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest);
            }

        // Input may be taken over by vanilla after this frame's button release.
        // Recheck at the operation outlet, while retaining our own mouse lease.
        internal bool CanExecuteMerchantInput
        {
            get { return !failed && State.Ready && State.Visible && CanPresentNow && inputState.CanStartActions &&
                !PlayerInput.Triggers.Current.MapFull && !PlayerInput.Triggers.Current.ToggleCameraMode &&
                !Main.blockInput && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest &&
                Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText &&
                !(HotkeyPopup != null && HotkeyPopup.Visible) && !(StylePopup != null && StylePopup.Visible) && !(DeathPopup != null && DeathPopup.Visible) && !(MapPopup != null && MapPopup.Visible) && !(FootprintPopup != null && FootprintPopup.Visible) &&
                !(RecoveryUi != null && RecoveryUi.Selecting) && !(items != null && items.Selecting) && !(information != null && information.Adjustment.Active) && !adjustmentPending; }
        }

        internal void BeforeInput()
        { if (biome.SharedRuntime.HasFailed) { FailClosed(); return; } try { CompanionUi?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); hotkeys?.PollHiddenRegistration(); CheckLabelSession(); BlueprintUi?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText && BlueprintMaterialsUi?.Visible != true); FishingUi?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); MapPopup?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); StylePopup?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); notes.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); ReforgeUi?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); MiscUi?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText && !SecondaryModalVisible); items?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); Browser?.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); weaponStats?.CraftTreeHud.BeforeInput(!failed && CanPresentNow && inputState.CanPrepareText); } catch (Exception exception) { FailClosed("before-input",exception); } }

        internal void ProcessInput()
        {
            try
            {
                RestoreLeases();
                if (biome.SharedRuntime.HasFailed) { FailClosed(); return; }
                // A committed native inventory button keeps its real raw click
                // for DrawInventory, while vanilla's own mouseInterface gate
                // protects the earlier world ItemCheck. This is native UI
                // ownership, not a relaxed F5 hover lease. The existing update,
                // draw-finally, unavailable/session and failure restoration
                // boundaries retire it even when native Draw is skipped.
                if (NativeTargetControlOwnsPointer?.Invoke() == true && Main.LocalPlayer != null)
                {
                    nativeControlPlayer = Main.LocalPlayer;
                    nativeControlPriorInterface = nativeControlPlayer.mouseInterface;
                    nativeControlPlayer.mouseInterface = true;
                }
                RestorePositionWhenLoaded();
                State.Layout.SetHiddenFeaturesVisible(hiddenAccess != null && hiddenAccess.IsUnlocked);
                if (worldObjects != null) State.Layout.SetWorldObjectSettings(worldObjects.Preferences.Value);
                if (deaths != null) State.Layout.SetDeathInformation(deaths.CountText, deaths.DaysText);
                if (blueprint != null) State.Layout.SetBlueprintMode(blueprint.State.Active); RefreshBlueprintPageState();
                matrix = Main.UIScaleMatrix;
                Vector2 screen = PlayerInput.OriginalScreenSize;
                Vector2 raw = new Vector2(PlayerInput.MouseInfo.X * PlayerInput.RawMouseScale.X,
                    PlayerInput.MouseInfo.Y * PlayerInput.RawMouseScale.Y);
                KeyboardState keySample = inputState.KeyboardSample;
                // F5 is an action pulse from the shared trusted input owner,
                // not the frozen physical level. Target cancellation consumes
                // this edge before restoring its page; a held F5 must never
                // become a new press when Busy clears. Do not suppress F5's
                // held tail here: that global native-input barrier also eats W.
                bool f5 = !(TargetGestureBusy?.Invoke() ?? false) && inputState.Hotkeys.IsNew((int)Keys.F5) && !(HotkeyPopup != null && HotkeyPopup.Capturing);
                if (f5 && !State.Visible && inputState.CanUseInput && journey != null && journey.IsMenuOpen)
                    journey.CloseMenu();
                // Map/camera requests precede their modal flags and draw layers.
                // The shell and Notes must yield the same newly sampled input.
                bool inputActive = !failed && CanPresentNow && inputState.CanUseInput && !inputState.NativeUiTransitionRequest &&
                    !PlayerInput.Triggers.Current.MapFull && !PlayerInput.Triggers.Current.ToggleCameraMode;
                // State.Update still closes actual controls on unavailable
                // input. Preserve the reason before its hidden-view consumer
                // runs, including a modal that never produced a focus-loss
                // sample. Real navigation and other unavailable causes retire.
                if (!inputActive)
                {
                    if (TemporaryPresentationUnavailable) BlueprintUi?.LoseFocus();
                    else if (BlueprintUi?.Submenu == true) BlueprintUi.Suspend();
                }
                Vector2 pointer = Vector2.Transform(raw, Matrix.Invert(matrix));
                var secondaryEntry = SecondaryEntryAt(pointer, screen);
                bool dynamicEntry = SecondaryDynamicAt(pointer,screen);
                bool materialsWasVisible = BlueprintMaterialsUi?.Visible == true;
                bool inventoryCloseBlocked = State.Visible && SecondaryModalVisible;
                bool materialsParentEntry=materialsWasVisible && BlueprintMaterialsUi.Captured==false && !BlueprintMaterialsUi.Contains(pointer.X,pointer.Y) &&
                    (BlueprintUi?.MaterialsEntryAt(pointer)==true || BlueprintPlacedUi?.MaterialsEntryAt(pointer)==true);
                BlueprintMaterialsUi?.Process(inputActive, pointer, inputState.SampleFocused, PlayerInput.ScrollWheelDeltaForUI, f5);
                if (materialsWasVisible && BlueprintMaterialsUi?.Visible != true) BlueprintPlacedUi?.ResumeAfterMaterials();
                if (materialsWasVisible && f5) { inputState.Hotkeys.SuppressKey((int)Keys.F5); f5 = false; }
                bool adjusting = information != null && information.Adjustment.Active;
                // Native menu entry is the ordinary world-exit edge. Preserve
                // the last valid cached foreground sample before UI teardown;
                // focus loss has already cancelled it in UpdatePrefix.
                if (adjusting && Main.gameMenu && inputState.SampleFocused)
                { information.FinishNormalAdjustment(); adjusting = false; }
                if (adjusting && (!inputActive || !information.InputGeometryCurrent || inputState.Hotkeys.IsNew((int)Keys.Escape) || inputState.Hotkeys.IsNew(257) || f5))
                {
                    CancelInformationAdjustment(inputActive);
                    inputState.Hotkeys.SuppressHeld(); inputState.ConsumeHotkeyActions(); f5 = false;
                }
                if (!inputActive && adjustmentPending) CancelInformationAdjustment(false);
                // Compose the complete page before release dispatch. An upstream
                // list/font change must retire old targets, including the footer.
                if (State.Visible && (State.Page==0 || State.Page==1 || State.Page==2 || State.Page==5 || State.Page==6 || State.Page==8) && renderer.RefreshResources())
                {
                    RefreshBlueprintPageState();
                    renderer.Prepare(State,screen.X,screen.Y,matrix.M11);
                    PrepareBlueprintReplacement(matrix, screen, false);
                    if(State.Page==0)items?.Prepare(CanPresentNow && LayersReady,matrix,screen);
                    if(State.Page==1)PrepareMisc(CanPresentNow && LayersReady,matrix,screen);
                }
                if (StylePopup != null && StylePopup.Visible || DeathPopup != null && DeathPopup.Visible || MapPopup != null && MapPopup.Visible || FootprintPopup != null && FootprintPopup.Visible) renderer.RefreshResources();
                if (StylePopup != null && StylePopup.Visible)
                {
                    // Resource/viewport changes invalidate an in-flight gesture
                    // before its release can submit against stale geometry.
                    if (inputState.Hotkeys.IsNew(256) && !StylePopup.ContainsPointer(pointer.X, pointer.Y)) StylePopup.YieldTextToEntry();
                    StylePopup.Process(inputActive && State.Visible, State.Page, pointer.X, pointer.Y,
                        StylePopup.Layout.Matches(screen.X / matrix.M11, screen.Y / matrix.M11, matrix.M11, renderer.FontIdentity, renderer.SkinGeneration, StyleAnchor()), PlayerInput.ScrollWheelDeltaForUI);
                }
                if (companionHotkeyPopup && HotkeyPopup.Visible) CompanionUi?.Prepare(matrix, screen);
                bool companionPopupWasVisible = ProcessHotkeyPopupInput(inputActive, pointer,
                    HotkeyPopup?.Layout.Matches(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.SkinGeneration) == true,
                    PlayerInput.ScrollWheelDeltaForUI, secondaryEntry?.HotkeyTarget != null || dynamicEntry);
                if (companionPopupWasVisible) f5 = false;
                RefreshPopupAnchors();
                DeathPopup?.Process(inputActive && State.Visible, State.Page, pointer.X, pointer.Y,
                    DeathPopup.Matches(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.SkinGeneration), PlayerInput.ScrollWheelDeltaForUI);
                MapPopup?.Process(inputActive && State.Visible, pointer.X, pointer.Y, MapPopup.Matches(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.SkinGeneration), PlayerInput.ScrollWheelDeltaForUI);
                FootprintPopup?.Process(inputActive && State.Visible, State.Page, pointer.X, pointer.Y, FootprintPopup.Matches(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.SkinGeneration));
                RecoveryUi?.PotionPopup.Process(inputActive && State.Visible && State.Page==10,keySample,pointer,matrix,screen,inputState.SampleFocused,PlayerInput.ScrollWheelDeltaForUI);
                BlueprintReplacementPopup?.Process(inputActive && State.Visible && State.Page == 6, keySample, pointer, matrix, screen, inputState.SampleFocused, PlayerInput.ScrollWheelDeltaForUI);
                if (!companionPopupWasVisible || !inputActive)
                    CompanionUi?.Process(inputActive && (CompanionUi.Independent || CompanionUi.PasswordPromptVisible || State.Visible && State.Page==1),keySample,pointer,matrix,screen,inputState.SampleFocused,PlayerInput.ScrollWheelDeltaForUI);
                ValidateCompanionHotkeyAnchor();
                CaptureUi?.Process(inputActive && State.Visible && State.Page==1,keySample,pointer,matrix,screen,inputState.SampleFocused);
                FishingUi?.ProcessPopup(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,PlayerInput.ScrollWheelDeltaForUI);
                bool higherPointer = CompanionUi?.Visible == true || CompanionUi?.Captured == true || BlueprintReplacementPopup?.BlockPointer == true || materialsWasVisible || BlueprintMaterialsUi?.BlockPointer == true || FishingUi!=null && FishingUi.BlockPointer || CaptureUi!=null && (CaptureUi.OwnsPointer || CaptureUi.ConsumeLeft || CaptureUi.ConsumeRight) || RecoveryUi != null && RecoveryUi.PotionPopup.OwnsPointer || HotkeyPopup != null && HotkeyPopup.BlockPointer || StylePopup != null && StylePopup.BlockPointer || DeathPopup != null && DeathPopup.BlockPointer || MapPopup != null && MapPopup.BlockPointer || FootprintPopup != null && FootprintPopup.BlockPointer;
                bool popupPointer=higherPointer || inputState.HotkeyPointerOwned;
                bool cancelGesture=inputState.Hotkeys.IsNew((int)Keys.Escape);
                // Upper owners run first: Record -> Escape has already consumed
                // its edge. Freeze the remaining Items intent before the shared
                // barrier clears edges; never ask the child to replay raw keys.
                bool cancelItems=inputActive && State.Visible && State.Page==0 && items?.Selecting==true && cancelGesture;
                if(inputActive && (CombatInterval?.Captured==true || CombatRadius?.Captured==true || ViewZoom?.Captured==true || HoikOpacity?.Captured==true || ThemePicker?.Visible==true || cancelItems) && cancelGesture)
                {
                    // Claim Escape before child cancellation exposes controls
                    // underneath it; the input owner consumes native actions
                    // and every current dispatch edge, retaining only this tail.
                    inputState.ConsumeCancellation((int)Keys.Escape);
                    if(cancelItems)items.CancelSelection();
                }
                // Upper popup/selector owners may have consumed this epoch
                // since entry. Keep the final action on the same surviving
                // edge; the early pulse is not an independent permission.
                f5 &= inputState.Hotkeys.IsNew((int)Keys.F5);
                CombatInterval?.Process(inputActive && !higherPointer,inputState.SampleFocused,PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,inputState.Hotkeys.IsNew(256),f5 || cancelGesture,pointer.X,pointer.Y,matrix,renderer.FontIdentity,renderer.SkinGeneration);
                CombatRadius?.Process(inputActive && !higherPointer,inputState.SampleFocused,PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,inputState.Hotkeys.IsNew(256),f5 || cancelGesture,pointer.X,pointer.Y,matrix,renderer.FontIdentity,renderer.SkinGeneration);
                ViewZoom?.Process(inputActive && !higherPointer && !inputState.HotkeyCapture && !inputState.HotkeyPointerOwned,
                    inputState.SampleFocused, PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed, inputState.Hotkeys.IsNew(256),
                    f5 || cancelGesture, pointer.X, pointer.Y, matrix, renderer.FontIdentity, renderer.SkinGeneration);
                HoikOpacity?.Process(inputActive && !higherPointer, inputState.SampleFocused, PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed, inputState.Hotkeys.IsNew(256), f5 || cancelGesture, pointer.X, pointer.Y, matrix, renderer.FontIdentity, renderer.SkinGeneration);
                ThemePicker?.Process(inputActive, inputState.SampleFocused, higherPointer, PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed, inputState.Hotkeys.IsNew(256), PlayerInput.MouseInfo.RightButton == ButtonState.Pressed, inputState.Hotkeys.IsNew(257), f5 || cancelGesture, pointer.X, pointer.Y);
                popupPointer|=(CombatInterval?.OwnsPointer==true || CombatRadius?.OwnsPointer==true || ViewZoom?.OwnsPointer==true || HoikOpacity?.OwnsPointer==true || ThemePicker?.OwnsPointer==true);
                bool fallPopupOwned = ProcessSmartFallPopup(inputActive && !higherPointer && !inputState.HotkeyCapture, f5, pointer, screen);
                popupPointer |= fallPopupOwned;
                if (fallPopupOwned) dynamicEntry = false;
                f5 &= inputState.Hotkeys.IsNew((int)Keys.F5);
                bool closeFromInventory = false;
                if (inputActive && State.Ready && (State.Visible || f5) && !inventoryCloseBlocked &&
                    !SecondaryModalVisible && !adjusting && !adjustmentPending && !(TargetGestureBusy?.Invoke() ?? false) &&
                    RecoveryUi?.Selecting != true && items?.Selecting != true && !Main.blockInput && !Main.drawingPlayerChat &&
                    !Main.editSign && !Main.editChest && Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText && !notes.OtherTextOwner)
                {
                    // A shared F5/Inventory binding is one gesture. While closed,
                    // F5 opens the menu and its delayed native mapping is consumed.
                    bool wasVisible = State.Visible;
                    var mouseClick = Input.HostInputState.InventoryMouseClick.Native;
                    if (wasVisible && PlayerInput.Triggers.Current.Inventory && (inputState.Hotkeys.IsNew(256) || inputState.Hotkeys.IsNew(257)))
                    {
                        // Our pointer owners retain the real click, even when it
                        // also maps to Inventory. Native surfaces retain theirs.
                        if (popupPointer || TargetPointOwned(pointer)) mouseClick = Input.HostInputState.InventoryMouseClick.Interface;
                        else if (!Main.playerInventory && Main.LocalPlayer is Player player && !player.mouseInterface && !player.lastMouseInterface &&
                            player.talkNPC < 0 && player.sign < 0) mouseClick = Input.HostInputState.InventoryMouseClick.CloseMenu;
                    }
                    closeFromInventory = inputState.ConsumeInventoryKeyPress(f5Only: !wasVisible, mouseClick: mouseClick) && wasVisible;
                }
                // Inventory first receives the real edge for a mouse binding.
                // Then claim only the owned native mouse sources for future
                // mappings; ConsumeSample covers both current button tails.
                if (smartFallPopup?.ConsumeLeft == true) inputState.ClaimUiMousePress(256);
                if (smartFallPopup?.ConsumeRight == true) inputState.ClaimUiMousePress(257);
                State.Update(new F5Input
                {
                    Width = screen.X, Height = screen.Y, Scale = matrix.M11, X = pointer.X, Y = pointer.Y,
                    Active = inputActive,
                    Focused = inputState.SampleFocused,
                    F5 = f5,
                    CloseMenu = closeFromInventory,
                    Left = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed,
                    Right = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed,
                    BlockPointer = popupPointer,
                    SecondaryEntry = fallPopupOwned ? null : secondaryEntry,
                    Wheel = PlayerInput.ScrollWheelDeltaForUI,
                    PageWheelHandled = CompanionUi?.ConsumeWheel == true || CompanionUi?.OwnsPointer == true || BlueprintReplacementPopup?.ConsumeWheel == true || materialsWasVisible || BlueprintMaterialsUi?.ConsumeWheel == true || (CombatInterval?.ConsumeWheel==true || CombatRadius?.ConsumeWheel==true || ViewZoom?.ConsumeWheel==true || HoikOpacity?.ConsumeWheel==true || ThemePicker?.ConsumeWheel==true) || smartFallPopup?.ConsumeWheel == true || FishingUi!=null && FishingUi.BlocksPageWheel || CaptureUi != null && CaptureUi.OwnsPointer || RecoveryUi != null && RecoveryUi.ConsumeWheel || HotkeyPopup != null && HotkeyPopup.ConsumeWheel || StylePopup != null && StylePopup.ConsumeWheel || DeathPopup != null && DeathPopup.Visible || MapPopup != null && MapPopup.Visible || FootprintPopup != null && FootprintPopup.Visible || inputActive && (notes.Wheel(pointer.X, pointer.Y, PlayerInput.ScrollWheelDeltaForUI) || Browser != null && Browser.Wheel(pointer.X, pointer.Y, PlayerInput.ScrollWheelDeltaForUI))
                });
                if (smartFallPopup?.Visible == true && !SmartFallParentCurrent) smartFallPopup.Close();
                // Blueprint's ProcessInput below owns hidden-view teardown and
                // distinguishes focus suspension from an explicit departure.
                // Repeating Suspend here would cancel its accepted read job.
                if (!State.Visible) { secondaryNavigation++; CloseBlueprintReplacementConfiguration(); MiscUi?.Suspend(); FishingUi?.Suspend(); CaptureUi?.Close(); CompanionUi?.CloseWithParent(); MiningUi?.Suspend(); if (!companionHotkeyPopup) HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close(); }
                notes.ProcessInput(inputActive, matrix, screen, raw, inputState.SampleFocused, popupPointer, keySample);
                if(items!=null)items.SecondaryOnly=popupPointer && dynamicEntry;
                items?.ProcessInput(inputActive, keySample, pointer, State.Layout.Matches(screen.X, screen.Y, matrix.M11, State.Page), inputState.SampleFocused, popupPointer && !dynamicEntry);
                if(RecoveryUi!=null)RecoveryUi.SecondaryOnly=popupPointer && dynamicEntry;
                RecoveryUi?.ProcessInput(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !dynamicEntry);
                if(ReforgeUi!=null)ReforgeUi.SecondaryOnly=popupPointer && dynamicEntry;
                ReforgeUi?.ProcessInput(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !dynamicEntry);
                if(MiningUi!=null)MiningUi.SecondaryOnly=popupPointer && dynamicEntry;
                MiningUi?.ProcessInput(inputActive,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !dynamicEntry);
                if(MiscUi!=null)MiscUi.SecondaryOnly=popupPointer && dynamicEntry;
                MiscUi?.ProcessInput(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !dynamicEntry);
                if(BlueprintUi!=null)BlueprintUi.SecondaryOnly=materialsWasVisible;
                BlueprintUi?.ProcessInput(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !materialsParentEntry);
                if(BlueprintPlacedUi!=null)BlueprintPlacedUi.SecondaryOnly=materialsWasVisible;
                BlueprintPlacedUi?.ProcessInput(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !materialsParentEntry);
                if(FishingUi!=null)FishingUi.SecondaryOnly=popupPointer && dynamicEntry;
                FishingUi?.ProcessInput(inputActive,keySample,pointer,State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page),inputState.SampleFocused,popupPointer && !dynamicEntry,PlayerInput.ScrollWheelDeltaForUI);
                Browser?.Process(inputActive, pointer, popupPointer, State.Layout.Matches(screen.X, screen.Y, matrix.M11, State.Page));
                if (information != null)
                {
                    var adjustment = information.Adjustment; bool wasActive = adjustment.Active;
                    var mouse = PlayerInput.MouseInfo;
                    WindowPosition submitted = adjustment.Step(new Information.InformationPointerSample
                    {
                        Active = inputActive, Focused = inputState.SampleFocused,
                        Neutral = wasActive && !adjustment.Dragging && NeutralAdjustmentInput(),
                        NewLeft = inputState.Hotkeys.IsNew(256), Left = mouse.LeftButton == ButtonState.Pressed,
                        X = pointer.X, Y = pointer.Y, Geometry = information.Hud.GeometryVersion, Session = information.Session,
                        NativeEpoch = wasActive ? information.NativeEpoch : 0,
                        CanGrab = wasActive && information.Pointer.CanGrab(information.Tick, information.Session),
                        HigherOwner = State.Visible || notes.OwnsPointer || ReforgeUi != null && ReforgeUi.OwnsPointer || RecoveryUi != null && RecoveryUi.OwnsPointer || items != null && items.OwnsPointer ||
                            HotkeyPopup != null && HotkeyPopup.BlockPointer || StylePopup != null && StylePopup.BlockPointer ||
                            wasActive && information.Pointer.NativeOwnsPointer(information.Tick, information.Session)
                    }, information.Hud.Bounds);
                    if (submitted != null) information.SetPosition(submitted);
                    if (wasActive)
                    {
                        information.Hud.Project(adjustment.Draft ?? information.Position.Value);
                        if (!adjustment.Active && inputActive && adjustment.ReturnToF5) State.RestoreVisible();
                    }
                }
                if (State.ClickedHotkey != null)
                    OpenHotkey(State.ClickedHotkey.HotkeyTarget, State.ClickedHotkey.Rect.Offset(State.X + State.Layout.Viewport.X, State.Y + State.Layout.Viewport.Y - State.Scroll));
                if(State.ClickedControl!=null) NavigateSecondary(State.ClickedControl);
                if(State.ClickedControl!=null && EntityLabelControls.IsStyle(State.Command) && renderer.EntityControls?.Available(State.Command)==true)
                    { var target=EntityLabelControls.Target(State.Command).Value;var command=State.Command;LeaveMapForSecondary(()=>{HotkeyPopup?.Close();StylePopup.Click(target,PopupAnchor(command),State.Page);}); }
                bool f5OwnsTextInput = State.Visible && (notes.OtherTextOwner || CompanionUi?.OwnsTextToken == true || BlueprintUi?.OwnsTextToken == true || FishingUi?.OwnsTextToken == true || ReforgeUi?.OwnsTextToken == true || MiscUi?.OwnsTextToken == true || Browser?.OwnsTextToken == true || StylePopup?.TextInput.OwnsTextToken == true || MapPopup?.TextInput.OwnsTextToken == true);
                bool f5BlocksWeaponInput = State.OwnsPointer || State.ConsumeLeft || State.ConsumeRight || higherPointer || ThemePicker?.Visible == true || OtherBasePointerOwner || f5OwnsTextInput;
                bool baseWeaponInput = inputActive && !f5BlocksWeaponInput;
                weaponStats?.WhipConfigPanel.UpdateInteraction(baseWeaponInput);
                bool weaponModalOpen = weaponStats?.WhipConfigPanel.Visible == true || weaponStats?.BossDebuffConfigPanel.Visible == true || weaponStats?.CraftTreeHud.ExplorerVisible == true;
                // Input priority matches visual Z-order (front-to-back):
                // Open modals > ChestSearchHud > TravelingMerchantHud > PartyStatusHud > CraftTreeHud (pinned) > HousingAssistant > BossTactical > FarmStats > SpawnZone > BossDamageRef > BossDebuffHud > WeaponStatsHud.
                bool mapHintsActive = !failed && CanPresent(true) && Main.mapFullscreen && inputState.CanUseInput &&
                    !inputState.NativeUiTransitionRequest && !PlayerInput.Triggers.Current.MapFull && !PlayerInput.Triggers.Current.ToggleCameraMode;
                weaponStats?.MapWorldHintsOverlay.UpdateMapInteraction(mapHintsActive);
                if (mapHintsActive && weaponStats?.MapWorldHintsOverlay.OwnsPointer == true)
                {
                    LeaseMouseInterface();
                }

                weaponStats?.ChestSearchHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen);
                bool chestSearchOwns = weaponStats?.ChestSearchHud.OwnsPointer == true;
                weaponStats?.TravelingMerchantHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns);
                bool travelOwns = weaponStats?.TravelingMerchantHud.OwnsPointer == true;
                weaponStats?.PartyStatusHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns && !travelOwns);
                bool partyOwns = weaponStats?.PartyStatusHud.OwnsPointer == true;
                weaponStats?.CraftTreeHud.UpdateInteraction(
                    baseWeaponInput && weaponStats?.WhipConfigPanel.Visible != true && weaponStats?.BossDebuffConfigPanel.Visible != true &&
                    (weaponStats?.CraftTreeHud.ExplorerVisible == true || (!chestSearchOwns && !travelOwns && !partyOwns)),
                    inputState.KeyboardSample, inputState.SampleFocused);
                bool craftOwns = weaponStats?.CraftTreeHud.OwnsPointer == true;
                weaponStats?.HousingAssistantHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns && !travelOwns && !partyOwns && !craftOwns);
                bool housingOwns = weaponStats?.HousingAssistantHud.OwnsPointer == true;
                weaponStats?.BossTacticalHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns && !travelOwns && !partyOwns && !craftOwns && !housingOwns);
                bool bossTacOwns = weaponStats?.BossTacticalHud.OwnsPointer == true;
                weaponStats?.FarmStatsHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns && !travelOwns && !partyOwns && !craftOwns && !housingOwns && !bossTacOwns);
                bool farmOwns = weaponStats?.FarmStatsHud.OwnsPointer == true;
                weaponStats?.SpawnZoneHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns && !travelOwns && !partyOwns && !craftOwns && !housingOwns && !bossTacOwns && !farmOwns);
                bool spawnOwns = weaponStats?.SpawnZoneHud.OwnsPointer == true;
                weaponStats?.BossDamageRefHud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !chestSearchOwns && !travelOwns && !partyOwns && !craftOwns && !housingOwns && !bossTacOwns && !farmOwns && !spawnOwns);
                bool bossRefOwns = weaponStats?.BossDamageRefHud.OwnsPointer == true;
                bool upperNonModalOwns = chestSearchOwns || travelOwns || partyOwns || craftOwns || housingOwns || bossTacOwns || farmOwns || spawnOwns || bossRefOwns;
                weaponStats?.BossDebuffHud.UpdateInteraction(baseWeaponInput && weaponStats?.WhipConfigPanel.Visible != true && weaponStats?.CraftTreeHud.ExplorerVisible != true && !upperNonModalOwns);
                weaponStats?.BossDebuffConfigPanel.UpdateInteraction(baseWeaponInput && weaponStats?.WhipConfigPanel.Visible != true && weaponStats?.CraftTreeHud.ExplorerVisible != true, weaponStats?.BossDebuffHud.OwnsPointer == true);
                weaponStats?.Hud.UpdateInteraction(baseWeaponInput && !weaponModalOpen && !upperNonModalOwns && weaponStats?.BossDebuffHud.OwnsPointer != true);
                if (weaponStats != null)
                {
                    bool combatActionAllowed = inputActive && !OwnsPointer && !weaponModalOpen;
                    weaponStats.OffhandTrigger.Update(weaponStats.Preferences.Value, weaponStats.CurrentDebuffViewModel, combatActionAllowed);
                    weaponStats.WhipSwitcher.Update(weaponStats.WhipSwitchEnabled, weaponStats.WhipCycle, weaponStats.WhipSwitchEveryHits, weaponStats.WhipReturnToFirst, combatActionAllowed && !weaponStats.OffhandTrigger.IsBusy);
                }
                if (OwnsPointer) LeaseMouseInterface();
                bool uiWheelOwner = PlayerInput.ScrollWheelDeltaForUI != 0 &&
                    (State.ConsumeWheel || notes.ConsumeWheel || Browser?.ConsumeWheel == true || items?.ConsumeWheel == true || weaponStats?.CraftTreeHud.ConsumeWheel == true || weaponStats?.ChestSearchHud.ConsumeWheel == true || weaponStats?.PartyStatusHud.ConsumeWheel == true);
                ConsumeSample();
                SubmitPosition();
                // Settings owns intent; the Feature still owns actual state and
                // its failure latch. Loading or a failure cannot become a click.
                if ((State.Command == F5Command.EnableBiome || State.Command == F5Command.DisableBiome) && biome.CanObserveLocalPlayer && preferences.BiomeLoaded && !biome.FeatureFailed)
                    preferences.SetBiomeEnabled(State.Command == F5Command.EnableBiome);
                else if (State.ClickedControl != null && WorldTargetControls.IsStyle(State.Command) && renderer.WorldControls != null && renderer.WorldControls.Available(State.Command))
                {
                    HotkeyPopup?.Close();
                    var styleTarget=WorldTargetControls.Target(State.Command).Value; var styleCommand=State.Command;
                    LeaveMapForSecondary(()=>StylePopup.Click(styleTarget, PopupAnchor(styleCommand), State.Page));
                }
                else if (State.ClickedControl != null && WorldObjectControls.IsStyle(State.Command) && renderer.ObjectControls != null && renderer.ObjectControls.Available(State.Command))
                {
                    HotkeyPopup?.Close();
                    var styleTarget=WorldObjectControls.Target(State.Command).Value; var styleCommand=State.Command;
                    LeaveMapForSecondary(()=>StylePopup.Click(styleTarget, PopupAnchor(styleCommand), State.Page));
                }
                else if (State.ClickedControl != null && Information.InformationControls.IsStyle(State.Command) && renderer.InformationControls != null && renderer.InformationControls.Available(State.Command))
                {
                    HotkeyPopup?.Close();
                    var styleTarget=Information.InformationControls.Target(State.Command).Value; var styleCommand=State.Command;
                    LeaveMapForSecondary(()=>StylePopup.Click(styleTarget, PopupAnchor(styleCommand), State.Page));
                }
                else if (State.Command == F5Command.AdjustInformation) RequestInformationAdjustment();
                else if (State.ClickedControl != null && GuidanceControls.IsStyle(State.Command) && renderer.GuidanceControls != null && renderer.GuidanceControls.Available(State.Command))
                {
                    HotkeyPopup?.Close();
                    var styleTarget=GuidanceControls.Target(State.Command).Value; var styleCommand=State.Command;
                    LeaveMapForSecondary(()=>StylePopup.Click(styleTarget, PopupAnchor(styleCommand), State.Page));
                }
                else { renderer.EntityControls?.Execute(State.Command); renderer.WorldControls?.Execute(State.Command); renderer.ObjectControls?.Execute(State.Command);
                    renderer.GuidanceControls?.Execute(State.Command);
                    if (JourneyControls.Owns(State.Command) && renderer.JourneyControls != null && renderer.JourneyControls.Available(State.Command))
                        RequestJourneyCommand(State.Command, false);
                    bool openWeaponSubConfig = State.Command == F5Command.WhipSwitchConfigure || State.Command == F5Command.BossDebuffConfigure;
                    renderer.WeaponStatsControls?.Execute(State.Command);
                    if (openWeaponSubConfig) State.Close();
                    renderer.CombatControls?.Execute(State.Command);
                    renderer.CombatExperimentControls?.Execute(State.Command);
                    renderer.CombatObservationControls?.Execute(State.Command);
                    renderer.BlueprintControls?.Execute(State.Command);
                    if (State.Command == F5Command.AboutRevealHidden)
                    {
                        // ConsumeSample above owns the whole fifth release before
                        // publishing visibility. Unlocking never submits an operation.
                        if (State.Layout.About.CompleteTitleClick(State.TitleClickMilliseconds, State.TitleClickIdentity))
                        {
                            State.Layout.SetHiddenFeaturesVisible(true);
                            hotkeys?.PollHiddenRegistration();
                            try { ShortFeedback?.Show("hidden-entry.revealed", "隐藏功能已显示", true, () => hiddenAccess.IsUnlocked, ShortFeedback.Capture()); }
                            catch { /* A presentation failure cannot revoke access or repeat the gesture. */ }
                        }
                    }
                    else State.Layout.About.Execute(State.Command);
                    renderer.MovementControls?.Execute(State.Command);
                    if (State.Command == F5Command.MovementFallConfigure)
                    {
                        if (smartFallPopup?.Visible == true)
                        {
                            smartFallPopupSession = biome.SharedRuntime.Generation;
                            PrepareSmartFallPopup(matrix, screen);
                        }
                        else smartFallPopup?.Close();
                    }
                    renderer.ViewControls?.Execute(State.Command); renderer.DeathControls?.Execute(State.Command); renderer.MapControls?.Execute(State.Command); renderer.FootprintControls?.Execute(State.Command); renderer.AnnouncementControls?.Execute(State.Command);
                    if (State.Command != F5Command.EnableBiome && State.Command != F5Command.DisableBiome) renderer.InformationControls?.Execute(State.Command); }
                bool ordinaryHotkey = !(TargetGestureBusy?.Invoke() ?? false) && inputActive && !(information != null && information.Adjustment.Active) && !adjustmentPending && !Main.blockInput && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest &&
                    Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText && !OwnsPointer &&
                    !materialsWasVisible && BlueprintMaterialsUi?.Visible != true && BlueprintReplacementPopup?.Visible != true && !(HotkeyPopup != null && HotkeyPopup.Visible) && !(StylePopup != null && StylePopup.Visible) && !(DeathPopup != null && DeathPopup.Visible) && !(MapPopup != null && MapPopup.Visible) && !(FootprintPopup != null && FootprintPopup.Visible) && !(RecoveryUi != null && RecoveryUi.Selecting) && !(items != null && items.Selecting);
                bool gameplay = ordinaryHotkey && !(Main.LocalPlayer != null && Main.LocalPlayer.mouseInterface);
                // Native CreativeUI owns mouseInterface while hovered. Its own
                // switch must still close the active R session in both supported
                // modes. Only this close bypasses native hover; every ordinary
                // text/modal/popup/gesture gate and the same Stop owner survive.
                bool journeyClose = ordinaryHotkey && journey != null && journey.IsActive && !journeyLeavePending && !inputState.HotkeyCapture;
                // Older development profiles have no target owner or actions;
                // do not evaluate the new native observation gate for them.
                bool targetHotkey = Browser != null && CanTargetInput && !TargetPointerOwned;
                // Fullscreen map owns native mouseInterface. Admit only its
                // registered master switch, through the same binding engine.
                bool mapHotkey = !failed && maps != null && Main.mapFullscreen && CanPresent(true) && inputState.CanUseInput &&
                    !PlayerInput.Triggers.Current.MapFull && !PlayerInput.Triggers.Current.ToggleCameraMode && !Main.blockInput &&
                    Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText && !inputState.HotkeyCapture;
                dispatchGameplay = gameplay;
                dispatchOrdinaryKeyboard = ordinaryHotkey && !inputState.HotkeyCapture;
                dispatchBlueprint = !uiWheelOwner && CanDispatchBlueprintEdit(inputActive, materialsWasVisible, popupPointer);
                dispatchJourneyClose = journeyClose;
                dispatchTarget = targetHotkey; dispatchMap = mapHotkey;
                dispatchCompanion = inputActive && CanToggleCompanionsFromHotkey;
                // A single compiled-match pass owns every primary. In particular,
                // a bound Mouse1 cannot both confirm a preview and start a drag.
                hotkeys?.CompanionSettings?.Refresh(companions, hotkeys.Bindings, CompanionUi?.HotkeyProfile ?? Guid.Empty);
                hotkeys?.Bindings.Dispatch(inputState.Hotkeys, Main.netMode == 0 ? HotkeyContext.SinglePlayer : HotkeyContext.Multiplayer,
                    gameplay, admit: admitHotkey);
                QuickItems?.AfterDispatch(gameplay);
            }
            catch (Exception exception) { FailClosed("input",exception); ConsumeSample(); }
        }

        // The world editor remains suspended while F5 is visible. Only an
        // already admitted trim-confirm intent may finish its native UI proof
        // through the existing ordinary-F5 hover admission, with all actual
        // modal/text/gesture/tail owners still closed. Contains is not a gate.
        internal bool CanRetainBlueprintTrimConfirmation { get { return !failed && CanPresentNow && State.Visible && !OtherPointerOwner &&
            CanDispatchBlueprintEdit(inputState.CanRetainIntent, false, false); } }

        private bool CanDispatchBlueprintEdit(bool inputActive, bool materialsWasVisible, bool higherPointer)
        {
            if (blueprint == null || blueprintLeavePending || !inputActive || higherPointer || inputState.HotkeyCapture ||
                (TargetGestureBusy?.Invoke() ?? false) || information != null && information.Adjustment.Active || adjustmentPending ||
                blueprint.NativeUiBusy || notes.OwnsPointer || notes.OtherTextOwner || State.PointerBlocked || State.ConsumeLeft || State.ConsumeRight ||
                materialsWasVisible || BlueprintMaterialsUi?.Visible == true || BlueprintReplacementPopup?.Visible == true || BlueprintContent != BlueprintContentMode.None || FishingUi?.Visible == true ||
                HotkeyPopup?.Visible == true || StylePopup?.Visible == true || DeathPopup?.Visible == true || MapPopup?.Visible == true || FootprintPopup?.Visible == true ||
                RecoveryUi?.Selecting == true || items?.Selecting == true || CombatInterval?.OwnsPointer == true || CombatRadius?.OwnsPointer == true || ViewZoom?.OwnsPointer == true || HoikOpacity?.OwnsPointer == true || ThemePicker?.OwnsPointer == true ||
                Browser?.OwnsTextToken == true || weaponStats?.CraftTreeHud.OwnsTextToken == true || CaptureUi?.Visible == true) return false;
            // Ordinary F5 hover is the only relaxed pointer owner. A foreign
            // native lease, an actual UI gesture, or a world overlay still wins.
            if (State.Visible)
                return State.Ready && (!Main.LocalPlayer.mouseInterface || ReferenceEquals(leasedPlayer, Main.LocalPlayer) && !priorMouseInterface);
            return !OwnsPointer && !Main.LocalPlayer.mouseInterface;
        }

        private bool AdmitHotkey(HotkeyAction action, HotkeyChord chord)
        {
            // Hover may coexist with this keyboard-only UI intent. A mouse
            // primary already owned by a real control can never also toggle it.
            if(action.Id==CompanionWindow.ActionId)return dispatchCompanion && CompanionHotkeyPointerFree(chord);
            if (blueprint != null && blueprint.ProjectionEditing && blueprint.CanRetainEdit &&
                (chord.MainKey == 256 || chord.MainKey == 257))
                return dispatchBlueprint && action.Id == BlueprintControls.ConfirmTrimAction &&
                    blueprint.CanInvokeConfirmTrim && blueprint.AcceptsWorldEditMousePrimary(chord);
            if (action.Id == BlueprintControls.MirrorAction || action.Id == BlueprintControls.TrimAction || action.Id == BlueprintControls.ConfirmTrimAction)
                return dispatchBlueprint;
            if (dispatchGameplay) return true;
            // Keyboard-bound feature toggles/commands remain usable while hovering
            // vanilla interactive inventory/hotbar/chest slots (mouseInterface == true).
            // Mouse-bound hotkeys (MainKey >= 256), quick-use world item slots, and
            // dedicated target/blueprint/map actions retain their stricter gates.
            if ((action.Id == WeaponStats.WeaponStatsControls.CraftTreePinHoverActionId || action.Id == WeaponStats.WeaponStatsControls.ChestSearchActionId) && (dispatchOrdinaryKeyboard || dispatchGameplay))
                return true;
            if (dispatchOrdinaryKeyboard && chord != null && chord.MainKey < 256 &&
                action.Id != AnnouncementControls.SendActionId &&
                action.Id != "item-browser.query" &&
                !action.Id.StartsWith("items.quick-use.", StringComparison.Ordinal))
                return true;
            if (dispatchJourneyClose && action.Id == JourneyControls.ActionId) return true;
            if (dispatchTarget && (action.Id == AnnouncementControls.SendActionId || action.Id == "item-browser.query")) return true;
            return dispatchMap && (action.Id == MapControls.ActionId || footprints != null && action.Id == FootprintControls.ActionId);
        }

        private void ConsumeSample()
        {
            if (CompanionUi?.ConsumeLeft == true || BlueprintReplacementPopup?.ConsumeLeft == true || (CombatInterval?.ConsumeLeft==true || CombatRadius?.ConsumeLeft==true || ViewZoom?.ConsumeLeft==true || HoikOpacity?.ConsumeLeft==true || ThemePicker?.ConsumeLeft==true) || smartFallPopup?.ConsumeLeft == true || BlueprintMaterialsUi != null && BlueprintMaterialsUi.ConsumeLeft || BlueprintPlacedUi?.ConsumeLeft == true || BlueprintUi != null && BlueprintUi.ConsumeLeft || FishingUi != null && FishingUi.ConsumeLeft || CaptureUi != null && CaptureUi.ConsumeLeft || MiningUi != null && MiningUi.ConsumeLeft || MiscUi != null && MiscUi.ConsumeLeft || State.ConsumeLeft || Browser != null && Browser.ConsumeLeft || notes.ConsumeLeft || ReforgeUi != null && ReforgeUi.ConsumeLeft || RecoveryUi != null && RecoveryUi.ConsumeLeft || items != null && items.ConsumeLeft || information != null && information.Adjustment.ConsumeLeft || weaponStats?.Hud.ConsumeLeft == true || weaponStats?.WhipConfigPanel.ConsumeLeft == true || weaponStats?.BossDebuffHud.ConsumeLeft == true || weaponStats?.BossDebuffConfigPanel.ConsumeLeft == true || weaponStats?.BossDamageRefHud.ConsumeLeft == true || weaponStats?.SpawnZoneHud.ConsumeLeft == true || weaponStats?.FarmStatsHud.ConsumeLeft == true || weaponStats?.BossTacticalHud.ConsumeLeft == true || weaponStats?.HousingAssistantHud.ConsumeLeft == true || weaponStats?.CraftTreeHud.ConsumeLeft == true || weaponStats?.ChestSearchHud.ConsumeLeft == true || weaponStats?.PartyStatusHud.ConsumeLeft == true || weaponStats?.TravelingMerchantHud.ConsumeLeft == true || weaponStats?.MapWorldHintsOverlay.ConsumeLeft == true)
            {
                PlayerInput.Triggers.Current.MouseLeft = false;
                PlayerInput.Triggers.JustPressed.MouseLeft = false;
                PlayerInput.Triggers.JustReleased.MouseLeft = false;
                Main.mouseLeft = false;
            }
            if (CompanionUi?.ConsumeRight == true || BlueprintReplacementPopup?.ConsumeRight == true || ThemePicker?.ConsumeRight == true || smartFallPopup?.ConsumeRight == true || BlueprintMaterialsUi != null && BlueprintMaterialsUi.ConsumeRight || BlueprintPlacedUi?.ConsumeRight == true || BlueprintUi != null && BlueprintUi.ConsumeRight || FishingUi != null && FishingUi.ConsumeRight || CaptureUi != null && CaptureUi.ConsumeRight || MiningUi != null && MiningUi.ConsumeRight || MiscUi != null && MiscUi.ConsumeRight || State.ConsumeRight || Browser != null && Browser.ConsumeRight || notes.ConsumeRight || ReforgeUi != null && ReforgeUi.ConsumeRight || RecoveryUi != null && RecoveryUi.ConsumeRight || items != null && items.ConsumeRight || weaponStats?.CraftTreeHud.ConsumeRight == true || weaponStats?.ChestSearchHud.ConsumeRight == true || weaponStats?.PartyStatusHud.ConsumeRight == true || weaponStats?.TravelingMerchantHud.ConsumeRight == true)
            {
                PlayerInput.Triggers.Current.MouseRight = false;
                PlayerInput.Triggers.JustPressed.MouseRight = false;
                PlayerInput.Triggers.JustReleased.MouseRight = false;
                Main.mouseRight = false;
            }
            if (CompanionUi?.ConsumeWheel == true || BlueprintReplacementPopup?.ConsumeWheel == true || (CombatInterval?.ConsumeWheel==true || CombatRadius?.ConsumeWheel==true || ViewZoom?.ConsumeWheel==true || HoikOpacity?.ConsumeWheel==true || ThemePicker?.ConsumeWheel==true) || smartFallPopup?.ConsumeWheel == true || BlueprintMaterialsUi != null && BlueprintMaterialsUi.ConsumeWheel || BlueprintPlacedUi?.ConsumeWheel == true || BlueprintUi != null && BlueprintUi.ConsumeWheel || FishingUi != null && FishingUi.ConsumeWheel || CaptureUi != null && CaptureUi.OwnsPointer || State.ConsumeWheel || Browser != null && Browser.ConsumeWheel || notes.ConsumeWheel || RecoveryUi != null && RecoveryUi.ConsumeWheel || items != null && items.ConsumeWheel || HotkeyPopup != null && HotkeyPopup.ConsumeWheel || StylePopup != null && StylePopup.ConsumeWheel || DeathPopup != null && DeathPopup.ConsumeWheel || MapPopup != null && MapPopup.ConsumeWheel || FootprintPopup != null && FootprintPopup.OwnsPointer || weaponStats?.CraftTreeHud.ConsumeWheel == true || weaponStats?.ChestSearchHud.ConsumeWheel == true || weaponStats?.PartyStatusHud.ConsumeWheel == true)
            { PlayerInput.ScrollWheelDelta = 0; PlayerInput.ScrollWheelDeltaForUI = 0; }
            // Absolute wheel and physical MouseInfo are never changed. Consumed
            // button transitions/deltas are never restored or replayed later.
        }

        internal void AfterUpdate()
        {
            try
            {
                RestoreLeases();
                if (!State.Visible || State.Page != 5) State.Layout.About.Leave();
                RestorePositionWhenLoaded();
                CheckLabelSession();
                BlueprintMaterialsUi?.CheckSession(); BlueprintReplacementPopup?.CheckSession(); DeathPopup?.CheckSession(); MapPopup?.CheckSession(); FootprintPopup?.CheckSession();
                if (deaths != null) State.Layout.SetDeathInformation(deaths.CountText, deaths.DaysText);
                if (worldObjects != null) State.Layout.SetWorldObjectSettings(worldObjects.Preferences.Value);
                hotkeys?.Bindings.Poll();
                hotkeys?.CompanionSettings?.PollDeletions(companions, hotkeys.Bindings, CompanionUi?.HotkeyProfile ?? Guid.Empty);
                SubmitPosition();
                // Do not consume a required alert while normal game text is hidden.
                if (!Main.gameMenu && !Main.hideUI)
                {
                    preferences.TakeFeedback(displayPreferenceFeedback); hostItems?.TakeFeedback(displayPreferenceFeedback); labels?.TakeFeedback(displayPreferenceFeedback); worldTargets?.TakeFeedback(displayPreferenceFeedback); worldObjects?.TakeFeedback(displayPreferenceFeedback); information?.TakeFeedback(displayPreferenceFeedback);
                    guidance?.TakeFeedback(displayPreferenceFeedback); view?.TakeFeedback(displayPreferenceFeedback); movement?.TakeFeedback(displayPreferenceFeedback);
                    deaths?.TakeFeedback(displayPreferenceFeedback); maps?.TakeFeedback(displayPreferenceFeedback); footprints?.TakeFeedback(displayPreferenceFeedback);
                    QuickItems?.TakeFeedback(displayPreferenceFeedback); coinDeposit?.TakeFeedback(displayPreferenceFeedback); recovery?.TakeFeedback(displayPreferenceFeedback); processing?.TakeFeedback(displayPreferenceFeedback);
                    tools?.TakeFeedback(displayPreferenceFeedback);
                    blueprint?.TakeFeedback(displayPreferenceFeedback);
                    fishing?.TakeFeedback(displayPreferenceFeedback);
                    combat?.Settings.TakeFeedback(displayPreferenceFeedback);
                    combatExperiments?.TakeFeedback(displayPreferenceFeedback);
                    combatObservation?.TakeFeedback(displayPreferenceFeedback);
                    Onboarding?.State.TakeFeedback(displayPreferenceFeedback);
                    if (StylePopup?.Failure != null && StylePopup.FailureKey != reportedStyleFailure)
                    { reportedStyleFailure = StylePopup.FailureKey; displayPreferenceFeedback(StylePopup.Failure); }
                }
                if (failed)
                {
                    if (!failureNotified && !Main.gameMenu)
                    {
                        failureNotified = true;
                        Main.NewText("F5 界面出现问题，已关闭；设置已保留。", 255, 180, 90);
                    }
                    return;
                }
                if (PresentationUnavailable)
                { CloseForUnavailablePresentation(); notes.Prepare(false, matrix, PlayerInput.OriginalScreenSize); renderer.Dispose(); return; }
                // Documents finish independently; a protected/failed read still
                // finishes loading and permits in-memory use of that document.
                if (movement != null) State.Layout.SetMovementMode(movement.DashMode);
                if (smartFallPopup?.Visible == true && !SmartFallParentCurrent) smartFallPopup.Close();
                if (!preferences.UiLoaded) { State.Ready = false; notes.Prepare(CanPresentNow && LayersReady, matrix, PlayerInput.OriginalScreenSize); return; }
                if (State.Visible || CompanionUi?.Visible == true || BlueprintMaterialsUi?.Visible == true || !State.Ready) State.Ready = LayersReady && renderer.RefreshResources();
                if (!State.Ready) { CloseAndSubmitPosition(); notes.Prepare(false, matrix, PlayerInput.OriginalScreenSize); return; }
                if (State.Visible || CompanionUi?.Visible == true || BlueprintMaterialsUi?.Visible == true)
                {
                    Vector2 screen = PlayerInput.OriginalScreenSize;
                    RefreshBlueprintPageState();
                    renderer.Prepare(State, screen.X, screen.Y, matrix.M11);
                    PrepareSmartFallPopup(matrix, screen);
                    PrepareBlueprintReplacement(matrix, screen, true);
                    if (State.Page == 2) renderer.PrepareMapValue();
                    HotkeyPopup?.Prepare(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.PopupMeasure, renderer.SkinGeneration);
                    StylePopup?.Prepare(screen.X / matrix.M11, screen.Y / matrix.M11, matrix.M11, renderer.FontIdentity, renderer.PopupMeasure, renderer.SkinGeneration, StyleAnchor());
                    RefreshPopupAnchors();
                    DeathPopup?.Prepare(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.PopupMeasure, renderer.SkinGeneration);
                    MapPopup?.Prepare(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.PopupMeasure, renderer.SkinGeneration);
                    FootprintPopup?.Prepare(screen.X / matrix.M11, screen.Y / matrix.M11, renderer.FontIdentity, renderer.PopupMeasure, renderer.SkinGeneration);

                    // Emote Bubbles runs before the modal early-return layers.
                    // Clear only the old pointer-triggered NPC bubble at update end.
                    if (OwnsPointer) Main.instance.currentNPCShowingChatBubble = -1;
                }
                notes.Prepare(CanPresentNow && LayersReady, matrix, PlayerInput.OriginalScreenSize);
                items?.Prepare(CanPresentNow && LayersReady, matrix, PlayerInput.OriginalScreenSize);
                if(State.Page!=1)RecoveryUi?.Prepare(CanPresentNow && LayersReady,matrix,PlayerInput.OriginalScreenSize);
                BlueprintUi?.Prepare(CanPresentNow && LayersReady,matrix,PlayerInput.OriginalScreenSize);
                BlueprintPlacedUi?.Prepare(CanPresentNow && LayersReady,matrix,PlayerInput.OriginalScreenSize);
                BlueprintMaterialsUi?.Prepare(CanPresentNow && LayersReady,matrix,PlayerInput.OriginalScreenSize);
                FishingUi?.Prepare(CanPresentNow && LayersReady,matrix,PlayerInput.OriginalScreenSize);
                PrepareMisc(CanPresentNow && LayersReady,matrix,PlayerInput.OriginalScreenSize);
                CompanionUi?.Prepare(matrix,PlayerInput.OriginalScreenSize);
                Browser?.Prepare(CanPresentNow && LayersReady, matrix);
            }
            catch (Exception exception) { FailClosed("prepare",exception); }
        }

        internal bool BeginPointerLayer()
        {
            try
            {
                RestoreLeases();
                companionSlotHover = null;
                if (PresentationUnavailable) { CloseForUnavailablePresentation(); return true; }
                if (OwnsPointer || blueprint?.Toolbar.HitCurrent() == true)
                {
                    // AfterUpdate already cleared the old bubble before Emote.
                    // Keep this pointer's later NPC hover state clear as well.
                    Main.instance.currentNPCShowingChatBubble = -1;
                    // Reserve this pointer's native tooltip before lower UI
                    // can claim the no-override cache. The game's last draw
                    // still owns its font, rarity, full text and edge fitting.
                    Main.ClearHoverItem();
                    if (!companionHotkeyPopup && inputState.CanPrepareText)
                        companionSlotHover = CompanionUi?.PrepareNativeSlotHover();
                    if (companionSlotHover == null) Main.instance.MouseTextNoOverride(null);
                }
            }
            catch (Exception exception) { FailClosed("pointer-layer",exception); }
            return true;
        }

        internal bool HoverGateLayer()
        {
            // The toolbar contributes only its current visible UI rectangle;
            // capture mode must never become a shell-wide pointer owner.
            if (!OwnsPointer && blueprint?.Toolbar.HitCurrent() != true) return true;
            try
            {
                // Immediately after Mouse Item / NPC Head: its reset must have
                // already run. Preserve until Interact Item Icon has consumed it.
                LeaseMouseInterface();
                priorMouseText = Main.mouseText;
                hoverLease = true;
                Main.mouseText = true;
            }
            catch (Exception exception) { FailClosed("hover-layer",exception); }
            return true;
        }

        internal bool AllowNpcHover()
        {
            if (!OwnsPointer && blueprint?.Toolbar.HitCurrent() != true) return true;
            // DrawMouseOver already resets HoveringOverAnNPC immediately before
            // this call. The skipped body never acquires noThrow or frees the
            // elder slime; do not undo unrelated existing noThrow/interaction.
            Main.instance.currentNPCShowingChatBubble = -1;
            return false;
        }

        internal bool DrawLayer()
        {
            Onboarding?.ConfirmNativeDraw();
            ShortFeedback?.Draw();
            try
            {
                if (PresentationUnavailable) { CloseForUnavailablePresentation(); RestoreLeases(); }
                else if (!failed)
                {
                    notes.DrawPins();
                    if (State.Visible && State.Ready)
                    {
                        renderer.Draw(State, matrix, biome.FeatureEnabled, !biome.CanObserveLocalPlayer || biome.FeatureFailed || !preferences.BiomeLoaded);
                        renderer.DrawSmartFallPopup();
                        notes.DrawCards();
                        // FrameSkip.Off can draw after an outer Update with no
                        // HandleInput call. That revokes actions, not a focused
                        // hover's read-only text; focus quarantine still applies.
                        bool hintsBlocked = CompanionUi?.Visible == true || !inputState.CanPrepareText || BlueprintMaterialsUi?.Visible == true || HotkeyPopup != null && HotkeyPopup.Visible || StylePopup != null && StylePopup.Visible || DeathPopup != null && DeathPopup.Visible || MapPopup != null && MapPopup.Visible || FootprintPopup != null && FootprintPopup.Visible || ThemePicker?.Visible == true;
                        items?.Draw(drawKeyboard);
                        RecoveryUi?.Draw(drawKeyboard,!hintsBlocked && State.CanShowHint);
                        ReforgeUi?.Draw(drawKeyboard);
                        MiningUi?.Draw(drawKeyboard);
                        MiscUi?.Draw(drawKeyboard,!hintsBlocked && State.CanShowHint && !(CaptureUi?.Visible??false));
                        BlueprintUi?.Draw();
                        BlueprintPlacedUi?.Draw();
                        FishingUi?.Draw(drawKeyboard);
                        Browser?.Draw();
                        RecoveryUi?.PotionPopup.Draw();
                        BlueprintReplacementPopup?.Draw();
                        CaptureUi?.Draw();
                        FishingUi?.DrawPopup(drawKeyboard);
                        renderer.DrawHints(State, matrix, items, hintsBlocked,
                            !biome.CanObserveLocalPlayer || biome.FeatureFailed || !preferences.BiomeLoaded);
                        if (HotkeyPopup != null && !companionHotkeyPopup) renderer.DrawPopup(HotkeyPopup);
                        if (StylePopup != null) renderer.DrawStylePopup(StylePopup);
                        if (DeathPopup != null) renderer.DrawDeathPopup(DeathPopup);
                        if (MapPopup != null) renderer.DrawMapPopup(MapPopup);
                        if (FootprintPopup != null) renderer.DrawFootprintPopup(FootprintPopup);
                        if (ThemePicker != null) renderer.DrawThemePicker(ThemePicker, State);
                    }
                    BlueprintMaterialsUi?.Draw();
                    CompanionUi?.Draw();
                    ValidateCompanionHotkeyAnchor();
                    if (companionHotkeyPopup) renderer.DrawPopup(HotkeyPopup);
                }
            }
            catch (Exception exception) { FailClosed("draw",exception); }
            return true;
        }

        internal bool EndPointerLayer()
        {
            RestoreLeases();
            // Vanilla Inventory can replace HoverItem even though the text
            // cache is claimed. DrawPendingMouseText reads the clone *after*
            // all interface layers, so restore this frame's actual hovered item.
            if (companionSlotHover != null) { Main.HoverItem = companionSlotHover; companionSlotHover = null; }
            if (information != null && information.Adjustment.Active) information.Pointer.End();
            return true;
        }

        private void LeaseMouseInterface()
        {
            Player player = Main.LocalPlayer;
            if (player == null) return;
            if (leasedPlayer == null) { leasedPlayer = player; priorMouseInterface = player.mouseInterface; }
            player.mouseInterface = true;
        }

        private void RestoreLeases()
        {
            // Restore the captured player, not a possibly different current LocalPlayer.
            if (leasedPlayer != null)
            {
                if (leasedPlayer.mouseInterface) leasedPlayer.mouseInterface = priorMouseInterface;
                leasedPlayer = null;
            }
            if (nativeControlPlayer != null)
            {
                if (nativeControlPlayer.mouseInterface) nativeControlPlayer.mouseInterface = nativeControlPriorInterface;
                nativeControlPlayer = null;
            }
            if (hoverLease)
            {
                if (Main.mouseText) Main.mouseText = priorMouseText;
                hoverLease = false;
            }
        }

        private void RestorePositionWhenLoaded()
        {
            if (positionRestored || !preferences.UiLoaded) return;
            State.RestorePosition(preferences.Position);
            positionRestored = true;
        }

        private void SubmitPosition()
        {
            WindowPosition position = State.TakePositionToSave();
            if (position != null) preferences.SetPosition(position);
        }

        private long secondaryNavigation;
        // A reliable save may finish in an outer Update without native mapping.
        // Continue only the accepted UI intent; no fresh input edge is required.
        private bool CanResumeSecondaryNavigation {get{return CanPresentNow && inputState.CanPrepareText && !inputState.ExternalModalBusy;}}

        private void LeaveMapForSecondary(Action action)
        {
            long intent=++secondaryNavigation, session=maps?.Session??0, focus=inputState.FocusGeneration; int page=State.Page; int generation=State.Layout.Generation;
            Action complete=()=>{if(intent==secondaryNavigation && !failed && State.Visible && State.Page==page && State.Layout.Generation==generation && (maps?.Session??0)==session && focus==inputState.FocusGeneration && CanResumeSecondaryNavigation)action();};
            if(MapPopup==null || MapPopup.TryLeave(complete))complete();
        }
        private void NavigateSecondary(F5Element entry)
        {
            // ClickedControl proves a completed click in this layout. Consume
            // that sample here, before a map save can defer the transition.
            // Open/Close and delayed receipts must not claim later held keys.
            F5Command command=entry.Command;
            if(command==F5Command.MarkerManage || command==F5Command.ExplorationDetails)
            {
                bool close=MapPopup?.Visible==true && mapPopupAnchor==command;
                if(!close && renderer.MapControls?.Available(command)!=true)return;
                inputState.ConsumeHotkeyActions();
                LeaveMapForSecondary(()=>{HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();FootprintPopup?.Close();if(!close){mapPopupAnchor=command;MapPopup.Open(command==F5Command.ExplorationDetails);}});
            }
            else if(command==F5Command.DeathDetails || command==F5Command.DeathConfigure)
            {
                bool close=DeathPopup?.Visible==true && deathPopupAnchor==command;
                if(!close && renderer.DeathControls?.Available(command)!=true)return;
                inputState.ConsumeHotkeyActions();
                LeaveMapForSecondary(()=>{HotkeyPopup?.Close();StylePopup?.Close();FootprintPopup?.Close();if(close)DeathPopup.Close();else{deathPopupAnchor=command;DeathPopup.Open(command==F5Command.DeathConfigure,State.Page);}});
            }
            else if(command==F5Command.FootprintConfigure)
            {
                bool close=FootprintPopup?.Visible==true;
                if(!close && renderer.FootprintControls?.Available(command)!=true)return;
                inputState.ConsumeHotkeyActions();
                LeaveMapForSecondary(()=>{HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();if(close)FootprintPopup.Close();else FootprintPopup.Open(State.Page);});
            }
        }
        private bool SecondaryModalVisible {get{return CompanionUi?.Visible==true || HotkeyPopup?.Visible==true || StylePopup?.Visible==true || DeathPopup?.Visible==true || MapPopup?.Visible==true || FootprintPopup?.Visible==true || CaptureUi?.Visible==true || RecoveryUi?.PotionPopup.Visible==true || BlueprintMaterialsUi?.Visible==true || BlueprintReplacementPopup?.Visible==true || FishingUi?.Visible==true;}}
        private bool SecondaryDynamicAt(Vector2 point,Vector2 screen)
        {
            if(!SecondaryModalVisible || !State.Visible || !inputState.SampleFocused || !State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page))return false;
            if(CompanionUi?.Contains(point.X,point.Y)==true || CompanionUi?.Captured==true || DeathPopup?.Pressed>=0 || MapPopup?.Pressed>=0 || FootprintPopup?.Pressed>=0 || HotkeyPopup?.ContainsPointer(point.X,point.Y)==true || StylePopup?.ContainsPointer(point.X,point.Y)==true || StylePopup?.HasCapture==true || DeathPopup?.ContainsPointer(point.X,point.Y)==true || MapPopup?.ContainsPointer(point.X,point.Y)==true || FootprintPopup?.ContainsPointer(point.X,point.Y)==true || CaptureUi?.Contains(point.X,point.Y)==true || CaptureUi?.Captured==true || RecoveryUi?.PotionPopup.Contains(point.X,point.Y)==true || RecoveryUi?.PotionPopup.Captured==true || BlueprintMaterialsUi?.Contains(point.X,point.Y)==true || BlueprintMaterialsUi?.Captured==true || BlueprintReplacementPopup?.Contains(point.X,point.Y)==true || FishingUi?.Contains(point.X,point.Y)==true)return false;
            return items?.SecondaryEntryAt(point)==true || RecoveryUi?.SecondaryEntryAt(point)==true || ReforgeUi?.SecondaryEntryAt(point)==true || MiningUi?.SecondaryEntryAt(point)==true || MiscUi?.SecondaryEntryAt(point)==true || FishingUi?.SecondaryEntryAt(point)==true;
        }
        private F5Element SecondaryEntryAt(Vector2 pointer,Vector2 screen)
        {
            if(!SecondaryModalVisible || !State.Visible || !inputState.SampleFocused || !State.Layout.Matches(screen.X,screen.Y,matrix.M11,State.Page))return null;
            if(HotkeyPopup?.ContainsPointer(pointer.X,pointer.Y)==true || StylePopup?.ContainsPointer(pointer.X,pointer.Y)==true || DeathPopup?.ContainsPointer(pointer.X,pointer.Y)==true || MapPopup?.ContainsPointer(pointer.X,pointer.Y)==true || FootprintPopup?.ContainsPointer(pointer.X,pointer.Y)==true || BlueprintMaterialsUi?.Contains(pointer.X,pointer.Y)==true)return null;
            if(CompanionUi?.Contains(pointer.X,pointer.Y)==true || CompanionUi?.Captured==true || CaptureUi?.Contains(pointer.X,pointer.Y)==true || RecoveryUi?.PotionPopup.Contains(pointer.X,pointer.Y)==true || BlueprintReplacementPopup?.Contains(pointer.X,pointer.Y)==true || FishingUi?.Contains(pointer.X,pointer.Y)==true)return null;
            if(StylePopup?.HasCapture==true || DeathPopup?.Pressed>=0 || MapPopup?.Pressed>=0 || FootprintPopup?.Pressed>=0 || CaptureUi?.Captured==true || RecoveryUi?.PotionPopup.Captured==true || CombatInterval?.Captured==true || CombatRadius?.Captured==true || ViewZoom?.Captured==true || HoikOpacity?.Captured==true || BlueprintMaterialsUi?.Captured==true)return null;
            var entry=State.HitButton(pointer.X-State.X,pointer.Y-State.Y); if(entry==null)return null;
            var command=entry.Command;
            bool legal=entry.HotkeyTarget!=null || command==F5Command.MarkerManage || command==F5Command.ExplorationDetails || command==F5Command.DeathDetails || command==F5Command.DeathConfigure || command==F5Command.FootprintConfigure || command==F5Command.BlueprintMaterials || command==F5Command.BlueprintSubstitutionConfigure || EntityLabelControls.IsStyle(command) || WorldTargetControls.IsStyle(command) || WorldObjectControls.IsStyle(command) || Information.InformationControls.IsStyle(command) || GuidanceControls.IsStyle(command);
            return legal?entry:null;
        }
        private F5Rect ControlRect(F5Element element)
        { return element.Rect.Offset(State.X + State.Layout.Viewport.X, State.Y + State.Layout.Viewport.Y - State.Scroll); }
        private void RefreshPopupAnchors()
        {
            // Resolve current elements after reflow; never retain a stale row
            // rectangle across viewport/scale changes or a modal mode switch.
            if(DeathPopup?.Visible==true)DeathPopup.Anchor=PopupAnchor(deathPopupAnchor);
            if(MapPopup?.Visible==true)MapPopup.Anchor=PopupAnchor(mapPopupAnchor);
            if(FootprintPopup?.Visible==true)FootprintPopup.Anchor=PopupAnchor(F5Command.FootprintConfigure);
            if (BlueprintMaterialsUi?.Visible == true && BlueprintMaterialsUi.Source == BlueprintMaterialsSource.F5)
                BlueprintMaterialsUi.MoveAnchor(PopupAnchor(F5Command.BlueprintMaterials));
            if (BlueprintMaterialsUi?.Visible == true && BlueprintMaterialsUi.Source == BlueprintMaterialsSource.Library)
                BlueprintMaterialsUi.MoveAnchor(BlueprintUi.MaterialsAnchor(BlueprintMaterialsUi.AssetId));
        }
        private F5Rect PopupAnchor(F5Command command)
        {
            foreach(var element in State.Layout.Elements)if(element.Command==command)return ControlRect(element);
            return State.Layout.Viewport.Offset(State.X,State.Y);
        }
        private F5Rect StyleAnchor()
        {
            if (StylePopup != null && StylePopup.Visible)
                foreach (var element in State.Layout.Elements)
                    if (EntityLabelControls.IsStyle(element.Command) && EntityLabelControls.Target(element.Command) == StylePopup.Target ||
                        WorldTargetControls.IsStyle(element.Command) && WorldTargetControls.Target(element.Command) == StylePopup.WorldTarget ||
                        WorldObjectControls.IsStyle(element.Command) && WorldObjectControls.Target(element.Command) == StylePopup.WorldObject ||
                        Information.InformationControls.IsStyle(element.Command) && Information.InformationControls.Target(element.Command) == StylePopup.InformationTarget ||
                        GuidanceControls.IsStyle(element.Command) && GuidanceControls.Target(element.Command) == StylePopup.GuidanceTarget) return ControlRect(element);
            return new F5Rect(State.X, State.Y, 0, 0);
        }
        private void CheckLabelSession()
        {
            long generation = labels?.SessionGeneration ?? worldTargets?.SessionGeneration ?? worldObjects?.SessionGeneration ?? -1;
            if (labelSession == generation) return;
            labelSession = generation; StylePopup?.Close();
        }

        internal void PrepareMisc(bool active,Matrix matrix,Vector2 screen,bool resources=true)
        {
            if(resources)ReforgeUi?.Prepare(active,matrix,0);else ReforgeUi?.PrepareLayout(matrix,0);
            float miningStart=ReforgeUi==null?0:ReforgeUi.Height;
            if(resources)MiningUi?.Prepare(active,matrix,miningStart);else MiningUi?.PrepareLayout(matrix,miningStart);
            float miscStart=MiningUi==null?miningStart:MiningUi.Height;
            if(resources)MiscUi?.Prepare(active,matrix,miscStart);else MiscUi?.PrepareLayout(matrix,miscStart);
            if(!active || !State.Visible || State.Page!=1)return;
            if(RecoveryUi!=null){RecoveryUi.MiscStart=MiscUi==null?miscStart:MiscUi.Height;if(resources)RecoveryUi.Prepare(active,matrix,screen);else RecoveryUi.PrepareLayout(matrix);}
            float footer=RecoveryUi!=null?RecoveryUi.ContentBottom:MiscUi!=null?MiscUi.Height:miscStart;
            State.Layout.SetMiscFooterStart(footer);
            // Only the final page height may clamp the scroll. Reproject all
            // blocks after that single clamp so paint and input use one offset.
            State.ClampScroll();
            ReforgeUi?.PrepareLayout(matrix,0);MiningUi?.PrepareLayout(matrix,miningStart);
            MiscUi?.PrepareLayout(matrix,miscStart);RecoveryUi?.PrepareLayout(matrix);
            if(CaptureUi!=null && MiscUi!=null){CaptureUi.MoveAnchor(MiscUi.ConfigurationAnchor,State.Layout.Generation);CaptureUi.Prepare(matrix,screen,resources);}
        }
        // Only the sampled focus/modal boundary is temporary. Menu/map/text
        // owners, native transitions and failures retain explicit retirement;
        // ExchangeBusy alone grants no exception. The consumed neutral sample
        // may have retired the modal already, while input is still quarantined.
        private bool TemporaryPresentationUnavailable { get { return !failed && CanPresent(false, false) &&
            !inputState.NativeUiTransitionRequest && !PlayerInput.Triggers.Current.MapFull && !PlayerInput.Triggers.Current.ToggleCameraMode &&
            (!inputState.IsFocused || inputState.ExternalModalBusy || BlueprintUi?.TemporarilySuspended == true && !inputState.CanUseInput); } }
        private bool PresentationUnavailable { get { return !CanPresentNow || inputState.ExternalModalBusy ||
            BlueprintUi?.TemporarilySuspended == true && !inputState.CanUseInput; } }
        private void CloseForUnavailablePresentation()
        { if (TemporaryPresentationUnavailable) SuspendForTemporaryUnavailability(!inputState.IsFocused); else CloseAndSubmitPosition(); }

        internal void CloseAndSubmitPosition() => CloseShellAndSubmitPosition(keepCompanion:false);

        private void CloseShellAndSubmitPosition(bool keepCompanion)
        { secondaryNavigation++; CloseBlueprintReplacementConfiguration(); smartFallPopup?.Close(); CombatInterval?.Cancel(); CombatRadius?.Cancel(); ViewZoom?.Cancel(); HoikOpacity?.Cancel(); ThemePicker?.Close(); BlueprintMaterialsUi?.Close(); BlueprintPlacedUi?.Close(); BlueprintUi?.Suspend(); MiscUi?.Suspend(); FishingUi?.Suspend(); CaptureUi?.Close(); if(!keepCompanion)CompanionUi?.Close(); MiningUi?.Suspend(); CancelInformationAdjustment(false); HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close(); State.Close(); notes.Suspend(); items?.Suspend(); RecoveryUi?.Suspend(); ReforgeUi?.Suspend(); Browser?.Suspend(); SubmitPosition(); }

        internal void CancelForFocusLoss()
        {
            secondaryNavigation++; SuspendForTemporaryUnavailability(true); }
        private void SuspendForTemporaryUnavailability(bool focusLost)
        {
            if(focusLost)CompanionUi?.CancelForFocusLoss();
            smartFallPopup?.Close();
            CloseBlueprintReplacementConfiguration(); CombatInterval?.Cancel(); CombatRadius?.Cancel(); ViewZoom?.Cancel(); HoikOpacity?.Cancel(); ThemePicker?.Close(); BlueprintMaterialsUi?.Close(); BlueprintPlacedUi?.Close(); BlueprintUi?.LoseFocus(); MiscUi?.Suspend(); FishingUi?.Suspend(); CaptureUi?.Close(); CompanionUi?.Close(); MiningUi?.Suspend(); CancelInformationAdjustment(false); HotkeyPopup?.Close(); StylePopup?.Close(); DeathPopup?.Close(); MapPopup?.Suspend(); FootprintPopup?.Close();
            // Later update/draw gates may clean a focused modal's consumed
            // neutral frame after State.Update received a non-action sample.
            // Physical F5 history remains with HostInputState.Hotkeys.
            // Only actual focus loss may replace those edges with quarantine;
            // focused presentation cleanup closes controls without resampling.
            if (focusLost) State.CancelForFocusLoss(); else State.Close();
            notes.Suspend(true); items?.Suspend(); RecoveryUi?.Suspend(); ReforgeUi?.Suspend(); Browser?.Suspend(); RestoreLeases();
        }

        internal void ReportCreationFailure(string phase,Exception primary,Exception cleanup,string state)
        { FailureReport?.Record(true,phase,primary,cleanup,$"shellFailed={failed};managerVisible={CompanionUi?.Visible==true};{state}"); }

        internal void FailClosed(string phase=null,Exception primary=null)
        {
            string snapshot=primary==null?null:$"shellFailed={failed};managerVisible={CompanionUi?.Visible==true};"+CompanionCreationSession.DescribeFor(this);
            failed = true; State.Ready = false;
            if (failureCleanupAttempted) return;
            failureCleanupAttempted = true;
            // Each UI owner may still hold text, pointer or an accepted submit.
            // Close them independently; one renderer/editor exception cannot
            // leave later owners admitted or suppress the original lease return.
            AttemptFailureCleanup(CloseBlueprintReplacementConfiguration);
            AttemptFailureCleanup(() => smartFallPopup?.Close());
            AttemptFailureCleanup(() => CombatInterval?.Cancel());
            AttemptFailureCleanup(() => CombatRadius?.Cancel());
            AttemptFailureCleanup(() => ViewZoom?.Cancel());
            AttemptFailureCleanup(() => HoikOpacity?.Cancel());
            AttemptFailureCleanup(() => ThemePicker?.Close());
            AttemptFailureCleanup(() => BlueprintMaterialsUi?.Close());
            AttemptFailureCleanup(() => BlueprintPlacedUi?.Close());
            AttemptFailureCleanup(() => BlueprintUi?.Suspend());
            AttemptFailureCleanup(() => MiscUi?.Suspend());
            AttemptFailureCleanup(() => FishingUi?.Suspend());
            AttemptFailureCleanup(() =>
            {
                Exception creationCleanup=CompanionCreationSession.DisposeFor(this);
                if(CleanupFailure==null)CleanupFailure=creationCleanup;
            });
            AttemptFailureCleanup(() => CompanionUi?.Close());
            AttemptFailureCleanup(() => CaptureUi?.Close());
            AttemptFailureCleanup(() => MiningUi?.Suspend());
            AttemptFailureCleanup(() => CancelInformationAdjustment(false));
            AttemptFailureCleanup(() => HotkeyPopup?.Close());
            AttemptFailureCleanup(() => StylePopup?.Close());
            AttemptFailureCleanup(() => DeathPopup?.Close());
            AttemptFailureCleanup(() => MapPopup?.Suspend());
            AttemptFailureCleanup(() => FootprintPopup?.Close());
            AttemptFailureCleanup(State.Close);
            AttemptFailureCleanup(() => notes.Suspend());
            AttemptFailureCleanup(() => items?.Suspend());
            AttemptFailureCleanup(() => RecoveryUi?.Suspend());
            AttemptFailureCleanup(() => ReforgeUi?.Suspend());
            AttemptFailureCleanup(() => Browser?.Suspend());
            AttemptFailureCleanup(SubmitPosition);
            AttemptFailureCleanup(RestoreLeases);
            AttemptFailureCleanup(notes.FailClosed);
            AttemptFailureCleanup(renderer.Dispose);
            FailureReport?.Record(false,phase,primary,CleanupFailure,snapshot);
        }
        private void AttemptFailureCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception exception) { if (CleanupFailure == null) CleanupFailure = exception; }
        }
    }
}
