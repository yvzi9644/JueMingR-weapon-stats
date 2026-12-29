using System;
using System.Collections.Generic;
using JueMingR.Features.Notes;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Notes
{
    internal sealed class NotesPin
    {
        internal Note Note;
        internal F5Rect Rect, Body, Footer, Drag, Less, More, Close;
        internal NotesTextLayout Layout;
        internal object Font;
        internal float Scroll, Scale = 1.2f, LineHeight = 36, ToolbarHeight = NotesRenderer.MinimumControlSize, ToolWidth = NotesRenderer.MinimumControlSize, DragWidth = 64;
        internal int Anchor = -1, Geometry;
        internal float AnchorFraction;
        internal object FooterFont;
        internal float FooterWidth, FooterHeight = NotesRenderer.MinimumControlSize;
    }
    internal sealed class NotesPins
    {
        internal const int Width = 280, Height = 304;
        private const string LessHint = "背景更透明", MoreHint = "背景更不透明", CloseHint = "取消悬挂";
        private const string ReadingHint = "滚轮上下阅读；Shift+滚轮调整阅读区域，Ctrl+滚轮调整字号。";
        private const string ErrorHint = "保存异常；到 F5 笔记页查看";
        private static readonly string[] FooterHints = { LessHint, MoreHint, CloseHint, ReadingHint };
        private readonly NotesWorkspace workspace;
        private readonly NotesRenderer renderer;
        private readonly Func<NotesAction, bool> request;
        private readonly Dictionary<string, NotesPin> states = new Dictionary<string, NotesPin>();
        private readonly List<NotesPin> pins = new List<NotesPin>();
        private NotesPin hover, drag, pendingDrop, armedPin;
        private string armed;
        private int armedGeometry;
        private bool previousLeft, leftTail, rightTail;
        private float grabX, grabY, dragWidth, dragHeight, dragStartX, dragStartY;
        private int layoutCursor;
        private NotesTextLayout hintLayout;
        private string hintText;
        private object hintFont;
        private float hintWidth;
        internal bool OwnsPointer { get; private set; }
        // Capture/tails are physical ownership; hover belongs to a fresh point.
        internal bool CapturesPointer { get { return drag != null || leftTail || rightTail; } }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool HasPins { get { return pins.Count != 0; } }
        internal bool PendingLayout { get { foreach (NotesPin pin in pins) if (!pin.Layout.Complete) return true; return false; } }
        internal IReadOnlyList<NotesPin> Pins { get { return pins; } }
        internal NotesPins(NotesWorkspace workspace, NotesRenderer renderer, Func<NotesAction, bool> request)
        { this.workspace = workspace; this.renderer = renderer; this.request = request; }
        internal bool TryPlaceNew(F5Rect window, Vector2 inset, Vector2 screen, out F5Rect position)
        {
            position = default(F5Rect);
            var measure = new NotesPin();
            if (!TrySize(measure, NoteReading.Default, screen.X, screen.Y, out float w, out float h)) return false;
            int maxX = (int)(screen.X - w), maxY = (int)(screen.Y - h);
            int right = (int)Math.Ceiling(window.Right + inset.X), left = (int)Math.Floor(window.X - inset.X - w);
            int start = Math.Max(0, Math.Min(maxY, (int)(window.Y + inset.Y)));
            // A receipt or resize can precede the next Prepare. Project the saved
            // positions with the current reading sizes, without reflowing bodies
            // or moving any existing note. Only an explicit pin runs this search.
            var occupied = new List<F5Rect> { window };
            foreach (var note in workspace.Feature.Saved.Notes)
                if (note.Pinned && TrySize(measure, workspace.Feature.ReadingFor(note), screen.X, screen.Y, out float width, out float height))
                    occupied.Add(Place(note.X, note.Y, width, height, screen.X, screen.Y));
            occupied.Sort((a, b) => a.Y.CompareTo(b.Y));

            // At a fixed X, scan the sorted vertical gaps once. Any free
            // rectangle can slide left to X=0 or a blocker's right edge.
            // Thus at most one extra column per pin, independent of resolution.
            bool Free(int x, out F5Rect result)
            {
                result = default(F5Rect);
                if (x < 0 || x > maxX) return false;
                int y = 0, distance = int.MaxValue;
                foreach (var box in occupied)
                {
                    if (box.Right <= x || box.X >= x + w) continue;
                    int bottom = (int)Math.Floor(box.Y - h);
                    if (y <= bottom)
                    {
                        int candidate = Math.Max(y, Math.Min(start, bottom));
                        if (Math.Abs(candidate - start) < distance)
                        {
                            result = new F5Rect(x, candidate, w, h);
                            distance = Math.Abs(candidate - start);
                        }
                    }
                    y = Math.Max(y, (int)Math.Ceiling(box.Bottom));
                    if (y > maxY) break;
                }
                if (y <= maxY && Math.Abs(Math.Max(start, y) - start) < distance)
                    result = new F5Rect(x, Math.Max(start, y), w, h);
                return result.Width > 0;
            }
            if (Free(right, out position) || Free(left, out position) || Free(maxX, out position) || Free(0, out position)) return true;
            foreach (var box in occupied)
                if (Free((int)Math.Ceiling(box.Right), out position)) return true;

            // Crowded or narrow screen: try both clamped sides at a bounded
            // set of heights. Prefer leaving the existing handles accessible.
            float best = float.MaxValue;
            foreach (int x in new[] { maxX, 0 })
                for (int i = -1; i <= 24; i++)
                {
                    int y = i < 0 ? start : maxY * i / 24;
                    float cost = 0;
                    foreach (var box in occupied)
                    {
                        float dx = Math.Min(x + w, box.Right) - Math.Max(x, box.X);
                        float dy = Math.Min(y + h, box.Bottom) - Math.Max(y, box.Y);
                        if (dx <= 0 || dy <= 0) continue;
                        cost += dx * dy;
                        if (box.X == x && box.Y == y) cost += w * h * (Notebook.MaximumNotes + 1);
                    }
                    if (cost < best) { best = cost; position = new F5Rect(x, y, w, h); }
                }
            return true;
        }

        private bool TrySize(NotesPin pin, NoteReading reading, float width, float height, out float w, out float h)
        {
            pin.ToolbarHeight = renderer.ControlHeight;
            pin.ToolWidth = Math.Max(pin.ToolbarHeight, Math.Max(renderer.ButtonWidth("×"), Math.Max(renderer.ButtonWidth("<"), renderer.ButtonWidth(">"))));
            pin.DragWidth = renderer.ButtonWidth("按住拖动");
            float minimum = Math.Max(pin.DragWidth + 3 * pin.ToolWidth + 20, renderer.ButtonWidth(ErrorHint) + 16);
            w = Math.Min(width, Math.Max(minimum, reading.Width));
            h = 0;
            if (w < minimum) return false;
            PrepareFooter(pin, w - 16);
            float minimumHeight = pin.ToolbarHeight + 24 + pin.FooterHeight + renderer.LineHeight(reading.FontPercent / 100f);
            h = Math.Min(height, Math.Max(minimumHeight, reading.Height));
            return h >= minimumHeight;
        }

        internal void Prepare(float width, float height)
        {
            if (pendingDrop != null && !workspace.Feature.Busy) pendingDrop = null;
            pins.Clear(); var retained = new HashSet<string>();
            foreach (Note note in workspace.Feature.Saved.Notes)
            {
                if (!note.Pinned) continue;
                retained.Add(note.Id); NotesPin pin;
                if (!states.TryGetValue(note.Id, out pin)) { pin = new NotesPin(); states.Add(note.Id, pin); }
                NoteReading reading = workspace.Feature.ReadingFor(note);
                // Stored preference is independent of viewport and current font.
                // Temporary projection never rewrites it, including a tiny screen.
                if (!TrySize(pin, reading, width, height, out float w, out float h)) continue;
                float scale = reading.FontPercent / 100f;
                bool reflow = pin.Layout == null || !ReferenceEquals(pin.Layout.Text, note.Body) || pin.Font != renderer.FontIdentity || pin.Body.Width != w - 16 || pin.Scale != scale;
                if (reflow && pin.Layout != null && pin.Anchor < 0 && ReferenceEquals(pin.Layout.Text, note.Body))
                {
                    int line = Math.Min(pin.Layout.Lines.Count - 1, (int)(pin.Scroll / pin.LineHeight));
                    pin.Anchor = pin.Layout.Lines[line].Start; pin.AnchorFraction = pin.Scroll / pin.LineHeight - line;
                }
                pin.Note = note;
                if (!ReferenceEquals(drag, pin) && !ReferenceEquals(pendingDrop, pin)) SetRect(pin, Place(note.X, note.Y, w, h, width, height));
                else SetRect(pin, pin.Rect);
                if (reflow)
                {
                    pin.Scale = scale; pin.LineHeight = renderer.LineHeight(scale); pin.Font = renderer.FontIdentity;
                    pin.Layout = renderer.Layout(note.Body, pin.Body.Width, scale, note.BodyBoundaries); pin.Geometry++;
                }
                pins.Add(pin);
            }
            for (int i = 0; i < pins.Count; i++)
            {
                NotesPin pin = pins[(layoutCursor + i) % pins.Count]; renderer.Advance(pin.Layout, 1024);
                if (pin.Anchor >= 0 && pin.Layout.CanLocate(pin.Anchor))
                { pin.Scroll = (pin.Layout.LineOf(pin.Anchor) + pin.AnchorFraction) * pin.LineHeight; pin.Anchor = -1; }
                pin.Scroll = ClampScroll(pin, pin.Scroll);
            }
            if (pins.Count != 0) layoutCursor = (layoutCursor + 8) % pins.Count;
            foreach (string id in new List<string>(states.Keys)) if (!retained.Contains(id)) states.Remove(id);
            if (hover != null && !pins.Contains(hover)) hover = null;
        }
        private void PrepareFooter(NotesPin pin, float width)
        {
            if (pin.FooterFont == renderer.FontIdentity && pin.FooterWidth == width) return;
            pin.FooterFont = renderer.FontIdentity; pin.FooterWidth = width;
            // Reserve the tallest fixed hint even when hidden. Hover must not
            // resize the body, change its last scroll position or reflow its text.
            pin.FooterHeight = renderer.ControlHeight;
            foreach (string text in FooterHints)
            {
                NotesTextLayout layout = renderer.Layout(text, width - 8, 0.6f);
                pin.FooterHeight = Math.Max(pin.FooterHeight, layout.Lines.Count * renderer.LineHeight(0.6f) + 8);
            }
        }
        internal void Pointer(float x, float y, bool left, bool right, int wheel, bool active, bool focused, bool windowOwns,
            float width, float height, bool shift = false, bool control = false, bool blockButtons = false)
        {
            ConsumeLeft = leftTail; ConsumeRight = rightTail; ConsumeWheel = false; OwnsPointer = false;
            bool pressed = left && !previousLeft, released = !left && previousLeft;
            // Another UI can own buttons while Notes keeps its existing wheel
            // behavior. Advance physical history, but never arm/release a tool.
            if (blockButtons) { pressed = released = false; armed = null; armedPin = null; CancelDrag(); }
            if (!focused) CancelDrag();
            else if (drag != null && (!active || windowOwns || width != dragWidth || height != dragHeight)) EndDrag();
            hover = null;
            if (active && focused && !windowOwns)
            {
                // One topmost actual visible rectangle owns the complete gesture.
                // Both modifiers, limit hits and drag-wheel still consume it.
                for (int i = pins.Count - 1; i >= 0; i--) if (pins[i].Rect.Contains(x, y)) { hover = pins[i]; break; }
                OwnsPointer = drag != null || hover != null;
                if (OwnsPointer)
                {
                    if (left) leftTail = true; if (right) rightTail = true; ConsumeWheel = true;
                    if (wheel != 0 && hover != null && drag == null)
                    {
                        if (shift != control) workspace.Feature.AdjustReading(hover.Note.Id, shift, Math.Sign(wheel) * Math.Max(1, Math.Abs(wheel / 120)));
                        else if (!shift) { hover.Anchor = -1; hover.Scroll = ClampScroll(hover, hover.Scroll - wheel / 120f * hover.LineHeight * 3); }
                    }
                    if (pressed && hover != null)
                    {
                        armed = Tool(hover, x, y); armedPin = hover; armedGeometry = hover.Geometry;
                        if (armed == "drag" && !workspace.Feature.Busy && workspace.Editor == null)
                        { drag = hover; grabX = x - drag.Rect.X; grabY = y - drag.Rect.Y; dragWidth = width; dragHeight = height;
                            dragStartX = drag.Rect.X; dragStartY = drag.Rect.Y; }
                    }
                    if (drag != null && left) SetRect(drag, Place((int)(x - grabX), (int)(y - grabY), drag.Rect.Width, drag.Rect.Height, width, height));
                    if (released && drag == null && hover != null && ReferenceEquals(armedPin, hover) && armedGeometry == hover.Geometry && armed == Tool(hover, x, y) && !workspace.Feature.Busy)
                    {
                        if (armed == "less") request(new NotesAction(NotesActionKind.Opacity, hover.Note.Id, x: hover.Note.Opacity - 5));
                        else if (armed == "more") request(new NotesAction(NotesActionKind.Opacity, hover.Note.Id, x: hover.Note.Opacity + 5));
                        else if (armed == "close") request(new NotesAction(NotesActionKind.Unpin, hover.Note.Id));
                    }
                }
            }
            if (released) EndDrag();
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            if (focused && !left) { leftTail = false; armed = null; armedPin = null; }
            if (focused && !right) rightTail = false;
            previousLeft = focused ? left : true;
            UpdateHint(x, y);
        }
        private void UpdateHint(float x, float y)
        {
            if (hover == null || renderer == null) return;
            string tool = Tool(hover, x, y);
            string text = tool == "drag" ? "" : tool == "less" ? LessHint :
                tool == "more" ? MoreHint : tool == "close" ? CloseHint : ReadingHint;
            if (text.Length == 0) { hintText = text; hintLayout = null; return; }
            float width = hover.Footer.Width - 8;
            if (hintText == text && hintWidth == width && hintFont == renderer.FontIdentity) return;
            hintText = text; hintWidth = width; hintFont = renderer.FontIdentity;
            hintLayout = renderer.Layout(text, width, 0.6f);
        }
        internal void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = ConsumeWheel = false;
        }
        internal void Suspend(bool focusLost = false)
        { if (focusLost) { CancelDrag(); previousLeft = true; } else EndDrag(); OwnsPointer = false; hover = null; armed = null; armedPin = null; }
        private void CancelDrag()
        {
            if (drag != null) { SetRect(drag, new F5Rect(dragStartX, dragStartY, drag.Rect.Width, drag.Rect.Height)); drag = null; }
            armed = null; armedPin = null;
        }
        private void EndDrag()
        {
            if (drag == null) return;
            NotesPin ended = drag; drag = null; pendingDrop = ended;
            if (!request(new NotesAction(NotesActionKind.Position, ended.Note.Id, x: (int)ended.Rect.X, y: (int)ended.Rect.Y)))
            {
                pendingDrop = null;
                SetRect(ended, Place(ended.Note.X, ended.Note.Y, ended.Rect.Width, ended.Rect.Height, dragWidth, dragHeight));
            }
        }
        internal void Draw()
        {
            foreach (NotesPin pin in pins)
            {
                bool error = workspace.Error != null || workspace.Feature.NeedsRecovery || workspace.Feature.ReadingError != null;
                if (pin.Note.Opacity != 0) renderer.Panel(pin.Rect, pin.Note.Opacity / 100f);
                renderer.TextView(pin.Layout, pin.Body, pin.Scroll, pin.Scale, pin.LineHeight, Color.White);
                if (ReferenceEquals(pin, hover) || ReferenceEquals(pin, drag))
                {
                    // The fixed control font shares glyph-derived geometry; body
                    // zoom never shrinks it and no hidden outside strip owns input.
                    renderer.Button(pin.Drag, "按住拖动", true);
                    renderer.Button(pin.Less, "<", true); renderer.Button(pin.More, ">", true); renderer.Button(pin.Close, "×", true);
                    if (hintLayout != null && drag == null && !error)
                    {
                        float line = renderer.LineHeight(0.6f);
                        F5Rect hint = pin.Footer;
                        renderer.Panel(hint); renderer.TextView(hintLayout, new F5Rect(hint.X + 4, hint.Y + 4, hint.Width - 8, hint.Height - 8), 0, 0.6f, line, Color.LightGray);
                    }
                }
                if (error) renderer.Button(pin.Footer, ErrorHint, false);
            }
        }
        private static float ClampScroll(NotesPin pin, float value)
        { return Math.Max(0, Math.Min(Math.Max(0, (pin.Layout.Complete ? pin.Layout.Lines.Count : pin.Note.Body.Length) * pin.LineHeight - pin.Body.Height), value)); }
        private static F5Rect Place(int x, int y, float w, float h, float width, float height)
        { return new F5Rect(Math.Max(0, Math.Min(Math.Max(0, width - w), x)), Math.Max(0, Math.Min(Math.Max(0, height - h), y)), w, h); }
        internal static void SetRect(NotesPin pin, F5Rect rect)
        {
            if (!pin.Rect.Equals(rect)) pin.Geometry++;
            pin.Rect = rect; float x = rect.X + 4, y = rect.Y + 4, h = pin.ToolbarHeight, tool = pin.ToolWidth;
            // Only the compact, visible handle owns dragging. The flexible gap
            // before the right-aligned tool group is ordinary window background.
            pin.Drag = new F5Rect(x, y, pin.DragWidth, h);
            pin.Less = new F5Rect(rect.Right - 3 * tool - 12, y, tool, h);
            pin.More = new F5Rect(pin.Less.Right + 4, y, tool, h);
            pin.Close = new F5Rect(pin.More.Right + 4, y, tool, h);
            pin.Footer = new F5Rect(rect.X + 8, rect.Bottom - 8 - pin.FooterHeight, rect.Width - 16, pin.FooterHeight);
            pin.Body = new F5Rect(rect.X + 8, y + h + 8, rect.Width - 16, Math.Max(1, pin.Footer.Y - 4 - (y + h + 8)));
        }
        private static string Tool(NotesPin pin, float x, float y)
        { return pin.Drag.Contains(x, y) ? "drag" : pin.Less.Contains(x, y) ? "less" : pin.More.Contains(x, y) ? "more" : pin.Close.Contains(x, y) ? "close" : null; }
    }
}
