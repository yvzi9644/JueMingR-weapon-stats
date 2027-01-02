using System;
using JueMingR.Features.Combat;
using JueMingR.TerrariaHost.Rendering;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Combat
{
    internal struct ExplosionRangeContours
    {
        private static readonly Color Red = new Color(255, 81, 81) * .9f;
        private static readonly Color Yellow = new Color(255, 227, 76) * .9f;
        private static readonly Vector2[] Diagonal = Staircase();
        private readonly ObservationOptions options;
        private readonly Vector2 low, high;
        private WorldRangeView view;
        internal readonly Rectangle VisibleTiles;
#if DEBUG
        internal int Submissions;
#endif

        internal ExplosionRangeContours(WorldRangeView view, ObservationOptions options)
        {
            this.view = view;
            this.options = options;
            var a = view.Unproject(Vector2.Zero);
            var b = view.Unproject(new Vector2(Main.screenWidth, Main.screenHeight));
            // A flipped screen reverses the two Y limits. Include partial
            // edge tiles but exclude a tile starting exactly past the edge.
            var min = Vector2.Min(a, b);
            var max = Vector2.Max(a, b);
            low = min - Vector2.One / view.Zoom;
            high = max + Vector2.One / view.Zoom;
            int left = Math.Max(0, (int)Math.Floor(min.X / 16));
            int top = Math.Max(0, (int)Math.Floor(min.Y / 16));
            int right = Math.Min(Main.maxTilesX, (int)Math.Ceiling(max.X / 16));
            int bottom = Math.Min(Main.maxTilesY, (int)Math.Ceiling(max.Y / 16));
            VisibleTiles = new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
#if DEBUG
            Submissions = 0;
#endif
        }

        internal void Paint(Vector2 center, ExplosionRange range, int owner)
        {
            if (options.ExplosionDamage && range.Width > 0 && range.Height > 0)
            {
                // Damage_GetHitbox truncates the resized top left, not the center.
                var start = new Vector2((int)(center.X - range.Width * .5f), (int)(center.Y - range.Height * .5f));
                var end = start + new Vector2(range.Width, range.Height);
                if (Intersects(start, end))
                {
                    var corner = new Vector2(end.X, start.Y);
                    var other = new Vector2(start.X, end.Y);
                    Line(start, corner, Red); Line(corner, end, Red);
                    Line(end, other, Red); Line(other, start, Red);
                }
            }
            if (!options.ExplosionTerrain || range.Effect == ExplosionEffect.None) return;
            if (range.Effect == ExplosionEffect.Scarab)
            {
                if (owner < 0 || owner >= Main.maxPlayers || Main.player[owner]?.active != true) return;
                var delta = Main.player[owner].Center - center;
                int x, y;
                ExplosionRange.ScarabDirection(delta.X, delta.Y, out x, out y);
                Scarab(center.ToTileCoordinates().ToWorldCoordinates(), x, y);
                return;
            }
            float radius = range.RadiusTiles * 16;
            var reach = new Vector2(radius);
            if (range.Effect == ExplosionEffect.Environment)
            {
                // Tile snapping and the possible upward shift can move the
                // circle by up to 24 pixels. Skip distant terrain reads.
                var margin = reach + new Vector2(24);
                if (!Intersects(center - margin, center + margin) || !EnvironmentOrigin(ref center)) return;
            }
            else center = DemolitionOrigin(center, range.OriginOffset);
            if (Intersects(center - reach, center + reach)) Circle(center, radius);
        }

        // ExplodeTiles tests integer tile indices against compareSpot / 16.
        // Reading that strict radius at tile centers translates BOTH points
        // by half a tile. Keep the fractional origin through clipping and zoom.
        private static Vector2 DemolitionOrigin(Vector2 center, int compareOffset) =>
            center + new Vector2(compareOffset + 8);

        private static bool EnvironmentOrigin(ref Vector2 center)
        {
            Point p = center.ToTileCoordinates();
            if (!WorldTileKnowledge.CellKnown(p.X, p.Y)) return false;
            var tile = Main.tile[p.X, p.Y];
            if (tile != null && tile.active() && tile.halfBrick() && p.Y > 0)
            {
                if (!WorldTileKnowledge.CellKnown(p.X, p.Y - 1)) return false;
                if (!WorldGen.SolidOrSlopedTile(Main.tile[p.X, p.Y - 1])) p.Y--;
            }
            center = p.ToWorldCoordinates();
            return true;
        }

        private bool Intersects(Vector2 min, Vector2 max) =>
            min.X <= high.X && max.X >= low.X && min.Y <= high.Y && max.Y >= low.Y;

        private void Line(Vector2 a, Vector2 b, Color color)
        {
            if (view.Line(a, b, color, 1.5f))
            {
#if DEBUG
                Submissions++;
#endif
            }
        }

        // Divide the full perimeter into equal on/off pairs (~6 physical
        // pixels each). Clipping individual chords never resets dash phase.
        private void Circle(Vector2 center, float radius)
        {
            int count = Math.Max(12, (int)Math.Round(2 * Math.PI * radius * view.Zoom / 12));
            float cosine = (float)Math.Cos(Math.PI / count);
            float sine = (float)Math.Sin(Math.PI / count);
            var a = new Vector2(radius, 0);
            for (int i = 0; i < count; i++)
            {
                var b = new Vector2(a.X * cosine - a.Y * sine, a.X * sine + a.Y * cosine);
                Line(center + a, center + b, Yellow);
                a = new Vector2(b.X * cosine - b.Y * sine, b.X * sine + b.Y * cosine);
            }
        }

        // A straight run has 21 centers, a diagonal 15. The union of the
        // 3x3 squares has just two staircases, mirrored for all four slopes.
        private static Vector2[] Staircase()
        {
            var corners = new Vector2[61];
            corners[0] = new Vector2(-24, -24);
            corners[1] = new Vector2(24, -24);
            for (int i = 2; i <= 29; i++)
                corners[i] = corners[i - 1] + ((i & 1) == 0 ? new Vector2(0, 16) : new Vector2(16, 0));
            for (int i = 0; i < 30; i++) corners[i + 30] = new Vector2(14 * 16) - corners[i];
            corners[60] = corners[0];
            return corners;
        }

        private void Scarab(Vector2 start, int x, int y)
        {
            var direction = new Vector2(x, y);
            var end = start + direction * (16 * (x == 0 || y == 0 ? 20 : 14));
            var min = Vector2.Min(start, end) - new Vector2(24);
            var max = Vector2.Max(start, end) + new Vector2(24);
            if (!Intersects(min, max)) return;
            float phase = 0;
            if (x == 0 || y == 0)
            {
                var corner = new Vector2(max.X, min.Y);
                var other = new Vector2(min.X, max.Y);
                Dash(min, corner, ref phase); Dash(corner, max, ref phase);
                Dash(max, other, ref phase); Dash(other, min, ref phase);
                return;
            }
            var a = start + Diagonal[0] * direction;
            for (int i = 1; i < Diagonal.Length; i++)
            {
                var b = start + Diagonal[i] * direction;
                Dash(a, b, ref phase);
                a = b;
            }
        }

        private void Dash(Vector2 a, Vector2 b, ref float phase)
        {
            float length = Vector2.Distance(view.Project(a), view.Project(b));
            for (float d = -phase; d < length; d += 12)
                if (d + 6 > 0)
                    Line(Vector2.Lerp(a, b, Math.Max(0, d) / length), Vector2.Lerp(a, b, Math.Min(length, d + 6) / length), Yellow);
            phase = (phase + length) % 12;
        }
    }
}
