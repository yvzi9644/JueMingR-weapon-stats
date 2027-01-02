using System;
using System.Collections.Generic;
using JueMingR.Features.DeathHistory;
using JueMingR.Features.Notes;
using JueMingR.Platform.DeathHistory;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria.GameInput;

namespace Terraria
{
    internal static class DeathPopupChecks
    {
        internal static void Run()
        {
            var failures = new List<string>();
            Check(failures, "physical quantity click", Quantity);
            Check(failures, "quantity minimum scale and tall glyph", QuantityMinimumScale);
            Check(failures, "short viewport", Small);
            Check(failures, "full text can close during layout", FullClose);
            Check(failures, "CRLF", Lines);
            Check(failures, "page/full/back and stale row", Navigation);
            Check(failures, "font replacement cancels press", Resources);
            Check(failures, "compact rows and stored local time", Compact);
            if (failures.Count != 0) throw new Exception(String.Join("\n", failures));
            Console.WriteLine("PASS: death popup physical gestures, short viewport, full-text exit and CRLF.");
        }
        private static void Check(List<string> failures, string name, Action test) { try { test(); } catch (Exception e) { failures.Add(name + ": " + e.Message); } }
        private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        private static F5Size Measure(string value, float scale) { return new F5Size(value.Length * 12 * scale, 30 * scale); }
        private static void CheckHeader(DeathHistoryPopup popup)
        {
            int index = popup.Commands.IndexOf(0);
            var close = popup.Buttons[index];
            Require(index == popup.Commands.LastIndexOf(0) && popup.Enabled[index] && close.Text == "X" &&
                close.Rect.X > popup.Panel.Width / 2 && close.Rect.Right <= popup.Panel.Width &&
                close.Rect.Bottom <= popup.Body.Y - popup.Panel.Y, "one active X above the body replaces the former close command");
            foreach (var text in popup.Text)
                Require(text.Rect.Y >= close.Rect.Bottom || text.Rect.Right <= close.Rect.X, "heading and scroll hint leave the close cell free");
        }
        private static void Quantity()
        {
            var h = new Owner(); var d = new Driver(h); d.Popup.Open(true, 2); d.Prepare(); d.Click(128);
            Require(h.Settings.Count == 128 && h.Changes == 1, "a complete physical click selects 128 exactly once");
            Require(d.Popup.Text.Count == 1 && d.Popup.Text[0].Text == "地图显示死亡点数量：", "quantity has exact title and no descriptions/status slot");
            Require(d.Popup.Panel.Width < 490 && Math.Abs(d.Popup.Panel.Height - 32 - 2 * d.Popup.Body.Height) < .01f && d.Popup.Buttons.Count == 5,
                "quantity panel contains only the measured header, one choice band and their padding");
            foreach (int n in new[] {256,512,1024,128}) { d.Click(n); Require(h.Settings.Count == n && d.Popup.IsSelected(n), "all four immediate choices remain selected"); }
            var close = d.Popup.Buttons[d.Popup.Commands.IndexOf(0)].Rect;
            var title = d.Popup.Text[0].Rect;
            Require(close.X >= title.Right && close.Y < d.Popup.Buttons[d.Popup.Commands.IndexOf(128)].Rect.Y, "close shares header at top right without overlapping measured title");
            int changes = h.Changes;
            d.Click(128); Require(h.Changes == changes, "same value never creates another intent");
            int builds = d.Popup.LayoutBuilds; for (int i = 0; i < 100; i++) d.Prepare(); Require(builds == d.Popup.LayoutBuilds, "stable quantity reuses layout");
            d.Click(0); Require(!d.Popup.Visible, "close is reachable");
        }
        private static void QuantityMinimumScale()
        {
            var h = new Owner(); var d = new Driver(h) { MeasureText = (value, scale) => new F5Size(value.Length * 12 * scale, 24 * scale) };
            d.Popup.Open(true, 2); d.Prepare();
            var matrix = Matrix.CreateScale(.5f); matrix.M41 = .37f; matrix.M42 = .61f;
            foreach (int count in new[] { 128, 256, 512, 1024 })
            {
                d.Click(count); Require(d.Popup.IsSelected(count), "real quantity click still selects its shared hit control");
                var button = d.Popup.Buttons[d.Popup.Commands.IndexOf(count)];
                var line = F5Layout.ButtonUnderline(button, matrix, d.Popup.Panel.X, d.Popup.Panel.Y);
                var label = F5Layout.ButtonLabel(button, .5f).Offset(d.Popup.Panel.X, d.Popup.Panel.Y);
                var surface = F5Layout.ButtonSurface(button).Offset(d.Popup.Panel.X, d.Popup.Panel.Y);
                Require(Math.Abs(line.Height * .5f - 2) < .01f && line.Y >= label.Bottom + .49f && line.Bottom <= surface.Bottom - 1.99f,
                    "quantity's actual high-glyph geometry fits two device rows below its label at native minimum scale");
                // Stored coordinates and the same float sum can have different
                // extended precision in optimized x86. Compare geometry in the
                // existing subpixel tolerance, keeping the full inner margin.
                Require(button.Rect.Bottom <= d.Popup.Panel.Height - 11.99f && Math.Abs(d.Popup.Body.Height - button.Rect.Height) < .01f &&
                    Math.Abs(d.Popup.Body.Y - d.Popup.Panel.Y - button.Rect.Y) < .01f,
                    "quantity panel and body reserve the complete button/hit height");
            }
            var title = d.Popup.Text[0].Rect; var close = d.Popup.Buttons[d.Popup.Commands.IndexOf(0)].Rect;
            Require(title.Right <= close.X && title.Bottom <= d.Popup.Body.Y - d.Popup.Panel.Y && close.Bottom <= d.Popup.Body.Y - d.Popup.Panel.Y,
                "measured title and close header remain separate from the enlarged quantity body");
        }
        private static void Small()
        {
            var h = new Owner(); var d = new Driver(h) { Height = 220, MeasureText = (value, scale) => new F5Size(value.Length * 12 * scale, 40 * scale) };
            foreach (bool quantity in new[] { true, false })
            {
                d.Popup.Open(quantity, 2); d.Prepare(); CheckHeader(d.Popup);
                foreach (var text in d.Popup.Text) Require(text.Rect.Bottom <= d.Popup.Panel.Height && text.Rect.Right <= d.Popup.Panel.Width, "text inside viewport");
                for (int i = 0; i < d.Popup.Buttons.Count; i++)
                {
                    var a = d.Popup.Buttons[i].Rect; Require(a.Bottom <= d.Popup.Panel.Height, "button inside viewport");
                    for (int j = i + 1; j < d.Popup.Buttons.Count; j++) { var b = d.Popup.Buttons[j].Rect; Require(a.Right <= b.X || b.Right <= a.X || a.Bottom <= b.Y || b.Bottom <= a.Y, "buttons cannot overlap"); }
                }
                if (quantity) { d.Wheel(-120); d.Click(128); Require(h.Settings.Count == 128, "single visible slot can reach quantity options by wheel"); }
                d.Click(0); Require(!d.Popup.Visible, "short viewport keeps close reachable");
            }
        }
        private static void FullClose()
        {
            var h = new Owner(); var fact = new DeathFact(DeathEventId.Create(DateTimeOffset.Now, Guid.NewGuid()), TimeSpan.Zero, true, 160, 160, new string('W', 100000));
            h.Snapshot = new DeathHistorySnapshot(true, 1, 1, 0, 0, Array.AsReadOnly(new[] { fact }), Array.AsReadOnly(new DeathMarker[0]), null, null, false);
            var d = new Driver(h); d.Popup.Open(false, 2); d.Prepare(); d.Click(10);
            Require(d.Popup.Mode == 3, "reason click enters full state");
            h.Snapshot = new DeathHistorySnapshot(true, 1, 1, 0, 0, h.Snapshot.Rows, h.Snapshot.Markers, fact, null, false, new DeathReadText(fact.Reason));
            d.Prepare(); CheckHeader(d.Popup);
            d.Click(0); Require(!d.Popup.Visible && h.SelectionRequest == null && h.PageRequest == -1, "incremental layout does not cancel close release");
        }
        private static void Lines()
        {
            var text = new DeathReadText("甲\r\n乙"); var layout = new NotesTextLayout(text.Text, 400, _ => 10, text.Boundaries); while (!layout.Complete) layout.Continue(1024);
            Require(layout.Lines.Count == 2 && text.Text == "甲\r\n乙", "CRLF retains original text and one newline");
        }
        private static DeathFact Fact(int i) { return new DeathFact(DeathEventId.Create(DateTimeOffset.UtcNow.AddSeconds(i), new Guid(i, 0, 0, new byte[8])), TimeSpan.Zero, true, 16, 16, "原因 " + i); }
        private static void Navigation()
        {
            var h = new Owner(); var first = Fact(1); var second = Fact(2);
            h.Snapshot = new DeathHistorySnapshot(true, 12, 1, 1, 0, new[] { first }, new DeathMarker[0], null, null, false);
            var d = new Driver(h); d.Popup.Open(false, 2); d.Prepare(); d.Click(3);
            Require(h.PageRequest == 6 && d.Popup.Offset == 6, "next page requests offset six");
            h.QueryReady = false; d.Prepare(); Require(!d.Popup.Commands.Contains(10), "old row unavailable while replacement query is pending");
            h.Snapshot = new DeathHistorySnapshot(true, 12, 2, 2, 0, new[] { second }, new DeathMarker[0], null, null, false); h.QueryReady = true; d.Prepare(); d.Click(10);
            Require(h.SelectionRequest == second.EventId && d.Popup.SelectedId == second.EventId, "full view selects event identity on second page");
            d.Click(1); Require(d.Popup.Mode == 2 && d.Popup.Offset == 6 && h.SelectionRequest == null, "back preserves list page and clears selected request");
            d.Click(10); d.Escape(); Require(d.Popup.Mode == 2 && d.Popup.Offset == 6 && h.SelectionRequest == null, "Escape in full text also returns to the same page");
            d.Press(10); h.Snapshot = new DeathHistorySnapshot(true, 12, 3, 3, 0, new[] { first }, new DeathMarker[0], null, null, false); d.Prepare(); d.Release();
            Require(d.Popup.Mode == 2 && h.SelectionRequest == null, "row replacement cannot redirect a held click to another event");
            h.Session++; d.Prepare(); Require(!d.Popup.Visible && h.PageRequest == -1, "new session closes old popup and request");
            d.Popup.Open(false, 2); d.Prepare(); Require(d.Popup.Offset == 0 && h.PageRequest == 0, "explicit reopening starts earliest page");
        }
        private static void Resources()
        {
            var h = new Owner(); var d = new Driver(h); d.Popup.Open(true, 2); d.Prepare(); d.Press(128);
            d.Font = new object(); d.Prepare(); d.Release(); Require(h.Changes == 0, "same-size replacement font cancels old press");
            d.Press(128);d.Popup.Anchor=new F5Rect(160,80,80,30);d.Prepare();d.Release();Require(h.Changes==0,"moved entry anchor cancels old quantity press");
        }
        private static void Compact()
        {
            var time = new DateTimeOffset(2026, 9, 15, 21, 18, 32, TimeSpan.FromMinutes(345));
            var fact = new DeathFact(DeathEventId.Create(time, Guid.NewGuid()), time.Offset, true, 16, 16, "完整原句", "死于飞鱼");
            Require(DeathHistoryPopup.Stamp(fact) == "2026-09-15 21:18:32", "display retains event offset without printing it");
            var h = new Owner(); h.Snapshot = new DeathHistorySnapshot(true, 1, 1, 0, 0, new[] { fact }, new DeathMarker[0], null, null, false);
            var d = new Driver(h); d.Popup.Open(false, 2); d.Prepare(); float shortHeight = d.Popup.Panel.Height;
            Require(d.Popup.Panel.Width < 760, "list uses a compact width");
            Require(d.Popup.Buttons[d.Popup.Commands.IndexOf(10)].Text == "死于飞鱼", "default row shows direct cause");
            foreach (var text in d.Popup.Text) Require(text.Text != "时间" && text.Text != "原因" && text.Text != "点击原因查看全文", "redundant headings and instruction absent");
            d.Click(10);
            h.Snapshot = new DeathHistorySnapshot(true, 1, 1, 0, 0, new[] { fact }, new DeathMarker[0], fact, null, false, new DeathReadText(fact.Reason));
            d.Prepare(); Require(d.Popup.Text.Exists(element => element.Text == "完整原句"), "click shows full original rather than direct cause");
            d.Click(1); d.Prepare();
            d.Press(10);
            h.Snapshot = new DeathHistorySnapshot(true, 6, 2, 0, 0, new[] { fact, Fact(2), Fact(3), Fact(4), Fact(5), Fact(6) }, new DeathMarker[0], null, null, false);
            d.Prepare(); Require(d.Popup.Panel.Height > shortHeight && d.Popup.Commands.Contains(15), "six normal rows fit and grow from one row");
            d.Release(); Require(h.SelectionRequest == null, "new window size cancels held same-event row");
            d.Height = 220; d.Prepare(); Require(d.Popup.Commands.Contains(10) && !d.Popup.Commands.Contains(15), "short viewport shows first rows");
            d.Wheel(-120); d.Wheel(-120); Require(d.Popup.Commands.Contains(15), "short viewport can reach sixth row");
            d.Wheel(120); d.Wheel(120); Require(d.Popup.Commands.Contains(10), "short viewport can return to first row");
        }
        internal sealed class Owner : IDeathControls
        {
            public long Session { get; set; } = 1;
            public bool ControlsEnabled { get { return true; } }
            public DeathDisplayPreferences Settings { get; private set; } = DeathDisplayPreferences.Default;
            public DeathHistorySnapshot Snapshot { get; set; } = new DeathHistorySnapshot(true, 0, 1, 0, 0, new DeathFact[0], new DeathMarker[0], null, null, false);
            public bool QueryReady { get; set; } = true;
            public string CountText { get { return "0"; } }
            public string DaysText { get { return "0"; } }
            public string PreferenceMessage { get; set; }
            internal int Changes;
            internal long PageRequest; internal string SelectionRequest;
            public bool SetEnabled(bool value) { Settings = new DeathDisplayPreferences(value, Settings.Count); return true; }
            public bool SetCount(int value) { if (value == Settings.Count) return false; Changes++; Settings = new DeathDisplayPreferences(Settings.Enabled, value); return true; }
            public void RequestDetails(long offset) { PageRequest = offset; }
            public void RequestSelection(string id) { SelectionRequest = id; }
            public void TakeFeedback(Action<string> display) { }
        }
        private sealed class Driver
        {
            private readonly HostInputState input = new HostInputState(() => new IntPtr(1), () => new IntPtr(1));
            internal object Font = new object();
            private float heldX, heldY;
            internal readonly DeathHistoryPopup Popup;
            internal float Height = 600;
            internal Func<string, float, F5Size> MeasureText = Measure;
            internal Driver(Owner owner) { Popup = new DeathHistoryPopup(owner, input); Step(false, 0, 0); }
            internal void Prepare() { Popup.Prepare(800, Height, Font, MeasureText, 0); }
            private void Step(bool down, float x, float y, int wheel = 0, bool escape = false)
            {
                input.BeginUpdate(); PlayerInput.MouseInfo = new MouseState((int)x, (int)y, 0, down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                input.AfterMapping(); Main.keyState = escape ? new KeyboardState(Keys.Escape) : new KeyboardState(); input.AfterKeyboardRefresh();
                Popup.Process(true, 2, x, y, Popup.Matches(800, Height, Font, 0), wheel); Prepare();
            }
            internal void Click(int command)
            { Press(command); Release(); }
            internal void Press(int command)
            { int index = Popup.Commands.IndexOf(command); Require(index >= 0, "requested command exists"); var rect = Popup.Buttons[index].Rect.Offset(Popup.Panel.X, Popup.Panel.Y); heldX = rect.X + 4; heldY = rect.Y + 4; Step(true, heldX, heldY); }
            internal void Release() { Step(false, heldX, heldY); }
            internal void Escape() { Step(false, 0, 0, escape: true); Step(false, 0, 0); }
            internal void Wheel(int value) { Step(false, Popup.Body.X + 4, Popup.Body.Y + 4, value); }
        }
    }
}
