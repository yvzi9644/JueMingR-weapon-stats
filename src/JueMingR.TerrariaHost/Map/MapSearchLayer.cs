using System;
using JueMingR.Features.Exploration;
using JueMingR.Features.Text;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed class MapSearchLayer : ITextEditSession, IDisposable
    {
        private readonly MapSearchSession search;
        private readonly HostInputState input;
        private readonly TextEditInput text;
        internal readonly MapSearchPanel Panel = new MapSearchPanel();
        private FullscreenMapDrawing drawing;
        private Func<bool> blocked, priorMap;
        private Func<int, int> priorUi;
        private MapView visible;
        private bool drawn, editing;
        private long panelClaim = -1, frameClaim = -1;
        private MapSearchHit pressed;
        private TextEditBuffer draft = Draft("");
        private long editRevision;
        internal Func<bool> InputPaused;
        internal F5FailureReport Report;
        internal bool Paused => InputPaused?.Invoke() == true;
        private bool Present => search.Showing && Main.mapFullscreen && search.Ready && !Paused && blocked?.Invoke() != true;
        private bool Interactive => visible != null && Present && visible.MatchesScreen() && visible.MatchesMap() &&
            ReferenceEquals(Panel.Font, FontAssets.MouseText?.Value) && !PlayerInput.UsingGamepad && !input.HotkeyCapture &&
            !text.OtherTextOwner && (text.Owned || !Main.blockInput && !PlayerInput.WritingText);

        internal MapSearchLayer(MapSearchSession search, HostInputState input, INotesIme ime = null)
        {
            this.search = search;
            this.input = input;
            text = new TextEditInput(this, new NotesClipboard(() => Main.instance.Window.Handle), ime);
        }

        internal void Attach(Func<bool> blocked)
        {
            this.blocked = blocked;
            priorMap = input.ClaimsMapPointer;
            priorUi = input.ClaimsUiMouse;
            input.ClaimsMapPointer = ClaimsPanel;
            input.ClaimsUiMouse = ClaimsFrame;
            drawing = FullscreenMapDrawing.Acquire();
            drawing.Begin += Begin;
            drawing.Icons += Draw;
            drawing.Overlay += DrawCandidates;
            drawing.Completed += Completed;
        }

        // Earlier map claimants retain their press, including an active
        // playback drag. Only the solid search panel owns wheel and right click.
        private bool ClaimsPanel()
        {
            if (priorMap?.Invoke() == true) return true;
            if (!Interactive || !Panel.Bounds.Contains(input.PhysicalMapX, input.PhysicalMapY)) return false;
            panelClaim = input.MouseSample;
            return true;
        }
        private int ClaimsFrame(int mask)
        {
            int taken = priorUi?.Invoke(mask) ?? 0;
            if ((mask & ~taken & 1) != 0 && Interactive &&
                Panel.Hit(input.PhysicalMapX, input.PhysicalMapY).Action == SearchAction.Frame)
            {
                frameClaim = input.MouseSample;
                return taken | 1;
            }
            return taken;
        }

        private void Begin() { drawn = false; }
        private void Draw(MapView view)
        {
            if (!Present || !view.MatchesMap()) return;
            try
            {
                bool active = editing && text.CanPresentEditor(input, draft);
                drawn = Panel.Draw(view, search, input, draft, active, active ? text.PreviewComposition() : "", text.Error, pressed);
            }
            catch (Exception error) when (MapSearchSession.Recoverable(error))
            {
                drawn = false;
                ReportFailure("draw", error);
            }
        }
        // Fullscreen DoDraw returns before vanilla's usual DrawIMEPanel.
        // DrawMap raises the overlay between End and Begin, so the native
        // panel can own its batch here, never inside the icon batch.
        private void DrawCandidates(MapView view)
        {
            if (!drawn || !editing || !Panel.ImeAnchor.HasValue || !Present || !search.Bar ||
                !text.CanPresentEditor(input, draft) || view.UiMatrix != Main.UIScaleMatrix || !view.MatchesMap()) return;
            // DrawMap has already switched dimensions to UI units, yet
            // restored the physical mouse. Never compare these dimensions
            // to the icon frame or force a new scale on later overlays.
            var device = Main.spriteBatch.GraphicsDevice;
            var blend = device.BlendState;
            var sampler = device.SamplerStates[0];
            var depth = device.DepthStencilState;
            var rasterizer = device.RasterizerState;
            var scissor = device.ScissorRectangle;
            int width = Main.screenWidth, height = Main.screenHeight;
            int x = Main.mouseX, y = Main.mouseY, lastX = Main.lastMouseX, lastY = Main.lastMouseY;
            try
            {
                Main.instance.SetIMEPanelAnchor(Panel.ImeAnchor.Value, 0);
                Main.instance.DrawIMEPanel();
            }
            catch (Exception error) when (MapSearchSession.Recoverable(error))
            {
                // A bad font/texture can fail after the native Begin. The
                // overlay starts with no caller batch to close or restart.
                try { Main.spriteBatch.End(); }
                catch (Exception cleanup) when (MapSearchSession.Recoverable(cleanup)) { }
                ReportFailure("ime", error);
            }
            finally
            {
                Main.screenWidth = width; Main.screenHeight = height;
                Main.mouseX = x; Main.mouseY = y;
                Main.lastMouseX = lastX; Main.lastMouseY = lastY;
                device.BlendState = blend;
                device.SamplerStates[0] = sampler;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                device.ScissorRectangle = scissor;
            }
        }
        private void Completed(MapView frame)
        {
            visible = drawn && frame != null && Present ? frame : null;
            if (visible == null) pressed = default;
        }

        internal void ReportFailure(string stage, Exception error)
        {
            Report?.Report("map-search", stage, error, "cancelled");
        }

        private static TextEditBuffer Draft(string value) => new TextEditBuffer(value, true, 96, 512, "搜索文字最多 96 个字");
        public TextEditBuffer Editor => editing ? draft : null;
        public void PreserveUncommittedInput(TextEditBuffer editor) { }
        public void CancelEdit() { editing = false; }
        public bool RequestFinish()
        {
            EndEdit();
            search.Submit(draft.Text);
            return true;
        }

        internal void SetDraft(string value)
        {
            EndEdit();
            draft = Draft(value);
            editRevision = draft.Revision;
            text.ClearError();
            Suspend();
        }

        private void RetireEditedQuery()
        {
            if (editRevision == draft.Revision) return;
            editRevision = draft.Revision;
            search.CancelResults();
        }
        private void EndEdit()
        {
            editing = false;
            text.Release(false);
            RetireEditedQuery();
        }

        internal void Suspend()
        {
            visible = null;
            pressed = default;
            if (editing || text.Owned) EndEdit();
        }

        internal void BeforeInput()
        {
            if (!editing) return;
            bool valid = input.CanPrepareText && Interactive && search.Bar;
            text.BeforeSample(valid);
            if (!valid) EndEdit();
        }

        internal void ProcessInput()
        {
            if (visible == null && !editing) return;
            if (!Interactive || !input.CanUseInput || input.NativeUiTransitionRequest || !editing && input.Hotkeys.IsNew(116))
            {
                Suspend();
                return;
            }
            bool down = input.Hotkeys.IsDown(256);
            bool click = input.Hotkeys.IsNew(256);
            bool panel = panelClaim == input.MouseSample;
            bool owned = panel && (input.OwnedMouseMask & 1) != 0 || frameClaim == input.MouseSample;
            if (panel) input.ConsumeOwnedMouseEdges();
            if (owned) input.Hotkeys.ConsumePress(256);
            if (editing)
            {
                text.AfterSampleForImportName(true, input.KeyboardSample, input.SampleFocused, input);
                RetireEditedQuery();
                if (!editing) { pressed = default; return; }
                if (click && !owned || input.Hotkeys.IsNew(257)) EndEdit();
            }

            var hit = Panel.Hit(input.PhysicalMapX, input.PhysicalMapY);
            if (click) pressed = owned ? hit : default;
            if (pressed.Action == SearchAction.None) return;
            if (!pressed.Matches(hit)) { pressed = default; return; }
            if (down) return;
            pressed = default;
            if (hit.Action == SearchAction.Field)
            {
                editing = true;
                text.ActivateEditor(input);
                return;
            }
            if (editing && !text.Submit(() => { EndEdit(); return true; })) return;
            switch (hit.Action)
            {
                case SearchAction.Clear: search.CancelResults(); SetDraft(""); break;
                case SearchAction.Find: search.Submit(draft.Text); break;
                case SearchAction.Frame:
                case SearchAction.Previous:
                case SearchAction.Next: search.Focus(hit.Target, true); break;
                case SearchAction.Track:
                    if (search.Selection.Selected == hit.Target) search.Track();
                    break;
                case SearchAction.Locate:
                case SearchAction.Stop:
                    foreach (var entry in search.Selection.Tracking)
                    {
                        if (entry != hit.Row) continue;
                        if (hit.Action == SearchAction.Stop) search.Stop(entry);
                        else search.Focus(entry.Target, false);
                        break;
                    }
                    break;
            }
        }

        public void Dispose()
        {
            if (drawing == null) return;
            if (input.ClaimsMapPointer == ClaimsPanel) input.ClaimsMapPointer = priorMap;
            if (input.ClaimsUiMouse == ClaimsFrame) input.ClaimsUiMouse = priorUi;
            drawing.Begin -= Begin;
            drawing.Icons -= Draw;
            drawing.Overlay -= DrawCandidates;
            drawing.Completed -= Completed;
            Panel.Invalidate();
            drawing.Dispose();
            drawing = null;
        }
    }
}
