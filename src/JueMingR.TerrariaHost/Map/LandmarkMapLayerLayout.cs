using System;
using JueMingR.Features.Landmarks;
using JueMingR.TerrariaHost.F5;

namespace JueMingR.TerrariaHost.Map
{
    // Physical fullscreen-map pixels. The close-map icon at the bottom left
    // is drawn by vanilla in scaled UI units, unlike both of these bars.
    internal sealed class LandmarkMapLayerLayout
    {
        internal const float Scale = .70f;
        private const float Gap = 8;
        private static readonly string[] Names = { "微光湖", "空岛", "天湖", "四柱" };
        internal readonly F5Element[] Buttons = new F5Element[4];
        private readonly F5Size[] sizes = new F5Size[4];
        internal F5Rect Panel { get; private set; }
        internal float Reserve { get; private set; }
        private float width, height, margin, buttonWidth, buttonHeight;
        private int columns, pressed = -1;
        private object font;
        internal bool Pressed => pressed >= 0;
        internal static string Name(LandmarkBox box)
        {
            if (box.Kind != LandmarkKind.Pillar) return Names[(int)box.Kind];
            switch (box.NpcType)
            {
                case 517: return "日耀柱";
                case 422: return "星旋柱";
                case 507: return "星云柱";
                case 493: return "星尘柱";
                default: return "四柱（预估）";
            }
        }

        internal void Measure(object identity, Func<string, F5Size> measure, int screenWidth, float uiScale)
        {
            if (!ReferenceEquals(font, identity))
            {
                buttonWidth = 56;
                buttonHeight = 32;
                for (int i = 0; i < Names.Length; i++)
                {
                    var size = measure(Names[i]);
                    sizes[i] = new F5Size(size.Width * Scale + 4, size.Height * Scale + 4,
                        size.OffsetX * Scale - 2, size.OffsetY * Scale - 2);
                    buttonWidth = Math.Max(buttonWidth, (float)Math.Ceiling(sizes[i].Width + 24));
                    buttonHeight = Math.Max(buttonHeight, (float)Math.Ceiling(sizes[i].Height + 14));
                }
                font = identity;
                Panel = default(F5Rect);
                Cancel();
            }
            margin = (float)Math.Ceiling(48 * uiScale) + Gap;
            columns = margin + (buttonWidth + 4) * 4 + 24 <= screenWidth ? 4 : 2;
            width = (buttonWidth + 4) * columns + 12;
            height = (buttonHeight + 4) * (4 / columns) + 8;
            Reserve = margin + width + Gap;
        }

        // Preserve the usual centered track if both controls already fit.
        // Otherwise first shift/shrink the track, then stack on narrow views.
        internal static F5Rect FootprintPanel(int screenWidth, int screenHeight, float row, float reserve, float minimum)
        {
            float left = screenWidth - reserve - 12 >= minimum ? Math.Max(12, reserve) : 12;
            float w = Math.Min(900, screenWidth - left - 12);
            return new F5Rect(Math.Max(left, (screenWidth - w) / 2), screenHeight - row * 3 - 26, w, row * 3 + 14);
        }
        internal bool Place(int screenWidth, int screenHeight, F5Rect footprint)
        {
            bool stacked = footprint.Width > 0 && footprint.X < Reserve;
            float x = footprint.Width == 0 || stacked ? margin : footprint.X - Gap - width;
            float y = (stacked ? footprint.Y - Gap : screenHeight - 12) - height;
            if (x + width > screenWidth - 12 || y < 0) { Cancel(); return false; }
            if (Panel.X == x && Panel.Y == y && Panel.Width == width && Panel.Height == height) return true;
            Cancel();
            Panel = new F5Rect(x, y, width, height);
            for (int i = 0; i < Buttons.Length; i++)
            {
                var rect = new F5Rect(x + 8 + i % columns * (buttonWidth + 4), y + 6 + i / columns * (buttonHeight + 4), buttonWidth, buttonHeight);
                Buttons[i] = new F5Element(F5ElementKind.Button, rect, Names[i], sizes[i], Scale, F5Command.None);
            }
            return true;
        }

        internal void Cancel() { pressed = -1; }
        internal int Hit(float x, float y)
        {
            if (Panel.Contains(x, y))
                for (int i = 0; i < Buttons.Length; i++) if (Buttons[i].Rect.Contains(x, y)) return i;
            return -1;
        }
        internal void Input(ILandmarkControls owner, float x, float y, bool fresh, bool down, bool owned)
        {
            // HostInputState keeps the physical tail through the release sample.
            // Crossing the bar with a map drag cannot arm a button.
            if (!owned) { Cancel(); return; }
            if (fresh && down) pressed = Hit(x, y);
            if (down || pressed < 0) return;
            int button = pressed;
            Cancel();
            if (button == Hit(x, y)) owner.Toggle((LandmarkKind)button);
        }

        // Keep very small verified targets legible at world overview zoom.
        // The center is unchanged and the forecast remains visibly larger.
        internal static F5Rect Bounds(float left, float top, float right, float bottom, bool estimated)
        {
            float minimum = estimated ? 52 : 22;
            float w = Math.Max(minimum, right - left), h = Math.Max(minimum, bottom - top);
            return new F5Rect((left + right - w) / 2, (top + bottom - h) / 2, w, h);
        }
    }
}
