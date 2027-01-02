using System;
using System.Globalization;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.EntityLabels;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;

namespace JueMingR.TerrariaHost.F5
{
    // Both pages use one logical panel and the same physical mouse tails.
    // Only the color page can borrow the text lease. Closing either page
    // discards the current preview, never a previously submitted preference.
    internal sealed class GrappleRangePopup : IAnchoredConfigurationPopup
    {
        private enum Part { None, Close, Circle, Arc, On, Off, ColorPage, Opacity, Angle }
        private const int Page = 11;
        private readonly MovementControls controls;
        private readonly HostInputState input;
        private readonly Func<string, float, F5Size> measure;
        internal readonly StylePopup ColorPage;
        private bool inColor, ready, leftTail, rightTail;
        private Part pressed;
        private Vector2 screen, pointer;
        private Matrix matrix;
        private F5Rect anchor;
        private object font;
        private int skin, generation;
        private GrappleRangeOptions preview, shown;
        private F5Element heading, mode, circleOpacity, arcOpacity, emphasis, forced, circleAngle, arcAngle, color;
        private F5Element opacityValue, angleValue, hex;
        private F5Rect swatch;
        internal F5Element CloseButton, Circle, Arc, On, Off, EditColor;
        internal F5Rect OpacityTrack, AngleTrack;
        internal F5Rect Panel { get; private set; }
        public bool Visible { get; private set; }
        public bool Captured => leftTail || rightTail;
        public bool ConsumeLeft { get; private set; }
        public bool ConsumeRight { get; private set; }
        public bool ConsumeWheel { get; private set; }
        public bool OwnsPointer => Captured || ConsumeLeft || ConsumeRight || ConsumeWheel || Contains(pointer);
        internal bool OwnsTextToken => ColorPage.TextInput.OwnsTextToken;
        public bool Contains(Vector2 point) => Visible && ready && Panel.Contains(point.X, point.Y);

        internal GrappleRangePopup(MovementControls controls, HostInputState input, Func<string, float, F5Size> measure)
        {
            this.controls = controls; this.input = input; this.measure = measure;
            ColorPage = new StylePopup(null, input);
        }

        internal void BeforeInput(bool active) { if (inColor) ColorPage.BeforeInput(active && Visible); }
        internal void Open() { Close(); Visible = true; }
        public void Close()
        {
            Visible = ready = inColor = false;
            CancelPress();
            ColorPage.Close();
        }

        private void Preview(GrappleRangeOptions next)
        {
            if (ReferenceEquals(preview, next)) return;
            preview = next;
            controls.PreviewGrappleRange(next);
        }

        private void CancelPress()
        {
            pressed = Part.None;
            Preview(null);
            if (inColor && ColorPage.HasCapture) ColorPage.CancelGesture();
        }

        public bool Matches(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity, int skinGeneration, int layoutGeneration)
            => ready && F5PopupPlacement.SameAnchor(anchor, target) && matrix == transform && screen == physical &&
               ReferenceEquals(font, fontIdentity) && skin == skinGeneration && generation == layoutGeneration;

        public void Prepare(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity, int skinGeneration, int layoutGeneration)
        {
            if (!Visible) return;
            if (target.Width <= 0 || transform.M11 <= 0 || transform.M22 <= 0) { Close(); return; }
            if (!Matches(target, transform, physical, fontIdentity, skinGeneration, layoutGeneration))
            {
                CancelPress();
                anchor = target; matrix = transform; screen = physical; font = fontIdentity;
                skin = skinGeneration; generation = layoutGeneration;
                ready = Layout(physical.X / matrix.M11, physical.Y / matrix.M22);
                if (!ready) { Close(); return; }
                shown = null;
            }
            if (inColor)
            {
                ColorPage.Prepare(screen.X / matrix.M11, screen.Y / matrix.M22, matrix.M11, font, measure, skin, Panel);
                if (!ColorPage.Visible) Close();
                return;
            }
            // Track motion changes only its value label. The immutable row
            // controls and both mode captions survive changes of preference.
            var value = preview ?? controls.GrappleRange;
            if (shown?.Opacity != value.Opacity)
                opacityValue = Label(value.Opacity.ToString(CultureInfo.InvariantCulture) + "%", Panel.Right - 12, Middle(OpacityTrack), right: true);
            if (shown?.Angle != value.Angle)
                angleValue = Label(value.Angle.ToString(CultureInfo.InvariantCulture) + "°", Panel.Right - 12, Middle(AngleTrack), right: true);
            if (shown?.Rgb != value.Rgb)
                hex = Label("#" + value.Rgb.ToString("X6", CultureInfo.InvariantCulture), swatch.Right + 10, Middle(swatch));
            shown = value;
        }

        private static float Middle(F5Rect rect) => rect.Y + rect.Height / 2;
        private F5Size Size(string text, float scale = .70f)
        {
            var raw = measure(text, scale);
            return new F5Size(raw.Width + 4, raw.Height + 4, raw.OffsetX - 2, raw.OffsetY - 2);
        }
        private F5Element Label(string text, float x, float center, float scale = .70f, bool right = false)
        {
            var size = Size(text, scale);
            var rect = new F5Rect(right ? x - size.Width : x, center - size.Height / 2, size.Width, size.Height);
            return new F5Element(F5ElementKind.Text, rect, text, size, scale, F5Command.None);
        }
        private F5Element Button(string text, float x, float center, float width, float height)
            => new F5Element(F5ElementKind.Button, new F5Rect(x, center - height / 2, width, height), text, Size(text), .70f, F5Command.None);

        private bool Layout(float width, float height)
        {
            // Reserve both variants up front so switching to the forced arc
            // never shifts the next click. The final matrix snaps underlines.
            float name = Math.Max(94, Math.Max(Size("圆圈不透明度").Width, Size("圆弧不透明度").Width) + 10);
            float circle = Math.Max(94, Size("完整圆圈").Width + 20);
            float arc = Math.Max(134, Size("仅显示朝向圆弧").Width + 20);
            float action = Math.Max(50, Math.Max(Size("调色").Width, Size("开启").Width) + 18);
            float buttonHeight = Math.Max(30, Math.Max(Size("完整圆圈").Height, Math.Max(Size("仅显示朝向圆弧").Height,
                Math.Max(Size("开启").Height, Size("关闭").Height))) + 12);
            float panelWidth = Math.Max(352, 24 + name + Math.Max(circle + 6 + arc, Size("固定开启").Width + 2 * action + 20));
            float panelHeight = Math.Min(height, Math.Max(252, 52 + 5 * (buttonHeight + 2)));
            float step = Math.Min(40, (panelHeight - 44) / 5);
            step = Math.Max(step, buttonHeight + 2);
            if (panelWidth > width || 40 + step * 5 > panelHeight) return false;
            Panel = F5PopupPlacement.Place(anchor, panelWidth, panelHeight, width, height);
            float left = Panel.X + 12, right = Panel.Right - 12, column = left + name;
            float top = Panel.Y + 40 + step / 2;
            heading = Label("抓钩射程预览 · 配置", left, Panel.Y + 20, .75f);
            CloseButton = F5Layout.CloseButton(new F5Rect(right - 26, Panel.Y + 7, 26, 26), measure("X", 1));
            mode = Label("显示方式", left, top);
            Circle = Button("完整圆圈", column, top, circle, buttonHeight);
            Arc = Button("仅显示朝向圆弧", column + circle + 6, top, right - column - circle - 6, buttonHeight);
            circleOpacity = Label("圆圈不透明度", left, top + step);
            arcOpacity = Label("圆弧不透明度", left, top + step);
            float trackWidth = right - column - Math.Max(58, Size("100%").Width + 14);
            OpacityTrack = new F5Rect(column + 6, top + step - 14, trackWidth, 28);
            emphasis = Label("朝向加粗", left, top + 2 * step);
            forced = Label("固定开启", column + 4, top + 2 * step);
            On = Button("开启", right - 2 * action - 6, top + 2 * step, action, buttonHeight);
            Off = Button("关闭", right - action, top + 2 * step, action, buttonHeight);
            circleAngle = Label("加粗角度", left, top + 3 * step);
            arcAngle = Label("圆弧角度", left, top + 3 * step);
            AngleTrack = OpacityTrack.Offset(0, step * 2);
            color = Label("线条颜色", left, top + 4 * step);
            swatch = new F5Rect(column + 4, top + 4 * step - 12, 24, 24);
            EditColor = Button("调色", right - action, top + 4 * step, action, buttonHeight);
            return true;
        }

        private Part Hit(Vector2 point)
        {
            float x = point.X, y = point.Y;
            if (CloseButton.Rect.Contains(x, y)) return Part.Close;
            if (!controls.CanEditGrappleRange) return Part.None;
            var current = controls.GrappleRange;
            if (Circle.Rect.Contains(x, y)) return Part.Circle;
            if (Arc.Rect.Contains(x, y)) return Part.Arc;
            if (OpacityTrack.Contains(x, y)) return Part.Opacity;
            if (!current.ArcOnly && On.Rect.Contains(x, y)) return Part.On;
            if (!current.ArcOnly && Off.Rect.Contains(x, y)) return Part.Off;
            if (current.EmphasisActive && AngleTrack.Contains(x, y)) return Part.Angle;
            return EditColor.Rect.Contains(x, y) ? Part.ColorPage : Part.None;
        }

        public void Process(bool active, bool focused, bool geometryCurrent, Vector2 point,
            bool left, bool right, bool newLeft, bool newRight, bool dismiss, int wheel)
        {
            pointer = point; ConsumeWheel = false;
            if (!active || !focused) { if (Visible) Close(); }
            else if (Visible)
            {
                bool inside = Contains(point), captured = Captured;
                if (newLeft) leftTail = true;
                if (newRight && (inside || captured || newLeft || !geometryCurrent)) rightTail = true;
                ConsumeWheel = wheel != 0 && (inside || captured || newLeft || !geometryCurrent);
                // In the editor, Escape first abandons HEX or the active
                // gesture. F5 and a fresh outside press dismiss both pages.
                bool editorEscape = inColor && input.Hotkeys.IsNew((int)Keys.Escape);
                if (dismiss && !editorEscape || geometryCurrent && newLeft && !inside && !captured) Close();
                else if (!geometryCurrent || ConsumeWheel || newRight && rightTail) CancelPress();
                else if (inColor) ProcessColor(point);
                else
                {
                    if (newLeft) pressed = inside && !right ? Hit(point) : Part.None;
                    if (pressed == Part.Opacity || pressed == Part.Angle) Drag(point.X, !left);
                    else if (!left && leftTail && pressed != Part.None && pressed == Hit(point)) Execute(pressed);
                }
            }
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            if (!focused) return;
            if (!left) { leftTail = false; pressed = Part.None; }
            if (!right) rightTail = false;
        }

        private void Drag(float x, bool release)
        {
            var current = controls.GrappleRange;
            bool angle = pressed == Part.Angle;
            if (!controls.CanEditGrappleRange || angle && !current.EmphasisActive) { CancelPress(); return; }
            var track = angle ? AngleTrack : OpacityTrack;
            int min = angle ? GrappleRangeOptions.MinAngle : GrappleRangeOptions.MinOpacity;
            int max = angle ? GrappleRangeOptions.MaxAngle : GrappleRangeOptions.MaxOpacity;
            int value = min + (int)Math.Round(Math.Max(0, Math.Min(1, (x - track.X) / track.Width)) * (max - min));
            if (release)
            {
                Preview(null);
                if (value != (angle ? current.Angle : current.Opacity))
                    controls.SetGrappleRange(angle ? current.WithAngle(value) : current.WithOpacity(value));
            }
            else if (value != (angle ? preview?.Angle : preview?.Opacity))
                Preview(angle ? current.WithAngle(value) : current.WithOpacity(value));
        }

        private void Execute(Part action)
        {
            var current = controls.GrappleRange;
            if (action == Part.Close) Close();
            else if (action == Part.ColorPage)
            {
                inColor = true;
                ColorPage.OpenColorPage("抓钩射程预览 · 线条颜色", Page, current.Rgb, GrappleRangeOptions.DefaultRgb,
                    rgb => controls.SetGrappleRange(controls.GrappleRange.WithRgb(rgb)), () => controls.CanEditGrappleRange, () => inColor = false);
            }
            else if (action == Part.Arc || action == Part.Circle)
            {
                if (current.ArcOnly != (action == Part.Arc)) controls.SetGrappleRange(current.WithArcOnly(action == Part.Arc));
            }
            else if (current.Emphasize != (action == Part.On)) controls.SetGrappleRange(current.WithEmphasize(action == Part.On));
        }

        private void ProcessColor(Vector2 point)
        {
            ColorPage.Process(true, Page, point.X, point.Y, true);
            if (!ColorPage.Visible)
            {
                // Back already switched pages. The X must close the parent.
                if (inColor) Close();
                return;
            }
            if (ColorPage.ActiveSlider < 0) Preview(null);
            else if (preview?.Rgb != ColorPage.Editor.Rgb)
                Preview(controls.GrappleRange.WithRgb(ColorPage.Editor.Rgb));
        }

        internal void Draw(SpriteBatch batch, Texture2D pixel, Texture2D skinTexture, Texture2D button,
            DynamicSpriteFont face, F5Renderer renderer)
        {
            if (!Visible || !ready) return;
            if (inColor) { renderer.DrawStylePopup(ColorPage); return; }
            bool enabled = controls.CanEditGrappleRange;
            bool arc = shown.ArcOnly, angle = enabled && shown.EmphasisActive;
            var hover = Hit(pointer);
            UiSurface.Panel(batch, pixel, Panel, skinTexture, Color.White, true);
            F5ControlRenderer.Text(batch, face, heading, Color.White);
            F5ControlRenderer.Text(batch, face, mode, Color.White);
            F5ControlRenderer.Text(batch, face, arc ? arcOpacity : circleOpacity, Color.White);
            F5ControlRenderer.Text(batch, face, opacityValue, enabled ? Color.SkyBlue : Color.Gray);
            F5ControlRenderer.Text(batch, face, emphasis, arc ? Color.Gray : Color.White);
            if (arc) F5ControlRenderer.Text(batch, face, forced, Color.LightGray);
            F5ControlRenderer.Text(batch, face, arc ? arcAngle : circleAngle, angle ? Color.White : Color.Gray);
            F5ControlRenderer.Text(batch, face, angleValue, angle ? Color.SkyBlue : Color.Gray);
            F5ControlRenderer.Text(batch, face, color, Color.White);
            F5ControlRenderer.Text(batch, face, hex, Color.White);
            Fill(batch, pixel, swatch, new Color((shown.Rgb >> 16) & 255, (shown.Rgb >> 8) & 255, shown.Rgb & 255));
            Track(batch, pixel, OpacityTrack, shown.Opacity, GrappleRangeOptions.MinOpacity, GrappleRangeOptions.MaxOpacity, enabled);
            Track(batch, pixel, AngleTrack, shown.Angle, GrappleRangeOptions.MinAngle, GrappleRangeOptions.MaxAngle, angle);
            DrawButton(CloseButton, Part.Close, true, null);
            DrawButton(Circle, Part.Circle, enabled, arc ? null : (Color?)Color.LightGreen);
            DrawButton(Arc, Part.Arc, enabled, arc ? (Color?)Color.LightGreen : null);
            DrawButton(On, Part.On, enabled && !arc, !arc && shown.Emphasize ? (Color?)Color.LightGreen : null);
            DrawButton(Off, Part.Off, enabled && !arc, !arc && !shown.Emphasize ? (Color?)Color.IndianRed : null);
            DrawButton(EditColor, Part.ColorPage, enabled, null);

            void DrawButton(F5Element cell, Part action, bool canUse, Color? selected)
                => F5ControlRenderer.Button(batch, pixel, button, face, cell, hover == action, canUse, selected,
                    subduedWhenDisabled: true, pressed: pressed == action && hover == action, transform: matrix);
        }

        private static void Track(SpriteBatch batch, Texture2D pixel, F5Rect rect, int value, int min, int max, bool enabled)
        {
            float progress = rect.Width * (value - min) / (max - min);
            float y = Middle(rect);
            Fill(batch, pixel, new F5Rect(rect.X, y - 1, rect.Width, 2), Color.Gray);
            if (enabled && progress > 0) Fill(batch, pixel, new F5Rect(rect.X, y - 1, progress, 2), Color.SkyBlue);
            Fill(batch, pixel, new F5Rect(rect.X + progress - 3, y - 7, 6, 14), enabled ? Color.SkyBlue : Color.Gray);
        }

        private static void Fill(SpriteBatch batch, Texture2D pixel, F5Rect rect, Color color)
            => batch.Draw(pixel, new Vector2(rect.X, rect.Y), new Rectangle(0, 0, 1, 1), color, 0, Vector2.Zero,
                new Vector2(rect.Width, rect.Height), SpriteEffects.None, 0);
    }
}
