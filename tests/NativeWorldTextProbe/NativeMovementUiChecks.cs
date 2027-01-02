using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Same initialized Main, real native mapping, production Shell/layout/
    // renderer and preference owner. Only physical input is supplied by this
    // owned fixture; no business Execute call stands in for a click.
    internal static class NativeMovementUiChecks
    {
        private const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static Action<Player> onJump;
        private static int limiterCalls, wheelPosition;
        private static bool rightDown;
        private static readonly string[] permissionLabels = { "二段跳", "火箭靴", "飞毯", "翅膀", "马掌", "雨伞", "抓钩", "飞行坐骑", "精灵腿", "免摔坐骑", "传送杖", "重力球", "蜘蛛网" };
        internal static void Run(Main game, object context, Action<Keys[]> input, Action draw, string output, Action<int, int, bool> pointer = null)
        {
            Require(pointer != null, "Movement UI needs an actual native mouse sampling callback");
            var h = new Frames(context, input, pointer);
            var movement = Get(context, "Movement"); var shell = Get(context, "Shell"); var state = Get(shell, "State");
            var bindings = (HotkeyBindings)Get(Get(shell, "hotkeys"), "Bindings");
            var registry = (HotkeyRegistry)Get(Get(shell, "hotkeys"), "Registry");
            var popup = Get(shell, "HotkeyPopup");
            string[] ids = { "movement.simulated-jump", "movement.continuous-dash", "movement.teleport-correction", "movement.smart-fall-protection", "movement.grapple-range" };
            string[] names = { "模拟连跳", "连续冲刺", "传送修正", "智能防摔", "抓钩射程预览" };
            var observer = new Harmony("JueMingR.Tests.Movement.UiOwners");
            observer.Patch(typeof(Player).GetMethod("JumpMovement", F), postfix: new HarmonyMethod(typeof(NativeMovementUiChecks), nameof(InWorldJump)));
            observer.Patch(typeof(Player).GetMethod("LimitPointToPlayerReachableArea", F), prefix: new HarmonyMethod(typeof(NativeMovementUiChecks), nameof(Limited)));
            wheelPosition = PlayerInput.MouseInfo.ScrollWheelValue;
            rightDown = false;
            // Add only the two physical inputs the existing fixture callback
            // cannot express. Native mapping still owns every derived edge.
            observer.Patch(typeof(Mouse).GetMethod("GetState", Type.EmptyTypes), postfix: new HarmonyMethod(typeof(NativeMovementUiChecks), nameof(AdditionalMouseInputs)));
            float scale = Main.UIScale;
            try
            {
                NativeQuickItemChecks.Until(() => { h.Frame(); return (bool)Get(movement, "ControlsEnabled") && bindings.Loaded; });
                for (int i = 0; i < ids.Length; i++) if ((bool)Call(movement, "IsEnabled", i)) Require((bool)Call(movement, "SetEnabled", i, false), "prepare isolated OFF state");
                Type mode = movement.GetType().Assembly.GetType("JueMingR.Features.Movement.ContinuousDashMode", false) ?? Get(movement, "DashMode").GetType();
                Call(movement, "SetDashMode", Enum.Parse(mode, "DoubleTap"));
                h.Open(); h.Navigate(11);
                var rows = h.Elements().Where(e => names.Contains((string)GetOptional(e, "Text"))).ToArray();
                Require(rows.Select(e => (string)Get(e, "Text")).SequenceEqual(names), "real movement page has five ordered names");
                Require(h.Elements().Count(e => ids.Contains((string)GetOptional(e, "HotkeyTarget"))) == ids.Length, "five standard row-end binding slots");
                Require(h.Elements().Any(e => GetOptional(e, "Command")?.ToString() == "MovementFallConfigure"), "Fall configuration has a visible standard button and real command.");
                var savedPermissions = Get(movement, "SmartFallProtection");
                SmartFallPopup(game, h, movement, shell, state, savedPermissions, output);
                GrapplePopup(game, h, movement, shell, output);
                for (int i = 0; i < ids.Length; i++) Require(registry.Find(ids[i]) != null, "real shared registry owns action " + ids[i]);
                Require(Get(movement, "DashMode").ToString() == "DoubleTap", "OFF presentation begins with the specified mode");
                h.ClickCommand("MovementDashMode");
                Require(!(bool)Call(movement, "IsEnabled", 1) && Get(movement, "DashMode").ToString() == "Hold", "actual mode click changes preference while main switch remains OFF");
                h.ClickCommand("MovementDashOn"); h.ClickCommand("MovementDashOff");
                Require(!(bool)Call(movement, "IsEnabled", 1) && Get(movement, "DashMode").ToString() == "Hold", "real ON/OFF commands retain independent mode");
                h.Hover(h.Command("MovementDashMode")); Render(game, shell, Path.Combine(output, "movement-mode-off-hold.png"));
                var hint = Get(Get(shell, "renderer"), "HintLayout");
                Require((bool)Get(hint, "Visible") && (string)Get(hint, "text") == "按住方向键冲刺", "actual mode-button hint reflects OFF owner's current mode");
                h.ClickCommand("MovementDashMode"); h.Hover(h.Command("MovementDashMode")); Render(game, shell, null);
                Require((string)Get(hint, "text") == "双击按住方向键冲刺", "mode-button hint refreshes after actual switch");
                foreach (float ui in new[] { 1f, 1.5f })
                {
                    Main.UIScale = ui; PlayerInput.CacheOriginalScreenDimensions(); h.Frame(); h.Frame(); h.Navigate(11);
                    Columns(h);
                    h.ClickCommand("MovementDashMode"); Columns(h);
                    Require(!(bool)Call(movement, "IsEnabled", 1) && Get(movement, "DashMode").ToString() == "Hold", "scaled left-of-ON mode button remains usable while OFF");
                    h.ClickCommand("MovementDashMode"); Columns(h);
                    foreach (string command in new[] { "MovementJumpOn", "MovementJumpOff", "MovementTeleportOn", "MovementTeleportOff", "MovementFallOn", "MovementFallOff" }) h.ClickCommand(command);
                    h.Hover(h.Elements().Single(e => (string)GetOptional(e, "Text") == "模拟连跳")); Render(game, shell, Path.Combine(output, "movement-page-ui-" + (int)(ui * 100) + ".png"));
                    Require((bool)Get(hint, "Visible") && (string)Get(hint, "text") == "按住跳跃键连跳，类似蛙腿效果", "name hover uses the actual final approved description at UI scale=" + Main.UIScale);
                    Require(!(bool)Call(movement, "IsEnabled", 0) && !(bool)Call(movement, "IsEnabled", 2), "scaled clicks reach exact owning settings");
                }
                Main.UIScale = 1; h.Frame(); h.Frame();
                for(int capability=0;capability<13;capability++)
                    Require((bool)Call(Get(movement,"SmartFallProtection"),"Allows",capability)==(bool)Call(savedPermissions,"Allows",capability), "Configuration and real main-switch clicks preserve the loaded permission bit "+capability);
                for (int feature = 0; feature < ids.Length; feature++)
                {
                    string id = ids[feature]; object icon = h.Elements().Single(e => (string)GetOptional(e, "HotkeyTarget") == id);
                    h.Click(h.Point(icon)); h.Click(h.Point(icon));
                    Require((bool)Get(popup, "Visible") && (string)Get(popup, "Target") == id, "real double-click opens shared recorder for " + id);
                    h.ClickPopup("Record"); Require((bool)Get(popup, "Capturing"), "actual Record button owns capture");
                    if (feature == 0)
                    {
                        Require(!(bool)Get(shell, "CanMovementInput"), "actual recorder is a movement owner");
                        Require((bool)Call(movement, "SetEnabled", 2, true), "prepare gated teleport preference");
                        Gate(game, context, false, "actual-recording-owner");
                    }
                    Keys key = feature == 0 ? Keys.F20 : feature == 1 ? Keys.F21 : feature == 2 ? Keys.F22 : feature == 3 ? Keys.F23 : Keys.F19;
                    h.Frame(Keys.LeftControl); h.Frame(Keys.LeftControl, key); h.Frame(Keys.LeftControl, key); h.Frame(); h.Frame();
                    NativeQuickItemChecks.Until(() => { h.Frame(); return !bindings.Busy; });
                    Require(bindings.CompletionSucceeded && bindings.Get(id) != null && bindings.Get(id).MainKey == (int)key, "actual shared recorder saved " + id);
                    h.ClickPopup("Close"); h.Frame();
                    Call(shell, "CloseAndSubmitPosition"); h.Frame();
                    bool before = (bool)Call(movement, "IsEnabled", feature);
                    h.Frame(Keys.LeftControl, key); h.Frame(Keys.LeftControl, key); h.Frame(); h.Frame();
                    Require((bool)Call(movement, "IsEnabled", feature) != before, "real mapped saved hotkey toggles exact feature " + feature);
                    var feedback = Get(context, "ShortFeedback");
                    Require(NativeShortFeedbackChecks.Has(feedback, names[feature] + (feature == 1 ? "（双击）" : "") + ((bool)Call(movement, "IsEnabled", feature) ? " 已开启" : " 已关闭")), "real toggle has standard state and current-mode feedback");
                    if (feature == 1) ModeReceipts(h, movement, feedback, key);
                    h.Open(); h.Navigate(11);
                }
                if (!(bool)Call(movement, "IsEnabled", 2)) h.ClickCommand("MovementTeleportOn");
                h.Pointer(20, 20, false); h.Frame(); h.Frame();
                Require((bool)Get(state, "Visible") && !(bool)Get(shell, "OwnsPointer") && (bool)Get(shell, "CanMovementInput"), "ordinary visible F5 with pointer outside is not a movement barrier");
                Gate(game, context, true, "F5-visible-pointer-outside");
                h.Pointer(20, 20, false); h.Frame(); h.Frame(); Main.playerInventory = true;
                try { Gate(game, context, true, "ordinary-backpack-visible"); } finally { Main.playerInventory = false; }
                var buttonPoint = h.Point(h.Command("MovementDashMode")); h.Pointer((int)buttonPoint.X, (int)buttonPoint.Y, true); h.Frame();
                Require((bool)Get(shell, "OwnsPointer"), "actual F5 button press owns pointer");
                Gate(game, context, false, "F5-consumed-press");
                h.Pointer((int)buttonPoint.X, (int)buttonPoint.Y, false); h.Frame(); h.Frame();
                h.Pointer(20, 20, false); h.Frame(); h.Frame();
                Main.drawingPlayerChat = true;
                try { Gate(game, context, false, "native-chat-owner"); } finally { Main.drawingPlayerChat = false; }
                PlayerInput.WritingText = true;
                try { Gate(game, context, false, "native-writing-owner"); } finally { PlayerInput.WritingText = false; }
                // A real popup remains a modal even after recording stopped
                // and the pointer moved outside its panel.
                object teleportIcon = h.Elements().Single(e => (string)GetOptional(e, "HotkeyTarget") == ids[2]);
                h.Click(h.Point(teleportIcon)); h.Click(h.Point(teleportIcon)); h.Pointer(20, 20, false); h.Frame();
                Require((bool)Get(popup, "Visible") && !(bool)Get(popup, "Capturing"), "real non-recording modal remains open");
                Gate(game, context, false, "actual-binding-modal-outside");
                h.ClickPopup("Close"); h.Frame(); h.Frame();
                Console.WriteLine("PASS MOVEMENT UI actual native input/F5 navigation/five rows, smart-fall and grapple range popups, OFF mode/owning settings,100/150% renderer+hitboxes,five shared record/save/toggle feedback,real world Session and F5/backpack/text/record/modal pointer gates; physical focus/IME/owner-experience=NOT_EVALUATED");
            }
            finally
            {
                onJump = null; observer.UnpatchAll(observer.Id); Main.UIScale = scale; Main.drawingPlayerChat = false; PlayerInput.WritingText = false;
                Call(popup, "Close"); Call(shell, "CloseAndSubmitPosition"); h.Pointer(1400, 540, false); h.Frame(); h.Frame();
            }
        }

        private static void GrapplePopup(Main game, Frames h, object movement, object shell, string output)
        {
            var popup = Get(shell, "GrappleRangePopup");
            var editor = Get(popup, "ColorPage");
            var saved = Get(movement, "GrappleRange");
            object Options() => Get(movement, "GrappleRange");
            Vector2 Button(string part) => ToScreen(Get(Get(popup, part), "Rect"));
            int width = Main.screenWidth, height = Main.screenHeight;
            float scale = Main.UIScale;
            try
            {
                Main.screenWidth = 1280; Main.screenHeight = 720; Main.UIScale = 1.5f;
                PlayerInput.CacheOriginalScreenDimensions(); h.Frame(); h.Frame();
                h.Reveal("MovementGrappleConfigure"); h.ClickCommand("MovementGrappleConfigure");
                Require((bool)Get(popup, "Visible") && !(bool)Get(Get(shell, "smartFallPopup"), "Visible"), "range has an independent configuration popup");
                h.Click(Button("Circle")); h.Click(Button("Off"));
                Render(game, shell, Path.Combine(output, "movement-grapple-plain.png"), Get(Get(popup, "Off"), "Rect"), false);
                h.Click(Button("Arc")); h.Click(Button("On"));
                Require((bool)Get(Options(), "ArcOnly") && !(bool)Get(Options(), "Emphasize"), "forced arc ignores disabled buttons");
                Render(game, shell, Path.Combine(output, "movement-grapple-arc.png"), Get(Get(popup, "Arc"), "Rect"), true);
                h.Click(ToScreen(Get(popup, "AngleTrack"))); h.Click(Button("Circle"));
                Require(!(bool)Get(Options(), "EmphasisActive") && Math.Abs((int)Get(Options(), "Angle") - 55) <= 1, "stored angle survives returning to an unaccented ring");
                var panel = Get(popup, "Panel");
                h.Click(Button("EditColor"));
                var layout = Get(editor, "Layout");
                Require((bool)Get(editor, "Visible") && panel.Equals(Get(layout, "Panel")), "same rectangle becomes the color page");
                Render(game, shell, Path.Combine(output, "movement-grapple-color.png"));
                var hue = ((IList)Get(layout, "Sliders"))[0];
                var point = ToScreen(hue) + new Vector2(Coord(panel, "X"), Coord(panel, "Y")) * Main.UIScale;
                var before = Options();
                h.Mouse(point, true);
                Require(GetOptional(movement, "rangePreview") != null && before.Equals(Options()), "color drag previews before submitting");
                h.Mouse(point, false);
                Require(GetOptional(movement, "rangePreview") == null && (int)Get(Options(), "Rgb") == (int)Get(Get(editor, "Editor"), "Rgb"), "release commits the preview to the live owner");
                int angle = (int)Get(Options(), "Angle");
                h.ClickPopup("Reset", editor); h.ClickPopup("Back", editor);
                Require((int)Get(Options(), "Rgb") == 0xC5F4FC && (int)Get(Options(), "Angle") == angle &&
                    !(bool)Get(editor, "Visible") && (bool)Get(popup, "Visible"), "reset changes color only and Back returns");
                h.Click(Button("EditColor")); h.ClickPopup("Close", editor);
                Require(!(bool)Get(popup, "Visible") && !(bool)Get(popup, "OwnsTextToken") && !(bool)Call(movement, "IsEnabled", 4), "color X closes the whole popup without enabling range");
            }
            finally
            {
                Call(popup, "Close"); Call(movement, "SetGrappleRange", saved);
                Main.screenWidth = width; Main.screenHeight = height; Main.UIScale = scale;
                PlayerInput.CacheOriginalScreenDimensions(); h.Frame(); h.Frame();
            }
        }

        private static void SmartFallPopup(Main game, Frames frames, object movement, object shell, object state, object saved, string output)
        {
            var popup = Get(shell, "smartFallPopup");
            var layout = Get(state, "Layout");
            var hint = Get(Get(shell, "renderer"), "HintLayout");
            Require(!(bool)Get(popup, "Visible"), "configuration starts closed");
            float scale = Main.UIScale, zoom = Main.GameZoomTarget;
            int width = Main.screenWidth, height = Main.screenHeight;
            var zoomIn = PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard].KeyStatus["ViewZoomIn"];
            bool addMouse2 = !zoomIn.Contains("Mouse2"), addX = !zoomIn.Contains("X");
            if (addMouse2) zoomIn.Add("Mouse2");
            if (addX) zoomIn.Add("X");
            try
            {
                Main.UIScale = 1; PlayerInput.CacheOriginalScreenDimensions(); frames.Frame(); frames.Frame();
                float parentHeight = (float)Get(layout, "ContentHeight");
                frames.ClickCommand("MovementFallConfigure");
                PopupGeometry(popup, full: true);
                frames.Mouse(CellPoint(popup, 0), false, Keys.A);
                frames.Frame(Keys.A);
                Require(PlayerInput.Triggers.Current.Left, "hovering the permission popup preserves independent native A input");
                frames.Frame(); frames.Frame();
                Require((float)Get(layout, "ContentHeight") == parentHeight && !frames.Elements().Any(e => permissionLabels.Contains((string)GetOptional(e, "Text"))),
                    "the opened grid contributes no permission rows or height to its parent");
                frames.ClickCommand("MovementFallOn");
                Require(!(bool)Get(popup, "Visible") && !(bool)Call(movement, "IsEnabled", 3), "an outside dismissal cannot activate the underlying ON button");
                frames.ClickCommand("MovementFallConfigure");
                PopupGeometry(popup, full: true);
                object firstCell = Call(popup, "Cell", 0);
                var before = Get(movement, "SmartFallProtection");
                frames.Mouse(CellPoint(popup, 0), true);
                Main.screenWidth = 960; Main.screenHeight = 390; Main.UIScale = 1.5f;
                PlayerInput.CacheOriginalScreenDimensions(); frames.Frame();
                Require(Main.UIScale == 1.5f && PlayerInput.OriginalScreenSize == new Vector2(960, 390), "short popup test uses the intended native viewport and scale");
                PopupGeometry(popup, full: false);
                frames.Mouse(CellPoint(popup, 0), false);
                Require((bool)Get(popup, "ConsumeLeft") && before.Equals(Get(movement, "SmartFallProtection")),
                    "release on the same capability after resize must not toggle it");
                Require(ReferenceEquals(firstCell, Call(popup, "Cell", 0)), "scale and viewport reflow reuse the measured virtual grid");

                ScrollToSpiderweb(frames, popup, state);
                var spiderweb = Call(popup, "CellRect", 12);
                var point = ToScreen(spiderweb);
                if (!(bool)Call(saved, "Allows", 12)) frames.Click(point);
                frames.Mouse(ToScreen(Get(popup, "CloseRect")), false);
                Render(game, shell, Path.Combine(output, "movement-cobweb-checked.png"), spiderweb, true);
                frames.Click(point);
                Require(!(bool)Call(Get(movement, "SmartFallProtection"), "Allows", 12) && !(bool)Call(movement, "IsEnabled", 3),
                    "the thirteenth cell's real click toggles its permission while the main switch stays off");
                frames.Mouse(ToScreen(Get(popup, "CloseRect")), false);
                Render(game, shell, Path.Combine(output, "movement-cobweb-permission.png"), spiderweb, false);
                frames.Mouse(point, false);
                Render(game, shell, null);
                Require((bool)Get(hint, "Visible") && (string)Get(hint, "text") == "允许消耗背包中的蜘蛛网进行防摔",
                    "the real rendered hint explains consumption without another option label or row");

                var preferences = Get(movement, "preferences");
                NativeQuickItemChecks.Until(() => { frames.Frame(); return Get(Get(preferences, "Snapshot"), "Status").ToString() == "Saved"; });
                string path = (string)Get(Get(preferences, "storage"), "path");
                var reopened = new JueMingR.Features.Movement.MovementPreferenceCodec().Decode(File.ReadAllBytes(path)).SmartFallProtection;
                Require(!reopened.Cobweb && !reopened.Enabled, "the actual click persists spiderweb OFF independently of the main switch in a fresh file read");
                for (int i = 0; i < 12; i++) Require(reopened.Allows(i) == (bool)Call(saved, "Allows", i), "saved permission preserves original bit " + i);
                frames.Click(ToScreen(Get(popup, "CloseRect")));
                Require(!(bool)Get(popup, "Visible"), "the native close button retires its interaction state");
                Call(shell, "CloseAndSubmitPosition"); frames.Frame(); frames.Open(); frames.Navigate(11);
                frames.Reveal("MovementFallConfigure"); frames.ClickCommand("MovementFallConfigure");
                Require((bool)Get(popup, "Visible") && !(bool)Call(Get(movement, "SmartFallProtection"), "Allows", 12), "the real F5 reopen keeps the saved permission");
                ScrollToSpiderweb(frames, popup, state);
                point = CellPoint(popup, 12);
                frames.Click(point);
                Require((bool)Call(Get(movement, "SmartFallProtection"), "Allows", 12), "the same cell turns the permission back on");
                if (!(bool)Call(saved, "Allows", 12)) frames.Click(point);

                Main.GameZoomTarget = 1.25f;
                frames.Frame(Keys.D);
                rightDown = true; frames.Mouse(point, false, Keys.D);
                Require(PlayerInput.MouseInfo.RightButton == ButtonState.Pressed && (bool)Get(popup, "ConsumeRight") &&
                    !PlayerInput.Triggers.Current.MouseRight && !PlayerInput.Triggers.Current.ViewZoomIn && Main.GameZoomTarget == 1.25f && PlayerInput.Triggers.Current.Right,
                    "the first Mouse2 source cannot reach native pre-Shell zoom or world interaction, while independent D survives");
                frames.Mouse(point, true, Keys.D);
                Require((bool)Get(popup, "ConsumeLeft") && (bool)Get(popup, "ConsumeRight") && !PlayerInput.Triggers.Current.MouseLeft && !PlayerInput.Triggers.Current.MouseRight,
                    "both physical mouse buttons are consumed while held over the popup");
                frames.Pointer(10, 10, true); frames.Frame(Keys.D);
                Require(PlayerInput.Triggers.Current.Right && !PlayerInput.Triggers.Current.MouseLeft && !PlayerInput.Triggers.Current.MouseRight && Main.GameZoomTarget == 1.25f,
                    "held tails outside the popup preserve D and still filter native mouse bindings");
                frames.Frame(Keys.X, Keys.D); frames.Frame(Keys.X, Keys.D);
                Require(PlayerInput.Triggers.Current.Right && Main.GameZoomTarget > 1.25f && !PlayerInput.Triggers.Current.MouseRight,
                    "the keyboard co-bound to the same native zoom action stays live beside the Mouse2 tail");
                frames.Frame(Keys.Escape, Keys.D);
                Require(!(bool)Get(popup, "Visible") && (bool)Get(state, "Visible") && (bool)Get(popup, "ConsumeLeft") && (bool)Get(popup, "ConsumeRight"),
                    "a fresh Escape closes only the popup and both held tails survive");
                frames.Pointer(10, 10, false); frames.Frame(Keys.Escape, Keys.D);
                Require((bool)Get(state, "Visible") && (bool)Get(popup, "ConsumeLeft") && (bool)Get(popup, "ConsumeRight") &&
                    !PlayerInput.Triggers.JustReleased.MouseLeft && PlayerInput.Triggers.Current.Right,
                    "holding Escape cannot close F5, and only the owned mouse/key sources are retired");
                rightDown = false; frames.Frame();
                Require(!(bool)Get(popup, "ConsumeLeft") && (bool)Get(popup, "ConsumeRight") && !PlayerInput.Triggers.JustReleased.MouseRight,
                    "the independently timed right release is also consumed");
                frames.Frame();
                Require(!(bool)Get(popup, "OwnsPointer") && (bool)Get(state, "Visible"), "the released tails do not remain active");
            }
            finally
            {
                rightDown = false;
                if (addMouse2) zoomIn.Remove("Mouse2");
                if (addX) zoomIn.Remove("X");
                Main.screenWidth = width; Main.screenHeight = height; PlayerInput.CacheOriginalScreenDimensions(); Main.UIScale = scale;
                frames.Frame(); frames.Frame(); Main.GameZoomTarget = zoom;
            }
        }

        private static void PopupGeometry(object popup, bool full)
        {
            int end = (int)Get(popup, "EndCell"), first = (int)Get(popup, "FirstCell"), max = (int)Get(popup, "Maximum");
            Require((bool)Get(popup, "Visible") && (int)Get(popup, "Columns") == 2 && first == 0 && (full ? max == 0 && end == 13 : max > 0 && end < 13),
                "real full and short viewports use the measured two-column layout");
            object panel = Get(popup, "Panel"), view = Get(popup, "View");
            var screen = PlayerInput.OriginalScreenSize;
            Require(Coord(panel, "X") >= 0 && Coord(panel, "Y") >= 0 && Coord(panel, "Right") * Main.UIScale <= screen.X &&
                Coord(panel, "Bottom") * Main.UIScale <= screen.Y, "the real anchored popup fits the viewport");
            for (int i = first; i < end; i++)
            {
                object cell = Call(popup, "Cell", i), rect = Call(popup, "CellRect", i);
                Require((string)Get(cell, "Text") == permissionLabels[i] && Get(cell, "Kind").ToString() == "Button" &&
                    Coord(rect, "Width") - Coord(Get(cell, "TextSize"), "Width") >= 35.99f &&
                    Coord(rect, "Y") >= Coord(view, "Y") && Coord(rect, "Bottom") <= Coord(view, "Bottom"),
                    "one complete measured label with side clearance per visible option");
                if (i % 2 == 1)
                {
                    var previous = Call(popup, "CellRect", i - 1);
                    Require(Coord(previous, "Y") == Coord(rect, "Y") && Coord(previous, "Right") < Coord(rect, "X"), "visible cells form disjoint two-column rows");
                }
            }
        }

        private static void ScrollToSpiderweb(Frames frames, object popup, object state)
        {
            int max = (int)Get(popup, "Maximum");
            float parentScroll = (float)Get(state, "Scroll");
            var view = Get(popup, "View");
            var player = Main.LocalPlayer;
            int slot = player.selectedItem;
            var hotbar = typeof(Player).GetMethod("HandleHotbarControls", F);
            for (int i = (int)Get(popup, "Scroll"); i < max; i++)
            {
                frames.Wheel(ToScreen(view), -120);
                Require((int)Get(popup, "Scroll") == i + 1 && (float)Get(state, "Scroll") == parentScroll &&
                    PlayerInput.ScrollWheelDelta == 0 && PlayerInput.ScrollWheelDeltaForUI == 0 && PlayerInput.MouseInfo.ScrollWheelValue == wheelPosition,
                    "on the consumer frame a physical wheel step moves only one popup row and leaves neither mapped delta");
                hotbar.Invoke(player, null); player.selectedItemState.Update();
                Require(player.selectedItem == slot, "the real hotbar consumer does not receive the popup wheel");
            }
            Require(max > 0 && (int)Get(popup, "EndCell") == 13 && Coord(Call(popup, "CellRect", 12), "Bottom") <= Coord(view, "Bottom"),
                "the full thirteenth hit region is reached inside the short viewport");
        }

        private static float Coord(object rect, string component) => (float)Get(rect, component);
        private static Vector2 ToScreen(object rect) => NativeToolsUiChecks.Point(rect) * Main.UIScale;
        private static Vector2 CellPoint(object popup, int i) => ToScreen(Call(popup, "CellRect", i));
        private static void AdditionalMouseInputs(ref MouseState __result)
        {
            __result = new MouseState(__result.X, __result.Y, wheelPosition, __result.LeftButton, __result.MiddleButton,
                rightDown ? ButtonState.Pressed : ButtonState.Released, __result.XButton1, __result.XButton2);
        }

        private static void Gate(Main game, object context, bool allowed, string label)
        {
            object movement = Get(context, "Movement"); bool observed = false; int calls = 0;
            var p = Main.LocalPlayer; Vector2 before = p.position;
            onJump = player =>
            {
                if (!ReferenceEquals(player, p) || observed) return;
                observed = true; Require((bool)Call(movement, "CanCorrectTeleport", p) == allowed, "real Update Session permission " + label);
                Vector2 target = new Vector2(Main.mouseX + Main.screenPosition.X - p.width / 2,
                    p.gravDir == 1 ? Main.mouseY + Main.screenPosition.Y - p.height : Main.screenPosition.Y + Main.screenHeight - Main.mouseY);
                p.LimitPointToPlayerReachableArea(ref target);
                int x = (int)((target.X + p.width / 2) / 16), y = (int)((target.Y + p.height / 2) / 16);
                Tile tile = Main.tile[x, y]; bool active = tile.active(), solid = Main.tileSolid[1]; ushort type = tile.type;
                try
                {
                    tile.active(true); tile.type = 1; Main.tileSolid[1] = true;
                    p.itemAnimation = 20; p.itemTime = 0; limiterCalls = 0;
                    typeof(Player).GetMethod("ItemCheck_UseTeleportRod", F).Invoke(p, new object[] { new Item { type = 5335, useTime = 20 } });
                    calls = limiterCalls;
                    Require(p.itemTime == 20 && (allowed ? calls > 1 : calls == 1), "real native rod consumer " + label + " limiter-count=" + calls);
                }
                finally { tile.active(active); tile.type = type; Main.tileSolid[1] = solid; }
            };
            try { typeof(Main).GetMethod("DoUpdateInWorld_Inner", F).Invoke(game, null); }
            finally { onJump = null; p.position = before; p.velocity = Vector2.Zero; p.itemAnimation = p.itemTime = 0; }
            Require(observed && !(bool)Call(movement, "CanCorrectTeleport", p), "actual world update closes permission after native consumer " + label);
            Console.WriteLine("MOVEMENT UI OWNER " + label + " allowed=" + allowed + " native-limit-calls=" + calls);
        }
        private static void InWorldJump(Player __instance) { onJump?.Invoke(__instance); }
        private static void ModeReceipts(Frames frames, object movement, object feedback, Keys key)
        {
            foreach (string mode in new[] { "Hold", "DoubleTap" })
            {
                frames.Open(); frames.Navigate(11); Call(feedback, "Clear");
                if (Get(movement, "DashMode").ToString() != mode) frames.ClickCommand("MovementDashMode");
                frames.ClickCommand("MovementDashOn"); frames.ClickCommand("MovementDashOff");
                Require((int)Get(feedback, "Count") == 0, "ordinary F5 mode/ON/OFF clicks remain silent");
                Call(Get(frames, "shell"), "CloseAndSubmitPosition"); frames.Frame(); frames.Frame();
                string detail = mode == "Hold" ? "按住" : "双击";
                foreach (bool on in new[] { true, false })
                {
                    Call(feedback, "Clear");
                    frames.Frame(Keys.LeftControl, key); frames.Frame(Keys.LeftControl, key); frames.Frame(); frames.Frame();
                    Require((bool)Call(movement, "IsEnabled", 1) == on && Get(movement, "DashMode").ToString() == mode,
                        "real shared dash key toggles enabled and retains selected mode " + mode);
                    Require(NativeShortFeedbackChecks.Has(feedback, "连续冲刺（" + detail + "）" + (on ? " 已开启" : " 已关闭")),
                        "real enabled/disabled receipt uses effective/prior mode " + mode);
                }
                // Do not clear or replace the OFF result: the actual mode
                // command must retire it through the existing display owner.
                frames.Open(); frames.Navigate(11); frames.ClickCommand("MovementDashMode");
                Require(!(bool)Call(movement, "IsEnabled", 1) && (int)Get(feedback, "Count") == 0,
                    "Changing mode while OFF retires the old mode receipt without publishing an F5 result");
            }
        }
        private static void Columns(Frames frames)
        {
            object mode = Get(frames.Command("MovementDashMode"), "Rect"), on = Get(frames.Command("MovementDashOn"), "Rect"), off = Get(frames.Command("MovementDashOff"), "Rect");
            float onX = (float)Get(on, "X"), offX = (float)Get(off, "X");
            Require((float)Get(mode, "X") + (float)Get(mode, "Width") < onX && onX + (float)Get(on, "Width") < offX, "final dash order is mode, ON, OFF");
            foreach (string feature in new[] { "Jump", "Teleport", "Fall", "Grapple" })
            {
                Require(Math.Abs((float)Get(Get(frames.Command("Movement" + feature + "On"), "Rect"), "X") - onX) < .01f &&
                    Math.Abs((float)Get(Get(frames.Command("Movement" + feature + "Off"), "Rect"), "X") - offX) < .01f,
                    "all five rows share ON/OFF columns at actual UI scale=" + Main.UIScale);
            }
        }
        private static void Limited() { limiterCalls++; }
        private static void Render(Main game, object shell, string path, object cell = null, bool marked = false)
        {
            var device = game.GraphicsDevice; var old = device.GetRenderTargets();
            using (var target = new RenderTarget2D(device, Main.screenWidth, Main.screenHeight, false, SurfaceFormat.Color, DepthFormat.None))
            {
                device.SetRenderTarget(target); device.Clear(Color.CornflowerBlue);
                Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Main.UIScaleMatrix);
                try { Call(shell, "DrawLayer"); }
                finally { Main.spriteBatch.End(); device.SetRenderTargets(old); }
                Require(!(bool)Get(shell, "Failed"), "production movement renderer stays healthy");
                if (cell != null) CheckPermissionLine(target, cell, marked);
                if (path != null) using (var file = File.Create(path)) target.SaveAsPng(file, target.Width, target.Height);
            }
        }
        private static void CheckPermissionLine(RenderTarget2D target, object cell, bool allowed)
        {
            var pixels = new Color[target.Width * target.Height]; target.GetData(pixels);
            float scale = Main.UIScale, x = Coord(cell, "X"), y = Coord(cell, "Y"), right = Coord(cell, "Right"), bottom = Coord(cell, "Bottom");
            Color expected = allowed ? Color.LightGreen : Color.IndianRed;
            int first = int.MaxValue, last = -1, ink = 0;
            for (int py = (int)Math.Ceiling(y * scale); py < (int)Math.Floor(bottom * scale); py++)
                for (int px = (int)Math.Ceiling(x * scale); px < (int)Math.Floor(right * scale); px++)
                {
                    Color pixel = pixels[py * target.Width + px];
                    if (pixel != Color.LightGreen && pixel != Color.IndianRed) continue;
                    Require(pixel == expected && py >= (bottom - 6) * scale, "only the stored permission color appears below the scrolled label");
                    first = Math.Min(first, py); last = Math.Max(last, py); ink++;
                }
            Require(last - first == 1 && ink > 20, "permission produces a two-device-pixel green or red underline");
        }
        private sealed class Frames
        {
            private readonly object context, shell, state;
            private readonly Action<Keys[]> input;
            private readonly Action<int, int, bool> pointer;
            internal Frames(object context, Action<Keys[]> input, Action<int, int, bool> pointer)
            { this.context = context; shell = Get(context, "Shell"); state = Get(shell, "State"); this.input = input; this.pointer = pointer; }
            internal void Pointer(int x, int y, bool down) { pointer(x, y, down); }
            internal void Frame(params Keys[] keys)
            {
                Call(shell, "BeforeInput"); input(keys); Call(shell, "ProcessInput"); Call(context, "UpdateShell");
                Require(!(bool)Get(shell, "Failed"), "actual native mapping,Shell and layout remain healthy");
            }
            internal void Open()
            { if ((bool)Get(state, "Visible")) return; Pointer(20, 20, false); Frame(); Frame(); Frame(Keys.F5); Frame(Keys.F5); Frame(); Frame(); Require((bool)Get(state, "Visible"), "real F5 opens movement shell"); }
            internal object[] Elements() => ((IEnumerable)Get(Get(state, "Layout"), "Elements")).Cast<object>().ToArray();
            internal object Command(string command) => Elements().Single(e => Get(e, "Command").ToString() == command);
            internal Vector2 Point(object element)
            {
                var rect = Get(element, "Rect"); var view = Get(Get(state, "Layout"), "Viewport");
                return (new Vector2((float)Get(state, "X") + (float)Get(view, "X") + (float)Get(rect, "X") + (float)Get(rect, "Width") / 2,
                    (float)Get(state, "Y") + (float)Get(view, "Y") + (float)Get(rect, "Y") - (float)Get(state, "Scroll") + (float)Get(rect, "Height") / 2)) * Main.UIScale;
            }
            internal void Click(Vector2 point)
            { Pointer((int)point.X, (int)point.Y, false); Frame(); Pointer((int)point.X, (int)point.Y, true); Frame(); Pointer((int)point.X, (int)point.Y, false); Frame(); Frame(); }
            internal void Mouse(Vector2 point, bool down, params Keys[] keys)
            { Pointer((int)point.X, (int)point.Y, down); Frame(keys); }
            internal void Wheel(Vector2 point, int delta)
            { wheelPosition += delta; Mouse(point, false); }
            internal void Reveal(string command)
            {
                var view = Get(Get(state, "Layout"), "Viewport");
                float top = (Coord(state, "Y") + Coord(view, "Y")) * Main.UIScale;
                float bottom = top + Coord(view, "Height") * Main.UIScale;
                var center = ToScreen(view) + new Vector2(Coord(state, "X"), Coord(state, "Y")) * Main.UIScale;
                for (int i = 0; i < 10 && Point(Command(command)).Y >= bottom; i++) Wheel(center, -120);
                float y = Point(Command(command)).Y;
                Require(y >= top && y < bottom, "the actual parent scroll exposes the configuration entry");
            }
            internal void ClickCommand(string command) { Click(Point(Command(command))); }
            internal void Hover(object element) { var point = Point(element); Pointer((int)point.X, (int)point.Y, false); Frame(); }
            internal void Navigate(int page)
            {
                var rect = Call(Get(state, "Layout"), "Navigation", page);
                Click((new Vector2((float)Get(state, "X") + (float)Get(rect, "X") + (float)Get(rect, "Width") / 2,
                    (float)Get(state, "Y") + (float)Get(rect, "Y") + (float)Get(rect, "Height") / 2)) * Main.UIScale);
                Require((int)Get(state, "Page") == page, "actual navigation selects movement page");
            }
            internal void ClickPopup(string command, object owner = null)
            {
                var layout = Get(owner ?? Get(shell, "HotkeyPopup"), "Layout"); var commands = ((IEnumerable)Get(layout, "Commands")).Cast<object>().ToArray();
                var buttons = ((IEnumerable)Get(layout, "Buttons")).Cast<object>().ToArray(); int index = Array.FindIndex(commands, c => c.ToString() == command);
                Require(index >= 0, "shared popup command " + command); var panel = Get(layout, "Panel"); var rect = Get(buttons[index], "Rect");
                Click((new Vector2((float)Get(panel, "X") + (float)Get(rect, "X") + (float)Get(rect, "Width") / 2,
                    (float)Get(panel, "Y") + (float)Get(rect, "Y") + (float)Get(rect, "Height") / 2)) * Main.UIScale);
            }
        }
    }
}
