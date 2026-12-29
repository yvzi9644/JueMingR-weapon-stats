using System;
using JueMingR.Features.Landmarks;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Footprints;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.Graphics.Capture;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed class LandmarkMapLayer : IDisposable
    {
        private readonly ILandmarkControls host;
        private readonly HostInputState input;
        private readonly FullscreenMapDrawing drawing;
        private readonly LandmarkMapLayerLayout layout = new LandmarkMapLayerLayout();
        private readonly UiTextMetrics metrics = new UiTextMetrics();
        private readonly Func<string, F5Size> measure;
        private FootprintMapLayer footprints;
        private Func<bool> blocked, previousClaim;
        private DynamicSpriteFont font;
        private MapView visible;
        private long session;
        private bool drewBar;
        internal Func<bool> InputPaused;
        private readonly MapDashStrip dashes = new MapDashStrip();
        private static readonly Color[] Colors = { new Color(236, 141, 255), new Color(255, 219, 90), new Color(90, 215, 255), new Color(255, 136, 85) };

        internal LandmarkMapLayer(ILandmarkControls host, HostInputState input)
        {
            this.host = host;
            this.input = input;
            measure = text => metrics.Measure(font, text);
            drawing = FullscreenMapDrawing.Acquire();
        }

        // Compose after footprints so its drag owner survives. The map-only
        // profile has no footprint layer at all, and still gets these controls.
        internal void Attach(FootprintMapLayer footprints, Func<bool> blocked)
        {
            this.footprints = footprints;
            this.blocked = blocked;
            previousClaim = input.ClaimsMapPointer;
            input.ClaimsMapPointer = ClaimsPointer;
            drawing.Begin += Begin;
            drawing.Routes += DrawBoxes;
            drawing.Icons += DrawBar;
            drawing.Completed += Completed;
        }
        private bool Active => Main.mapFullscreen && !Main.hideUI && !Main.gameMenu && !Main.dedServ &&
            host.Visible && !CaptureManager.Instance.Active && !CaptureManager.Instance.UsingMap;
        private bool Ready => visible != null && InputPaused?.Invoke() != true && Active && session == host.Session && visible.MatchesMap() &&
            visible.MatchesScreen() && ReferenceEquals(font, FontAssets.MouseText?.Value) && !blocked() &&
            !PlayerInput.UsingGamepad && !input.HotkeyCapture && !Main.blockInput && !PlayerInput.WritingText &&
            Main.CurrentInputTextTakerOverride == null && !Main.drawingPlayerChat && !Main.editChest && !Main.editSign;

        private bool ClaimsPointer()
        {
            if (previousClaim?.Invoke() == true) return true;
            return Ready && (layout.Pressed || layout.Panel.Contains(input.PhysicalMapX, input.PhysicalMapY));
        }

        internal void ProcessInput()
        {
            if (!Ready || !input.CanUseInput || input.NativeUiTransitionRequest || input.Hotkeys.IsNew(116))
            {
                layout.Cancel();
                if (!Main.mapFullscreen || !host.Visible) visible = null;
                return;
            }
            bool owned = (input.OwnedMouseMask & 1) != 0;
            layout.Input(host, input.PhysicalMapX, input.PhysicalMapY, input.Hotkeys.IsNew(256), input.Hotkeys.IsDown(256), owned);
            // The footprint processor runs next and must see its own press.
            // It consumes owned edges even when playback is hidden.
            if (footprints == null) input.ConsumeOwnedMouseEdges();
        }

        private void Begin() { drewBar = false; }
        private void Completed(MapView frame)
        {
            visible = drewBar && frame != null && InputPaused?.Invoke() != true && Active ? frame : null;
            session = host.Session;
            if (visible == null) layout.Cancel();
        }
        internal void Invalidate()
        {
            visible = null;
            layout.Cancel();
            dashes.Dispose();
        }

        private void DrawBar(MapView frame)
        {
            // Keep independent map boxes, but do not publish a dead control
            // or reserve space in the adjacent playback bar.
            if (InputPaused?.Invoke() == true || !Active || blocked()) return;
            font = FontAssets.MouseText?.Value;
            var pixel = TextureAssets.MagicPixel?.Value;
            if (font == null || pixel == null || pixel.IsDisposed) return;
            layout.Measure(font, measure, frame.Width, frame.UiMatrix.M11);
            frame.LeftBarReserve = layout.Reserve;
            var footprint = footprints?.PrepareBar(frame, font) ?? default(F5Rect);
            if (!layout.Place(frame.Width, frame.Height, footprint)) return;
            var batch = Main.spriteBatch;
            var skin = TextureAssets.InventoryBack?.Value;
            UiSurface.Panel(batch, pixel, layout.Panel, skin, Color.White, fractionalSurface: true);
            int hover = layout.Hit(input.PhysicalMapX, input.PhysicalMapY);
            for (int i = 0; i < layout.Buttons.Length; i++)
            {
                var color = host.IsShown((LandmarkKind)i) ? Color.LightGreen : Color.IndianRed;
                F5ControlRenderer.Button(batch, pixel, skin, font, layout.Buttons[i], i == hover, true, color,
                    pressed: i == hover && layout.Pressed, transform: Matrix.Identity);
            }
            if (layout.Panel.Contains(Main.mouseX, Main.mouseY)) frame.HoverOwner = this;
            drewBar = true;
        }

        private void DrawBoxes(MapView frame)
        {
            if (!Active) return;
            // A forecast often crosses the sky. Paint it first and always
            // prefer a verified target, then the smaller of two actual boxes.
            float smallestArea = float.PositiveInfinity;
            if (host.IsShown(LandmarkKind.Pillar)) DrawGroup(frame, host.Pillars, ref smallestArea);
            DrawGroup(frame, host.Terrain, ref smallestArea);
        }
        private void DrawGroup(MapView frame, LandmarkBox[] boxes, ref float smallestArea)
        {
            foreach (var box in boxes)
            {
                if (!host.IsShown(box.Kind)) continue;
                var a = frame.Project(box.Left, box.Top);
                var b = frame.Project(box.Right + 1, box.Bottom + 1);
                var bounds = LandmarkMapLayerLayout.Bounds(a.X, a.Y, b.X, b.Y, box.Estimated);
                if (bounds.Right <= 0 || bounds.Bottom <= 0 || bounds.X >= frame.Width || bounds.Y >= frame.Height) continue;
                Color color = Colors[(int)box.Kind];
                dashes.Edge(frame.Width, frame.Height, bounds.Y, bounds.X, bounds.Right, false, color);
                dashes.Edge(frame.Width, frame.Height, bounds.Bottom - 2, bounds.X, bounds.Right, false, color);
                dashes.Edge(frame.Height, frame.Width, bounds.X, bounds.Y, bounds.Bottom, true, color);
                dashes.Edge(frame.Height, frame.Width, bounds.Right - 2, bounds.Y, bounds.Bottom, true, color);
                if (box.Estimated)
                {
                    var labelFont = FontAssets.MouseText?.Value;
                    if (labelFont != null)
                        F5ControlRenderer.DrawScaledOutline(Main.spriteBatch, labelFont, "预估",
                            new Vector2(Math.Max(4, Math.Min(frame.Width - 42, bounds.X + 6)),
                                Math.Max(4, Math.Min(frame.Height - 28, bounds.Bottom - 24))), color, .70f);
                }
                if (!bounds.Contains(Main.mouseX, Main.mouseY)) continue;
                float area = bounds.Width * bounds.Height;
                if (box.Estimated ? frame.LandmarkHover != null : area >= smallestArea) continue;
                frame.LandmarkHover = LandmarkMapLayerLayout.Name(box);
                if (!box.Estimated) smallestArea = area;
            }
        }

        public void Dispose()
        {
            if (input.ClaimsMapPointer == ClaimsPointer) input.ClaimsMapPointer = previousClaim;
            drawing.Begin -= Begin;
            drawing.Routes -= DrawBoxes;
            drawing.Icons -= DrawBar;
            drawing.Completed -= Completed;
            drawing.Dispose();
            Invalidate();
        }
    }
    internal sealed class MapDashStrip : IDisposable
    {
        private Texture2D dashes;
        public void Dispose() { dashes?.Dispose(); dashes = null; }
        // Vanilla's map batch is Immediate. Reuse one 16 KiB white dash strip
        // per device instead of submitting an individual draw for every dash.
        // The edge is clipped before tiling, including at maximum map zoom.
        private const int StripWidth = 2040;
        internal void Edge(int length, int across, float line, float from, float to, bool vertical, Color color)
        {
            if (line <= -2 || line >= across) return;
            int start = Math.Max(0, (int)Math.Round(from)), end = Math.Min(length, (int)Math.Round(to));
            if (start >= end) return;
            var batch = Main.spriteBatch;
            if (dashes == null || dashes.IsDisposed || !ReferenceEquals(dashes.GraphicsDevice, batch.GraphicsDevice))
            {
                dashes?.Dispose();
                var pixels = new Color[StripWidth * 2];
                for (int i = 0; i < pixels.Length; i++) if (i % 12 < 8) pixels[i] = Color.White;
                dashes = new Texture2D(batch.GraphicsDevice, StripWidth, 2);
                dashes.SetData(pixels);
            }
            line = (float)Math.Round(line);
            for (int i = start; i < end; i += StripWidth)
            {
                var source = new Rectangle(0, 0, Math.Min(StripWidth, end - i), 2);
                var point = vertical ? new Vector2(line + 2, i) : new Vector2(i, line);
                batch.Draw(dashes, point, source, color, vertical ? MathHelper.PiOver2 : 0, Vector2.Zero, 1f, SpriteEffects.None, 0);
            }
        }
    }
}
