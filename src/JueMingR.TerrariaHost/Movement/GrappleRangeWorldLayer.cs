using System;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Movement
{
    internal sealed class GrappleRangeWorldLayer
    {
        private const double Turn = Math.PI * 2;
        private const int MaxDashes = 1024;
        private const float ThinWidth = 1f, FacingWidth = 3.5f;
        // Only unit-circle geometry survives the draw. No player, item,
        // cursor, visible stroke list or world position is retained.
        private Vector2[] unit;
        private int periods;

        internal void Draw(GrappleRangeOptions style)
        {
            if (!WorldRangeView.TryCreate(out var view)) return;
            if (!TryRing(Main.LocalPlayer, style, Main.MouseWorld, view.Zoom, out var ring)) return;
            int rgb = style.Rgb;
            Color color = new Color(rgb >> 16, (rgb >> 8) & 255, rgb & 255) * (style.Opacity / 100f);
            for (int i = ring.First; i < ring.End; i++)
                if (ring.Dash(i, out var a, out var b, out var width)) view.Line(a, b, color, width);
        }

        internal bool TryRing(Player player, GrappleRangeOptions style, Vector2 mouse, float zoom, out Ring ring)
        {
            ring = default(Ring);
            if (!style.Enabled || !player.active || player.dead || player.ghost) return false;
            // Vanilla selects equipment then inventory [0,57]. Never call
            // QuickGrapple itself, or run the rescue planner for a preview.
            var hook = player.QuickGrapple_GetItemToUse();
            if (hook == null || !(hook.shootSpeed > 0)) return false;
            float threshold = SmartFallGrapple.Range(hook.shoot);
            if (threshold <= 0) return false;

            // AI_007 still tests the latch on the first sample strictly beyond
            // the return threshold. Use one dry substep, even with extraUpdates.
            // The subsequent outward movement on a miss cannot latch.
            double step = hook.shootSpeed;
            float radius = (float)((Math.Floor(threshold / step) + 1) * step);
            // Reject a lost step or a sample beyond AI_007's kill distance.
            if (!(radius > threshold && radius <= 2500f)) return false;
            Vector2 center = player.MountedCenter, direction = mouse - center;
            bool emphasize = style.EmphasisActive && direction != Vector2.Zero;
            if (style.ArcOnly && !emphasize) return false;

            int count = (int)Math.Min(MaxDashes, Math.Max(12, Math.Round(Turn * radius * zoom / 12)));
            if (periods != count) Sample(count);
            ring = new Ring(unit, count, center, radius,
                emphasize ? Math.Atan2(direction.Y, direction.X) : 0,
                emphasize ? style.Angle * Math.PI / 360 : 0, style.ArcOnly);
            return true;
        }

        private void Sample(int count)
        {
            if (unit == null) unit = new Vector2[MaxDashes * 2];
            // Equal whole periods close the seam. Rebuild only on a change
            // of projected circumference, with a single half-period rotation.
            double c = Math.Cos(Math.PI / count), s = Math.Sin(Math.PI / count), x = 1, y = 0;
            for (int i = 0; i < count * 2; i++)
            {
                unit[i] = new Vector2((float)x, (float)y);
                double next = x * c - y * s;
                y = x * s + y * c; x = next;
            }
            periods = count;
        }

        // A borrowed frame, consumed synchronously before another Sample.
        // Work in unwrapped angles for the arc, wrapping only the sample
        // indices. Panning, clipping and mode changes preserve dash phase.
        internal struct Ring
        {
            private readonly Vector2[] unit;
            private readonly int count;
            private readonly double step, facing, half;
            private readonly bool arc;
            internal readonly Vector2 Center;
            internal readonly float Radius;
            internal readonly int First, End;

            internal Ring(Vector2[] unit, int count, Vector2 center, float radius, double facing, double half, bool arc)
            {
                this.unit = unit; this.count = count; Center = center; Radius = radius;
                this.facing = facing; this.half = half; this.arc = arc; step = Turn / count;
                First = arc ? (int)Math.Floor((facing - half) / step) : 0;
                End = arc ? (int)Math.Ceiling((facing + half) / step) : count;
            }

            internal bool Dash(int i, out Vector2 a, out Vector2 b, out float width)
            {
                int sample = ((i + count) % count) * 2;
                double start = i * step, end = start + step * .5;
                a = unit[sample]; b = unit[sample + 1]; width = ThinWidth;
                if (arc)
                {
                    if (end <= facing - half) return false;
                    if (start < facing - half) a = At(start = facing - half);
                    if (end > facing + half) b = At(end = facing + half);
                    if (end - start < 1e-10) return false; // Rounded period boundary, no visible length.
                }
                if (half > 0)
                {
                    double delta = Math.Abs((start + end) * .5 - facing);
                    if (delta > Math.PI) delta = Math.Abs(delta - Turn);
                    // Keep the middle 75% bold even on the narrowest arc.
                    double t = Math.Max(0, Math.Min(1, (half - delta) * 4 / half));
                    width += (FacingWidth - ThinWidth) * (float)(t * t * (3 - 2 * t));
                }
                a = Center + a * Radius;
                b = Center + b * Radius;
                return true;
            }

            private static Vector2 At(double angle) => new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
        }
    }
}
