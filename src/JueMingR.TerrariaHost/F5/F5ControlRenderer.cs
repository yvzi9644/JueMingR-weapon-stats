using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;

namespace JueMingR.TerrariaHost.F5
{
    internal static class F5ControlRenderer
    {
        // Content passes and name hit testing must agree on the last visible
        // pixel, including fractional UI scales and a narrower caller scissor.
        internal static Rectangle ContentClip(F5Rect view, Matrix matrix, Rectangle parent)
        {
            Vector2 a = Vector2.Transform(new Vector2(view.X, view.Y), matrix);
            Vector2 b = Vector2.Transform(new Vector2(view.Right, view.Bottom), matrix);
            var clip = new Rectangle((int)System.Math.Ceiling(a.X), (int)System.Math.Ceiling(a.Y),
                System.Math.Max(0, (int)System.Math.Floor(b.X) - (int)System.Math.Ceiling(a.X)),
                System.Math.Max(0, (int)System.Math.Floor(b.Y) - (int)System.Math.Ceiling(a.Y)));
            return Rectangle.Intersect(parent, clip);
        }
        internal static F5Rect LogicalClip(Rectangle clip, Matrix matrix)
        {
            var inverse = Matrix.Invert(matrix);
            var a = Vector2.Transform(new Vector2(clip.Left, clip.Top), inverse);
            var b = Vector2.Transform(new Vector2(clip.Right, clip.Bottom), inverse);
            return new F5Rect(a.X, a.Y, b.X - a.X, b.Y - a.Y);
        }
        internal static bool TryImeAnchor(F5Rect caret, F5Rect clip, Matrix frozen, Matrix currentUi, out Vector2 anchor)
        {
            anchor = default(Vector2);
            if (!(caret.Width > 0 && caret.Height > 0 && caret.X >= clip.X && caret.Right <= clip.Right &&
                caret.Y >= clip.Y && caret.Bottom <= clip.Bottom && frozen.M11 > 0 && currentUi.M11 > 0)) return false;
            var physical = Vector2.Transform(new Vector2(caret.X, caret.Bottom), frozen);
            var logical = Vector2.Transform(physical, Matrix.Invert(currentUi));
            // The native candidate panel applies its 32-unit offset in UI coordinates.
            anchor = new Vector2(logical.X, logical.Y + 32);
            return !float.IsNaN(anchor.X) && !float.IsNaN(anchor.Y) && !float.IsInfinity(anchor.X) && !float.IsInfinity(anchor.Y);
        }
        internal static bool ProjectImeCaret(F5Rect field, F5Rect caret, Rectangle scissor, Matrix drawn, Matrix native,
            bool pinHorizontal, out F5Rect visible, out Vector2 anchor)
        {
            visible = default(F5Rect);
            anchor = default(Vector2);
            if (!(caret.Width > 0 && caret.Height > 0 && drawn.M11 > 0 && drawn.M22 > 0 && native.M11 > 0 && native.M22 > 0)) return false;
            var clip = ContentClip(field, drawn, scissor);
            if (clip.Width <= 0 || clip.Height <= 0) return false;
            var start = Vector2.Transform(new Vector2(caret.X, caret.Y), drawn);
            var end = Vector2.Transform(new Vector2(caret.Right, caret.Bottom), drawn);
            int x = (int)Math.Floor(start.X), top = (int)Math.Floor(start.Y);
            int width = Math.Max(1, (int)Math.Ceiling(end.X - start.X));
            if (pinHorizontal)
            {
                // An end-of-line caret may reach its own field edge. Pin to the
                // field, never to the edge of a parent which obscures the caret.
                int left = (int)Math.Ceiling(field.X * drawn.M11 + drawn.M41);
                int right = (int)Math.Floor(field.Right * drawn.M11 + drawn.M41);
                x = Math.Max(left, Math.Min(x, right - width));
            }
            var pixels = Rectangle.Intersect(clip, new Rectangle(x, top, width, (int)Math.Ceiling(end.Y) - top));
            if (pixels.Width <= 0 || pixels.Height <= 0) return false;
            visible = new F5Rect((pixels.Left - drawn.M41) / drawn.M11, (pixels.Top - drawn.M42) / drawn.M22,
                pixels.Width / drawn.M11, pixels.Height / drawn.M22);
            // Native candidate placement consumes current UI units, even if the
            // prepared draw pass still uses the previous scale after a resize.
            anchor = new Vector2((pixels.Left - native.M41) / native.M11, (pixels.Bottom - native.M42) / native.M22 + 32);
            return true;
        }
        // Tracks the most recently drawn full-width feature row panel within a frame so
        // static F5 pages AND dynamic pages (Items / Recovery / Fishing / Misc / Blueprint)
        // automatically receive the same 3px Emerald/Slate left status lamp bar.
        private static SpriteBatch lastRowBatch;
        private static F5Rect lastRowRect;
        private static bool lastRowLampDrawn;

        internal static void TrackRowPanel(SpriteBatch batch, F5Rect rect)
        {
            if (rect.Width >= 360f && rect.Height >= 24f)
            {
                lastRowBatch = batch;
                lastRowRect = rect;
                lastRowLampDrawn = false;
            }
            else
            {
                lastRowBatch = null;
                lastRowRect = default(F5Rect);
                lastRowLampDrawn = false;
            }
        }

        internal static void Panel(SpriteBatch batch, Texture2D pixel, Texture2D skin, F5Rect rect)
        {
            UiSurface.Panel(batch, pixel, rect, skin, new Color(232, 232, 232));
            TrackRowPanel(batch, rect);
        }
        internal static void Text(SpriteBatch batch, DynamicSpriteFont font, F5Element element, Color color, bool scaledOutline = false, float x = 0, float y = 0)
        {
            var origin = new Vector2(x + element.Rect.X - element.TextSize.OffsetX, y + element.Rect.Y - element.TextSize.OffsetY);
            if (scaledOutline) DrawScaledOutline(batch, font, element.Text, origin, color, element.TextScale);
            else Utils.DrawBorderStringFourWay(batch, font, element.Text, origin.X, origin.Y, color, Color.Black, Vector2.Zero, element.TextScale);
        }
        // Same bounded native-font drawing as the library's small-text path.
        // Opt-in callers must measure this scale-sized expansion too; the old
        // F5/other Items surfaces retain their existing text policy by default.
        internal static void DrawScaledOutline(SpriteBatch batch, DynamicSpriteFont font, string text, Vector2 origin, Color color, float scale)
        {
            batch.DrawString(font, text, origin + new Vector2(-scale, 0), Color.Black, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            batch.DrawString(font, text, origin + new Vector2(scale, 0), Color.Black, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            batch.DrawString(font, text, origin + new Vector2(0, -scale), Color.Black, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            batch.DrawString(font, text, origin + new Vector2(0, scale), Color.Black, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            batch.DrawString(font, text, origin, color, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        }
        // Selection is a preference projection, independent of current execution
        // conditions. The owner supplies a real failure separately from selection.
        internal static void Button(SpriteBatch batch, Texture2D pixel, Texture2D skin, DynamicSpriteFont font,
            F5Element element, bool hovered, bool enabled, Color? selected, float x = 0, float y = 0, bool subduedWhenDisabled = false, bool pressed = false, Matrix? transform = null, bool scaledOutline = false)
        {
            F5Rect surface = F5Layout.ButtonSurface(element).Offset(x, y);
            bool isSelectedOn = selected.HasValue && selected.Value == Color.LightGreen;
            bool isSelectedOff = selected.HasValue && selected.Value == Color.IndianRed;
            bool isSelectedOther = selected.HasValue && !isSelectedOn && !isSelectedOff;

            Color bg;
            Color border;
            Color ink;

            if (subduedWhenDisabled && !enabled)
            {
                bg = UiTheme.BtnDisabledBg;
                border = UiTheme.BtnDisabledBorder;
                ink = UiTheme.TextMuted * 0.72f;
            }
            else if (enabled && pressed)
            {
                bg = UiTheme.BtnPressedBg;
                border = UiTheme.TopAccent;
                ink = UiTheme.TitleText;
            }
            else if (isSelectedOn)
            {
                bg = hovered && enabled ? UiTheme.BtnOnHoverBg : UiTheme.BtnOnBg;
                border = UiTheme.BtnOnBorder;
                ink = UiTheme.BtnOnText;
            }
            else if (isSelectedOff)
            {
                bg = hovered && enabled ? UiTheme.BtnOffHoverBg : UiTheme.BtnOffBg;
                border = UiTheme.BtnOffBorder;
                ink = UiTheme.BtnOffText;
            }
            else if (isSelectedOther)
            {
                bg = hovered && enabled ? UiTheme.BtnOtherHoverBg : UiTheme.NavActiveBg;
                border = selected.Value;
                ink = UiTheme.TitleText;
            }
            else if (enabled && hovered)
            {
                bg = UiTheme.BtnHoverBg;
                border = UiTheme.BtnHoverBorder;
                ink = UiTheme.TitleText;
            }
            else
            {
                bg = UiTheme.BtnIdleBg;
                border = UiTheme.BtnIdleBorder;
                ink = UiTheme.TextNormal;
            }

            UiTheme.DrawGlassPanel(batch, pixel, surface, bg, border, topAccent: false, chamfered: true);

            Matrix matrix = transform ?? Main.UIScaleMatrix;
            var label = F5Layout.ButtonLabel(element, matrix.M22).Offset(x, y);
            var origin = new Vector2(label.X - element.TextSize.OffsetX, label.Y - element.TextSize.OffsetY);
            if (scaledOutline) DrawScaledOutline(batch, font, element.Text, origin, ink, element.TextScale);
            else Utils.DrawBorderStringFourWay(batch, font, element.Text, origin.X, origin.Y, ink, Color.Black, Vector2.Zero, element.TextScale);

            if (!selected.HasValue) return;
            F5Rect line = F5Layout.ButtonUnderline(element, matrix, x, y);
            batch.Draw(pixel, new Vector2(line.X, line.Y), new Rectangle(0, 0, 1, 1),
                isSelectedOn ? UiTheme.BtnOnBorder : (isSelectedOff ? UiTheme.BtnOffBorder : selected.Value),
                0, Vector2.Zero, new Vector2(line.Width, line.Height), SpriteEffects.None, 0);

            // Auto-paint the 3px left status lamp on the enclosing feature row card
            // (works uniformly across all 12 F5 pages, static and dynamic alike).
            if ((isSelectedOn || isSelectedOff) &&
                !lastRowLampDrawn &&
                ReferenceEquals(lastRowBatch, batch) &&
                lastRowRect.Width >= 360f &&
                surface.X >= lastRowRect.X &&
                surface.Right <= lastRowRect.Right + 2f &&
                surface.Y >= lastRowRect.Y - 2f &&
                surface.Bottom <= lastRowRect.Bottom + 2f)
            {
                UiTheme.Fill(
                    batch,
                    pixel,
                    lastRowRect.X + 1f,
                    lastRowRect.Y + 4f,
                    3f,
                    Math.Max(8f, lastRowRect.Height - 8f),
                    isSelectedOn ? UiTheme.StatusOnBar : UiTheme.StatusOffBar);
                lastRowLampDrawn = true;
            }
        }
    }
}
