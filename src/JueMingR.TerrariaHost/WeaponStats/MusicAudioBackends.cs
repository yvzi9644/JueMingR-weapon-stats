using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.WeaponStats;
using Terraria;
using Terraria.Audio;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Shared Core Audio COM declarations (verified on 32-bit x86 .NET Framework 4.7.2).
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float pfPeak);
    }

    internal sealed class LocalAudioTrack
    {
        internal string FilePath = string.Empty;
        internal string Title = string.Empty;
        internal string Artist = string.Empty;
        internal string LrcPath = string.Empty;
        internal string CoverPath = string.Empty;
        internal bool HasLrc { get { return !string.IsNullOrEmpty(LrcPath); } }
    }

    internal sealed class LocalPlaybackSnapshot
    {
        internal bool HasTrack;
        internal int TrackIndex = -1;
        internal bool IsPlaying;
        internal string Title = string.Empty;
        internal string Artist = string.Empty;
        internal double PositionSeconds;
        internal double DurationSeconds;
        internal LrcDocument Lyrics = LrcDocument.Empty;
        internal string CoverPath = string.Empty;
        internal int TrackEndedCounter;
    }

    // Dedicated single-STA-thread winmm MCI player for local .mp3/.wav/.wma files + .lrc lyrics.
    // All mciSendStringW calls execute strictly on the worker thread so handles stay valid.
    internal sealed class LocalAudioLibrary : IDisposable
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int mciSendStringW(string command, StringBuilder buffer, int bufferSize, IntPtr hwndCallback);

        private enum CmdKind : byte
        {
            Rescan,
            PlayIndex,
            TogglePlayPause,
            Pause,
            SeekSeconds,
            SetVolume,
            Stop
        }

        private struct Cmd
        {
            internal CmdKind Kind;
            internal int IntArg;
            internal double DoubleArg;
        }

        private const string Alias = "jmr_muonium";
        private readonly string musicDir;
        private readonly AutoResetEvent wakeEvent = new AutoResetEvent(false);
        private readonly object gate = new object();
        private readonly Queue<Cmd> cmds = new Queue<Cmd>(8);
        private readonly StringBuilder mciBuf = new StringBuilder(128);
        private readonly Dictionary<string, LrcDocument> lrcCache = new Dictionary<string, LrcDocument>(StringComparer.OrdinalIgnoreCase);

        private Thread worker;
        private volatile bool disposed;
        private volatile List<LocalAudioTrack> tracks = new List<LocalAudioTrack>();
        private volatile LocalPlaybackSnapshot snapshot = new LocalPlaybackSnapshot();
        private int volumePercent = 75;
        private bool openLoaded;
        private bool isPlaying;
        private int currentIndex = -1;
        private double currentDuration;
        private LrcDocument currentLyrics = LrcDocument.Empty;
        private int endedCounter;

        internal string MusicDirectory { get { return musicDir; } }
        internal IList<LocalAudioTrack> Tracks { get { return tracks; } }
        internal LocalPlaybackSnapshot Current { get { return snapshot; } }

        internal LocalAudioLibrary(string gameDirectory)
        {
            musicDir = string.IsNullOrEmpty(gameDirectory)
                ? string.Empty
                : Path.Combine(gameDirectory, "JueMingRData", "music");
            ScanInternal();
        }

        internal void EnsureFolderWithReadme()
        {
            if (string.IsNullOrEmpty(musicDir)) return;
            try
            {
                Directory.CreateDirectory(musicDir);
                string readme = Path.Combine(musicDir, "使用说明.txt");
                if (!File.Exists(readme))
                {
                    File.WriteAllText(
                        readme,
                        "将 .mp3 / .wav / .wma 音频放入本文件夹，然后在游戏内「随身音乐台 -> 本地与歌词 -> 刷新」。\r\n" +
                        "支持同名 .lrc 滚动歌词（标准时间轴、逐字 <mm:ss.xx> 与双语翻译自动合并）与同名 .jpg/.png 封面。\r\n" +
                        new UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }

        internal void OpenFolderInExplorer()
        {
            EnsureFolderWithReadme();
            if (string.IsNullOrEmpty(musicDir)) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + musicDir + "\"") { UseShellExecute = true });
            }
            catch
            {
            }
        }

        internal void Rescan()
        {
            Enqueue(new Cmd { Kind = CmdKind.Rescan });
        }

        internal void PlayIndex(int idx)
        {
            Enqueue(new Cmd { Kind = CmdKind.PlayIndex, IntArg = idx });
        }

        internal void TogglePlayPause()
        {
            Enqueue(new Cmd { Kind = CmdKind.TogglePlayPause });
        }

        internal void Pause()
        {
            Enqueue(new Cmd { Kind = CmdKind.Pause });
        }

        internal void SeekSeconds(double sec)
        {
            Enqueue(new Cmd { Kind = CmdKind.SeekSeconds, DoubleArg = sec });
        }

        internal void SetVolumePercent(int vol)
        {
            int clamped = vol < 0 ? 0 : (vol > 100 ? 100 : vol);
            Enqueue(new Cmd { Kind = CmdKind.SetVolume, IntArg = clamped });
        }

        internal void Stop()
        {
            if (worker == null) return;
            Enqueue(new Cmd { Kind = CmdKind.Stop });
        }

        private void EnsureStarted()
        {
            if (worker != null || disposed) return;
            worker = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "JueMingR.LocalAudio"
            };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private void Enqueue(Cmd cmd)
        {
            if (disposed) return;
            EnsureStarted();
            lock (gate)
            {
                cmds.Enqueue(cmd);
            }
            wakeEvent.Set();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                lock (gate) { cmds.Enqueue(new Cmd { Kind = CmdKind.Stop }); }
                wakeEvent.Set();
            }
            catch { }
            try
            {
                if (worker != null && worker.IsAlive) worker.Join(350);
            }
            catch { }
            try { wakeEvent.Dispose(); } catch { }
        }

        private void WorkerLoop()
        {
            while (!disposed)
            {
                while (true)
                {
                    Cmd cmd;
                    lock (gate)
                    {
                        if (cmds.Count == 0) break;
                        cmd = cmds.Dequeue();
                    }
                    ExecuteCmd(cmd);
                }

                if (openLoaded)
                {
                    UpdateStatus();
                }

                wakeEvent.WaitOne(isPlaying ? 160 : 450);
            }

            CloseMci();
        }

        private void ExecuteCmd(Cmd cmd)
        {
            switch (cmd.Kind)
            {
                case CmdKind.Rescan:
                    ScanInternal();
                    lock (lrcCache) { lrcCache.Clear(); }
                    break;
                case CmdKind.PlayIndex:
                    OpenAndPlay(cmd.IntArg);
                    break;
                case CmdKind.TogglePlayPause:
                    if (!openLoaded)
                    {
                        if (tracks.Count > 0) OpenAndPlay(currentIndex >= 0 && currentIndex < tracks.Count ? currentIndex : 0);
                    }
                    else if (isPlaying)
                    {
                        SendMci("pause " + Alias);
                        isPlaying = false;
                        UpdateStatus();
                    }
                    else
                    {
                        SendMci("resume " + Alias);
                        isPlaying = true;
                        UpdateStatus();
                    }
                    break;
                case CmdKind.Pause:
                    if (openLoaded && isPlaying)
                    {
                        SendMci("pause " + Alias);
                        isPlaying = false;
                        UpdateStatus();
                    }
                    break;
                case CmdKind.SeekSeconds:
                    if (openLoaded)
                    {
                        int ms = Math.Max(0, (int)Math.Round(cmd.DoubleArg * 1000.0));
                        SendMci("seek " + Alias + " to " + ms.ToString(CultureInfo.InvariantCulture));
                        if (isPlaying) SendMci("play " + Alias);
                        UpdateStatus();
                    }
                    break;
                case CmdKind.SetVolume:
                    volumePercent = cmd.IntArg;
                    if (openLoaded) ApplyMciVolume();
                    break;
                case CmdKind.Stop:
                    CloseMci();
                    snapshot = new LocalPlaybackSnapshot { TrackEndedCounter = endedCounter };
                    break;
            }
        }

        private void OpenAndPlay(int idx)
        {
            List<LocalAudioTrack> list = tracks;
            if (list == null || idx < 0 || idx >= list.Count) return;

            CloseMci();
            LocalAudioTrack tr = list[idx];
            int rc = SendMci("open \"" + tr.FilePath + "\" type mpegvideo alias " + Alias);
            if (rc != 0)
            {
                // Fallback auto-type for WAV
                rc = SendMci("open \"" + tr.FilePath + "\" alias " + Alias);
                if (rc != 0) return;
            }

            SendMci("set " + Alias + " time format milliseconds");
            ApplyMciVolume();
            double lenSec = QueryMciMs("status " + Alias + " length") / 1000.0;
            SendMci("play " + Alias + " from 0");

            openLoaded = true;
            isPlaying = true;
            currentIndex = idx;
            currentDuration = Math.Max(0.0, lenSec);
            currentLyrics = tr.HasLrc ? LoadLrcFile(tr.LrcPath) : LrcDocument.Empty;

            snapshot = new LocalPlaybackSnapshot
            {
                HasTrack = true,
                TrackIndex = idx,
                IsPlaying = true,
                Title = tr.Title,
                Artist = tr.Artist,
                PositionSeconds = 0.0,
                DurationSeconds = currentDuration,
                Lyrics = currentLyrics,
                CoverPath = tr.CoverPath,
                TrackEndedCounter = endedCounter
            };
        }

        private void UpdateStatus()
        {
            if (!openLoaded) return;
            string mode = QueryMciText("status " + Alias + " mode").Trim().ToLowerInvariant();
            double posSec = QueryMciMs("status " + Alias + " position") / 1000.0;

            if (isPlaying && mode == "stopped" && currentDuration > 0.5 && posSec >= currentDuration - 0.6)
            {
                isPlaying = false;
                endedCounter++;
            }

            List<LocalAudioTrack> list = tracks;
            LocalAudioTrack tr = (currentIndex >= 0 && currentIndex < list.Count) ? list[currentIndex] : null;
            snapshot = new LocalPlaybackSnapshot
            {
                HasTrack = tr != null,
                TrackIndex = currentIndex,
                IsPlaying = isPlaying,
                Title = tr != null ? tr.Title : string.Empty,
                Artist = tr != null ? tr.Artist : string.Empty,
                PositionSeconds = Math.Max(0.0, posSec),
                DurationSeconds = currentDuration,
                Lyrics = currentLyrics,
                CoverPath = tr != null ? tr.CoverPath : string.Empty,
                TrackEndedCounter = endedCounter
            };
        }

        private void CloseMci()
        {
            if (openLoaded)
            {
                SendMci("stop " + Alias);
                SendMci("close " + Alias);
            }
            openLoaded = false;
            isPlaying = false;
        }

        private void ApplyMciVolume()
        {
            int mciVol = volumePercent * 10; // 0..1000
            SendMci("setaudio " + Alias + " volume to " + mciVol.ToString(CultureInfo.InvariantCulture));
        }

        private int SendMci(string cmd)
        {
            mciBuf.Clear();
            return mciSendStringW(cmd, mciBuf, mciBuf.Capacity, IntPtr.Zero);
        }

        private string QueryMciText(string cmd)
        {
            mciBuf.Clear();
            mciSendStringW(cmd, mciBuf, mciBuf.Capacity, IntPtr.Zero);
            return mciBuf.ToString();
        }

        private long QueryMciMs(string cmd)
        {
            string s = QueryMciText(cmd).Trim();
            long ms;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms) ? ms : 0L;
        }

        private void ScanInternal()
        {
            var found = new List<LocalAudioTrack>(32);
            try
            {
                if (string.IsNullOrEmpty(musicDir) || !Directory.Exists(musicDir))
                {
                    tracks = found;
                    return;
                }

                string folderCover = FindFirstExisting(
                    Path.Combine(musicDir, "cover.jpg"),
                    Path.Combine(musicDir, "cover.png"),
                    Path.Combine(musicDir, "folder.jpg"),
                    Path.Combine(musicDir, "folder.png"));

                string[] files = Directory.GetFiles(musicDir);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string fp = files[i];
                    string ext = Path.GetExtension(fp).ToLowerInvariant();
                    if (ext != ".mp3" && ext != ".wav" && ext != ".wma") continue;

                    string stem = Path.GetFileNameWithoutExtension(fp);
                    string title = stem;
                    string artist = "本地音乐";
                    int dash = stem.IndexOf(" - ", StringComparison.Ordinal);
                    if (dash > 0 && dash + 3 < stem.Length)
                    {
                        artist = stem.Substring(0, dash).Trim();
                        title = stem.Substring(dash + 3).Trim();
                    }

                    string lrc = Path.Combine(musicDir, stem + ".lrc");
                    string cover = FindFirstExisting(
                        Path.Combine(musicDir, stem + ".jpg"),
                        Path.Combine(musicDir, stem + ".png"),
                        folderCover);

                    found.Add(new LocalAudioTrack
                    {
                        FilePath = fp,
                        Title = title,
                        Artist = artist,
                        LrcPath = File.Exists(lrc) ? lrc : string.Empty,
                        CoverPath = cover
                    });
                }
            }
            catch
            {
            }
            tracks = found;
        }

        private static string FindFirstExisting(params string[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i])) return candidates[i];
            }
            return string.Empty;
        }

        private static LrcDocument LoadLrcFile(string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                string text;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                {
                    text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
                }
                else
                {
                    try
                    {
                        text = new UTF8Encoding(false, true).GetString(bytes);
                    }
                    catch
                    {
                        try { text = Encoding.GetEncoding(936).GetString(bytes); }
                        catch { text = Encoding.Default.GetString(bytes); }
                    }
                }
                return LrcDocument.Parse(text);
            }
            catch
            {
                return LrcDocument.Empty;
            }
        }
    }

    // Pure COM IAudioMeterInformation peak reader for real-time spectrum animation.
    // Reuses shared Core Audio COM interfaces; fails closed returning 0f if unavailable.
    internal sealed class SystemAudioPeakMeter : IDisposable
    {
        private IAudioMeterInformation meter;
        private bool initAttempted;

        internal float SamplePeak()
        {
            if (!initAttempted)
            {
                initAttempted = true;
                try
                {
                    var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                    IMMDevice dev;
                    if (en.GetDefaultAudioEndpoint(0, 1, out dev) == 0 && dev != null)
                    {
                        Guid iid = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
                        object obj;
                        if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0)
                        {
                            meter = obj as IAudioMeterInformation;
                        }
                    }
                }
                catch
                {
                    meter = null;
                }
            }

            if (meter == null) return 0f;
            try
            {
                float peak;
                if (meter.GetPeakValue(out peak) == 0)
                {
                    if (peak < 0f) return 0f;
                    if (peak > 1f) return 1f;
                    return peak;
                }
            }
            catch
            {
                meter = null;
            }
            return 0f;
        }

        public void Dispose()
        {
            if (meter != null)
            {
                try { Marshal.ReleaseComObject(meter); } catch { }
                meter = null;
            }
        }
    }

    // Minimal Harmony bridge for:
    //   1) Overriding Terraria's active BGM (unlocking Otherworldly 62..88 + scene overrides)
    //   2) Temporary vanilla BGM ducking during local music playback (always restored in Finalizer
    //      so Terraria's saved Main.musicVolume setting is never corrupted).
    //   3) Optional vanilla/Otherworldly loudness boost (compensates Terraria's -5.94 dB XACT curve,
    //      Otherworldly x0.9 nerf, and speeds up the 3.33s track fade-in for jukebox clicks).
    internal static class TerrariaBgmBridge
    {
        private static readonly Harmony BridgeHarmony = new Harmony("JueMingR.WeaponStats.MusicPlayer");
        private static readonly FieldInfo TowMusicUnlockedField =
            typeof(Main).GetField("TOWMusicUnlocked", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo LegacyEngineField =
            typeof(LegacyAudioSystem).GetField("Engine", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly object[] MusicCategoryArgs = new object[] { "Music" };
        private static MethodInfo getCategoryMethod;
        private static MethodInfo setCategoryVolumeMethod;
        private static bool xactReflectResolved;
        private static bool installAttempted;
        private static bool installed;
        private static volatile int desiredOverrideTrackId;
        private static volatile float duckScale = 1f;
        private static volatile float vanillaBoost = 1f;
        private static float appliedCategoryGain = 1f;
        private static int lastFastFadeTrackId;

        internal static void SetState(int overrideTrackId, float volumeScale, float boostMultiplier = 1f)
        {
            desiredOverrideTrackId = overrideTrackId;
            duckScale = volumeScale < 0f ? 0f : (volumeScale > 1f ? 1f : volumeScale);
            vanillaBoost = boostMultiplier < 1f ? 1f : (boostMultiplier > 2f ? 2f : boostMultiplier);
            if (overrideTrackId <= 0)
            {
                lastFastFadeTrackId = 0;
            }
            if (overrideTrackId > 0 || duckScale < 0.999f || vanillaBoost > 1.001f)
            {
                EnsureInstalled();
            }
            ApplyXactMusicCategoryGain(duckScale < 0.999f ? 1f : vanillaBoost);
        }

        internal static void Release()
        {
            desiredOverrideTrackId = 0;
            duckScale = 1f;
            vanillaBoost = 1f;
            lastFastFadeTrackId = 0;
            ApplyXactMusicCategoryGain(1f);
        }

        // Uses cached reflection because Microsoft.Xna.Framework.Xact is not directly referenced by TerrariaHost.
        private static void ApplyXactMusicCategoryGain(float targetGain)
        {
            if (Math.Abs(targetGain - appliedCategoryGain) <= 0.005f) return;
            try
            {
                var las = Main.audioSystem as LegacyAudioSystem;
                if (las == null || LegacyEngineField == null) return;
                object engine = LegacyEngineField.GetValue(las);
                if (engine == null) return;

                if (!xactReflectResolved)
                {
                    xactReflectResolved = true;
                    getCategoryMethod = engine.GetType().GetMethod("GetCategory", new Type[] { typeof(string) });
                    if (getCategoryMethod != null)
                    {
                        setCategoryVolumeMethod = getCategoryMethod.ReturnType.GetMethod("SetVolume", new Type[] { typeof(float) });
                    }
                }
                if (getCategoryMethod == null || setCategoryVolumeMethod == null) return;

                object category = getCategoryMethod.Invoke(engine, MusicCategoryArgs);
                if (category == null) return;
                setCategoryVolumeMethod.Invoke(category, new object[] { targetGain });
                appliedCategoryGain = targetGain;
            }
            catch
            {
                appliedCategoryGain = 1f;
            }
        }

        private static void EnsureInstalled()
        {
            if (installAttempted) return;
            installAttempted = true;
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo decide = typeof(Main).GetMethod("UpdateAudio_DecideOnNewMusic", flags);
                if (decide != null)
                {
                    BridgeHarmony.Patch(
                        decide,
                        postfix: new HarmonyMethod(typeof(TerrariaBgmBridge), nameof(OnDecideMusicPostfix)));
                }
                MethodInfo decideTow = typeof(Main).GetMethod("UpdateAudio_DecideOnTOWMusic", flags);
                if (decideTow != null)
                {
                    BridgeHarmony.Patch(
                        decideTow,
                        postfix: new HarmonyMethod(typeof(TerrariaBgmBridge), nameof(OnDecideMusicPostfix)));
                }
                MethodInfo updateAudio = typeof(Main).GetMethod("UpdateAudio", flags);
                if (updateAudio != null)
                {
                    BridgeHarmony.Patch(
                        updateAudio,
                        prefix: new HarmonyMethod(typeof(TerrariaBgmBridge), nameof(OnUpdateAudioPrefix)),
                        finalizer: new HarmonyMethod(typeof(TerrariaBgmBridge), nameof(OnUpdateAudioFinalizer)));
                }
                Type soundTrackType = typeof(LegacyAudioSystem).Assembly.GetType("Terraria.Audio.ASoundEffectBasedAudioTrack");
                MethodInfo remapMethod = soundTrackType != null ? soundTrackType.GetMethod("ReMapVolumeToMatchXact", flags) : null;
                if (remapMethod != null)
                {
                    BridgeHarmony.Patch(
                        remapMethod,
                        postfix: new HarmonyMethod(typeof(TerrariaBgmBridge), nameof(OnRemapVolumePostfix)));
                }
                installed = (decide != null || updateAudio != null);
            }
            catch
            {
                installed = false;
            }
        }

        internal static bool IsInstalled { get { return installed; } }

        private static void OnRemapVolumePostfix(ref float __result)
        {
            float boost = duckScale < 0.999f ? 1f : vanillaBoost;
            if (boost > 1.001f && __result > 0f)
            {
                float boosted = __result * boost;
                __result = boosted > 1f ? 1f : boosted;
            }
        }

        private static void OnDecideMusicPostfix()
        {
            int track = desiredOverrideTrackId;
            if (track > 0)
            {
                if (track >= 62 && track <= 88 && TowMusicUnlockedField != null)
                {
                    TowMusicUnlockedField.SetValue(null, true);
                }
                Main.newMusic = track;
                if (Main.musicFade != null && track < Main.musicFade.Length)
                {
                    if (track != lastFastFadeTrackId)
                    {
                        lastFastFadeTrackId = track;
                        if (Main.musicFade[track] < 0.65f) Main.musicFade[track] = 0.65f;
                    }
                    else if (Main.musicFade[track] < 1f)
                    {
                        float nextFade = Main.musicFade[track] + 0.025f;
                        Main.musicFade[track] = nextFade > 1f ? 1f : nextFade;
                    }
                }
            }
        }

        private static void OnUpdateAudioPrefix(out float __state)
        {
            __state = Main.musicVolume;
            float scale = duckScale;
            if (scale < 0.999f)
            {
                Main.musicVolume = __state * scale;
            }
            else if (desiredOverrideTrackId >= 62 && desiredOverrideTrackId <= 88 && vanillaBoost > 1.001f && __state > 0f)
            {
                // Compensate Terraria's hardcoded x0.9 attenuation on Otherworldly tracks (restored in Finalizer).
                float lifted = __state / 0.9f;
                Main.musicVolume = lifted > 1f ? 1f : lifted;
            }
        }

        private static Exception OnUpdateAudioFinalizer(float __state, Exception __exception)
        {
            Main.musicVolume = __state;
            return __exception;
        }
    }
}
