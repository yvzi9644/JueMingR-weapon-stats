using System;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    // The shell owns mutual exclusion and the parent projection. Each popup
    // keeps its own button/slider gestures until a trusted physical release.
    internal interface IAnchoredConfigurationPopup
    {
        bool Visible { get; }
        bool Captured { get; }
        bool OwnsPointer { get; }
        bool ConsumeLeft { get; }
        bool ConsumeRight { get; }
        bool ConsumeWheel { get; }
        bool Contains(Vector2 point);
        void Close();
        bool Matches(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity, int skinGeneration, int layoutGeneration);
        void Prepare(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity, int skinGeneration, int layoutGeneration);
        void Process(bool active, bool focused, bool geometryCurrent, Vector2 point,
            bool left, bool right, bool newLeft, bool newRight, bool dismiss, int wheel);
    }
    internal sealed class SmartFallConfigurationPopup : IAnchoredConfigurationPopup
    {
        private const string TitleText = "智能防摔设置";
        private const float TextScale = .70f, TitleScale = .75f;
        private const float Inset = 8, ColumnGap = 8, RowGap = 4, ScrollGutter = 6, CloseSize = 30;
        private const int NoTarget = -1;
        internal const int CloseTarget = -2;
        private readonly MovementControls controls;
        private readonly Func<string, float, F5Size> measure;
        private readonly F5Size[] sizes = new F5Size[MovementControls.CapabilityNames.Length];
        private readonly F5Element[] cells = new F5Element[MovementControls.CapabilityNames.Length];
        private F5Size titleSize;
        private F5Rect anchor;
        private Vector2 screen, pointer;
        private object font;
        private int skin, sourceGeneration, visibleRows, pressed = NoTarget;
        private float cellWidth, cellHeight;
        private bool ready, leftTail, rightTail;

        internal SmartFallConfigurationPopup(MovementControls controls, Func<string, float, F5Size> measure)
        { this.controls = controls; this.measure = measure; }

        public bool Visible => controls.ConfigurationExpanded;
        public bool Captured => leftTail || rightTail;
        public bool OwnsPointer => Captured || ConsumeLeft || ConsumeRight || ConsumeWheel || Contains(pointer);
        public bool ConsumeLeft { get; private set; }
        public bool ConsumeRight { get; private set; }
        public bool ConsumeWheel { get; private set; }
        internal bool Enabled => controls.CanEditProtection;
        internal bool IsAllowed(int index) => controls.Protection.Allows(index);
        internal F5Rect Panel { get; private set; }
        internal F5Rect View { get; private set; }
        internal F5Rect CloseRect { get; private set; }
        internal F5Element Title { get; private set; }
        internal Matrix Transform { get; private set; }
        internal int Columns { get; private set; }
        internal int Scroll { get; private set; }
        internal int Maximum { get; private set; }
        internal int FirstCell => Scroll * Columns;
        internal int EndCell => Math.Min(cells.Length, (Scroll + visibleRows) * Columns);
        internal float CellOffsetY => View.Y - Scroll * (cellHeight + RowGap);
        internal int Hovered => Hit(pointer);
        internal int Pressed => pressed;
        internal F5Element Cell(int index) => cells[index];
        internal F5Rect CellRect(int index) => cells[index].Rect.Offset(View.X, CellOffsetY);
        public bool Contains(Vector2 point) => Visible && ready && Panel.Contains(point.X, point.Y);

        public void Close()
        {
            controls.CloseConfiguration();
            ready = false;
            pressed = NoTarget;
            Scroll = 0;
            // Closing retires the target, not either physical button's tail.
            // Only Process can return it on a trusted release sample.
        }

        public bool Matches(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity,
            int skinGeneration, int layoutGeneration) => ready && F5PopupPlacement.SameAnchor(anchor, target) &&
            Transform == transform && screen == physical && ReferenceEquals(font, fontIdentity) &&
            skin == skinGeneration && sourceGeneration == layoutGeneration;

        public void Prepare(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity,
            int skinGeneration, int layoutGeneration)
        {
            if (!Visible || Matches(target, transform, physical, fontIdentity, skinGeneration, layoutGeneration)) return;
            if (target.Width <= 0 || transform.M11 <= 0 || transform.M22 <= 0) { Close(); return; }

            pressed = NoTarget;
            bool fontChanged = cells[0] == null || !ReferenceEquals(font, fontIdentity);
            if (fontChanged)
            {
                titleSize = measure(TitleText, TitleScale);
                float longest = 0, tallest = 0;
                for (int i = 0; i < sizes.Length; i++)
                {
                    var size = sizes[i] = measure(MovementControls.CapabilityNames[i], TextScale);
                    longest = Math.Max(longest, size.Width);
                    tallest = Math.Max(tallest, size.Height);
                }
                // Preserve the two-column hit targets. The extra height fits
                // the outlined text and the two device rows at minimum scale.
                cellWidth = (float)Math.Ceiling(Math.Max(30, longest + 36));
                cellHeight = (float)Math.Ceiling(Math.Max(30, tallest + 12));
            }

            float logicalWidth = physical.X / transform.M11, logicalHeight = physical.Y / transform.M22;
            float header = (float)Math.Ceiling(Math.Max(40, titleSize.Height + 12));
            float headerWidth = titleSize.Width + 58, rowStep = cellHeight + RowGap;
            float twoColumns = Math.Max(headerWidth, 2 * cellWidth + ColumnGap + 2 * Inset + ScrollGutter);
            // Prefer two complete cells. At a genuinely narrower width, keep
            // readable full labels in one column rather than clipping/shrinking.
            int columns = twoColumns <= logicalWidth ? 2 : 1;
            float width = columns == 2 ? twoColumns : Math.Max(headerWidth, cellWidth + 2 * Inset + ScrollGutter);
            float minimumHeight = header + cellHeight + Inset;
            if (width > logicalWidth || minimumHeight > logicalHeight) { Close(); return; }

            int totalRows = (cells.Length + columns - 1) / columns;
            float availableHeight = Math.Max(minimumHeight, logicalHeight - 24);
            visibleRows = Math.Min(totalRows, (int)((availableHeight - minimumHeight) / rowStep) + 1);
            Maximum = totalRows - visibleRows;
            Scroll = Math.Min(Scroll, Maximum);
            float bodyHeight = visibleRows * rowStep - RowGap;
            Panel = F5PopupPlacement.Place(target, width, header + bodyHeight + Inset, logicalWidth, logicalHeight);
            CloseRect = new F5Rect(Panel.Right - Inset - CloseSize, Panel.Y + (header - CloseSize) / 2, CloseSize, CloseSize);
            Title = new F5Element(F5ElementKind.Text,
                new F5Rect(Panel.X + Inset, Panel.Y + (header - titleSize.Height) / 2, titleSize.Width, titleSize.Height),
                TitleText, titleSize, TitleScale, F5Command.None);
            float gridWidth = columns * cellWidth + (columns - 1) * ColumnGap;
            float left = Panel.X + (width - gridWidth - (Maximum > 0 ? ScrollGutter : 0)) / 2;
            View = new F5Rect(left, Panel.Y + header, gridWidth, bodyHeight);

            // Cache the full virtual grid in body-local coordinates. Drawing,
            // hit testing and the hint share one projection of whole rows.
            // Scrolling changes only the first row and origin, not these cells.
            if (fontChanged || Columns != columns)
                for (int i = 0; i < cells.Length; i++)
                    cells[i] = new F5Element(F5ElementKind.Button,
                        new F5Rect(i % columns * (cellWidth + ColumnGap), i / columns * rowStep, cellWidth, cellHeight),
                        MovementControls.CapabilityNames[i], sizes[i], TextScale, F5Command.None);
            Columns = columns;
            anchor = target; Transform = transform; screen = physical; font = fontIdentity;
            skin = skinGeneration; sourceGeneration = layoutGeneration;
            ready = true;
        }

        private int Hit(Vector2 point)
        {
            if (!Contains(point)) return NoTarget;
            if (CloseRect.Contains(point.X, point.Y)) return CloseTarget;
            if (View.Contains(point.X, point.Y))
                for (int i = FirstCell; i < EndCell; i++)
                    if (CellRect(i).Contains(point.X, point.Y)) return i;
            return NoTarget;
        }

        internal string Hint(Vector2 point, out F5Rect target)
        {
            target = default(F5Rect);
            if (Captured || ConsumeLeft || ConsumeRight || Hit(point) != cells.Length - 1) return null;
            target = CellRect(cells.Length - 1);
            return MovementControls.CobwebHint;
        }

        public void Process(bool active, bool focused, bool geometryCurrent, Vector2 point,
            bool left, bool right, bool newLeft, bool newRight, bool dismiss, int wheel)
        {
            pointer = point;
            ConsumeWheel = false;
            if (!active || !focused) Close();
            else if (Visible)
            {
                bool inside = Contains(point), alreadyCaptured = Captured;
                // A fresh left edge outside dismisses; do not give that same
                // press to the parent or the world. A stale geometry sample
                // cannot dispatch either at the old or not-yet-laid-out target.
                if (newLeft) leftTail = true;
                if (newRight && (inside || alreadyCaptured || newLeft || !geometryCurrent)) rightTail = true;
                ConsumeWheel = wheel != 0 && (inside || alreadyCaptured || newLeft || !geometryCurrent);
                if (dismiss || geometryCurrent && newLeft && !inside && !alreadyCaptured) Close();
                else if (!geometryCurrent || ConsumeWheel || newRight && rightTail)
                {
                    // Wheel and release may share a sample, including a wheel
                    // at an already-clamped edge. Retire the press first.
                    pressed = NoTarget;
                    if (geometryCurrent && inside && ConsumeWheel)
                        Scroll = Math.Max(0, Math.Min(Maximum, Scroll - Math.Sign(wheel)));
                }
                else if (newLeft) pressed = inside && !right ? Hit(point) : NoTarget;
                else if (!left && leftTail && pressed != NoTarget && pressed == Hit(point))
                {
                    if (pressed == CloseTarget) Close();
                    else controls.ToggleProtection(pressed);
                }
            }

            ConsumeLeft = leftTail;
            ConsumeRight = rightTail;
            if (!focused) return;
            if (!left) { leftTail = false; pressed = NoTarget; }
            if (!right) rightTail = false;
        }
    }
}
