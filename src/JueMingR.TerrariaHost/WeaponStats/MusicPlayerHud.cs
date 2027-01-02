using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // MuoniumPlayer-inspired music hub for JueMingR:
    //   - Dynamic Island frosted-glass capsule (308x58) with dynamic cover color & 16-band spectrum
    //   - Full 102-track Terraria + hidden Otherworldly jukebox & 5-slot scene overrides
    //   - Local .mp3/.wav/.wma playback, .lrc bilingual karaoke TopBar / WorldFloat lyrics & BGM ducking
    internal sealed class MusicPlayerHud : IDisposable
    {
        private enum RightTab : byte
        {
            Terraria = 0,
            Local = 1,
            Scenes = 2,
            Appearance = 3
        }

        private enum HitKind : byte
        {
            ClosePanel,
            SourceMode,
            TogglePlay,
            PrevTrack,
            NextTrack,
            CycleRepeat,
            ToggleFavorite,
            OpenPanel,
            ToggleIslandLock,
            ToggleIslandVisible,
            ResetIslandPos,
            Tab,
            TrackCategory,
            PlayTerrariaTrack,
            StopTerrariaJukebox,
            RefreshLocal,
            OpenLocalFolder,
            PlayLocalTrack,
            SetSceneCurrent,
            ClearScene,
            ToggleAutoDuck,
            ToggleSpectrum,
            ToggleDynamicColor,
            ToggleLyricGlow,
            SetLyricStyle
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        private const float PanelW = 680f;
        private const float PanelH = 476f;
        private const float HeaderH = 28f;
        private const float IslandW = 308f;
        private const float IslandH = 58f;
        private const float ScreenMargin = 8f;
        private const int SpectrumBands = 16;
        private const int TerrariaVisibleRows = 10;
        private const int LocalVisibleRows = 7;

        private readonly HostWeaponStats host;
        private readonly string configPath;
        private readonly LocalAudioLibrary localLib;
        private readonly SystemAudioPeakMeter peakMeter = new SystemAudioPeakMeter();
        private readonly Stopwatch uiClock = Stopwatch.StartNew();
        private readonly Random rng = new Random();

        private readonly List<HitTarget> panelHits = new List<HitTarget>(64);
        private readonly List<HitTarget> islandHits = new List<HitTarget>(12);
        private readonly List<TerrariaMusicTrack> filteredTracks = new List<TerrariaMusicTrack>(112);

        private readonly float[] bandLevels = new float[SpectrumBands];
        private readonly float[] bandPeaks = new float[SpectrumBands];
        private readonly float[] bandWeights = new float[SpectrumBands];
        private readonly Color[] colorSampleScratch = new Color[256];

        private MusicPlayerSettings settings = new MusicPlayerSettings();
        private bool panelVisible;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevMidDown;
        private bool prevEscDown;
        private bool prevSpaceDown;
        private bool leftTail;
        private bool draggingPanel;
        private bool draggingIsland;
        private bool draggingLocalVol;
        private bool draggingDuckVol;
        private bool draggingBoostVol;
        private bool draggingLyricScale;
        private bool draggingSeek;
        private Vector2 dragOffset;
        private float panelX = -1f;
        private float panelY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private F5Rect panelBounds;
        private F5Rect panelHeaderBounds;
        private F5Rect islandBounds;
        private F5Rect localVolSliderRect;
        private F5Rect duckVolSliderRect;
        private F5Rect vanillaBoostSliderRect;
        private F5Rect lyricScaleSliderRect;
        private F5Rect seekBarRect;

        // UI state
        private RightTab activeTab = RightTab.Terraria;
        private MusicTrackCategory trackCategory = MusicTrackCategory.All;
        private int terrariaScroll;
        private int localScroll;
        private MusicSceneSlot currentScene = MusicSceneSlot.Overworld;
        private uint lastSceneCheckTick;
        private bool bossActiveCached;
        private int lastEndedCounter;
        private float smoothedPeak;

        // Dynamic cover & extracted accent color
        private Texture2D coverTexture;
        private string loadedCoverKey = string.Empty;
        private Color targetAccent = new Color(86, 204, 242);
        private Color currentAccent = new Color(86, 204, 242);

        // Current active display info snapshot (updated every frame)
        private string dispTitle = "未在播放";
        private string dispArtist = "点此展开随身音乐台";
        private string dispSource = "随身音乐台";
        private bool dispPlaying;
        private double dispPosSec;
        private double dispDurSec;
        private int dispTerrariaIconItem;
        private LrcDocument dispLyrics = LrcDocument.Empty;
        private bool dispIsLocal;
        private int dispTrackId;

        internal bool PanelVisible { get { return panelVisible; } }
        internal bool IslandVisible { get { return settings.IslandVisible; } }
        internal bool IslandLocked { get { return settings.IslandLocked; } }
        internal bool IsDragging { get { return draggingIsland; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal MusicPlayerHud(HostWeaponStats host)
        {
            this.host = host;
            string gameDir = host != null ? host.GameDirectory : string.Empty;
            localLib = new LocalAudioLibrary(gameDir);
            if (host != null && !string.IsNullOrEmpty(host.GameDirectory))
            {
                configPath = Path.Combine(host.GameDirectory, "JueMingRData", "config", "music-player.cfg");
                LoadSettings();
            }
            for (int i = 0; i < SpectrumBands; i++)
            {
                float norm = (i / (float)(SpectrumBands - 1)) * 2f - 1f;
                bandWeights[i] = 1.0f - norm * norm * 0.35f;
            }
            RebuildFilteredTracks();
            localLib.SetVolumePercent(settings.LocalVolumePercent);
        }

        private void LoadSettings()
        {
            if (string.IsNullOrEmpty(configPath)) return;
            try
            {
                if (!File.Exists(configPath)) return;
                settings = MusicPlayerCodec.Decode(File.ReadAllText(configPath, Encoding.UTF8));
            }
            catch
            {
                settings = new MusicPlayerSettings();
            }
        }

        private void SaveSettings()
        {
            if (string.IsNullOrEmpty(configPath)) return;
            try
            {
                settings.Clamp();
                string dir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(configPath, MusicPlayerCodec.Encode(settings), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        internal void SetIslandVisible(bool visible)
        {
            settings.IslandVisible = visible;
            if (!visible && !panelVisible && !settings.TerrariaJukeboxActive && !HasAnySceneOverride())
            {
                TerrariaBgmBridge.Release();
            }
            SaveSettings();
        }

        internal void SetIslandLocked(bool locked)
        {
            settings.IslandLocked = locked;
            SaveSettings();
        }

        internal void OpenPanel()
        {
            panelVisible = true;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            prevSpaceDown = true;
            leftTail = false;
            draggingPanel = false;
            draggingIsland = false;
            RebuildFilteredTracks();
        }

        internal void ClosePanel()
        {
            panelVisible = false;
            draggingPanel = false;
            draggingLocalVol = false;
            draggingDuckVol = false;
            draggingBoostVol = false;
            draggingLyricScale = false;
            draggingSeek = false;
            leftTail = false;
        }

        internal void Clear()
        {
            ClosePanel();
            draggingIsland = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            bossActiveCached = false;
            TerrariaBgmBridge.Release();
            localLib.Pause();
        }

        public void Dispose()
        {
            TerrariaBgmBridge.Release();
            DisposeCoverTexture();
            localLib.Dispose();
            peakMeter.Dispose();
        }

        private void DisposeCoverTexture()
        {
            if (coverTexture != null)
            {
                try { coverTexture.Dispose(); } catch { }
                coverTexture = null;
            }
            loadedCoverKey = string.Empty;
        }

        private bool HasAnySceneOverride()
        {
            for (int i = 0; i < settings.SceneOverrides.Length; i++)
            {
                if (settings.SceneOverrides[i] > 0) return true;
            }
            return false;
        }

        private void RebuildFilteredTracks()
        {
            filteredTracks.Clear();
            IReadOnlyList<TerrariaMusicTrack> all = TerrariaMusicCatalog.AllTracks;
            for (int i = 0; i < all.Count; i++)
            {
                TerrariaMusicTrack tr = all[i];
                if (trackCategory == MusicTrackCategory.All)
                {
                    filteredTracks.Add(tr);
                }
                else if (trackCategory == MusicTrackCategory.Favorites)
                {
                    if (settings.FavoriteTracks.Contains(tr.MusicId)) filteredTracks.Add(tr);
                }
                else if (tr.Category == trackCategory)
                {
                    filteredTracks.Add(tr);
                }
            }
            int maxS = Math.Max(0, filteredTracks.Count - TerrariaVisibleRows);
            if (terrariaScroll > maxS) terrariaScroll = maxS;
        }

        internal void UpdateTick(Player player)
        {
            if (host == null) return;

            // Detect local track end -> advance queue
            LocalPlaybackSnapshot ls = localLib.Current;
            if (ls.TrackEndedCounter != lastEndedCounter)
            {
                lastEndedCounter = ls.TrackEndedCounter;
                if (settings.SourceMode == MusicSourceMode.LocalLibrary && localLib.Tracks.Count > 0)
                {
                    AdvanceLocalTrack(1);
                }
            }

            // Detect current Terraria scene every 10 ticks
            uint now = Main.GameUpdateCount;
            if (player != null && player.active && (now - lastSceneCheckTick >= 10u))
            {
                lastSceneCheckTick = now;
                currentScene = DetectCurrentScene(player, out bossActiveCached);
            }

            // Compute active audio state & vanilla BGM override / ducking
            bool localPlaying = ls.HasTrack && ls.IsPlaying;

            float duckVolScale = 1f;
            int overrideTrackId = 0;

            if (settings.SourceMode == MusicSourceMode.LocalLibrary && localPlaying)
            {
                if (settings.AutoDuckVanillaBgm) duckVolScale = settings.DuckRemainingPercent / 100f;
            }
            else if (settings.TerrariaJukeboxActive && settings.SelectedTerrariaTrackId > 0)
            {
                overrideTrackId = settings.SelectedTerrariaTrackId;
            }
            else
            {
                int sceneTrack = settings.SceneOverrides[(int)currentScene];
                if (sceneTrack > 0) overrideTrackId = sceneTrack;
            }

            float boostMult = duckVolScale < 0.999f ? 1f : (settings.VanillaVolumeBoostPercent / 100f);
            if (overrideTrackId > 0 || duckVolScale < 0.999f || boostMult > 1.001f)
            {
                TerrariaBgmBridge.SetState(overrideTrackId, duckVolScale, boostMult);
            }
            else
            {
                TerrariaBgmBridge.Release();
            }

            UpdateDisplaySnapshot(ls, overrideTrackId);
            UpdateSpectrumAndAccent();
        }

        private void UpdateDisplaySnapshot(LocalPlaybackSnapshot ls, int activeTerrariaId)
        {
            dispIsLocal = false;
            dispTrackId = 0;
            dispTerrariaIconItem = 0;
            dispLyrics = LrcDocument.Empty;

            if (settings.SourceMode == MusicSourceMode.LocalLibrary && ls.HasTrack)
            {
                dispIsLocal = true;
                dispTitle = string.IsNullOrEmpty(ls.Title) ? "本地曲目" : ls.Title;
                dispArtist = ls.Artist;
                dispSource = "本地音乐";
                dispPlaying = ls.IsPlaying;
                dispPosSec = ls.PositionSeconds;
                dispDurSec = ls.DurationSeconds;
                dispLyrics = ls.Lyrics ?? LrcDocument.Empty;
                EnsureCoverFromFile(ls.CoverPath);
                if (!settings.DynamicCoverColor) targetAccent = UiTheme.TopAccent;
                return;
            }

            int showId = activeTerrariaId > 0 ? activeTerrariaId : (Main.curMusic > 0 ? Main.curMusic : settings.SelectedTerrariaTrackId);
            TerrariaMusicTrack tr = TerrariaMusicCatalog.FindById(showId);
            if (tr != null)
            {
                dispTrackId = tr.MusicId;
                dispTitle = tr.NameZh;
                dispArtist = tr.NameEn;
                dispSource = settings.TerrariaJukeboxActive ? "泰拉点播" : "泰拉原声";
                dispPlaying = true;
                dispPosSec = 0.0;
                dispDurSec = 0.0;
                dispTerrariaIconItem = tr.IconItemId;
                targetAccent = settings.DynamicCoverColor ? new Color(tr.AccentR, tr.AccentG, tr.AccentB) : UiTheme.TopAccent;
                if (loadedCoverKey.Length > 0) DisposeCoverTexture();
            }
            else
            {
                dispTitle = "未在播放";
                dispArtist = "点播泰拉曲库或播放本地音乐";
                dispSource = "随身音乐台";
                dispPlaying = false;
                dispPosSec = 0.0;
                dispDurSec = 0.0;
                targetAccent = UiTheme.TopAccent;
                if (loadedCoverKey.Length > 0) DisposeCoverTexture();
            }
        }

        private void UpdateSpectrumAndAccent()
        {
            currentAccent = Color.Lerp(currentAccent, targetAccent, 0.08f);

            float rawPeak = (settings.ShowSpectrum && dispPlaying && (settings.IslandVisible || panelVisible))
                ? peakMeter.SamplePeak()
                : 0f;
            if (rawPeak < 0.005f && dispPlaying && (dispIsLocal || dispTrackId > 0))
            {
                // Subtle rhythmic pulse fallback when audio meter is muted or unavailable
                double t = uiClock.ElapsedMilliseconds * 0.004;
                rawPeak = 0.25f + 0.18f * (float)Math.Abs(Math.Sin(t)) + 0.10f * (float)Math.Abs(Math.Cos(t * 2.3));
            }
            smoothedPeak += (rawPeak - smoothedPeak) * (rawPeak > smoothedPeak ? 0.45f : 0.18f);

            double timeSec = uiClock.ElapsedMilliseconds * 0.001;
            for (int i = 0; i < SpectrumBands; i++)
            {
                float wave = 0.45f + 0.55f * (float)Math.Abs(Math.Sin(timeSec * (3.2 + i * 0.48) + i * 0.72));
                float target = dispPlaying ? Math.Min(1f, smoothedPeak * 1.45f * wave * bandWeights[i]) : 0f;
                bandLevels[i] += (target - bandLevels[i]) * (target > bandLevels[i] ? 0.50f : 0.16f);
                if (bandLevels[i] > bandPeaks[i]) bandPeaks[i] = bandLevels[i];
                else bandPeaks[i] = Math.Max(0f, bandPeaks[i] - 0.015f);
            }
        }

        private void EnsureCoverFromFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                if (loadedCoverKey.Length > 0) DisposeCoverTexture();
                return;
            }
            string key = "file:" + path;
            if (key == loadedCoverKey && coverTexture != null && !coverTexture.IsDisposed) return;

            DisposeCoverTexture();
            loadedCoverKey = key;
            GraphicsDevice gd = Main.graphics != null ? Main.graphics.GraphicsDevice : null;
            if (gd == null) return;
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    coverTexture = Texture2D.FromStream(gd, fs);
                }
                if (settings.DynamicCoverColor) ExtractDominantColor(coverTexture);
            }
            catch
            {
                coverTexture = null;
                targetAccent = UiTheme.TopAccent;
            }
        }

        private void ExtractDominantColor(Texture2D tex)
        {
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;
            try
            {
                int total = tex.Width * tex.Height;
                if (total <= 0) return;
                Color[] data = new Color[total];
                tex.GetData(data);

                int stepX = Math.Max(1, tex.Width / 16);
                int stepY = Math.Max(1, tex.Height / 16);
                float bestScore = -1f;
                Color bestCol = UiTheme.TopAccent;

                int count = 0;
                for (int y = 0; y < tex.Height && count < colorSampleScratch.Length; y += stepY)
                {
                    for (int x = 0; x < tex.Width && count < colorSampleScratch.Length; x += stepX)
                    {
                        Color c = data[y * tex.Width + x];
                        if (c.A < 180) continue;
                        colorSampleScratch[count++] = c;
                        int max = Math.Max(c.R, Math.Max(c.G, c.B));
                        int min = Math.Min(c.R, Math.Min(c.G, c.B));
                        float lum = (max + min) / 510f;
                        float sat = max > 0 ? (max - min) / (float)max : 0f;
                        // Favor vivid, readable mid-bright hues for glass accents & lyrics
                        float score = sat * (1f - Math.Abs(lum - 0.56f) * 1.4f);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestCol = c;
                        }
                    }
                }

                if (bestScore > 0.08f)
                {
                    // Gently lift dark colors so borders & lyrics remain legible over dark night skies
                    int r = Math.Min(255, Math.Max(95, (int)(bestCol.R * 1.15f)));
                    int g = Math.Min(255, Math.Max(95, (int)(bestCol.G * 1.15f)));
                    int b = Math.Min(255, Math.Max(95, (int)(bestCol.B * 1.15f)));
                    targetAccent = new Color(r, g, b);
                }
                else
                {
                    targetAccent = UiTheme.TopAccent;
                }
            }
            catch
            {
                targetAccent = UiTheme.TopAccent;
            }
        }

        private static MusicSceneSlot DetectCurrentScene(Player player, out bool bossActive)
        {
            bossActive = false;
            if (Main.npc != null)
            {
                int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
                for (int i = 0; i < limit; i++)
                {
                    NPC n = Main.npc[i];
                    if (n != null && n.active && n.boss)
                    {
                        bossActive = true;
                        return MusicSceneSlot.BossFight;
                    }
                }
            }
            if (Main.raining || Main.bloodMoon || Main.eclipse || Main.pumpkinMoon || Main.snowMoon || Main.invasionType > 0)
            {
                return MusicSceneSlot.RainEvent;
            }
            if (player != null && player.townNPCs >= 2f)
            {
                return MusicSceneSlot.TownBase;
            }
            if (player != null && Main.worldSurface > 0.0 && (player.Center.Y / 16f) > Main.worldSurface + 6.0)
            {
                return MusicSceneSlot.Underground;
            }
            return MusicSceneSlot.Overworld;
        }

        private void EnsurePanelBounds()
        {
            float sw = Math.Max(PanelW + ScreenMargin * 2f, Main.screenWidth);
            float sh = Math.Max(PanelH + ScreenMargin * 2f, Main.screenHeight);
            if (panelX < 0f || panelY < 0f)
            {
                panelX = (float)Math.Round((sw - PanelW) * 0.5f);
                panelY = (float)Math.Round((sh - PanelH) * 0.5f);
            }
            if (panelX < ScreenMargin) panelX = ScreenMargin;
            if (panelY < ScreenMargin) panelY = ScreenMargin;
            if (panelX + PanelW > sw - ScreenMargin) panelX = sw - ScreenMargin - PanelW;
            if (panelY + PanelH > sh - ScreenMargin) panelY = sh - ScreenMargin - PanelH;
            panelBounds = new F5Rect(panelX, panelY, PanelW, PanelH);
            panelHeaderBounds = new F5Rect(panelX, panelY, PanelW - 36f, HeaderH);
        }

        private void EnsureIslandBounds()
        {
            float sw = Math.Max(IslandW + ScreenMargin * 2f, Main.screenWidth);
            float sh = Math.Max(IslandH + ScreenMargin * 2f, Main.screenHeight);
            if (settings.IslandX < 0f || settings.IslandY < 0f)
            {
                settings.IslandX = (float)Math.Round((sw - IslandW) * 0.5f);
                settings.IslandY = 12f;
            }
            if (settings.IslandX < ScreenMargin) settings.IslandX = ScreenMargin;
            if (settings.IslandY < ScreenMargin) settings.IslandY = ScreenMargin;
            if (settings.IslandX + IslandW > sw - ScreenMargin) settings.IslandX = sw - ScreenMargin - IslandW;
            if (settings.IslandY + IslandH > sh - ScreenMargin) settings.IslandY = sh - ScreenMargin - IslandH;
            islandBounds = new F5Rect(settings.IslandX, settings.IslandY, IslandW, IslandH);
        }

        internal void UpdateInteraction(bool canInteract)
        {
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;

            if (!panelVisible && !settings.IslandVisible) return;
            if (!canInteract)
            {
                MouseState blockedMouse = PlayerInput.MouseInfo;
                prevLeftDown = blockedMouse.LeftButton == ButtonState.Pressed;
                prevRightDown = blockedMouse.RightButton == ButtonState.Pressed;
                prevMidDown = blockedMouse.MiddleButton == ButtonState.Pressed;
                draggingPanel = false;
                draggingIsland = false;
                draggingLocalVol = false;
                draggingDuckVol = false;
                draggingBoostVol = false;
                draggingLyricScale = false;
                draggingSeek = false;
                leftTail = false;
                return;
            }

            MouseState mouse = PlayerInput.MouseInfo;
            Vector2 raw = new Vector2(mouse.X * PlayerInput.RawMouseScale.X, mouse.Y * PlayerInput.RawMouseScale.Y);
            Vector2 uiPos = Vector2.Transform(raw, Matrix.Invert(Main.UIScaleMatrix));
            lastMouseUiX = uiPos.X;
            lastMouseUiY = uiPos.Y;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool midDown = mouse.MiddleButton == ButtonState.Pressed;
            bool leftJust = leftDown && !prevLeftDown;
            bool rightJust = rightDown && !prevRightDown;
            bool midJust = midDown && !prevMidDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;
            prevMidDown = midDown;

            if (panelVisible)
            {
                EnsurePanelBounds();
                KeyboardState kb = Keyboard.GetState();
                bool escDown = kb.IsKeyDown(Keys.Escape);
                bool escJust = escDown && !prevEscDown;
                prevEscDown = escDown;

                bool spaceDown = kb.IsKeyDown(Keys.Space);
                bool spaceJust = spaceDown && !prevSpaceDown;
                prevSpaceDown = spaceDown;

                if (escJust)
                {
                    ClosePanel();
                    ConsumeLeft = true;
                    ConsumeRight = true;
                    return;
                }
                if (spaceJust) TogglePlayPause();

                bool inside = panelBounds.Contains(uiPos.X, uiPos.Y);
                if (inside || draggingPanel || draggingLocalVol || draggingDuckVol || draggingSeek || leftTail)
                {
                    OwnsPointer = true;
                }

                if (draggingPanel)
                {
                    ConsumeLeft = true;
                    if (leftDown)
                    {
                        panelX = uiPos.X - dragOffset.X;
                        panelY = uiPos.Y - dragOffset.Y;
                        EnsurePanelBounds();
                    }
                    else draggingPanel = false;
                    return;
                }
                if (draggingLocalVol)
                {
                    ConsumeLeft = true;
                    if (leftDown)
                    {
                        int v = LerpSlider(localVolSliderRect, uiPos.X, 0, 100);
                        if (IsControllingLocalVolume())
                        {
                            settings.LocalVolumePercent = v;
                            localLib.SetVolumePercent(v);
                        }
                        else
                        {
                            Main.musicVolume = v / 100f;
                        }
                    }
                    else
                    {
                        draggingLocalVol = false;
                        if (IsControllingLocalVolume()) SaveSettings();
                    }
                    return;
                }
                if (draggingDuckVol)
                {
                    ConsumeLeft = true;
                    if (leftDown)
                    {
                        settings.DuckRemainingPercent = LerpSlider(duckVolSliderRect, uiPos.X, 0, 50);
                    }
                    else { draggingDuckVol = false; SaveSettings(); }
                    return;
                }
                if (draggingBoostVol)
                {
                    ConsumeLeft = true;
                    if (leftDown)
                    {
                        settings.VanillaVolumeBoostPercent = LerpSlider(vanillaBoostSliderRect, uiPos.X, 100, 200);
                    }
                    else { draggingBoostVol = false; SaveSettings(); }
                    return;
                }
                if (draggingLyricScale)
                {
                    ConsumeLeft = true;
                    if (leftDown)
                    {
                        settings.LyricScalePercent = LerpSlider(lyricScaleSliderRect, uiPos.X, 60, 160);
                    }
                    else { draggingLyricScale = false; SaveSettings(); }
                    return;
                }
                if (draggingSeek)
                {
                    ConsumeLeft = true;
                    if (!leftDown)
                    {
                        draggingSeek = false;
                        if (dispIsLocal && dispDurSec > 0.5)
                        {
                            float frac = Math.Max(0f, Math.Min(1f, (uiPos.X - seekBarRect.X) / Math.Max(1f, seekBarRect.Width)));
                            localLib.SeekSeconds(frac * dispDurSec);
                        }
                    }
                    return;
                }
                if (leftTail)
                {
                    ConsumeLeft = true;
                    if (!leftDown) leftTail = false;
                    return;
                }
                if (!inside) return;

                ConsumeLeft = leftDown || leftJust;
                ConsumeRight = rightDown || rightJust;

                int wheel = PlayerInput.ScrollWheelDeltaForUI;
                if (wheel != 0)
                {
                    ConsumeWheel = true;
                    int delta = wheel > 0 ? -2 : 2;
                    if (activeTab == RightTab.Terraria)
                    {
                        int maxS = Math.Max(0, filteredTracks.Count - TerrariaVisibleRows);
                        terrariaScroll = Math.Max(0, Math.Min(maxS, terrariaScroll + delta));
                    }
                    else if (activeTab == RightTab.Local)
                    {
                        int maxS = Math.Max(0, localLib.Tracks.Count - LocalVisibleRows);
                        localScroll = Math.Max(0, Math.Min(maxS, localScroll + delta));
                    }
                }

                if (leftJust)
                {
                    leftTail = true;
                    for (int i = panelHits.Count - 1; i >= 0; i--)
                    {
                        if (panelHits[i].Rect.Contains(uiPos.X, uiPos.Y))
                        {
                            HandleHit(panelHits[i]);
                            return;
                        }
                    }
                    if (dispIsLocal && dispDurSec > 0.5 && new F5Rect(seekBarRect.X, seekBarRect.Y - 4f, seekBarRect.Width, seekBarRect.Height + 8f).Contains(uiPos.X, uiPos.Y))
                    {
                        draggingSeek = true;
                        leftTail = false;
                        return;
                    }
                    if (localVolSliderRect.Width > 0 && new F5Rect(localVolSliderRect.X - 4f, localVolSliderRect.Y - 4f, localVolSliderRect.Width + 8f, localVolSliderRect.Height + 8f).Contains(uiPos.X, uiPos.Y))
                    {
                        draggingLocalVol = true;
                        leftTail = false;
                        int v = LerpSlider(localVolSliderRect, uiPos.X, 0, 100);
                        if (IsControllingLocalVolume())
                        {
                            settings.LocalVolumePercent = v;
                            localLib.SetVolumePercent(v);
                        }
                        else
                        {
                            Main.musicVolume = v / 100f;
                        }
                        return;
                    }
                    if (activeTab == RightTab.Appearance && duckVolSliderRect.Width > 0 && new F5Rect(duckVolSliderRect.X - 4f, duckVolSliderRect.Y - 4f, duckVolSliderRect.Width + 8f, duckVolSliderRect.Height + 8f).Contains(uiPos.X, uiPos.Y))
                    {
                        draggingDuckVol = true;
                        leftTail = false;
                        settings.DuckRemainingPercent = LerpSlider(duckVolSliderRect, uiPos.X, 0, 50);
                        return;
                    }
                    if (activeTab == RightTab.Appearance && vanillaBoostSliderRect.Width > 0 && new F5Rect(vanillaBoostSliderRect.X - 4f, vanillaBoostSliderRect.Y - 4f, vanillaBoostSliderRect.Width + 8f, vanillaBoostSliderRect.Height + 8f).Contains(uiPos.X, uiPos.Y))
                    {
                        draggingBoostVol = true;
                        leftTail = false;
                        settings.VanillaVolumeBoostPercent = LerpSlider(vanillaBoostSliderRect, uiPos.X, 100, 200);
                        return;
                    }
                    if (activeTab == RightTab.Appearance && lyricScaleSliderRect.Width > 0 && new F5Rect(lyricScaleSliderRect.X - 4f, lyricScaleSliderRect.Y - 4f, lyricScaleSliderRect.Width + 8f, lyricScaleSliderRect.Height + 8f).Contains(uiPos.X, uiPos.Y))
                    {
                        draggingLyricScale = true;
                        leftTail = false;
                        settings.LyricScalePercent = LerpSlider(lyricScaleSliderRect, uiPos.X, 60, 160);
                        return;
                    }
                    if (panelHeaderBounds.Contains(uiPos.X, uiPos.Y))
                    {
                        draggingPanel = true;
                        leftTail = false;
                        dragOffset = new Vector2(uiPos.X - panelX, uiPos.Y - panelY);
                    }
                }
                return;
            }

            // Non-modal Dynamic Island capsule interaction
            if (!settings.IslandVisible) return;
            EnsureIslandBounds();
            bool insideIsland = islandBounds.Contains(uiPos.X, uiPos.Y);

            if (insideIsland && rightJust)
            {
                // Right-click capsule toggles Lock/Unlock cursor pass-through
                SetIslandLocked(!settings.IslandLocked);
                OwnsPointer = true;
                ConsumeRight = true;
                return;
            }

            if (settings.IslandLocked)
            {
                draggingIsland = false;
                return;
            }

            if (draggingIsland)
            {
                OwnsPointer = true;
                ConsumeLeft = leftDown;
                if (midDown || leftDown)
                {
                    settings.IslandX = uiPos.X - dragOffset.X;
                    settings.IslandY = uiPos.Y - dragOffset.Y;
                    EnsureIslandBounds();
                }
                else
                {
                    draggingIsland = false;
                    SaveSettings();
                }
                return;
            }

            if (!insideIsland) return;
            OwnsPointer = true;
            ConsumeLeft = leftDown || leftJust;
            ConsumeRight = rightDown || rightJust;

            KeyboardState kbCap = Keyboard.GetState();
            bool altHeld = kbCap.IsKeyDown(Keys.LeftAlt) || kbCap.IsKeyDown(Keys.RightAlt);
            if (midJust || (altHeld && leftJust))
            {
                draggingIsland = true;
                dragOffset = new Vector2(uiPos.X - settings.IslandX, uiPos.Y - settings.IslandY);
                return;
            }

            if (leftJust)
            {
                for (int i = islandHits.Count - 1; i >= 0; i--)
                {
                    if (islandHits[i].Rect.Contains(uiPos.X, uiPos.Y))
                    {
                        HandleHit(islandHits[i]);
                        return;
                    }
                }
                OpenPanel();
            }
        }

        private void HandleHit(HitTarget h)
        {
            switch (h.Kind)
            {
                case HitKind.ClosePanel:
                    ClosePanel();
                    break;
                case HitKind.OpenPanel:
                    OpenPanel();
                    break;
                case HitKind.SourceMode:
                    settings.SourceMode = (MusicSourceMode)h.Arg;
                    if (settings.SourceMode == MusicSourceMode.TerrariaJukebox && settings.SelectedTerrariaTrackId > 0)
                    {
                        settings.TerrariaJukeboxActive = true;
                    }
                    SaveSettings();
                    break;
                case HitKind.TogglePlay:
                    TogglePlayPause();
                    break;
                case HitKind.PrevTrack:
                    StepTrack(-1);
                    break;
                case HitKind.NextTrack:
                    StepTrack(1);
                    break;
                case HitKind.CycleRepeat:
                    settings.RepeatMode = (MusicRepeatMode)(((int)settings.RepeatMode + 1) % 3);
                    SaveSettings();
                    break;
                case HitKind.ToggleFavorite:
                    if (h.Arg > 0)
                    {
                        if (settings.FavoriteTracks.Contains(h.Arg)) settings.FavoriteTracks.Remove(h.Arg);
                        else settings.FavoriteTracks.Add(h.Arg);
                        if (trackCategory == MusicTrackCategory.Favorites) RebuildFilteredTracks();
                        SaveSettings();
                    }
                    break;
                case HitKind.ToggleIslandLock:
                    SetIslandLocked(!settings.IslandLocked);
                    break;
                case HitKind.ToggleIslandVisible:
                    SetIslandVisible(!settings.IslandVisible);
                    break;
                case HitKind.ResetIslandPos:
                    settings.IslandX = -1f;
                    settings.IslandY = -1f;
                    EnsureIslandBounds();
                    SaveSettings();
                    break;
                case HitKind.Tab:
                    activeTab = (RightTab)h.Arg;
                    break;
                case HitKind.TrackCategory:
                    trackCategory = (MusicTrackCategory)h.Arg;
                    terrariaScroll = 0;
                    RebuildFilteredTracks();
                    break;
                case HitKind.PlayTerrariaTrack:
                    settings.SourceMode = MusicSourceMode.TerrariaJukebox;
                    settings.SelectedTerrariaTrackId = h.Arg;
                    settings.TerrariaJukeboxActive = true;
                    localLib.Pause();
                    SaveSettings();
                    break;
                case HitKind.StopTerrariaJukebox:
                    settings.TerrariaJukeboxActive = false;
                    SaveSettings();
                    break;
                case HitKind.RefreshLocal:
                    localLib.Rescan();
                    localScroll = 0;
                    break;
                case HitKind.OpenLocalFolder:
                    localLib.OpenFolderInExplorer();
                    break;
                case HitKind.PlayLocalTrack:
                    settings.SourceMode = MusicSourceMode.LocalLibrary;
                    settings.TerrariaJukeboxActive = false;
                    localLib.PlayIndex(h.Arg);
                    SaveSettings();
                    break;
                case HitKind.SetSceneCurrent:
                    if (h.Arg >= 0 && h.Arg < settings.SceneOverrides.Length && settings.SelectedTerrariaTrackId > 0)
                    {
                        settings.SceneOverrides[h.Arg] = settings.SelectedTerrariaTrackId;
                        SaveSettings();
                    }
                    break;
                case HitKind.ClearScene:
                    if (h.Arg >= 0 && h.Arg < settings.SceneOverrides.Length)
                    {
                        settings.SceneOverrides[h.Arg] = 0;
                        SaveSettings();
                    }
                    break;
                case HitKind.ToggleAutoDuck:
                    settings.AutoDuckVanillaBgm = !settings.AutoDuckVanillaBgm;
                    SaveSettings();
                    break;
                case HitKind.ToggleSpectrum:
                    settings.ShowSpectrum = !settings.ShowSpectrum;
                    SaveSettings();
                    break;
                case HitKind.ToggleDynamicColor:
                    settings.DynamicCoverColor = !settings.DynamicCoverColor;
                    SaveSettings();
                    break;
                case HitKind.ToggleLyricGlow:
                    settings.LyricGlow = !settings.LyricGlow;
                    SaveSettings();
                    break;
                case HitKind.SetLyricStyle:
                    settings.LyricStyle = (MusicLyricStyle)h.Arg;
                    SaveSettings();
                    break;
            }
        }

        private void TogglePlayPause()
        {
            if (settings.SourceMode == MusicSourceMode.LocalLibrary)
            {
                localLib.TogglePlayPause();
            }
            else
            {
                settings.TerrariaJukeboxActive = !settings.TerrariaJukeboxActive;
                SaveSettings();
            }
        }

        private void StepTrack(int dir)
        {
            if (settings.SourceMode == MusicSourceMode.LocalLibrary)
            {
                AdvanceLocalTrack(dir);
            }
            else
            {
                IReadOnlyList<TerrariaMusicTrack> list = filteredTracks.Count > 0 ? (IReadOnlyList<TerrariaMusicTrack>)filteredTracks : TerrariaMusicCatalog.AllTracks;
                if (list.Count == 0) return;
                int curIdx = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].MusicId == settings.SelectedTerrariaTrackId) { curIdx = i; break; }
                }
                int nextIdx = settings.RepeatMode == MusicRepeatMode.Shuffle
                    ? rng.Next(list.Count)
                    : (curIdx + dir + list.Count) % list.Count;
                settings.SelectedTerrariaTrackId = list[nextIdx].MusicId;
                settings.TerrariaJukeboxActive = true;
                SaveSettings();
            }
        }

        private void AdvanceLocalTrack(int dir)
        {
            IList<LocalAudioTrack> list = localLib.Tracks;
            if (list.Count == 0) return;
            int cur = localLib.Current.TrackIndex;
            int next;
            if (settings.RepeatMode == MusicRepeatMode.SingleLoop && cur >= 0 && cur < list.Count) next = cur;
            else if (settings.RepeatMode == MusicRepeatMode.Shuffle) next = rng.Next(list.Count);
            else next = (cur + dir + list.Count) % list.Count;
            localLib.PlayIndex(next);
        }

        private bool IsControllingLocalVolume()
        {
            return settings.SourceMode == MusicSourceMode.LocalLibrary;
        }

        private static int LerpSlider(F5Rect rect, float uiX, int min, int max)
        {
            float frac = (uiX - rect.X) / Math.Max(1f, rect.Width);
            if (frac < 0f) frac = 0f;
            if (frac > 1f) frac = 1f;
            return (int)Math.Round(min + (max - min) * frac);
        }

        // World-space floating lyrics (Muonium-inspired) drawn cleanly above the local character.
        internal void DrawWorldLyrics()
        {
            if (settings.LyricStyle != MusicLyricStyle.WorldFloat || !dispPlaying || !dispLyrics.HasLyrics) return;
            if (!WorldPresentation.CanDraw || Main.spriteBatch == null) return;

            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Player p = Main.LocalPlayer;
            if (font == null || p == null || !p.active) return;

            int idx = dispLyrics.FindLineIndex(dispPosSec);
            if (idx < 0) return;
            LrcLine line = dispLyrics.Lines[idx];
            if (string.IsNullOrEmpty(line.Text)) return;

            float grav = p.gravDir == -1f ? -1f : 1f;
            float mult = settings.LyricScalePercent / 100f;
            float alpha = bossActiveCached ? 0.35f : 0.88f;
            float floatBob = (float)Math.Sin(uiClock.ElapsedMilliseconds * 0.0022) * 4f;
            float wx = p.Center.X;
            float wy = p.Center.Y - (74f + 10f * mult) + floatBob;
            float sx = wx - Main.screenPosition.X;
            float sy = grav == -1f ? (Main.screenHeight - (wy - Main.screenPosition.Y)) : (wy - Main.screenPosition.Y);

            float sc = 0.72f * mult;
            Vector2 sz = font.MeasureString(line.Text) * sc;
            float dx = sx - sz.X * 0.5f;
            float dy = sy - sz.Y * 0.5f;

            if (settings.LyricGlow)
            {
                Main.spriteBatch.DrawString(font, line.Text, new Vector2(dx - 1f, dy), currentAccent * (alpha * 0.32f), 0f, Vector2.Zero, sc, SpriteEffects.None, 0f);
                Main.spriteBatch.DrawString(font, line.Text, new Vector2(dx + 1f, dy), currentAccent * (alpha * 0.32f), 0f, Vector2.Zero, sc, SpriteEffects.None, 0f);
            }
            Utils.DrawBorderStringFourWay(Main.spriteBatch, font, line.Text, dx, dy, Color.Lerp(Color.White, currentAccent, 0.45f) * alpha, Color.Black * (alpha * 0.7f), Vector2.Zero, sc);
            if (!string.IsNullOrEmpty(line.Translation))
            {
                float tsc = 0.54f * mult;
                Vector2 tsz = font.MeasureString(line.Translation) * tsc;
                Utils.DrawBorderStringFourWay(Main.spriteBatch, font, line.Translation, sx - tsz.X * 0.5f, dy + sz.Y + 2f, Color.White * (alpha * 0.85f), Color.Black * (alpha * 0.65f), Vector2.Zero, tsc);
            }
        }

        // Non-modal overlay: Dynamic Island capsule + TopBar synced karaoke lyrics.
        internal void DrawOverlayUi(SpriteBatch batch)
        {
            if (batch == null || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || font == null) return;

            if (settings.IslandVisible && !panelVisible)
            {
                DrawDynamicIsland(batch, pixel, font);
            }

            if (settings.LyricStyle == MusicLyricStyle.TopBar && dispPlaying && dispLyrics.HasLyrics)
            {
                DrawTopBarLyrics(batch, pixel, font);
            }
        }

        private void DrawDynamicIsland(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font)
        {
            EnsureIslandBounds();
            islandHits.Clear();

            Color bd = currentAccent * (settings.IslandLocked ? 0.55f : 0.90f);
            UiTheme.DrawGlassPanel(batch, pixel, islandBounds, UiTheme.WinBg * 0.94f, bd, topAccent: false, chamfered: true);
            // Thin glowing top accent line using extracted cover color
            UiTheme.Fill(batch, pixel, islandBounds.X + 8f, islandBounds.Y + 1f, islandBounds.Width - 16f, 2f, currentAccent * 0.85f);

            // 42x42 cover art slot
            var covRect = new F5Rect(islandBounds.X + 8f, islandBounds.Y + 8f, 42f, 42f);
            DrawCoverArt(batch, pixel, covRect);

            // Text zone
            float tx = covRect.Right + 8f;
            float rightReserve = settings.IslandLocked ? 28f : 96f;
            float maxTextW = Math.Max(40f, islandBounds.Right - tx - rightReserve);

            string titleShow = ClipTextToWidth(font, dispTitle, 0.56f, maxTextW);
            DrawText(batch, font, titleShow, tx, islandBounds.Y + 9f, Color.White, 0.56f);

            string sub = settings.IslandLocked ? "已锁定 · 右键解锁" : (dispSource + " · " + (string.IsNullOrEmpty(dispArtist) ? "" : dispArtist));
            string subShow = ClipTextToWidth(font, sub, 0.44f, maxTextW);
            DrawText(batch, font, subShow, tx, islandBounds.Y + 26f, settings.IslandLocked ? UiTheme.Gold : Color.Lerp(UiTheme.TextMuted, currentAccent, 0.25f), 0.44f);

            // Bottom live 16-band spectrum glow behind progress bar
            if (settings.ShowSpectrum)
            {
                float specX = tx;
                float specW = Math.Max(48f, islandBounds.Right - tx - 10f);
                float barStep = specW / SpectrumBands;
                for (int i = 0; i < SpectrumBands; i++)
                {
                    float h = 1f + bandLevels[i] * 11f;
                    UiTheme.Fill(batch, pixel, specX + i * barStep, islandBounds.Bottom - 5f - h, Math.Max(2f, barStep - 2f), h, currentAccent * (0.28f + bandLevels[i] * 0.50f));
                }
            }

            // Progress bar
            float progW = islandBounds.Width - 16f;
            float progFrac = (dispDurSec > 0.5) ? Math.Max(0f, Math.Min(1f, (float)(dispPosSec / dispDurSec))) : 0f;
            UiTheme.Fill(batch, pixel, islandBounds.X + 8f, islandBounds.Bottom - 3f, progW, 2f, Color.White * 0.14f);
            if (progFrac > 0.005f)
            {
                UiTheme.Fill(batch, pixel, islandBounds.X + 8f, islandBounds.Bottom - 3f, progW * progFrac, 2f, currentAccent);
            }

            if (settings.IslandLocked)
            {
                DrawText(batch, font, "锁", islandBounds.Right - 22f, islandBounds.Y + 18f, UiTheme.Gold, 0.54f);
                return;
            }

            // Mini transport controls
            float by = islandBounds.Y + 17f;
            float bx = islandBounds.Right - 92f;
            DrawMiniBtn(batch, pixel, font, islandHits, new F5Rect(bx, by, 20f, 20f), "⏮", false, HitKind.PrevTrack, 0);
            DrawMiniBtn(batch, pixel, font, islandHits, new F5Rect(bx + 22f, by, 20f, 20f), dispPlaying ? "⏸" : "▶", dispPlaying, HitKind.TogglePlay, 0);
            DrawMiniBtn(batch, pixel, font, islandHits, new F5Rect(bx + 44f, by, 20f, 20f), "⏭", false, HitKind.NextTrack, 0);
            DrawMiniBtn(batch, pixel, font, islandHits, new F5Rect(bx + 66f, by, 20f, 20f), "≡", false, HitKind.OpenPanel, 0);
        }

        private void DrawTopBarLyrics(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font)
        {
            int idx = dispLyrics.FindLineIndex(dispPosSec);
            if (idx < 0) return;
            LrcLine line = dispLyrics.Lines[idx];
            if (string.IsNullOrEmpty(line.Text)) return;

            float prog = dispLyrics.GetLineProgress(idx, dispPosSec);
            float mult = settings.LyricScalePercent / 100f;
            float sc = 0.72f * mult;
            float tsc = 0.54f * mult;
            Vector2 sz = font.MeasureString(line.Text) * sc;
            float x = (Main.screenWidth - sz.X) * 0.5f;
            float y = settings.IslandVisible ? 80f : 26f;

            if (settings.LyricGlow)
            {
                float boxH = sz.Y + (string.IsNullOrEmpty(line.Translation) ? 6f : (font.MeasureString(line.Translation).Y * tsc + 8f));
                UiTheme.Fill(batch, pixel, x - 12f, y - 3f, sz.X + 24f, boxH, UiTheme.WinBg * 0.52f);
            }

            // Base un-swept lyric
            Utils.DrawBorderStringFourWay(batch, font, line.Text, x, y, Color.White * 0.55f, Color.Black * 0.75f, Vector2.Zero, sc);
            // Smooth karaoke progress highlight approximation (split at character index)
            int litChars = Math.Max(0, Math.Min(line.Text.Length, (int)Math.Ceiling(line.Text.Length * prog)));
            if (litChars > 0)
            {
                string lit = line.Text.Substring(0, litChars);
                Color glowCol = Color.Lerp(currentAccent, Color.White, 0.25f);
                if (settings.LyricGlow)
                {
                    batch.DrawString(font, lit, new Vector2(x + 1f, y), currentAccent * 0.35f, 0f, Vector2.Zero, sc, SpriteEffects.None, 0f);
                }
                Utils.DrawBorderStringFourWay(batch, font, lit, x, y, glowCol, Color.Black * 0.85f, Vector2.Zero, sc);
            }

            if (!string.IsNullOrEmpty(line.Translation))
            {
                Vector2 tsz = font.MeasureString(line.Translation) * tsc;
                DrawText(batch, font, line.Translation, (Main.screenWidth - tsz.X) * 0.5f, y + sz.Y + 2f, Color.White * 0.78f, tsc);
            }
        }

        // Expanded modal player window.
        internal void DrawModalUi(SpriteBatch batch)
        {
            if (!panelVisible || batch == null || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || font == null) return;

            EnsurePanelBounds();
            panelHits.Clear();

            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, currentAccent * 0.85f, topAccent: true, chamfered: true);
            DrawText(batch, font, "随身音乐台 · Muonium 风格", panelX + 12f, panelY + 6f, UiTheme.TitleText, 0.68f);

            // Top source mode pills
            float mx = panelX + 216f;
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(mx, panelY + 5f, 92f, 19f), "泰拉全曲库", settings.SourceMode == MusicSourceMode.TerrariaJukebox, HitKind.SourceMode, (int)MusicSourceMode.TerrariaJukebox);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(mx + 98f, panelY + 5f, 84f, 19f), "本地音乐", settings.SourceMode == MusicSourceMode.LocalLibrary, HitKind.SourceMode, (int)MusicSourceMode.LocalLibrary);

            DrawBtn(batch, pixel, font, panelHits, new F5Rect(panelX + PanelW - 28f, panelY + 5f, 20f, 19f), "×", false, HitKind.ClosePanel, 0, danger: true);

            // Left Now-Playing Showcase
            var leftRect = new F5Rect(panelX + 12f, panelY + 38f, 224f, PanelH - 50f);
            UiTheme.DrawGlassPanel(batch, pixel, leftRect, UiTheme.PaneBg, UiTheme.PaneBorder, topAccent: false, chamfered: true);

            var bigCov = new F5Rect(leftRect.X + 40f, leftRect.Y + 18f, 144f, 144f);
            DrawCoverArt(batch, pixel, bigCov);

            string tShow = ClipTextToWidth(font, dispTitle, 0.66f, leftRect.Width - 20f);
            Vector2 tSz = font.MeasureString(tShow) * 0.66f;
            DrawText(batch, font, tShow, leftRect.X + (leftRect.Width - tSz.X) * 0.5f, bigCov.Bottom + 14f, Color.White, 0.66f);

            string aShow = ClipTextToWidth(font, dispArtist, 0.50f, leftRect.Width - 20f);
            Vector2 aSz = font.MeasureString(aShow) * 0.50f;
            DrawText(batch, font, aShow, leftRect.X + (leftRect.Width - aSz.X) * 0.5f, bigCov.Bottom + 36f, currentAccent, 0.50f);

            string srcBadge = "[" + dispSource + "]";
            Vector2 sSz = font.MeasureString(srcBadge) * 0.46f;
            DrawText(batch, font, srcBadge, leftRect.X + (leftRect.Width - sSz.X) * 0.5f, bigCov.Bottom + 54f, UiTheme.TextMuted, 0.46f);

            // Spectrum visualizer inside showcase
            float specTop = bigCov.Bottom + 78f;
            if (settings.ShowSpectrum)
            {
                float sw = leftRect.Width - 28f;
                float sx0 = leftRect.X + 14f;
                float step = sw / SpectrumBands;
                for (int i = 0; i < SpectrumBands; i++)
                {
                    float bh = 2f + bandLevels[i] * 34f;
                    UiTheme.Fill(batch, pixel, sx0 + i * step, specTop + 36f - bh, Math.Max(3f, step - 3f), bh, currentAccent * (0.45f + bandLevels[i] * 0.55f));
                    float py = specTop + 36f - (2f + bandPeaks[i] * 34f) - 2f;
                    UiTheme.Fill(batch, pixel, sx0 + i * step, py, Math.Max(3f, step - 3f), 2f, Color.White * 0.72f);
                }
            }

            // Seek bar (with live drag preview for local playback)
            float seekY = specTop + 48f;
            seekBarRect = new F5Rect(leftRect.X + 14f, seekY, leftRect.Width - 28f, 6f);
            UiTheme.Fill(batch, pixel, seekBarRect.X, seekBarRect.Y, seekBarRect.Width, seekBarRect.Height, Color.White * 0.14f);
            float pf = (dispDurSec > 0.5) ? Math.Max(0f, Math.Min(1f, (float)(dispPosSec / dispDurSec))) : 0f;
            double showPosSec = dispPosSec;
            if (draggingSeek && dispIsLocal && dispDurSec > 0.5)
            {
                pf = Math.Max(0f, Math.Min(1f, (lastMouseUiX - seekBarRect.X) / Math.Max(1f, seekBarRect.Width)));
                showPosSec = pf * dispDurSec;
            }
            UiTheme.Fill(batch, pixel, seekBarRect.X, seekBarRect.Y, seekBarRect.Width * pf, seekBarRect.Height, currentAccent);
            string posStr = FormatMmSs(showPosSec);
            string durStr = dispDurSec > 0.5 ? FormatMmSs(dispDurSec) : "--:--";
            DrawText(batch, font, posStr, seekBarRect.X, seekBarRect.Bottom + 4f, UiTheme.TextMuted, 0.46f);
            float dW = font.MeasureString(durStr).X * 0.46f;
            DrawText(batch, font, durStr, seekBarRect.Right - dW, seekBarRect.Bottom + 4f, UiTheme.TextMuted, 0.46f);

            // Transport row
            float trY = seekBarRect.Bottom + 24f;
            string repTxt = settings.RepeatMode == MusicRepeatMode.SingleLoop ? "单曲" : (settings.RepeatMode == MusicRepeatMode.Shuffle ? "随机" : "列表");
            bool isFav = dispTrackId > 0 && settings.FavoriteTracks.Contains(dispTrackId);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(leftRect.X + 12f, trY, 38f, 28f), repTxt, false, HitKind.CycleRepeat, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(leftRect.X + 54f, trY, 34f, 28f), "⏮", false, HitKind.PrevTrack, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(leftRect.X + 92f, trY, 40f, 28f), dispPlaying ? "⏸" : "▶", dispPlaying, HitKind.TogglePlay, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(leftRect.X + 136f, trY, 34f, 28f), "⏭", false, HitKind.NextTrack, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(leftRect.X + 174f, trY, 38f, 28f), isFav ? "★" : "☆", isFav, HitKind.ToggleFavorite, dispTrackId);

            // Context-aware volume slider (local MP3 volume in LocalLibrary mode, Terraria music volume otherwise)
            float lvY = trY + 42f;
            if (IsControllingLocalVolume())
            {
                DrawText(batch, font, "本地音量 " + settings.LocalVolumePercent.ToString(CultureInfo.InvariantCulture) + "%", leftRect.X + 14f, lvY, UiTheme.TextMuted, 0.48f);
                localVolSliderRect = new F5Rect(leftRect.X + 14f, lvY + 16f, leftRect.Width - 28f, 14f);
                UiTheme.DrawSlider(batch, pixel, localVolSliderRect, settings.LocalVolumePercent / 100f, true);
            }
            else
            {
                int gameVolPct = (int)Math.Round(Math.Max(0f, Math.Min(1f, Main.musicVolume)) * 100f);
                DrawText(batch, font, "原版音乐音量 " + gameVolPct.ToString(CultureInfo.InvariantCulture) + "%", leftRect.X + 14f, lvY, UiTheme.TextMuted, 0.48f);
                localVolSliderRect = new F5Rect(leftRect.X + 14f, lvY + 16f, leftRect.Width - 28f, 14f);
                UiTheme.DrawSlider(batch, pixel, localVolSliderRect, gameVolPct / 100f, true);
            }

            // Right tabs area
            var rightRect = new F5Rect(leftRect.Right + 10f, panelY + 38f, PanelW - 258f, PanelH - 50f);
            UiTheme.DrawGlassPanel(batch, pixel, rightRect, UiTheme.PaneBg, UiTheme.PaneBorder, topAccent: false, chamfered: true);

            float tabW = (rightRect.Width - 28f) / 4f;
            float rx = rightRect.X + 8f;
            float ry = rightRect.Y + 8f;
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(rx, ry, tabW, 24f), "泰拉曲库", activeTab == RightTab.Terraria, HitKind.Tab, (int)RightTab.Terraria);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(rx + (tabW + 4f), ry, tabW, 24f), "本地与歌词", activeTab == RightTab.Local, HitKind.Tab, (int)RightTab.Local);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(rx + (tabW + 4f) * 2f, ry, tabW, 24f), "场景替换", activeTab == RightTab.Scenes, HitKind.Tab, (int)RightTab.Scenes);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(rx + (tabW + 4f) * 3f, ry, tabW, 24f), "外观与联动", activeTab == RightTab.Appearance, HitKind.Tab, (int)RightTab.Appearance);
            ry += 32f;

            switch (activeTab)
            {
                case RightTab.Terraria: DrawTerrariaTab(batch, pixel, font, rx, ry, rightRect.Width - 16f, rightRect.Bottom - 8f); break;
                case RightTab.Local: DrawLocalTab(batch, pixel, font, rx, ry, rightRect.Width - 16f, rightRect.Bottom - 8f); break;
                case RightTab.Scenes: DrawScenesTab(batch, pixel, font, rx, ry, rightRect.Width - 16f); break;
                case RightTab.Appearance: DrawAppearanceTab(batch, pixel, font, rx, ry, rightRect.Width - 16f); break;
            }
        }

        private void DrawTerrariaTab(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float x, float y, float w, float bottom)
        {
            float cw = (w - 20f) / 6f;
            for (int c = 0; c < 6; c++)
            {
                MusicTrackCategory cat = (MusicTrackCategory)c;
                DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + c * (cw + 4f), y, cw, 22f), TerrariaMusicCatalog.GetCategoryName(cat), trackCategory == cat, HitKind.TrackCategory, c);
            }
            y += 28f;

            float listBottom = bottom - 30f;
            float rowH = 30f;
            int visRows = Math.Min(TerrariaVisibleRows, Math.Max(1, (int)((listBottom - y) / rowH)));
            for (int r = 0; r < visRows; r++)
            {
                int idx = terrariaScroll + r;
                if (idx >= filteredTracks.Count) break;
                TerrariaMusicTrack tr = filteredTracks[idx];
                var rowRect = new F5Rect(x, y + r * rowH, w, rowH - 2f);
                bool active = settings.TerrariaJukeboxActive && settings.SelectedTerrariaTrackId == tr.MusicId;
                bool hover = rowRect.Contains(lastMouseUiX, lastMouseUiY);
                UiTheme.DrawGlassPanel(batch, pixel, rowRect, active ? UiTheme.NavActiveBg : (hover ? UiTheme.RowHoverBg : UiTheme.RowBg), active ? currentAccent : UiTheme.RowBorder, false, false);

                Color trCol = new Color(tr.AccentR, tr.AccentG, tr.AccentB);
                UiTheme.Fill(batch, pixel, rowRect.X + 2f, rowRect.Y + 4f, 3f, rowRect.Height - 8f, trCol);
                DrawItemIcon(batch, tr.IconItemId, new F5Rect(rowRect.X + 8f, rowRect.Y + 3f, 22f, 22f));

                DrawText(batch, font, tr.NameZh, rowRect.X + 36f, rowRect.Y + 5f, active ? trCol : Color.White, 0.52f);
                string tag = "#" + tr.MusicId.ToString(CultureInfo.InvariantCulture) + " · " + tr.NameEn;
                DrawText(batch, font, tag, rowRect.X + 185f, rowRect.Y + 6f, UiTheme.TextMuted, 0.44f);

                bool fav = settings.FavoriteTracks.Contains(tr.MusicId);
                DrawBtn(batch, pixel, font, panelHits, new F5Rect(rowRect.Right - 28f, rowRect.Y + 3f, 24f, 22f), fav ? "★" : "☆", fav, HitKind.ToggleFavorite, tr.MusicId);
                panelHits.Add(new HitTarget { Rect = new F5Rect(rowRect.X, rowRect.Y, rowRect.Width - 32f, rowRect.Height), Kind = HitKind.PlayTerrariaTrack, Arg = tr.MusicId });
            }

            DrawText(batch, font, "共 " + filteredTracks.Count.ToString(CultureInfo.InvariantCulture) + " 首（含 27 首隐藏异界原声）", x + 2f, bottom - 22f, UiTheme.TextMuted, 0.46f);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + w - 122f, bottom - 25f, 122f, 23f), "恢复原版自动音乐", !settings.TerrariaJukeboxActive, HitKind.StopTerrariaJukebox, 0);
        }

        private void DrawLocalTab(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float x, float y, float w, float bottom)
        {
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x, y, 72f, 22f), "刷新曲库", false, HitKind.RefreshLocal, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + 76f, y, 98f, 22f), "打开音乐文件夹", false, HitKind.OpenLocalFolder, 0);
            DrawText(batch, font, "目录: JueMingRData\\music (mp3/wav + .lrc)", x + 182f, y + 4f, UiTheme.TextMuted, 0.44f);
            y += 28f;

            IList<LocalAudioTrack> list = localLib.Tracks;
            if (list.Count == 0)
            {
                DrawText(batch, font, "本地音乐目录为空", x + 8f, y + 18f, UiTheme.TextMuted, 0.58f);
                DrawText(batch, font, "点击「打开音乐文件夹」放入 .mp3/.wav 和同名 .lrc 歌词文件即可。", x + 8f, y + 44f, UiTheme.TextMuted, 0.48f);
                DrawText(batch, font, "支持同名 .lrc 双语歌词与 .jpg/.png 封面，播放时自动动态取色与滚动歌词！", x + 8f, y + 66f, currentAccent, 0.46f);
                return;
            }

            float rowH = 29f;
            float listH = LocalVisibleRows * rowH;
            for (int r = 0; r < LocalVisibleRows; r++)
            {
                int idx = localScroll + r;
                if (idx >= list.Count) break;
                LocalAudioTrack tr = list[idx];
                var rowRect = new F5Rect(x, y + r * rowH, w, rowH - 2f);
                bool active = settings.SourceMode == MusicSourceMode.LocalLibrary && localLib.Current.TrackIndex == idx;
                UiTheme.DrawGlassPanel(batch, pixel, rowRect, active ? UiTheme.NavActiveBg : UiTheme.RowBg, active ? currentAccent : UiTheme.RowBorder, false, false);
                DrawText(batch, font, ClipTextToWidth(font, tr.Title, 0.52f, w - 110f), rowRect.X + 8f, rowRect.Y + 5f, active ? currentAccent : Color.White, 0.52f);
                if (tr.HasLrc) DrawText(batch, font, "[LRC]", rowRect.Right - 42f, rowRect.Y + 6f, UiTheme.BtnOnText, 0.46f);
                panelHits.Add(new HitTarget { Rect = rowRect, Kind = HitKind.PlayLocalTrack, Arg = idx });
            }

            // Live synced lyric preview strip at bottom
            float ly = y + listH + 8f;
            var lBox = new F5Rect(x, ly, w, Math.Max(48f, bottom - ly));
            UiTheme.DrawGlassPanel(batch, pixel, lBox, UiTheme.RowBg, UiTheme.RowBorder, false, true);
            if (dispLyrics.HasLyrics)
            {
                int curLine = dispLyrics.FindLineIndex(dispPosSec);
                if (curLine >= 0)
                {
                    DrawText(batch, font, ClipTextToWidth(font, dispLyrics.Lines[curLine].Text, 0.56f, w - 16f), lBox.X + 8f, lBox.Y + 12f, currentAccent, 0.56f);
                    if (curLine + 1 < dispLyrics.Lines.Count)
                    {
                        DrawText(batch, font, ClipTextToWidth(font, dispLyrics.Lines[curLine + 1].Text, 0.48f, w - 16f), lBox.X + 8f, lBox.Y + 34f, UiTheme.TextMuted, 0.48f);
                    }
                }
            }
            else
            {
                DrawText(batch, font, "当前曲目暂无 .lrc 歌词（将同名 .lrc 放入 music 文件夹即可）", lBox.X + 8f, lBox.Y + 18f, UiTheme.TextMuted, 0.48f);
            }
        }

        private void DrawScenesTab(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float x, float y, float w)
        {
            DrawText(batch, font, "为不同游戏场景指定常驻替代曲目（先在「泰拉曲库」选中一首，再点对应「设为当前曲」）：", x, y + 2f, UiTheme.TextMuted, 0.46f);
            TerrariaMusicTrack sel = TerrariaMusicCatalog.FindById(settings.SelectedTerrariaTrackId);
            DrawText(batch, font, "当前选中：" + (sel != null ? (sel.NameZh + " (#" + sel.MusicId + ")") : "无（请先点一首曲子）"), x, y + 20f, currentAccent, 0.50f);
            y += 44f;

            for (int i = 0; i < MusicPlayerSettings.SceneCount; i++)
            {
                var slot = (MusicSceneSlot)i;
                var rowRect = new F5Rect(x, y + i * 44f, w, 38f);
                bool isHere = currentScene == slot;
                UiTheme.DrawGlassPanel(batch, pixel, rowRect, isHere ? UiTheme.NavActiveBg : UiTheme.RowBg, isHere ? currentAccent : UiTheme.RowBorder, false, true);
                DrawText(batch, font, TerrariaMusicCatalog.GetSceneName(slot) + (isHere ? "（当前）" : ""), rowRect.X + 10f, rowRect.Y + 10f, isHere ? currentAccent : Color.White, 0.54f);

                int ovId = settings.SceneOverrides[i];
                TerrariaMusicTrack ovTrack = TerrariaMusicCatalog.FindById(ovId);
                string ovTxt = ovTrack != null ? ovTrack.NameZh : "跟随原版";
                DrawText(batch, font, ovTxt, rowRect.X + 128f, rowRect.Y + 11f, ovTrack != null ? UiTheme.BtnOnText : UiTheme.TextMuted, 0.50f);

                DrawBtn(batch, pixel, font, panelHits, new F5Rect(rowRect.Right - 146f, rowRect.Y + 8f, 76f, 22f), "设为当前曲", false, HitKind.SetSceneCurrent, i);
                DrawBtn(batch, pixel, font, panelHits, new F5Rect(rowRect.Right - 64f, rowRect.Y + 8f, 56f, 22f), "恢复", ovId == 0, HitKind.ClearScene, i);
            }
        }

        private void DrawAppearanceTab(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, float x, float y, float w)
        {
            float bw3 = (w - 8f) / 3f;
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x, y, bw3, 26f), settings.IslandVisible ? "✓ 显示灵动岛" : "显示灵动岛", settings.IslandVisible, HitKind.ToggleIslandVisible, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + bw3 + 4f, y, bw3, 26f), settings.IslandLocked ? "✓ 锁定穿透" : "锁定穿透", settings.IslandLocked, HitKind.ToggleIslandLock, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + (bw3 + 4f) * 2f, y, bw3, 26f), "重置灵动岛位置", false, HitKind.ResetIslandPos, 0);
            y += 32f;

            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x, y, bw3, 26f), settings.DynamicCoverColor ? "✓ 封面动态取色" : "封面动态取色", settings.DynamicCoverColor, HitKind.ToggleDynamicColor, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + bw3 + 4f, y, bw3, 26f), settings.ShowSpectrum ? "✓ 实时频谱柱" : "实时频谱柱", settings.ShowSpectrum, HitKind.ToggleSpectrum, 0);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + (bw3 + 4f) * 2f, y, bw3, 26f), settings.LyricGlow ? "✓ 歌词柔光背景" : "纯字无晕歌词", settings.LyricGlow, HitKind.ToggleLyricGlow, 0);
            y += 34f;

            DrawText(batch, font, "歌词显示模式", x, y, UiTheme.TitleText, 0.54f);
            y += 20f;
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x, y, bw3, 26f), "关闭歌词", settings.LyricStyle == MusicLyricStyle.Off, HitKind.SetLyricStyle, (int)MusicLyricStyle.Off);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + bw3 + 4f, y, bw3, 26f), "顶部滚动卡拉OK", settings.LyricStyle == MusicLyricStyle.TopBar, HitKind.SetLyricStyle, (int)MusicLyricStyle.TopBar);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + (bw3 + 4f) * 2f, y, bw3, 26f), "角色头顶漂浮", settings.LyricStyle == MusicLyricStyle.WorldFloat, HitKind.SetLyricStyle, (int)MusicLyricStyle.WorldFloat);
            y += 32f;

            DrawText(batch, font, "歌词大小 " + settings.LyricScalePercent.ToString(CultureInfo.InvariantCulture) + "%", x, y + 1f, UiTheme.TextNormal, 0.48f);
            lyricScaleSliderRect = new F5Rect(x + 92f, y + 2f, w - 96f, 14f);
            UiTheme.DrawSlider(batch, pixel, lyricScaleSliderRect, (settings.LyricScalePercent - 60) / 100f, settings.LyricStyle != MusicLyricStyle.Off);
            y += 24f;

            var duckBox = new F5Rect(x, y, w, 66f);
            UiTheme.DrawGlassPanel(batch, pixel, duckBox, UiTheme.RowBg, UiTheme.RowBorder, false, true);
            DrawBtn(batch, pixel, font, panelHits, new F5Rect(x + 10f, y + 10f, 152f, 24f), settings.AutoDuckVanillaBgm ? "✓ 自动避让原版BGM" : "自动避让原版BGM", settings.AutoDuckVanillaBgm, HitKind.ToggleAutoDuck, 0);
            DrawText(batch, font, "避让时保留原版音量 " + settings.DuckRemainingPercent.ToString(CultureInfo.InvariantCulture) + "%", x + 174f, y + 13f, UiTheme.TextMuted, 0.50f);
            duckVolSliderRect = new F5Rect(x + 10f, y + 42f, w - 20f, 14f);
            UiTheme.DrawSlider(batch, pixel, duckVolSliderRect, settings.DuckRemainingPercent / 50f, settings.AutoDuckVanillaBgm);

            y += 74f;
            var boostBox = new F5Rect(x, y, w, 54f);
            UiTheme.DrawGlassPanel(batch, pixel, boostBox, UiTheme.RowBg, UiTheme.RowBorder, false, true);
            DrawText(batch, font, "原版/异界音乐增益 " + settings.VanillaVolumeBoostPercent.ToString(CultureInfo.InvariantCulture) + "%（补偿原版 -6dB 偏小）", x + 10f, y + 8f, UiTheme.TextNormal, 0.48f);
            vanillaBoostSliderRect = new F5Rect(x + 10f, y + 30f, w - 20f, 14f);
            UiTheme.DrawSlider(batch, pixel, vanillaBoostSliderRect, (settings.VanillaVolumeBoostPercent - 100) / 100f, settings.VanillaVolumeBoostPercent > 100);

            y += 62f;
            DrawText(batch, font, "本地音乐播放时自动避让原版 BGM，并在每帧 Finalizer 中无损还原游戏音量。", x + 2f, y, UiTheme.TextMuted, 0.46f);
            DrawText(batch, font, "提示：灵动岛支持中键 / Alt+左键拖动，右键快速锁定/解锁光标穿透。", x + 2f, y + 16f, UiTheme.TextMuted, 0.46f);
            DrawText(batch, font, "BGM 避让在每帧 Finalizer 中自动还原 Main.musicVolume，绝不破坏游戏音量设置。", x + 2f, y + 32f, UiTheme.TextMuted, 0.46f);
        }

        private void DrawCoverArt(SpriteBatch batch, Texture2D pixel, F5Rect rect)
        {
            UiTheme.DrawGlassPanel(batch, pixel, rect, UiTheme.FieldBg, currentAccent * 0.72f, false, true);
            if (coverTexture != null && !coverTexture.IsDisposed)
            {
                var dest = new Rectangle((int)rect.X + 2, (int)rect.Y + 2, (int)rect.Width - 4, (int)rect.Height - 4);
                batch.Draw(coverTexture, dest, Color.White);
                return;
            }
            if (dispTerrariaIconItem > 0)
            {
                DrawItemIcon(batch, dispTerrariaIconItem, new F5Rect(rect.X + 6f, rect.Y + 6f, rect.Width - 12f, rect.Height - 12f));
                return;
            }
            // Minimal geometric disc emblem fallback
            UiTheme.Fill(batch, pixel, rect.X + rect.Width * 0.25f, rect.Y + rect.Height * 0.25f, rect.Width * 0.5f, rect.Height * 0.5f, currentAccent * 0.25f);
            UiTheme.Fill(batch, pixel, rect.X + rect.Width * 0.42f, rect.Y + rect.Height * 0.42f, rect.Width * 0.16f, rect.Height * 0.16f, currentAccent * 0.75f);
        }

        private static void DrawItemIcon(SpriteBatch batch, int itemId, F5Rect rect)
        {
            if (itemId <= 0 || TextureAssets.Item == null || itemId >= TextureAssets.Item.Length) return;
            try
            {
                Texture2D tex = TextureAssets.Item[itemId].Value;
                if (tex == null || tex.IsDisposed) return;
                float scale = Math.Min(rect.Width / tex.Width, rect.Height / tex.Height);
                Vector2 sz = new Vector2(tex.Width * scale, tex.Height * scale);
                Vector2 pos = new Vector2(rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f);
                batch.Draw(tex, pos, null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
            catch
            {
            }
        }

        private void DrawMiniBtn(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, List<HitTarget> list, F5Rect rect, string label, bool active, HitKind kind, int arg)
        {
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = active ? UiTheme.BtnOnBg : (hover ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg * 0.85f);
            Color bd = active ? currentAccent : (hover ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, true);
            Vector2 sz = font.MeasureString(label) * 0.46f;
            DrawText(batch, font, label, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, active ? currentAccent : Color.White, 0.46f);
            list.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
        }

        private void DrawBtn(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, List<HitTarget> list, F5Rect rect, string label, bool active, HitKind kind, int arg, bool danger = false)
        {
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = danger
                ? (hover ? UiTheme.BtnOffHoverBg : UiTheme.BtnOffBg)
                : (active ? (hover ? UiTheme.BtnOnHoverBg : UiTheme.BtnOnBg) : (hover ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg));
            Color bd = danger
                ? UiTheme.BtnOffBorder
                : (active ? currentAccent : (hover ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder));
            Color tc = danger
                ? UiTheme.BtnOffText
                : (active ? UiTheme.BtnOnText : UiTheme.TextNormal);
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, true);

            float maxW = Math.Max(8f, rect.Width - 6f);
            float baseW = Math.Max(1f, font.MeasureString(label).X);
            float sc = Math.Min(0.52f, maxW / baseW);
            Vector2 sz = font.MeasureString(label) * sc;
            DrawText(batch, font, label, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, tc, sc);
            list.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
        }

        private static string ClipTextToWidth(DynamicSpriteFont font, string text, float scale, float maxW)
        {
            if (string.IsNullOrEmpty(text) || maxW <= 8f) return string.Empty;
            if (font.MeasureString(text).X * scale <= maxW) return text;
            int len = text.Length;
            while (len > 1 && font.MeasureString(text.Substring(0, len) + "…").X * scale > maxW) len--;
            return text.Substring(0, len) + "…";
        }

        private static string FormatMmSs(double sec)
        {
            if (sec < 0.0) sec = 0.0;
            int total = (int)Math.Floor(sec);
            int m = total / 60;
            int s = total % 60;
            return m.ToString(CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }
    }
}
