using System;
using System.Reflection;
using JueMingR.Features.Exploration;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeMapInteractionChecks
    {
        private static void Until(Func<bool> step)
        {
            for (int i = 0; i < 100; i++) if (step()) return;
            throw new InvalidOperationException("small-map search did not finish");
        }

        internal static void Run(object context, object host)
        {
            var search = Get(host, "Search");
            var selection = (MapSearchSelection)Get(search, "Selection");
            var binding = (JueMingR.Platform.Hotkeys.HotkeyBindings)Get(Get(Get(context, "Shell"), "hotkeys"), "Bindings");
            Require(!(bool)Get(host, "SearchEnabled") && binding.Get("map-search.toggle") == null, "search starts off and unbound");
            Main.mapFullscreen = false;
            Main.mapEnabled = true;
            Set(search, "CloseBrowser", (Action)(() => Call(Get(context, "Shell"), "CloseForMapLocate")));
            Require(!(bool)Call(search, "FromItem", 1) && !Main.mapFullscreen, "unmapped item preserves manual control");
            var ore = new MapTile { Type = MapHelper.tileLookup[211], Light = 255 };
            foreach (int x in new[] { 26, 130, 160, 196 }) Main.Map.SetTile(x, 50, ref ore);
            Require((bool)Call(search, "FromItem", 947) && Main.mapFullscreen && !(bool)Get(host, "SearchEnabled"), "temporary item request");
            Main.mapFullscreen = false;
            Call(search, "Update");
            Require(!(bool)Get(search, "Bar") && !(bool)Get(search, "Searching"), "temporary close cancels pending work");
            Require((bool)Call(search, "FromItem", 947), "immediate retry");
            Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
            Require(selection.Matches.Count == 3 && selection.Selected.X == 130.5f && Main.mapFullscreenPos.X == 130.5f,
                "ID search focuses nearest once");
            var second = selection.Matches[1];
            Call(search, "Focus", second, true);
            Require(Main.mapFullscreenPos.X == 160.5f, "choose second");
            Main.mapFullscreenPos = new Vector2(42, 60);
            Call(search, "Update");
            Require(Main.mapFullscreenPos.X == 42, "manual pan survives");
            Call(search, "Track");
            Require(!Main.mapFullscreen && selection.Tracking.Count == 1 && selection.Tracking[0].Target == second &&
                selection.Matches.Count == 0 && !(bool)Get(search, "Bar") && (bool)Get(search, "Showing"), "management survives temporary close");
            Main.mapFullscreen = true;
            Call(host, "SetSearch", true);
            Call(search, "Submit", "Chlorophyte");
            Call(search, "Focus", second, false);
            Require((bool)Get(search, "Searching") && (string)Get(search, "Message") == "正在搜索…" &&
                Main.mapFullscreenPos.X == 160.5f, "centering a track preserves independent query progress");
            foreach (int x in new[] { 130, 26 })
            {
                Call(search, "Submit", "Chlorophyte");
                Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
                foreach (var target in selection.Matches)
                    if (target.X == x + .5f) selection.Select(target);
                Call(search, "Track");
                Main.mapFullscreen = true;
            }
            Require(selection.Tracking.Count == 3, "three independent tracks");
            var fourth = new MapSearchTarget("石块", 1, new[] { new MapSearchCell(27, 27) });
            Call(search, "Submit", "Chlorophyte");
            Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
            selection.Publish(new[] { fourth });
            Call(search, "Track");
            Require((string)Get(search, "Message") == "最多同时追踪3个目标，请先停止一项追踪。" && Main.mapFullscreen &&
                selection.Tracking.Count == 3 && selection.Selected == fourth, "capacity refusal leaves selection");
            Call(search, "Stop", selection.Tracking[2]);
            Require(GetOptional(search, "Message") == null && selection.Selected == fourth, "a newly free slot clears only capacity feedback");
            Call(search, "Track");
            Main.mapFullscreen = true;
            Call(search, "Submit", "Chlorophyte");
            Call(search, "CancelResults");
            Call(search, "Update");
            Require(selection.Matches.Count == 0 && selection.Tracking.Count == 3, "cancel isolates tracks");
            Call(search, "Submit", "no-such-ore-243");
            Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
            Call(search, "Focus", second, false);
            Call(search, "Stop", selection.Tracking[1]);
            Require((string)Get(search, "Message") == "已探索区域中未找到该目标" && selection.Tracking.Count == 2,
                "centering and stopping active tracks preserve a separate no-match result");
            Call(host, "SetSearch", false);
            Require((bool)Get(search, "Showing") && !(bool)Get(search, "Bar"), "switch-off keeps independent management");
            while (selection.Tracking.Count > 0) Call(search, "Stop", selection.Tracking[0]);
            Require(!(bool)Get(search, "Showing"), "last stop returns to ordinary map");
            var world = Get(search, "World");
            var place = world.GetType().GetMethod("Place", BindingFlags.NonPublic | BindingFlags.Static);
            var used = new Rectangle[] { new Rectangle(640, 200, 148, 80), Rectangle.Empty, Rectangle.Empty, Rectangle.Empty };
            for (int i = 1; i <= 3; i++)
            {
                used[i] = (Rectangle)place.Invoke(null, new object[] { Vector2.UnitX, 800, 480, 164, 48, used, i });
                for (int j = 0; j < i; j++) Require(!used[i].Intersects(used[j]), "simultaneous guidance avoids earlier rows");
            }
            foreach (int x in new[] { 26, 130, 160, 196 })
            {
                var blank = new MapTile();
                Main.Map.SetTile(x, 50, ref blank);
            }
            Console.WriteLine("PASS: map search handoff, cancellation, tracking, pan, capacity, and merchant coexistence.");
        }
    }
}
