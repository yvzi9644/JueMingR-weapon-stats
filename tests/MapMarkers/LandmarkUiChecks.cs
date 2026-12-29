using System;
using System.Linq;
using JueMingR.Features.Landmarks;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Map;
using Microsoft.Xna.Framework;

namespace Terraria
{
    // The host preference and screen font are controlled here. Real registered
    // hotkey state/feedback is exercised separately in NativeShortFeedbackChecks.
    internal static class LandmarkUiChecks
    {
        internal sealed class Controls : ILandmarkControls
        {
            internal int Changes, Mask;
            public long Session => 1;
            public bool Enabled { get; private set; }
            public bool Reading { get; set; }
            public bool Available => !Reading;
            public bool Visible => Enabled && !Reading;
            public LandmarkBox[] Terrain => Array.Empty<LandmarkBox>();
            public LandmarkBox[] Pillars => Array.Empty<LandmarkBox>();
            public bool SetEnabled(bool value) { Changes++; Enabled = value; Reading = value; return true; }
            public bool IsShown(LandmarkKind kind) => (Mask & 1 << (int)kind) != 0;
            public bool Toggle(LandmarkKind kind) { Mask ^= 1 << (int)kind; return true; }
        }

        private static void Require(bool ok, string reason)
        { if (!ok) throw new InvalidOperationException("Landmark UI: " + reason); }
        private static F5Size Size(string text) => new F5Size(18 * text.Length, 24);

        internal static void Run(IMapControls maps)
        {
            var owner = (Controls)maps.Landmarks;
            var controls = new MapControls(maps);
            var state = new F5Interaction { Ready = true };
            var input = new F5Input { Active = true, Focused = true, Width = 1280, Height = 720, Scale = 1.5f };
            var font = new object();
            state.Navigate(2);
            state.RestoreVisible();
            var layout = state.Layout;
            Action ensure = () => {
                layout.LandmarkReading = controls.Reading;
                layout.Ensure(input.Width, input.Height, input.Scale, state.Page, font, Size);
            };
            ensure();
            var names = layout.Elements.Where(e => e.Description != null).Select(e => e.Text).ToArray();
            int index = Array.IndexOf(names, "地图标记");
            Require(index >= 0 && names[index + 1] == "地标定位" && names[index + 2] == "地图物块搜索" && names[index + 3] == "揭示区域统计", "map search between landmarks and statistics");
            Require(layout.Elements.Single(e => e.HotkeyTarget == "map-search.toggle").Kind == F5ElementKind.Hotkey &&
                controls.Selected(F5Command.SearchDisable) == Color.IndianRed, "search default off with one public binding");
            controls.Execute(F5Command.SearchEnable);
            Require(controls.Selected(F5Command.SearchEnable) == Color.LightGreen, "independent search setting");
            controls.Execute(F5Command.SearchDisable);
            Require(layout.Elements.Single(e => e.HotkeyTarget == "map-landmarks.toggle").Kind == F5ElementKind.Hotkey, "one public binding");
            Require(controls.Selected(F5Command.LandmarkDisable) == Color.IndianRed, "disabled selection");
            controls.Execute(F5Command.LandmarkEnable);
            ensure();
            var busy = layout.Elements.Single(e => e.Command == F5Command.LandmarkReading);
            Require(busy.Text == "读取中" && !controls.Available(busy.Command) && controls.Selected(busy.Command) == null &&
                !layout.Elements.Any(e => e.Command == F5Command.LandmarkEnable || e.Command == F5Command.LandmarkDisable), "busy replaces both actions with one inert label");
            controls.Execute(F5Command.LandmarkDisable);
            controls.Execute(busy.Command);
            Require(owner.Changes == 1 && owner.Enabled && controls.Available(F5Command.MarkerEnable), "reading blocks only the landmark switch");
            int measurements = layout.MeasurementCount, generation = layout.Generation;
            for (int i = 0; i < 120; i++) ensure();
            Require(layout.MeasurementCount == measurements && layout.Generation == generation, "stable reading avoids remeasurement");
            state.Update(input);
            state.ScrollTo(busy.Rect.Y);
            input.X = state.X + layout.Viewport.X + busy.Rect.Right - 2;
            input.Y = state.Y + layout.Viewport.Y + busy.Rect.Y - state.Scroll + 3;
            input.Left = true;
            state.Update(input);
            owner.Reading = false;
            ensure();
            input.Left = false;
            state.Update(input);
            Require(state.ConsumeLeft && state.Command == F5Command.None && controls.Selected(F5Command.LandmarkEnable) == Color.LightGreen,
                "release across completion cannot disable the restored switch");
            Bar(owner);
            controls.Execute(F5Command.LandmarkDisable);
            Require(owner.Changes == 2 && !owner.Enabled, "restored switch reaches its own owner");
            Console.WriteLine("PASS: landmark F5 row, reading/release, four independent map buttons, reflow, gesture cancellation, labels and stable measurement count.");
        }

        private static void Bar(Controls owner)
        {
            var bar = new LandmarkMapLayerLayout();
            var font = new object();
            int measurements = 0;
            Func<string, F5Size> measure = text => { measurements++; return Size(text); };
            foreach (int width in new[] { 1920, 1280, 800, 640 })
            {
                bar.Measure(font, measure, width, 1.5f);
                var foot = LandmarkMapLayerLayout.FootprintPanel(width, 720, 32, bar.Reserve, 400);
                Require(bar.Place(width, 720, foot) && (width >= 800 ? bar.Panel.Right < foot.X : bar.Panel.Bottom < foot.Y) &&
                    bar.Panel.X > 42 * 1.5f && foot.Right <= width - 12, "both bars fit and avoid the close icon " + width);
                Require(bar.Place(width, 720, default(F5Rect)), "independent of playback visibility");
            }
            var first = bar.Buttons[0];
            for (int i = 0; i < 120; i++)
            {
                bar.Measure(font, measure, 640, 1.5f);
                bar.Place(640, 720, default(F5Rect));
            }
            Require(measurements == 4 && ReferenceEquals(first, bar.Buttons[0]), "stable map reuses all geometry and glyphs");
            Require(bar.Buttons.Select(e => e.Text).SequenceEqual(new[] { "微光湖", "空岛", "天湖", "四柱" }), "exact labels and order");
            foreach (var button in bar.Buttons)
            {
                var rect = button.Rect;
                var line = F5Layout.ButtonUnderline(button);
                Require(line.Height == 2 && line.Width > 0 && line.Bottom < rect.Bottom, "two physical pixels under every button");
                bar.Input(owner, rect.X + 1, rect.Y + 1, true, true, true);
                bar.Input(owner, rect.X + 1, rect.Y + 1, false, false, true);
            }
            Require(owner.Mask == 15, "multi-select all four");
            float x = first.Rect.X + 5, y = first.Rect.Y + 5;
            bar.Input(owner, x, y, true, true, false);
            bar.Input(owner, x, y, false, false, true);
            bar.Input(owner, x, y, true, true, true);
            bar.Input(owner, x + 100, y, false, false, true);
            bar.Input(owner, x, y, true, true, true);
            bar.Place(640, 720, new F5Rect(12, 598, 616, 110));
            bar.Place(640, 720, default(F5Rect));
            bar.Input(owner, x, y, false, false, true);
            Require(owner.Mask == 15, "outside drag, cross-button release and layout replacement never toggle");
            bar.Input(owner, x, y, true, true, true);
            bar.Input(owner, x, y, false, false, true);
            Require(owner.Mask == 14, "only shimmer changes");
            var tiny = LandmarkMapLayerLayout.Bounds(20, 20, 22, 22, false);
            var prediction = LandmarkMapLayerLayout.Bounds(20, 20, 22, 22, true);
            Require(tiny.Width >= 20 && tiny.X + tiny.Width / 2 == 21 && prediction.Width > tiny.Width &&
                LandmarkMapLayerLayout.Name(new LandmarkBox(LandmarkKind.Pillar, 0, 0, 1, 1, 517)) == "日耀柱" &&
                LandmarkMapLayerLayout.Name(new LandmarkBox(LandmarkKind.Pillar, 0, 0, 1, 1, 0, true)).Contains("预估"), "small targets and forecast distinction");
        }
    }
}
