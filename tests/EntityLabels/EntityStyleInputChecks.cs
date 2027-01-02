using System;
using JueMingR.TerrariaHost.EntityLabels;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Notes;
using Microsoft.Xna.Framework.Input;
using Color = Microsoft.Xna.Framework.Color;
using Terraria.GameInput;
using System.IO;
using System.Reflection;
using System.Threading;
using JueMingR.Features.EntityLabels;
using JueMingR.Platform.Runtime;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;

namespace Terraria
{
    internal static class EntityStyleInputChecks
    {
        internal static void Run()
        {
            int submissions = 0, last = -1;
            var editor = new StyleEditor(0x123457, value => { submissions++; last = value; return true; });
            Check(editor.Rgb == 0x123457 && submissions == 0, "open preserves exact RGB without HSL roundtrip write");
            editor.PreviewHsl(0, 180); editor.PreviewHsl(1, 100); editor.PreviewHsl(2, 50);
            Check(editor.Rgb == 0x00FFFF && submissions == 0, "HSL preview does not publish settings");
            editor.CancelDraft(); Check(editor.Rgb == 0x123457 && submissions == 0, "cancel draft restores latest submitted color");
            editor.PreviewHsl(0, 180); editor.PreviewHsl(1, 100); editor.PreviewHsl(2, 50); editor.Commit();
            Check(submissions == 1 && last == 0x00FFFF, "one explicit release submits one color");
            editor.BeginHex(); editor.Insert("ABC"); Check(submissions == 1 && editor.Hex == "ABC", "first characters replace full prefilled field");
            editor.CancelDraft(); Check(editor.Rgb == 0x00FFFF, "escape cannot revert earlier HSL commit");
            editor.BeginHex(); editor.Insert("abcdef"); Check(submissions == 2 && last == 0xABCDEF, "six valid digits auto submit once");
            editor.CancelDraft(); Check(editor.Rgb == 0xABCDEF, "escape after auto commit preserves submitted value");
            editor.BeginHex(); editor.Insert("1234567"); Check(submissions == 2 && editor.Rgb == 0xABCDEF, "overlong candidate is rejected whole");
            editor.Insert("12ZZ34"); Check(submissions == 2, "invalid candidate does not partially commit");
            editor.Insert("123"); editor.CommitHex(); Check(submissions == 2, "Enter cannot save an incomplete field");
            editor.SelectAll(); editor.Insert("123456"); editor.CommitHex(); Check(submissions == 3 && last == 0x123456, "Enter after auto submit causes no duplicate write");
            editor.Load(0x808080); editor.PreviewHsl(0, 250); double hue = editor.Hue; editor.Commit(); editor.Load(0x808080);
            Check(editor.Hue == hue, "achromatic field retains transient hue without persisting another preference");
            editor.PreviewHsl(0, 250); int unchangedRevision = editor.Revision;
            for (int i = 0; i < 100; i++) editor.PreviewHsl(0, 250);
            Check(editor.Revision == unchangedRevision && editor.Hue == 250, "stationary HSL preview does not invalidate presentation");
            editor.BeginHex(); editor.Insert("12"); editor.CommitHex();
            editor.PreviewHsl(0, 250);
            Check(editor.Hex.Length == 6 && editor.Error == null && editor.SelectionLength == 0 && editor.Caret == 6,
                "first same-axis preview still normalizes an incomplete HEX/error/selection draft");
            NativeInput();
            PopupInput();
            Console.WriteLine("PASS: style draft, exact RGB, HSL preview/commit, HEX replacement/completeness and prior commit preservation.");
        }
        private static void NativeInput()
        {
            Main.CurrentInputTextTakerOverride = null; Main.blockInput = Main.drawingPlayerChat = Main.editSign = Main.editChest = false;
            var clipboard = new Clipboard(); var ime = new Ime(); bool focused = true;
            var input = new HostInputState(() => new IntPtr(1), () => focused ? new IntPtr(1) : new IntPtr(2));
            var text = new HexTextInput(input, clipboard, ime); int saved = 0;
            var editor = new StyleEditor(0x123457, _ => { saved++; return true; });
            Action<string, Keys[]> frame = (characters, keys) =>
            {
                FocusHelper.IsSelectedApplication = focused; input.BeginUpdate(); text.BeforeInput(input.CanPrepareText);
                PlayerInput.MouseInfo = new MouseState(); input.AfterMapping(); Main.keyState = new KeyboardState(keys); input.AfterKeyboardRefresh();
                foreach (char c in characters) { Main.keyInt[Main.keyCount] = c; Main.keyString[Main.keyCount++] = c.ToString(); }
                text.Process(input.CanUseInput);
            };
            frame("", new Keys[0]); text.Begin(editor); frame("ABC", new[] { Keys.C });
            Check(text.OwnsTextToken && Main.blockInput && editor.Hex == "ABC" && saved == 0, "native queue reaches only current HEX owner");
            frame("", new Keys[0]); frame("", new[] { Keys.Escape });
            Check(!text.Editing && !Main.blockInput && editor.Rgb == 0x123457 && input.Hotkeys.IsSuppressed((int)Keys.Escape), "Esc cancels draft and preserves its complete key tail");
            frame("", new Keys[0]); text.Begin(editor); clipboard.Text = "#ABCDEF"; frame("", new[] { Keys.LeftControl, Keys.V });
            Check(saved == 1 && editor.Rgb == 0xABCDEF && clipboard.Reads == 1, "whole optional hash-prefixed paste submits once");
            frame("", new Keys[0]); editor.SelectAll(); clipboard.Text = "112233 invalid"; frame("", new[] { Keys.LeftControl, Keys.V });
            Check(saved == 1 && editor.Rgb == 0xABCDEF, "paste never truncates valid-looking prefix");
            frame("", new Keys[0]); editor.SelectAll(); ime.Current = "a"; frame("", new[] { Keys.Enter });
            ime.Current = ""; frame("123456", new[] { Keys.Enter });
            Check(saved == 2 && editor.Rgb == 0x123456 && text.Editing, "IME committed queue survives confirmation while Enter remains owned by composition");
            frame("\r", new[] { Keys.Enter });
            Check(text.Editing, "IME confirmation Enter repeat remains owned through its full physical tail");
            frame("", new Keys[0]); editor.SelectAll(); frame("12", new[] { Keys.D2 }); focused = false; frame("", new Keys[0]);
            Check(!text.Editing && editor.Rgb == 0x123456 && Main.CurrentInputTextTakerOverride == null, "focus loss discards only unfinished input and releases own token");
            focused = true; frame("", new Keys[0]); frame("", new Keys[0]); text.Begin(editor); frame("", new Keys[0]);
            object foreign = new object(); Main.CurrentInputTextTakerOverride = foreign; int toggles = ime.Toggles;
            frame("", new Keys[0]); Check(!text.Editing && ReferenceEquals(Main.CurrentInputTextTakerOverride, foreign) && ime.Toggles == toggles,
                "foreign text takeover keeps its token and IME untouched");
            Main.CurrentInputTextTakerOverride = null; Main.blockInput = false; PlayerInput.WritingText = false;
        }
        private sealed class Clipboard : INotesClipboard
        { internal string Text; internal int Reads; public bool TryCopy(string text) { return false; } public bool TryPaste(out string text) { Reads++; text = Text; return true; } }
        private sealed class Ime : INotesIme
        { internal int Toggles; internal string Current = ""; public string Composition { get { return Current; } } public bool Candidates { get { return false; } } public void Toggle(bool value) { Toggles++; } }
        private static void PopupInput()
        {
            string root = Path.Combine(Path.GetTempPath(), "JueMingR-StylePopup-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            var host = new HostEntityLabels(root, new SingleFeatureRuntime(new Probe(), new Idle()));
            var document = (PreferenceDocument<EntityLabelSettings>)typeof(HostEntityLabels).GetField("preferences", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host);
            bool stopped = false, focused = true;
            try
            {
                Check(SpinWait.SpinUntil(() => host.Preferences.IsLoaded, 3000), "popup isolated preferences ready");
                var input = new HostInputState(() => new IntPtr(1), () => focused ? new IntPtr(1) : new IntPtr(2));
                var clipboard = new Clipboard();
                var popup = new StylePopup(host, input, clipboard, new Ime()); object font = new object();
                var anchor = new F5Rect(200, 100, 44, 30); int measurements = 0;
                Func<string, float, F5Size> measure = (s, scale) => { measurements++; return new F5Size(s.Length * 14 * scale, 24 * scale); };
                Action prepare = () => popup.Prepare(800, 600, 1, font, measure, 0, anchor);
                Action<float, float, bool, bool, Keys[]> frame = (x, y, left, geometry, keys) =>
                {
                    FocusHelper.IsSelectedApplication = focused; input.BeginUpdate(); popup.BeforeInput(input.CanPrepareText);
                    PlayerInput.MouseInfo = new MouseState((int)x, (int)y, 0, left ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                    input.AfterMapping(); Main.keyState = new KeyboardState(keys); input.AfterKeyboardRefresh(); popup.Process(input.CanUseInput, 9, x, y, geometry, 120);
                    prepare();
                };
                frame(0, 0, false, true, new Keys[0]); popup.Click(EntityLabelKind.Enemy, anchor, 9); prepare();
                int stable = measurements; for (int i = 0; i < 100; i++) prepare(); Check(measurements == stable, "stable popup does not reformat/measure every frame");
                var slider = popup.Layout.Sliders[0].Offset(popup.Layout.Panel.X, popup.Layout.Panel.Y);
                long revision = host.Preferences.Revision; int old = host.Preferences.Value.EnemyStyle.Rgb;
                frame(slider.X + slider.Width / 2, slider.Y + 3, true, true, new Keys[0]); prepare();
                Check(popup.Editor.Rgb != old && host.Preferences.Revision == revision, "real slider down only previews");
                int stationaryRevision = popup.Editor.Revision, stationaryMeasurements = measurements;
                for (int i = 0; i < 100; i++) frame(slider.X + slider.Width / 2, slider.Y + 3, true, true, new Keys[0]);
                Check(popup.ActiveSlider == 0 && popup.Editor.Revision == stationaryRevision && measurements == stationaryMeasurements && host.Preferences.Revision == revision,
                    "held stationary slider preserves capture with zero repeated layout measurements or preference submissions");
                frame(slider.Right + 200, slider.Y, true, true, new Keys[0]); Check(popup.BlockPointer && popup.ConsumeWheel, "captured drag owns outside pointer and wheel");
                frame(slider.X + slider.Width / 2, slider.Y, false, true, new Keys[0]);
                Check(host.Preferences.Revision == revision + 1, "one genuine focused release publishes once");
                prepare(); slider = popup.Layout.Sliders[1].Offset(popup.Layout.Panel.X, popup.Layout.Panel.Y); revision = host.Preferences.Revision;
                frame(slider.X, slider.Y + 3, true, true, new Keys[0]); focused = false; frame(0, 0, false, true, new Keys[0]);
                Check(!popup.Visible && host.Preferences.Revision == revision, "focus synthesized release cancels without publishing");
                focused = true; frame(0, 0, false, true, new Keys[0]); frame(0, 0, false, true, new Keys[0]);
                popup.Click(EntityLabelKind.Enemy, anchor, 9); prepare(); slider = popup.Layout.Sliders[1].Offset(popup.Layout.Panel.X, popup.Layout.Panel.Y);
                frame(slider.X, slider.Y + 3, true, true, new Keys[0]); frame(slider.X, slider.Y, false, false, new Keys[0]);
                Check(host.Preferences.Revision == revision && popup.Visible, "geometry invalidation is not a commit or whole F5 failure");
                prepare(); var field = popup.Layout.HexField.Offset(popup.Layout.Panel.X, popup.Layout.Panel.Y);
                frame(field.X + 3, field.Y + 3, true, true, new Keys[0]); frame(field.X + 3, field.Y + 3, false, true, new Keys[0]);
                Check(popup.TextInput.Editing, "real HEX field click owns editor");
                popup.Editor.Insert("123"); frame(field.X, field.Y, false, true, new[] { Keys.Enter });
                Check(popup.TextInput.Editing && popup.Editor.Hex == "123" && popup.Editor.Error != null, "error content reflow preserves visible draft and feedback");
                frame(field.X, field.Y, false, true, new Keys[0]);
                frame(field.X, field.Y, false, true, new[] { Keys.Escape }); Check(popup.Visible && !popup.TextInput.Editing, "first Escape closes field only");
                frame(field.X, field.Y, false, true, new Keys[0]); frame(field.X, field.Y, false, true, new[] { Keys.Escape });
                Check(!popup.Visible && input.Hotkeys.IsSuppressed((int)Keys.Escape), "next Escape closes popup and owns same edge");
                frame(0, 0, false, true, new Keys[0]); popup.Click(EntityLabelKind.Enemy, anchor, 9); prepare();
                slider = popup.Layout.Sliders[0].Offset(popup.Layout.Panel.X, popup.Layout.Panel.Y); revision = host.Preferences.Revision;
                frame(slider.X, slider.Y + 3, true, true, new Keys[0]); frame(slider.X, slider.Y + 3, true, true, new[] { Keys.Escape });
                Check(popup.Visible && popup.ActiveSlider < 0 && host.Preferences.Revision == revision, "Esc cancels slider first and preserves the popup");
                frame(slider.X, slider.Y + 3, false, true, new Keys[0]); Check(host.Preferences.Revision == revision, "cancelled gesture cannot publish on its later release");
                var retired = popup.Editor; popup.Close(); int retiredRevision = retired.Revision;
                for (int i = 0; i < 100; i++) popup.Close();
                Check(popup.Editor == null && !popup.Visible && !popup.HasCapture && retired.Revision == retiredRevision,
                    "closed popup retires its draft once and repeated Close leaves it untouched");
                TintInput(popup, clipboard, prepare, frame, () => measurements);
                var originalAnchor = anchor;
                foreach (int height in new[] { 252, 220 })
                {
                    anchor = new F5Rect(80, 120, 352, height);
                    ColorPage(popup, anchor, prepare, frame);
                }
                anchor = originalAnchor;
                popup.Click(EntityLabelKind.Enemy, anchor, 9); prepare();
                Check(popup.NameSize == 90 && popup.Layout.Sliders.Length == 3 && popup.Layout.Commands.Contains(StylePopupCommand.Larger) &&
                    popup.Editor.Opacity == 255 && host.Preferences.Revision == revision, "returning to labels restores only the original size and HSL controls");
                popup.Close();
            }
            finally
            {
                stopped = document.Stop(3000);
                string full = Path.GetFullPath(root);
                Check(Path.GetDirectoryName(full).Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileName(full).StartsWith("JueMingR-StylePopup-", StringComparison.Ordinal), "exact isolated popup root");
                if (stopped) Directory.Delete(full, true);
            }
            Check(stopped, "popup worker stopped before releasing exact isolated root");
        }
        private static void TintInput(StylePopup popup, Clipboard clipboard, Action prepare,
            Action<float, float, bool, bool, Keys[]> frame, Func<int> measurements)
        {
            // Substitute just the asynchronous command boundary. The native
            // companion probe exercises the actual world snapshot and worker.
            int submits = 0;
            bool writable = true, accept = true;
            Color defaults = new Color(255, 207, 49, 145), last = defaults;
            popup.OpenTint("拆建禁区", 9, defaults, defaults, value => { submits++; last = value; return accept; }, () => writable);
            prepare();
            var layout = popup.Layout;
            Check(layout.Sliders.Length == 4 && layout.Text[0].Text == "拆建禁区 · 显示设置" && popup.NameSize == 0 &&
                !layout.Commands.Contains(StylePopupCommand.Larger), "world tint exposes opacity in place of size");
            var none = new Keys[0];
            Func<F5Rect, F5Rect> absolute = rect => rect.Offset(layout.Panel.X, layout.Panel.Y);
            Action<F5Rect> click = rect =>
            {
                frame(rect.X + 2, rect.Y + 2, true, true, none);
                frame(rect.X + 2, rect.Y + 2, false, true, none);
            };
            click(absolute(layout.HexField));
            clipboard.Text = "#336699";
            frame(0, 0, false, true, new[] { Keys.LeftControl, Keys.V });
            Check(submits == 1 && last == new Color(51, 102, 153, 145) && popup.TextInput.OwnsTextToken, "complete pasted RGB keeps raw A");
            writable = false;
            frame(0, 0, false, true, none);
            frame(0, 0, false, true, new[] { Keys.Enter });
            Check(!popup.TextInput.Editing && !Main.blockInput && submits == 1, "pending HEX accepts Enter to exit without a duplicate write");
            var alpha = absolute(layout.Sliders[3]);
            click(alpha);
            Check(submits == 1 && popup.Editor.Opacity == 145, "busy target refuses further edits");
            writable = true; popup.SyncTint(last);
            float x = alpha.X + alpha.Width / 2, y = alpha.Y + 2;
            frame(x, y, true, true, none);
            int measured = measurements();
            for (int i = 0; i < 100; i++) frame(x, y, true, true, none);
            Check(submits == 1 && popup.ActiveSlider == 3 && popup.Editor.Opacity == 128 && measurements() == measured,
                "stationary opacity remains a local preview without repeated layout or saves");
            frame(x, y, false, true, none);
            Check(submits == 2 && last == new Color(51, 102, 153, 128), "one genuine release changes only opacity");
            click(absolute(layout.HexField)); clipboard.Text = "ABC";
            frame(0, 0, false, true, new[] { Keys.LeftControl, Keys.V });
            popup.SyncTint(last);
            Check(popup.Editor.Hex == "ABC", "matching receipt preserves unfinished HEX");
            frame(0, 0, false, true, new[] { Keys.Escape });
            Check(popup.Visible && !popup.TextInput.Editing && popup.Editor.Hex == "336699" && popup.Editor.Opacity == 128 &&
                submits == 2 && !Main.blockInput, "Esc discards only incomplete text and returns its lease");
            frame(alpha.X, y, true, true, none); frame(alpha.X, y, false, false, none);
            Check(submits == 2 && popup.Editor.Opacity == 128, "stale alpha gesture cannot publish");
            Func<F5Rect> reset = () => absolute(layout.Buttons[layout.Commands.IndexOf(StylePopupCommand.Reset)].Rect);
            Color published = last;
            accept = false; click(reset());
            Check(submits == 3 && last == defaults && popup.Editor.Error != null && popup.Editor.Hex == "336699" && popup.Editor.Opacity == 128,
                "immediate refusal leaves the previous RGBA editable");
            accept = true; click(reset());
            Check(submits == 4 && last == defaults && popup.Editor.Opacity == 145, "retry after immediate refusal keeps the accepted preview");
            popup.SyncTint(published);
            Check(popup.Editor.Hex == "336699" && popup.Editor.Opacity == 128, "failed receipt restores the last authoritative RGBA");
            click(reset());
            Check(submits == 5 && last == defaults, "same reset is resubmitted after asynchronous failure");
            frame(alpha.X, y, true, true, none); frame(alpha.X, y, false, true, none);
            Check(submits == 6 && last == new Color(255, 207, 49, 0), "zero alpha retains straight RGB");
            click(reset()); click(reset());
            Check(submits == 7 && last == defaults, "alpha-only reset submits once, unchanged reset skips");
            writable = false;
            click(absolute(layout.Buttons[layout.Commands.IndexOf(StylePopupCommand.Close)].Rect));
            Check(!popup.Visible && !popup.HasCapture && submits == 7, "busy tint closes without cancelling its accepted command");
        }
        private static void ColorPage(StylePopup popup, F5Rect panel, Action prepare, Action<float, float, bool, bool, Keys[]> frame)
        {
            int submitted = 0, returned = 0, last = 0x123456;
            string title = "抓钩射程预览 · 线条颜色";
            Action open = () =>
            {
                popup.OpenColorPage(title, 9, last, 0xC5F4FC, rgb => { submitted++; last = rgb; return true; }, () => true,
                    () => { Check(!popup.Visible && !popup.TextInput.Editing, "return retires the old page first"); returned++; });
                prepare();
            };
            var layout = popup.Layout;
            var none = new Keys[0];
            Action<F5Rect> click = rect =>
            {
                frame(panel.X + rect.X + 2, panel.Y + rect.Y + 2, true, true, none);
                frame(panel.X + rect.X + 2, panel.Y + rect.Y + 2, false, true, none);
            };
            Action<StylePopupCommand> button = command => click(layout.Buttons[layout.Commands.IndexOf(command)].Rect);
            open();
            Check(layout.Panel.Equals(panel) && layout.Text[0].Text == title && layout.Sliders.Length == 3 && layout.Commands.Count == 3,
                "line color replaces the parent at exactly the same size without opacity or size controls");
            button(StylePopupCommand.Reset); button(StylePopupCommand.Reset);
            Check(submitted == 1 && last == 0xC5F4FC, "only a changed line color is reset");
            click(layout.HexField); popup.Editor.Insert("ABC");
            frame(0, 0, false, true, new[] { Keys.Enter });
            Check(popup.TextInput.Editing && popup.Editor.Error != null && layout.Panel.Equals(panel) &&
                layout.Text[layout.ErrorStartIndex].Rect.Bottom <= layout.Buttons[layout.Commands.IndexOf(StylePopupCommand.Back)].Rect.Y,
                "an incomplete HEX error fits above the fixed footer and preserves the lease");
            button(StylePopupCommand.Back);
            Check(returned == 1 && !popup.Visible && submitted == 1, "return cancels incomplete HEX without undoing a submitted edit");
            open(); button(StylePopupCommand.Close);
            Check(returned == 1 && !popup.Visible && submitted == 1, "the white cross closes rather than returning");
        }
        private sealed class Probe : IGameSessionProbe { public bool IsSessionActive { get { return true; } } }
        private sealed class Idle : IRuntimeFeature
        { public bool Enabled { get { return false; } } public void OnSessionStarted() { } public void OnSessionEnded() { } public void Update(ulong tick) { } public void FailClosed() { } }
        private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
