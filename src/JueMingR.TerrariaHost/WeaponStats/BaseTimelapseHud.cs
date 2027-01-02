using System;
using System.Collections.Generic;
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
    // Modal theater UI and world-space framing box for the Base Growth Timelapse Camera.
    // Supports multi-camera management, up to 1000x500 tile framing, live diff glow playback,
    // timeline scrubbing, frame deletion, and background GIF89a export.
    internal sealed class BaseTimelapseHud
    {
        private enum HitKind : byte
        {
            Close,
            SelectCamera,
            AddCamera,
            RecenterCamera,
            DeleteCamera,
            SizePreset,
            NudgeUp,
            NudgeDown,
            NudgeLeft,
            NudgeRight,
            ToggleFrameBox,
            ToggleAutoRecord,
            CycleInterval,
            CycleDiffThreshold,
            CycleSkyMode,
            ToggleShowNpcs,
            ToggleShowPlayer,
            CaptureNow,
            ToggleHighlightDiff,
            ToggleGifScale,
            ExportGif,
            OpenFolder,
            FrameFirst,
            FramePrev,
            PlayPause,
            FrameNext,
            FrameLast,
            CycleFps,
            DeleteFrame,
            CamScrollUp,
            CamScrollDown,
            ResetZoom
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal string StringArg;
            internal int IntArg;
        }

        private const float PanelW = 860f;
        private const float PanelH = 560f;
        private const float HeaderH = 30f;
        private const float ScreenMargin = 8f;
        private const int NudgeStepTiles = 40;

        private readonly HostWeaponStats host;
        private readonly BaseTimelapseService service;
        private readonly List<HitTarget> hits = new List<HitTarget>(64);

        private bool visible;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private bool leftTail;
        private bool draggingWindow;
        private bool draggingTimeline;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;

        private F5Rect panelBounds;
        private F5Rect headerBounds;
        private F5Rect timelineRect;
        private F5Rect cameraListRect;
        private F5Rect canvasRect;

        private int cameraScrollOffset;
        private float canvasZoom = 1f;
        private float canvasPanX;
        private float canvasPanY;
        private float lastDrawW = 1f;
        private float lastDrawH = 1f;
        private bool draggingCanvas;
        private Vector2 canvasPanStart;

        private bool playing;
        private double playAccumulator;
        private int currentFrameIndex;
        private string loadedCameraId = string.Empty;
        private int loadedFrameIndex = -1;
        private bool loadedDiffState;
        private int loadedRevision = -1;

        private Texture2D frameTexture;
        private int frameTexW;
        private int frameTexH;
        private Color[] uploadBuffer;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal BaseTimelapseHud(HostWeaponStats host, BaseTimelapseService service)
        {
            this.host = host;
            this.service = service;
        }

        internal void Open()
        {
            visible = true;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            leftTail = false;
            draggingWindow = false;
            draggingTimeline = false;

            TimelapseCameraConfig cam = service.GetSelectedCamera();
            if (cam != null)
            {
                List<TimelapseFrameMeta> list = service.GetFrames(cam.Id);
                currentFrameIndex = list.Count > 0 ? list.Count - 1 : 0;
            }
            InvalidateTexture();
        }

        internal void Close()
        {
            visible = false;
            playing = false;
            draggingWindow = false;
            draggingTimeline = false;
            leftTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
        }

        internal void Clear()
        {
            Close();
            loadedCameraId = string.Empty;
            loadedFrameIndex = -1;
            loadedRevision = -1;
        }

        internal void Dispose()
        {
            if (frameTexture != null)
            {
                frameTexture.Dispose();
                frameTexture = null;
            }
            uploadBuffer = null;
        }

        private void InvalidateTexture()
        {
            loadedFrameIndex = -1;
            loadedRevision = -1;
        }

        private void EnsureBounds()
        {
            float sw = Math.Max(PanelW + ScreenMargin * 2f, Main.screenWidth);
            float sh = Math.Max(PanelH + ScreenMargin * 2f, Main.screenHeight);
            if (winX < 0f || winY < 0f)
            {
                winX = Math.Max(ScreenMargin, (sw - PanelW) * 0.5f);
                winY = Math.Max(ScreenMargin, (sh - PanelH) * 0.5f);
            }
            winX = MathHelper.Clamp(winX, ScreenMargin, sw - PanelW - ScreenMargin);
            winY = MathHelper.Clamp(winY, ScreenMargin, sh - PanelH - ScreenMargin);
            panelBounds = new F5Rect(winX, winY, PanelW, PanelH);
            headerBounds = new F5Rect(winX, winY, PanelW - 36f, HeaderH);
        }

        internal void UpdateInteraction(bool allowInput)
        {
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;

            if (!visible || !allowInput)
            {
                draggingWindow = false;
                draggingTimeline = false;
                draggingCanvas = false;
                leftTail = false;
                return;
            }

            EnsureBounds();

            MouseState ms = Mouse.GetState();
            KeyboardState ks = Keyboard.GetState();
            float uiScale = Main.UIScale > 0.01f ? Main.UIScale : 1f;
            float mx = ms.X / uiScale;
            float my = ms.Y / uiScale;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            bool leftDown = ms.LeftButton == ButtonState.Pressed;
            bool rightDown = ms.RightButton == ButtonState.Pressed;
            bool escDown = ks.IsKeyDown(Keys.Escape);

            bool leftPressed = leftDown && !prevLeftDown;
            bool rightPressed = rightDown && !prevRightDown;
            bool escPressed = escDown && !prevEscDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;
            prevEscDown = escDown;

            if (escPressed)
            {
                Close();
                ConsumeLeft = true;
                ConsumeRight = true;
                return;
            }

            bool inside = panelBounds.Contains(mx, my);
            if (inside || draggingWindow || draggingTimeline || draggingCanvas || leftTail)
            {
                OwnsPointer = true;
                int wheel = PlayerInput.ScrollWheelDeltaForUI;
                if (wheel != 0 && inside)
                {
                    ConsumeWheel = true;
                    if (canvasRect.Width > 4f && canvasRect.Contains(mx, my))
                    {
                        float delta = wheel > 0 ? 0.35f : -0.35f;
                        canvasZoom = MathHelper.Clamp(canvasZoom + delta, 1f, 4f);
                        if (canvasZoom <= 1.001f)
                        {
                            canvasZoom = 1f;
                            canvasPanX = 0f;
                            canvasPanY = 0f;
                        }
                        else
                        {
                            ClampCanvasPan();
                        }
                    }
                    else if (cameraListRect.Width > 4f && cameraListRect.Contains(mx, my))
                    {
                        int maxScroll = Math.Max(0, service.Manifest.Cameras.Count - 5);
                        cameraScrollOffset = wheel > 0
                            ? Math.Max(0, cameraScrollOffset - 1)
                            : Math.Min(maxScroll, cameraScrollOffset + 1);
                    }
                }
            }

            if (!leftDown)
            {
                draggingWindow = false;
                draggingTimeline = false;
                draggingCanvas = false;
                if (leftTail)
                {
                    leftTail = false;
                    ConsumeLeft = true;
                }
            }

            if (draggingWindow)
            {
                winX = mx - dragOffset.X;
                winY = my - dragOffset.Y;
                EnsureBounds();
                ConsumeLeft = true;
                return;
            }

            if (draggingCanvas)
            {
                canvasPanX = canvasPanStart.X - (mx - dragOffset.X) / Math.Max(1f, lastDrawW * canvasZoom);
                canvasPanY = canvasPanStart.Y - (my - dragOffset.Y) / Math.Max(1f, lastDrawH * canvasZoom);
                ClampCanvasPan();
                ConsumeLeft = true;
                return;
            }

            if (draggingTimeline)
            {
                ScrubTimeline(mx);
                ConsumeLeft = true;
                return;
            }

            if (rightPressed && inside)
            {
                ConsumeRight = true;
            }

            if (leftPressed && inside)
            {
                ConsumeLeft = true;
                leftTail = true;

                if (headerBounds.Contains(mx, my))
                {
                    draggingWindow = true;
                    dragOffset = new Vector2(mx - winX, my - winY);
                    return;
                }

                if (timelineRect.Width > 4f && timelineRect.Contains(mx, my))
                {
                    playing = false;
                    draggingTimeline = true;
                    ScrubTimeline(mx);
                    return;
                }

                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my))
                    {
                        HandleClick(hits[i]);
                        return;
                    }
                }

                if (canvasZoom > 1.001f && canvasRect.Width > 4f && canvasRect.Contains(mx, my))
                {
                    draggingCanvas = true;
                    dragOffset = new Vector2(mx, my);
                    canvasPanStart = new Vector2(canvasPanX, canvasPanY);
                    return;
                }
            }

            UpdatePlaybackTick();
        }

        private void ClampCanvasPan()
        {
            float maxPan = Math.Max(0f, (1f - 1f / Math.Max(1f, canvasZoom)) * 0.5f);
            canvasPanX = MathHelper.Clamp(canvasPanX, -maxPan, maxPan);
            canvasPanY = MathHelper.Clamp(canvasPanY, -maxPan, maxPan);
        }

        private void ScrubTimeline(float mx)
        {
            TimelapseCameraConfig cam = service.GetSelectedCamera();
            if (cam == null) return;
            List<TimelapseFrameMeta> frames = service.GetFrames(cam.Id);
            if (frames.Count == 0) return;

            float t = (mx - timelineRect.X) / Math.Max(1f, timelineRect.Width);
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int idx = (int)Math.Round(t * (frames.Count - 1));
            if (idx < 0) idx = 0;
            if (idx >= frames.Count) idx = frames.Count - 1;
            currentFrameIndex = idx;
        }

        private void UpdatePlaybackTick()
        {
            if (!playing) return;
            TimelapseCameraConfig cam = service.GetSelectedCamera();
            if (cam == null) { playing = false; return; }
            List<TimelapseFrameMeta> frames = service.GetFrames(cam.Id);
            if (frames.Count <= 1) { playing = false; return; }

            int fps = Math.Max(1, service.Manifest.PlaybackFps);
            playAccumulator += 1.0 / 60.0;
            double frameInterval = 1.0 / fps;
            if (playAccumulator >= frameInterval)
            {
                playAccumulator -= frameInterval;
                currentFrameIndex++;
                if (currentFrameIndex >= frames.Count) currentFrameIndex = 0;
            }
        }

        private void HandleClick(HitTarget hit)
        {
            TimelapseCameraConfig cam = service.GetSelectedCamera();
            Player player = Main.LocalPlayer;

            switch (hit.Kind)
            {
                case HitKind.Close:
                    Close();
                    break;
                case HitKind.SelectCamera:
                    playing = false;
                    service.SelectCamera(hit.StringArg);
                    List<TimelapseFrameMeta> selFrames = service.GetFrames(hit.StringArg);
                    currentFrameIndex = selFrames.Count > 0 ? selFrames.Count - 1 : 0;
                    canvasZoom = 1f;
                    canvasPanX = 0f;
                    canvasPanY = 0f;
                    InvalidateTexture();
                    break;
                case HitKind.AddCamera:
                    if (player != null && player.active)
                    {
                        playing = false;
                        TimelapseCameraConfig created = service.CreateCameraAtPlayer(player);
                        if (created != null)
                        {
                            currentFrameIndex = 0;
                            InvalidateTexture();
                        }
                    }
                    break;
                case HitKind.RecenterCamera:
                    if (cam != null && player != null && player.active)
                    {
                        service.RecenterCameraToPlayer(cam.Id, player);
                    }
                    break;
                case HitKind.DeleteCamera:
                    if (cam != null)
                    {
                        playing = false;
                        service.DeleteCamera(cam.Id);
                        currentFrameIndex = 0;
                        InvalidateTexture();
                    }
                    break;
                case HitKind.SizePreset:
                    if (cam != null)
                    {
                        service.ApplySizePreset(cam.Id, hit.IntArg);
                    }
                    break;
                case HitKind.NudgeUp:
                    if (cam != null) service.NudgeCamera(cam.Id, 0, -NudgeStepTiles);
                    break;
                case HitKind.NudgeDown:
                    if (cam != null) service.NudgeCamera(cam.Id, 0, NudgeStepTiles);
                    break;
                case HitKind.NudgeLeft:
                    if (cam != null) service.NudgeCamera(cam.Id, -NudgeStepTiles, 0);
                    break;
                case HitKind.NudgeRight:
                    if (cam != null) service.NudgeCamera(cam.Id, NudgeStepTiles, 0);
                    break;
                case HitKind.ToggleFrameBox:
                    service.Manifest.ShowWorldFrameBox = !service.Manifest.ShowWorldFrameBox;
                    service.SaveManifest();
                    break;
                case HitKind.ToggleAutoRecord:
                    if (cam != null)
                    {
                        cam.AutoRecord = !cam.AutoRecord;
                        service.ResetAutoTimer(cam.Id);
                        service.SaveManifest();
                    }
                    break;
                case HitKind.CycleInterval:
                    if (cam != null)
                    {
                        int idx = IndexOfInt(TimelapsePresets.IntervalSeconds, cam.IntervalSeconds);
                        cam.IntervalSeconds = TimelapsePresets.IntervalSeconds[(idx + 1) % TimelapsePresets.IntervalSeconds.Length];
                        service.ResetAutoTimer(cam.Id);
                        service.SaveManifest();
                    }
                    break;
                case HitKind.CycleDiffThreshold:
                    if (cam != null)
                    {
                        int idx = IndexOfInt(TimelapsePresets.DiffThresholds, cam.MinChangedTiles);
                        cam.MinChangedTiles = TimelapsePresets.DiffThresholds[(idx + 1) % TimelapsePresets.DiffThresholds.Length];
                        service.SaveManifest();
                    }
                    break;
                case HitKind.CycleSkyMode:
                    if (cam != null)
                    {
                        cam.SkyMode = (cam.SkyMode + 1) % 3;
                        service.SaveManifest();
                    }
                    break;
                case HitKind.ToggleShowNpcs:
                    if (cam != null)
                    {
                        cam.ShowNpcs = !cam.ShowNpcs;
                        service.SaveManifest();
                    }
                    break;
                case HitKind.ToggleShowPlayer:
                    if (cam != null)
                    {
                        cam.ShowPlayer = !cam.ShowPlayer;
                        service.SaveManifest();
                    }
                    break;
                case HitKind.CaptureNow:
                    if (cam == null && player != null && player.active)
                    {
                        cam = service.CreateCameraAtPlayer(player);
                    }
                    if (cam != null)
                    {
                        service.RequestCapture(cam.Id, true);
                    }
                    break;
                case HitKind.ToggleHighlightDiff:
                    service.Manifest.HighlightDiff = !service.Manifest.HighlightDiff;
                    service.SaveManifest();
                    InvalidateTexture();
                    break;
                case HitKind.ToggleGifScale:
                    service.Manifest.GifScale = service.Manifest.GifScale == 2 ? 1 : 2;
                    service.SaveManifest();
                    break;
                case HitKind.ExportGif:
                    if (cam != null)
                    {
                        service.StartExportGif(cam.Id, service.Manifest.PlaybackFps, service.Manifest.GifScale);
                    }
                    break;
                case HitKind.OpenFolder:
                    if (cam != null)
                    {
                        string path = !string.IsNullOrEmpty(service.LastExportPath)
                            ? service.GetExportsDirectory()
                            : service.GetCameraDirectory(cam.Id);
                        service.OpenFolder(path);
                    }
                    break;
                case HitKind.FrameFirst:
                    playing = false;
                    currentFrameIndex = 0;
                    break;
                case HitKind.FramePrev:
                    playing = false;
                    if (currentFrameIndex > 0) currentFrameIndex--;
                    break;
                case HitKind.PlayPause:
                    if (cam != null && service.GetFrames(cam.Id).Count > 1)
                    {
                        playing = !playing;
                        playAccumulator = 0;
                    }
                    break;
                case HitKind.FrameNext:
                    playing = false;
                    if (cam != null)
                    {
                        int count = service.GetFrames(cam.Id).Count;
                        if (currentFrameIndex < count - 1) currentFrameIndex++;
                    }
                    break;
                case HitKind.FrameLast:
                    playing = false;
                    if (cam != null)
                    {
                        int count = service.GetFrames(cam.Id).Count;
                        currentFrameIndex = count > 0 ? count - 1 : 0;
                    }
                    break;
                case HitKind.CycleFps:
                    int fIdx = IndexOfInt(TimelapsePresets.FpsValues, service.Manifest.PlaybackFps);
                    service.Manifest.PlaybackFps = TimelapsePresets.FpsValues[(fIdx + 1) % TimelapsePresets.FpsValues.Length];
                    service.SaveManifest();
                    break;
                case HitKind.DeleteFrame:
                    if (cam != null)
                    {
                        playing = false;
                        service.DeleteFrame(cam.Id, currentFrameIndex);
                        int rem = service.GetFrames(cam.Id).Count;
                        if (currentFrameIndex >= rem) currentFrameIndex = rem > 0 ? rem - 1 : 0;
                        InvalidateTexture();
                    }
                    break;
                case HitKind.CamScrollUp:
                    if (cameraScrollOffset > 0) cameraScrollOffset--;
                    break;
                case HitKind.CamScrollDown:
                    if (cameraScrollOffset < Math.Max(0, service.Manifest.Cameras.Count - 5)) cameraScrollOffset++;
                    break;
                case HitKind.ResetZoom:
                    canvasZoom = 1f;
                    canvasPanX = 0f;
                    canvasPanY = 0f;
                    break;
            }
        }

        internal void DrawUi(SpriteBatch spriteBatch)
        {
            if (!visible || spriteBatch == null) return;
            EnsureBounds();
            hits.Clear();

            Texture2D px = TextureAssets.MagicPixel.Value;
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            if (px == null || font == null) return;

            // Main panel frame (dark teal-obsidian aesthetic matching JueMingR modals)
            Color bg = new Color(11, 20, 26, 244);
            Color border = new Color(64, 214, 178, 220);
            Color divider = new Color(36, 74, 78, 200);

            FillRect(spriteBatch, px, panelBounds, bg);
            DrawBorder(spriteBatch, px, panelBounds, border, 1f);
            FillRect(spriteBatch, px, new F5Rect(winX, winY, PanelW, HeaderH), new Color(15, 32, 38, 250));
            FillRect(spriteBatch, px, new F5Rect(winX, winY + HeaderH, PanelW, 1f), border * 0.65f);

            // Title & close button
            DrawText(spriteBatch, font, "基地成长延时摄影机 · 建筑纪录片剧场", winX + 12f, winY + 6f, new Color(110, 244, 206), 0.78f);
            var closeRect = new F5Rect(winX + PanelW - 30f, winY + 4f, 24f, 22f);
            DrawButton(spriteBatch, px, font, closeRect, "X", false, HitKind.Close, null, 0, danger: true);

            // Column separator
            float leftX = winX + 10f;
            float leftW = 244f;
            float rightX = leftX + leftW + 12f;
            float rightW = winX + PanelW - 10f - rightX;
            float bodyY = winY + HeaderH + 8f;
            FillRect(spriteBatch, px, new F5Rect(leftX + leftW + 6f, bodyY, 1f, PanelH - HeaderH - 16f), divider);

            TimelapseCameraConfig cam = service.GetSelectedCamera();
            List<TimelapseFrameMeta> frames = cam != null ? service.GetFrames(cam.Id) : new List<TimelapseFrameMeta>();
            if (currentFrameIndex >= frames.Count) currentFrameIndex = frames.Count > 0 ? frames.Count - 1 : 0;

            DrawLeftSidebar(spriteBatch, px, font, leftX, bodyY, leftW, cam);
            DrawRightTheater(spriteBatch, px, font, rightX, bodyY, rightW, cam, frames);
        }

        private void DrawLeftSidebar(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, float x, float y, float w, TimelapseCameraConfig activeCam)
        {
            DrawText(sb, font, "机位列表 (" + service.Manifest.Cameras.Count + "/" + TimelapsePresets.MaxCamerasPerWorld + ")", x, y, new Color(150, 210, 200), 0.66f);
            List<TimelapseCameraConfig> cams = service.Manifest.Cameras;
            int maxCamScroll = Math.Max(0, cams.Count - 5);
            if (cameraScrollOffset > maxCamScroll) cameraScrollOffset = maxCamScroll;
            if (cams.Count > 5)
            {
                DrawButton(sb, px, font, new F5Rect(x + w - 44f, y - 2f, 20f, 17f), "▲", cameraScrollOffset > 0, HitKind.CamScrollUp, null, 0);
                DrawButton(sb, px, font, new F5Rect(x + w - 21f, y - 2f, 20f, 17f), "▼", cameraScrollOffset < maxCamScroll, HitKind.CamScrollDown, null, 0);
            }
            y += 18f;

            float listH = 128f;
            var listBox = new F5Rect(x, y, w, listH);
            cameraListRect = listBox;
            FillRect(sb, px, listBox, new Color(8, 15, 20, 210));
            DrawBorder(sb, px, listBox, new Color(36, 74, 78, 180), 1f);

            if (cams.Count == 0)
            {
                DrawText(sb, font, "暂无机位", x + 12f, y + 12f, new Color(140, 160, 170), 0.66f);
                DrawText(sb, font, "点击下方创建", x + 12f, y + 32f, new Color(110, 130, 140), 0.62f);
            }
            else
            {
                int showCount = Math.Min(5, cams.Count - cameraScrollOffset);
                for (int i = 0; i < showCount; i++)
                {
                    TimelapseCameraConfig c = cams[cameraScrollOffset + i];
                    bool selected = activeCam != null && c.Id == activeCam.Id;
                    var rowRect = new F5Rect(x + 4f, y + 4f + i * 24f, w - 8f, 22f);
                    FillRect(sb, px, rowRect, selected ? new Color(24, 78, 72, 235) : new Color(14, 28, 34, 180));
                    if (selected) DrawBorder(sb, px, rowRect, new Color(77, 240, 200, 220), 1f);

                    Color dotColor = c.AutoRecord ? new Color(80, 240, 145) : new Color(120, 135, 145);
                    FillRect(sb, px, new F5Rect(rowRect.X + 6f, rowRect.Y + 8f, 6f, 6f), dotColor);

                    int fc = service.GetFrames(c.Id).Count;
                    string label = c.Name;
                    if (label.Length > 10) label = label.Substring(0, 10);
                    DrawText(sb, font, label, rowRect.X + 16f, rowRect.Y + 3f, selected ? Color.White : new Color(200, 220, 220), 0.62f);
                    string countText = fc + "帧";
                    Vector2 cSz = font.MeasureString(countText) * 0.58f;
                    DrawText(sb, font, countText, rowRect.Right - cSz.X - 6f, rowRect.Y + 4f, new Color(140, 205, 195), 0.58f);

                    hits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.SelectCamera, StringArg = c.Id });
                }
            }

            y += listH + 6f;
            DrawButton(sb, px, font, new F5Rect(x, y, 108f, 22f), "+ 建机位", true, HitKind.AddCamera, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 112f, y, 76f, 22f), "居中到此", false, HitKind.RecenterCamera, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 192f, y, 52f, 22f), "删除", false, HitKind.DeleteCamera, null, 0, danger: true);

            // Size presets section
            y += 30f;
            DrawText(sb, font, "取景范围（格数）", x, y, new Color(150, 210, 200), 0.66f);
            y += 18f;

            float bw = (w - 8f) / 3f;
            for (int i = 0; i < 6; i++)
            {
                int row = i / 3;
                int col = i % 3;
                bool active = activeCam != null &&
                    activeCam.WidthTiles == TimelapsePresets.SizeWidths[i] &&
                    activeCam.HeightTiles == TimelapsePresets.SizeHeights[i];
                var r = new F5Rect(x + col * (bw + 4f), y + row * 24f, bw, 21f);
                DrawButton(sb, px, font, r, TimelapsePresets.SizeLabels[i], active, HitKind.SizePreset, null, i);
            }

            y += 52f;
            DrawButton(sb, px, font, new F5Rect(x, y, 30f, 21f), "←", false, HitKind.NudgeLeft, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 33f, y, 30f, 21f), "↑", false, HitKind.NudgeUp, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 66f, y, 30f, 21f), "↓", false, HitKind.NudgeDown, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 99f, y, 30f, 21f), "→", false, HitKind.NudgeRight, null, 0);
            string frameBoxLabel = service.Manifest.ShowWorldFrameBox ? "✓ 世界取景框" : "世界取景框";
            DrawButton(sb, px, font, new F5Rect(x + 135f, y, w - 135f, 21f), frameBoxLabel, service.Manifest.ShowWorldFrameBox, HitKind.ToggleFrameBox, null, 0);

            if (activeCam != null)
            {
                y += 24f;
                string centerInfo = "中心 (" + activeCam.CenterTileX + ", " + activeCam.CenterTileY + ") · " + activeCam.WidthTiles + "×" + activeCam.HeightTiles;
                DrawText(sb, font, centerInfo, x + 2f, y, new Color(130, 175, 175), 0.58f);
                y += 18f;
            }
            else
            {
                y += 42f;
            }

            // Recording settings section
            FillRect(sb, px, new F5Rect(x, y, w, 1f), new Color(36, 74, 78, 170));
            y += 8f;
            DrawText(sb, font, "自动录制与画风设置", x, y, new Color(150, 210, 200), 0.66f);
            y += 20f;

            bool autoOn = activeCam != null && activeCam.AutoRecord;
            DrawButton(sb, px, font, new F5Rect(x, y, w, 24f), autoOn ? "● 自动录制：开启" : "○ 自动录制：关闭", autoOn, HitKind.ToggleAutoRecord, null, 0);
            y += 29f;

            int ivIdx = activeCam != null ? IndexOfInt(TimelapsePresets.IntervalSeconds, activeCam.IntervalSeconds) : 2;
            string ivText = "间隔：" + TimelapsePresets.IntervalLabels[ivIdx];
            DrawButton(sb, px, font, new F5Rect(x, y, (w - 4f) * 0.5f, 23f), ivText, false, HitKind.CycleInterval, null, 0);

            int diffIdx = activeCam != null ? IndexOfInt(TimelapsePresets.DiffThresholds, activeCam.MinChangedTiles) : 1;
            string diffText = "去重：" + TimelapsePresets.DiffLabels[diffIdx];
            DrawButton(sb, px, font, new F5Rect(x + (w - 4f) * 0.5f + 4f, y, (w - 4f) * 0.5f, 23f), diffText, false, HitKind.CycleDiffThreshold, null, 0);
            y += 28f;

            int skyIdx = activeCam != null ? (int)MathHelper.Clamp(activeCam.SkyMode, 0, 2) : 0;
            DrawButton(sb, px, font, new F5Rect(x, y, w, 23f), "天空：" + TimelapsePresets.SkyLabels[skyIdx] + "（点击切换）", false, HitKind.CycleSkyMode, null, 0);
            y += 28f;

            bool npcOn = activeCam != null && activeCam.ShowNpcs;
            bool plrOn = activeCam != null && activeCam.ShowPlayer;
            DrawButton(sb, px, font, new F5Rect(x, y, (w - 4f) * 0.5f, 23f), npcOn ? "✓ NPC标点" : "NPC标点", npcOn, HitKind.ToggleShowNpcs, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + (w - 4f) * 0.5f + 4f, y, (w - 4f) * 0.5f, 23f), plrOn ? "✓ 玩家标点" : "玩家标点", plrOn, HitKind.ToggleShowPlayer, null, 0);

            y += 32f;
            DrawText(sb, font, "提示：仅拍已探索区域（不透视黑雾）；", x, y, new Color(112, 148, 152), 0.56f);
            DrawText(sb, font, "PNG 保存在 JueMingRData/timelapse", x, y + 15f, new Color(112, 148, 152), 0.56f);
        }

        private void DrawRightTheater(
            SpriteBatch sb,
            Texture2D px,
            DynamicSpriteFont font,
            float x,
            float y,
            float w,
            TimelapseCameraConfig cam,
            List<TimelapseFrameMeta> frames)
        {
            // Top action bar
            string headerTitle = cam != null ? cam.Name : "未选择机位";
            DrawText(sb, font, headerTitle, x, y + 3f, Color.White, 0.72f);

            float btnRight = x + w;
            var folderRect = new F5Rect(btnRight - 66f, y, 66f, 24f);
            DrawButton(sb, px, font, folderRect, "打开目录", false, HitKind.OpenFolder, null, 0);

            var exportRect = new F5Rect(folderRect.X - 88f, y, 84f, 24f);
            string exportLabel = service.IsExporting ? "导出中..." : "导出 GIF";
            DrawButton(sb, px, font, exportRect, exportLabel, service.IsExporting, HitKind.ExportGif, null, 0);

            var scaleRect = new F5Rect(exportRect.X - 42f, y, 38f, 24f);
            DrawButton(sb, px, font, scaleRect, service.Manifest.GifScale + "x", false, HitKind.ToggleGifScale, null, 0);

            var diffRect = new F5Rect(scaleRect.X - 76f, y, 72f, 24f);
            bool hl = service.Manifest.HighlightDiff;
            DrawButton(sb, px, font, diffRect, hl ? "✓ 变动微光" : "变动微光", hl, HitKind.ToggleHighlightDiff, null, 0);

            var snapRect = new F5Rect(diffRect.X - 78f, y, 74f, 24f);
            DrawButton(sb, px, font, snapRect, service.IsCapturing ? "抓拍中" : "立即抓拍", true, HitKind.CaptureNow, null, 0);

            // Canvas viewport
            y += 32f;
            float canvasH = 382f;
            canvasRect = new F5Rect(x, y, w, canvasH);
            FillRect(sb, px, canvasRect, new Color(7, 13, 18, 255));
            DrawBorder(sb, px, canvasRect, new Color(46, 102, 102, 220), 1f);

            if (cam == null)
            {
                DrawCenteredHint(sb, font, canvasRect, "点击左侧「+ 建机位」在当前位置架设摄影机");
            }
            else if (frames.Count == 0)
            {
                DrawCenteredHint(sb, font, canvasRect, "点击右上角「立即抓拍」拍下第 1 张基地快照");
            }
            else
            {
                EnsureFrameTexture(sb.GraphicsDevice, cam, frames, currentFrameIndex);
                if (frameTexture != null && frameTexW > 0 && frameTexH > 0)
                {
                    float pad = 6f;
                    float availW = canvasRect.Width - pad * 2f;
                    float availH = canvasRect.Height - pad * 2f;
                    float fit = Math.Min(availW / frameTexW, availH / frameTexH);
                    int drawW = Math.Max(1, (int)(frameTexW * fit));
                    int drawH = Math.Max(1, (int)(frameTexH * fit));
                    lastDrawW = drawW;
                    lastDrawH = drawH;
                    int drawX = (int)(canvasRect.X + (canvasRect.Width - drawW) * 0.5f);
                    int drawY = (int)(canvasRect.Y + (canvasRect.Height - drawH) * 0.5f);

                    // Draw crisp nearest-neighbor pixels so Terraria tiles stay sharp.
                    int srcW = Math.Max(1, (int)Math.Round(frameTexW / canvasZoom));
                    int srcH = Math.Max(1, (int)Math.Round(frameTexH / canvasZoom));
                    if (srcW > frameTexW) srcW = frameTexW;
                    if (srcH > frameTexH) srcH = frameTexH;
                    int srcX = (int)Math.Round((frameTexW - srcW) * 0.5f + canvasPanX * frameTexW);
                    int srcY = (int)Math.Round((frameTexH - srcH) * 0.5f + canvasPanY * frameTexH);
                    if (srcX < 0) srcX = 0;
                    if (srcY < 0) srcY = 0;
                    if (srcX + srcW > frameTexW) srcX = frameTexW - srcW;
                    if (srcY + srcH > frameTexH) srcY = frameTexH - srcH;

                    sb.End();
                    sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, Main.UIScaleMatrix);
                    sb.Draw(frameTexture, new Rectangle(drawX, drawY, drawW, drawH), new Rectangle(srcX, srcY, srcW, srcH), Color.White);
                    sb.End();
                    sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Main.UIScaleMatrix);
                }

                // Frame metadata badge in top-right corner
                TimelapseFrameMeta meta = frames[currentFrameIndex];
                string stamp = new DateTime(meta.CapturedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm");
                string badge = "第 " + (currentFrameIndex + 1) + "/" + frames.Count + " 帧 · " + stamp + " · " + (meta.GameTimeText ?? string.Empty);
                if (meta.ChangedTiles > 0) badge += " · +" + meta.ChangedTiles + "格";
                Vector2 bSz = font.MeasureString(badge) * 0.6f;
                var bRect = new F5Rect(canvasRect.Right - bSz.X - 18f, canvasRect.Y + 6f, bSz.X + 12f, 20f);
                FillRect(sb, px, bRect, new Color(8, 16, 22, 205));
                DrawBorder(sb, px, bRect, new Color(64, 214, 178, 130), 1f);
                DrawText(sb, font, badge, bRect.X + 6f, bRect.Y + 3f, new Color(210, 248, 236), 0.6f);
            }

            // Timeline scrubber
            y += canvasH + 10f;
            timelineRect = new F5Rect(x, y, w, 14f);
            FillRect(sb, px, new F5Rect(x, y + 4f, w, 6f), new Color(20, 40, 48, 230));
            DrawBorder(sb, px, new F5Rect(x, y + 4f, w, 6f), new Color(46, 98, 102, 180), 1f);

            if (frames.Count > 0)
            {
                float ratio = frames.Count > 1 ? (float)currentFrameIndex / (frames.Count - 1) : 1f;
                float fillW = Math.Max(4f, w * ratio);
                FillRect(sb, px, new F5Rect(x, y + 4f, fillW, 6f), new Color(64, 214, 178, 220));
                float knobX = x + fillW - 5f;
                FillRect(sb, px, new F5Rect(knobX, y + 1f, 10f, 12f), new Color(220, 255, 245));
            }

            // Playback controls
            y += 22f;
            DrawButton(sb, px, font, new F5Rect(x, y, 34f, 26f), "|<", false, HitKind.FrameFirst, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 38f, y, 34f, 26f), "<", false, HitKind.FramePrev, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 76f, y, 76f, 26f), playing ? "⏸ 暂停" : "▶ 播放", playing, HitKind.PlayPause, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 156f, y, 34f, 26f), ">", false, HitKind.FrameNext, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 194f, y, 34f, 26f), ">|", false, HitKind.FrameLast, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 236f, y, 92f, 26f), "倍速 " + service.Manifest.PlaybackFps + " FPS", false, HitKind.CycleFps, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + 332f, y, 66f, 26f), canvasZoom.ToString("0.0") + "x", canvasZoom > 1.01f, HitKind.ResetZoom, null, 0);
            DrawButton(sb, px, font, new F5Rect(x + w - 68f, y, 68f, 26f), "删此帧", false, HitKind.DeleteFrame, null, 0, danger: true);

            // Bottom status bar
            y += 34f;
            string status = service.IsExporting ? service.ExportProgressText : service.StatusText;
            if (string.IsNullOrEmpty(status)) status = "就绪";
            FillRect(sb, px, new F5Rect(x, y, w, 24f), new Color(10, 20, 26, 210));
            DrawBorder(sb, px, new F5Rect(x, y, w, 24f), new Color(36, 74, 78, 170), 1f);
            DrawText(sb, font, status, x + 8f, y + 5f, new Color(172, 232, 218), 0.62f);
        }

        private void EnsureFrameTexture(GraphicsDevice device, TimelapseCameraConfig cam, List<TimelapseFrameMeta> frames, int index)
        {
            if (device == null || cam == null || index < 0 || index >= frames.Count) return;

            bool highlightDiff = service.Manifest.HighlightDiff;
            if (loadedCameraId == cam.Id &&
                loadedFrameIndex == index &&
                loadedDiffState == highlightDiff &&
                loadedRevision == service.DataRevision &&
                frameTexture != null)
            {
                return;
            }

            int w, h;
            byte[] rgba;
            byte[] prevRgba;
            if (!service.LoadFramePixels(cam.Id, index, out w, out h, out rgba, out prevRgba))
            {
                return;
            }

            if (frameTexture == null || frameTexW != w || frameTexH != h)
            {
                if (frameTexture != null) frameTexture.Dispose();
                frameTexture = new Texture2D(device, w, h, false, SurfaceFormat.Color);
                frameTexW = w;
                frameTexH = h;
                uploadBuffer = new Color[w * h];
            }

            int total = w * h;
            bool applyDiff = highlightDiff && prevRgba != null && prevRgba.Length == rgba.Length;
            for (int i = 0; i < total; i++)
            {
                int o = i * 4;
                byte r = rgba[o];
                byte g = rgba[o + 1];
                byte b = rgba[o + 2];
                if (applyDiff)
                {
                    int dr = r - prevRgba[o];
                    int dg = g - prevRgba[o + 1];
                    int db = b - prevRgba[o + 2];
                    if (dr > 8 || dr < -8 || dg > 8 || dg < -8 || db > 8 || db < -8)
                    {
                        r = (byte)(r + ((120 - r) * 42) / 100);
                        g = (byte)(g + ((255 - g) * 42) / 100);
                        b = (byte)(b + ((228 - b) * 42) / 100);
                    }
                }
                uploadBuffer[i] = new Color(r, g, b, (byte)255);
            }

            frameTexture.SetData(uploadBuffer);
            loadedCameraId = cam.Id;
            loadedFrameIndex = index;
            loadedDiffState = highlightDiff;
            loadedRevision = service.DataRevision;
        }

        // Draws the active camera framing rectangle in world space while the theater is open.
        internal void DrawWorld()
        {
            if (!visible || !service.Manifest.ShowWorldFrameBox) return;
            TimelapseCameraConfig cam = service.GetSelectedCamera();
            if (cam == null) return;

            Texture2D px = TextureAssets.MagicPixel.Value;
            SpriteBatch sb = Main.spriteBatch;
            if (px == null || sb == null) return;

            int x0 = cam.CenterTileX - cam.WidthTiles / 2;
            int y0 = cam.CenterTileY - cam.HeightTiles / 2;
            float left = x0 * 16f - Main.screenPosition.X;
            float top = y0 * 16f - Main.screenPosition.Y;
            float width = cam.WidthTiles * 16f;
            float height = cam.HeightTiles * 16f;

            var rect = new F5Rect(left, top, width, height);
            Color line = new Color(77, 240, 200, 175);
            DrawBorder(sb, px, rect, line, 2f);

            // Bold corner brackets
            float corner = 48f;
            Color accent = new Color(130, 255, 226, 235);
            FillRect(sb, px, new F5Rect(left, top, corner, 5f), accent);
            FillRect(sb, px, new F5Rect(left, top, 5f, corner), accent);
            FillRect(sb, px, new F5Rect(left + width - corner, top, corner, 5f), accent);
            FillRect(sb, px, new F5Rect(left + width - 5f, top, 5f, corner), accent);
            FillRect(sb, px, new F5Rect(left, top + height - 5f, corner, 5f), accent);
            FillRect(sb, px, new F5Rect(left, top + height - corner, 5f, corner), accent);
            FillRect(sb, px, new F5Rect(left + width - corner, top + height - 5f, corner, 5f), accent);
            FillRect(sb, px, new F5Rect(left + width - 5f, top + height - corner, 5f, corner), accent);

            DynamicSpriteFont font = FontAssets.MouseText.Value;
            if (font != null)
            {
                string label = "[延时摄影] " + cam.Name + " · " + cam.WidthTiles + "×" + cam.HeightTiles + " 格";
                sb.DrawString(font, label, new Vector2(left + 12f, top + 10f), accent, 0f, Vector2.Zero, 1.0f, SpriteEffects.None, 0f);
            }
        }

        private void DrawCenteredHint(SpriteBatch sb, DynamicSpriteFont font, F5Rect area, string text)
        {
            Vector2 sz = font.MeasureString(text) * 0.72f;
            DrawText(sb, font, text, area.X + (area.Width - sz.X) * 0.5f, area.Y + (area.Height - sz.Y) * 0.5f, new Color(140, 185, 185), 0.72f);
        }

        private void DrawButton(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, F5Rect rect, string text, bool active, HitKind kind, string strArg, int intArg, bool danger = false)
        {
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color fill;
            Color border;
            Color fg;
            if (danger)
            {
                fill = hover ? new Color(124, 42, 48, 240) : new Color(64, 24, 28, 220);
                border = hover ? new Color(255, 128, 134, 235) : new Color(180, 74, 82, 190);
                fg = new Color(255, 220, 220);
            }
            else if (active)
            {
                fill = hover ? new Color(34, 118, 98, 245) : new Color(22, 92, 78, 238);
                border = new Color(102, 248, 210, 240);
                fg = Color.White;
            }
            else
            {
                fill = hover ? new Color(26, 52, 60, 235) : new Color(16, 32, 38, 220);
                border = hover ? new Color(84, 212, 184, 210) : new Color(46, 92, 96, 185);
                fg = new Color(208, 232, 228);
            }

            FillRect(sb, px, rect, fill);
            DrawBorder(sb, px, rect, border, 1f);

            Vector2 sz = font.MeasureString(text) * 0.62f;
            DrawText(sb, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, fg, 0.62f);

            hits.Add(new HitTarget { Rect = rect, Kind = kind, StringArg = strArg, IntArg = intArg });
        }

        private static void FillRect(SpriteBatch sb, Texture2D px, F5Rect r, Color color)
        {
            sb.Draw(px, new Rectangle((int)r.X, (int)r.Y, (int)Math.Max(1f, r.Width), (int)Math.Max(1f, r.Height)), color);
        }

        private static void DrawBorder(SpriteBatch sb, Texture2D px, F5Rect r, Color color, float t)
        {
            FillRect(sb, px, new F5Rect(r.X, r.Y, r.Width, t), color);
            FillRect(sb, px, new F5Rect(r.X, r.Bottom - t, r.Width, t), color);
            FillRect(sb, px, new F5Rect(r.X, r.Y, t, r.Height), color);
            FillRect(sb, px, new F5Rect(r.Right - t, r.Y, t, r.Height), color);
        }

        private static void DrawText(SpriteBatch sb, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            sb.DrawString(font, text, new Vector2((int)x, (int)y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private static int IndexOfInt(int[] arr, int value)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == value) return i;
            }
            return 0;
        }
    }
}
