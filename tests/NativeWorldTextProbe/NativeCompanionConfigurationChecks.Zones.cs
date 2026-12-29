using System;
using System.Collections;
using System.IO;
using System.Linq;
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
            float width = (Value(view, "Width") - 8) / 2;
            // Binding identities are independent of the visual order.
            int[] order = { 0, 4, 1, 2, 3 };
            float leftTop = -1;
            for (int index = 0; index < order.Length; index++)
            {
                string entry = "binding-" + ZoneActions[order[index]] + "/";
                scroll(entry);
                var key = Get(Control(window, entry), "Rect");
                float x = Value(view, "X") + index % 2 * (width + 8);
                var panel = ((IEnumerable)Get(window, "actorHeaders")).Cast<object>().SingleOrDefault(p =>
                    Value(p, "X") == x && Value(p, "Width") == width &&
                    Value(p, "Y") <= Value(key, "Y") && Value(p, "Bottom") >= Value(key, "Bottom"));
                Require(panel != null && Value(key, "X") >= x && Value(key, "Right") <= x + width,
                    "world key belongs to its own half-width panel even after wrapping: " + entry);
                float top = Value(panel, "Y") + (int)Get(window, "bodyOffset");
                if (index % 2 == 0)
                {
                    Require(top > leftTop, "the three world rows are ordered: " + entry);
                    leftTop = top;
                }
                else Require(top == leftTop, "the right panel starts on the same row as its left neighbor: " + entry);
            }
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
                scroll(config); click(config); rest();
                Require((string)Get(Control(window, config), "Text") == "配置" && Get(window, "tintEditor").ToString() == kind,
                    "the short configure button opens only its channel editor");
                scroll("zone-discard/");
                if (kind == "Build") image("companion-zone-tint");
                if (kind == "Move") image("companion-zone-tint-last");
                click("zone-discard/");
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
            if ((int)Get(window, "page") != 1) click("configuration/");
            if (Get(window, "pane").ToString() != "Action") click("configuration-action/");
            for (int i = 0; i < keys.Length; i++) ChangeBinding(i, true);
            Console.WriteLine("PASS five world actions: two-column anchors, per-kind tint, shared recorder, disk readback, input exclusions, switches, feedback, editor and clear.");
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
