using System;
using Terraria;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class F5Shell
    {
        private bool dispatchBrowser;

        // Also queried by the pre-mapping mouse owner. The final hotkey
        // dispatch checks this sample's action permission and pointer claim.
        // Passive inventory/chest hover does not own a keyboard shortcut.
        internal bool CanBrowseInput => !failed && Browser != null && State.Ready && CanTargetInput && CanHoverUse &&
            !SecondaryModalVisible && !inputState.NativeUiTransitionRequest && !State.DraggingScroll &&
            !notes.CapturesPointer && !notes.ConsumeLeft && !notes.ConsumeRight &&
            !Browser.ConsumeLeft && !Browser.ConsumeRight && !Browser.OwnsTextToken &&
            !blueprintLeavePending && !blueprintPlacedLeavePending && !journeyLeavePending;

        internal void OpenBrowserQuery() => NavigateBrowser(null);
        internal void CloseForBrowserPick(Action start) => NavigateBrowser(start);

        private void NavigateBrowser(Action startPick)
        {
            if (State.Visible && State.Page == 4)
            {
                // Notes owns its asynchronous save and may refuse navigation.
                // A completion from another focus/session cannot start a pick
                // or take the text lease from a subsequently opened window.
                long session = biome.SharedRuntime.Generation, focus = inputState.FocusGeneration;
                notes.RequestSafeLeave(success =>
                {
                    if (success && !State.Visible && session == biome.SharedRuntime.Generation &&
                        focus == inputState.FocusGeneration && CanBrowseInput) EnterBrowser(startPick);
                });
                return;
            }
            if (State.Visible && (State.Page != 3 || startPick != null) &&
                State.BeforeLeave != null && !State.BeforeLeave(startPick == null ? 3 : -1)) return;
            EnterBrowser(startPick);
        }

        private void EnterBrowser(Action startPick)
        {
            if (failed || !State.Ready || !CanPresentNow || !inputState.CanStartActions || Main.blockInput) return;
            if (startPick != null)
            {
                if (State.Visible) CloseAndSubmitPosition();
                startPick();
                return;
            }
            State.Navigate(3);
            State.RestoreVisible();
            State.CancelControlCapture();
            if (State.Visible && State.Page == 3 && Available(Part.Browser)) Browser.FocusQuery();
        }
    }
}
