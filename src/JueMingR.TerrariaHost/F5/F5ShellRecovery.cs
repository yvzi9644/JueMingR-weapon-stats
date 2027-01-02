using System;
using JueMingR.TerrariaHost.Companions;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using JueMingR.Platform.Hotkeys;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class F5Shell
    {
        private readonly Action<Exception,bool,int> hotkeyFailure;
        private bool terminalFailure, consumeFailedSample, blockedDispatch;
        private bool npcHoverDisabled, slotHoverDisabled, pointerDisabled, hoverDisabled, pointerEndDisabled, hintsDisabled;
        private bool onboardingDisabled, shortFeedbackDisabled, companionDisabled;
        private long leaveGeneration;
        private string localNotice;

        // A cleanly retired view owns no input. Actual native UI, world identity
        // and operation receipts remain authoritative in the original callers.
        private bool CanUseGameplay => !biome.SharedRuntime.HasFailed && biome.SharedRuntime.IsSessionActive &&
            (failed ? !terminalFailure && CleanupFailure==null && !consumeFailedSample : LayersReady);

        internal void NotifyLocalFailure(string text)
        {
            if(localNotice==null)localNotice=text;
        }

        private void ShowFailureNotice()
        {
            if(Main.gameMenu || Main.hideUI)return;
            string notice=localNotice;
            localNotice=null;
            if(failed && !failureNotified)
            {
                failureNotified=true;
                notice=terminalFailure || CleanupFailure!=null ? "F5 界面已停用。" :
                    LayersReady ? "界面已关闭。可重新按 F5 打开。" : "F5 界面暂时无法显示。";
            }
            if(notice==null)return;
            try { Main.NewText(notice,255,180,90); }
            catch(Exception error) { FailureReport?.Report("f5","notice",error,"notice-skipped"); }
        }

        private void ResetLocalFailures()
        {
            npcHoverDisabled=slotHoverDisabled=pointerDisabled=hoverDisabled=pointerEndDisabled=hintsDisabled=false;
            onboardingDisabled=shortFeedbackDisabled=companionDisabled=blockedDispatch=false;
            bindingPollDisabled=false;feedbackDisabled=0; unavailableParts=0;
        }

        internal void DisableNpcHover(Exception error)
        {
            npcHoverDisabled=true;
            ReportHover("npc-hover",error);
        }

        private void ReportHover(string phase,Exception error)
        {
            FailureReport?.Report("f5",phase,error,"hover-suspended");
            NotifyLocalFailure("部分悬停提示暂时不可用。");
        }

        private void CloseFailedCompanion(string phase,Exception error)
        {
            if(error is PreviewRestoreFailure) { FailClosed(phase,error);return; }
            companionDisabled=true;
            companionSlotHover=null;
            try
            {
                if(phase=="before-input")consumeFailedSample=true;
                else if(phase=="input")inputState.RetainNativeUiTail();
                State.CancelControlCapture();
                if(companionHotkeyPopup) { HotkeyPopup?.Close(); HotkeyPopup?.RetireFailedPointer(); companionHotkeyPopup=false; }
                CompanionUi?.RetireFailedInput();
            }
            catch(Exception cleanup)
            {
                CleanupFailure=cleanup;
                FailClosed(phase,error);
                return;
            }
            FailureReport?.Report("companion-window",phase,error,"closed");
            NotifyLocalFailure("队友管理窗口已关闭，可重新打开。");
        }

        // Child pages poll even when hidden. A closed owner can be skipped
        // until explicitly selected, without circling through the same fault.
        private enum Part
        {
            Items, Misc, Browser, Notes, Blueprints, Materials, Fishing, Recovery,
            Style, Map, Death, Footprint, Hotkey, Goblin
        }
        private int unavailableParts;
        private bool PartVisible(Part part)
        {
            switch(part)
            {
                case Part.Materials:return BlueprintMaterialsUi?.Visible==true;
                case Part.Style:return StylePopup?.Visible==true;
                case Part.Map:return MapPopup?.Visible==true;
                case Part.Death:return DeathPopup?.Visible==true;
                case Part.Footprint:return FootprintPopup?.Visible==true;
                case Part.Hotkey:return HotkeyPopup?.Visible==true;
                case Part.Goblin:return false;
            }
            if(!State.Visible)return false;
            switch(part)
            {
                case Part.Items:return State.Page==0;
                case Part.Misc:return State.Page==1;
                case Part.Browser:return State.Page==3;
                case Part.Notes:return State.Page==4;
                case Part.Blueprints:return State.Page==6;
                case Part.Fishing:return State.Page==7;
                case Part.Recovery:return State.Page==1 || State.Page==10;
                default:return false;
            }
        }
        private bool Available(Part part)
        {
            int mask=1<<(int)part;
            if((unavailableParts&mask)==0)return true;
            if(!PartVisible(part))return false;
            unavailableParts&=~mask;
            return true;
        }
        // Normal close keeps logical tails until the page sees a trusted
        // release. A retired page no longer runs ProcessInput, yet pointer
        // consumers still inspect its flags. Only after the host has taken
        // the physical tail may we drop the page's local sample and capture.
        private void RetireFailedPointer(Part part)
        {
            switch(part)
            {
                case Part.Items:if(CategoryPart==Part.Items)CaptureUi?.RetireFailedPointer();items?.RetireFailedPointer();break;
                case Part.Misc:
                    if(CategoryPart==Part.Misc)CaptureUi?.RetireFailedPointer(); MiscUi?.RetireFailedPointer();
                    MiningUi?.RetireFailedPointer(); ReforgeUi?.RetireFailedPointer();break;
                case Part.Browser:Browser?.RetireFailedPointer();break;
                case Part.Notes:notes.RetireFailedPointer();break;
                case Part.Blueprints:
                    BlueprintMaterialsUi?.RetireFailedPointer(); BlueprintReplacementPopup?.RetireFailedPointer();
                    BlueprintPlacedUi?.RetireFailedPointer(); BlueprintUi?.RetireFailedPointer();break;
                case Part.Materials:BlueprintMaterialsUi?.RetireFailedPointer();break;
                case Part.Fishing:FishingUi?.RetireFailedPointer();break;
                case Part.Recovery:RecoveryUi?.RetireFailedPointer();break;
                case Part.Style:StylePopup?.RetireFailedPointer();break;
                case Part.Map:MapPopup?.RetireFailedPointer();break;
                case Part.Death:DeathPopup?.RetireFailedPointer();break;
                case Part.Hotkey:HotkeyPopup?.RetireFailedPointer();break;
                case Part.Goblin:goblin?.RetireFailedPointer();break;
                // Footprint.Close itself releases its only pointer flag.
            }
        }
        private void RetireAllFailedPointers()
        {
            for(Part part=Part.Items;part<=Part.Goblin;part++)RetireFailedPointer(part);
        }

        private void ClosePart(Part part,string phase,Exception error)
        {
            if(error is PreviewRestoreFailure) { FailClosed(phase,error);return; }
            unavailableParts|=1<<(int)part;
            int page=State.Page;
            bool leave=(int)part<(int)Part.Style && part!=Part.Materials && PartVisible(part);
            try
            {
                if(phase=="before-input")consumeFailedSample=true;
                else if(phase=="input")inputState.RetainNativeUiTail();
                secondaryNavigation++;
                State.CancelControlCapture();
                switch(part)
                {
                    case Part.Items:if(CategoryPart==Part.Items)CaptureUi?.Close();items?.Suspend();break;
                    case Part.Misc:if(CategoryPart==Part.Misc)CaptureUi?.Close();MiscUi?.Suspend();MiningUi?.Suspend();ReforgeUi?.Suspend();break;
                    case Part.Browser:Browser?.Suspend();break;
                    case Part.Notes:notes.FailClosed();break;
                    case Part.Blueprints:
                        CloseMaterials();CloseBlueprintReplacementConfiguration();
                        BlueprintPlacedUi?.Close();BlueprintUi?.Suspend();break;
                    case Part.Materials:CloseMaterials();break;
                    case Part.Fishing:FishingUi?.Suspend();break;
                    case Part.Recovery:RecoveryUi?.Suspend();break;
                    case Part.Style:StylePopup?.Close();break;
                    case Part.Map:MapPopup?.Suspend();break;
                    case Part.Death:DeathPopup?.Close();break;
                    case Part.Footprint:FootprintPopup?.Close();break;
                    case Part.Hotkey:HotkeyPopup?.Close();companionHotkeyPopup=false;break;
                    case Part.Goblin:goblin?.Close();break;
                }
                RetireFailedPointer(part);
                if(leave)
                {
                    // Forced hiding keeps the editor's own draft policy. Do
                    // not invoke a user navigation callback or submit again.
                    HotkeyPopup?.Close();StylePopup?.Close();DeathPopup?.Close();MapPopup?.Suspend();FootprintPopup?.Close();
                    CaptureUi?.Close();RecoveryUi?.Suspend();FishingUi?.CloseOverlay();
                    HotkeyPopup?.RetireFailedPointer(); StylePopup?.RetireFailedPointer();
                    DeathPopup?.RetireFailedPointer(); MapPopup?.RetireFailedPointer();
                    CaptureUi?.RetireFailedPointer(); RecoveryUi?.RetireFailedPointer(); FishingUi?.RetireFailedPointer();
                    State.Navigate(5);
                }
            }
            catch(Exception cleanup) { CleanupFailure=cleanup;FailClosed(phase,error);return; }
            FailureReport?.Report("f5-"+part,phase,error,leave?"page-left":"suspended","page="+page);
            NotifyLocalFailure(leave?"当前页面出现问题，已返回关于页。":"部分界面暂时不可用。");
        }

        private void OnHotkeyFailure(Exception error,bool invoking,int key)
        {
            FailureReport?.Report("hotkey",invoking?"invoke":"admit",error,"command-retired");
            NotifyLocalFailure("快捷键操作出现问题，请检查当前状态。");
            // A failed invocation may already own a native mouse mapping.
            // Suppress its physical primary; never resubmit a failed command.
            if(key>=256)inputState.RetainFailedMousePress(key);
            else inputState.Hotkeys.SuppressKey(key);
            inputState.FilterOwnedKeyboard();
        }

        private bool TrustedAction => inputState.CanStartActions && !inputState.NativeUiTransitionRequest &&
            !inputState.HotkeyPointerOwned && !PlayerInput.Triggers.Current.MapFull &&
            !PlayerInput.Triggers.Current.ToggleCameraMode && !Main.blockInput && !Main.drawingPlayerChat &&
            !Main.editSign && !Main.editChest && Main.CurrentInputTextTakerOverride==null && !PlayerInput.WritingText;

        // One attempt per newly sampled press. Recreate the renderer-owned
        // resources first, then route the very same pulse through State.Update.
        // Never clear a terminal shared failure or an uncertain cleanup.
        private bool TryReopen()
        {
            if(!CanUseGameplay || !LayersReady || !inputState.Hotkeys.IsNew((int)Keys.F5) ||
                !preferences.UiLoaded || !TrustedAction || !CanPresentNow || (TargetGestureBusy?.Invoke()??false))return false;
            failureCleanupAttempted=false;
            if(!renderer.RefreshResources())
            {
                inputState.Hotkeys.ConsumePress((int)Keys.F5);
                NotifyLocalFailure("界面资源尚未就绪，请稍后再试。");
                return false;
            }
            State.Navigate(0);
            State.Ready=true;
            failed=false;
            ResetLocalFailures();
            return true;
        }

        // During shell retirement, keep independent gameplay/map commands.
        // UI-only bindings stay inadmissible and cannot reacquire a closed view.
        private void DispatchWhileClosed()
        {
            if(hotkeys==null || blockedDispatch || !CanUseGameplay || !TrustedAction)return;
            try
            {
                bool ordinary=CanPresentNow && !(TargetGestureBusy?.Invoke()??false) && !OtherPointerOwner;
                dispatchGameplay=ordinary && Main.LocalPlayer!=null && !Main.LocalPlayer.mouseInterface;
                dispatchQuick=false;
                dispatchMap=maps!=null && Main.mapFullscreen && CanPresent(true);
                dispatchCompanion=dispatchBlueprint=false;
                dispatchTarget=ordinary && Browser!=null && CanTargetInput && !TargetPointerOwned;
                dispatchJourneyClose=ordinary && journey!=null && journey.IsActive && !journeyLeavePending;
                hotkeys.Bindings.Dispatch(inputState.Hotkeys,Main.netMode==0?HotkeyContext.SinglePlayer:HotkeyContext.Multiplayer,
                    dispatchGameplay,admit:admitHotkey,onFailure:hotkeyFailure);
                QuickItems?.AfterDispatch(dispatchGameplay);
            }
            catch(Exception error)
            {
                blockedDispatch=true;
                FailureReport?.Report("hotkey","closed-dispatch",error,"suspended");
            }
        }

        private void PollBindings()
        {
            if(bindingPollDisabled || hotkeys==null)return;
            try
            {
                hotkeys.Bindings.Poll();
                hotkeys.CompanionSettings?.PollDeletions(companions,hotkeys.Bindings,CompanionUi?.HotkeyProfile??Guid.Empty);
            }
            catch(Exception error)
            {
                bindingPollDisabled=true;
                FailureReport?.Report("hotkey","poll",error,"poll-suspended");
                NotifyLocalFailure("暂时无法确认快捷键设置。");
            }
        }
        private bool bindingPollDisabled;

        // Each source consumes its own pending notice. A bad source cannot
        // suppress later sources or trigger an exception every Update.
        private uint feedbackDisabled;
        private void PollFeedback()
        {
            if((feedbackDisabled & (1u<<0))==0)
                try { preferences.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(0,"preferences",error); }
            if((feedbackDisabled & (1u<<1))==0)
                try { hostItems?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(1,"hostItems",error); }
            if((feedbackDisabled & (1u<<2))==0)
                try { labels?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(2,"labels",error); }
            if((feedbackDisabled & (1u<<3))==0)
                try { worldTargets?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(3,"worldTargets",error); }
            if((feedbackDisabled & (1u<<4))==0)
                try { worldObjects?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(4,"worldObjects",error); }
            if((feedbackDisabled & (1u<<5))==0)
                try { information?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(5,"information",error); }
            if((feedbackDisabled & (1u<<6))==0)
                try { guidance?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(6,"guidance",error); }
            if((feedbackDisabled & (1u<<7))==0)
                try { view?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(7,"view",error); }
            if((feedbackDisabled & (1u<<8))==0)
                try { movement?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(8,"movement",error); }
            if((feedbackDisabled & (1u<<9))==0)
                try { deaths?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(9,"deaths",error); }
            if((feedbackDisabled & (1u<<10))==0)
                try { maps?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(10,"maps",error); }
            if((feedbackDisabled & (1u<<11))==0)
                try { footprints?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(11,"footprints",error); }
            if((feedbackDisabled & (1u<<12))==0)
                try { QuickItems?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(12,"QuickItems",error); }
            if((feedbackDisabled & (1u<<13))==0)
                try { coinDeposit?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(13,"coinDeposit",error); }
            if((feedbackDisabled & (1u<<14))==0)
                try { recovery?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(14,"recovery",error); }
            if((feedbackDisabled & (1u<<15))==0)
                try { processing?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(15,"processing",error); }
            if((feedbackDisabled & (1u<<16))==0)
                try { tools?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(16,"tools",error); }
            if((feedbackDisabled & (1u<<17))==0)
                try { blueprint?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(17,"blueprint",error); }
            if((feedbackDisabled & (1u<<18))==0)
                try { CompanionZones.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(18,"CompanionZones",error); }
            if((feedbackDisabled & (1u<<19))==0)
                try { fishing?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(19,"fishing",error); }
            if((feedbackDisabled & (1u<<20))==0)
                try { combat?.Settings.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(20,"combat",error); }
            if((feedbackDisabled & (1u<<21))==0)
                try { combatExperiments?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(21,"combatExperiments",error); }
            if((feedbackDisabled & (1u<<22))==0)
                try { combatObservation?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(22,"combatObservation",error); }
            if((feedbackDisabled & (1u<<23))==0)
                try { Onboarding?.State.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(23,"Onboarding",error); }
            if((feedbackDisabled & (1u<<24))==0)
                try { MiscUi?.Guide?.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(24,"instrument-guide",error); }
            if((feedbackDisabled & (1u<<25))==0)
                try { ChestFavorites.FavoriteSlots.TakeFeedback(displayPreferenceFeedback); }
                catch(Exception error) { SuspendFeedback(25,"chest-favorites",error); }
        }
        private void SuspendFeedback(int index,string owner,Exception error)
        {
            feedbackDisabled|=1u<<index;
            FailureReport?.Report(owner,"feedback",error,"notice-suspended");
            NotifyLocalFailure("部分设置提示暂时无法显示。");
        }
    }
}
