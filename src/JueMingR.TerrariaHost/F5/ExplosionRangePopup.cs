using System;
using JueMingR.Features.Combat;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.F5
{
    // The shell owns session, input order and screen transforms. Only the
    // current gesture and measured rectangles live here, never a settings copy.
    internal sealed class ExplosionRangePopup : IAnchoredConfigurationPopup, IDisposable
    {
        private const string Heading = "爆炸范围显示 · 配置";
        private const int None = -1, CloseTarget = -2;
        private const float Margin = 8, CloseSize = 26;
        private readonly CombatObservationControls controls;
        private readonly Func<string, float, F5Size> measure;
        private readonly ItemsRenderer surface = new ItemsRenderer();
        private readonly Action paint;
        private readonly F5Element[] cells = new F5Element[2];
        private F5Element title;
        private F5Size heading, terrain, damage;
        private F5Rect anchor;
        private Matrix matrix;
        private Vector2 screen, pointer;
        private object font;
        private int skin, generation, pressed = None;
        private bool ready, leftTail, rightTail;
        private ObservationOptions pressedOptions;

        internal ExplosionRangePopup(CombatObservationControls controls, Func<string, float, F5Size> measure)
        { this.controls = controls; this.measure = measure; paint = Paint; }

        public bool Visible => controls.ExplosionExpanded;
        public bool Captured => leftTail || rightTail;
        public bool OwnsPointer => Captured || ConsumeLeft || ConsumeRight || ConsumeWheel || Contains(pointer);
        public bool ConsumeLeft { get; private set; }
        public bool ConsumeRight { get; private set; }
        public bool ConsumeWheel { get; private set; }
        internal F5Rect Panel { get; private set; }
        internal F5Rect CloseRect { get; private set; }
        public bool Contains(Vector2 point) => Visible && ready && Panel.Contains(point.X, point.Y);

        public void Close()
        {
            controls.CloseExplosion();
            ready = false;
            CancelPress();
            // A dismissing click still owns its release, even across focus loss.
        }

        private void CancelPress() { pressed = None; pressedOptions = null; }

        public bool Matches(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity,
            int skinGeneration, int layoutGeneration) =>
            ready && F5PopupPlacement.SameAnchor(anchor, target) && matrix == transform && screen == physical &&
            ReferenceEquals(font, fontIdentity) && skin == skinGeneration && generation == layoutGeneration;

        public void Prepare(F5Rect target, Matrix transform, Vector2 physical, object fontIdentity,
            int skinGeneration, int layoutGeneration)
        {
            if (!Visible || Matches(target, transform, physical, fontIdentity, skinGeneration, layoutGeneration)) return;
            if (target.Width <= 0 || transform.M11 <= 0 || transform.M22 <= 0) { Close(); return; }
            CancelPress();
            const float headScale = .75f, textScale = .70f;
            if (title == null || !ReferenceEquals(font, fontIdentity))
            {
                heading = measure(Heading, headScale);
                terrain = measure("破坏范围", textScale);
                damage = measure("伤害范围", textScale);
                font = fontIdentity;
            }
            float header = (float)Math.Ceiling(Math.Max(40, heading.Height + 12));
            float cellWidth = (float)Math.Ceiling(Math.Max(96, Math.Max(terrain.Width, damage.Width) + 24));
            float cellHeight = (float)Math.Ceiling(Math.Max(32, Math.Max(terrain.Height, damage.Height) + 12));
            float width = Math.Max(2 * cellWidth, (float)Math.Ceiling(heading.Width) + CloseSize) + 3 * Margin;
            float height = header + cellHeight + Margin;
            float logicalWidth = physical.X / transform.M11, logicalHeight = physical.Y / transform.M22;
            if (width > logicalWidth || height > logicalHeight) { Close(); return; }
            Panel = F5PopupPlacement.Place(target, width, height, logicalWidth, logicalHeight);
            CloseRect = new F5Rect(Panel.Right - Margin - CloseSize, Panel.Y + (header - CloseSize) / 2, CloseSize, CloseSize);
            title = new F5Element(F5ElementKind.Text,
                new F5Rect(Panel.X + Margin, Panel.Y + (header - heading.Height) / 2, heading.Width, heading.Height),
                Heading, heading, headScale, F5Command.None);
            cellWidth = (width - 3 * Margin) / 2;
            cells[0] = new F5Element(F5ElementKind.Button, new F5Rect(Panel.X + Margin, Panel.Y + header, cellWidth, cellHeight),
                "破坏范围", terrain, textScale, F5Command.None);
            cells[1] = new F5Element(F5ElementKind.Button, new F5Rect(Panel.X + 2 * Margin + cellWidth, Panel.Y + header, cellWidth, cellHeight),
                "伤害范围", damage, textScale, F5Command.None);
            anchor = target; matrix = transform; screen = physical;
            skin = skinGeneration; generation = layoutGeneration; ready = true;
        }

        private int Hit(Vector2 point)
        {
            if (!Contains(point)) return None;
            if (CloseRect.Contains(point.X, point.Y)) return CloseTarget;
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].Rect.Contains(point.X, point.Y)) return i;
            return None;
        }

        public void Process(bool active, bool focused, bool geometryCurrent, Vector2 point,
            bool left, bool right, bool newLeft, bool newRight, bool dismiss, int wheel)
        {
            pointer = point;
            ConsumeWheel = false;
            if (!active || !focused) { if (Visible) Close(); }
            else if (Visible)
            {
                bool inside = Contains(point), captured = Captured;
                if (newLeft) leftTail = true;
                if (newRight && (inside || captured || newLeft || !geometryCurrent)) rightTail = true;
                ConsumeWheel = wheel != 0 && (inside || captured || newLeft || !geometryCurrent);
                if (dismiss || geometryCurrent && newLeft && !inside && !captured) Close();
                else if (!geometryCurrent || ConsumeWheel || newRight && rightTail) CancelPress();
                else if (newLeft)
                {
                    pressed = !right ? Hit(point) : None;
                    pressedOptions = pressed >= 0 && controls.Available(F5Command.ObservationExplosionConfigure) ? controls.Options : null;
                }
                else if (!left && leftTail && pressed != None && pressed == Hit(point))
                {
                    if (pressed == CloseTarget) Close();
                    // A click begun while saving, or on a superseded value,
                    // cannot invert the preference published before release.
                    else if (ReferenceEquals(pressedOptions, controls.Options)) controls.ToggleExplosionLayer(pressed);
                }
            }
            ConsumeLeft = leftTail; ConsumeRight = rightTail;
            if (!focused) return;
            if (!left) { leftTail = false; CancelPress(); }
            if (!right) rightTail = false;
        }

        internal void Draw()
        {
            if (Visible && ready && ReferenceEquals(font, FontAssets.MouseText?.Value) && surface.Refresh())
                surface.Pass(matrix, Panel, paint);
        }

        private void Paint()
        {
            int hover = Hit(pointer);
            surface.Panel(Panel);
            surface.Label(title);
            surface.CloseButton(CloseRect, hover == CloseTarget, hover == CloseTarget && pressed == hover);
            bool enabled = controls.Available(F5Command.ObservationExplosionConfigure);
            var options = controls.Options;
            surface.Button(cells[0], true, enabled, !options.ExplosionTerrain, hover == 0, hover == 0 && pressed == 0);
            surface.Button(cells[1], true, enabled, !options.ExplosionDamage, hover == 1, hover == 1 && pressed == 1);
        }

        public void Dispose() { Close(); surface.Dispose(); }
    }
}
