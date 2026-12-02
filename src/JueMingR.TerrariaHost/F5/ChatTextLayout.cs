using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JueMingR.Features.Text;
using ReLogic.Graphics;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed class ChatTextLayout
    {
        internal sealed class Line
        {
            internal int Start, End;
            internal F5Element Label;
        }

        private readonly List<Line> lines = new List<Line>();
        internal IReadOnlyList<Line> Lines => lines;
        internal string Text { get; }
        internal float Height { get; private set; }

        internal ChatTextLayout(string text, DynamicSpriteFont font, float scale, float width, float lineHeight,
            Func<string, float, F5Size> measure, ChatTextLayout previous)
        {
            Text = DisplayText(text);
            var boundaries = TextElements.Boundaries(Text);
            int at = 0;
            if (previous != null && previous.lines.Count > 2 && Text.StartsWith(previous.Text, StringComparison.Ordinal))
            {
                // Appending can extend the final grapheme or change the last
                // wrap point. Keep only rows before that open part of the stream.
                int keep = previous.lines.Count - 2;
                int index = Array.BinarySearch(boundaries, previous.lines[keep].Start);
                if (index >= 0)
                {
                    lines.AddRange(previous.lines.GetRange(0, keep));
                    Height = lines[keep - 1].Label.Rect.Bottom;
                    at = index;
                }
            }
            while (at < boundaries.Length - 1)
            {
                int end = at;
                float pen = 0;
                while (end < boundaries.Length - 1)
                {
                    int start = boundaries[end], next = boundaries[end + 1];
                    if (Text[start] == '\r' || Text[start] == '\n') break;
                    if (end > at && next - boundaries[at] > TextElements.MaximumElementUnits) break;
                    float advance = font == null ? pen + measure(Text.Substring(start, next - start), scale).Width / scale
                        : ChatDraftLayout.Advance(font, Text, start, next, end == at, pen);
                    if (end > at && advance * scale > width) break;
                    pen = advance;
                    end++;
                }

                // The native pen limits the candidate. Verify actual outlined
                // ink, including bearings and cropping, before committing the row.
                int offset = boundaries[at];
                string value = Text.Substring(offset, boundaries[end] - offset);
                F5Size size = measure(value, scale);
                if (size.Width > width && end > at + 1)
                {
                    int low = at + 1, high = end - 1;
                    while (low < high)
                    {
                        int mid = (low + high + 1) / 2;
                        if (measure(Text.Substring(offset, boundaries[mid] - offset), scale).Width <= width) low = mid;
                        else high = mid - 1;
                    }
                    end = low;
                    value = Text.Substring(offset, boundaries[end] - offset);
                    size = measure(value, scale);
                }
                // A single oversized custom-font grapheme still has to be
                // reachable. Fit that one element while keeping normal rows at
                // the chosen size.
                float usedScale = size.Width > width && value.Length != 0 ? scale * width / size.Width : scale;
                if (usedScale != scale) size = measure(value, usedScale);
                AddLine(offset, boundaries[end], value, size, usedScale);
                at = end;
                if (at < boundaries.Length - 1 && (Text[boundaries[at]] == '\r' || Text[boundaries[at]] == '\n'))
                {
                    at++;
                    if (at == boundaries.Length - 1) AddLine(Text.Length, Text.Length, "", default(F5Size), scale);
                }
            }
            if (lines.Count == 0) AddLine(0, 0, "", default(F5Size), scale);

            void AddLine(int start, int end, string value, F5Size size, float usedScale)
            {
                float height = Math.Max(lineHeight, size.Height + 2);
                var rect = new F5Rect(0, Height, size.Width, height);
                lines.Add(new Line { Start = start, End = end, Label = new F5Element(F5ElementKind.Text, rect, value, size, usedScale, F5Command.None) });
                Height += height;
            }
        }

        internal int FirstAt(float offset)
        {
            int lo = 0, hi = lines.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (lines[mid].Label.Rect.Bottom <= offset) lo = mid + 1; else hi = mid;
            }
            return Math.Min(lo, lines.Count - 1);
        }

        internal Line LineForOffset(int textOffset)
        {
            int lo = 0, hi = lines.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (lines[mid].Start <= textOffset) lo = mid; else hi = mid - 1;
            }
            return lines[lo];
        }

        private static string DisplayText(string text)
        {
            // Old or externally supplied records may be malformed. Isolate an
            // invalid scalar or oversized cluster here; history/copy retain the source.
            var safe = new StringBuilder(text.Length);
            int previous = -1, regionalRun = 0, elementStart = 0, elementLength = 0;
            for (int i = 0; i < text.Length;)
            {
                char ch = text[i];
                bool pair = Char.IsHighSurrogate(ch) && i + 1 < text.Length && Char.IsLowSurrogate(text[i + 1]);
                bool invalid = !pair && (Char.IsSurrogate(ch) || Char.IsControl(ch) && ch != '\r' && ch != '\n' && ch != '\t');
                int units = pair ? 2 : 1;
                int scalar = invalid ? 0xfffd : pair ? Char.ConvertToUtf32(ch, text[i + 1]) : ch;
                var category = invalid ? UnicodeCategory.OtherSymbol : CharUnicodeInfo.GetUnicodeCategory(text, i);
                if (!VisibleTextBoundary.Joins(previous, scalar, category, regionalRun))
                {
                    elementStart = safe.Length;
                    elementLength = 0;
                }
                int priorLength = elementLength;
                elementLength += units;
                if (elementLength <= TextElements.MaximumElementUnits)
                {
                    if (invalid) safe.Append('\ufffd'); else safe.Append(text, i, units);
                }
                else if (priorLength <= TextElements.MaximumElementUnits)
                {
                    safe.Length = elementStart;
                    safe.Append('\ufffd');
                }
                regionalRun = scalar >= 0x1f1e6 && scalar <= 0x1f1ff ? regionalRun + 1 : 0;
                previous = scalar;
                i += units;
            }
            return safe.ToString();
        }
    }
}
