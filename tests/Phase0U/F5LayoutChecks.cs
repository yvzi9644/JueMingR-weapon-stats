using System;
using JueMingR.TerrariaHost.F5;

namespace Terraria
{
    internal static class F5LayoutChecks
    {
        internal static void Run()
        {
            AboutChecks.Run();
            var about = new F5Layout();
            about.Ensure(1920, 1080, 1, 5, new object(), Measure);
            if (about.Elements.Count == 0)
                throw new InvalidOperationException("About must display its real introduction and help entry.");
            UiTextMetricsChecks.Run();
            CheckRefinementContract();
            CheckVisualRows();
            CheckDeviceUnderlines();
            var layout = new F5Layout();
            var font = new object();
            layout.Ensure(1920, 1080, 1, 9, font, Measure);
            Equal(580, layout.Window.Width, "normal window width");
            Equal(740, layout.Window.Height, "normal window height");
            Equal(522, layout.Viewport.Width, "shared page viewport width");
            Equal(581, layout.Viewport.Height, "normal page viewport height");
            int generation = layout.Generation, measurements = layout.MeasurementCount;
            for (int i = 0; i < 100; i++) layout.Ensure(1920, 1080, 1, 9, font, Measure);
            Equal(generation, layout.Generation, "ordinary updates do not reflow");
            Equal(measurements, layout.MeasurementCount, "ordinary updates do not measure text");
            layout.Ensure(1920, 1080, 1, 9, new object(), Measure);
            Equal(generation, layout.Generation, "font replacement with identical metrics preserves layout");
            layout.Ensure(1920, 1080, 1, 9, new object(), text => new F5Size(text.Length * 18, 24, -3, 9));
            Equal(generation + 1, layout.Generation, "equal-size glyph offset change refreshes positioning");
            layout.Ensure(1920, 1080, 1, 9, new object(), text => new F5Size(text.Length * 20, 26));
            Equal(generation + 2, layout.Generation, "actual font metric change triggers one reflow");
            ValidateBounds(layout);
            layout.Ensure(1280, 720, 1.5f, 7, font, Measure);
            Equal(580, layout.Window.Width, "constrained window retains width");
            Equal(456, layout.Window.Height, "constrained viewport clips content only");
            Equal(297, layout.Viewport.Height, "constrained page viewport height");
            ValidateBounds(layout);
            for (int page = 0; page < 12; page++)
            { layout.Ensure(1280, 720, 1.5f, page, font, Measure); ValidateBounds(layout); }
            Console.WriteLine("PASS: Phase 0-U production layout geometry.");
        }

        private static void CheckRefinementContract()
        {
            var layout = new F5Layout();
            layout.Ensure(1920, 1080, 1, 9, new object(), Measure);
            F5Element row = null;
            F5Element previousButton = null;
            float ordinaryHeight = layout.Elements[0].Rect.Height;
            int keyboardSlots = 0, dividers = 0;
            bool afterDragon = false, beforePosition = true;
            foreach (F5Element element in layout.Elements)
            {
                if (element.Kind == F5ElementKind.Panel) { row = element; previousButton = null; }
                if (element.Kind == F5ElementKind.Button) previousButton = element;
                if (element.Kind.ToString() == "BiomeStatus")
                    throw new InvalidOperationException("Normal biome status must not retain a second-line layout element.");
                if (element.Text == "键") throw new InvalidOperationException("Hotkey entry must be artwork, not a text button.");
                if (element.Text == "显示龙蛋") afterDragon = true;
                if (element.Text == "调整信息窗位置") beforePosition = false;
                if (element.Kind.ToString() == "Divider")
                {
                    if (!afterDragon || !beforePosition || element.Command != F5Command.None)
                        throw new InvalidOperationException("Information divider must be inert between dragon egg and position controls.");
                    dividers++;
                }
                if (element.Kind.ToString() == "Hotkey")
                {
                    if (element.Command != F5Command.None || element.Text != null || row == null ||
                        element.Rect.Y < row.Rect.Y || element.Rect.Bottom > row.Rect.Bottom)
                        throw new InvalidOperationException("Artwork slot must stay in its row and have no hotkey business.");
                    keyboardSlots++;
                    Equal(22, element.Rect.Width, "compact keyboard hit slot");
                    Equal(row.Rect.Right - 8, element.Rect.Right, "keyboard group retains its right inset");
                    if (previousButton == null) throw new InvalidOperationException("Keyboard slot must follow its action buttons.");
                    Equal(4, element.Rect.X - previousButton.Rect.Right, "keyboard and preceding button keep separate hit areas");
                }
                if (element.Text == "群系显示")
                    Equal(ordinaryHeight, row.Rect.Height, "biome row has no special normal-status space");
            }
            Equal(1, dividers, "exactly one semantic content divider");
            // The accepted object-text contract adds the two previously absent
            // sign/tombstone entries. This counts artwork slots, not registry IDs.
            Equal(18, keyboardSlots, "seventeen prior information slots plus the shared position action");
            if (F5Layout.DisplayTitle != "决明R" || layout.TitleDivider.Y <= layout.Title.Bottom ||
                layout.TitleDivider.Bottom >= layout.Navigation(0).Y)
                throw new InvalidOperationException("Display-only Chinese title has its own fixed separator before navigation.");
            var input = new F5Input { Width = 1920, Height = 1080, Scale = 1, Active = true, Focused = true, F5 = true, BlockPointer = false };
            var state = new F5Interaction { Ready = true };
            state.Navigate(9);
            state.Update(input); state.Layout.Ensure(1920, 1080, 1, 9, new object(), Measure);
            foreach (F5Element element in state.Layout.Elements)
            {
                if (element.Kind != F5ElementKind.Hotkey || element.Rect.Bottom > state.Layout.Viewport.Height) continue;
                input.F5 = false; input.Left = true;
                input.X = state.X + state.Layout.Viewport.X + element.Rect.X + element.Rect.Width / 2;
                input.Y = state.Y + state.Layout.Viewport.Y + element.Rect.Y + element.Rect.Height / 2;
                state.Update(input);
                if (!state.ConsumeLeft) throw new InvalidOperationException("Inert keyboard slot must still shield the world.");
                input.Left = false; state.Update(input);
                if (state.Command != F5Command.None) throw new InvalidOperationException("Keyboard appearance cannot execute shortcut business.");
                if (element.HotkeyTarget == null && state.ClickedHotkey != null) throw new InvalidOperationException("Placeholder cannot open a hotkey target.");
                if (element.HotkeyTarget != null && !ReferenceEquals(state.ClickedHotkey, element)) throw new InvalidOperationException("Real biome keyboard entry must deliver its stable target without toggling.");
            }
            bool rejected = false;
            try { new F5Layout().Ensure(1920, 1080, 1, 9, new object(), text => new F5Size(text.Length * 18, 32)); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("An over-tall header font must fail safely instead of painting a line on its text or outer rim.");
        }

        private static void CheckVisualRows()
        {
            var layout = new F5Layout();
            var failures = new System.Collections.Generic.List<string>();
            for (int page = 0; page < 12; page++)
            {
                layout.Ensure(1920, 1080, 1, page, new object(), text => new F5Size(text.Length * 18,
                    Array.IndexOf(F5Layout.Pages, text) >= 0 ? 24 : 32));
                F5Element panel = null;
                foreach (F5Element element in layout.Elements)
                {
                    if (element.Text != null && (element.Text.Contains("占位") || element.Text.Contains("未接入") ||
                        element.Text.Contains("请选择")))
                        failures.Add("development guidance remains on page " + page);
                    if (element.Kind == F5ElementKind.Panel) panel = element;
                    if (page != 9 || element.Kind != F5ElementKind.Button || panel == null) continue;
                    if (Math.Abs(element.Rect.Y + element.Rect.Height / 2 - panel.Rect.Y - panel.Rect.Height / 2) > 0.01f)
                        failures.Add("information button group is not vertically centered");
                    if (element.Command == F5Command.None && element.Description != null)
                        failures.Add("inactive control still has a development hover hint");
                }
                if (page == 9)
                {
                    // Tall glyphs now need extra button clearance for two
                    // device rows. A fixed old row-height cap mistakes that for
                    // a removed status band; measure the one real content band.
                    F5Rect first = layout.Elements[0].Rect;
                    float tallest = 0; int nameLines = 0;
                    for (int i = 1; i < layout.Elements.Count && layout.Elements[i].Kind != F5ElementKind.Panel; i++)
                    {
                        var child = layout.Elements[i];
                        if (child.Kind != F5ElementKind.Text && child.Kind != F5ElementKind.Button && child.Kind != F5ElementKind.Hotkey) continue;
                        if (child.Kind == F5ElementKind.Text) nameLines++;
                        tallest = Math.Max(tallest, child.Rect.Height);
                        if (child.Rect.Y < first.Y + 3.99f || child.Rect.Bottom > first.Bottom - 3.99f)
                            failures.Add("ordinary row crowds its single content band");
                    }
                    if (nameLines != 1 || Math.Abs(first.Height - Math.Max(38, tallest + 8)) > .01f)
                        failures.Add("ordinary row reserves space beyond its single measured content band and padding");
                }
            }
            if (failures.Count != 0) throw new InvalidOperationException("Visual contract: " + string.Join("; ",
                new System.Collections.Generic.HashSet<string>(failures)));
        }

        private static void ValidateBounds(F5Layout layout)
        {
            for (int i = 0; i < 12; i++)
            {
                F5Rect nav = layout.Navigation(i), icon = layout.NavigationIcon(i), label = layout.NavigationLabel(i);
                F5Rect line = layout.NavigationUnderline(i);
                if (Math.Abs((icon.X + label.Right) / 2 - line.X - line.Width / 2) > 1)
                    throw new InvalidOperationException("Pixel snapping must retain the icon-label underline center.");
                if (line.X < nav.X + 9.99f || line.Right > nav.Right - 9.99f || line.Y < label.Bottom + 0.49f || line.Bottom > nav.Bottom - 1.99f)
                    throw new InvalidOperationException("Navigation underline must clear glyphs and rounded-surface edges.");
                Equal(nav.X + nav.Width / 2, (icon.X + label.Right) / 2, "icon-label group horizontal center");
                Equal(nav.Y + nav.Height / 2, icon.Y + icon.Height / 2, "icon visual midline");
                if (label.Y < nav.Y + 1 || label.Bottom > nav.Bottom - 2)
                    throw new InvalidOperationException("Navigation label must keep its readable inner bounds.");
            }
            F5Rect track = layout.ScrollTrack, visual = layout.ScrollThumbVisual(layout.MaxScroll / 2);
            if (visual.X < track.X || visual.Right > track.Right || visual.Width >= track.Width ||
                track.X <= layout.Viewport.Right || visual.Y < track.Y || visual.Bottom > track.Bottom)
                throw new InvalidOperationException("Thin scrollbar must stay inside the existing grab channel.");
            Equal(track.X + track.Width / 2, visual.X + visual.Width / 2, "visual and interactive scroll centers");
            foreach (F5Element element in layout.Elements)
            {
                // About actions have no selected-state underline; the original
                // 26-unit QQ button uses its own decorative surface. General
                // clipping and measured-label assertions below still apply.
                if (element.Kind == F5ElementKind.Button && !JueMingR.TerrariaHost.About.AboutPage.Owns(element.Command))
                {
                    F5Rect surface = F5Layout.ButtonSurface(element), label = F5Layout.ButtonLabel(element);
                    F5Rect line = F5Layout.ButtonUnderline(element);
                    Equal(element.Rect.Y + element.Rect.Height / 2, surface.Y + surface.Height / 2, "flattening preserves hit center");
                    if (label.Y < surface.Y + 1 || label.Bottom > surface.Bottom - 2)
                        throw new InvalidOperationException("Button label must retain its own readable inner bounds.");
                    if (surface.Y < element.Rect.Y - 0.01f || surface.Bottom > element.Rect.Bottom + 0.01f ||
                        line.X < surface.X + 9.99f || line.Right > surface.Right - 9.99f || line.Y < label.Bottom + 0.49f || line.Bottom > surface.Bottom - 1.99f)
                        throw new InvalidOperationException("Function underline must fit its visible surface without crowding the label: " +
                            element.Text + " surface=" + surface.X + "," + surface.Y + "," + surface.Right + "," + surface.Bottom +
                            " line=" + line.X + "," + line.Y + "," + line.Right + "," + line.Bottom + " labelBottom=" + label.Bottom);
                    if (element.Command == F5Command.None && (F5Layout.IsSelected(element, true, false) || F5Layout.IsSelected(element, false, false)) ||
                        F5Layout.IsSelected(element, true, true) || F5Layout.IsSelected(element, false, true))
                        throw new InvalidOperationException("Unknown and failed controls have no state line.");
                    if (element.Command == F5Command.EnableBiome && (!F5Layout.IsSelected(element, true, false) || F5Layout.IsSelected(element, false, false)) ||
                        element.Command == F5Command.DisableBiome && (!F5Layout.IsSelected(element, false, false) || F5Layout.IsSelected(element, true, false)))
                        throw new InvalidOperationException("Only the button named for the actual state is selected.");
                }
                if (element.Rect.X < 0 || element.Rect.Right > layout.Viewport.Width + 0.01f ||
                    element.Rect.Y < 0 || element.Rect.Bottom > layout.ContentHeight + 0.01f)
                    throw new InvalidOperationException("A production page element exceeds its scrollable bounds.");
                if (element.Kind == F5ElementKind.Button &&
                    (element.TextSize.Width > element.Rect.Width - 8 || element.TextSize.Height > element.Rect.Height - 4))
                    throw new InvalidOperationException("A production button clips its measured label.");
            }
        }

        private static F5Size Measure(string text)
        { return new F5Size(text.Length * 18, 24); }

        private static void CheckDeviceUnderlines()
        {
            // 0.50 is the real native IngameOptions slider minimum. Window and
            // scroll offsets are applied before snapping, including fractions.
            foreach (float scale in new[] { .5f, .75f, 1f, 1.35f })
            {
                var matrix = Microsoft.Xna.Framework.Matrix.CreateScale(scale);
                matrix.M41 = .37f; matrix.M42 = .61f;
                var layout = new F5Layout();
                var font = new object();
                layout.Ensure(1920, 1080, scale, 9, font, Measure);
                foreach (float offset in new[] { 0f, .43f, 17.73f })
                {
                    var rect = new F5Rect(20.3f, 48.7f, 100, 36);
                    var element = new F5Element(F5ElementKind.Button, rect, "高字形", new F5Size(48, 24), .7f, F5Command.EnableBiome);
                    var label = F5Layout.ButtonLabel(element, scale).Offset(offset, -offset);
                    var surface = F5Layout.ButtonSurface(element).Offset(offset, -offset);
                    var line = F5Layout.ButtonUnderline(element, matrix, offset, -offset);
                    CheckDeviceLine(line, surface, label.Bottom, matrix);
                    var card = new F5Rect(rect.X + offset, rect.Y - offset, 44, 44);
                    var iconLine = F5Layout.ItemUnderline(card, matrix);
                    CheckDeviceLine(iconLine, card, card.Y, matrix);
                    F5InputChecks.Check(iconLine.Width > 0 && iconLine.Bottom <= card.Bottom - 3.99f,
                        "state ink stays inside the inset item skin");
                    var fish = F5Layout.LabelUnderline(label, matrix);
                    CheckDeviceLine(fish, surface, label.Bottom, matrix);
                    F5InputChecks.Check(fish.Width > 0 && fish.X >= label.X - .01f && fish.Right <= label.Right + .01f,
                        "the fish name alone determines the selection line");
                    var nav = layout.Navigation(9).Offset(offset, -offset);
                    var navLabel = layout.NavigationLabel(9).Offset(offset, -offset);
                    CheckDeviceLine(layout.NavigationUnderline(9, matrix, offset, -offset), nav, navLabel.Bottom, matrix);
                    F5InputChecks.Check(element.Rect.Contains(rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
                        "decoration geometry does not change the actual button hit rectangle");
                }
                int generation = layout.Generation, measures = layout.MeasurementCount;
                for (int i = 0; i < 100; i++) layout.Ensure(1920, 1080, scale, 9, font, Measure);
                Equal(measures, layout.MeasurementCount, "pixel rule does not remeasure stable pages");
                Equal(generation, layout.Generation, "pixel rule does not rebuild stable pages");
            }
            foreach (float side in new[] { 26f, 32f })
            {
                var target = new F5Rect(107, 17, side, side);
                foreach (bool scaledOutline in new[] { false, true })
                {
                    var close = F5Layout.CloseButton(target, new F5Size(38, 28, -2, 3), scaledOutline);
                    var ink = F5Layout.ButtonLabel(close);
                    F5InputChecks.Check(close.Text == "X" && close.Rect.Equals(target) && ink.X >= target.X + 3.99f &&
                        ink.Y >= target.Y && ink.Right <= target.Right - 3.99f && ink.Bottom <= target.Bottom,
                        "resource-pack X stays inside its original close target under both outline policies");
                }
            }
        }
        private static void CheckDeviceLine(F5Rect line, F5Rect surface, float textBottom, Microsoft.Xna.Framework.Matrix matrix)
        {
            float left = line.X * matrix.M11 + matrix.M41, right = line.Right * matrix.M11 + matrix.M41;
            float top = line.Y * matrix.M22 + matrix.M42, bottom = line.Bottom * matrix.M22 + matrix.M42;
            Equal(2, bottom - top, "underline is exactly two final-render-target pixels");
            Equal((float)Math.Round(left), left, "device left is integral");
            Equal((float)Math.Round(right), right, "device right is integral");
            Equal((float)Math.Round(top), top, "device top is integral");
            Equal((float)Math.Round(bottom), bottom, "device bottom is integral");
            F5InputChecks.Check(line.Y >= textBottom + .49f && line.Bottom <= surface.Bottom - 1.99f &&
                line.X >= surface.X + 9.99f && line.Right <= surface.Right - 9.99f,
                "snapped line retains glyph, bottom border and rounded-corner clearance");
        }

        internal static void Equal(float expected, float actual, string message)
        {
            if (Math.Abs(expected - actual) > 0.01f)
                throw new InvalidOperationException(message + ": expected " + expected + ", actual " + actual);
        }
    }
}
