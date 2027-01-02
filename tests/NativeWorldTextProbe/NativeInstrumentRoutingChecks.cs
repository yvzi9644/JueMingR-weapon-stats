using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentRoutingChecks
    {
        internal static void Run(object context)
        {
            const string id = "instruments.library";
            var shell = Get(context, "Shell");
            var library = Get(context, "InstrumentLibrary");
            var panel = Get(shell, "InstrumentUi");
            var input = Get(context, "Input");
            var state = Get(shell, "State");
            var misc = Get(shell, "MiscUi");
            var keys = Get(shell, "hotkeys");
            var bindings = (HotkeyBindings)Get(keys, "Bindings");
            Require(ReferenceEquals(library, Get(misc, "library")) &&
                ((HotkeyRegistry)Get(keys, "Registry")).Find(id)?.Name == "自动演奏" && bindings.Get(id) == null,
                "the library is a separate, initially unbound action");
            void Commit(HotkeyChord chord)
            {
                Require(bindings.TrySet(id, chord, null, out long command, out string error), "library binding accepted " + error);
                NativeQuickItemChecks.Until(() => { bindings.Poll(); return !bindings.Busy; });
                Require(bindings.CompletionId == command && bindings.CompletionSucceeded, "library binding committed");
            }
            void Frame(params Keys[] pressed) => Sample(Vector2.Zero, false, pressed);
            void Sample(Vector2 position, bool down, params Keys[] pressed)
            {
                Call(input, "BeginUpdate");
                Call(shell, "BeforeInput");
                PlayerInput.MouseInfo = new MouseState((int)position.X, (int)position.Y, 0,
                    down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, ButtonState.Released);
                var tokens = new List<string>();
                if (down) tokens.Add("Mouse1");
                Call(input, "AfterNativeMouse", tokens);
                PlayerInput.Triggers.Reset();
                Main.mouseLeft = PlayerInput.Triggers.Current.MouseLeft = tokens.Contains("Mouse1");
                PlayerInput.Triggers.Update();
                Call(input, "AfterMapping");
                Main.keyState = new KeyboardState(pressed);
                Call(input, "AfterKeyboardRefresh");
                Call(shell, "ProcessInput");
            }
            try
            {
                Call(shell, "CloseAndSubmitPosition");
                Set(state, "Ready", true);
                Main.LocalPlayer.mouseInterface = false;
                Frame(); Frame();
                Require(HotkeyChord.TryParse("J", out var chord, out string error), "valid library test chord " + error);
                Commit(chord);
                Frame(Keys.J);
                Require((bool)Get(panel, "Visible") && (bool)Get(state, "Visible") && (int)Get(state, "Page") == 1 &&
                    !(bool)Get(Get(library, "Player"), "Visible"), "an actual mapped shortcut opens the library without starting playback");
                Frame();
                Call(shell, "CancelForFocusLoss");
                Require(!(bool)Get(state, "Visible") && !(bool)Get(panel, "OwnsTextToken") && !(bool)Get(panel, "OwnsPointer"),
                    "temporary focus loss relinquishes text and pointer");
                Frame();
                Require((bool)Get(panel, "Visible") && (bool)Get(state, "Visible"), "focused neutral input restores the library");
                Frame(Keys.Escape);
                Require(!(bool)Get(panel, "Visible") && (bool)Get(state, "Visible"), "back returns to Misc without closing F5");
                Frame();
                // The existing final-hint fixture projects a 960 × 760 viewport.
                var sample = Activator.CreateInstance(state.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.F5Input"));
                Set(sample, "Width", 960f); Set(sample, "Height", 760f); Set(sample, "Scale", 1f);
                Set(sample, "Active", true); Set(sample, "Focused", true);
                Call(state, "Update", sample);
                NativeProcessingUiChecks.Prepare(context, 960, 760, 1);
                var rect = Get(Get(misc, "libraryControl"), "Rect");
                float scroll = (float)Get(state, "Scroll") + (float)Get(rect, "Y") - (float)Get(Get(misc, "view"), "Y") - 20;
                Call(state, "ScrollTo", scroll);
                NativeProcessingUiChecks.Prepare(context, 960, 760, 1);
                var entry = Get(misc, "libraryControl");
                var key = NativeToolsUiChecks.Controls(misc).Single(c => Get(c, "Command").ToString() == "Hotkey" &&
                    (string)Get(Get(c, "Element"), "HotkeyTarget") == id);
                NativeQuickUiChecks.FinalHint(shell, Get(key, "Element"), "双击设置打开曲库的快捷键");
                var title = ((IEnumerable)Get(misc, "elements")).Cast<object>().Single(e =>
                    (string)GetOptional(e, "Text") == "自动演奏" && GetOptional(e, "Description") != null);
                NativeQuickUiChecks.FinalHint(shell, title, "导入本地 TXT 数字谱，选曲后用乐器自动演奏");
                int builds = (int)Get(misc, "LayoutBuildCount");
                for (int i = 0; i < 120; i++) NativeProcessingUiChecks.Prepare(context, 960, 760, 1);
                Require((int)Get(misc, "LayoutBuildCount") == builds && ReferenceEquals(entry, Get(misc, "libraryControl")),
                    "steady library entry does not rebuild the page or lose its projected target");
                void Click(object control)
                {
                    Vector2 point = NativeToolsUiChecks.Point(Get(control, "Rect"));
                    foreach (bool down in new[] { false, true, false })
                    {
                        NativeToolsUiChecks.Mouse(point, down);
                        Call(misc, "ProcessInput", true, new KeyboardState(), point, true, true, false);
                    }
                }
                Click(key); Click(key);
                var popup = Get(shell, "HotkeyPopup");
                Require((bool)Get(popup, "Visible") && (string)Get(popup, "Target") == id,
                    "the library has its own double-click binding");
                Call(popup, "Close");
                Click(entry);
                Require((bool)Get(panel, "Visible") && (bool)Get(misc, "ConsumeLeft"), "the real Misc entry opens on release");
                Frame();
                Sample(Vector2.Zero, true);
                Require(Main.mouseLeft && PlayerInput.Triggers.Current.MouseLeft,
                    "the old Misc release cannot swallow another world press while the library is open");
                Frame();
                Frame(Keys.F5);
                Require(!(bool)Get(panel, "Visible") && !(bool)Get(state, "Visible"), "F5 closes the library and the frame");
                Frame();
                var settings = PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard].KeyStatus;
                var original = settings["Inventory"];
                try
                {
                    settings["Inventory"] = new List<string> { nameof(Keys.I) };
                    Frame(Keys.J); Frame();
                    Require((bool)Get(panel, "Visible"), "reopen before testing the rebound inventory key");
                    Frame(Keys.I);
                    Require(!(bool)Get(panel, "Visible") && !(bool)Get(state, "Visible") &&
                        (bool)Get(input, "consumeInventoryOnNextMapping"),
                        "the rebound key closes the library and consumes its delayed inventory mapping");
                }
                finally { settings["Inventory"] = original; }
                Frame(); Frame(Keys.J); Frame();
                Call(Get(shell, "renderer"), "Prepare", state, 960f, 640f, 1f);
                var navigation = Call(Get(state, "Layout"), "Navigation", 0);
                var tab = NativeToolsUiChecks.Point(navigation) + new Vector2((float)Get(state, "X"), (float)Get(state, "Y"));
                Sample(tab, true); Sample(tab, false);
                Require(!(bool)Get(panel, "Visible") && (bool)Get(state, "Visible") && (int)Get(state, "Page") == 0,
                    "the visible F5 navigation retains its real page action above the library");
            }
            finally
            {
                Call(shell, "CloseAndSubmitPosition");
                if (bindings.Get(id) != null && !bindings.Busy) Commit(null);
                Frame();
            }
        }
    }
}
