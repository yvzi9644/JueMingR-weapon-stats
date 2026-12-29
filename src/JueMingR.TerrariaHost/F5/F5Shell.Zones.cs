using JueMingR.TerrariaHost.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class F5Shell
    {
        private CompanionZoneEditor zoneEditor;
        private readonly CompanionZoneToolbar zoneToolbar = new CompanionZoneToolbar();
        private readonly CompanionZoneOverlay zoneOverlay = new CompanionZoneOverlay();
        private CompanionZoneMap shownMap;
        private CompanionZoneEditor shownEditor;
        private Vector2 shownCamera, shownMouseScale;
        private int shownWidth, shownHeight;
        private ZoneKind shownBrush, shownVisible;
        private CompanionZoneEditor.Tool shownTool;
        private bool shownHolding, shownUndo, toolbarShown;
        private Microsoft.Xna.Framework.Graphics.GraphicsDevice shownDevice, failedZoneDevice;
        private CompanionZoneEditor failedZoneEditor;
        private bool retryZoneDraw;
        internal bool CanResumeZones => retryZoneDraw || zoneEditor != null && !ReferenceEquals(zoneEditor, failedZoneEditor) ||
            Main.spriteBatch != null && !ReferenceEquals(Main.spriteBatch.GraphicsDevice, failedZoneDevice);
        internal void InvalidateZonePass()
        {
            shownMap = null; shownEditor = null; toolbarShown = false; shownDevice = null;
        }
        private Matrix shownZoom;
        private float shownGravity;
        internal void SuspendZoneDrawing()
        {
            // A transient atlas upload may recover on the next actual
            // draw. Repeated failures await a new editor/device/session.
            retryZoneDraw = !zoneDrawFailed;
            zoneDrawFailed = true;
            failedZoneDevice = Main.spriteBatch?.GraphicsDevice;
            failedZoneEditor = zoneEditor;
            InvalidateZonePass();
            zoneEditor?.Suspend();
        }
        private bool zoneDrawFailed;
        internal bool EditingZones => zoneEditor != null;
        internal bool ZonePointerOwned => EditingZones && ZoneInputAvailable;

        // The game-layer draw and the shared world-action gates must both
        // exist. Preserve suspended blueprint capture/projection contents.
        internal bool StartZoneEditor()
        {
            if (EditingZones || blueprint?.HasSession != true || !CanPresentNow || !inputState.CanStartActions ||
                blueprint.NativeUiBusy || Main.LocalPlayer.dead || Main.LocalPlayer.ghost) return false;
            var draft = CompanionZones.BeginEdit();
            if (draft == null) return false;
            CloseAndSubmitPosition();
            zoneEditor = new CompanionZoneEditor(draft);
            zoneEditor.Suspend();
            blueprint.Pointer.Cancel();
            blueprint.Toolbar.Cancel();
            blueprint.State.Interrupt();
            return true;
        }

        private void ExitZoneEditor()
        {
            InvalidateZonePass();
            zoneEditor = failedZoneEditor = null;
            zoneToolbar.Dispose();
        }

        internal void RetireZones()
        {
            ExitZoneEditor();
            failedZoneDevice = null;
            retryZoneDraw = zoneDrawFailed = false;
            zoneOverlay.Dispose();
        }

        private bool ZoneInputAvailable => CanPresentNow && !inputState.NativeUiTransitionRequest &&
            blueprint?.HasSession == true && !blueprint.NativeUiBusy && !Main.LocalPlayer.dead && !Main.LocalPlayer.ghost;

        private void ProcessZoneInput()
        {
            var tool = zoneEditor;
            if (!tool.Draft.Valid || blueprint?.HasSession != true) { ExitZoneEditor(); return; }
            // Native modals retain their own pointer and Escape. Dropping the
            // drag here prevents an unobserved release committing on return.
            if (!ZoneInputAvailable) { InvalidateZonePass(); tool.Suspend(); return; }
            // Consume even on the exit mapping. HostInputState owns the real
            // mouse tails before native mapping; BlueprintHooks additionally
            // covers held-item actions that bypass mapped click transitions.
            LeaseMouseInterface();
            ConsumeSample();
            if (!inputState.CanStartActions) { tool.Suspend(); return; }
            bool escape = inputState.Hotkeys.IsNew((int)Keys.Escape);
            if (escape) inputState.ConsumeCancellation((int)Keys.Escape);
            PlayerInput.Triggers.Current.Inventory = PlayerInput.Triggers.JustPressed.Inventory = false;
            if (CompanionZones.Saving) { tool.Suspend(); return; }
            // Several physical samples can share a single presented frame.
            // The map is immutable. Brush, pick and undo can change in place.
            // A new draw revokes the old pair before any resource early return.
            if (!toolbarShown || !zoneToolbar.Current || !zoneOverlay.ResourcesCurrent ||
                !ReferenceEquals(tool,shownEditor) || !ReferenceEquals(tool.Draft.Map,shownMap) ||
                shownBrush != tool.Brush || shownTool != tool.Mode || shownHolding != tool.Draft.Holding ||
                shownVisible != tool.Draft.VisibleOnCommit || shownUndo != tool.Draft.CanUndo ||
                shownCamera != Main.screenPosition || shownMouseScale != PlayerInput.RawMouseScale ||
                shownWidth != Main.screenWidth || shownHeight != Main.screenHeight ||
                Main.spriteBatch == null || !ReferenceEquals(shownDevice, Main.spriteBatch.GraphicsDevice) ||
                shownZoom != Main.GameViewMatrix.ZoomMatrix || shownGravity != Main.LocalPlayer.gravDir)
            {
                InvalidateZonePass();
                // Let the editor cancel its actual current phase. Suspending
                // first would turn Escape during a drag into a full discard.
                if (escape)
                {
                    if (tool.Sample(CompanionZoneEditor.Gap, 0, 0, false, false, true)) ExitZoneEditor();
                    return;
                }
                tool.Suspend();
                if (!inputState.RawMouseLeft && !inputState.RawMouseRight)
                    tool.Sample(CompanionZoneEditor.Gap, 0, 0, false, false, false);
                return;
            }
            Vector2 raw = new Vector2(PlayerInput.MouseInfo.X, PlayerInput.MouseInfo.Y) * PlayerInput.RawMouseScale;
            Vector2 ui = Vector2.Transform(raw, Matrix.Invert(Main.UIScaleMatrix));
            int hit = zoneToolbar.Hit(ui);
            var zoom = Main.GameViewMatrix.ZoomMatrix;
            if (!(zoom.M11 > 0 && zoom.M22 > 0)) { tool.Suspend(); return; }
            var world = Vector2.Transform(raw, Matrix.Invert(zoom));
            if (Main.LocalPlayer.gravDir == -1) world.Y = Main.screenHeight - world.Y;
            world += Main.screenPosition;
            var map = tool.Draft.Map;
            if (hit == CompanionZoneEditor.World && !(world.X >= 0 && world.X < map.Width * 16 &&
                world.Y >= 0 && world.Y < map.Height * 16)) hit = CompanionZoneEditor.Gap;
            if (tool.Sample(hit, (int)(world.X / 16), (int)(world.Y / 16), inputState.RawMouseLeft,
                inputState.RawMouseRight, escape)) ExitZoneEditor();
        }

        private void DrawZoneToolbar()
        {
            if (zoneEditor == null || !zoneEditor.Draft.Valid || !ZoneInputAvailable) return;
            zoneToolbar.Draw(zoneEditor, State.Layout.DynamicTextSize);
            toolbarShown = zoneToolbar.Current;
        }

        internal void DrawZones(Platform.WorldTargets.WorldTargetView view)
        {
            InvalidateZonePass();
            if (failed) return;
            var current = zoneEditor != null && zoneEditor.Draft.Valid && ZoneInputAvailable ? zoneEditor : null;
            zoneOverlay.Draw(current?.Draft.Map ?? CompanionZones.Current, view, current);
            retryZoneDraw = zoneDrawFailed = false;
            failedZoneEditor = null; failedZoneDevice = null;
            if (current == null || !current.Draft.Map.Ready || view.Width <= 0 || view.Height <= 0) return;
            shownEditor = current; shownMap = current.Draft.Map;
            shownCamera = Main.screenPosition; shownMouseScale = PlayerInput.RawMouseScale;
            shownWidth = Main.screenWidth; shownHeight = Main.screenHeight;
            shownBrush = current.Brush; shownTool = current.Mode; shownHolding = current.Draft.Holding;
            shownVisible = current.Draft.VisibleOnCommit; shownUndo = current.Draft.CanUndo;
            shownDevice = Main.spriteBatch?.GraphicsDevice;
            shownZoom = Main.GameViewMatrix.ZoomMatrix; shownGravity = Main.LocalPlayer.gravDir;
        }
    }
}
