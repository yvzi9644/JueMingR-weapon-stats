using System;
using JueMingR.Features.Exploration;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed class MapSearchFrames
    {
        private static readonly string[] Numbers = { "1", "2", "3" };
        private readonly MapDashStrip strip = new MapDashStrip();
        private readonly Rectangle[] labels = new Rectangle[6];
        private readonly MapSearchHit[] candidates = new MapSearchHit[3];
        private int labelCount, count;

        internal void Clear()
        {
            strip.Dispose();
            Array.Clear(candidates, 0, candidates.Length);
            count = labelCount = 0;
        }

        internal MapSearchHit Hit(float x, float y)
        {
            for (int i = count - 1; i >= 0; i--)
                if (labels[i].Contains((int)x, (int)y)) return candidates[i];
            for (int i = count - 1; i >= 0; i--)
            {
                var r = candidates[i].Rect;
                // A vein's hollow interior still belongs to native panning.
                if (x >= r.X - 3 && x < r.Right + 3 && y >= r.Y - 3 && y < r.Bottom + 3 &&
                    (r.Width <= 26 || r.Height <= 26 || x < r.X + 5 || x >= r.Right - 5 || y < r.Y + 5 || y >= r.Bottom - 5))
                    return candidates[i];
            }
            return default;
        }

        internal static F5Rect Project(MapView view, MapSearchTarget target)
        {
            Vector2 center = view.Project(target.X, target.Y);
            float w = 12, h = 12;
            foreach (var cell in target.Members)
            {
                w = Math.Max(w, (Math.Abs(cell.X + .5f - target.X) + .5f) * view.Zoom + 3);
                h = Math.Max(h, (Math.Abs(cell.Y + .5f - target.Y) + .5f) * view.Zoom + 3);
            }
            return new F5Rect((float)Math.Round(center.X - w), (float)Math.Round(center.Y - h), (float)Math.Ceiling(w * 2), (float)Math.Ceiling(h * 2));
        }

        internal void Draw(MapView view, MapSearchSelection selection, Texture2D pixel, DynamicSpriteFont font)
        {
            count = labelCount = 0;
            Array.Clear(candidates, 0, candidates.Length);
            // Put the selected line on top. The numbered badges remain
            // separately clickable at distant zoom even for overlapping boxes.
            for (int pass = 0; pass < 2; ++pass)
                for (int i = 0; i < selection.Matches.Count; ++i)
                {
                    var target = selection.Matches[i];
                    if (target.Visible && (target == selection.Selected) == (pass == 1))
                        Box(view, target, pixel, font, i, pass == 1 ? Color.Yellow : Color.LightSkyBlue, pass == 0, true, 0);
                }
            for (int i = 0; i < selection.Tracking.Count; i++)
            {
                var target = selection.Tracking[i].Target;
                if (!target.Visible) continue;
                bool overlap = false;
                for (int j = 0; j < count; ++j) overlap |= target.Same(candidates[j].Target);
                Box(view, target, pixel, font, i, Color.LightGreen, false, false, overlap ? 4 : 0);
            }
        }

        private void Box(MapView view, MapSearchTarget target, Texture2D pixel, DynamicSpriteFont font, int number,
            Color color, bool dashed, bool candidate, int pad)
        {
            var rect = Project(view, target);
            int x = (int)rect.X - pad, y = (int)rect.Y - pad, w = (int)rect.Width + pad * 2, h = (int)rect.Height + pad * 2;
            if (x + w < 0 || x >= view.Width || y + h < 0 || y >= view.Height) return;
            var batch = Main.spriteBatch;
            var source = new Rectangle(0, 0, 1, 1);
            if (dashed)
            {
                strip.Edge(view.Width, view.Height, y, x, x + w, false, color);
                strip.Edge(view.Width, view.Height, y + h - 2, x, x + w, false, color);
                strip.Edge(view.Height, view.Width, x, y, y + h, true, color);
                strip.Edge(view.Height, view.Width, x + w - 2, y, y + h, true, color);
            }
            else
            {
                batch.Draw(pixel, new Rectangle(x, y, w, 2), source, color);
                batch.Draw(pixel, new Rectangle(x, y + h - 2, w, 2), source, color);
                batch.Draw(pixel, new Rectangle(x, y, 2, h), source, color);
                batch.Draw(pixel, new Rectangle(x + w - 2, y, 2, h), source, color);
            }
            var label = new Rectangle(Math.Max(0, Math.Min(view.Width - 19, x)), Math.Max(0, Math.Min(view.Height - 23, y - 22)), 19, 22);
            for (int i = 0; i < labelCount; ++i)
                if (labels[i].Intersects(label))
                {
                    label.Y += y < view.Height / 2 ? 22 : -22;
                    i = -1;
                }
            labels[labelCount++] = label;
            if (candidate) candidates[count++] = new MapSearchHit(SearchAction.Frame, rect, target);
            batch.Draw(pixel, label, source, new Color(15, 21, 39, 228));
            F5ControlRenderer.DrawScaledOutline(batch, font, Numbers[number], new Vector2(label.X + 5, label.Y), color, .70f);
        }
    }
}
