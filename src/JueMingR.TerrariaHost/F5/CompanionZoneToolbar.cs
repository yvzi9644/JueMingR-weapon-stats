using System;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed class CompanionZoneToolbar : IDisposable
    {
        private static readonly string[] Names =
            { "禁止拆建", "禁止交互", "禁止进入", "添加", "擦除", "移动", "删除", "撤销", "确认", "取消" };
        private static readonly string[] Hints =
        {
            "点击添加选区模式", "点击添加选区模式", "点击添加选区模式",
            "左键按住拖动添加区域", "左键按住拖动擦除区域",
            "点击需要移动的禁区", "点击需要删除的禁区", null, "确认操作并退出编辑模式", null
        };
        private readonly ItemsRenderer renderer = new ItemsRenderer { ScaledTextOutline = true };
        private readonly F5Element[] buttons = new F5Element[Names.Length];
        private readonly F5Size[] sizes = new F5Size[Names.Length];
        private readonly F5Rect[] hints = new F5Rect[Names.Length];
        private F5Rect panel, message;
        private Matrix matrix;
        private Vector2 screen;
        private int generation;
        private bool presented;
        private CompanionZoneEditor editor;
        private readonly Action draw;
        internal CompanionZoneToolbar() { draw = DrawPanel; }
        internal bool Current => presented && screen == PlayerInput.OriginalScreenSize && matrix == Main.UIScaleMatrix &&
            renderer.ResourcesCurrent && generation == renderer.Generation;

        internal int Hit(Vector2 point)
        {
            if (!panel.Contains(point.X, point.Y)) return CompanionZoneEditor.World;
            for (int i = 0; i < buttons.Length; i++)
                if (buttons[i].Rect.Contains(point.X, point.Y)) return i;
            return CompanionZoneEditor.Gap;
        }

        // UI-logical coordinates only. Rebuild measured cells on font, scale
        // or viewport changes; all hit tests use the last presented layout.
        internal void Layout(Vector2 physical, Matrix transform, Func<string,float,F5Size> measure)
        {
            float w = physical.X / transform.M11, h = physical.Y / transform.M22;
            float length = 0, height = 32;
            for (int i = 0; i < Names.Length; i++)
            {
                sizes[i] = measure(Names[i], .7f);
                length += GapBefore(i) + Width(i);
                height = Math.Max(height, sizes[i].Height + 12);
            }
            float available = w - 32;
            int split = length <= available ? Names.Length : 5;
            float first = 0, second = 0;
            for (int i = 0; i < Names.Length; i++)
                if (i < split) first += Width(i) + GapBefore(i);
                else second += Width(i) + (i == split ? 0 : GapBefore(i));
            float width = Math.Max(first, second) + 16;
            float total = 16 + height + (second > 0 ? height + 4 : 0);
            panel = new F5Rect((w - width) / 2, h - total - 14, width, total);
            message = new F5Rect(8, panel.Y - 32, w - 16, 30);
            float x = (w - first) / 2, y = panel.Y + 8;
            for (int i = 0; i < Names.Length; i++)
            {
                if (i == split) { x = (w - second) / 2; y += height + 4; }
                else x += GapBefore(i);
                var rect = new F5Rect(x, y, Width(i), height);
                buttons[i] = new F5Element(F5ElementKind.Button, rect, Names[i], sizes[i], .7f, F5Command.None);
                if (Hints[i] != null)
                {
                    var size = measure(Hints[i], .7f);
                    float hintWidth = Math.Min(size.Width + 6, message.Width);
                    float hintX = MathHelper.Clamp(x + (rect.Width - hintWidth) / 2, 8, w - hintWidth - 8);
                    hints[i] = new F5Rect(hintX, message.Y, hintWidth, message.Height);
                }
                x += rect.Width;
            }
            matrix = transform; screen = physical; generation = renderer.Generation;
        }

        private float Width(int index) => Math.Max(38, sizes[index].Width + 16);
        private static int GapBefore(int index) => index == 0 ? 0 : index == 3 || index == 5 || index == 7 || index == 8 ? 12 : 4;

        internal void Draw(CompanionZoneEditor current, Func<string,float,F5Size> measure)
        {
            if (!renderer.Refresh()) { presented = false; return; }
            if (!Current || editor != current)
            {
                current.Suspend();
                Layout(PlayerInput.OriginalScreenSize, Main.UIScaleMatrix, measure);
            }
            editor = current;
            renderer.Pass(matrix, new F5Rect(0, 0, screen.X / matrix.M11, screen.Y / matrix.M22), draw);
            presented = true;
        }

        private void DrawPanel()
        {
            renderer.Panel(panel);
            string text = CompanionZones.Error;
            if (editor.Draft.Holding && editor.Pointing && !editor.Draft.CanDrop(editor.X, editor.Y))
                text = "超出世界边界，请换个位置。";
            if (!string.IsNullOrEmpty(text)) renderer.Text(text, message, Color.White);
            else if ((uint)editor.Hover < (uint)Hints.Length && Hints[editor.Hover] != null)
                renderer.Text(Hints[editor.Hover], hints[editor.Hover], Color.White);
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                renderer.Button(b, editor.Selected(i), !CompanionZones.Saving && editor.Enabled(i) &&
                    (i != 8 || CompanionZones.CanEdit), false, editor.Hover == i, editor.Armed == i);
            }
        }

        public void Dispose()
        {
            presented = false; editor = null;
            renderer.Dispose();
        }
    }
}
