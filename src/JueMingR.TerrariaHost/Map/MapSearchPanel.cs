using System;
using JueMingR.Features.Exploration;
using JueMingR.Features.Text;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Guidance;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Map
{
    internal enum SearchAction { None, Field, Clear, Find, Track, Previous, Next, Locate, Stop, Frame }

    internal readonly struct MapSearchHit
    {
        internal readonly SearchAction Action;
        internal readonly F5Rect Rect;
        internal readonly TrackedLocation Row;
        internal readonly MapSearchTarget Target;
        internal MapSearchHit(SearchAction action, F5Rect rect, MapSearchTarget target = null, TrackedLocation row = null)
        { Action = action; Rect = rect; Target = target; Row = row; }
        internal bool Matches(MapSearchHit other) => Action == other.Action && Target == other.Target && Row == other.Row;
    }

    // Physical map pixels. Only the owning layer publishes this geometry
    // after the native draw succeeds, including when several Updates share it.
    internal sealed class MapSearchPanel
    {
        private static readonly string[] Numbers = { "1", "2", "3" };
        private static readonly string[,] Pages = { { "1 / 1", "1 / 2", "1 / 3" }, { null, "2 / 2", "2 / 3" }, { null, null, "3 / 3" } };
        private readonly MapSearchHit[] hits = new MapSearchHit[12];
        private readonly F5Element[] buttons = new F5Element[12];
        private readonly MapSearchFrames frames = new MapSearchFrames();
        private readonly GuidanceText[] names = { new GuidanceText(), new GuidanceText(), new GuidanceText() };
        private readonly GuidanceText[] distances = { new GuidanceText(), new GuidanceText(), new GuidanceText() };
        private readonly GuidanceText[] numbers = { new GuidanceText(), new GuidanceText(), new GuidanceText() };
        private readonly GuidanceText page = new GuidanceText();
        private readonly GuidanceText hint = new GuidanceText();
        private F5Element status;
        private readonly SingleLineEditView field = new SingleLineEditView();
        private readonly UiTextMetrics metrics = new UiTextMetrics();
        private TextEditBuffer measured;
        private long revision, caret;
        private string composing;
        private float layoutScale, textScale;
        private int count;
        internal F5Rect Bounds { get; private set; }
        internal DynamicSpriteFont Font { get; private set; }
        internal Vector2? ImeAnchor { get; private set; }
#if DEBUG
        internal int FieldLayouts, ButtonLayouts;
#endif

        internal MapSearchHit Hit(float x, float y)
        {
            if (!Bounds.Contains(x, y)) return frames.Hit(x, y);
            for (int i = 0; i < count; i++)
                if (hits[i].Rect.Contains(x, y)) return hits[i];
            return default;
        }

        private F5Size Measure(string value, float scale)
        {
            var size = metrics.Measure(Font, value);
            return new F5Size(size.Width * scale + 4, size.Height * scale + 4, size.OffsetX * scale - 2, size.OffsetY * scale - 2);
        }

        internal bool Draw(MapView view, MapSearchSession search, HostInputState input, TextEditBuffer draft,
            bool editing, string composition, string error, MapSearchHit pressed)
        {
            ImeAnchor = null;
            var font = FontAssets.MouseText?.Value;
            var pixel = TextureAssets.MagicPixel?.Value;
            if (font == null || pixel == null || pixel.IsDisposed || view.Width < 370) return false;

            // Like the landmark bar, size this in physical map pixels. Only
            // shrink to fit a small viewport. UI scale still applies to the
            // native IME anchor, not to the panel or its hit rectangles.
            const float top = 42, panelWidth = 348, firstRow = 48, compactHeight = firstRow + 5 * 32, minimumScale = .6f;
            float room = view.Height - 12;
            float scale = Math.Min(1, (view.Width - 24) / panelWidth);
            // Where the bar crosses the map center, leave the focused 24px
            // frame and its 22px number visible. Tighten the five secondary rows
            // before shrinking the input. Keep a usable minimum on tiny views.
            if (12 + panelWidth * scale > view.Width / 2f - 16)
                room = Math.Min(room, Math.Max(top + compactHeight * minimumScale, view.Height / 2f - 36));
            scale = Math.Min(scale, (room - top) / compactHeight);
            if (!(scale >= minimumScale)) return false;
            float step = Math.Min(38 * scale, (room - top - firstRow * scale) / 5);
            if (!ReferenceEquals(Font, font) || layoutScale != scale)
            {
                Font = font;
                layoutScale = scale;
                textScale = .92f * scale;
                Array.Clear(buttons, 0, buttons.Length);
                status = null;
                measured = null;
            }
            var selection = search.Selection;
            frames.Draw(view, selection, pixel, font);
            var batch = Main.spriteBatch;
            var skin = TextureAssets.InventoryBack?.Value;
            var tracks = selection.Tracking;
            bool bar = search.Bar, hasResults = bar && selection.Selected != null;
            float width = panelWidth * scale, height = bar ? 36 * scale : step - 4 * scale, y = top + 6 * scale;
            string message = !bar ? null : editing ? error ?? draft.Error ?? search.Message : search.Message;
            int rows = tracks.Count + (bar ? 1 : 0) + (hasResults ? 1 : 0) + (message != null ? 1 : 0);
            Bounds = new F5Rect(12, top, width, height + 12 * scale + (rows - 1) * step);
            UiSurface.Panel(batch, pixel, Bounds, skin, Color.White, fractionalSurface: true);
            int mx = input.PhysicalMapX, my = input.PhysicalMapY;
            if (Bounds.Contains(Main.mouseX, Main.mouseY)) view.HoverOwner = this;
            count = 0;
            float left = Bounds.X + 6 * scale, right = Bounds.Right - 6 * scale;
            if (bar)
            {
                var rect = new F5Rect(left, y, 178 * scale, height);
                hits[count++] = new MapSearchHit(SearchAction.Field, rect);
                DrawField(draft, editing, composition, rect, pixel, skin, scale, view);
                Add(SearchAction.Clear, right - 154 * scale, 34);
                Add(SearchAction.Find, right - 116 * scale, 56);
                Add(SearchAction.Track, right - 56 * scale, 56, selection.Selected);
                y += 40 * scale;
                height = step - 4 * scale;
                if (hasResults)
                {
                    var list = selection.Matches;
                    int index = 0;
                    while (list[index] != selection.Selected) index++;
                    Add(SearchAction.Previous, left, 44, list[(index + list.Count - 1) % list.Count]);
                    Add(SearchAction.Next, left + 124 * scale, 44, list[(index + 1) % list.Count]);
                    page.Prepare(font, Pages[index, list.Count - 1], textScale, 76 * scale);
                    page.Draw(batch, new Vector2(left + 84 * scale - page.Width / 2, y + (height - page.Height) / 2), Matrix.Identity, Color.White);
                    y += step;
                }
                if (message != null)
                {
                    // The capacity message includes the remedy. Fit the whole
                    // line to the current font instead of ellipsizing its end.
                    if (status == null || status.Text != message || status.Rect.Y != y)
                    {
                        var raw = metrics.Measure(font, message);
                        float size = Math.Min(textScale, (right - left - 4) / Math.Max(1, raw.Width));
                        var ink = new F5Size(raw.Width * size, raw.Height * size, raw.OffsetX * size, raw.OffsetY * size);
                        status = new F5Element(F5ElementKind.Text, new F5Rect(left + 2, y, right - left, height), message, ink, size, F5Command.None);
                    }
                    F5ControlRenderer.Text(batch, font, status, Color.LightYellow, scaledOutline: true, y: (height - status.TextSize.Height) / 2);
                    y += step;
                }
            }
            for (int i = 0; i < tracks.Count; i++)
            {
                var track = tracks[i];
                Add(SearchAction.Locate, left, 142, track.Target, track);
                Add(SearchAction.Stop, right - 94 * scale, 94, null, track);
                numbers[i].Prepare(font, Numbers[i], textScale, 24);
                names[i].Prepare(font, track.Target.Name, .88f * scale, 118 * scale);
                distances[i].Prepare(font, track.DistanceText, .88f * scale, 90 * scale);
                numbers[i].Draw(batch, new Vector2(left + 12 * scale - numbers[i].Width / 2, y + (height - numbers[i].Height) / 2), Matrix.Identity, Color.LightGreen);
                names[i].Draw(batch, new Vector2(left + 24 * scale, y + (height - names[i].Height) / 2), Matrix.Identity,
                    track.Target.Visible ? hits[count - 2].Rect.Contains(mx, my) ? Color.Yellow : Color.LightGreen : Color.Gray);
                distances[i].Draw(batch, new Vector2(right - 100 * scale - distances[i].Width, y + (height - distances[i].Height) / 2), Matrix.Identity, Color.White);
                y += step;
            }
            Array.Clear(hits, count, hits.Length - count);
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                string label;
                switch (hit.Action)
                {
                    case SearchAction.Clear: label = "×"; break;
                    case SearchAction.Find: label = "搜索"; break;
                    case SearchAction.Track: label = "追踪"; break;
                    case SearchAction.Previous: label = "<"; break;
                    case SearchAction.Next: label = ">"; break;
                    case SearchAction.Stop: label = "停止追踪"; break;
                    default: continue;
                }
                var button = buttons[i];
                if (button == null || button.Text != label || button.Rect.X != hit.Rect.X || button.Rect.Y != hit.Rect.Y ||
                    button.Rect.Height != hit.Rect.Height)
                {
                    buttons[i] = button = new F5Element(F5ElementKind.Button, hit.Rect, label, Measure(label, textScale), textScale, F5Command.None);
#if DEBUG
                    ButtonLayouts++;
#endif
                }
                bool enabled = hit.Action != SearchAction.Track || hasResults;
                F5ControlRenderer.Button(batch, pixel, skin, font, button, hit.Rect.Contains(mx, my), enabled, null,
                    subduedWhenDisabled: true, pressed: pressed.Matches(hit), transform: Matrix.Identity);
            }
            return true;

            void Add(SearchAction action, float x, float w, MapSearchTarget target = null, TrackedLocation row = null)
            {
                hits[count++] = new MapSearchHit(action, new F5Rect(x, y, w * scale, height), target, row);
            }
        }

        // The shared editor supplies the F5 default scale. The physical map
        // uses its own scale for every measured prefix, including composition.
        private F5Size MeasureField(string value, float _) => value.Length == 0 ? default : Measure(value, textScale);

        private void DrawField(TextEditBuffer draft, bool editing, string composition, F5Rect rect,
            Texture2D pixel, Texture2D skin, float scale, MapView frame)
        {
            float padding = 7 * scale;
            if (measured != draft || revision != draft.Revision || caret != draft.CaretRevision || composing != composition)
            {
                field.Prepare(draft, composition, rect.Width - 2 * padding, MeasureField);
                measured = draft;
                revision = draft.Revision;
                caret = draft.CaretRevision;
                composing = composition;
#if DEBUG
                FieldLayouts++;
#endif
            }
            var batch = Main.spriteBatch;
            UiSurface.Panel(batch, pixel, rect, skin, editing ? Color.White : new Color(208, 208, 208), fractionalSurface: true);
            if (!editing && field.Text.Length == 0)
            {
                hint.Prepare(Font, "物块或 NPC 名称", textScale, rect.Width - 2 * padding);
                hint.Draw(batch, new Vector2(rect.X + (rect.Width - hint.Width) / 2, rect.Y + (rect.Height - hint.Height) / 2), Matrix.Identity, Color.LightGray);
                return;
            }

            float start = rect.X + padding;
            var source = new Rectangle(0, 0, 1, 1);
            int height = (int)Math.Round(30 * scale), y = (int)Math.Round(rect.Y + (rect.Height - height) / 2);
            int Position(float offset) => (int)Math.Round(start + offset);
            if (editing && field.SelectionRight > field.SelectionLeft)
            {
                int left = Position(field.SelectionLeft);
                batch.Draw(pixel, new Rectangle(left, y, Position(field.SelectionRight) - left, height), source, Color.White * .32f);
            }
            F5ControlRenderer.DrawScaledOutline(batch, Font, field.Text,
                new Vector2(start - field.Size.OffsetX, rect.Y + (rect.Height - field.Size.Height) / 2 - field.Size.OffsetY), Color.White, textScale);
            if (!editing) return;
            int x = Position(field.Caret), width = Math.Max(1, (int)Math.Round(2 * scale));
            batch.Draw(pixel, new Rectangle(x, y, width, height), source, Color.White);
            if (F5ControlRenderer.TryImeAnchor(new F5Rect(x, y, width, height), rect, Matrix.Identity, frame.UiMatrix, out var anchor))
                ImeAnchor = anchor;
        }

        internal void Invalidate()
        {
            Array.Clear(hits, 0, hits.Length);
            frames.Clear();
            ImeAnchor = null;
            count = 0;
            measured = null;
        }
    }
}
