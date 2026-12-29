using System;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Collections;
using ReLogic.Localization.IME;
using Terraria.GameContent;
using Microsoft.Xna.Framework.Input;
using Terraria.GameInput;
using JueMingR.Features.Exploration;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeMapSearchVisualChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        // Only the OS service is controlled. Keep Terraria.HandleIME, the
        // registered map layers, XNB fonts and native candidate renderer.
        private sealed class MapIme : IImeService
        {
            internal bool Composing, Visible = true;
            internal string First = "叶";
            internal int Reads, Enables;
            public bool IsEnabled { get; private set; }
            public string CompositionString { get { Reads++; return Composing ? "ye" : ""; } }
            public bool IsCandidateListVisible { get { Reads++; return Composing && Visible; } }
            public uint? SelectedCandidate => Composing ? 0u : (uint?)null;
            public uint CandidateCount => Composing ? 2u : 0u;
            public string GetCandidate(uint index) => index == 0 ? First : "也";
            public void Enable() { IsEnabled = true; Enables++; }
            public void Disable() { IsEnabled = Composing = false; }
            public void AddKeyListener(Action<char> listener) { }
            public void RemoveKeyListener(Action<char> listener) { }
            public void Dispose() { }
        }

        internal static void DrawAndClick(ProbeGraphics graphics, string output, object context, object host)
        {
            var platform = typeof(ReLogic.OS.Platform);
            var current = platform.GetField("Current", Flags).GetValue(null);
            var services = (IDictionary)Get(platform.GetField("_services", Flags).GetValue(current), "_services");
            var original = services[typeof(IImeService)];
            var toggle = typeof(Main).GetField("_imeToggle", Flags);
            var toggled = toggle.GetValue(Main.instance);
            var mapIcons = Main.MapIcons;
            var panel = TextureAssets.SettingsPanel;
            float scale = Main.UIScale;
            var font = FontAssets.MouseText;
            var ime = new MapIme();
            try
            {
                services[typeof(IImeService)] = ime;
                toggle.SetValue(Main.instance, false);
                Main.MapIcons = new MapIconOverlay();
                Main.UIScale = 1;
                PlayerInput.CacheOriginalScreenDimensions();
                graphics.LoadTexture("SettingsPanel", "Images/UI/Settings_Panel");
                CheckBar(graphics, output, context, host, ime);
            }
            finally
            {
                Main.MapIcons = mapIcons;
                Main.UIScale = scale;
                FontAssets.MouseText = font;
                TextureAssets.SettingsPanel = panel;
                toggle.SetValue(Main.instance, toggled);
                services[typeof(IImeService)] = original;
            }
        }

        private static void CheckBar(ProbeGraphics graphics, string output, object context, object host, MapIme ime)
        {
            var input = Get(context, "Input");
            var search = Get(host, "Search");
            var layer = Get(search, "Layer");
            var panel = Get(layer, "Panel");
            var selection = (MapSearchSelection)Get(search, "Selection");
            var text = Get(layer, "text");
            var drawing = Get(layer, "drawing").GetType();
            var anchor = typeof(Main).GetField("imePanelAnchor", Flags);
            var post = (Action<Vector2,float>)typeof(Main).GetField("OnPostFullscreenMapDraw", Flags).GetValue(null);
            Call(Get(context, "Shell"), "CloseForMapLocate");
            Set(input, "gameWindow", (Func<IntPtr>)(() => new IntPtr(1)));
            Set(input, "foregroundWindow", (Func<IntPtr>)(() => new IntPtr(1)));
            PlayerInput.Triggers.Initialize();
            FocusHelper.IsSelectedApplication = true;
            typeof(PlayerInput).GetField("RawMouseScale", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, Vector2.One);
            Main.blockInput = PlayerInput.WritingText = false;
            Main.mapEnabled = Main.mapFullscreen = true;
            MapHelper.Initialize();
            var ore = new MapTile { Type = MapHelper.tileLookup[211], Light = 255 };
            Main.Map.SetTile(530, 200, ref ore);
            // Forty connected cells with a missing corner. Only the first
            // is bright enough for an independent search hit.
            for (int dx = 0; dx < 8; dx++)
                for (int dy = 0; dy < (dx < 6 ? 6 : 2); dy++)
                {
                    var member = new MapTile { Type = ore.Type, Light = dx + dy == 0 ? (byte)255 : (byte)20 };
                    Main.Map.SetTile(640 + dx, 280 + dy, ref member);
                }
            Main.Map.SetTile(720, 185, ref ore);
            Call(host, "SetSearch", true);

            List<string> Sample(int x, int y, bool left, Keys key = Keys.None, string chars = null)
            {
                Main.CurrentInputTextTakerOverride = null;
                PlayerInput.Triggers.Reset();
                Call(input, "BeginUpdate");
                Call(context, "BeforeSearchInput");
                Call(Get(context, "Shell"), "BeforeInput");
                PlayerInput.MouseX = x; PlayerInput.MouseY = y;
                PlayerInput.MouseInfo = new MouseState(x, y, 0, left ? ButtonState.Pressed : ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                var sources = new List<string> { "Mouse1", "Mouse2" };
                Call(input, "AfterNativeMouse", sources);
                PlayerInput.WritingText = false;
                Call(input, "AfterMapping");
                if (chars != null)
                {
                    Main.keyCount = chars.Length;
                    for (int i = 0; i < chars.Length; i++) { Main.keyInt[i] = chars[i]; Main.keyString[i] = chars[i].ToString(); }
                }
                Main.keyState = key == Keys.None ? default(KeyboardState) : new KeyboardState(key);
                Call(input, "AfterKeyboardRefresh");
                Call(context, "DispatchInput");
                return sources;
            }
            void Draw()
            {
                // Reproduce DrawMap's original domains: physical icon batch,
                // UI dimensions but physical mouse at OnPostFullscreenMapDraw.
                // Do not invoke the candidate renderer from this test.
                anchor.SetValue(null, null);
                drawing.GetMethod("BeginMap", Flags).Invoke(null, null);
                try
                {
                    string hint = "";
                    Main.MapIcons.Draw(Vector2.Zero, Vector2.Zero, null, 1, 1, 255, ref hint);
                    Main.spriteBatch.End();
                    PlayerInput.SetZoom_UI();
                    Main.mouseX = 138; Main.mouseY = 57;
                    int w = Main.screenWidth, h = Main.screenHeight;
                    post(Vector2.Zero, 1);
                    Require(w == Main.screenWidth && h == Main.screenHeight && Main.mouseX == 138 && Main.mouseY == 57,
                        "post-map overlays retain UI dimensions and restored physical mouse");
                    Main.spriteBatch.Begin();
                    PlayerInput.SetZoom_Unscaled();
                }
                finally { drawing.GetMethod("EndMap", Flags).Invoke(null, new object[] { null }); }
                Require(GetOptional(layer, "visible") != null, "production draw published map search hit geometry");
            }
            Rectangle Hit(string action)
            {
                var item = ((Array)Get(panel, "hits")).Cast<object>().Take((int)Get(panel, "count")).First(x => Get(x, "Action").ToString() == action);
                var r = Get(item, "Rect");
                return new Rectangle((int)(float)Get(r, "X"), (int)(float)Get(r, "Y"), (int)(float)Get(r, "Width"), (int)(float)Get(r, "Height"));
            }
            void Click(string action)
            {
                var center = Hit(action).Center;
                Require(!Sample(center.X, center.Y, true).Contains("Mouse1"), "panel owns original press " + action);
                Sample(center.X, center.Y, false);
            }
            void Screen(int width, int height, float scale)
            {
                Main.screenWidth = width; Main.screenHeight = height;
                PlayerInput.CacheOriginalScreenDimensions();
                Main.UIScale = scale;
                Require(Math.Abs(Main.UIScale - scale) < .001f, "fixture applies requested real UI scale");
            }
            Sample(0, 0, false);
            Sample(0, 0, false);
            graphics.Image(Path.Combine(output, "map-search-empty.png"), Draw, Matrix.Identity);
            CheckLayout(graphics, output, Draw, Hit);
            Screen(1280, 840, 1.25f);
            Color[] Render() => graphics.Pixels(Draw, Matrix.Identity, 1280, 840);
            Render();
            var line = Get(panel, "Bounds");
            Require((float)Get(line, "Width") == 348 && (float)Get(line, "Height") == 48 && Hit("Field").Height == 36,
                "125% UI retains compact physical map dimensions");
            Click("Field");
            Require((bool)Get(text, "Owned") && ime.IsEnabled, "field enables native IME on accepted click");
            var field = Hit("Field");
            ime.Composing = true;
            var cold = Render();
            var caret = Vector2.Transform((Vector2)Get(anchor.GetValue(null), "Position") - new Vector2(0, 32), Main.UIScaleMatrix);
            Require(field.Contains((int)caret.X, (int)caret.Y - 1), "candidate origin lies below current field caret");
            var words = new Rectangle((int)caret.X, (int)caret.Y, 210, 40);
            int white = 0;
            for (int y = (int)caret.Y - 32; y < (int)caret.Y - 1; y++)
                if (cold[y * 1280 + (int)Math.Round(caret.X)].R > 200) white++;
            Require(white >= 28, "caret is visibly drawn at the candidate origin");
            int Changes(Rectangle area, Color[] other)
            {
                int n = 0;
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++)
                        if (cold[y * 1280 + x] != other[y * 1280 + x]) n++;
                return n;
            }
            graphics.Image(Path.Combine(output, "map-search-ime.png"), Draw, Matrix.Identity, 1280, 840);
            ime.First = "夜";
            Require(Changes(words, Render()) > 20, "candidate glyph changes visible pixels, not just the panel");
            ime.First = "叶";
            ime.Visible = false;
            Require(Changes(words, Render()) > 500, "hidden native list leaves no candidate box");
            ime.Composing = false;
            var empty = Render();
            var run = new Rectangle(field.Left + 4, field.Top + 4, (int)caret.X - field.Left - 6, field.Height - 8);
            Require(Changes(run, empty) > 60, "first preedit 'ye' adds ink before the caret without another input");
            ime.Composing = ime.Visible = true;
            Main.CurrentInputTextTakerOverride = null;
            for (int i = 0; i < 3; i++) Require(Changes(words, Render()) == 0 && ime.Enables == 1, "skipped inputs retain visible candidates");
            Main.CurrentInputTextTakerOverride = new object();
            int reads = ime.Reads;
            Render();
            Require(ime.Reads == reads && anchor.GetValue(null) == null, "foreign editor never polled or anchored");
            Main.CurrentInputTextTakerOverride = null;
            ime.Composing = false;
            Sample(44, 65, false, Keys.Enter, "叶\r");
            Sample(44, 65, false, Keys.Enter, "\r");
            Require((bool)Get(text, "Owned") && !(bool)Get(search, "Searching") && (string)Get(Get(layer, "Editor"), "Text") == "叶",
                "committed Han text and held IME Enter never submit the query");
            Sample(44, 65, false);
            Sample(44, 65, false, Keys.Back);
            Sample(44, 65, false);
            ime.Composing = true;
            Render();
            ime.Composing = false;
            Sample(44, 65, false, Keys.Escape, "\u001b");
            Require((bool)Get(text, "Owned") && Main.mapFullscreen, "candidate cancellation keeps editor and map");
            Sample(44, 65, false);
            Sample(44, 65, false, Keys.None, Lang.GetItemNameValue(947));
            Sample(44, 65, false, Keys.Enter, "\r");
            Require(!(bool)Get(text, "Owned") && !Main.blockInput && !ime.IsEnabled && (bool)Get(search, "Searching"), "fresh Enter submits and releases lease");
            reads = ime.Reads;
            Render();
            Require(ime.Reads == reads && anchor.GetValue(null) == null, "finished editor has no IME draws");
            Screen(960, 640, 1);
            Sample(44, 65, false);
            Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
            Require(selection.Matches.Count == 3, "native text to three map markers");
            graphics.Image(Path.Combine(output, "map-search-three.png"), Draw, Matrix.Identity);
            int layouts = (int)Get(panel, "FieldLayouts") + (int)Get(panel, "ButtonLayouts");
            graphics.Pixels(Draw, Matrix.Identity);
            Require(layouts == (int)Get(panel, "FieldLayouts") + (int)Get(panel, "ButtonLayouts"), "stable field and buttons reuse layout");
            var filtered = Sample(640, 280, true);
            Require(!filtered.Contains("Mouse1") && filtered.Contains("Mouse2") && !(bool)Get(input, "MapPointerOwned"),
                "search frame leaves right mouse and wheel available");
            Sample(640, 280, false);
            var selected = selection.Selected;
            Require(selected.Members.Length == 40 && selected.Members.Any(c => c.X == 647 && c.Y == 281),
                "bright seed selects all forty recorded ore tiles");
            graphics.Image(Path.Combine(output, "map-search-selected.png"), Draw, Matrix.Identity);
            Click("Track");
            Require(!Main.mapFullscreen && selection.Tracking.Count == 1 && selection.Tracking[0].Target == selected,
                "track button closes fullscreen and keeps exactly selected location");
            Call(search, "Update");
            Main.screenPosition = Main.LocalPlayer.Center - new Vector2(480, 320);
            graphics.Image(Path.Combine(output, "map-track-edge.png"), () => Call(Get(search, "World"), "Draw", search, null), Main.GameViewMatrix.ZoomMatrix);
            NativeMapVisualChecks.CheckOre(graphics, output, search);
            Main.mapFullscreen = true;
            graphics.Image(Path.Combine(output, "map-search-tracked.png"), Draw, Matrix.Identity);
            Screen(1920, 1080, 1.2f);
            graphics.Image(Path.Combine(output, "map-search-tracked-120.png"), Draw, Matrix.Identity, 1920, 1080);
            var tracked = Get(panel, "Bounds");
            Require((float)Get(tracked, "Width") == 348 && (float)Get(tracked, "Height") == 86 &&
                Hit("Stop").Height == 34 && Hit("Stop").Top > Hit("Track").Bottom,
                "one tracking row adds 38 physical pixels at 120% and retains a distinct stop button");
            Click("Stop");
            Screen(960, 640, 1);
            Require(selection.Tracking.Count == 0, "reopen and stop without a hidden candidate");
            var rows = NativeMapSearchChecks.OreRows;
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                {
                    if (rows[y][x] == '.') continue;
                    var cell = new MapTile { Type = ore.Type, Light = rows[y][x] == 'x' ? (byte)40 : (byte)200 };
                    Main.Map.SetTile(200 + x, 200 + y, ref cell);
                }
            Call(search, "Submit", Lang.GetItemNameValue(947));
            Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
            Require(selection.Selected.Members.Length == 40 && selection.Selected.X == 205, "reconstructed chlorophyte is one forty-cell target");
            Call(search, "Track"); Call(search, "Update");
            var position = Main.screenPosition;
            Main.screenPosition = new Vector2(205 * 16 - 480, 204 * 16 - 320);
            graphics.Image(Path.Combine(output, "map-track-chlorophyte.png"), () => Call(Get(search, "World"), "Draw", search, null), Main.GameViewMatrix.ZoomMatrix);
            Main.screenPosition = position;
            Call(search, "Stop", selection.Tracking[0]);
            Main.mapFullscreen = true;
            Screen(1280, 840, 1.25f);
            for (int i = 0; i < 3; i++)
            {
                selection.Publish(new[] { new MapSearchTarget("已追踪目标名称", 211, new[] { new MapSearchCell(720 + i * 30, 330) }) });
                Require(selection.Track(), "populate three independent track rows");
            }
            Call(search, "Submit", Lang.GetItemNameValue(947));
            Until(() => { Call(search, "Update"); return !(bool)Get(search, "Searching"); });
            Render();
            Click("Track");
            graphics.Image(Path.Combine(output, "map-search-full.png"), Draw, Matrix.Identity, 1280, 840);
            Require((string)Get(Get(panel, "status"), "Text") == "最多同时追踪3个目标，请先停止一项追踪。" &&
                Hit("Stop").Top > Hit("Next").Bottom && Main.mapFullscreen, "whole refusal fits above three management rows");
            Screen(800, 600, 1);
            graphics.Image(Path.Combine(output, "map-search-compact.png"), Draw, Matrix.Identity, 800, 600);
            var compact = Get(panel, "Bounds");
            Require((float)Get(compact, "Right") <= 384 || (float)Get(compact, "Bottom") <= 264.01f,
                "compact six rows leave clearance at map center");
            Screen(1280, 840, 1.25f);
            Render();
            Click("Stop");
            Require(selection.Tracking.Count == 2 && GetOptional(search, "Message") == null, "scaled row remains clickable");
            Render();
            Click("Field");
            Require(ime.IsEnabled, "reopened field can reclaim IME");
            ime.Composing = true;
            Render();
            Set(input, "foregroundWindow", (Func<IntPtr>)(() => IntPtr.Zero));
            Sample(0, 0, false);
            Render();
            Require(!(bool)Get(text, "Owned") && !ime.IsEnabled && anchor.GetValue(null) == null, "focus loss retires candidate owner");
            Screen(960, 640, 1);
            Console.WriteLine("PASS: map icon -> native post-map IME glyphs, live composition and command tails, reactivation and focus loss, physical frame and forty-cell tracking.");
        }

        private static void CheckLayout(ProbeGraphics graphics, string output, Action draw, Func<string, Rectangle> hit)
        {
            Rectangle Hint(Color[] pixels, Rectangle box)
            {
                int l = box.Right, r = box.Left, t = box.Bottom, b = box.Top;
                for (int y = box.Top + 5; y < box.Bottom - 5; y++)
                for (int x = box.Left + 5; x < box.Right - 5; x++)
                {
                    var pixel = pixels[y * 960 + x];
                    if (pixel.R < 166 || pixel.G < 166 || pixel.B < 166) continue;
                    l = Math.Min(l, x); r = Math.Max(r, x);
                    t = Math.Min(t, y); b = Math.Max(b, y);
                }
                return new Rectangle(l, t, r + 1 - l, b + 1 - t);
            }
            var normal = graphics.Pixels(draw, Matrix.Identity);
            var field = hit("Field");
            var ink = Hint(normal, field);
            Require(ink.Width > 100 && ink.Height >= 14 && Math.Abs(ink.Center.X - field.Center.X) <= 4 &&
                Math.Abs(ink.Center.Y - field.Center.Y) <= 5 && hit("Find").Height == 36,
                $"normal font hint is legible and centered: {ink}, field={field}");
            var original = TextureAssets.InventoryBack;
            try
            {
                graphics.LoadTexture("InventoryBack", "Images/Inventory_Back2");
                var replacement = graphics.Pixels(draw, Matrix.Identity);
                int i = field.Center.Y * 960 + field.Left + 16;
                Require(normal[i] != replacement[i], "map field follows the replacement inventory skin");
                graphics.SetMouseFont(FontAssets.CombatText[0].Value);
                graphics.Image(Path.Combine(output, "map-search-replaced.png"), draw, Matrix.Identity);
                var other = Hint(graphics.Pixels(draw, Matrix.Identity), field);
                Require(other != ink && other.Width > 0 && Math.Abs(other.Center.X - field.Center.X) <= 5 &&
                    Math.Abs(other.Center.Y - field.Center.Y) <= 5, $"new font is measured around the same center: {other}");
            }
            finally
            {
                graphics.SetMouseFont(graphics.Font);
                TextureAssets.InventoryBack = original;
            }
        }

        private static void Until(Func<bool> step)
        {
            for (int i = 0; i < 100; i++) if (step()) return;
            throw new InvalidOperationException("small-map search did not finish");
        }

    }
}
