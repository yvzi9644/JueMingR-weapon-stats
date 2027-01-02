using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using JueMingR.Features.Blueprint;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Standalone Image -> Pixel-Art Blueprint Converter modal window.
    // Supports PNG/JPG/GIF loading via native COM FileOpenDialog + Texture2D.FromStream,
    // real-time CIE Lab color quantization across Terraria tiles/walls & paints,
    // checkerboard preview, material breakdown, one-click save into JueMingR's Blueprint Library,
    // and direct HelperBlueprintJson (.json) export.
    internal sealed class PixelArtBlueprintHud
    {
        private const float PanelW = 660f;
        private const float PanelH = 482f;
        private const float HeaderH = 28f;
        private const float CanvasSize = 312f;
        private const float ScreenMargin = 8f;
        private const int MaxSourceDimension = 4096;

        private struct BtnHit
        {
            internal F5Rect Rect;
            internal string Id;
        }

        private readonly HostWeaponStats host;
        private readonly PixelArtImagePicker picker = new PixelArtImagePicker();
        private readonly List<BtnHit> buttons = new List<BtnHit>(32);

        private bool visible;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private bool leftTail;
        private bool dragging;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private F5Rect panelBounds;
        private F5Rect headerBounds;

        // Loaded source image
        private string loadedPath;
        private string loadedFileName = string.Empty;
        private int srcWidth;
        private int srcHeight;
        private byte[] srcRgba;
        private Texture2D origTexture;
        private Texture2D previewTexture;

        // Conversion settings
        private int targetWidth = 96;
        private PixelArtCarrierMode carrierMode = PixelArtCarrierMode.Tiles;
        private PixelArtPaletteMode paletteMode = PixelArtPaletteMode.MaxFidelity;
        private PixelArtColorBasis colorBasis = PixelArtColorBasis.RealTexture;
        private PixelArtDitherMode ditherMode = PixelArtDitherMode.Soft;
        private PixelArtProgressionEra progressionEra = PixelArtProgressionEra.All;
        private bool fullbright = true;
        private bool showOriginal;
        private bool reconvertPending;

        private PixelArtConversionResult lastResult;
        private readonly Dictionary<int, int> resolvedItemIdCache = new Dictionary<int, int>(32);
        private readonly Dictionary<int, int> stockCache = new Dictionary<int, int>(16);
        private uint lastStockPollTick;
        private bool itemLookupBuilt;
        private Dictionary<int, int> tileToItemMap;
        private Dictionary<int, int> wallToItemMap;
        private string statusText = "点击「选择图片」加载本地 PNG / JPG / GIF";
        private Color statusColor = Color.LightGray;
        private bool savedSinceLastConvert;
        private bool awaitingSaveCompletion;

        // Background conversion state
        private readonly object convertGate = new object();
        private int conversionVersion;
        private bool converting;
        private PixelArtConversionResult pendingResult;
        private string pendingError;
        private int pendingResultVersion;
        private PixelArtCarrierMode pendingResultCarrier;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal PixelArtBlueprintHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Open()
        {
            visible = true;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            leftTail = false;
            dragging = false;
        }

        internal void Close()
        {
            visible = false;
            dragging = false;
            leftTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            panelBounds = default(F5Rect);
            headerBounds = default(F5Rect);
            buttons.Clear();
        }

        internal void Clear()
        {
            Close();
            Interlocked.Increment(ref conversionVersion);
            lock (convertGate)
            {
                converting = false;
                pendingResult = null;
                pendingError = null;
            }
            PixelArtTerrariaPalette.ClearPreparedPaletteCache();
            DisposeTextures();
            srcRgba = null;
            srcWidth = 0;
            srcHeight = 0;
            loadedPath = null;
            loadedFileName = string.Empty;
            lastResult = null;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            statusText = "点击「选择图片」加载本地 PNG / JPG / GIF";
            statusColor = UiTheme.TextMuted;
        }

        private void DisposeTextures()
        {
            try { if (origTexture != null && !origTexture.IsDisposed) origTexture.Dispose(); } catch { }
            try { if (previewTexture != null && !previewTexture.IsDisposed) previewTexture.Dispose(); } catch { }
            origTexture = null;
            previewTexture = null;
        }

        internal void UpdateInteraction(bool canInteract)
        {
            // Poll non-blocking file picker result even during frames without full input
            string pickedPath;
            string pickError;
            if (picker.TryTakeResult(out pickedPath, out pickError))
            {
                if (!string.IsNullOrEmpty(pickedPath))
                {
                    LoadImageFile(pickedPath);
                }
                else if (!string.IsNullOrEmpty(pickError))
                {
                    SetStatus(pickError, UiTheme.BtnOffText);
                }
            }

            // Poll completed background conversion result on the main XNA thread
            PollPendingConversion();

            if (!visible)
            {
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                ConsumeWheel = false;
                return;
            }

            // Sync live save state from HostBlueprint only while a save initiated here is in flight
            if (awaitingSaveCompletion && host != null && host.GetPixelArtSaveState != null)
            {
                bool busy;
                bool succeeded;
                string msg;
                host.GetPixelArtSaveState(out busy, out succeeded, out msg);
                if (busy)
                {
                    if (!string.IsNullOrEmpty(msg))
                    {
                        SetStatus(msg, UiTheme.Gold);
                    }
                }
                else
                {
                    awaitingSaveCompletion = false;
                    savedSinceLastConvert = succeeded;
                    if (!string.IsNullOrEmpty(msg))
                    {
                        SetStatus(msg, succeeded ? UiTheme.BtnOnText : UiTheme.BtnOffText);
                    }
                }
            }

            if (reconvertPending && srcRgba != null)
            {
                reconvertPending = false;
                RunConversion();
            }

            if (!canInteract)
            {
                dragging = false;
                leftTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                prevEscDown = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                ConsumeWheel = false;
                return;
            }

            KeyboardState keys = Keyboard.GetState();
            bool escDown = keys.IsKeyDown(Keys.Escape) || Main.keyState.IsKeyDown(Keys.Escape);
            bool escPressed = escDown && !prevEscDown;
            prevEscDown = escDown;
            if (escPressed)
            {
                Close();
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            prevLeftDown = leftDown;

            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool rightPressed = rightDown && !prevRightDown;
            prevRightDown = rightDown;

            bool inside = panelBounds.Width > 0f && panelBounds.Contains(mx, my);
            bool insideHeader = headerBounds.Width > 0f && headerBounds.Contains(mx, my);

            if (dragging)
            {
                if (!leftDown)
                {
                    dragging = false;
                }
                else
                {
                    winX = Math.Max(ScreenMargin, Math.Min(uiW - PanelW - ScreenMargin, mx - dragOffset.X));
                    winY = Math.Max(ScreenMargin, Math.Min(uiH - PanelH - ScreenMargin, my - dragOffset.Y));
                }
            }
            else if (inside && leftPressed)
            {
                leftTail = true;
                bool hitBtn = false;
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].Rect.Contains(mx, my))
                    {
                        HandleButton(buttons[i].Id);
                        hitBtn = true;
                        break;
                    }
                }
                if (!hitBtn && insideHeader)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - panelBounds.X, my - panelBounds.Y);
                }
            }
            else if (inside && rightPressed)
            {
                // Absorb right-click inside modal
            }

            if (!leftDown) leftTail = false;
            ConsumeLeft = leftTail || dragging || (inside && leftDown);
            ConsumeRight = inside && rightDown;
            ConsumeWheel = inside && PlayerInput.ScrollWheelDeltaForUI != 0;
            OwnsPointer = inside || leftTail || dragging;
        }

        private void HandleButton(string id)
        {
            if (id == "close")
            {
                Close();
                return;
            }
            if (id == "pick")
            {
                IntPtr hwnd = host != null && host.GetGameWindowHandle != null ? host.GetGameWindowHandle() : IntPtr.Zero;
                if (picker.TryShow(hwnd))
                {
                    SetStatus("正在等待选择本地图片…", UiTheme.TopAccent);
                }
                return;
            }
            if (id == "toggle_preview")
            {
                showOriginal = !showOriginal;
                return;
            }
            if (id == "w_dec")
            {
                SetTargetWidth(targetWidth - 8);
                return;
            }
            if (id == "w_inc")
            {
                SetTargetWidth(targetWidth + 8);
                return;
            }
            if (id.StartsWith("w_", StringComparison.Ordinal))
            {
                int w;
                if (int.TryParse(id.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out w))
                {
                    SetTargetWidth(w);
                }
                return;
            }
            if (id == "carrier_tile") { SetCarrier(PixelArtCarrierMode.Tiles); return; }
            if (id == "carrier_wall") { SetCarrier(PixelArtCarrierMode.Walls); return; }
            if (id == "carrier_mixed") { SetCarrier(PixelArtCarrierMode.Mixed); return; }
            if (id == "pal_max") { SetPalette(PixelArtPaletteMode.MaxFidelity); return; }
            if (id == "pal_easy") { SetPalette(PixelArtPaletteMode.EasyCommon); return; }
            if (id == "pal_single") { SetPalette(PixelArtPaletteMode.SingleBlockPaint); return; }
            if (id == "pal_nat") { SetPalette(PixelArtPaletteMode.NaturalNoPaint); return; }
            if (id == "era_preboss") { SetProgressionEra(PixelArtProgressionEra.PreBoss); return; }
            if (id == "era_prehm") { SetProgressionEra(PixelArtProgressionEra.PreHardmode); return; }
            if (id == "era_earlyhm") { SetProgressionEra(PixelArtProgressionEra.EarlyHardmode); return; }
            if (id == "era_postmech") { SetProgressionEra(PixelArtProgressionEra.PostMech); return; }
            if (id == "era_postplantera") { SetProgressionEra(PixelArtProgressionEra.PostPlantera); return; }
            if (id == "era_all") { SetProgressionEra(PixelArtProgressionEra.All); return; }
            if (id == "era_sync_world") { SetProgressionEra(PixelArtTerrariaPalette.DetectCurrentWorldEra()); return; }
            if (id == "basis_tex") { SetBasis(PixelArtColorBasis.RealTexture); return; }
            if (id == "basis_map") { SetBasis(PixelArtColorBasis.MapColor); return; }
            if (id == "dither_none") { SetDither(PixelArtDitherMode.None); return; }
            if (id == "dither_soft") { SetDither(PixelArtDitherMode.Soft); return; }
            if (id == "dither_fs") { SetDither(PixelArtDitherMode.FloydSteinberg); return; }
            if (id == "fullbright")
            {
                fullbright = !fullbright;
                reconvertPending = srcRgba != null;
                savedSinceLastConvert = false;
                awaitingSaveCompletion = false;
                return;
            }
            if (id == "save_lib")
            {
                SaveToBlueprintLibrary();
                return;
            }
            if (id == "open_lib")
            {
                if (host != null && host.OpenSavedPixelArtInLibrary != null)
                {
                    if (host.OpenSavedPixelArtInLibrary())
                    {
                        Close();
                    }
                    else
                    {
                        SetStatus("当前无法打开蓝图库，请先完成正在进行的蓝图操作", UiTheme.Gold);
                    }
                }
                return;
            }
            if (id.StartsWith("mat_find:", StringComparison.Ordinal))
            {
                int itemId;
                if (int.TryParse(id.Substring(9), out itemId) && itemId > 0 && host != null && host.ChestSearchHud != null)
                {
                    host.ChestSearchHud.SearchItem(itemId);
                    SetStatus("已启动箱内寻物：" + CraftTreeSharedData.GetItemName(itemId), UiTheme.TopAccent);
                }
                return;
            }
            if (id == "export_json")
            {
                ExportJson();
            }
        }

        private void SetTargetWidth(int w)
        {
            int clamped = Math.Max(PixelArtBlueprintEngine.MinWidth, Math.Min(PixelArtBlueprintEngine.MaxWidth, w));
            if (targetWidth == clamped) return;
            targetWidth = clamped;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            reconvertPending = srcRgba != null;
        }

        private void SetCarrier(PixelArtCarrierMode mode)
        {
            if (carrierMode == mode) return;
            carrierMode = mode;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            reconvertPending = srcRgba != null;
        }

        private void SetPalette(PixelArtPaletteMode mode)
        {
            if (paletteMode == mode) return;
            paletteMode = mode;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            reconvertPending = srcRgba != null;
        }

        private void SetBasis(PixelArtColorBasis basis)
        {
            if (colorBasis == basis) return;
            colorBasis = basis;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            reconvertPending = srcRgba != null;
        }

        private void SetDither(PixelArtDitherMode mode)
        {
            if (ditherMode == mode) return;
            ditherMode = mode;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            reconvertPending = srcRgba != null;
        }

        private void SetProgressionEra(PixelArtProgressionEra era)
        {
            if (progressionEra == era) return;
            progressionEra = era;
            savedSinceLastConvert = false;
            awaitingSaveCompletion = false;
            reconvertPending = srcRgba != null;
        }

        private static string EraLabel(PixelArtProgressionEra era)
        {
            switch (era)
            {
                case PixelArtProgressionEra.PreBoss: return "Boss前";
                case PixelArtProgressionEra.PreHardmode: return "肉前";
                case PixelArtProgressionEra.EarlyHardmode: return "肉后";
                case PixelArtProgressionEra.PostMech: return "三王后";
                case PixelArtProgressionEra.PostPlantera: return "花后";
                default: return "全时期";
            }
        }

        private void LoadImageFile(string path)
        {
            try
            {
                GraphicsDevice gd = Main.instance != null ? Main.instance.GraphicsDevice : null;
                if (gd == null)
                {
                    SetStatus("图形设备尚未就绪，无法解码图片", UiTheme.BtnOffText);
                    return;
                }

                Texture2D loadedTex;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    loadedTex = Texture2D.FromStream(gd, fs);
                }

                if (loadedTex == null || loadedTex.Width <= 0 || loadedTex.Height <= 0 ||
                    loadedTex.Width > MaxSourceDimension || loadedTex.Height > MaxSourceDimension)
                {
                    if (loadedTex != null) loadedTex.Dispose();
                    SetStatus("图片尺寸超出支持范围（最大 4096×4096）", UiTheme.BtnOffText);
                    return;
                }

                var colorPixels = new Color[loadedTex.Width * loadedTex.Height];
                loadedTex.GetData(colorPixels);

                var rgba = new byte[colorPixels.Length * 4];
                for (int i = 0; i < colorPixels.Length; i++)
                {
                    Color c = colorPixels[i];
                    int o = i * 4;
                    rgba[o] = c.R;
                    rgba[o + 1] = c.G;
                    rgba[o + 2] = c.B;
                    rgba[o + 3] = c.A;
                }

                DisposeTextures();
                origTexture = loadedTex;
                srcWidth = loadedTex.Width;
                srcHeight = loadedTex.Height;
                srcRgba = rgba;
                loadedPath = path;
                loadedFileName = Path.GetFileName(path) ?? "image";
                showOriginal = false;
                savedSinceLastConvert = false;
                awaitingSaveCompletion = false;

                RunConversion();
            }
            catch (Exception ex)
            {
                SetStatus("无法读取图片：" + ex.Message, UiTheme.BtnOffText);
            }
        }

        private void RunConversion()
        {
            if (srcRgba == null || srcWidth <= 0 || srcHeight <= 0) return;

            try
            {
                PixelArtPreparedPalette prepared = PixelArtTerrariaPalette.GetOrBuildPrepared(carrierMode, paletteMode, colorBasis, progressionEra);
                int w = srcWidth;
                int h = srcHeight;
                byte[] rgba = srcRgba;
                int tw = targetWidth;
                PixelArtCarrierMode cm = carrierMode;
                PixelArtDitherMode dm = ditherMode;
                PixelArtProgressionEra era = progressionEra;
                bool fb = fullbright;
                int ver = Interlocked.Increment(ref conversionVersion);

                lock (convertGate)
                {
                    converting = true;
                    pendingResult = null;
                    pendingError = null;
                }
                SetStatus("正在计算像素画…", UiTheme.TopAccent);

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        PixelArtConversionResult res = PixelArtBlueprintEngine.Convert(
                            w,
                            h,
                            rgba,
                            tw,
                            prepared,
                            cm,
                            dm,
                            fb,
                            () => Volatile.Read(ref conversionVersion) != ver);

                        if (res == null) return;
                        res.ProgressionEra = era;
                        lock (convertGate)
                        {
                            if (ver == Volatile.Read(ref conversionVersion))
                            {
                                pendingResult = res;
                                pendingError = null;
                                pendingResultVersion = ver;
                                pendingResultCarrier = cm;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (convertGate)
                        {
                            if (ver == Volatile.Read(ref conversionVersion))
                            {
                                pendingResult = null;
                                pendingError = ex.Message;
                                pendingResultVersion = ver;
                            }
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                lock (convertGate) { converting = false; }
                SetStatus("转换失败：" + ex.Message, UiTheme.BtnOffText);
            }
        }

        private void PollPendingConversion()
        {
            PixelArtConversionResult res = null;
            string err = null;
            PixelArtCarrierMode cm = PixelArtCarrierMode.Tiles;
            bool hasUpdate = false;

            lock (convertGate)
            {
                int curVer = Volatile.Read(ref conversionVersion);
                if (pendingResult != null && pendingResultVersion == curVer)
                {
                    res = pendingResult;
                    cm = pendingResultCarrier;
                    pendingResult = null;
                    converting = false;
                    hasUpdate = true;
                }
                else if (pendingError != null && pendingResultVersion == curVer)
                {
                    err = pendingError;
                    pendingError = null;
                    converting = false;
                    hasUpdate = true;
                }
            }

            if (!hasUpdate) return;
            if (err != null)
            {
                SetStatus("转换失败：" + err, UiTheme.BtnOffText);
                return;
            }

            ApplyConversionResult(res, cm);
        }

        private void ApplyConversionResult(PixelArtConversionResult res, PixelArtCarrierMode cm)
        {
            lastResult = res;

            GraphicsDevice gd = Main.instance != null ? Main.instance.GraphicsDevice : null;
            if (gd != null && res.Width > 0 && res.Height > 0 && res.PreviewRgba.Length == res.Width * res.Height)
            {
                if (previewTexture == null || previewTexture.IsDisposed || previewTexture.Width != res.Width || previewTexture.Height != res.Height)
                {
                    if (previewTexture != null && !previewTexture.IsDisposed) previewTexture.Dispose();
                    previewTexture = new Texture2D(gd, res.Width, res.Height, false, SurfaceFormat.Color);
                }
                previewTexture.SetData(res.PreviewRgba);
            }

            string carrierText = cm == PixelArtCarrierMode.Walls
                ? "背景墙"
                : (cm == PixelArtCarrierMode.Mixed ? "方块/墙" : "方块");
            string eraTag = res.ProgressionEra == PixelArtProgressionEra.All
                ? string.Empty
                : ("[" + EraLabel(res.ProgressionEra) + "] ");
            SetStatus(
                "完成：" + eraTag + res.Width + "×" + res.Height + " · " + res.SolidCellCount.ToString("N0", CultureInfo.InvariantCulture) + carrierText +
                " · 色库" + res.PaletteColorCount + "色 · 平均色差" + res.AverageDeltaE.ToString("0.0", CultureInfo.InvariantCulture),
                UiTheme.TopAccent);
        }

        private void SaveToBlueprintLibrary()
        {
            if (converting)
            {
                SetStatus("正在计算最新预览，请稍候片刻…", UiTheme.Gold);
                return;
            }
            if (lastResult == null || lastResult.SolidCellCount == 0)
            {
                SetStatus("请先选择并转换一张图片", UiTheme.Gold);
                return;
            }
            if (host == null || host.TryBeginPixelArtSave == null)
            {
                SetStatus("蓝图库桥接尚未就绪", UiTheme.BtnOffText);
                return;
            }

            string baseName = BuildBaseExportName();
            string bpName = "像素画_" + baseName + "_" + lastResult.Width + "x" + lastResult.Height;
            string error;
            if (host.TryBeginPixelArtSave(bpName, lastResult.Cells, lastResult.Width, lastResult.Height, out error))
            {
                savedSinceLastConvert = false;
                awaitingSaveCompletion = true;
                SetStatus("正在写入蓝图库，请稍候…", UiTheme.Gold);
            }
            else
            {
                SetStatus(error ?? "存入蓝图库失败", UiTheme.BtnOffText);
            }
        }

        private void ExportJson()
        {
            if (converting)
            {
                SetStatus("正在计算最新预览，请稍候片刻…", UiTheme.Gold);
                return;
            }
            if (lastResult == null || lastResult.SolidCellCount == 0)
            {
                SetStatus("请先选择并转换一张图片", UiTheme.Gold);
                return;
            }

            try
            {
                string gameDir = host != null && !string.IsNullOrEmpty(host.GameDirectory)
                    ? host.GameDirectory
                    : AppDomain.CurrentDomain.BaseDirectory;
                string outDir = Path.Combine(gameDir, "JueMingRData", "pixelart");
                Directory.CreateDirectory(outDir);

                string baseName = BuildBaseExportName();
                string fileName = baseName + "_" + lastResult.Width + "x" + lastResult.Height + ".json";
                string fullPath = Path.Combine(outDir, fileName);

                string json = lastResult.BuildHelperBlueprintJson(baseName);
                File.WriteAllText(fullPath, json, new UTF8Encoding(false));
                SetStatus("已导出 JSON：JueMingRData\\pixelart\\" + fileName, UiTheme.BtnOnText);
            }
            catch (Exception ex)
            {
                SetStatus("导出 JSON 失败：" + ex.Message, UiTheme.BtnOffText);
            }
        }

        private string BuildBaseExportName()
        {
            string raw = string.IsNullOrEmpty(loadedPath) ? "pixelart" : Path.GetFileNameWithoutExtension(loadedPath);
            if (string.IsNullOrWhiteSpace(raw)) raw = "pixelart";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length && sb.Length < 24; i++)
            {
                char c = raw[i];
                bool invalid = false;
                foreach (char bad in Path.GetInvalidFileNameChars())
                {
                    if (c == bad) { invalid = true; break; }
                }
                sb.Append(invalid ? '_' : c);
            }
            return sb.Length > 0 ? sb.ToString() : "pixelart";
        }

        private void SetStatus(string text, Color color)
        {
            statusText = text ?? string.Empty;
            statusColor = color;
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (!visible || batch == null || Main.gameMenu || Main.dedServ || Main.hideUI)
            {
                panelBounds = default(F5Rect);
                headerBounds = default(F5Rect);
                buttons.Clear();
                return;
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Matrix matrix = Main.UIScaleMatrix;
            if (pixel == null || font == null || matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            if (winX < 0f || winY < 0f)
            {
                winX = Math.Max(ScreenMargin, (uiW - PanelW) * 0.5f);
                winY = Math.Max(ScreenMargin, (uiH - PanelH) * 0.5f);
            }
            winX = Math.Max(ScreenMargin, Math.Min(uiW - PanelW - ScreenMargin, winX));
            winY = Math.Max(ScreenMargin, Math.Min(uiH - PanelH - ScreenMargin, winY));

            panelBounds = new F5Rect(winX, winY, PanelW, PanelH);
            headerBounds = new F5Rect(winX, winY, PanelW, HeaderH);
            buttons.Clear();

            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, UiTheme.TopAccent, topAccent: true, chamfered: true);

            // Title bar
            DrawButton(batch, pixel, font, new F5Rect(winX + PanelW - 28f, winY + 5f, 20f, 18f), "×", "close", false, true);
            Utils.DrawBorderStringFourWay(batch, font, "图片 → 像素画蓝图转换器（独立工具）", winX + 12f, winY + 6f, UiTheme.Gold, Color.Black, Vector2.Zero, 0.60f);
            batch.Draw(pixel, new Rectangle((int)(winX + 8f), (int)(winY + HeaderH), (int)(PanelW - 16f), 1), new Rectangle(0, 0, 1, 1), UiTheme.Divider);

            // Left pane: checkerboard preview canvas
            float leftX = winX + 12f;
            float canvasY = winY + HeaderH + 10f;
            var canvasRect = new F5Rect(leftX, canvasY, CanvasSize, CanvasSize);
            DrawCheckerboard(batch, pixel, canvasRect, 12f);
            UiTheme.DrawGlassPanel(batch, pixel, canvasRect, Color.Transparent, UiTheme.RowBorder, false, false);

            Texture2D texToDraw = showOriginal ? origTexture : (previewTexture ?? origTexture);
            if (texToDraw != null && !texToDraw.IsDisposed && texToDraw.Width > 0 && texToDraw.Height > 0)
            {
                float scale = Math.Min((CanvasSize - 8f) / texToDraw.Width, (CanvasSize - 8f) / texToDraw.Height);
                float dw = texToDraw.Width * scale;
                float dh = texToDraw.Height * scale;
                float dx = canvasRect.X + (CanvasSize - dw) * 0.5f;
                float dy = canvasRect.Y + (CanvasSize - dh) * 0.5f;

                // Use crisp PointClamp sampling for pixel-art preview without losing UI SpriteBatch state
                if (!showOriginal && previewTexture != null)
                {
                    batch.End();
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, null, matrix);
                    batch.Draw(texToDraw, new Rectangle((int)Math.Round(dx), (int)Math.Round(dy), Math.Max(1, (int)Math.Round(dw)), Math.Max(1, (int)Math.Round(dh))), Color.White);
                    batch.End();
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise, null, matrix);
                }
                else
                {
                    batch.Draw(texToDraw, new Rectangle((int)Math.Round(dx), (int)Math.Round(dy), Math.Max(1, (int)Math.Round(dw)), Math.Max(1, (int)Math.Round(dh))), Color.White);
                }
            }
            else
            {
                string emptyHint = "尚未选择图片";
                Vector2 eSz = font.MeasureString(emptyHint) * 0.58f;
                Utils.DrawBorderStringFourWay(batch, font, emptyHint, canvasRect.X + (CanvasSize - eSz.X) * 0.5f, canvasRect.Y + (CanvasSize - eSz.Y) * 0.5f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.58f);
            }

            // Below canvas: toggle original/quantized + summary
            float underY = canvasRect.Bottom + 8f;
            DrawButton(batch, pixel, font, new F5Rect(leftX, underY, 108f, 22f), showOriginal ? "当前: 原图" : "当前: 像素画", "toggle_preview", showOriginal, false);

            string dimTxt = lastResult != null && lastResult.Width > 0
                ? (lastResult.Width + "×" + lastResult.Height + " 格 · " + lastResult.SolidCellCount.ToString("N0", CultureInfo.InvariantCulture) + " 块")
                : (srcWidth > 0 ? ("原图 " + srcWidth + "×" + srcHeight) : "支持 PNG / JPG / GIF");
            Utils.DrawBorderStringFourWay(batch, font, dimTxt, leftX + 116f, underY + 4f, UiTheme.TextNormal, Color.Black, Vector2.Zero, 0.50f);

            float eraNoteY = underY + 28f;
            DrawButton(batch, pixel, font, new F5Rect(leftX, eraNoteY, 92f, 20f), "匹配当前世界", "era_sync_world", false, false);
            string eraHint = progressionEra == PixelArtProgressionEra.All
                ? "全时期：不限材料与油漆"
                : ("已限[" + EraLabel(progressionEra) + "]：自动用可用材料替代");
            Utils.DrawBorderStringFourWay(
                batch,
                font,
                TrimToWidth(font, eraHint, 0.45f, CanvasSize - 98f),
                leftX + 98f,
                eraNoteY + 3f,
                progressionEra == PixelArtProgressionEra.All ? UiTheme.TextMuted : UiTheme.Gold,
                Color.Black,
                Vector2.Zero,
                0.45f);

            // Right pane: controls + material summary + actions
            float rx = leftX + CanvasSize + 14f;
            float rw = PanelW - (rx - winX) - 12f;
            float ry = canvasY;

            // 1. File picker
            DrawButton(batch, pixel, font, new F5Rect(rx, ry, 118f, 24f), "选择本地图片…", "pick", false, false);
            string fLabel = string.IsNullOrEmpty(loadedFileName) ? "未加载文件" : loadedFileName;
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, fLabel, 0.50f, rw - 126f), rx + 125f, ry + 5f, string.IsNullOrEmpty(loadedFileName) ? UiTheme.TextMuted : UiTheme.TitleText, Color.Black, Vector2.Zero, 0.50f);
            ry += 32f;

            // 2. Width presets + fine tune
            Utils.DrawBorderStringFourWay(batch, font, "输出宽度 (格)", rx, ry + 2f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
            Utils.DrawBorderStringFourWay(batch, font, targetWidth + " 格", rx + rw - 44f, ry + 2f, UiTheme.TopAccent, Color.Black, Vector2.Zero, 0.48f);
            ry += 17f;
            int[] presets = { 48, 64, 96, 128, 160, 224 };
            float pw = 36f;
            float pGap = 3f;
            for (int i = 0; i < presets.Length; i++)
            {
                int w = presets[i];
                DrawButton(batch, pixel, font, new F5Rect(rx + i * (pw + pGap), ry, pw, 20f), w.ToString(CultureInfo.InvariantCulture), "w_" + w, targetWidth == w, false);
            }
            float stepX = rx + presets.Length * (pw + pGap) + 2f;
            float stepW = Math.Max(28f, (rx + rw - stepX - 3f) * 0.5f);
            DrawButton(batch, pixel, font, new F5Rect(stepX, ry, stepW, 20f), "-8", "w_dec", false, false);
            DrawButton(batch, pixel, font, new F5Rect(stepX + stepW + 3f, ry, stepW, 20f), "+8", "w_inc", false, false);
            ry += 28f;

            // 3. Carrier mode
            Utils.DrawBorderStringFourWay(batch, font, "放置载体", rx, ry + 3f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
            float halfW = (rw - 70f - 4f) * 0.5f;
            float thirdW = (rw - 70f - 8f) / 3f;
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f, ry, thirdW, 20f), "纯方块", "carrier_tile", carrierMode == PixelArtCarrierMode.Tiles, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + thirdW + 4f, ry, thirdW, 20f), "纯背景墙", "carrier_wall", carrierMode == PixelArtCarrierMode.Walls, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + (thirdW + 4f) * 2f, ry, thirdW, 20f), "混合砖+墙", "carrier_mixed", carrierMode == PixelArtCarrierMode.Mixed, false);
            ry += 26f;

            // 4. Palette mode
            Utils.DrawBorderStringFourWay(batch, font, "调色板策略", rx, ry + 3f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
            float quarterW = (rw - 70f - 9f) / 4f;
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f, ry, quarterW, 20f), "最高还原", "pal_max", paletteMode == PixelArtPaletteMode.MaxFidelity, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + (quarterW + 3f), ry, quarterW, 20f), "常用易得", "pal_easy", paletteMode == PixelArtPaletteMode.EasyCommon, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + (quarterW + 3f) * 2f, ry, quarterW, 20f), "单白+漆", "pal_single", paletteMode == PixelArtPaletteMode.SingleBlockPaint, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + (quarterW + 3f) * 3f, ry, quarterW, 20f), "纯无漆", "pal_nat", paletteMode == PixelArtPaletteMode.NaturalNoPaint, false);
            ry += 26f;

            // 5. Progression era restriction (6 single-row eras)
            Utils.DrawBorderStringFourWay(batch, font, "材料时期", rx, ry + 3f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
            float eraStartX = rx + 58f;
            float sixthW = (rw - 58f - 10f) / 6f;
            DrawButton(batch, pixel, font, new F5Rect(eraStartX, ry, sixthW, 20f), "Boss前", "era_preboss", progressionEra == PixelArtProgressionEra.PreBoss, false);
            DrawButton(batch, pixel, font, new F5Rect(eraStartX + (sixthW + 2f), ry, sixthW, 20f), "肉前", "era_prehm", progressionEra == PixelArtProgressionEra.PreHardmode, false);
            DrawButton(batch, pixel, font, new F5Rect(eraStartX + (sixthW + 2f) * 2f, ry, sixthW, 20f), "肉后", "era_earlyhm", progressionEra == PixelArtProgressionEra.EarlyHardmode, false);
            DrawButton(batch, pixel, font, new F5Rect(eraStartX + (sixthW + 2f) * 3f, ry, sixthW, 20f), "三王后", "era_postmech", progressionEra == PixelArtProgressionEra.PostMech, false);
            DrawButton(batch, pixel, font, new F5Rect(eraStartX + (sixthW + 2f) * 4f, ry, sixthW, 20f), "花后", "era_postplantera", progressionEra == PixelArtProgressionEra.PostPlantera, false);
            DrawButton(batch, pixel, font, new F5Rect(eraStartX + (sixthW + 2f) * 5f, ry, sixthW, 20f), "全时期", "era_all", progressionEra == PixelArtProgressionEra.All, false);
            ry += 26f;

            // 5. Color basis
            Utils.DrawBorderStringFourWay(batch, font, "色彩基准", rx, ry + 3f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f, ry, halfW, 20f), "实景贴图", "basis_tex", colorBasis == PixelArtColorBasis.RealTexture, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + halfW + 4f, ry, halfW, 20f), "大地图色", "basis_map", colorBasis == PixelArtColorBasis.MapColor, false);
            ry += 26f;

            // 6. Dither + Fullbright
            Utils.DrawBorderStringFourWay(batch, font, "抖动算法", rx, ry + 3f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.48f);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f, ry, thirdW, 20f), "无抖动", "dither_none", ditherMode == PixelArtDitherMode.None, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + thirdW + 4f, ry, thirdW, 20f), "柔和抖动", "dither_soft", ditherMode == PixelArtDitherMode.Soft, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + 70f + (thirdW + 4f) * 2f, ry, thirdW, 20f), "细腻抖动", "dither_fs", ditherMode == PixelArtDitherMode.FloydSteinberg, false);
            ry += 26f;

            DrawButton(batch, pixel, font, new F5Rect(rx, ry, rw, 21f), fullbright ? "全亮涂层（回声/全亮）: 开启" : "全亮涂层（回声/全亮）: 关闭", "fullbright", fullbright, false);
            ry += 29f;

            // 7. Material breakdown card (shows stock/need & supports click-to-search in chests)
            float matH = 98f;
            var matRect = new F5Rect(rx, ry, rw, matH);
            UiTheme.DrawGlassPanel(batch, pixel, matRect, UiTheme.RowBg, UiTheme.RowBorder, false, false);
            Utils.DrawBorderStringFourWay(batch, font, "主要材料用量预览（点击查箱）", rx + 7f, ry + 4f, UiTheme.TitleText, Color.Black, Vector2.Zero, 0.48f);
            if (lastResult != null && lastResult.SolidCellCount > 0)
            {
                Player plr = Main.LocalPlayer;
                uint nowTick = Main.GameUpdateCount;
                if (nowTick - lastStockPollTick >= 45u)
                {
                    lastStockPollTick = nowTick;
                    stockCache.Clear();
                }

                float colW = (rw - 18f) * 0.5f;
                float my = ry + 21f;
                int bMax = Math.Min(4, lastResult.TopBlocks.Count);
                for (int i = 0; i < bMax; i++)
                {
                    PixelArtMaterialSummary m = lastResult.TopBlocks[i];
                    DrawMaterialStockRow(batch, pixel, font, plr, m, new F5Rect(rx + 6f, my + i * 17f, colW, 16f), UiTheme.TextNormal);
                }
                int pMax = Math.Min(4, lastResult.TopPaints.Count);
                if (pMax == 0)
                {
                    Utils.DrawBorderStringFourWay(batch, font, "未使用油漆", rx + 11f + colW, my, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.45f);
                }
                else
                {
                    for (int i = 0; i < pMax; i++)
                    {
                        PixelArtMaterialSummary m = lastResult.TopPaints[i];
                        DrawMaterialStockRow(batch, pixel, font, plr, m, new F5Rect(rx + 10f + colW, my + i * 17f, colW, 16f), UiTheme.TopAccent);
                    }
                }
            }
            else
            {
                Utils.DrawBorderStringFourWay(batch, font, "转换后将在此列出所需方块与油漆", rx + 7f, ry + 26f, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.46f);
            }

            // Bottom action row
            float actionY = winY + PanelH - 64f;
            float btnW3 = (rw - 8f) / 3f;
            bool hasResult = lastResult != null && lastResult.SolidCellCount > 0;
            DrawButton(batch, pixel, font, new F5Rect(rx, actionY, btnW3, 25f), "存入蓝图库", "save_lib", hasResult && !savedSinceLastConvert, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + btnW3 + 4f, actionY, btnW3, 25f), "打开蓝图库", "open_lib", savedSinceLastConvert, false);
            DrawButton(batch, pixel, font, new F5Rect(rx + (btnW3 + 4f) * 2f, actionY, btnW3, 25f), "导出 .json", "export_json", false, false);

            // Bottom full-width status bar
            var statusRect = new F5Rect(winX + 12f, winY + PanelH - 30f, PanelW - 24f, 20f);
            UiTheme.DrawGlassPanel(batch, pixel, statusRect, UiTheme.RowBg, UiTheme.RowBorder, false, false);
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, statusText, 0.47f, statusRect.Width - 14f), statusRect.X + 7f, statusRect.Y + 3f, statusColor, Color.Black, Vector2.Zero, 0.47f);
        }

        private void DrawMaterialStockRow(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            Player plr,
            PixelArtMaterialSummary m,
            F5Rect rect,
            Color baseColor)
        {
            int itemId = ResolveMaterialItemId(m);
            bool hover = itemId > 0 && rect.Contains(lastMouseUiX, lastMouseUiY);
            if (hover)
            {
                batch.Draw(pixel, new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height), new Color(34, 78, 78, 120));
            }

            string line;
            Color textColor = baseColor;
            if (itemId > 0 && plr != null && plr.active && host != null && host.ChestSearchHud != null)
            {
                int stock;
                if (!stockCache.TryGetValue(itemId, out stock))
                {
                    stock = host.ChestSearchHud.QueryStockTotal(plr, itemId);
                    stockCache[itemId] = stock;
                }
                line = m.Name + " " + stock + "/" + m.Count;
                textColor = stock >= m.Count ? new Color(118, 240, 152) : new Color(255, 168, 108);
                buttons.Add(new BtnHit { Rect = rect, Id = "mat_find:" + itemId });
            }
            else
            {
                line = m.Name + " ×" + m.Count;
            }

            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, line, 0.44f, rect.Width - 2f), rect.X + 1f, rect.Y + 1f, textColor, Color.Black, Vector2.Zero, 0.44f);
        }

        private int ResolveMaterialItemId(PixelArtMaterialSummary m)
        {
            if (m.MaterialId <= 0) return 0;
            int cacheKey = m.MaterialId | (m.IsPaint ? 0x20000000 : (m.IsWall ? 0x40000000 : 0));
            int cached;
            if (resolvedItemIdCache.TryGetValue(cacheKey, out cached)) return cached;

            int resolved = 0;
            if (m.IsPaint)
            {
                if (m.MaterialId >= 1 && m.MaterialId <= 27) resolved = 1072 + m.MaterialId;
                else if (m.MaterialId == 28) resolved = 1100;
                else if (m.MaterialId == 29) resolved = 1966;
                else if (m.MaterialId == 30) resolved = 1967;
            }
            else
            {
                EnsureTileWallItemMaps();
                if (m.IsWall) wallToItemMap.TryGetValue(m.MaterialId, out resolved);
                else tileToItemMap.TryGetValue(m.MaterialId, out resolved);
            }

            resolvedItemIdCache[cacheKey] = resolved;
            return resolved;
        }

        private void EnsureTileWallItemMaps()
        {
            if (itemLookupBuilt) return;
            itemLookupBuilt = true;
            tileToItemMap = new Dictionary<int, int>(256);
            wallToItemMap = new Dictionary<int, int>(256);
            var probe = new Item();
            int max = Terraria.ID.ItemID.Count;
            for (int id = 1; id < max; id++)
            {
                try
                {
                    probe.SetDefaults(id);
                    if (probe.createTile >= 0 && !tileToItemMap.ContainsKey(probe.createTile))
                    {
                        tileToItemMap[probe.createTile] = id;
                    }
                    if (probe.createWall > 0 && !wallToItemMap.ContainsKey(probe.createWall))
                    {
                        wallToItemMap[probe.createWall] = id;
                    }
                }
                catch
                {
                }
            }
        }

        private void DrawButton(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string label, string id, bool active, bool danger)
        {
            bool hot = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = active ? UiTheme.BtnOnBg : (danger && hot ? UiTheme.BtnOffBg : (hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg));
            Color bd = active ? UiTheme.BtnOnBorder : (danger && hot ? UiTheme.BtnOffBorder : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder));
            Color fg = active ? UiTheme.BtnOnText : (danger && hot ? UiTheme.BtnOffText : (hot ? UiTheme.TitleText : UiTheme.TextNormal));
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, true);
            float ts = 0.47f;
            Vector2 baseSz = font.MeasureString(label);
            float maxTextW = rect.Width - 6f;
            if (baseSz.X > 0f && baseSz.X * ts > maxTextW && maxTextW > 4f)
            {
                ts = Math.Max(0.36f, maxTextW / baseSz.X);
            }
            Vector2 sz = baseSz * ts;
            Utils.DrawBorderStringFourWay(batch, font, label, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, fg, Color.Black, Vector2.Zero, ts);
            buttons.Add(new BtnHit { Rect = rect, Id = id });
        }

        private static void DrawCheckerboard(SpriteBatch batch, Texture2D pixel, F5Rect rect, float cell)
        {
            Color cA = UiTheme.Premul(24, 30, 42, 235);
            Color cB = UiTheme.Premul(36, 44, 60, 235);
            var src = new Rectangle(0, 0, 1, 1);
            int cols = (int)Math.Ceiling(rect.Width / cell);
            int rows = (int)Math.Ceiling(rect.Height / cell);
            for (int r = 0; r < rows; r++)
            {
                float y = rect.Y + r * cell;
                float h = Math.Min(cell, rect.Bottom - y);
                for (int c = 0; c < cols; c++)
                {
                    float x = rect.X + c * cell;
                    float w = Math.Min(cell, rect.Right - x);
                    batch.Draw(pixel, new Rectangle((int)Math.Round(x), (int)Math.Round(y), Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h))), src, ((r + c) & 1) == 0 ? cA : cB);
                }
            }
        }

        private static string TrimToWidth(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 16f) return text ?? string.Empty;
            if (font.MeasureString(text).X * scale <= maxWidth) return text;
            int lo = 1;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (font.MeasureString(text.Substring(0, mid) + "..").X * scale <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return text.Substring(0, Math.Max(1, lo)) + "..";
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
