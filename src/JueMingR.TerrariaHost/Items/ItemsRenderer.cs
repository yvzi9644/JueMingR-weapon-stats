using System;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Items
{
    // Uses the F5 surface and real glyph bounds. Only the scissor state below
    // is owned; game and resource-pack textures/fonts are borrowed each frame.
    internal sealed class ItemsRenderer : IDisposable
    {
        private readonly UiTextMetrics metrics = new UiTextMetrics();
        private DynamicSpriteFont font;
        private Texture2D pixel, surface;
        private RasterizerState clipped;
        private SpriteBatch batch;
        private Matrix passMatrix;
        private Rectangle passClip;
        private F5Element closeButton;
        private bool closeScaledOutline;
        internal float RowHeight { get; set; }
        internal bool ScaledTextOutline { get; set; }
        internal int Generation { get; private set; }
        internal bool ResourcesCurrent { get { return font != null && pixel != null && !pixel.IsDisposed && ReferenceEquals(font, FontAssets.MouseText?.Value) &&
            ReferenceEquals(pixel, TextureAssets.MagicPixel?.Value) && ReferenceEquals(surface, TextureAssets.InventoryBack?.Value); } }
        private readonly System.Collections.Generic.Dictionary<string, F5Size> sizes = new System.Collections.Generic.Dictionary<string, F5Size>();
        private F5Size Measure(string text)
        {
            F5Size size;
            if (!sizes.TryGetValue(text, out size))
            { if (sizes.Count >= 512) sizes.Clear(); sizes[text] = size = metrics.Measure(font, text); }
            return size;
        }
        internal bool Refresh()
        {
            var nextFont = FontAssets.MouseText?.Value; var nextPixel = TextureAssets.MagicPixel?.Value; var nextSurface = TextureAssets.InventoryBack?.Value;
            if (!ReferenceEquals(font, nextFont) || !ReferenceEquals(pixel, nextPixel) || !ReferenceEquals(surface, nextSurface))
            { Generation++; sizes.Clear(); closeButton = null; }
            font = nextFont; pixel = nextPixel; surface = nextSurface;
            if (font == null || pixel == null || pixel.IsDisposed) return false;
            return true;
        }
        internal void Pass(Matrix matrix, F5Rect clip, Action draw)
        {
            SpriteBatch target = Main.spriteBatch;
            if (target == null) throw new InvalidOperationException("items-batch-unavailable");
            GraphicsDevice device = target.GraphicsDevice;
            Rectangle oldScissor = device.ScissorRectangle;
            RasterizerState oldRasterizer = device.RasterizerState; BlendState oldBlend = device.BlendState;
            DepthStencilState oldDepth = device.DepthStencilState; SamplerState oldSampler = device.SamplerStates[0];
            if (clipped == null) clipped = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
            bool began = false;
            Exception primary = null;
            try { target.End(); }
            catch (Exception error) { throw new PreviewRestoreFailure(null, error); }
            try
            {
                passClip = F5ControlRenderer.ContentClip(clip, matrix, oldScissor);
                device.ScissorRectangle = passClip;
                target.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, clipped, null, matrix);
                began = true; batch = target; passMatrix = matrix; draw();
            }
            catch (Exception error) { primary = error; throw; }
            finally
            {
                // A page error may be retired locally only when the vanilla
                // continuation is intact. Preserve both errors on hand-back.
                batch = null;
                Exception cleanup = null;
                try { if (began) target.End(); }
                catch (Exception error) { cleanup = error; }
                try { device.ScissorRectangle = oldScissor; }
                catch (Exception error) { if (cleanup == null) cleanup = error; }
                try { device.RasterizerState = oldRasterizer; }
                catch (Exception error) { if (cleanup == null) cleanup = error; }
                try { device.BlendState = oldBlend; }
                catch (Exception error) { if (cleanup == null) cleanup = error; }
                try { device.DepthStencilState = oldDepth; }
                catch (Exception error) { if (cleanup == null) cleanup = error; }
                try { device.SamplerStates[0] = oldSampler; }
                catch (Exception error) { if (cleanup == null) cleanup = error; }
                try { target.Begin(SpriteSortMode.Deferred, oldBlend, oldSampler, oldDepth, oldRasterizer, null, Main.UIScaleMatrix); }
                catch (Exception error) { if (cleanup == null) cleanup = error; }
                if (cleanup != null && !(primary is PreviewRestoreFailure))
                    throw new PreviewRestoreFailure(primary, cleanup);
            }
        }
        internal void ImeCaret(F5Rect field, F5Rect caret, bool pinHorizontal = false)
        {
            if (Main.instance == null) return;
            // Work against the scissor of this draw pass, including the caller's
            // clip. The candidate and the caret use the same visible pixels.
            if (!F5ControlRenderer.ProjectImeCaret(field, caret, passClip, passMatrix, Main.UIScaleMatrix,
                pinHorizontal, out var visible, out var anchor)) return;
            Fill(visible, Color.White);
            Main.instance.SetIMEPanelAnchor(anchor, 0);
        }
        internal void Panel(F5Rect rect) { F5ControlRenderer.Panel(batch, pixel, surface, rect); }
        internal void PointImages(Action draw)
        {
            // This nested pass belongs to Pass above. Deferred Begin does not
            // install device states immediately, so reading SamplerStates before
            // End cannot recover its requested LinearClamp continuation.
            batch.End();
            try
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, clipped, null, passMatrix);
                draw();
            }
            finally
            {
                batch.End();
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, clipped, null, passMatrix);
            }
        }
        internal void Divider(F5Rect rect) { Fill(rect, Color.White * .35f); }
        internal void Label(F5Element element) { F5ControlRenderer.Text(batch, font, element, Color.White, ScaledTextOutline); }
        internal void Label(F5Element element, float x, float y, Color? ink = null) { F5ControlRenderer.Text(batch, font, element, ink ?? Color.White, ScaledTextOutline, x, y); }
        internal void Label(F5Element element, Color ink) { F5ControlRenderer.Text(batch, font, element, ink, ScaledTextOutline); }
        internal void Button(F5Element element, bool selected, bool enabled, bool off, bool hovered, bool pressed = false)
        { F5ControlRenderer.Button(batch, pixel, surface, font, element, hovered, enabled, selected ? (Color?)(off ? Color.IndianRed : Color.LightGreen) : null, subduedWhenDisabled: true, pressed: pressed, transform: passMatrix, scaledOutline: ScaledTextOutline); }
        internal void CloseButton(F5Rect rect, bool hovered, bool pressed = false, bool enabled = true)
        {
            // Keep one local glyph per renderer. Dragging and hovering only
            // change the draw offset/tint, never the measured control.
            if (closeButton == null || closeButton.Rect.Width != rect.Width || closeButton.Rect.Height != rect.Height ||
                closeScaledOutline != ScaledTextOutline)
            {
                closeScaledOutline = ScaledTextOutline;
                closeButton = F5Layout.CloseButton(new F5Rect(0, 0, rect.Width, rect.Height), Measure("X"), closeScaledOutline);
            }
            F5ControlRenderer.Button(batch, pixel, surface, font, closeButton, hovered, enabled, null, rect.X, rect.Y,
                subduedWhenDisabled: true, pressed: pressed, transform: passMatrix, scaledOutline: ScaledTextOutline);
        }
        // Permissions always project their stored value. Candidate callers
        // draw only selected entries, after icons, and never supply a red state.
        internal void ItemUnderline(F5Rect rect, bool allowed = true)
        { Fill(F5Layout.ItemUnderline(rect, passMatrix), allowed ? Color.LightGreen : Color.IndianRed); }
        internal void LabelUnderline(F5Element label)
        { Fill(F5Layout.LabelUnderline(label.Rect, passMatrix), Color.LightGreen); }
        internal void ItemButton(F5Rect rect, bool enabled, bool hovered)
        { DrawItemButton(rect, enabled, hovered, 2); }
        internal void CompactItemButton(F5Rect rect, bool enabled, bool hovered)
        { DrawItemButton(rect, enabled, hovered, 1); }
        private void DrawItemButton(F5Rect rect, bool enabled, bool hovered, float inset)
        {
            // Inset only the borrowed skin. Icon fitting and input still use
            // the full card, so tighter frames never shrink or clip the item.
            var frame = new F5Rect(rect.X + inset, rect.Y + inset, rect.Width - 2 * inset, rect.Height - 2 * inset);
            UiSurface.Panel(batch, pixel, frame, surface,
                enabled && hovered ? Color.White : !enabled ? new Color(165, 165, 165) : new Color(220, 220, 220), fractionalSurface: true);
        }
        internal void Text(string text, F5Rect rect, Color color, float scale = .7f)
        {
            if (string.IsNullOrEmpty(text)) return;
            F5Size size = Measure(text);
            float border = ScaledTextOutline ? scale : 2;
            // Clip labels by measured glyphs, retaining the established readable
            // scale. Never shrink a resource-pack font to hide a geometry bug.
            if (size.Width * scale > rect.Width - 2 * border)
            {
                int low = 0, high = text.Length;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    if (Measure(text.Substring(0, SafeTextPrefix(text, mid)) + "…").Width * scale <= rect.Width - 2 * border) low = mid;
                    else high = mid - 1;
                }
                text = text.Substring(0, SafeTextPrefix(text, low)) + "…";
                size = Measure(text);
            }
            var origin = new Vector2(rect.X + border - size.OffsetX * scale,
                rect.Y + (rect.Height - size.Height * scale) / 2 - size.OffsetY * scale);
            if (ScaledTextOutline) F5ControlRenderer.DrawScaledOutline(batch, font, text, origin, color, scale);
            else Utils.DrawBorderStringFourWay(batch, font, text, origin.X, origin.Y, color, Color.Black, Vector2.Zero, scale);
        }
        private static int SafeTextPrefix(string text, int length) => length > 0 && Char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
        internal void Item(int type, F5Rect rect)
        {
            if (type <= 0 || type >= TextureAssets.Item.Length) return;
            Main.instance.LoadItem(type);
            Texture2D texture = TextureAssets.Item[type]?.Value;
            PreparedItem(type, texture, rect);
        }
        internal void PreparedItem(int type, Texture2D texture, F5Rect rect)
        { PreparedItemTinted(type, texture, rect, Color.White); }

        internal void PreparedItemTinted(int type, Texture2D texture, F5Rect rect, Color tint)
        {
            if (texture == null || texture.IsDisposed) return;
            Rectangle frame = Main.itemAnimations[type] == null ? texture.Bounds : Main.itemAnimations[type].GetFrame(texture);
            float scale = Math.Min(1, Math.Min((rect.Width - 4) / frame.Width, (rect.Height - 4) / frame.Height));
            batch.Draw(texture, new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), frame, tint, 0,
                new Vector2(frame.Width / 2f, frame.Height / 2f), scale, SpriteEffects.None, 0);
        }
        internal void Selection(F5Rect r)
        {
            var color = Color.LightGreen;
            // A short downstroke and tapering upsweep read as one light check;
            // selection remains a corner mark, without a second border or fill.
            Stroke(new Vector2(r.Right - 13, r.Y + 6), new Vector2(r.Right - 10, r.Y + 10), color, 2);
            Stroke(new Vector2(r.Right - 10, r.Y + 10), new Vector2(r.Right - 6, r.Y + 6), color, 2.3f);
            Stroke(new Vector2(r.Right - 6, r.Y + 6), new Vector2(r.Right - 3, r.Y + 2), color, 1.5f);
        }
        internal void Cross(F5Rect r, bool enabled)
        {
            // Compact removal controls and missing stock keep the red symbol.
            // Drawing is inset; the caller retains the complete hit area.
            var color = enabled ? new Color(255, 92, 92) : new Color(146, 68, 68);
            Stroke(new Vector2(r.X + 6, r.Y + 5.5f), new Vector2(r.Right - 6.5f, r.Bottom - 6), color, 1.6f);
            Stroke(new Vector2(r.Right - 5.5f, r.Y + 6), new Vector2(r.X + 5.5f, r.Bottom - 6), color, 1.5f);
        }
        // Scale is relative to the sampled source, not a destination size.
        // MagicPixel can be a tall texture (and can be replaced by a pack), so
        // both primitives must sample one texel before applying logical lengths.
        private void Fill(F5Rect r, Color color)
        { batch.Draw(pixel, new Vector2(r.X, r.Y), new Rectangle(0, 0, 1, 1), color, 0, Vector2.Zero, new Vector2(r.Width, r.Height), SpriteEffects.None, 0); }
        private void Stroke(Vector2 a, Vector2 b, Color color, float thickness)
        { Vector2 d = b - a; batch.Draw(pixel, a, new Rectangle(0, 0, 1, 1), color, (float)Math.Atan2(d.Y, d.X), new Vector2(0, .5f), new Vector2(d.Length(), thickness), SpriteEffects.None, 0); }
        public void Dispose() { if (clipped != null) { clipped.Dispose(); clipped = null; } }
    }
}
