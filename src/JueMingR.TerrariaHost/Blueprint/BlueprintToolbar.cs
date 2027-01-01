using System;
using Bar = JueMingR.TerrariaHost.Blueprint.BlueprintToolbarAction;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal enum BlueprintToolbarAction { None, Capture, Save, ExitCapture, Library, Move, Remove, Mirror, Trim, ConfirmTrim, CancelPlace, RemoveAll, Materials, PlacedList, CreateRed, ConfirmRed, RedList, RemoveRed }
    // Presentation owns only button rectangles and their UI gesture. Mode,
    // selection, world-action tails and preference all remain on HostBlueprint.
    internal sealed class BlueprintToolbar : IDisposable
    {
        internal static readonly Color HintColor = new Color(184, 134, 11);
        private readonly HostBlueprint host;
        internal readonly BlueprintToolbarLayout Layout = new BlueprintToolbarLayout();
        private readonly UiTextMetrics metrics = new UiTextMetrics();
        private readonly F5HintLayout hint = new F5HintLayout();
        private readonly Func<string, float, F5Size> measure;
        private DynamicSpriteFont font;
        private Texture2D skin, pixel;
        private RasterizerState clipped;
        private Matrix drawnMatrix;
        private F5Rect visibleClip;
        private bool presented, previousLeft = true, needsNeutral = true;
        private bool visibleKnown, visibleReceipt;
        private bool leftTail, rightTail;
        private long processedMapping = -1;
        private int armed = -1, armedGeneration;
        private BlueprintToolbarAction armedAction;
#if DEBUG
        internal int MeasurementCount { get; private set; }
#endif
        internal BlueprintToolbar(HostBlueprint host) { this.host = host; measure = Measure; }

        // This is a visible UI hit, never the capture mode or an aggregate tail.
        // HostInputState retains each already-owned physical mouse tail itself;
        // reporting either tail here would capture the other key outside the bar.
        internal bool HitCurrent()
        {
            if (!GeometryCurrent()) return false;
            Vector2 point = Pointer();
            if(host.ToolbarMaterialsOnly && host.Shell.BlueprintMaterialsUi.Contains(point.X,point.Y))return false;
            return Layout.Panel.Contains(point.X, point.Y) && visibleClip.Contains(point.X, point.Y);
        }
        internal bool OwnsPoint(Vector2 point)
        {
            // Pure observation of this owner's last presented geometry. A
            // pending target itself hides future toolbar drawing, but cannot
            // retire the still-visible receipt or lend it to another point.
            var player = Main.LocalPlayer;
            bool eligible = host.ControlsEnabled && host.ToolbarEnabled && player != null && !player.dead && !player.ghost && player.HeldItem?.type == Terraria.ID.ItemID.Gel && player.HeldItem.stack > 0;
            if (!eligible) return false;
            if(host.ToolbarMaterialsOnly && host.Shell.BlueprintMaterialsUi.Contains(point.X,point.Y) && !leftTail && !rightTail && armed<0)return false;
            if (leftTail || rightTail || armed >= 0) return true;
            if (!visibleKnown) return true;
            if (!visibleReceipt) return false;
            if (drawnMatrix != Main.UIScaleMatrix ||
                !Layout.MatchesObservation(PlayerInput.OriginalScreenSize.X, PlayerInput.OriginalScreenSize.Y, Main.UIScaleMatrix.M11, FontAssets.MouseText?.Value,
                    host.State.Active, ProjectionMode, host.TrimPreviewRevision, host.ProjectionScene.Count != 0, host.RedRegions.Count != 0,
                    host.State.Active && host.CanSave, host.ToolbarMaterialsOnly) ||
                !ReferenceEquals(skin, TextureAssets.InventoryBack?.Value) || !ReferenceEquals(pixel, TextureAssets.MagicPixel?.Value)) return true;
            return Layout.Panel.Contains(point.X, point.Y) && visibleClip.Contains(point.X, point.Y);
        }

        private bool GeometryCurrent()
        {
            Layout.SetPreviewRevision(host.TrimPreviewRevision);
            Layout.SetIntent(host.State.Active && host.CanSave, host.ToolbarMaterialsOnly);
            Layout.SetPlacedListVisible(host.ProjectionScene.Count != 0);
            Layout.SetRedVisible(host.RedRegions.Count != 0);
            return presented && host.ShowToolbar && drawnMatrix == Main.UIScaleMatrix &&
                Layout.MatchesProjection(PlayerInput.OriginalScreenSize.X, PlayerInput.OriginalScreenSize.Y,
                    Main.UIScaleMatrix.M11, FontAssets.MouseText?.Value, host.State.Active, ProjectionMode) &&
                ReferenceEquals(skin, TextureAssets.InventoryBack?.Value) && ReferenceEquals(pixel, TextureAssets.MagicPixel?.Value);
        }
        private Vector2 Pointer()
        {
            // Physical UI pixels use the UI inverse only. The selection's frozen
            // world tile coordinate is owned by the independent pointer proof.
            return Vector2.Transform(new Vector2(PlayerInput.MouseInfo.X * PlayerInput.RawMouseScale.X,
                PlayerInput.MouseInfo.Y * PlayerInput.RawMouseScale.Y), Matrix.Invert(Main.UIScaleMatrix));
        }
        private int ProjectionMode { get { return host.CreatingRed ? host.CanConfirmRed ? 9 : 8 : host.RemovingRed ? 10 : host.OwnMirrorCancellation ? 5 : host.OwnTrimCancellation ? host.CanInvokeConfirmTrim ? 7 : 6 : host.OwnPlaceCancellation ? 2 : host.OwnMoveCancellation ? 3 : host.OwnRemoveCancellation ? 4 : host.ProjectionScene.Count == 0 ? 0 : 1; } }
        // Draw and hints share stable business predicates. Process still routes
        // commands through Host entries with the current input permission.
        private bool Available(int index)
        {
            if (!Layout.Available(index)) return false;
            if(host.ToolbarMaterialsOnly && Layout.Action(index)!=BlueprintToolbarAction.Materials)return false;
            switch (Layout.Action(index))
            {
                case Bar.CreateRed: return host.CanCreateRed;
                case Bar.ConfirmRed: return host.CanConfirmRed;
                case Bar.RemoveRed: return host.CanRemoveRed;
                case Bar.RedList:
                case BlueprintToolbarAction.PlacedList: return host.CanOpenPlacedList;
                case BlueprintToolbarAction.Materials: return host.CanOpenMaterials;
                case BlueprintToolbarAction.Save: return host.CanSave;
                case BlueprintToolbarAction.Capture: return !host.ProjectionEditing;
                case BlueprintToolbarAction.ExitCapture: return true;
                case BlueprintToolbarAction.Library: return host.CanOpenLibrary;
                case BlueprintToolbarAction.Move: return host.CanInvokeMove;
                case BlueprintToolbarAction.Remove: return host.CanInvokeRemove;
                case BlueprintToolbarAction.Mirror: return host.CanInvokeMirror;
                case BlueprintToolbarAction.Trim: return host.CanInvokeTrim;
                case BlueprintToolbarAction.ConfirmTrim: return host.CanInvokeConfirmTrim;
                case BlueprintToolbarAction.CancelPlace: return host.CanInvokePlace;
                case BlueprintToolbarAction.RemoveAll: return host.CanRemoveAllProjections;
                default: return false;
            }
        }

        internal void Process()
        {
            if (processedMapping == host.Input.Mapping) return;
            processedMapping = host.Input.Mapping;
            if (!host.Input.SampleFocused)
            {
                Cancel(); previousLeft = needsNeutral = true;
                return; // A synthetic unfocused release cannot retire UI tails.
            }
            bool left = host.Input.RawMouseLeft, right = host.Input.RawMouseRight;
            bool current = host.Input.CanStartActions && GeometryCurrent();
            Vector2 point = current ? Pointer() : Vector2.Zero;
            bool over = current && Layout.Panel.Contains(point.X, point.Y) && visibleClip.Contains(point.X, point.Y);
            if(host.ToolbarMaterialsOnly && host.Shell.BlueprintMaterialsUi.Contains(point.X,point.Y))over=false;
            int hit = over ? Layout.Hit(point.X, point.Y) : -1;
            if (!current) Cancel();
            if (over)
            {
                // Disabled buttons and the bar's small gaps still own UI input.
                // Dragging into the bar cancels world editing, but never arms it.
                if (left) leftTail = true;
                if (right) rightTail = true;
                if (!needsNeutral && left && !previousLeft)
                { armed = hit >= 0 && Available(hit) ? hit : -1; armedGeneration = Layout.Generation; armedAction = Layout.Action(armed); }
            }
            // Right cancels before a simultaneous left release becomes a
            // command; the preview remains owned by the Host.
            if (right) armed = -1;
            int execute = -1;
            if (armed >= 0 && !left && previousLeft)
            {
                if (current && armedGeneration == Layout.Generation && armed == hit && armedAction == Layout.Action(hit) && Available(armed)) execute = armed;
                armed = -1;
            }
            // Consume before retiring each trusted release. Hiding or reflowing
            // cancels activation, while its physical tail remains UI-owned.
            Consume(leftTail, rightTail);
            if (!left) leftTail = false;
            if (!right) rightTail = false;
            if (!left && !right) needsNeutral = false;
            previousLeft = left;
            if (execute >= 0)
            {
                switch (Layout.Action(execute))
                {
                    case Bar.CreateRed: host.ToggleRed(); break;
                    case Bar.ConfirmRed: host.ConfirmTrimToolbar(); break;
                    case Bar.RemoveRed: host.ToggleRemoveRed(); break;
                    case Bar.RedList: host.OpenRedList(); break;
                    case BlueprintToolbarAction.PlacedList: host.OpenPlacedList(); break;
                    case BlueprintToolbarAction.Materials: host.OpenMaterialsFromToolbar(Layout.Buttons[execute].Rect.Offset(Layout.Panel.X, Layout.Panel.Y)); break;
                    case BlueprintToolbarAction.Move: host.MoveProjection(); break;
                    case BlueprintToolbarAction.Remove: host.RemoveProjection(); break;
                    case BlueprintToolbarAction.Mirror: host.MirrorProjection(); break;
                    case BlueprintToolbarAction.Trim: host.TrimProjection(); break;
                    case BlueprintToolbarAction.ConfirmTrim: host.ConfirmTrimToolbar(); break;
                    case BlueprintToolbarAction.CancelPlace: host.Place(null); break;
                    case BlueprintToolbarAction.RemoveAll: host.RemoveAllProjections(); break;
                    case BlueprintToolbarAction.Save: host.Save(); break;
                    case BlueprintToolbarAction.Library: host.OpenLibrary(); break;
                    case BlueprintToolbarAction.Capture:
                    case BlueprintToolbarAction.ExitCapture: host.Toggle(); break;
                }
            }
        }

        private void Consume(bool left, bool right)
        {
            if (left)
            {
                host.Input.Hotkeys.ConsumePress(256);
                PlayerInput.Triggers.Current.MouseLeft = PlayerInput.Triggers.JustPressed.MouseLeft = PlayerInput.Triggers.JustReleased.MouseLeft = false;
                Main.mouseLeft = false;
            }
            if (right)
            {
                host.Input.Hotkeys.ConsumePress(257);
                PlayerInput.Triggers.Current.MouseRight = PlayerInput.Triggers.JustPressed.MouseRight = PlayerInput.Triggers.JustReleased.MouseRight = false;
                Main.mouseRight = false;
            }
        }

        internal void Cancel()
        {
            armed = -1; presented = false; hint.Hide();
            // Do not clear leftTail/rightTail here: visibility, session and
            // focus changes are not evidence that a physical key was released.
        }

        private bool omitted;
        internal void OmitFromFrame() { omitted = true; }
        internal void CompleteFrame()
        {
            if (!omitted) return;
            omitted = false; visibleReceipt = false; visibleKnown = true;
        }
        internal void Draw()
        {
            omitted = false;
            // Process may cancel interaction before another frame is painted.
            // Only this real presentation entry can publish a known hidden
            // surface; a successful full Draw publishes visible geometry after
            // graphics restoration. Exceptions never clear an old picture by
            // pretending a completed hidden frame.
            visibleKnown = false;
            if (!host.ShowToolbar) { Cancel(); visibleReceipt = false; visibleKnown = true; return; }
            try { DrawCore(); if (presented) { visibleReceipt = visibleKnown = true; } }
            catch { Cancel(); throw; }
        }
        private void DrawCore()
        {
            var nextFont = FontAssets.MouseText?.Value;
            var nextSkin = TextureAssets.InventoryBack?.Value;
            var nextPixel = TextureAssets.MagicPixel?.Value;
            if (nextFont == null || nextPixel == null || nextPixel.IsDisposed || Main.spriteBatch == null) { Cancel(); return; }
            Matrix matrix = Main.UIScaleMatrix;
            Vector2 screen = PlayerInput.OriginalScreenSize;
            if (!ReferenceEquals(skin, nextSkin) || !ReferenceEquals(pixel, nextPixel) || matrix != drawnMatrix) Cancel();
            font = nextFont; skin = nextSkin; pixel = nextPixel;
            Layout.SetPreviewRevision(host.TrimPreviewRevision);
            Layout.SetIntent(host.State.Active && host.CanSave, host.ToolbarMaterialsOnly);
            Layout.SetPlacedListVisible(host.ProjectionScene.Count != 0);
            Layout.SetRedVisible(host.RedRegions.Count != 0);
            int oldGeneration = Layout.Generation;
            if (!Layout.EnsureProjection(screen.X, screen.Y, matrix.M11, font, measure, host.State.Active, ProjectionMode)) { Cancel(); return; }
            if (oldGeneration != Layout.Generation) Cancel();
            drawnMatrix = matrix;
            var batch = Main.spriteBatch; var device = batch.GraphicsDevice;
            Rectangle oldScissor = device.ScissorRectangle;
            var oldRasterizer = device.RasterizerState; var oldBlend = device.BlendState;
            var oldDepth = device.DepthStencilState; var oldSampler = device.SamplerStates[0];
            if (clipped == null) clipped = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
            var bounds = new F5Rect(8, 8, screen.X / matrix.M11 - 16, screen.Y / matrix.M11 - 16);
            Rectangle clip = F5ControlRenderer.ContentClip(bounds, matrix, oldScissor);
            bool began = false;
            batch.End();
            try
            {
                device.ScissorRectangle = clip;
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, clipped, null, matrix);
                began = true;
                visibleClip = F5ControlRenderer.LogicalClip(clip, matrix);
                Vector2 point = Pointer();
                bool over = Layout.Panel.Contains(point.X, point.Y) && visibleClip.Contains(point.X, point.Y);
                int hovered = over ? Layout.Hit(point.X, point.Y) : -1;
                UiSurface.Panel(batch, pixel, Layout.Panel, skin, new Color(232, 232, 232), roundedOuter: true);
                for (int i = 0; i < Layout.Buttons.Length; i++)
                    F5ControlRenderer.Button(batch, pixel, skin, font, Layout.Buttons[i], hovered == i,
                        Available(i), null, Layout.Panel.X, Layout.Panel.Y, true, armed == i && hovered == i);
                DrawHint(batch, bounds, hovered);
                if (over) Main.LocalPlayer.mouseInterface = true;
                presented = true;
            }
            finally
            {
                try { if (began) batch.End(); }
                finally
                {
                    device.ScissorRectangle = oldScissor; device.RasterizerState = oldRasterizer; device.BlendState = oldBlend;
                    device.DepthStencilState = oldDepth; device.SamplerStates[0] = oldSampler;
                    batch.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
                }
            }
        }

        private void DrawHint(SpriteBatch batch, F5Rect bounds, int hovered)
        {
            var action = Layout.Action(hovered);
            string value = action == Bar.CreateRed ? host.CanCreateRed ? host.CreatingRed ? BlueprintControls.RedExitHint : BlueprintControls.CreateRedHint : host.RedDisabledReason :
                action == Bar.ConfirmRed ? host.CanConfirmRed ? BlueprintControls.RedConfirmHint : host.RedConfirmReason :
                action == Bar.RemoveRed ? host.CanRemoveRed ? host.RemovingRed ? "退出移除选择" : "选择一片红图，仅移除图纸标记" : host.RedDisabledReason :
                action == Bar.PlacedList || action == Bar.RedList ? host.PlacedListDisabledReason :
                action == BlueprintToolbarAction.Materials ? host.MaterialsDisabledReason ?? BlueprintControls.MaterialsHint :
                action == BlueprintToolbarAction.Move ? host.CanInvokeMove ? host.OwnMoveCancellation ? "取消移动，保留原蓝图" : "点击需要移动的蓝图" : host.MoveDisabledReason :
                action == BlueprintToolbarAction.Remove ? host.CanInvokeRemove ? host.OwnRemoveCancellation ? "退出移除选择" : "点击需要移除的蓝图" : host.RemoveDisabledReason :
                action == BlueprintToolbarAction.Mirror ? host.CanInvokeMirror ? host.OwnMirrorCancellation ? "取消镜像，保留原蓝图" : "点击需要镜像的蓝图" : host.MirrorDisabledReason :
                action == BlueprintToolbarAction.Trim ? host.CanInvokeTrim ? host.OwnTrimCancellation ? "取消修剪，保留图纸内容" : BlueprintControls.TrimHint : host.TrimDisabledReason :
                action == BlueprintToolbarAction.ConfirmTrim ? host.CanInvokeConfirmTrim ? BlueprintControls.ConfirmTrimHint : host.ConfirmTrimDisabledReason :
                action == BlueprintToolbarAction.CancelPlace ? "取消此次摆放" :
                action == BlueprintToolbarAction.RemoveAll ? host.RemoveAllDisabledReason :
                action == BlueprintToolbarAction.Library ? host.ManualLibraryDisabledReason :
                action == BlueprintToolbarAction.Save && !host.CanSave ? host.SaveDisabledReason :
                action == BlueprintToolbarAction.Capture && host.ProjectionEditing ? "请先完成或取消当前蓝图操作" : Layout.Hint(hovered);
            if (value == null || leftTail || rightTail || !host.Input.CanPrepareText) { hint.Hide(); return; }
            // Reuse the common bounded wrapping and glyph metrics, but place
            // the measured result above the entire bar, explicitly centered.
            var above = new F5Rect(bounds.X, bounds.Y, bounds.Width, Layout.Panel.Y - 2 - bounds.Y);
            hint.Prepare(value, Layout.Panel, above, font, measure);
            if (!hint.Visible) return;
            // Lines already include their outline and native glyph offsets.
            // Discard the common hint panel padding: only text is presented,
            // each measured line centered above the bar. The native font's
            // transparent glyph rows already leave the visible outline gap;
            // adding another panel gap would move the actual text too far up.
            float contentHeight = hint.Lines.Count == 0 ? 0 : hint.Lines[hint.Lines.Count - 1].Rect.Bottom;
            float textTop = Layout.Panel.Y - contentHeight;
            foreach (var line in hint.Lines)
                Utils.DrawBorderStringFourWay(batch, font, line.Text,
                    Layout.Panel.X + (Layout.Panel.Width - line.Rect.Width) / 2 - line.TextSize.OffsetX,
                    textTop + line.Rect.Y - line.TextSize.OffsetY,
                    HintColor, Color.Black, Vector2.Zero, line.TextScale);
        }

        private F5Size Measure(string text, float scale)
        {
#if DEBUG
            MeasurementCount++;
#endif
            var size = metrics.Measure(font, text);
            return new F5Size(size.Width * scale + 4, size.Height * scale + 4, size.OffsetX * scale - 2, size.OffsetY * scale - 2);
        }

        public void Dispose()
        {
            Cancel(); hint.Clear();
            clipped?.Dispose(); clipped = null;
            // Font and skin textures belong to Terraria, never to this bar.
            font = null; skin = pixel = null;
        }
    }

    // CPU geometry is separate from the native adapter so the actual toolbar
    // placement, mode replacement and stable-layout cost can be checked directly.
    internal sealed class BlueprintToolbarLayout
    {
        internal F5Element[] Buttons = Array.Empty<F5Element>();
        private BlueprintToolbarAction[] actions = Array.Empty<BlueprintToolbarAction>();
        internal int MaterialsIndex { get { return Array.IndexOf(actions, BlueprintToolbarAction.Materials); } }
        internal BlueprintToolbarAction Action(int index) { return index >= 0 && index < actions.Length ? actions[index] : BlueprintToolbarAction.None; }
        internal F5Rect Panel { get; private set; }
        internal int Generation { get; private set; }
        private float width, height, scale;
        private object font;
        private bool active, placedListVisible, builtPlacedListVisible;
        internal void SetPlacedListVisible(bool value) { placedListVisible = value; }
        private bool redVisible, builtRedVisible, canSave, builtCanSave, materialsOnly, builtMaterialsOnly;
        internal void SetIntent(bool save, bool materials) { canSave = save; materialsOnly = materials; }
        internal void SetRedVisible(bool value) { redVisible = value; }
        private int projectionMode;
        private long previewRevision, builtPreviewRevision;
        internal void SetPreviewRevision(long value) { previewRevision = value; }
        internal bool Matches(float w, float h, float s, object f, bool mode)
        { return MatchesProjection(w, h, s, f, mode, 0); }
        internal bool MatchesProjection(float w, float h, float s, object f, bool mode, int projection)
        { return Generation > 0 && w == width && h == height && s == scale && ReferenceEquals(f, font) && mode == active && projection == projectionMode && previewRevision == builtPreviewRevision && placedListVisible == builtPlacedListVisible && redVisible == builtRedVisible && canSave == builtCanSave && materialsOnly == builtMaterialsOnly; }
        internal bool MatchesObservation(float w, float h, float s, object f, bool mode, int projection, long revision, bool placed, bool red, bool save, bool materials)
        { return MatchesProjection(w,h,s,f,mode,projection) && revision == builtPreviewRevision && placed == builtPlacedListVisible && red == builtRedVisible && save == builtCanSave && materials == builtMaterialsOnly; }
        internal bool Ensure(float w, float h, float s, object f, Func<string, float, F5Size> measure, bool mode)
        { return EnsureProjection(w, h, s, f, measure, mode, 0); }
        internal bool EnsureProjection(float w, float h, float s, object f, Func<string, float, F5Size> measure, bool mode, int projection)
        {
            if (MatchesProjection(w, h, s, f, mode, projection)) return true;
            if (f == null || measure == null || !Finite(w) || !Finite(h) || !Finite(s) || s <= 0 || w <= 0 || h <= 0) return false;
            // The two rows share column metrics, including spanning controls.
            // Only committed colors participate. A candidate merely adds Cancel.
            Bar[] nextActions;
            int columns, span = -1;
            Bar extra = projection == 2 ? Bar.CancelPlace : projection == 4 ? Bar.RemoveAll :
                projection == 6 || projection == 7 ? Bar.ConfirmTrim : Bar.None;
            if (mode) { columns = 2; nextActions = new[] { Bar.Save, Bar.ExitCapture }; }
            else if (projection == 8 || projection == 9) { columns = 2; nextActions = new[] { Bar.ConfirmRed, Bar.CreateRed }; }
            else if (placedListVisible)
            {
                columns = redVisible ? 6 : 5;
                nextActions = redVisible ?
                    new[] { Bar.Capture, Bar.PlacedList, Bar.Remove, Bar.Library, Bar.Move, Bar.Mirror,
                        Bar.CreateRed, Bar.RedList, Bar.RemoveRed, Bar.Materials, Bar.Trim } :
                    new[] { Bar.Capture, Bar.PlacedList, Bar.Remove, Bar.Move, Bar.Mirror,
                        Bar.CreateRed, Bar.Library, Bar.Materials, Bar.Trim };
                if (extra == Bar.None) span = nextActions.Length - 1;
                else { Array.Resize(ref nextActions, nextActions.Length + 1); nextActions[nextActions.Length - 1] = extra; }
            }
            else if (redVisible)
            {
                columns = 4;
                if (extra == Bar.None)
                {
                    span = 1;
                    nextActions = new[] { Bar.Capture, Bar.Library, Bar.Materials, Bar.CreateRed, Bar.RedList, Bar.RemoveRed, Bar.Trim };
                }
                else nextActions = new[] { Bar.Capture, Bar.Library, extra, Bar.Materials, Bar.CreateRed, Bar.RedList, Bar.RemoveRed, Bar.Trim };
            }
            else
            {
                nextActions = projection == 2 ? new[] { Bar.Capture, Bar.Library, Bar.CreateRed, Bar.Materials, Bar.CancelPlace } :
                    new[] { Bar.Capture, Bar.Library, Bar.CreateRed, Bar.Materials };
                columns = nextActions.Length;
            }
            var text = new string[nextActions.Length]; var sizes = new F5Size[text.Length]; var widths = new double[columns];
            double maximum = (double)w / s - 16; float bh = 30;
            int Slot(int i) => span >= 0 && i > span ? i + 1 : i;
            for (int i = 0; i < text.Length; i++)
            {
                text[i] = Label(nextActions[i], projection); sizes[i] = measure(text[i], .70f);
                int col = Slot(i) % columns;
                if (i != span) widths[col] = Math.Max(widths[col], Math.Max(30, sizes[i].Width + 16));
                bh = Math.Max(bh, sizes[i].Height + 8);
            }
            if (span >= 0)
            {
                int col = span % columns;
                double delta = Math.Max(0, sizes[span].Width + 16 - widths[col] - widths[col + 1] - 4);
                widths[col] += delta / 2; widths[col + 1] += delta / 2;
            }
            double total = 16 + 4 * (columns - 1);
            foreach (double cw in widths) total += cw;
            float pw = (float)Math.Min(maximum, total), y = 8; double used = 0;
            var nextButtons = new F5Element[text.Length];
            for (int i = 0; i < text.Length; i++)
            {
                int col = Slot(i) % columns;
                double bw = widths[col] + (i == span ? 4 + widths[col + 1] : 0);
                // On narrow screens wrap actual buttons, never split a span's
                // text or retain a hidden second hit area at its old position.
                if (total > maximum) bw = Math.Max(30, sizes[i].Width + 16);
                if (bw > maximum - 16) return false;
                if (used > 0 && (total > maximum ? used + 4 + bw > maximum - 16 : col == 0)) { used = 0; y += bh; }
                double x = used == 0 ? 8 : used + 12;
                nextButtons[i] = new F5Element(F5ElementKind.Button, new F5Rect((float)x, y, (float)bw, bh), text[i], sizes[i], .70f, F5Command.None);
                used = x + bw - 8;
            }
            float ph = y + bh + 8;
            if (!Finite(pw) || !Finite(ph) || ph > h / s - 32) return false;
            Panel = new F5Rect((w / s - pw) / 2, h / s - ph - 24, pw, ph);
            Buttons = nextButtons; actions = nextActions;
            width = w; height = h; scale = s; font = f; active = mode; projectionMode = projection; builtPreviewRevision = previewRevision; builtPlacedListVisible = placedListVisible; builtRedVisible = redVisible;
            builtCanSave = canSave; builtMaterialsOnly = materialsOnly; Generation++;
            return true;
        }
        internal int Hit(float x, float y)
        { for (int i = 0; i < Buttons.Length; i++) if (Buttons[i].Rect.Offset(Panel.X, Panel.Y).Contains(x, y)) return i; return -1; }
        internal bool Available(int index) { return index >= 0 && index < Buttons.Length; }
        internal string Hint(int index)
        { return Action(index) == BlueprintToolbarAction.Save ? BlueprintControls.SaveHint : Action(index) == BlueprintToolbarAction.ExitCapture ? BlueprintControls.ExitHint : Action(index) == BlueprintToolbarAction.Capture ? BlueprintControls.StartHint : null; }
        private static string Label(BlueprintToolbarAction action, int projection)
        {
            switch (action)
            {
                case BlueprintToolbarAction.Save: return "保存蓝图";
                case BlueprintToolbarAction.ExitCapture: return "退出采集";
                case BlueprintToolbarAction.Capture: return "采集蓝图";
                case BlueprintToolbarAction.Library: return "打开蓝图库";
                case Bar.CreateRed: return projection == 8 || projection == 9 ? "退出创建" : "创建红图";
                case Bar.ConfirmRed: return "确认创建";
                case Bar.RemoveRed: return projection == 10 ? "取消移除" : "移除红图";
                case Bar.RedList: return "已创建红图列表";
                case BlueprintToolbarAction.PlacedList: return "已放置蓝图列表";
                case BlueprintToolbarAction.Move: return projection == 3 ? "取消移动" : "移动蓝图";
                case BlueprintToolbarAction.Remove: return projection == 4 ? "取消移除" : "移除蓝图";
                case BlueprintToolbarAction.Mirror: return projection == 5 ? "取消镜像" : "水平镜像";
                case BlueprintToolbarAction.Trim: return projection == 6 || projection == 7 ? "取消修剪" : "局部修剪";
                case BlueprintToolbarAction.ConfirmTrim: return "确定修剪";
                case BlueprintToolbarAction.CancelPlace: return "取消摆放";
                case BlueprintToolbarAction.RemoveAll: return "移除所有蓝图";
                default: return "材料";
            }
        }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
