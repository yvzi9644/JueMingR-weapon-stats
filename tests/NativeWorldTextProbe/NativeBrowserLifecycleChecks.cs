using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using JueMingR.Platform.Hotkeys;
using JueMingR.Features.ItemBrowser;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Actual composition, input owners and native XNB resources. Only the world
    // and save directory are isolated; production locate/close/clear callbacks
    // remain attached throughout the regression.
    internal static class NativeBrowserLifecycleChecks
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        internal static void Run(ProbeGraphics graphics, string output, Assembly assembly)
        {
            string root = Path.Combine(Terraria.Program.SavePath, "browser-lifecycle"); Directory.CreateDirectory(root);
            typeof(NativeChestScanChecks).GetMethod("Reset", Flags).Invoke(null, null);
            typeof(NativeChestScanChecks).GetMethod("Place", Flags).Invoke(null, new object[] { 0, 20, 20, 21, 99 });
            Main.gameMenu = Main.hideUI = Main.mapFullscreen = Main.inFancyUI = Main.onlyDrawFancyUI = Main.ingameOptionsWindow = Main.drawingPlayerChat = Main.blockInput = false;
            Main.netMode = Main.myPlayer = 0; Main.LocalPlayer.active = true; Main.LocalPlayer.chest = -1; Main.LocalPlayer.position = new Vector2(300, 300); Main.LocalPlayer.gravDir = 1;
            Main.LocalPlayer.mouseInterface = Main.mouseText = false;
            Main.screenPosition = Vector2.Zero; Main.screenWidth = 960; Main.screenHeight = 640;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null); Main.GameViewMatrix.SetViewportOverride(new Viewport(0, 0, 960, 640));
            Main.Map = new Terraria.Map.WorldMap(Main.maxTilesX, Main.maxTilesY);
            Main.ActivePlayerFileData = new Terraria.IO.PlayerFileData(Path.Combine(root, "fixture.plr"), false) { Player = Main.LocalPlayer };
            Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(Path.Combine(root, "fixture.wld"), false) { UniqueId = Guid.NewGuid() };
            typeof(Main).GetField("_uiScaleMatrix", Flags).SetValue(null, Matrix.Identity);
            typeof(PlayerInput).GetField("_originalScreenWidth", Flags).SetValue(null, 960); typeof(PlayerInput).GetField("_originalScreenHeight", Flags).SetValue(null, 640);
            typeof(PlayerInput).GetField("RawMouseScale", Flags).SetValue(null, Vector2.One); PlayerInput.Triggers.Initialize();
            object context = Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker").GetNestedType("PostfixContext", Flags), Flags, null,
                new object[] { "item-browser-" + new string('9', 40), Path.Combine(root, "evidence.txt"), root }, null);
            try
            {
                Call(context, "InstallInformationSources"); Call(context, "InitializeRuntime", true);
                object shell = Get(context, "Shell"), input = Get(context, "Input"), state = Get(shell, "State"), browser = Get(context, "Browser");
                object page = Get(shell, "Browser"), knowledge = Get(browser, "Knowledge"), locator = Get(browser, "Locator");
                Set(input, "gameWindow", (Func<IntPtr>)(() => new IntPtr(1))); Set(input, "foregroundWindow", (Func<IntPtr>)(() => new IntPtr(1)));
                Set(shell, "LayersReady", true); FocusHelper.IsSelectedApplication = true;
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (!(bool)Get(Get(shell, "preferences"), "UiLoaded"))
                { Call(context, "UpdateRuntime"); if (wait.ElapsedMilliseconds > 10000) throw new TimeoutException("lifecycle settings"); Thread.Sleep(5); }
                // The shared catalog only gets one batch per new input mapping.
                for (int i = 0; i < 1800; i++)
                {
                    Call(input, "BeginUpdate"); Call(input, "AfterMapping"); Call(input, "AfterKeyboardRefresh");
                    Call(knowledge, "Step", true);
                }
                var workspace = (BrowserWorkspace)Get(knowledge, "Workspace"); var catalog = (BrowserCatalog)Get(Get(knowledge, "Native"), "Catalog");
                graphics.LoadItemTextures(catalog.Search("", 0, false).Take(64)); graphics.LoadItemTextures(new[] { 9 });
                graphics.LoadItemTextures(catalog.Search("wood", 16, true).Take(64));
                workspace.Query = "wood"; workspace.Category = 16; workspace.SortByName = true; workspace.Navigate(9, false);
                Call(Get(page, "query"), "Insert", "wood");
                Set(page, "locatorView", 2); Call(Get(page, "locator"), "Insert", "#9");
                Action<int, int, bool, bool> frame = (x, y, down, f5) =>
                {
                    Call(input, "BeginUpdate"); Call(shell, "BeforeInput"); Require(!(bool)Get(shell, "Failed"), "lifecycle BeforeInput remains healthy");
                    PlayerInput.MouseInfo = new MouseState(x, y, 0, down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                    PlayerInput.Triggers.Reset(); PlayerInput.Triggers.Current.MouseLeft = down; PlayerInput.Triggers.Update(); Main.mouseLeft = down;
                    Call(input, "AfterMapping"); Main.keyState = f5 ? new KeyboardState(Keys.F5) : new KeyboardState(); Call(input, "AfterKeyboardRefresh");
                    Call(Get(browser, "Targets"), "ProcessInput"); Call(shell, "ProcessInput"); Require(!(bool)Get(shell, "Failed"), "lifecycle ProcessInput remains healthy");
                    Call(context, "UpdateRuntime"); Call(context, "UpdateShell"); Require(!(bool)Get(shell, "Failed"), "lifecycle AfterUpdate remains healthy");
                    graphics.Pixels(() => Call(shell, "DrawLayer"), Matrix.Identity); Require(!(bool)Get(shell, "Failed"), "lifecycle Draw remains healthy");
                };
                Func<int, Point> point = command =>
                {
                    object part = ((IEnumerable)Get(page, "Parts")).Cast<object>().Single(p => (int)Get(p, "Command") == command);
                    object rect = Get(Get(part, "Element"), "Rect");
                    return new Point((int)((float)Get(rect, "X") + (float)Get(rect, "Width") / 2), (int)((float)Get(rect, "Y") + (float)Get(rect, "Height") / 2));
                };
                Action<int> click = command => { Point p = point(command); frame(p.X, p.Y, false, false); frame(p.X, p.Y, true, false); frame(p.X, p.Y, false, false); };
                frame(0, 0, false, false); frame(0, 0, false, false); Call(state, "Navigate", 3);
                frame(0, 0, false, true); frame(0, 0, false, false);
                Require((bool)Get(state, "Visible"), "real F5 key opens browser before locate");
                click(17);
                for (int i = 0; i < 100 && (bool)Get(locator, "scanning"); i++) frame(0, 0, false, false);
                Require(((IList)Get(locator, "Results")).Count == 1 && (bool)Get(state, "Visible"), "real locate click retains details until the world marker is presented");
                Require(graphics.Pixels(() => Call(locator, "Draw"), Matrix.Identity).Any(c => c.A > 0 && c.G > c.R), "located chest has world highlight");
                frame(0, 0, false, false);
                Require(!(bool)Get(state, "Visible"), "production callback closes F5 after successful marker presentation");
                frame(0, 0, false, true); frame(0, 0, false, false);
                Require((bool)Get(state, "Visible") && (int)Get(state, "Page") == 3, "real F5 key reopens the same query page after successful locate");
                Require(((IEnumerable)Get(page, "Parts")).Cast<object>().Any(p => (int)Get(p, "Command") == 27), "real pre-clear page contains locator candidates");
                click(18); frame(0, 0, false, false);
                Require(((IList)Get(locator, "Results")).Count == 0 && !(bool)Get(locator, "scanning") && ((IList)Get(locator, "Details")).Count == 0, "real clear click retires results and details");
                Require(!graphics.Pixels(() => Call(locator, "Draw"), Matrix.Identity).Any(c => c.A > 0), "cleared locator emits no world pixels");
                Require(!(bool)Get(shell, "Failed") && (bool)Get(state, "Visible"), "clear leaves F5 usable");
                Require(workspace.Query == "wood" && workspace.Category == 16 && workspace.SortByName && workspace.Selected == 9 &&
                    (string)Get(Get(page, "query"), "Text") == "wood" && (string)Get(Get(page, "locator"), "Text") == "" &&
                    ((int[])Get(page, "locatorCandidates")).Length == 0 && (int)Get(page, "locatorView") == 0,
                    "#243 clearing the locator leaves the selected material and query intact");
                Require(((IEnumerable)Get(page, "Parts")).Cast<object>().Any(p => (int)Get(p, "Command") == 19) && !((IEnumerable)Get(page, "Parts")).Cast<object>().Any(p => (int)Get(p, "Command") == 27), "actual post-clear layout shows catalog icons without locator candidates");
                graphics.Image(Path.Combine(output, "browser-after-clear.png"), () => Call(shell, "DrawLayer"), Matrix.Identity, 960, 640);
                click(5); Require(workspace.Query == "wood" && workspace.Selected == 0 && (string)Get(Get(page, "locator"), "Text") == "", "actual Back restores browsing without resurrecting locator input");
                click(6); Require(workspace.Query == "wood" && workspace.Selected == 9 && workspace.SortByName, "Forward restores prior selection, no locator history inserted");
                Call(Get(page, "locator"), "Insert", "#35");
                click(3); Require((bool)Get(page, "Choosing"), "category popup opens from an actual press and release");
                click(18); Require(!(bool)Get(page, "Choosing") && workspace.Selected == 9 && (string)Get(Get(page, "locator"), "Text") == "#35", "outside press dismisses popup without clearing locator");
                Call(Get(page, "locator"), "SelectAll"); Call(Get(page, "locator"), "DeleteSelection");
                click(11); Require((bool)Get(page, "Choosing"), "kind choice opens");
                graphics.Image(Path.Combine(output, "browser-kind-popup.png"), () => Call(shell, "DrawLayer"), Matrix.Identity, 960, 640);
                click(35); Require(!(bool)Get(page, "Choosing"), "close button retires choice");
                // Real browser press/release with unrelated search and locator
                // text. The map owns acceptance; disabling vanilla's map first
                // must preserve this page for a second, deliberate click.
                var map = Get(context, "MapFeatures");
                var search = Get(map, "Search");
                int requests = 0, requested = 0;
                var submit = (Func<int, bool>)Get(browser, "SearchMap");
                Set(browser, "SearchMap", (Func<int, bool>)(id => { requests++; requested = id; return submit(id); }));
                bool originalEnabled = Main.mapEnabled;
                try
                {
                    Call(page, "Navigate", 11, true);
                    Call(Get(page, "locator"), "Insert", "#22");
                    Call(page, "Build");
                    graphics.LoadItemTextures(((IEnumerable)Get(page, "Parts")).Cast<object>().Select(p => (int)Get(p, "Type")).Where(id => id > 0).Distinct());
                    graphics.LoadItemTextures(new[] { 22 });
                    Main.mapEnabled = false;
                    frame(0, 0, false, false);
                    int history = ((IList)Get(workspace, "history")).Count;
                    click(30);
                    Require(requests == 1 && requested == 11 && !Main.mapFullscreen && (bool)Get(state, "Visible") &&
                        workspace.Query == "wood" && workspace.Uses && workspace.Selected == 11 &&
                        GetOptional(page, "mapFailure") != null && (string)Get(Get(page, "locator"), "Text") == "#22",
                        "map refusal preserves the subject, filtered page and independent locator draft");
                    Main.mapEnabled = true;
                    click(30);
                    Require(requests == 2 && requested == 11 && Main.mapFullscreen && !(bool)Get(state, "Visible") &&
                        (bool)Get(search, "Bar") && !(bool)Get(map, "SearchEnabled") && history == ((IList)Get(workspace, "history")).Count,
                        "one accepted current-item handoff opens temporary map without writing the preference or history");
                    Main.mapFullscreen = false;
                    frame(0, 0, false, false); frame(0, 0, false, true); frame(0, 0, false, false);
                    Require(!(bool)Get(search, "Bar") && (bool)Get(state, "Visible") && workspace.Selected == 11 &&
                        workspace.Query == "wood" && workspace.Uses && (string)Get(Get(page, "locator"), "Text") == "#22",
                        "F5 reopen restores subject and both drafts");
                    click(5); Require(workspace.Selected == 9, "Back still returns to the pre-map browse history");
                    click(6); Require(workspace.Selected == 11, "Forward still reaches the ore");
                }
                finally { Main.mapEnabled = originalEnabled; Main.mapFullscreen = false; Set(browser, "SearchMap", submit); }
                Call(state, "Navigate", 2); frame(0, 0, false, false);
                graphics.Image(Path.Combine(output, "announcement-bindings.png"), () => Call(shell, "DrawLayer"), Matrix.Identity, 960, 640);
                var bindings = (HotkeyBindings)Get(Get(shell, "hotkeys"), "Bindings");
                foreach (var chordCase in new[] { Tuple.Create("LeftControl+K", "bound"), Tuple.Create("LeftControl+LeftShift+LeftAlt+Mouse5", "long") })
                {
                    HotkeyChord chord; string reason; long command;
                    Require(HotkeyChord.TryParse(chordCase.Item1, out chord, out reason) && bindings.TrySet("announcement.send", chord, null, out command, out reason), "visual chord uses the real shared binding owner");
                    wait.Restart(); while (bindings.Busy) { bindings.Poll(); if (wait.ElapsedMilliseconds > 10000) throw new TimeoutException("visual chord save"); Thread.Sleep(5); }
                    Require(bindings.CompletionSucceeded, "visual chord saved in isolated directory"); frame(0, 0, false, false);
                    var renderer = Get(shell, "renderer"); var size = Get(renderer, "sendValueSize");
                    // The shared map row grows for custom chords. Check the actual
                    // clickable field and both text margins, including long chords.
                    var send = ((IEnumerable)Get(Get(state, "Layout"), "Elements")).Cast<object>()
                        .Single(e => (string)GetOptional(e, "HotkeyTarget") == "announcement.send");
                    float width = (float)Get(Get(send, "Rect"), "Width");
                    Require(width >= 120 && width <= 254 && (float)Get(size, "Width") <= width - 12 &&
                        (string)Get(Get(renderer, "AnnouncementControls"), "SendBindingText") == chord.DisplayText, "actual native binding label fits its box while retaining full chord");
                    graphics.Image(Path.Combine(output, "announcement-bindings-" + chordCase.Item2 + ".png"), () => Call(shell, "DrawLayer"), Matrix.Identity, 960, 640);
                }
                Call(state, "Navigate", 3); frame(0, 0, false, false);
                string outcome = "pending";
                Call(shell, "PinRecipe", "测试的配方", "木材 ×3", (Action<string>)(message => outcome = message));
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); Call(context, "UpdateShell"); return outcome != "pending"; });
                Require(outcome == null, "pointer test pin saved: " + outcome);
                frame(0, 0, false, false); frame(0, 0, false, true); frame(0, 0, false, false);
                Require(!(bool)Get(state, "Visible"), "F5 closed before picking");
                CheckPinTarget(shell, Get(browser, "Targets"));
                Console.WriteLine("PASS: production locate/close/clear and physical pin ownership at 100%, 125% and 150%.");
            }
            finally { var browser = GetOptional(context, "Browser"); if (browser != null) ((IDisposable)browser).Dispose(); StopContext(context); }
        }

        private static void CheckPinTarget(object shell, object targets)
        {
            object notes = Get(shell, "notes");
            object hud = Get(Get(shell, "information"), "Hud");
            var gate = shell.GetType().GetMethod("TargetPointOwned", Flags, null, new[] { typeof(Vector2) }, null);
            var mouse = PlayerInput.MouseInfo;
            var previous = Main.UIScaleMatrix;
            var screen = PlayerInput.OriginalScreenSize;
            void Resize(int width, int height)
            {
                Main.screenWidth = width; Main.screenHeight = height;
                typeof(PlayerInput).GetField("_originalScreenWidth", Flags).SetValue(null, width);
                typeof(PlayerInput).GetField("_originalScreenHeight", Flags).SetValue(null, height);
            }
            try
            {
                Resize(1440, 960);
                Call(targets, "BeginPick");
                Require((bool)Get(targets, "Picking"), "live pick started");
                var originalHud = Get(hud, "Bounds");
                var control = new Vector2(50, 440);
                var previousPoint = control / 1.5f;
                Console.WriteLine("Original control at 150%: HUD visible=" + Get(hud, "Visible") +
                    " HUD contains=" + Call(originalHud, "Contains", previousPoint.X, previousPoint.Y) +
                    " origin=" + Get(originalHud, "X") + "," + Get(originalHud, "Y"));
                foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                {
                    var matrix = Matrix.CreateScale(scale);
                    typeof(Main).GetField("_uiScaleMatrix", Flags).SetValue(null, matrix);
                    Call(notes, "Prepare", true, matrix, PlayerInput.OriginalScreenSize);
                    var pin = ((IEnumerable)Get(Get(notes, "pins"), "Pins")).Cast<object>().Single();
                    var box = Get(pin, "Rect");
                    var inside = new Vector2((float)Get(box, "X") + 32, (float)Get(box, "Y") + 80);
                    var outside = inside * 1.5f;
                    Require(outside.X > (float)Get(box, "Right") && outside.X < Main.screenWidth, "outside control point");
                    object Rect(Vector2 p) => Activator.CreateInstance(box.GetType(), Flags, null, new object[] { p.X, p.Y, 1f, 1f }, null);
                    // The old 960x640 HUD starts at logical y=288. At 150%
                    // (50,440) can land on it even though the pin is far away.
                    Call(hud, "Prepare", Terraria.GameContent.FontAssets.MouseText.Value, 1440f / scale, 960f / scale, true, null);
                    var bounds = Get(hud, "Bounds");
                    var hudPoint = new Vector2((float)Get(bounds, "X") + 2, (float)Get(bounds, "Y") + 2);
                    Require((bool)Get(hud, "Visible") && !(bool)Call(notes, "Overlaps", Rect(hudPoint * scale)) &&
                        (bool)Call(shell, "OverlapsOnboarding", Rect(hudPoint)), "onboarding respects the logical HUD alone");
                    foreach (var raw in new[] { inside, outside, control, new Vector2(50, 72) })
                    {
                        bool expected = raw == inside;
                        var logical = Vector2.Transform(raw, Matrix.Invert(matrix));
                        // Frozen and fresh points intentionally disagree.
                        NativeToolsUiChecks.Mouse(expected ? outside : inside, false);
                        Require((bool)gate.Invoke(shell, new object[] { logical }) == expected, "frozen point respects physical pin");
                        bool onHud = logical.X < (float)Get(bounds, "Right") && logical.X + 1 > (float)Get(bounds, "X") &&
                            logical.Y < (float)Get(bounds, "Bottom") && logical.Y + 1 > (float)Get(bounds, "Y");
                        Require(!onHud || raw == control, "pin and blank control must be clear of the HUD");
                        Require((bool)Call(notes, "Overlaps", Rect(raw)) == expected &&
                            (bool)Call(shell, "OverlapsOnboarding", Rect(logical)) == (expected || onHud),
                            "logical onboarding rect vs physical pin at " + raw + " scale=" + scale + " HUD=" + onHud);
                        NativeToolsUiChecks.Mouse(raw, false); Call(targets, "Claim", 0, 0);
                        Require((bool)Get(shell, "TargetPointerOwned") == expected, "live query/announcement gate " + scale);
                        NativeToolsUiChecks.Mouse(raw, true);
                        Require((int)Call(targets, "Claim", 1, 1) == (expected ? 0 : 1), "real pick claim inside/outside " + scale);
                    }
                }
            }
            finally
            {
                PlayerInput.MouseInfo = mouse; Resize((int)screen.X, (int)screen.Y);
                typeof(Main).GetField("_uiScaleMatrix", Flags).SetValue(null, previous);
                Call(notes, "Prepare", true, previous, screen);
            }
        }
    }
}
