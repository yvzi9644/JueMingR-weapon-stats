using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Map;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.Graphics.Capture;
using Terraria.ID;
using Terraria.Map;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Fullscreen Map Overlays:
    //   1) Legal Terraria 1.4.4-1.4.6.2 Aether (Shimmer) theoretical generation band
    //      (narrows to the Jungle side ONLY after enough Jungle tiles are revealed; zero fog-of-war leak).
    //   2) Incremental revealed-only key resource pins: Plantera Bulbs, Life Fruits, Dungeon Biome Chests,
    //      Enchanted Sword Shrine stones, and discovered Shimmer pools.
    //   3) Top-center fullscreen map filter toolbar with instant layer toggles & manual rescan.
    internal sealed class MapWorldHintsOverlay : IDisposable
    {
        private const int ColumnsPerFullScanTick = 24;
        private const int LocalRescanHalfRange = 140;

        private sealed class PinEntry
        {
            internal ExploredResourcePin Pin;
            internal ulong Key;
        }

        private struct ToolbarBtn
        {
            internal int Id;
            internal F5Rect Rect;
        }

        private readonly HostWeaponStats host;
        private FullscreenMapDrawing drawing;
        private bool subscribed;

        private readonly Dictionary<ulong, PinEntry> pinsByKey = new Dictionary<ulong, PinEntry>(128);
        private readonly List<PinEntry> pinsList = new List<PinEntry>(128);
        private readonly int[] countsByKind = new int[5];
        private readonly List<ToolbarBtn> toolbarButtons = new List<ToolbarBtn>(8);

        private int worldId = int.MinValue;
        private int fullScanCursorX;
        private bool fullScanDone;
        private uint lastLocalScanTick;
        private int exploredJungleLeftVotes;
        private int exploredJungleRightVotes;

        private bool showAetherBand = true;
        private bool showPlantera = true;
        private bool showLifeFruit = true;
        private bool showBiomeChest = true;
        private bool showSword = true;
        private bool showShimmer = true;

        private F5Rect toolbarBounds;
        private PinEntry hoveredPin;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool leftTail;
        private bool rightTail;
        private float lastMouseUiX;
        private float lastMouseUiY;

        internal Func<F5Rect> ExternalMapPanelBounds;
        internal Func<bool> ExternalMapOwnsPointer;
        internal Action<string> SubmitMapSearch;

        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }

        internal MapWorldHintsOverlay(HostWeaponStats host)
        {
            this.host = host;
        }

        private bool Active
        {
            get
            {
                return host != null &&
                       host.MapWorldHintsEnabled &&
                       Main.mapFullscreen &&
                       !Main.gameMenu &&
                       !Main.hideUI &&
                       !Main.dedServ &&
                       !CaptureManager.Instance.Active &&
                       !CaptureManager.Instance.UsingMap;
            }
        }

        internal void Clear()
        {
            pinsByKey.Clear();
            pinsList.Clear();
            Array.Clear(countsByKind, 0, countsByKind.Length);
            worldId = int.MinValue;
            fullScanCursorX = 0;
            fullScanDone = false;
            lastLocalScanTick = 0;
            exploredJungleLeftVotes = 0;
            exploredJungleRightVotes = 0;
            hoveredPin = null;
            toolbarBounds = default(F5Rect);
            toolbarButtons.Clear();
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            prevLeftDown = false;
            prevRightDown = false;
            leftTail = false;
            rightTail = false;
        }

        public void Dispose()
        {
            if (subscribed && drawing != null)
            {
                drawing.Begin -= OnMapBegin;
                drawing.Routes -= OnMapRoutes;
                drawing.Icons -= OnMapIcons;
                drawing.Overlay -= OnMapOverlay;
                drawing.Completed -= OnMapCompleted;
                drawing.Dispose();
                drawing = null;
                subscribed = false;
            }
        }

        internal void StepTick(Player player)
        {
            if (host == null || !host.MapWorldHintsEnabled || player == null || !player.active ||
                Main.tile == null || Main.Map == null || ExplorationMapHooks.Loading)
            {
                return;
            }

            EnsureSubscribed();

            if (worldId != Main.worldID)
            {
                Clear();
                worldId = Main.worldID;
            }

            if (!fullScanDone)
            {
                int endX = Math.Min(Main.maxTilesX, fullScanCursorX + ColumnsPerFullScanTick);
                ScanColumnRange(fullScanCursorX, endX, 10, Math.Max(10, Main.maxTilesY - 10), countJungleVotes: true);
                fullScanCursorX = endX;
                if (fullScanCursorX >= Main.maxTilesX)
                {
                    fullScanDone = true;
                    lastLocalScanTick = Main.GameUpdateCount;
                }
            }
            else
            {
                uint now = Main.GameUpdateCount;
                if (now - lastLocalScanTick >= 180u)
                {
                    lastLocalScanTick = now;
                    int px = (int)(player.Center.X / 16f);
                    int py = (int)(player.Center.Y / 16f);
                    int x0 = Math.Max(10, px - LocalRescanHalfRange);
                    int x1 = Math.Min(Main.maxTilesX - 10, px + LocalRescanHalfRange);
                    int y0 = Math.Max(10, py - LocalRescanHalfRange);
                    int y1 = Math.Min(Main.maxTilesY - 10, py + LocalRescanHalfRange);
                    // Remove stale pins inside local window so broken bulbs / picked fruits vanish cleanly
                    PruneStaleLocalPins(x0, x1, y0, y1);
                    ScanColumnRange(x0, x1, y0, y1, countJungleVotes: false);
                }
            }
        }

        internal void TriggerFullRescan()
        {
            pinsByKey.Clear();
            pinsList.Clear();
            Array.Clear(countsByKind, 0, countsByKind.Length);
            fullScanCursorX = 0;
            fullScanDone = false;
            exploredJungleLeftVotes = 0;
            exploredJungleRightVotes = 0;
        }

        internal void UpdateMapInteraction(bool canInteract)
        {
            if (!canInteract || !Active || (ExternalMapOwnsPointer != null && ExternalMapOwnsPointer()))
            {
                prevLeftDown = false;
                prevRightDown = false;
                leftTail = false;
                rightTail = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                return;
            }

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X;
            float my = mouse.Y;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            bool rightPressed = rightDown && !prevRightDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;

            bool insideToolbar = toolbarBounds.Width > 0f && toolbarBounds.Contains(mx, my);
            bool overPin = !insideToolbar && hoveredPin != null;

            if (leftPressed && insideToolbar)
            {
                leftTail = true;
                for (int i = 0; i < toolbarButtons.Count; i++)
                {
                    if (toolbarButtons[i].Rect.Contains(mx, my))
                    {
                        HandleToolbarClick(toolbarButtons[i].Id);
                        break;
                    }
                }
            }
            else if (leftPressed && overPin)
            {
                leftTail = true;
                Main.mapFullscreenPos = new Vector2(hoveredPin.Pin.TileX + 0.5f, hoveredPin.Pin.TileY + 0.5f);
            }
            else if (rightPressed && overPin && SubmitMapSearch != null && hoveredPin.Pin.Kind != ExploredResourceKind.ShimmerPool)
            {
                rightTail = true;
                SubmitMapSearch(hoveredPin.Pin.Label);
            }

            if (!leftDown) leftTail = false;
            if (!rightDown) rightTail = false;
            ConsumeLeft = leftTail || ((insideToolbar || overPin) && leftDown);
            ConsumeRight = rightTail || (overPin && rightDown);
            OwnsPointer = insideToolbar || overPin || leftTail || rightTail;
        }

        private void HandleToolbarClick(int id)
        {
            switch (id)
            {
                case 0: showAetherBand = !showAetherBand; break;
                case 1: showPlantera = !showPlantera; break;
                case 2: showLifeFruit = !showLifeFruit; break;
                case 3: showBiomeChest = !showBiomeChest; break;
                case 4: showSword = !showSword; break;
                case 5: showShimmer = !showShimmer; break;
                case 6: TriggerFullRescan(); break;
            }
        }

        private void EnsureSubscribed()
        {
            if (subscribed) return;
            try
            {
                drawing = FullscreenMapDrawing.Acquire();
                drawing.Begin += OnMapBegin;
                drawing.Routes += OnMapRoutes;
                drawing.Icons += OnMapIcons;
                drawing.Overlay += OnMapOverlay;
                drawing.Completed += OnMapCompleted;
                subscribed = true;
            }
            catch
            {
                drawing = null;
                subscribed = false;
            }
        }

        private void OnMapBegin()
        {
            hoveredPin = null;
        }

        private void OnMapCompleted(MapView view)
        {
            if (view == null || !Active)
            {
                hoveredPin = null;
            }
        }

        private void OnMapRoutes(MapView view)
        {
            if (!Active || !showAetherBand || view == null || !view.Valid) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            SpriteBatch batch = Main.spriteBatch;
            if (pixel == null || batch == null) return;

            AetherBandRect[] bands = AetherBandCalculator.ComputeBands(
                Main.maxTilesX,
                Main.maxTilesY,
                Main.worldSurface,
                Main.rockLayer,
                exploredJungleLeftVotes,
                exploredJungleRightVotes);

            float alphaMul = view.Alpha / 255f;
            float iconMul = Math.Max(1f, Math.Min(1.5f, view.IconScale > 0.1f ? view.IconScale : 1f));
            Color fillCol = UiTheme.Premul(186, 86, 255, 38) * alphaMul;
            Color borderCol = UiTheme.Premul(218, 134, 255, 215) * alphaMul;

            for (int i = 0; i < bands.Length; i++)
            {
                AetherBandRect b = bands[i];
                Vector2 tl = view.Project(b.LeftTile, b.TopTile);
                Vector2 br = view.Project(b.RightTile, b.BottomTile);
                int rx = (int)Math.Round(tl.X);
                int ry = (int)Math.Round(tl.Y);
                int rw = Math.Max(4, (int)Math.Round(br.X - tl.X));
                int rh = Math.Max(4, (int)Math.Round(br.Y - tl.Y));
                if (rx + rw < 0 || ry + rh < 0 || rx > Main.screenWidth || ry > Main.screenHeight) continue;

                batch.Draw(pixel, new Rectangle(rx, ry, rw, rh), new Rectangle(0, 0, 1, 1), fillCol);
                DrawDashedRect(batch, pixel, rx, ry, rw, rh, borderCol, 3, 12);

                if (font != null && rw > 48)
                {
                    float sc = 0.90f * iconMul;
                    Vector2 sz = font.MeasureString(b.Label) * sc;
                    float pw = sz.X + 14f;
                    float ph = sz.Y + 6f;
                    float lx = rx + (rw - pw) * 0.5f;
                    float ly = Math.Max(66f * iconMul, ry - ph - 6f);
                    UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(lx, ly, pw, ph), UiTheme.TooltipBg * alphaMul, borderCol, false, true);
                    Utils.DrawBorderStringFourWay(batch, font, b.Label, lx + 7f, ly + 3f, new Color(236, 178, 255) * alphaMul, Color.Black * alphaMul, Vector2.Zero, sc);
                }
            }
        }

        private void OnMapIcons(MapView view)
        {
            if (!Active || view == null || !view.Valid) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            SpriteBatch batch = Main.spriteBatch;
            if (pixel == null || batch == null) return;

            float alphaMul = view.Alpha / 255f;
            float iconMul = Math.Max(1f, Math.Min(1.5f, view.IconScale > 0.1f ? view.IconScale : 1f));
            float hitRad = Math.Max(16f, 16f * iconMul);

            bool allowPinHover = (ExternalMapOwnsPointer == null || !ExternalMapOwnsPointer()) &&
                                 !(toolbarBounds.Width > 0f && toolbarBounds.Contains(Main.mouseX, Main.mouseY));

            for (int i = 0; i < pinsList.Count; i++)
            {
                PinEntry e = pinsList[i];
                ExploredResourcePin pin = e.Pin;
                if (!IsKindVisible(pin.Kind)) continue;

                Vector2 pos = view.Project(pin.TileX + 0.5, pin.TileY + 0.5);
                if (pos.X < -32f || pos.Y < -32f || pos.X > Main.screenWidth + 32f || pos.Y > Main.screenHeight + 32f)
                {
                    continue;
                }

                Color accent;
                string glyph;
                ResolveKindVisual(pin.Kind, out accent, out glyph);

                int cx = (int)Math.Round(pos.X);
                int cy = (int)Math.Round(pos.Y);
                bool hot = allowPinHover && hoveredPin == null && Math.Abs(Main.mouseX - cx) <= hitRad && Math.Abs(Main.mouseY - cy) <= hitRad;
                if (hot)
                {
                    hoveredPin = e;
                    view.HoverOwner = this;
                }

                int half = (int)Math.Round((hot ? 16f : 13f) * iconMul);
                var badgeRect = new Rectangle(cx - half, cy - half, half * 2, half * 2);
                batch.Draw(pixel, badgeRect, new Rectangle(0, 0, 1, 1), UiTheme.Premul(14, 18, 28, 235) * alphaMul);
                Color bdCol = (hot ? Color.White : accent) * alphaMul;
                batch.Draw(pixel, new Rectangle(badgeRect.X - 2, badgeRect.Y - 2, badgeRect.Width + 4, 2), new Rectangle(0, 0, 1, 1), bdCol);
                batch.Draw(pixel, new Rectangle(badgeRect.X - 2, badgeRect.Bottom, badgeRect.Width + 4, 2), new Rectangle(0, 0, 1, 1), bdCol);
                batch.Draw(pixel, new Rectangle(badgeRect.X - 2, badgeRect.Y, 2, badgeRect.Height), new Rectangle(0, 0, 1, 1), bdCol);
                batch.Draw(pixel, new Rectangle(badgeRect.Right, badgeRect.Y, 2, badgeRect.Height), new Rectangle(0, 0, 1, 1), bdCol);

                if (font != null)
                {
                    float gScale = (hot ? 0.92f : 0.80f) * iconMul;
                    Vector2 gSz = font.MeasureString(glyph) * gScale;
                    Utils.DrawBorderStringFourWay(batch, font, glyph, cx - gSz.X * 0.5f, cy - gSz.Y * 0.5f + 2f, accent * alphaMul, Color.Black * alphaMul, Vector2.Zero, gScale);
                }
            }
        }

        private void OnMapOverlay(MapView view)
        {
            if (!Active) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            SpriteBatch batch = Main.spriteBatch;
            if (pixel == null || font == null || batch == null) return;

            GraphicsDevice device = batch.GraphicsDevice;
            BlendState blend = device.BlendState;
            SamplerState sampler = device.SamplerStates[0];
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            Rectangle scissor = device.ScissorRectangle;
            bool began = false;
            try
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
                began = true;

                // 1. Top-center compact fullscreen map filter toolbar
                DrawToolbar(batch, pixel, font, view);

                // 2. Pin tooltip (if a pin is hovered)
                if (view != null && ReferenceEquals(view.HoverOwner, this) && hoveredPin != null)
                {
                    DrawPinTooltip(batch, pixel, font, view, hoveredPin.Pin);
                }
            }
            finally
            {
                try
                {
                    if (began) batch.End();
                }
                finally
                {
                    device.BlendState = blend;
                    device.SamplerStates[0] = sampler;
                    device.DepthStencilState = depth;
                    device.RasterizerState = rasterizer;
                    device.ScissorRectangle = scissor;
                }
            }
        }

        private void DrawToolbar(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, MapView view)
        {
            float screenW = view != null && view.Width > 0 ? view.Width : Main.screenWidth;
            float s = Math.Max(1f, Math.Min(1.5f, Main.UIScale > 0.1f ? Main.UIScale : 1f));

            string[] labels =
            {
                "微光带",
                "花苞(" + countsByKind[(int)ExploredResourceKind.PlanteraBulb].ToString(CultureInfo.InvariantCulture) + ")",
                "生命果(" + countsByKind[(int)ExploredResourceKind.LifeFruit].ToString(CultureInfo.InvariantCulture) + ")",
                "环境箱(" + countsByKind[(int)ExploredResourceKind.BiomeChest].ToString(CultureInfo.InvariantCulture) + ")",
                "剑冢(" + countsByKind[(int)ExploredResourceKind.EnchantedSword].ToString(CultureInfo.InvariantCulture) + ")",
                "微光(" + countsByKind[(int)ExploredResourceKind.ShimmerPool].ToString(CultureInfo.InvariantCulture) + ")",
                fullScanDone ? "重扫" : "扫描中.."
            };
            bool[] activeFlags = { showAetherBand, showPlantera, showLifeFruit, showBiomeChest, showSword, showShimmer, !fullScanDone };
            Color[] activeColors =
            {
                new Color(224, 150, 255),
                new Color(255, 130, 210),
                new Color(148, 245, 110),
                UiTheme.Gold,
                UiTheme.TopAccent,
                new Color(186, 138, 255),
                UiTheme.TopAccent
            };

            float fontScale = 0.78f * s;
            float btnH = 30f * s;
            float gap = 6f * s;
            float padX = 10f * s;
            float[] widths = new float[labels.Length];
            float totalW = padX * 2f + gap * (labels.Length - 1);
            for (int i = 0; i < labels.Length; i++)
            {
                widths[i] = (float)Math.Ceiling(font.MeasureString(labels[i]).X * fontScale) + 18f * s;
                totalW += widths[i];
            }

            float bx = (screenW - totalW) * 0.5f;
            float by = 16f * s;
            float totalH = 42f * s;

            // Auto-dodge upstream MapSearchPanel on the top-left so the two fullscreen map bars never collide.
            if (ExternalMapPanelBounds != null)
            {
                F5Rect ext = ExternalMapPanelBounds();
                if (ext.Width > 0f && ext.Height > 0f)
                {
                    bool overlapY = by < ext.Bottom + 6f && (by + totalH) > ext.Y - 6f;
                    bool overlapX = bx < ext.Right + 10f && (bx + totalW) > ext.X - 10f;
                    if (overlapX && overlapY)
                    {
                        float shiftedX = ext.Right + 10f;
                        if (shiftedX + totalW <= screenW - 8f)
                        {
                            bx = shiftedX;
                        }
                        else
                        {
                            by = ext.Bottom + 8f;
                        }
                    }
                }
            }
            bx = Math.Max(8f, Math.Min(Math.Max(8f, screenW - totalW - 8f), bx));

            toolbarBounds = new F5Rect(bx, by, totalW, totalH);
            UiTheme.DrawGlassPanel(batch, pixel, toolbarBounds, UiTheme.WinBg, UiTheme.WinBorder, topAccent: true, chamfered: true);

            toolbarButtons.Clear();
            float cx = bx + padX;
            float cy = by + 6f * s;
            for (int i = 0; i < labels.Length; i++)
            {
                var r = new F5Rect(cx, cy, widths[i], btnH);
                toolbarButtons.Add(new ToolbarBtn { Id = i, Rect = r });
                bool hot = r.Contains(lastMouseUiX, lastMouseUiY);
                bool on = activeFlags[i];

                Color bg = on ? UiTheme.BtnOnBg : (hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg);
                Color bd = on ? activeColors[i] * 0.85f : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
                Color fg = on ? activeColors[i] : (hot ? UiTheme.TitleText : UiTheme.TextMuted);
                UiTheme.DrawGlassPanel(batch, pixel, r, bg, bd, false, true);
                Vector2 sz = font.MeasureString(labels[i]) * fontScale;
                Utils.DrawBorderStringFourWay(batch, font, labels[i], r.X + (r.Width - sz.X) * 0.5f, r.Y + (r.Height - sz.Y) * 0.5f + 2f * s, fg, Color.Black, Vector2.Zero, fontScale);
                cx += widths[i] + gap;
            }
        }

        private static void DrawPinTooltip(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, MapView view, ExploredResourcePin pin)
        {
            float screenW = view != null && view.Width > 0 ? view.Width : Main.screenWidth;
            float screenH = view != null && view.Height > 0 ? view.Height : Main.screenHeight;
            float s = Math.Max(1f, Math.Min(1.5f, Main.UIScale > 0.1f ? Main.UIScale : 1f));
            float mx = Main.mouseX;
            float my = Main.mouseY;

            string line1 = pin.Label;
            string line2 = string.IsNullOrEmpty(pin.Detail)
                ? ("坐标 (" + pin.TileX + ", " + pin.TileY + ")")
                : (pin.Detail + " · (" + pin.TileX + ", " + pin.TileY + ")");

            Player local = Main.LocalPlayer;
            if (local != null && local.active)
            {
                float px = local.Center.X / 16f;
                float py = local.Center.Y / 16f;
                float dist = (float)Math.Sqrt((pin.TileX - px) * (pin.TileX - px) + (pin.TileY - py) * (pin.TileY - py));
                line2 += " · 距你 " + ((int)Math.Round(dist)).ToString(CultureInfo.InvariantCulture) + "格";
            }
            line2 += (pin.Kind != ExploredResourceKind.ShimmerPool ? " · 左键居中 / 右键追踪" : " · 左键居中");

            float sc1 = 0.86f * s;
            float sc2 = 0.74f * s;
            float pad = 12f * s;
            float w = Math.Max(font.MeasureString(line1).X * sc1, font.MeasureString(line2).X * sc2) + pad * 2f;
            float h = 56f * s;
            float tx = Math.Max(8f, Math.Min(screenW - w - 8f, mx + 18f));
            float ty = Math.Max(8f, Math.Min(screenH - h - 8f, my + 18f));

            Color accent;
            string unused;
            ResolveKindVisual(pin.Kind, out accent, out unused);

            UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(tx, ty, w, h), UiTheme.TooltipBg, accent, false, true);
            Utils.DrawBorderStringFourWay(batch, font, line1, tx + pad, ty + 6f * s, accent, Color.Black, Vector2.Zero, sc1);
            Utils.DrawBorderStringFourWay(batch, font, line2, tx + pad, ty + 30f * s, UiTheme.TextNormal, Color.Black, Vector2.Zero, sc2);
        }

        private void ScanColumnRange(int xStart, int xEnd, int yStart, int yEnd, bool countJungleVotes)
        {
            if (Main.tile == null || Main.Map == null) return;
            int minX = Math.Max(10, xStart);
            int maxX = Math.Min(Main.maxTilesX - 10, xEnd);
            int minY = Math.Max(10, yStart);
            int maxY = Math.Min(Main.maxTilesY - 10, yEnd);
            int halfWorldX = Main.maxTilesX / 2;

            for (int x = minX; x < maxX; x++)
            {
                for (int y = minY; y < maxY; y++)
                {
                    try
                    {
                        if (!Main.Map.IsRevealed(x, y)) continue;
                        Tile tile = Main.tile[x, y];
                        if (tile == null) continue;

                        if (tile.liquid > 0 && tile.shimmer())
                        {
                            ulong skey = MakeKey(ExploredResourceKind.ShimmerPool, x / 48, y / 48);
                            if (!pinsByKey.ContainsKey(skey))
                            {
                                AddPin(skey, new ExploredResourcePin
                                {
                                    Kind = ExploredResourceKind.ShimmerPool,
                                    TileX = x,
                                    TileY = y,
                                    Label = "已探明微光湖",
                                    Detail = "以太微光水域"
                                });
                            }
                        }

                        if (!tile.active()) continue;
                        ushort t = tile.type;

                        if (countJungleVotes && (t == TileID.JungleGrass || t == TileID.LihzahrdBrick || t == TileID.Hive))
                        {
                            if (x < halfWorldX) exploredJungleLeftVotes++;
                            else exploredJungleRightVotes++;
                        }

                        // Plantera Bulb (2x2, tile 238)
                        if (t == 238 && tile.frameX == 0 && tile.frameY == 0)
                        {
                            ulong key = MakeKey(ExploredResourceKind.PlanteraBulb, x, y);
                            AddPin(key, new ExploredResourcePin
                            {
                                Kind = ExploredResourceKind.PlanteraBulb,
                                TileX = x,
                                TileY = y,
                                Label = "世纪之花球茎",
                                Detail = "挖破召唤世纪之花"
                            });
                        }
                        // Life Fruit (2x2, tile 236)
                        else if (t == 236 && tile.frameX % 36 == 0 && tile.frameY == 0)
                        {
                            ulong key = MakeKey(ExploredResourceKind.LifeFruit, x, y);
                            AddPin(key, new ExploredResourcePin
                            {
                                Kind = ExploredResourceKind.LifeFruit,
                                TileX = x,
                                TileY = y,
                                Label = "生命果",
                                Detail = "+5 最大生命上限"
                            });
                        }
                        // Dungeon Biome Chests (tile 21 styles 23-27, tile 467 style 13)
                        else if ((t == 21 || t == 467) && tile.frameY == 0)
                        {
                            int style = tile.frameX / 36;
                            string chestName = ResolveBiomeChestName(t, style);
                            if (chestName != null)
                            {
                                ulong key = MakeKey(ExploredResourceKind.BiomeChest, x, y);
                                AddPin(key, new ExploredResourcePin
                                {
                                    Kind = ExploredResourceKind.BiomeChest,
                                    TileX = x,
                                    TileY = y,
                                    Label = chestName,
                                    Detail = "地牢环境宝箱"
                                });
                            }
                        }
                        // Enchanted Sword Shrine stone (tile 187, 3x2, styles 17/18)
                        else if (t == 187 && tile.frameY == 0 && (tile.frameX / 54 == 17 || tile.frameX / 54 == 18))
                        {
                            ulong key = MakeKey(ExploredResourceKind.EnchantedSword, x, y);
                            AddPin(key, new ExploredResourcePin
                            {
                                Kind = ExploredResourceKind.EnchantedSword,
                                TileX = x,
                                TileY = y,
                                Label = "剑冢石",
                                Detail = "附魔剑冢机关石"
                            });
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private void PruneStaleLocalPins(int x0, int x1, int y0, int y1)
        {
            if (Main.tile == null) return;
            for (int i = pinsList.Count - 1; i >= 0; i--)
            {
                PinEntry e = pinsList[i];
                ExploredResourcePin p = e.Pin;
                if (p.Kind == ExploredResourceKind.ShimmerPool) continue;
                if (p.TileX < x0 || p.TileX >= x1 || p.TileY < y0 || p.TileY >= y1) continue;

                try
                {
                    Tile t = Main.tile[p.TileX, p.TileY];
                    bool stillThere = t != null && t.active() &&
                        ((p.Kind == ExploredResourceKind.PlanteraBulb && t.type == 238) ||
                         (p.Kind == ExploredResourceKind.LifeFruit && t.type == 236) ||
                         (p.Kind == ExploredResourceKind.BiomeChest && (t.type == 21 || t.type == 467)) ||
                         (p.Kind == ExploredResourceKind.EnchantedSword && t.type == 187));
                    if (!stillThere)
                    {
                        pinsByKey.Remove(e.Key);
                        pinsList.RemoveAt(i);
                        if (countsByKind[(int)p.Kind] > 0) countsByKind[(int)p.Kind]--;
                    }
                }
                catch
                {
                }
            }
        }

        private void AddPin(ulong key, ExploredResourcePin pin)
        {
            if (pinsByKey.ContainsKey(key)) return;
            var entry = new PinEntry { Key = key, Pin = pin };
            pinsByKey[key] = entry;
            pinsList.Add(entry);
            countsByKind[(int)pin.Kind]++;
        }

        private static string ResolveBiomeChestName(ushort tileType, int style)
        {
            if (tileType == 21)
            {
                switch (style)
                {
                    case 23: return "丛林箱";
                    case 24: return "腐化箱";
                    case 25: return "猩红箱";
                    case 26: return "神圣箱";
                    case 27: return "冰雪箱";
                }
            }
            else if (tileType == 467 && style == 13)
            {
                return "沙漠箱";
            }
            return null;
        }

        private bool IsKindVisible(ExploredResourceKind kind)
        {
            switch (kind)
            {
                case ExploredResourceKind.PlanteraBulb: return showPlantera;
                case ExploredResourceKind.LifeFruit: return showLifeFruit;
                case ExploredResourceKind.BiomeChest: return showBiomeChest;
                case ExploredResourceKind.EnchantedSword: return showSword;
                case ExploredResourceKind.ShimmerPool: return showShimmer;
                default: return false;
            }
        }

        private static void ResolveKindVisual(ExploredResourceKind kind, out Color accent, out string glyph)
        {
            switch (kind)
            {
                case ExploredResourceKind.PlanteraBulb:
                    accent = new Color(255, 128, 212);
                    glyph = "花";
                    return;
                case ExploredResourceKind.LifeFruit:
                    accent = new Color(148, 245, 110);
                    glyph = "果";
                    return;
                case ExploredResourceKind.BiomeChest:
                    accent = UiTheme.Gold;
                    glyph = "箱";
                    return;
                case ExploredResourceKind.EnchantedSword:
                    accent = UiTheme.TopAccent;
                    glyph = "剑";
                    return;
                default:
                    accent = new Color(214, 150, 255);
                    glyph = "光";
                    return;
            }
        }

        private static ulong MakeKey(ExploredResourceKind kind, int x, int y)
        {
            return ((ulong)(byte)kind << 48) | ((ulong)(uint)x << 24) | (uint)y;
        }

        private static void DrawDashedRect(SpriteBatch batch, Texture2D pixel, int x, int y, int w, int h, Color color, int thick, int step)
        {
            for (int px = 0; px < w; px += step * 2)
            {
                int seg = Math.Min(step, w - px);
                batch.Draw(pixel, new Rectangle(x + px, y, seg, thick), new Rectangle(0, 0, 1, 1), color);
                batch.Draw(pixel, new Rectangle(x + px, y + h - thick, seg, thick), new Rectangle(0, 0, 1, 1), color);
            }
            for (int py = 0; py < h; py += step * 2)
            {
                int seg = Math.Min(step, h - py);
                batch.Draw(pixel, new Rectangle(x, y + py, thick, seg), new Rectangle(0, 0, 1, 1), color);
                batch.Draw(pixel, new Rectangle(x + w - thick, y + py, thick, seg), new Rectangle(0, 0, 1, 1), color);
            }
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
