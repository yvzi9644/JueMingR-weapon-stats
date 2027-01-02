using System;
using System.Linq;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;

namespace Terraria
{
    internal static class MovementConfigurationChecks
    {
        private static readonly string[] Labels = { "二段跳", "火箭靴", "飞毯", "翅膀", "马掌", "雨伞", "抓钩", "飞行坐骑", "精灵腿", "免摔坐骑", "传送杖", "重力球", "蜘蛛网" };

        internal static void Run()
        {
            var owner = new Controls();
            var controls = new MovementControls(owner);
            var layout = new F5Layout { MovementAttached = true };
            object font = new object();
            Func<string, F5Size> measure = text => new F5Size(text.Length * 14, 22);
            layout.Ensure(1280, 720, 1.5f, 11, font, measure);
            Require(layout.Elements.Count(e => e.Kind == F5ElementKind.Hotkey) == 5, "five row-end shared bindings");
            Require(layout.Elements.Single(e => e.Command == F5Command.MovementGrappleConfigure).Rect.Y >
                layout.Elements.Single(e => e.Command == F5Command.MovementFallConfigure).Rect.Y, "range configuration follows rescue");
            Require(layout.Elements.Count(e => e.Text == "智能防摔") == 1, "one standard rescue row");
            Require(!controls.ConfigurationExpanded && layout.Elements.Any(e => e.Command == F5Command.MovementFallConfigure), "configuration starts closed with a visible entry");
            Require(!layout.Elements.Any(e => Labels.Contains(e.Text)), "no inline permission hit targets or text rows");
            int generation = layout.Generation;
            float height = layout.ContentHeight, maxScroll = layout.MaxScroll;
            controls.Execute(F5Command.MovementFallConfigure);
            layout.Ensure(1280, 720, 1.5f, 11, font, measure);
            Require(controls.ConfigurationExpanded && layout.Generation == generation && layout.ContentHeight == height && layout.MaxScroll == maxScroll,
                "opening the overlay leaves the main layout and scroll extent unchanged");

            int measurements = 0;
            var popup = new SmartFallConfigurationPopup(controls, (text, scale) =>
            {
                measurements++;
                return new F5Size(text.Length * 12 * scale + 4, 20 * scale + 4, -3, 5);
            });
            Matrix scaled = Matrix.CreateScale(1.5f);
            Vector2 full = new Vector2(1280, 720);
            var anchor = new F5Rect(140, 145, 88, 28);
            popup.Prepare(anchor, scaled, full, font, 1, generation);
            Require(popup.Columns == 2 && popup.FirstCell == 0 && popup.EndCell == 13 && popup.Maximum == 0 && Fits(popup.Panel, scaled, full),
                "the full viewport shows thirteen cells in a two-column grid");
            Require(popup.Panel.X == anchor.X && popup.Panel.Y > anchor.Bottom && popup.Panel.Width < 250,
                "the compact popup follows its entry and the measured labels, not a fixed wide layout");
            var cells = Enumerable.Range(0, 13).Select(popup.Cell).ToArray();
            for (int i = 0; i < cells.Length; i++)
            {
                var rect = popup.CellRect(i);
                var label = F5Layout.ButtonLabel(cells[i], scaled.M22).Offset(popup.View.X, popup.CellOffsetY);
                var line = F5Layout.ButtonUnderline(cells[i], scaled, popup.View.X, popup.CellOffsetY);
                Require(cells[i].Kind == F5ElementKind.Button && cells[i].Text == Labels[i] && cells[i].Command == F5Command.None && cells[i].TextScale == .70f,
                    "one full readable labeled cell per capability, in storage order");
                Require(rect.X >= popup.View.X && rect.Right <= popup.View.Right && rect.Y >= popup.View.Y && rect.Bottom <= popup.View.Bottom &&
                    label.X >= rect.X + 18 && label.Right <= rect.Right - 17 && label.Y >= rect.Y &&
                    line.Y >= label.Bottom + .49f && line.Bottom <= rect.Bottom - 1.99f && line.Width > 0,
                    "the measured outlined label and permission underline fit the same projected hit cell");
                if (i % 2 == 1) Require(rect.Y == popup.CellRect(i - 1).Y && rect.X > popup.CellRect(i - 1).Right, "each paired row has two disjoint cells");
                if (i >= 2) Require(rect.X == popup.CellRect(i - 2).X && rect.Y > popup.CellRect(i - 2).Bottom, "rows align without overlapping");

                Require(popup.IsAllowed(i), "all thirteen default permissions are allowed");
                Click(popup, rect);
                Require(owner.Writes == i * 2 + 1 && !owner.IsEnabled(3) &&
                    Enumerable.Range(0, 13).All(j => owner.SmartFallProtection.Allows(j) == (j != i)),
                    "one complete click changes only its own bit with the main switch off");
                Click(popup, rect);
                Require(owner.Writes == (i + 1) * 2 && popup.IsAllowed(i), "the same cell toggles the bit back");
            }
            Click(popup, popup.CellRect(12).Offset(popup.CellRect(1).X - popup.CellRect(0).X, 0));
            Require(owner.Writes == 26 && popup.Visible, "the empty corner in the odd final row is not another action");
            controls.Execute(F5Command.MovementFallOn);
            Require(owner.IsEnabled(3) && !owner.IsEnabled(0) && !owner.IsEnabled(1) && !owner.IsEnabled(2), "the fourth main command enables only rescue");
            controls.Execute(F5Command.MovementFallOff);
            int preparedMeasures = measurements;
            for (int i = 0; i < 30; i++)
            {
                popup.Prepare(anchor, scaled, full, font, 1, generation);
                Sample(popup, Center(popup.CellRect(i % 13)));
            }
            Require(measurements == preparedMeasures && SameCells(popup, cells), "stable prepare, hover and permission changes reuse the measured cell objects");
            Click(popup, popup.CloseRect);
            Require(!popup.Visible && !popup.Contains(Center(popup.Panel)), "closing removes popup hit targets immediately");
            popup.Prepare(anchor, scaled, full, new object(), 2, generation);
            Require(measurements == preparedMeasures, "a closed popup does not measure or lay out");

            controls.Execute(F5Command.MovementFallConfigure);
            Vector2 compact = new Vector2(300, 220);
            popup.Prepare(anchor, scaled, compact, font, 1, generation);
            Require(popup.Columns == 2 && popup.Maximum > 0 && popup.EndCell < 13 && Fits(popup.Panel, scaled, compact),
                "narrow and short scaled viewport keeps two readable columns and scrolls inside the popup");
            var body = Center(popup.View);
            int steps = popup.Maximum;
            for (int i = 0; i < steps; i++)
            {
                Sample(popup, body, wheel: -120);
                Require(popup.ConsumeWheel && popup.Scroll == i + 1, "each wheel step advances a full row and stays owned by the popup");
            }
            var spiderweb = popup.CellRect(12);
            Require(popup.EndCell == 13 && spiderweb.Y >= popup.View.Y && spiderweb.Bottom <= popup.View.Bottom &&
                popup.Hint(Center(spiderweb), out var hintTarget) == "允许消耗背包中的蜘蛛网进行防摔" && F5PopupPlacement.SameAnchor(hintTarget, spiderweb),
                "the thirteenth cell is fully reachable and explains real consumption on hover");
            Require(measurements == preparedMeasures && SameCells(popup, cells), "reshaping and scrolling with the same font and columns do not remeasure or reconstruct cells");
            Click(popup, spiderweb);
            Require(owner.Writes == 27 && !owner.SmartFallProtection.Allows(12) && !owner.IsEnabled(3), "a scrolled cell writes only spiderweb, not the main switch");

            Vector2 point = Center(spiderweb);
            Sample(popup, point, left: true, newLeft: true);
            Sample(popup, point, wheel: -120);
            Require(popup.ConsumeLeft && popup.ConsumeWheel && owner.Writes == 27, "wheel on the release sample invalidates the press even at the bottom stop");
            Sample(popup, point, left: true, newLeft: true);
            popup.Prepare(anchor, Matrix.Identity, compact, font, 1, generation);
            Sample(popup, point);
            Require(popup.ConsumeLeft && owner.Writes == 27, "reflow retires the old target but still consumes release");
            popup.Prepare(anchor, scaled, new Vector2(210, 220), font, 1, generation);
            Require(popup.Visible && popup.Columns == 1 && Fits(popup.Panel, scaled, new Vector2(210, 220)),
                "an exceptionally narrow but readable viewport fits one untruncated column instead of closing");

            point = Center(popup.CellRect(popup.FirstCell));
            Sample(popup, point, left: true, newLeft: true);
            Sample(popup, point, active: false, focused: false);
            Require(!popup.Visible && popup.ConsumeLeft && popup.Captured && owner.Writes == 27, "focus loss closes the popup without trusting a synthesized release");
            Sample(popup, point, active: false);
            Require(popup.ConsumeLeft && !popup.Captured && owner.Writes == 27, "the trusted release is consumed without replaying the old press");
            Sample(popup, point, active: false);
            Require(!popup.OwnsPointer, "physical release retires the tail on the following sample");

            controls.Execute(F5Command.MovementFallConfigure);
            popup.Prepare(anchor, scaled, full, new object(), 1, generation);
            Require(measurements == preparedMeasures + 14, "a new font measures precisely the bounded labels and window title again");
            point = Center(popup.CellRect(0));
            Sample(popup, point, left: true, right: true, newLeft: true, newRight: true, dismiss: true);
            Require(!popup.Visible && popup.ConsumeLeft && popup.ConsumeRight, "Escape owns the closing sample and retains both pressed mouse buttons");
            Sample(popup, Vector2.Zero, right: true);
            Require(popup.ConsumeLeft && popup.ConsumeRight, "moving outside cannot return a held button or its first release");
            Sample(popup, Vector2.Zero);
            Require(!popup.ConsumeLeft && popup.ConsumeRight && owner.Writes == 27, "left and right tails retire independently without committing on dismissal");
            Sample(popup, Vector2.Zero);
            Require(!popup.OwnsPointer, "the popup no longer owns the pointer after both tails complete");
            CheckRange();
            Console.WriteLine("PASS movement layout: compact measured permission cells, independent native-style gestures and bounded layout work; CPU only");
        }

        private static void CheckRange()
        {
            var owner = new Controls();
            var input = new HostInputState(() => new IntPtr(1), () => new IntPtr(1));
            int measures = 0;
            var popup = new GrappleRangePopup(new MovementControls(owner), input,
                (text, scale) => { measures++; return new F5Size(text.Length * 18 * scale, 20 * scale); });
            var font = new object();
            var anchor = new F5Rect(450, 350, 50, 30);
            var matrix = Matrix.CreateScale(1.5f);
            var screen = new Vector2(1280, 720);
            void Prepare() => popup.Prepare(anchor, matrix, screen, font, 1, 1);
            void SampleAt(Vector2 point, bool down, bool focused = true)
            {
                popup.Process(true, focused, true, point, down, false, down, false, false, 0);
                Prepare();
            }
            void ClickAt(F5Rect rect) { SampleAt(Center(rect), true); SampleAt(Center(rect), false); }
            popup.Open(); Prepare();
            Require(popup.Visible && Fits(popup.Panel, matrix, screen) && popup.Panel.Bottom < anchor.Y &&
                popup.CloseButton.Text == "X", "all five controls fit above the anchor in the scaled viewport");
            var angle = popup.AngleTrack;
            var circle = popup.Circle;
            int baseline = measures;
            for (int i = 0; i < 100; i++) Prepare();
            ClickAt(popup.Off.Rect); ClickAt(angle);
            Require(owner.Writes == 1 && !owner.GrappleRange.Emphasize && owner.GrappleRange.Angle == 25, "disabled angle is inert");
            ClickAt(popup.Arc.Rect); ClickAt(popup.On.Rect);
            Require(owner.Writes == 2 && owner.GrappleRange.EmphasisActive && !owner.GrappleRange.Emphasize &&
                popup.AngleTrack.Equals(angle) && popup.Circle == circle && measures == baseline, "arc keeps full-circle preference and reuses measured cells");
            SampleAt(Center(angle), true);
            Require(owner.Preview?.Angle == 55 && owner.GrappleRange.Angle == 25 && owner.Writes == 2, "live preview is not a save");
            SampleAt(Center(angle), false); ClickAt(popup.Circle.Rect);
            Require(owner.Preview == null && owner.GrappleRange.Angle == 55 && !owner.GrappleRange.EmphasisActive &&
                !owner.IsEnabled(4) && owner.Writes == 4, "one angle commit survives the switch back to the plain ring");
            var start = new Vector2(popup.OpacityTrack.X, Center(popup.OpacityTrack).Y);
            SampleAt(start, true); Require(owner.Preview?.Opacity == 10, "left end previews minimum opacity");
            font = new object(); Prepare(); SampleAt(start, false);
            Require(owner.Preview == null && owner.GrappleRange.Opacity == 55 && owner.Writes == 4, "font replacement cancels a held preview");
            ClickAt(popup.EditColor.Rect);
            Require(popup.ColorPage.Visible && popup.ColorPage.Layout.Panel.Equals(popup.Panel) &&
                popup.ColorPage.Layout.Sliders.Length == 3, "same panel swaps to the information color editor without opacity");
            popup.Close(); popup.Open(); Prepare();
            SampleAt(start, true); SampleAt(start, false, false);
            Require(!popup.Visible && owner.Preview == null && popup.Captured, "focus loss retires preview but keeps untrusted mouse tail");
            baseline = measures;
            SampleAt(start, false); Require(popup.ConsumeLeft && !popup.Captured, "credible release is consumed once");
            SampleAt(start, false); Require(!popup.OwnsPointer && measures == baseline && owner.Writes == 4, "closed popup stops preparing and writing");
        }

        private static bool SameCells(SmartFallConfigurationPopup popup, F5Element[] cells) => cells.SequenceEqual(Enumerable.Range(0, 13).Select(popup.Cell));
        private static bool Fits(F5Rect panel, Matrix matrix, Vector2 screen) => panel.X >= 0 && panel.Y >= 0 &&
            panel.Right * matrix.M11 <= screen.X && panel.Bottom * matrix.M22 <= screen.Y;
        private static Vector2 Center(F5Rect rect) => new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        private static void Sample(SmartFallConfigurationPopup popup, Vector2 point, bool left = false, bool right = false,
            bool newLeft = false, bool newRight = false, bool dismiss = false, int wheel = 0, bool active = true, bool focused = true)
            => popup.Process(active, focused, true, point, left, right, newLeft, newRight, dismiss, wheel);
        private static void Click(SmartFallConfigurationPopup popup, F5Rect rect)
        { var point = Center(rect); Sample(popup, point, left: true, newLeft: true); Sample(popup, point); }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private sealed class Controls : IMovementControls
        {
            private MovementOptions options = new MovementOptions();
            internal int Writes { get; private set; }
            public event Action DashModeChanged { add { } remove { } }
            public bool ControlsEnabled => true;
            public bool Available(int feature) => true;
            public bool IsEnabled(int feature) => options.Enabled(feature);
            public ContinuousDashMode DashMode => options.DashMode;
            public SmartFallProtectionOptions SmartFallProtection => options.SmartFallProtection;
            public GrappleRangeOptions GrappleRange => options.GrappleRange;
            internal GrappleRangeOptions Preview;
            public void PreviewGrappleRange(GrappleRangeOptions value) => Preview = value;
            public bool SetGrappleRange(GrappleRangeOptions value)
            { Writes++; options = options.WithGrappleRange(value); return true; }
            public bool SetEnabled(int feature, bool enabled) { options = options.WithEnabled(feature, enabled); return true; }
            public bool SetDashMode(ContinuousDashMode mode) { options = options.WithMode(mode); return true; }
            public bool SetSmartFallPermission(int capability, bool allowed)
            { Writes++; options = options.WithSmartFallProtection(options.SmartFallProtection.WithPermission(capability, allowed)); return true; }
            public void TakeFeedback(Action<string> display) { }
        }
    }
}
