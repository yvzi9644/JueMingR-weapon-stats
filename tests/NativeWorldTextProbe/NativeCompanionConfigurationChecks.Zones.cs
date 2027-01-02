using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionConfigurationChecks
    {
        private static readonly string[] ZoneActions =
        {
            "companions.zones.forbid-build", "companions.zones.show-build", "companions.zones.show-interact",
            "companions.zones.show-move", "companions.zones.edit"
        };

        private static void CheckZoneColumns(object window, Action<string> scroll)
        {
            float Value(object rect, string key) => (float)Get(rect, key);
            var view = Get(window, "configurationViewport");
            float width = Value(view, "Width");
            // Binding identities are independent of the visual order.
            int[] order = { 0, 4, 1, 2, 3 };
            float leftTop = -1;
            for (int index = 0; index < order.Length; index++)
            {
                string entry = "binding-" + ZoneActions[order[index]] + "/";
                scroll(entry);
                var key = Get(Control(window, entry), "Rect");
                float x = Value(view, "X");
                var panel = ((IEnumerable)Get(window, "actorHeaders")).Cast<object>().SingleOrDefault(p =>
                    Value(p, "X") == x && Value(p, "Width") == width &&
                    Value(p, "Y") <= Value(key, "Y") && Value(p, "Bottom") >= Value(key, "Bottom"));
                Require(panel != null && Value(key, "X") >= x && Value(key, "Right") <= x + width,
                    "world key belongs to its own full-width panel even after wrapping: " + entry);
                float top = Value(panel, "Y") + (int)Get(window, "bodyOffset");
                Require(top > leftTop,"world rows advance down the entire viewport: " + entry);
                leftTop = top;
            }
        }

        private static Vector2 TintPoint(object layout, object rect, float fraction = .5f)
        {
            var panel = Get(layout, "Panel");
            return new Vector2((float)Get(panel, "X") + (float)Get(rect, "X") + fraction * (float)Get(rect, "Width"),
                (float)Get(panel, "Y") + (float)Get(rect, "Y") + .5f * (float)Get(rect, "Height"));
        }

        private static void CheckTintLayout(object window, string kind, object anchor, object offset, object maximum)
        {
            var popup = Get(window, "tintPopup");
            var layout = Get(popup, "Layout");
            string name = kind == "Build" ? "拆建禁区" : kind == "Interact" ? "交互禁区" : "通行禁区";
            var labels = ((IEnumerable)Get(layout, "Text")).Cast<object>().Select(e => (string)Get(e, "Text")).ToArray();
            var commands = ((IEnumerable)Get(layout, "Commands")).Cast<object>().Select(c => c.ToString()).ToArray();
            Require((bool)Get(popup, "Visible") && Get(window, "tintKind").ToString() == kind &&
                labels.Contains(name + " · 显示设置") && new[] { "色相 H", "饱和度 S", "亮度 L", "不透明度" }.All(labels.Contains) &&
                !labels.Contains("字号") && ((Array)Get(layout, "Sliders")).Length == 4 &&
                commands.SequenceEqual(new[] { "Close", "Reset" }), "the independent world popup identifies its target and actions: " + kind);
            var panel = Get(layout, "Panel");
            var screen = (Vector2)Get(window, "screen");
            var matrix = (Matrix)Get(window, "matrix");
            Require((float)Get(panel, "X") >= 0 && (float)Get(panel, "Y") >= 0 &&
                (float)Get(panel, "Right") * matrix.M11 <= screen.X && (float)Get(panel, "Bottom") * matrix.M22 <= screen.Y &&
                anchor.Equals(Get(Control(window, "zone-" + kind + "/配置/"), "Rect")) &&
                offset.Equals(Get(window, "bodyOffset")) && maximum.Equals(Get(window, "bodyMaximum")),
                "the entire popup fits without moving the clicked row, scroll offset or extent");
            foreach (object rect in ((Array)Get(layout, "Sliders")).Cast<object>().Concat(new[] { Get(layout, "HexField") })
                .Concat(((IEnumerable)Get(layout, "Buttons")).Cast<object>().Select(b => Get(b, "Rect"))))
            {
                var point = TintPoint(layout, rect);
                Require((bool)Call(window, "Contains", point.X, point.Y) && (bool)Call(popup, "ContainsPointer", point.X, point.Y),
                    "parent and child agree about the input region for each drawn control");
            }
        }

        private static void CheckNarrowTint(object window, object input, Action<string> click, Action rest,
            Action<string> image, Matrix matrix, Vector2 screen)
        {
            const string entry = "zone-Move/配置/";
            var anchor = Get(Control(window, entry), "Rect");
            var offset = Get(window, "bodyOffset"); var maximum = Get(window, "bodyMaximum");
            click(entry); rest();
            CheckTintLayout(window, "Move", anchor, offset, maximum);
            image("companion-config-narrow-zone-tint");
            var popup = Get(window, "tintPopup");
            var layout = Get(popup, "Layout");
            var close = TintPoint(layout, Get(((IList)Get(layout, "Buttons"))[0], "Rect"));
            // Projected narrow input still goes through the physical button
            // sampler. The window alone cannot manufacture Hotkeys.IsNew.
            foreach (bool down in new[] { false, true, false })
            {
                Call(input, "BeginUpdate"); Call(window, "BeforeInput", true);
                NativeToolsUiChecks.Mouse(close * matrix.M11, down);
                Call(input, "AfterMapping"); Main.keyState = new KeyboardState(); Call(input, "AfterKeyboardRefresh");
                Call(window, "Process", true, Main.keyState, close, matrix, screen, true, 0);
            }
            Require(!(bool)Get(popup, "Visible") && (bool)Get(window, "Visible") &&
                anchor.Equals(Get(Control(window, entry), "Rect")) && offset.Equals(Get(window, "bodyOffset")) &&
                maximum.Equals(Get(window, "bodyMaximum")), "the narrow white close button leaves the last world row where it was");
        }

        private static void CheckZoneBindings(object context, object window, Guid first, Guid second, Action<string> click,
            Action rest, Action<string> scroll, Action<string> image, Action drawPopup)
        {
            var shell = Get(context, "Shell");
            var popup = Get(shell, "HotkeyPopup");
            var bindings = (HotkeyBindings)Get(Get(shell, "hotkeys"), "Bindings");
            var zones = shell.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones", true);
            object Current() => AccessTools.Property(zones, "Current").GetValue(null);
            int Visible() => Convert.ToInt32(Get(Current(), "Visible"));
            bool Forbid() => (bool)Get(Current(), "ForbidBuild");
            bool Editing() => (bool)Get(shell, "EditingZones");
            var keys = new[] { Keys.F16, Keys.F17, Keys.F18, Keys.F19, Keys.F20 };
            void Press(Keys key) => NativeToolsUiChecks.UiFrame(context, Vector2.Zero, false, key);
            string path = Path.Combine((string)Get(context, "gameDirectory"), "JueMingRData", "config", "hotkeys.json");
            void ChangeBinding(int index, bool clear)
            {
                string action = ZoneActions[index], entry = "binding-" + action + "/";
                scroll(entry);
                click(entry); click(entry);
                Require((bool)Get(popup, "Visible") && (string)Get(popup, "Target") == action, "world action opens its own recorder: " + action);
                if (!clear && index == 4) drawPopup();
                NativeToolsUiChecks.PopupClick(context, popup, clear ? "Clear" : "Record");
                if (!clear) Press(keys[index]);
                NativeQuickItemChecks.Until(() => { rest(); return !bindings.Busy; });
                var disk = HotkeyDocument.Decode(File.ReadAllBytes(path)).Entries.Single(pair => pair.Key == action);
                Require(bindings.CompletionSucceeded && bindings.CompletionAction == action &&
                    disk.Value == (clear ? "" : keys[index].ToString()) &&
                    (clear ? bindings.Get(action) == null : bindings.Get(action)?.MainKey == (int)keys[index]),
                    "the shared document and live binding both reflect the actual popup command: " + action);
                Press(Keys.Escape); rest();
                Require(!(bool)Get(popup, "Visible") && (bool)Get(window, "Visible"), "recorder closes independently");
            }

            CheckZoneColumns(window, scroll);
            foreach (string kind in new[] { "Build", "Interact", "Move" })
            {
                click("profile:" + first + "/");
                string config = "zone-" + kind + "/配置/";
                scroll(config);
                object anchor = Get(Control(window, config), "Rect"), offset = Get(window, "bodyOffset"), maximum = Get(window, "bodyMaximum");
                object existing = Current();
                click(config); rest();
                Require((string)Get(Control(window, config), "Text") == "配置" && !(bool)Get(Get(shell, "State"), "Visible") &&
                    (bool)Get(window, "Independent") && !Editing() && ReferenceEquals(existing, Current()),
                    "configuration opens independently with F5 folded, without painting or changing display switches");
                CheckTintLayout(window, kind, anchor, offset, maximum);
                if (kind == "Build") image("companion-zone-tint");
                if (kind == "Move") image("companion-zone-tint-last");
                if (kind == "Interact") click(config);
                else NativeToolsUiChecks.PopupClick(context, Get(window, "tintPopup"), "Close");
                Require(!(bool)Get(Get(window, "tintPopup"), "Visible") && (bool)Get(window, "Visible") &&
                    Get(window, "bodyOffset").Equals(offset) && Get(window, "bodyMaximum").Equals(maximum),
                    "both the same entry and the white close button leave the parent unchanged");
            }
            click("profile:" + first + "/");
            Require(ZoneActions.All(action => bindings.Get(action) == null), "no world action takes a default key");
            object initial = Current();
            for (int i = 0; i < keys.Length; i++) ChangeBinding(i, false);
            Require(ReferenceEquals(initial, Current()) && !Editing(), "recording must not invoke the new world actions");
            click("profile:" + second + "/");
            CheckZoneColumns(window, scroll);
            Call(window, "Close"); rest(); rest();

            var state = Get(Get(shell, "blueprint"), "State");
            bool chat = Main.drawingPlayerChat, inventory = Main.playerInventory;
            try
            {
                Main.drawingPlayerChat = true; Press(keys[0]); Main.drawingPlayerChat = false; Press(keys[0]); rest();
                Main.playerInventory = true; Press(keys[4]); Main.playerInventory = false; Press(keys[4]); rest();
                Call(state, "Enter"); Press(keys[4]); rest();
                Require((bool)Get(state, "Active") && !Editing() && ReferenceEquals(initial, Current()),
                    "chat, native inventory and active blueprint gestures deny zone actions without replay");
            }
            finally { Main.drawingPlayerChat = chat; Main.playerInventory = inventory; Call(state, "Exit"); rest(); }

            var feedback = Get(Get(shell, "hotkeys"), "Feedback");
            bool before = Forbid();
            Require(Visible() == 0 && (int)Get(initial, "RunCount") == 0, "isolated world starts unmarked with all overlays hidden");
            for (int i = 0; i < 4; i++)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    object prior = Current();
                    Press(keys[i]); Press(keys[i]);
                    NativeQuickItemChecks.Until(() => { rest(); return !(bool)AccessTools.Property(zones, "Saving").GetValue(null); });
                    Require(!ReferenceEquals(prior, Current()) && Forbid() == (i == 0 && pass == 0 ? !before : before) &&
                        Visible() == (i == 0 || pass == 1 ? 0 : 1 << (i - 1)),
                        "a held physical key changes only the requested world switch once: " + ZoneActions[i]);
                    Require(NativeShortFeedbackChecks.Entries(Get(context, "ShortFeedback")).Any(entry =>
                        (string)Get(entry, "Id") == ZoneActions[i] && (bool)Get(entry, "On") == (i == 0 ? Forbid() : Visible() != 0)),
                        "the confirmed world state reaches local shortcut feedback: " + ZoneActions[i]);
                }
            }
            Call(feedback, "Clear");
            object unchanged = Current();
            Press(keys[4]); rest();
            Require(Editing() && !(bool)Get(window, "Visible"), "edit chord uses the actual shell editor");
            Press(keys[1]); rest(); Press(keys[4]); rest();
            Require(Editing() && ReferenceEquals(unchanged, Current()), "the editor owns input until its own exit");
            Press(Keys.Escape); rest();
            Require(!Editing() && ReferenceEquals(unchanged, Current()), "cancel exits without publishing a new map");

            Call(shell, "OpenCompanions", Get(Get(Get(shell, "State"), "Layout"), "Viewport")); rest(); rest();
            click("profile:" + first + "/");
            if ((int)Get(window, "page") != 4) click("configuration-action/");
            for (int i = 0; i < keys.Length; i++) ChangeBinding(i, true);
            Console.WriteLine("PASS five world actions: single-column anchors, per-kind tint, shared recorder, disk readback, input exclusions, switches, feedback, editor and clear.");
        }

        // Follow the real Shell and worker after the toolbar has saved actual
        // overlapping intervals. A tint changes the snapshot, not the route revision.
        private static void CheckTintEdits(object context, object window, Guid first, Guid second, Action<string> click,
            Action rest, Action<string> scroll, Action<string> image, Action prepare, ProbeGraphics graphics)
        {
            var shell = Get(context, "Shell");
            var layout = Get(Get(shell, "State"), "Layout");
            var popup = Get(window, "tintPopup");
            var ui = Get(popup, "Layout");
            var text = Get(popup, "TextInput");
            var ime = AccessTools.Field(text.GetType(), "ime");
            var originalIme = ime.GetValue(text);
            var zones = shell.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones", true);
            var flags = shell.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.ZoneKind", true);
            object Read(string name) => AccessTools.Property(zones, name).GetValue(null);
            object Map() => Read("Current");
            long Command() => (long)Read("AcceptedCommand");
            object Editor() => Get(popup, "Editor");
            Color Tint(object map, int kind = 1) => (Color)Call(map, "Tint", Enum.ToObject(flags, kind));
            Vector2 Track(int axis, float fraction) => TintPoint(ui, ((Array)Get(ui, "Sliders")).GetValue(axis), fraction);
            void Sample(Vector2 point, bool left, params Keys[] keys) => NativeToolsUiChecks.UiFrame(context, point, left, keys);
            void Open(string kind)
            {
                string entry = "zone-" + kind + "/配置/";
                scroll(entry); click(entry); rest();
                Require((bool)Get(popup, "Visible") && Get(window, "tintKind").ToString() == kind, "tint entry: " + kind);
            }
            void Hex(string value)
            {
                NativeToolsUiChecks.Click(context, TintPoint(ui, Get(ui, "HexField")));
                Require((bool)Get(window, "OwnsTextToken") && (bool)Get(text, "Editing") && Main.blockInput,
                    "the HEX field owns the native text lease without a parent text buffer");
                Queue(value); rest();
            }
            void WaitForReceipt(long prior)
            {
                Require(Command() == prior + 1, "exactly one tint request accepted at the input edge");
                NativeQuickItemChecks.Until(() => { rest(); return !(bool)Read("Saving"); });
                Require((long)Read("CompletedCommand") == prior + 1 && Command() == prior + 1 &&
                    (bool)Get(popup, "Visible") && (long)Get(window, "tintCommand") == 0, "matching world receipt reconciles the open popup");
            }
            object initial = Map();
            var world = Main.ActiveWorldFileData.UniqueId;
            var root = (string)Get(Get(context, "Companions"), "zoneGameDirectory");
            Require(root.StartsWith(Path.GetFullPath(Terraria.Program.SavePath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "the sharing conflict targets only the probe's own world");
            var file = Path.Combine(root, "JueMingRData", "companions", "zones", world.ToString("N") + ".bin");
            object Disk() => AccessTools.Method(initial.GetType(), "Decode").Invoke(null,
                new object[] { File.ReadAllBytes(file), world, Main.maxTilesX, Main.maxTilesY });
            var defaults = new Color(255, 207, 49, 145);
            int BandBuilds() => (int)Get(Get(window, "tintRenderer"), "BandBuilds");
            bool debug = shell.GetType().Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration == "Debug";
            try
            {
                ime.SetValue(text, new PreviewIme(ime.FieldType).GetTransparentProxy());
                click("profile:" + first + "/"); Open("Build");
                Require(Tint(initial) == defaults && Convert.ToInt32(Call(initial, "At", 26, 24)) == 7,
                    "the saved map has default build color and real three-layer marks");
                long prior = Command();
                Hex("336699"); WaitForReceipt(prior);
                Require(Tint(Map()) == new Color(51, 102, 153, 145) &&
                    (long)Get(Map(), "Revision") == (long)Get(initial, "Revision"), "six typed digits alone commit exact RGB and keep A");
                Queue("\r"); Sample(Vector2.Zero, false, Keys.Enter); rest();
                Require(Command() == prior + 1 && !(bool)Get(text, "Editing") && !(bool)Get(window, "OwnsTextToken"),
                    "Enter after a complete code does not submit again");
                image("companion-zone-hex");
                int bands = debug ? BandBuilds() : 0;
                object generation = Get(ui, "Generation"), builds = Get(window, "LayoutBuilds"), measures = Get(layout, "MeasurementCount");
                for (int i = 0; i < 40; i++) prepare();
                Require(generation.Equals(Get(ui, "Generation")) && builds.Equals(Get(window, "LayoutBuilds")) &&
                    measures.Equals(Get(layout, "MeasurementCount")), "stable prepares reuse tint and parent layout and glyphs");
                prior = Command();
                var start = Track(3, .25f); var end = Track(3, .75f);
                Sample(start, false); Sample(start, true); Sample(end, true);
                int opacity = (int)Get(Editor(), "Opacity");
                Require(opacity >= 189 && opacity <= 193 && Command() == prior && Tint(Map()).A == 145 &&
                    (int)Get(popup, "ActiveSlider") == 3 && generation.Equals(Get(ui, "Generation")) &&
                    builds.Equals(Get(window, "LayoutBuilds")), "opacity-only drag previews without moving the list or saving");
                // The ordinary image helper sends a release first.
                graphics.Pixels(() => Call(window, "Draw"), Main.UIScaleMatrix, Main.screenWidth, Main.screenHeight);
                if (debug) Require(BandBuilds() == bands, "opacity does not regenerate the RGB and HSL bands");
                Sample(end, false); WaitForReceipt(prior);
                Color saved = new Color(51, 102, 153, opacity);
                object loaded = Disk();
                Require(Tint(Map()) == saved && Tint(loaded) == saved && Tint(loaded, 2) == Tint(initial, 2) &&
                    Tint(loaded, 4) == Tint(initial, 4) && Get(loaded, "Visible").Equals(Get(initial, "Visible")) &&
                    Get(loaded, "ForbidBuild").Equals(Get(initial, "ForbidBuild")) &&
                    Get(loaded, "RunCount").Equals(Get(initial, "RunCount")) && Convert.ToInt32(Call(loaded, "At", 26, 24)) == 7,
                    "disk RGBA preserves visibility, world restriction, both other colors and marked intervals");
                prior = Command();
                Hex("ABC");
                Require(Command() == prior && (string)Get(Editor(), "Hex") == "ABC", "partial HEX stays in the draft");
                Queue("\u001b"); Sample(Vector2.Zero, false, Keys.Escape); rest();
                Require((bool)Get(popup, "Visible") && !(bool)Get(text, "Editing") && !Main.blockInput &&
                    (string)Get(Editor(), "Hex") == "336699" && (int)Get(Editor(), "Opacity") == opacity,
                    "the first Escape restores committed RGBA and returns text ownership");
                Sample(Vector2.Zero, false, Keys.Escape); rest();
                Require(!(bool)Get(popup, "Visible") && (bool)Get(window, "Visible") && Command() == prior,
                    "idle Escape closes the child alone");
                click("profile:" + second + "/"); Open("Build");
                Require((string)Get(Editor(), "Hex") == "336699" && (int)Get(Editor(), "Opacity") == opacity,
                    "a different teammate reads the same published world color");
                Hex("ABC"); Open("Interact");
                Require((string)Get(Editor(), "Hex") == "30BEFF" && !(bool)Get(text, "Editing") && Command() == prior,
                    "switching target retires the unfinished build draft and token");
                Open("Build");
                // Hold the actual test file across write and receipt. Re-enter
                // the identical failed value to expose a stale editor baseline.
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Hex("123456"); WaitForReceipt(prior);
                    Require((bool)Read("CanEdit") && Tint(Map()) == saved && (string)Get(Editor(), "Hex") == "336699",
                        "a retryable failure cannot publish its draft or leave a false saved color");
                }
                prior = Command(); Hex("123456"); WaitForReceipt(prior);
                Require(Tint(Disk()) == new Color(18, 52, 86, opacity), "retrying the same code after unlocking commits it");
                prior = Command(); NativeToolsUiChecks.PopupClick(context, popup, "Reset"); WaitForReceipt(prior);
                Require(Tint(Disk()) == defaults && (int)Get(Editor(), "Opacity") == defaults.A,
                    "restore writes both channels of this kind only");
                prior = Command();
                var hue = Track(0, .65f);
                Sample(hue, true);
                Require(Command() == prior && Tint(Map()) == defaults, "HSL has no write before release");
                Sample(hue, false); WaitForReceipt(prior);
                Require(Tint(Map()) != defaults && Tint(Map()).A == defaults.A, "one released hue writes RGB only");
                prior = Command(); NativeToolsUiChecks.PopupClick(context, popup, "Reset"); WaitForReceipt(prior);
                prior = Command();
                Sample(hue, true); Sample(hue, true, Keys.Escape); Sample(hue, false); rest();
                Require(Command() == prior && (bool)Get(popup, "Visible") && (int)Get(popup, "ActiveSlider") == -1 &&
                    Tint(Map()) == defaults, "Escape during an HSL drag cancels the gesture without closing or saving");
                Sample(hue, true);
                Require((int)Get(popup, "ActiveSlider") == 0, "a fresh drag can start after the cancelled one");
                Call(window, "CancelForFocusLoss");
                Sample(hue, false); rest();
                Require(!(bool)Get(popup, "Visible") && Command() == prior && Tint(Map()) == defaults,
                    "focus loss retires the old pointer before its physical release");
                Call(shell, "OpenCompanions", Get(layout, "Viewport")); rest(); rest();
                click("profile:" + first + "/");
                for (int i = 0; i < 20; i++) prepare();
                Require(Command() == prior && !(bool)Get(popup, "Visible"), "closed prepares do not resubmit or reopen a tint");
                Console.WriteLine("ZONE TINT PASS shell HEX, opacity, isolated real write failure/retry, reload, restore, focus and Escape.");
            }
            finally { ime.SetValue(text, originalIme); }
        }

        private static void CheckEmptyZoneBindings(object context, object window, Action<string> click, Action rest, Action<string> scroll)
        {
            click("configuration-action/");
            CheckZoneColumns(window, scroll);
            string entry = "binding-" + ZoneActions[4] + "/";
            click(entry); click(entry);
            var popup = Get(Get(context, "Shell"), "HotkeyPopup");
            Require((Guid)Get(window, "selected") == Guid.Empty && (string)Get(popup, "Target") == ZoneActions[4],
                "deleting the last character keeps a usable world recorder");
            NativeToolsUiChecks.UiFrame(context, Vector2.Zero, false, Keys.Escape); rest();
            click("configuration-general/");
        }
    }
}
