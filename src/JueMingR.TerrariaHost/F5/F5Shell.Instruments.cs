using System;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.Instruments;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class F5Shell
    {
        private HostInstrumentLibrary instrumentLibrary;
        private long librarySession;
        private bool librarySuspended;
        internal InstrumentLibraryPanel InstrumentUi { get; private set; }

        internal void AttachInstrumentLibrary(HostInstrumentLibrary owner)
        {
            instrumentLibrary = owner;
            InstrumentUi = new InstrumentLibraryPanel(owner, State, CloseAndSubmitPosition);
            EnsureMiscUi().AttachInstrumentLibrary(owner, OpenInstrumentLibrary);
            var prior = State.BeforeLeave;
            State.BeforeLeave = page =>
            {
                if (prior != null && !prior(page)) return false;
                CloseInstrumentLibrary();
                return true;
            };
        }

        internal bool CanOpenInstrumentLibrary() =>
            instrumentLibrary?.Available == true && !failed && Available(Part.Misc) && LayersReady && State.Ready &&
            CanPresentNow && inputState.CanUseInput && !inputState.NativeUiTransitionRequest &&
            !inputState.HotkeyCapture && !NativeJourneyInputBusy && !EditingZones && InstrumentUi?.Visible != true &&
            !SecondaryModalVisible && configuration?.Visible != true && !InstrumentBarCaptured && !adjustmentPending &&
            information?.Adjustment.Active != true && TargetGestureBusy?.Invoke() != true &&
            Browser?.Choosing != true && RecoveryUi?.Selecting != true && items?.Selecting != true &&
            !Main.blockInput && Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText && !notes.OtherTextOwner;

        internal void OpenInstrumentLibraryFromHotkey(HotkeyChord chord)
        {
            if (!CanOpenInstrumentLibrary() || !CompanionHotkeyPointerFree(chord)) return;
            if (chord != null) inputState.ConsumeUiCommand(chord.MainKey);
            try { OpenInstrumentLibrary(); }
            catch (Exception error) { InstrumentPanelFailed("input", error); }
        }

        private bool OpenInstrumentLibrary()
        {
            if (!CanOpenInstrumentLibrary()) return false;
            if (State.Visible && State.Page != 1 && State.BeforeLeave != null && !State.BeforeLeave(1)) return false;
            CancelInstrumentBar();
            if (State.Page != 1) State.Navigate(1);
            State.RestoreVisible();
            State.CancelControlCapture();
            MiscUi?.Suspend();
            MiningUi?.Suspend();
            ReforgeUi?.Suspend();
            RecoveryUi?.Suspend();
            instrumentLibrary.Open();
            librarySession = biome.SharedRuntime.Generation;
            librarySuspended = false;
            InstrumentUi.Open();
            return InstrumentUi.Visible;
        }

        private void CloseInstrumentLibrary()
        {
            librarySuspended = false;
            if (InstrumentUi?.Visible == true) InstrumentUi.Close();
        }

        private void SuspendInstrumentLibrary()
        {
            if (InstrumentUi?.Visible != true || librarySuspended) return;
            librarySuspended = true;
            InstrumentUi.LoseFocus();
        }

        private void InstrumentPanelFailed(string phase, Exception error)
        {
            try { CloseInstrumentLibrary(); }
            finally { ClosePart(Part.Misc, phase, error); }
        }

        // The library owns the content and scroll track. Expose only the
        // existing header and navigation while no child dialog owns focus.
        private void ProcessInstrumentLibrary(bool active, bool f5, KeyboardState keys, Vector2 pointer, Vector2 screen)
        {
            if (!instrumentLibrary.Available || librarySession != biome.SharedRuntime.Generation || State.Page != 1)
            { CloseAndSubmitPosition(); return; }
            if (!active)
            { CloseForUnavailablePresentation(); return; }
            if (librarySuspended && State.Ready) { State.RestoreVisible(); librarySuspended = false; }
            if (!State.Visible || !State.Ready) { CloseInstrumentLibrary(); return; }
            State.Update(new F5Input
            {
                Width = screen.X, Height = screen.Y, Scale = matrix.M11, X = pointer.X, Y = pointer.Y,
                Active = true, Focused = true,
                BlockPointer = InstrumentUi.BlocksNavigation || InstrumentUi.Contains(pointer),
                PageWheelHandled = true,
                Left = PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed,
                Right = PlayerInput.MouseInfo.RightButton == ButtonState.Pressed
            });
            if (!InstrumentUi.Visible || State.Page != 1)
            {
                // State.BeforeLeave has retired the overlay. No control on
                // the newly opened page may inherit the navigation press.
                if (OwnsPointer) LeaseMouseInterface();
                ConsumePointerActions(State.ConsumeLeft, State.ConsumeRight, State.ConsumeWheel);
                return;
            }
            bool escape = inputState.Hotkeys.IsNew((int)Keys.Escape);
            bool closeFromInventory = !escape && !InstrumentUi.BlocksNavigation && !Main.blockInput &&
                !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && Main.CurrentInputTextTakerOverride == null &&
                !PlayerInput.WritingText && !notes.OtherTextOwner && ConsumeInventoryClose(pointer, false);
            if (f5 || closeFromInventory) CloseAndSubmitPosition();
            else if (escape && !InstrumentUi.Editing)
            {
                inputState.ConsumeCancellation((int)Keys.Escape);
                if (!InstrumentUi.Back()) CloseInstrumentLibrary();
            }
            else
            {
                InstrumentUi.Prepare(matrix, screen);
                InstrumentUi.ProcessInput(keys, pointer, inputState.SampleFocused, PlayerInput.ScrollWheelDeltaForUI);
            }
            if (OwnsPointer) LeaseMouseInterface();
            // Consume only owners updated this sample. The suspended Misc
            // row may still carry the release that originally opened us.
            ConsumePointerActions(InstrumentUi.ConsumeLeft || State.ConsumeLeft,
                InstrumentUi.ConsumeRight || State.ConsumeRight, InstrumentUi.ConsumeWheel || State.ConsumeWheel);
        }
    }
}
