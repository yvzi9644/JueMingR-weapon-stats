using System;
using System.Collections.Generic;
namespace JueMingR.TerrariaHost.F5
{
    internal enum F5NameStyle { Standard, Hidden }
    // The module owns this static metadata. An identity does not require a
    // registered hotkey, and a description never carries an executable command.
    internal sealed class F5RowDescription
    {
        internal readonly string Id, Text;
        internal readonly F5NameStyle NameStyle;
        internal F5RowDescription(string id, string text, F5NameStyle nameStyle = F5NameStyle.Standard)
        { Id = id; Text = text; NameStyle = nameStyle; }
    }
    // Shared row geometry; callers own commands and cache border-inclusive metrics.
    // Tall buttons reserve 12 logical units beyond measured ink/border bounds:
    // even native 50% UI then fits two device rows, ceil slack and inner padding.
    internal sealed class F5RowLayout
    {
        internal const float HotkeySlotWidth = 22;
        internal const float GroupGap = 6;
        private const float GroupBottomPadding = 6;
        private readonly List<F5Element> elements;
        private readonly Func<string, float, F5Size> TextSize;
        internal F5RowLayout(List<F5Element> elements, Func<string, float, F5Size> measure)
        { this.elements = elements; TextSize = measure; }
        // Call after this feature's logical body is complete, before composing
        // the next feature. Body bottom excludes its old row/grid trailing gap.
        // Keep the original header controls/name bounds and project this full
        // decorative rectangle; clipping it here would invent nine-slice ends.
        internal static F5Element CompleteGroup(F5Element header, float bodyBottom)
        {
            var r = header.Rect;
            float bottom = bodyBottom > r.Bottom ? bodyBottom + GroupBottomPadding : r.Bottom;
            return new F5Element(F5ElementKind.Panel, new F5Rect(r.X, r.Y, r.Width, bottom - r.Y),
                null, default(F5Size), 0, F5Command.None);
        }
        // The divider occupies the original header's final logical pixel.
        // For a single-band row its edge center and the top edge center bracket
        // the original name/button center; placing it in the body gap made the
        // band taller only below controls. Wrapped rows use the full header end.
        // Body origin, group height, commands, hints and resources stay unchanged.
        internal static F5Element GroupDivider(F5Element header)
        {
            var r = header.Rect;
            return new F5Element(F5ElementKind.Divider,
                new F5Rect(r.X + 12, r.Bottom - 1, r.Width - 24, 1),
                null, default(F5Size), 0, F5Command.None);
        }
        internal void Row(ref float y, float x, float width, string label, string[] actions, Func<string, F5Command> commandFor = null, F5RowDescription description = null, float fieldWidth = 120)
        {
            float actionWidth = 0;
            foreach (string action in actions)
            {
                if (action == null) { actionWidth += fieldWidth + 4; continue; }
                if (action == "键") { actionWidth += HotkeySlotWidth + 4; continue; }
                F5Size size = TextSize(action, 0.70f);
                actionWidth += Math.Max(30, size.Width + 16) + 4;
            }
            if (actions.Length > 0) actionWidth -= 4;
            bool below = actionWidth > width - 120;
            float textWidth = below || actions.Length == 0 ? width - 16 : width - actionWidth - 28;
            int panel = elements.Count;
            Panel(new F5Rect(x, y, width, 34));
            int firstText = elements.Count;
            float labelY = y + 4;
            TextLines(label, x + 8, ref labelY, textWidth, 0.75f);
            float textHeight = labelY - 1 - (y + 4);
            float buttonHeight = 30;
            foreach (string action in actions)
                if (action != null && action != "键") buttonHeight = Math.Max(buttonHeight, TextSize(action, 0.70f).Height + 12);
            float rowHeight = Math.Max(38, Math.Max(textHeight, below ? 0 : buttonHeight) + 8);
            float shift = (rowHeight - textHeight) / 2 - 4;
            for (int i = firstText; i < elements.Count; i++)
            {
                F5Element text = elements[i];
                var rect = text.Rect.Offset(0, shift);
                // Padding follows each measured line, bounded by its name column.
                // Blank row space and buttons on the next line remain separate.
                var hintRect = new F5Rect(Math.Max(x + 6, rect.X - 2), rect.Y - 2,
                    Math.Min(textWidth + 2, rect.Width + 4), rect.Height + 4);
                elements[i] = new F5Element(text.Kind, rect, text.Text,
                    text.TextSize, text.TextScale, text.Command, description: description, hintRect: hintRect);
            }
            float end = y + rowHeight;
            if (actions.Length > 0)
            {
                float buttonY = below ? end + 2 : y + (rowHeight - buttonHeight) / 2;
                Buttons(ref buttonY, below ? x + 8 : x + width - 8 - actionWidth,
                    below ? width - 16 : actionWidth, actions, commandFor, fieldWidth);
                if (below) end = buttonY;
            }
            elements[panel] = new F5Element(F5ElementKind.Panel, new F5Rect(x, y, width, end - y), null, default(F5Size), 0, F5Command.None);
            y = end + 6;
        }

        internal void Buttons(ref float y, float x, float width, string[] labels, Func<string, F5Command> commandFor = null, float fieldWidth = 120)
        {
            float cursor = x, rowHeight = 30;
            foreach (string label in labels)
                if (label != null && label != "键") rowHeight = Math.Max(rowHeight, TextSize(label, 0.70f).Height + 12);
            foreach (string label in labels)
            {
                bool hotkey = label == "键";
                F5Size size = label == null || hotkey ? default(F5Size) : TextSize(label, 0.70f);
                float w = label == null ? fieldWidth : hotkey ? HotkeySlotWidth : Math.Max(30, size.Width + 16), h = rowHeight;
                if (w > width) throw new InvalidOperationException("F5 button text exceeds its available column.");
                if (cursor > x && cursor + w > x + width + 0.01f) { y += rowHeight + 4; cursor = x; }
                F5Command command = commandFor == null ? F5Command.None : commandFor(label);
                elements.Add(new F5Element(label == null ? F5ElementKind.Field : hotkey ? F5ElementKind.Hotkey : F5ElementKind.Button,
                    new F5Rect(cursor, y, w, h), hotkey ? null : label, size, 0.70f, command));
                cursor += w + 4;
            }
            y += rowHeight + 4;
        }

        private void Panel(F5Rect rect)
        { elements.Add(new F5Element(F5ElementKind.Panel, rect, null, default(F5Size), 0, F5Command.None)); }

        internal void TextLines(string text, float x, ref float y, float width, float scale)
        {
            string remaining = text;
            while (remaining.Length > 0)
            {
                int count = remaining.Length;
                while (count > 0 && TextSize(remaining.Substring(0, count), scale).Width > width) count--;
                if (count == 0) throw new InvalidOperationException("F5 font cannot fit a readable character.");
                string line = remaining.Substring(0, count);
                F5Size size = TextSize(line, scale);
                elements.Add(new F5Element(F5ElementKind.Text, new F5Rect(x, y, size.Width, size.Height), line, size, scale, F5Command.None));
                y += size.Height + 1;
                remaining = remaining.Substring(count);
            }
        }

    }
}
