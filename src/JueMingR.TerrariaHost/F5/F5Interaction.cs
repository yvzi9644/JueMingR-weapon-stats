using System;
using System.Diagnostics;
using JueMingR.Platform.Settings;

namespace JueMingR.TerrariaHost.F5
{
    internal struct F5Input
    {
        internal float Width, Height, Scale, X, Y;
        internal bool Active, Focused, F5, CloseMenu, Left, Right;
        internal int Wheel;
        internal bool PageWheelHandled;
        internal bool BlockPointer;
        internal F5Element SecondaryEntry;
    }

    internal sealed class F5Interaction
    {
        private bool previousF5, previousLeft, previousRight, leftTail, rightTail, active;
        private int capture; // 1: title, 2: scrollbar; never a second hover-ownership flag.
        private float grabX, grabY, windowWidth, windowHeight;
        private float dragWidth, dragHeight, dragScale;
        private int dragStartX, dragStartY;
        // These are a display projection and one pending UI command. Settings
        // owns the preference; viewport clamping must never become a command.
        private WindowPosition positionProjection, positionToSave;
        private F5Element armed;
        internal void CancelObservationTogglePress()
        {
            if (armed != null && (armed.Command == F5Command.ObservationDummy || armed.Command == F5Command.ObservationCritters || armed.Command == F5Command.ObservationMarker ||
                armed.Command == F5Command.ObservationAimLock)) armed = null;
        }
        private int armedGeneration;
        private int scrollGeneration;
        private float scrollContentHeight;
        private bool titleSequence;
        private long physicalClick, titlePressedAt;
        private float titlePressX, titlePressY, titleX, titleY, titleScroll;
        private int titleGeneration;
        internal Func<long> TitleMilliseconds { get; set; } = () => (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
        internal Action TitleGestureCancelled { get; set; }
        internal long TitleClickMilliseconds { get; private set; }
        internal long TitleClickIdentity { get; private set; }
        internal readonly F5Layout Layout = new F5Layout();
        internal bool Visible { get; private set; }
        internal bool Ready { get; set; }
        internal Action<int> PageEntered { get; set; }
        internal void RestoreVisible()
        {
            if (!Ready || Visible) return;
            Visible = true;
            PageEntered?.Invoke(Page);
        }
        internal Func<int, bool> BeforeLeave { get; set; }
        internal int Page { get; private set; } = 5;
        internal float X { get; private set; }
        internal float Y { get; private set; }
        internal float Scroll { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal F5Command Command { get; private set; }
        internal F5Element ClickedHotkey { get; private set; }
        internal F5Element ClickedControl { get; private set; }
        internal bool PointerBlocked { get; private set; }
        internal float PointerX { get; private set; }
        internal float PointerY { get; private set; }
        internal bool DraggingScroll { get { return capture == 2; } }
        internal bool CanShowHint { get { return OwnsPointer && !PointerBlocked && capture == 0 && !leftTail && !rightTail; } }
        internal bool OwnsPointer
        {
            get { return Ready && Visible && active &&
                (capture != 0 || new F5Rect(X, Y, windowWidth, windowHeight).Contains(PointerX, PointerY)); }
        }
        // Early claim reads current coordinates without advancing UI edges.
        // Use the same projection, clamping and integer origin as Update.
        internal bool OwnsCurrentPointer(float width, float height, float scale, float px, float py)
        {
            if (!Ready || !Visible) return leftTail || rightTail;
            if (capture != 0 || leftTail || rightTail) return true;
            if (!Finite(width) || !Finite(height) || !Finite(scale) || scale <= 0 || !Finite(px) || !Finite(py)) return true;
            F5Size size = F5Layout.WindowSize(width, height, scale);
            float x = positionProjection == null ? (width / scale - size.Width) / 2 : positionProjection.X;
            float y = positionProjection == null ? (height / scale - size.Height) / 2 : positionProjection.Y;
            x = (float)Math.Floor(Clamp(x, 12, width / scale - size.Width - 12));
            y = (float)Math.Floor(Clamp(y, 12, height / scale - size.Height - 12));
            return new F5Rect(x, y, size.Width, size.Height).Contains(px, py);
        }

        internal void Update(F5Input input)
        {
            Command = F5Command.None;
            ClickedHotkey = null;
            ClickedControl = null; PointerBlocked = input.BlockPointer;
            // If validation throws, the shell must still consume buttons owned
            // by an earlier sample while it closes the failed local UI.
            ConsumeLeft = leftTail; ConsumeRight = rightTail; ConsumeWheel = false;
            PointerX = input.X; PointerY = input.Y;
            active = input.Active && input.Focused;
            if (!active || !Ready)
            {
                if (!input.Focused) CancelForFocusLoss(); else Close();
                // A focus-loss release is synthesized by Terraria. Only a focused
                // physical release can retire a press that started in this window.
                ConsumeLeft = leftTail; ConsumeRight = rightTail;
                if (input.Focused) { if (!input.Left) leftTail = false; if (!input.Right) rightTail = false; }
                previousLeft = input.Focused ? input.Left : true;
                previousRight = input.Focused ? input.Right : true;
                previousF5 = input.Focused ? input.F5 : true;
                return;
            }
            if (!Finite(input.Width) || !Finite(input.Height) || !Finite(input.X) || !Finite(input.Y))
                throw new InvalidOperationException("F5 input coordinates are unavailable.");
            F5Size size = F5Layout.WindowSize(input.Width, input.Height, input.Scale);
            windowWidth = size.Width; windowHeight = size.Height;
            if (capture == 1 && (dragWidth != input.Width || dragHeight != input.Height || dragScale != input.Scale))
            {
                // The grab offset belongs to the old coordinate domain. Finish
                // from its last valid sample before using the new viewport.
                FinishTitleDrag();
                capture = 0;
            }
            if (capture != 1)
            {
                X = positionProjection == null ? (input.Width / input.Scale - size.Width) / 2 : positionProjection.X;
                Y = positionProjection == null ? (input.Height / input.Scale - size.Height) / 2 : positionProjection.Y;
            }
            bool pressed = input.Left && !previousLeft;
            bool released = !input.Left && previousLeft;
            if (input.BlockPointer)
            {
                CancelTitleGesture(); capture=0;
                if(input.SecondaryEntry==null){pressed=released=false;armed=null;}
                else if(armed!=null && !ReferenceEquals(armed,input.SecondaryEntry))armed=null;
            }
            if (pressed) physicalClick++;
            if ((Visible && input.CloseMenu) || (input.F5 && !previousF5))
            {
                if (Visible)
                {
                    if (OwnsPointer)
                    {
                        if (pressed) leftTail = true;
                        if (input.Right && !previousRight) rightTail = true;
                        ConsumeWheel = true;
                    }
                    if (BeforeLeave == null || BeforeLeave(-1)) Close();
                }
                else RestoreVisible();
            }
            previousF5 = input.F5;
            bool layoutReady = Layout.Matches(input.Width, input.Height, input.Scale, Page);
            if (capture == 2 && !layoutReady) capture = 0;
            CancelInvalidScrollCapture();
            if (Visible && capture == 1)
            { X = input.X - grabX; Y = input.Y - grabY; }
            // Terraria's panel helper accepts integer logical origins. Quantize
            // here so the outer painted rectangle and pointer gate agree.
            X = (float)Math.Floor(Clamp(X, 12, input.Width / input.Scale - size.Width - 12));
            Y = (float)Math.Floor(Clamp(Y, 12, input.Height / input.Scale - size.Height - 12));
            // A partial title sequence belongs to one visible hit geometry.
            // Departure during an armed press is sticky; released hover may
            // leave and return without changing the completed-click window.
            if (titleSequence || IsHiddenTitle(armed))
            {
                bool sameContext = Visible && Page == 5 && layoutReady && capture == 0 && !input.BlockPointer &&
                    !input.Right && input.Wheel == 0 && titleGeneration == Layout.Generation && titleX == X && titleY == Y && titleScroll == Scroll;
                if (!sameContext || IsHiddenTitle(armed) && !IsHiddenTitle(HitButton(input.X - X, input.Y - Y))) CancelTitleGesture();
                else if (IsHiddenTitle(armed) && (TitleMilliseconds() - titlePressedAt > 500 ||
                    Math.Abs(input.X - titlePressX) > 4 || Math.Abs(input.Y - titlePressY) > 4)) CancelTitleGesture();
            }
            if (OwnsPointer)
            {
                // A world press crossing the window never starts a UI tail.
                if (pressed) leftTail = true;
                if (input.Right && !previousRight) rightTail = true;
                ConsumeWheel = true;
                if (layoutReady)
                {
                    float localX = input.X - X, localY = input.Y - Y;
                    if (pressed)
                    {
                        armed = null;
                        if (input.BlockPointer)
                        { armed=input.SecondaryEntry;armedGeneration=Layout.Generation; }
                        else if (Layout.Title.Contains(localX, localY) && !Layout.ThemePill.Contains(localX, localY))
                        {
                            CancelTitleGesture();
                            capture = 1; grabX = localX; grabY = localY;
                            dragStartX = (int)X; dragStartY = (int)Y;
                            dragWidth = input.Width; dragHeight = input.Height; dragScale = input.Scale;
                        }
                        else if (Layout.ScrollTrack.Contains(localX, localY) && Layout.MaxScroll > 0)
                        {
                            CancelTitleGesture();
                            capture = 2;
                            scrollGeneration = Layout.Generation; scrollContentHeight = Layout.ContentHeight;
                            F5Rect thumb = Layout.ScrollThumb(Scroll);
                            grabY = thumb.Contains(localX, localY) ? localY - thumb.Y : thumb.Height / 2;
                        }
                        else
                        {
                            for (int i = 0; i < F5Layout.Pages.Length; i++)
                                if (Layout.Navigation(i).Contains(localX, localY))
                                {
                                    if (i != Page && (BeforeLeave == null || BeforeLeave(i))) Navigate(i);
                                    layoutReady = false; break;
                                }
                            if (layoutReady)
                            {
                                armed = HitButton(localX, localY); armedGeneration = Layout.Generation;
                                if (IsHiddenTitle(armed))
                                {
                                    if (input.Right) CancelTitleGesture();
                                    else { titlePressedAt = TitleMilliseconds(); titlePressX = input.X; titlePressY = input.Y; RememberTitleContext(); }
                                }
                                else CancelTitleGesture();
                            }
                        }
                    }
                    if (capture == 2 && input.Left)
                    {
                        F5Rect thumb = Layout.ScrollThumb(Scroll);
                        float travel = Layout.ScrollTrack.Height - thumb.Height;
                        Scroll = travel <= 0 ? 0 : Clamp((localY - Layout.ScrollTrack.Y - grabY) / travel, 0, 1) * Layout.MaxScroll;
                    }
                    if (!input.BlockPointer && input.Wheel != 0 && !input.PageWheelHandled && capture == 0 && layoutReady)
                    { Scroll = Clamp(Scroll - input.Wheel / 120f * 40, 0, Layout.MaxScroll); armed = null; }
                    // A click must release on the same element in the same layout generation.
                    if (released && capture == 0 && layoutReady && armed != null &&
                        armedGeneration == Layout.Generation && ReferenceEquals(armed, HitButton(localX, localY)))
                    {
                        Command = armed.Command; ClickedControl = armed; if (armed.HotkeyTarget != null) ClickedHotkey = armed;
                        if (IsHiddenTitle(armed))
                        { TitleClickMilliseconds = TitleMilliseconds(); TitleClickIdentity = physicalClick; titleSequence = true; RememberTitleContext(); }
                    }
                }
            }
            // Consume the release sample before retiring its tail, including after window closure.
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            if (!input.Left) { FinishTitleDrag(); leftTail = false; capture = 0; armed = null; }
            if (!input.Right) rightTail = false;
            previousLeft = input.Left;
            previousRight = input.Right;
        }

        private static bool IsHiddenTitle(F5Element element)
        { return element != null && element.Kind == F5ElementKind.AboutHeading && element.Command == F5Command.AboutRevealHidden; }
        private void RememberTitleContext()
        { titleGeneration = Layout.Generation; titleX = X; titleY = Y; titleScroll = Scroll; }
        private void CancelTitleGesture()
        {
            if (!titleSequence && !IsHiddenTitle(armed)) return;
            titleSequence = false;
            if (IsHiddenTitle(armed)) armed = null;
            TitleGestureCancelled?.Invoke();
        }

        private void CancelInvalidScrollCapture()
        {
            // A grab belongs to one thumb geometry. Retire that capture after
            // content/font/page changes, retaining the physical release tail.
            if (capture == 2 && (scrollGeneration != Layout.Generation || scrollContentHeight != Layout.ContentHeight || Layout.MaxScroll <= 0))
            { capture = 0; armed = null; }
        }
        internal void ClampScroll() { CancelInvalidScrollCapture(); Scroll = Clamp(Scroll, 0, Layout.MaxScroll); }
        internal void ScrollTo(float value) { float next = Clamp(value, 0, Layout.MaxScroll); if (next != Scroll) CancelTitleGesture(); Scroll = next; }
        internal void Navigate(int page)
        {
            if (page < 0 || page >= F5Layout.Pages.Length) return;
            bool changed = page != Page;
            if (changed) CancelTitleGesture();
            Page = page; Scroll = 0;
            // Map and note saves can finish navigation outside Update.
            // Notify only on actual visible entry, never on a pending request.
            if (changed && Visible) PageEntered?.Invoke(Page);
        }

        internal F5Element HitButton(float localX, float localY)
        {
            // Clip in window coordinates first, then invert the renderer's page scroll offset.
            if (!Layout.Viewport.Contains(localX, localY)) return null;
            float x = localX - Layout.Viewport.X, y = localY - Layout.Viewport.Y + Scroll;
            for (int i = 0; i < Layout.Elements.Count; i++)
            {
                F5Element element = Layout.Elements[i];
                // Only the dedicated About heading joins existing buttons/keys.
                if ((element.Kind == F5ElementKind.Button || element.HotkeyTarget != null || IsHiddenTitle(element)) && element.Rect.Contains(x, y)) return element;
            }
            return null;
        }

        internal void RestorePosition(WindowPosition position) { positionProjection = position; }
        internal WindowPosition TakePositionToSave()
        { WindowPosition result = positionToSave; positionToSave = null; return result; }

        private void FinishTitleDrag()
        {
            if (capture != 1 || ((int)X == dragStartX && (int)Y == dragStartY)) return;
            positionToSave = new WindowPosition((int)X, (int)Y);
            positionProjection = positionToSave;
        }

        internal void Close()
        {
            // Close/session exit may carry synthesized input. Submit
            // the last accepted position before cancelling, never that sample.
            FinishTitleDrag();
            CancelTitleGesture();
            Visible = false; capture = 0; armed = null; Command = F5Command.None;
        }
        internal void CancelControlCapture()
        {
            // An overlay handoff retires controls, not the visible page or its
            // physical gesture. Preserve the last accepted drag position just
            // like a normal close; never synthesize another pointer sample.
            FinishTitleDrag(); CancelTitleGesture();
            capture = 0; armed = null; Command = F5Command.None; ClickedControl = null; ClickedHotkey = null;
        }
        internal void RetireFailedInput()
        {
            // HostInputState retains the physical gesture across cleanup. The
            // next trusted F5 pulse must not inherit a previous logical toggle.
            Close();
            leftTail=rightTail=ConsumeLeft=ConsumeRight=ConsumeWheel=false;
            previousF5=false; previousLeft=true;
            ClickedControl=null; ClickedHotkey=null;
        }
        internal void CancelForFocusLoss()
        {
            // An interrupted gesture has no release command. Keep the last
            // accepted preference, not the uncommitted drag projection.
            if (capture == 1) { X = dragStartX; Y = dragStartY; }
            CancelTitleGesture();
            Visible = false; capture = 0; armed = null; Command = F5Command.None;
            previousLeft = previousF5 = true;
        }
        private static float Clamp(float value, float minimum, float maximum)
        { return Math.Max(minimum, Math.Min(maximum, value)); }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
