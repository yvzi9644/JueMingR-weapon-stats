using System;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Continue the native chat batch. ToScreenPosition includes camera
        // zoom, inverted gravity and UI scale, as for the overhead name.
        private CompanionPathView pathView;
        private static readonly Color ActionInk = new Color(117, 235, 255, 245);
        private static readonly Color RouteInk = new Color(124, 190, 255, 196);
        private static readonly Color EndInk = new Color(255, 213, 121);
        private static readonly Color BlockInk = new Color(255, 156, 106);
        private static readonly Color Shadow = new Color(7, 27, 46, 155);

        private bool TryPreparePathLine(Actor actor)
        {
            var body = actor.Body;
            if (!actor.Ready || actor.Closing || actor.Faulted || actor.DrainingActions ||
                body == null || !body.active || body.dead || body.ghost || !actor.Preferences.PathLineEnabled ||
                !ReferenceEquals(Owned(body), actor) || actor.LastUpdate != Main.GameUpdateCount ||
                actor.FishingLine.Ending || actor.Mobility.Observed.Controlled) return false;

            // Fishing hold can skip Decide altogether. Compare the actual owner
            // of movement too, since a task may be cancelled after Player.Update.
            var navigator = actor.Behavior.Navigator;
            if (actor.Fishing?.Hold == true && !navigator.ActionCommitted ||
                !actor.Behavior.MatchesMovementTask(actor.TaskControlId, actor.TaskTravel)) return false;
            var kind = FishingFollowsOwner(actor) ? NavigationGoalKind.Follow :
                actor.Fishing != null ? NavigationGoalKind.FishingStand :
                actor.TaskTravel != null ? NavigationGoalKind.FixedStand : NavigationGoalKind.Standby;
            if (!navigator.PathMatches(actor.Generation, kind) ||
                kind == NavigationGoalKind.Follow && (owner == null || owner.dead || !owner.active)) return false;
            if (pathView == null) pathView = new CompanionPathView();
            return navigator.CopyPathView(body, pathView);
        }

        internal void DrawCompanionPathLines()
        {
            if (bodies.Count == 0 || !ArchiveIdentityCurrent() || !WorldPresentation.CanDraw || Main.spriteBatch == null) return;
            foreach (var actor in actors.Values)
            {
                if (!TryPreparePathLine(actor)) continue;
                var pixel = TextureAssets.MagicPixel?.Value;
                if (pixel == null || pixel.IsDisposed) return;
                int width = (int)(Main.screenWidth / Main.UIScale), height = (int)(Main.screenHeight / Main.UIScale);
                DrawPath(pixel, actor.Body, pathView, width, height);
            }
        }

        private static void DrawPath(Texture2D pixel, Player body, CompanionPathView view, int width, int height)
        {
            Vector2 center = view.Points[0].ToScreenPosition();
            Vector2 previous = center;
            int dashes = 0;
            float phase = 0f;
            for (int i = 1; i < view.Count; i++)
            {
                var point = view.Points[i].ToScreenPosition();
                var from = previous;
                previous = point;
                if (!CompanionPathView.Clip(ref from, ref point, width, height)) continue;
                if (i < view.ShortCount)
                {
                    Stroke(pixel, from, point, Shadow, 4f);
                    Stroke(pixel, from, point, ActionInk, 2.3f);
                    continue;
                }

                // Keep the dash rhythm across short grid edges. Very large
                // projections have an independent draw cap; no false end marker.
                Vector2 delta = point - from;
                float length = delta.Length();
                Vector2 direction = delta / length;
                const float period = 14f, ink = 9f;
                for (float x = -phase; x < length && dashes < 192; x += period)
                {
                    float a = Math.Max(0f, x), b = Math.Min(length, x + ink);
                    if (b - a < .5f) continue;
                    var left = from + direction * a;
                    var right = from + direction * b;
                    Stroke(pixel, left, right, Shadow, 3f);
                    Stroke(pixel, left, right, RouteInk, 1.6f);
                    dashes++;
                }
                phase = (phase + length) % period;
                if (dashes >= 192) break;
            }

            var stopped = view.Stop?.ToScreenPosition();
            if (stopped.HasValue && Visible(stopped.Value, width, height))
                DrawPathMarker(pixel, stopped.Value, BlockInk);
            if (view.Marker.HasValue)
            {
                Vector2 anchor = view.Marker.Value.ToScreenPosition();
                if (Visible(anchor, width, height) &&
                    (!stopped.HasValue || Vector2.DistanceSquared(anchor, stopped.Value) > 12f * 12f))
                {
                    DrawPathMarker(pixel, anchor, EndInk);
                    if (view.Status.Length == 0 || view.Status != view.MarkerText &&
                        Vector2.DistanceSquared(anchor, center) > 136f * 136f)
                        DrawPathText(body, anchor, view.MarkerText, EndInk, width, height);
                }
            }
            if (view.Status.Length != 0 && Visible(center, width, height))
                DrawPathText(body, center, view.Status, view.Stop.HasValue ? BlockInk : ActionInk, width, height);
        }

        private static bool Visible(Vector2 point, int width, int height) =>
            point.X >= 0 && point.Y >= 0 && point.X < width && point.Y < height;

        private static void DrawPathMarker(Texture2D pixel, Vector2 center, Color color)
        {
            var x = new Vector2(5f, 0f);
            var y = new Vector2(0f, 5f);
            Stroke(pixel, center - x, center - y, color, 2f);
            Stroke(pixel, center - y, center + x, color, 2f);
            Stroke(pixel, center + x, center + y, color, 2f);
            Stroke(pixel, center + y, center - x, color, 2f);
        }

        private static void DrawPathText(Player body, Vector2 anchor, string text, Color color, int width, int height)
        {
            var font = FontAssets.MouseText?.Value;
            if (font == null || string.IsNullOrEmpty(text)) return;
            const float scale = .78f;
            var size = font.MeasureString(text) * scale;
            if (size.X + 8f > width) return;
            // Place labels below the sprite and leave its overhead name/chat
            // alone. Skip crowded edges rather than pinning text to the HUD.
            float x = MathHelper.Clamp(anchor.X - size.X * .5f, 4f, width - size.X - 4f);
            float y = anchor.Y + 9f;
            y = ClearBody(body, x, size.X, y);
            y = ClearBody(Main.LocalPlayer, x, size.X, y);
            if (y + size.Y + 4f > height || y - anchor.Y > 96f) return;
            F5.F5ControlRenderer.DrawScaledOutline(Main.spriteBatch, font, text, new Vector2(x, y).Floor(), color, scale);
        }

        private static float ClearBody(Player body, float x, float width, float y)
        {
            if (body == null || !body.active) return y;
            var center = (body.Center + body.netOffset).ToScreenPosition();
            var end = (body.BottomRight + body.netOffset).ToScreenPosition();
            float extent = Math.Abs(end.Y - center.Y) + 8f;
            if (Math.Abs(x + width * .5f - center.X) <= width * .5f + Math.Abs(end.X - center.X) + 8f &&
                y <= center.Y + extent && y >= center.Y - extent - 40f)
                return center.Y + extent;
            return y;
        }

        private static void Stroke(Texture2D pixel, Vector2 from, Vector2 to, Color color, float width)
        {
            var delta = to - from;
            float length = delta.Length();
            if (!(length >= .5f) || float.IsInfinity(length)) return;
            Main.spriteBatch.Draw(pixel, from, new Rectangle(0, 0, 1, 1), color,
                (float)Math.Atan2(delta.Y, delta.X), new Vector2(0f, .5f), new Vector2(length, width), SpriteEffects.None, 0);
        }
    }
}
