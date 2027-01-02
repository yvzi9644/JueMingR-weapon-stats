using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Rendering
{
    // Borrowed for one Game interface draw. ZoomMatrix contains the final
    // rounded scale and translation, but the gravity flip is our responsibility.
    internal struct WorldRangeView
    {
        private readonly Vector2 camera, scale, translation;
        private readonly int width, height;
        private readonly bool flipped;
        private SpriteBatch batch;
        private Texture2D pixel;
        internal float Zoom => scale.X;

        internal WorldRangeView(Matrix zoom, Vector2 camera, int width, int height, bool flipped)
        {
            this.camera = camera; this.width = width; this.height = height; this.flipped = flipped;
            scale = new Vector2(zoom.M11, zoom.M22);
            translation = new Vector2(zoom.M41, zoom.M42);
            batch = null; pixel = null;
        }

        internal static bool TryCreate(out WorldRangeView view)
        {
            view = default(WorldRangeView);
            if (!WorldPresentation.CanDraw || Main.GameViewMatrix == null || Main.spriteBatch == null ||
                Main.screenWidth <= 0 || Main.screenHeight <= 0) return false;
            Matrix zoom = Main.GameViewMatrix.ZoomMatrix;
            if (!(zoom.M11 > 0 && zoom.M22 > 0) || float.IsInfinity(zoom.M11) || float.IsInfinity(zoom.M22)) return false;
            var pixel = TextureAssets.MagicPixel?.Value;
            if (pixel == null || pixel.IsDisposed) return false;
            view = new WorldRangeView(zoom, Main.screenPosition, Main.screenWidth, Main.screenHeight, Main.LocalPlayer.gravDir == -1f)
            { batch = Main.spriteBatch, pixel = pixel };
            return true;
        }

        internal Vector2 Project(Vector2 world)
        {
            Vector2 local = world - camera;
            if (flipped) local.Y = height - local.Y;
            return local * scale + translation;
        }

        internal Vector2 Unproject(Vector2 screen)
        {
            Vector2 local = (screen - translation) / scale;
            if (flipped) local.Y = height - local.Y;
            return local + camera;
        }

        // Endpoints are world pixels. Clip after projection so long crossing
        // segments survive even when both ends are off screen. Only undo zoom
        // for the borrowed batch; undoing gravity here would flip twice.
        internal bool Line(Vector2 a, Vector2 b, Color color, float width)
        {
            a = Project(a); b = Project(b);
            if (!Clip(ref a, ref b, width * .5f)) return false;
            Vector2 delta = (b - a) / scale;
            float length = delta.Length();
            if (!(length > 0)) return false;
            // A one-texel source and a centered pivot keep the stroke centered
            // on its actual radius at every physical screen width.
            batch.Draw(pixel, (a - translation) / scale, new Rectangle(0, 0, 1, 1), color,
                (float)Math.Atan2(delta.Y, delta.X), new Vector2(0, .5f),
                new Vector2(length, width / Zoom), SpriteEffects.None, 0);
            return true;
        }

        internal bool Clip(ref Vector2 a, ref Vector2 b, float margin)
        {
            Vector2 d = b - a;
            float start = 0, end = 1;
            if (!Edge(-d.X, a.X + margin, ref start, ref end) || !Edge(d.X, width + margin - a.X, ref start, ref end) ||
                !Edge(-d.Y, a.Y + margin, ref start, ref end) || !Edge(d.Y, height + margin - a.Y, ref start, ref end)) return false;
            b = a + d * end; a += d * start;
            return true;
        }

        private static bool Edge(float direction, float distance, ref float start, ref float end)
        {
            if (direction == 0) return distance >= 0;
            float t = distance / direction;
            if (direction < 0) start = Math.Max(start, t);
            else end = Math.Min(end, t);
            return start <= end;
        }
    }
}
