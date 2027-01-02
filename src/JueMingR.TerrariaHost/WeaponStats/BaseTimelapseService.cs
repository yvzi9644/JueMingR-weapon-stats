using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Manages per-world Base Timelapse cameras, chunked zero-stall MapHelper sampling,
    // change deduplication, background PNG writing, LRU frame decoding, and GIF89a export.
    internal sealed class BaseTimelapseService
    {
        private sealed class CaptureJob
        {
            internal string CameraId;
            internal string CameraName;
            internal bool Manual;
            internal int X0;
            internal int Y0;
            internal int Width;
            internal int Height;
            internal int SkyMode;
            internal int MinChangedTiles;
            internal bool ShowNpcs;
            internal bool ShowPlayer;
            internal bool IsDay;
            internal double Time;
            internal string GameTimeText;
            internal int CurrentRow;
            internal byte[] Rgba;
        }

        private sealed class CachedFrame
        {
            internal string Key;
            internal int Width;
            internal int Height;
            internal byte[] Rgba;
            internal long LastUse;
        }

        private sealed class SavedNotification
        {
            internal string CameraId;
            internal string WorldKey;
            internal TimelapseFrameMeta Meta;
            internal string Error;
        }

        private const int TilesPerTickBudget = 80000;
        private const int MaxCachedFrames = 24;

        private readonly string rootDir;
        private readonly object syncLock = new object();
        private readonly Queue<SavedNotification> completedSaves = new Queue<SavedNotification>(8);
        private readonly Dictionary<string, List<TimelapseFrameMeta>> framesByCamera = new Dictionary<string, List<TimelapseFrameMeta>>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> nextAutoCaptureAt = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> lastSavedTerrainByCamera = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> lastSavedDimsByCamera = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<CachedFrame> frameCache = new List<CachedFrame>(MaxCachedFrames);

        private string currentWorldKey = string.Empty;
        private string currentWorldDir = string.Empty;
        private long clockUseCounter;
        private double elapsedSeconds;
        private CaptureJob activeJob;
        private bool savingInBackground;
        private bool disposed;

        private volatile bool isExporting;
        private volatile bool cancelExport;
        private int exportDone;
        private int exportTotal;
        private string exportStatus = string.Empty;
        private string lastExportPath = string.Empty;

        internal TimelapseWorldManifest Manifest { get; private set; }
        internal string StatusText { get; private set; }
        internal int DataRevision { get; private set; }
        internal bool IsCapturing { get { return activeJob != null || savingInBackground; } }
        internal bool IsExporting { get { return isExporting; } }
        internal string LastExportPath { get { return lastExportPath; } }
        internal bool HasWorld { get { return !string.IsNullOrEmpty(currentWorldKey); } }

        internal string ExportProgressText
        {
            get
            {
                lock (syncLock)
                {
                    if (isExporting)
                    {
                        return "导出 GIF " + exportDone + "/" + exportTotal + "...";
                    }
                    return exportStatus;
                }
            }
        }

        internal BaseTimelapseService(string gameDirectory)
        {
            rootDir = Path.Combine(gameDirectory, "JueMingRData", "timelapse");
            Manifest = TimelapseWorldManifest.CreateDefault(string.Empty, string.Empty);
            StatusText = "就绪";
        }

        internal TimelapseCameraConfig GetSelectedCamera()
        {
            if (Manifest == null || Manifest.Cameras == null || Manifest.Cameras.Count == 0) return null;
            for (int i = 0; i < Manifest.Cameras.Count; i++)
            {
                if (Manifest.Cameras[i].Id == Manifest.SelectedCameraId) return Manifest.Cameras[i];
            }
            Manifest.SelectedCameraId = Manifest.Cameras[0].Id;
            return Manifest.Cameras[0];
        }

        internal TimelapseCameraConfig GetCamera(string cameraId)
        {
            if (string.IsNullOrEmpty(cameraId) || Manifest == null || Manifest.Cameras == null) return null;
            for (int i = 0; i < Manifest.Cameras.Count; i++)
            {
                if (Manifest.Cameras[i].Id == cameraId) return Manifest.Cameras[i];
            }
            return null;
        }

        internal List<TimelapseFrameMeta> GetFrames(string cameraId)
        {
            List<TimelapseFrameMeta> list;
            if (!string.IsNullOrEmpty(cameraId) && framesByCamera.TryGetValue(cameraId, out list))
            {
                return list;
            }
            return new List<TimelapseFrameMeta>();
        }

        internal string GetCameraDirectory(string cameraId)
        {
            if (string.IsNullOrEmpty(currentWorldDir) || string.IsNullOrEmpty(cameraId)) return string.Empty;
            return Path.Combine(currentWorldDir, cameraId);
        }

        internal string GetExportsDirectory()
        {
            if (string.IsNullOrEmpty(currentWorldDir)) return string.Empty;
            return Path.Combine(currentWorldDir, "exports");
        }

        internal void UpdateTick(Player player)
        {
            if (disposed) return;

            bool inWorld = player != null && player.active && !Main.gameMenu && Main.maxTilesX > 100 && Main.maxTilesY > 100;
            if (!inWorld)
            {
                if (!string.IsNullOrEmpty(currentWorldKey))
                {
                    DetachWorld();
                }
                return;
            }

            string worldKey = TimelapseJsonCodec.SanitizeWorldKey(Main.worldID, Main.worldName);
            if (!string.Equals(worldKey, currentWorldKey, StringComparison.Ordinal))
            {
                SwitchWorld(worldKey, Main.worldName);
            }

            DrainCompletedSaves();

            if (activeJob != null)
            {
                StepActiveJob();
                return;
            }

            elapsedSeconds += 1.0 / 60.0;

            if (savingInBackground || Manifest.Cameras.Count == 0) return;

            for (int i = 0; i < Manifest.Cameras.Count; i++)
            {
                TimelapseCameraConfig cam = Manifest.Cameras[i];
                if (!cam.AutoRecord) continue;

                double nextAt;
                if (!nextAutoCaptureAt.TryGetValue(cam.Id, out nextAt))
                {
                    nextAutoCaptureAt[cam.Id] = elapsedSeconds + cam.IntervalSeconds;
                    continue;
                }

                if (elapsedSeconds >= nextAt)
                {
                    nextAutoCaptureAt[cam.Id] = elapsedSeconds + cam.IntervalSeconds;
                    RequestCapture(cam.Id, false);
                    break;
                }
            }
        }

        internal void SelectCamera(string cameraId)
        {
            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null) return;
            Manifest.SelectedCameraId = cam.Id;
            SaveManifest();
            DataRevision++;
        }

        internal TimelapseCameraConfig CreateCameraAtPlayer(Player player)
        {
            if (player == null || !HasWorld) return null;
            if (Manifest.Cameras.Count >= TimelapsePresets.MaxCamerasPerWorld)
            {
                StatusText = "当前世界最多支持 " + TimelapsePresets.MaxCamerasPerWorld + " 个机位";
                return null;
            }

            int cx = (int)(player.Center.X / 16f);
            int cy = (int)(player.Center.Y / 16f);
            int num = FindNextCameraNumber();
            string id = "cam_" + num.ToString("00");
            string name = "机位 " + num + (num == 1 ? " · 主基地" : string.Empty);

            var cam = TimelapseCameraConfig.CreateDefault(id, name, cx, cy);
            ClampCenterToWorld(cam);
            Manifest.Cameras.Add(cam);
            Manifest.SelectedCameraId = cam.Id;
            framesByCamera[cam.Id] = new List<TimelapseFrameMeta>();
            nextAutoCaptureAt[cam.Id] = elapsedSeconds + cam.IntervalSeconds;
            SaveManifest();
            StatusText = "已创建 " + cam.Name + "（" + cam.WidthTiles + "×" + cam.HeightTiles + "）";
            DataRevision++;
            return cam;
        }

        internal void RecenterCameraToPlayer(string cameraId, Player player)
        {
            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null || player == null) return;
            cam.CenterTileX = (int)(player.Center.X / 16f);
            cam.CenterTileY = (int)(player.Center.Y / 16f);
            ClampCenterToWorld(cam);
            lastSavedTerrainByCamera.Remove(cam.Id);
            SaveManifest();
            StatusText = cam.Name + " 已居中至 (" + cam.CenterTileX + ", " + cam.CenterTileY + ")";
            DataRevision++;
        }

        internal void NudgeCamera(string cameraId, int dx, int dy)
        {
            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null) return;
            cam.CenterTileX += dx;
            cam.CenterTileY += dy;
            ClampCenterToWorld(cam);
            lastSavedTerrainByCamera.Remove(cam.Id);
            SaveManifest();
            StatusText = cam.Name + " 中心调整至 (" + cam.CenterTileX + ", " + cam.CenterTileY + ")";
            DataRevision++;
        }

        internal void ApplySizePreset(string cameraId, int presetIndex)
        {
            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null) return;
            if (presetIndex < 0 || presetIndex >= TimelapsePresets.SizeWidths.Length) return;
            cam.WidthTiles = TimelapsePresets.SizeWidths[presetIndex];
            cam.HeightTiles = TimelapsePresets.SizeHeights[presetIndex];
            cam.Clamp();
            ClampCenterToWorld(cam);
            lastSavedTerrainByCamera.Remove(cam.Id);
            SaveManifest();
            StatusText = cam.Name + " 取景范围已设为 " + cam.WidthTiles + "×" + cam.HeightTiles + " 格";
            DataRevision++;
        }

        internal void DeleteCamera(string cameraId)
        {
            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null) return;
            if (activeJob != null && activeJob.CameraId == cameraId) activeJob = null;

            Manifest.Cameras.Remove(cam);
            framesByCamera.Remove(cameraId);
            nextAutoCaptureAt.Remove(cameraId);
            lastSavedTerrainByCamera.Remove(cameraId);
            lastSavedDimsByCamera.Remove(cameraId);
            ClearCacheForCamera(cameraId);

            if (Manifest.SelectedCameraId == cameraId)
            {
                Manifest.SelectedCameraId = Manifest.Cameras.Count > 0 ? Manifest.Cameras[0].Id : string.Empty;
            }
            SaveManifest();

            string camDir = GetCameraDirectory(cameraId);
            try
            {
                if (!string.IsNullOrEmpty(camDir) && Directory.Exists(camDir))
                {
                    Directory.Delete(camDir, true);
                }
            }
            catch
            {
            }

            StatusText = "已删除机位 " + cam.Name;
            DataRevision++;
        }

        internal void SaveManifest()
        {
            if (string.IsNullOrEmpty(currentWorldDir) || Manifest == null) return;
            try
            {
                string path = Path.Combine(currentWorldDir, "cameras.json");
                TimelapseJsonCodec.WriteManifest(path, Manifest);
            }
            catch
            {
            }
        }

        internal void ResetAutoTimer(string cameraId)
        {
            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null) return;
            nextAutoCaptureAt[cam.Id] = elapsedSeconds + cam.IntervalSeconds;
        }

        internal bool RequestCapture(string cameraId, bool manual)
        {
            if (!HasWorld || Main.tile == null) return false;
            if (activeJob != null)
            {
                if (manual) StatusText = "正在分片采样中，请稍候...";
                return false;
            }
            if (savingInBackground)
            {
                if (manual) StatusText = "上一帧正在写入磁盘，请稍候...";
                return false;
            }

            TimelapseCameraConfig cam = GetCamera(cameraId);
            if (cam == null) return false;
            cam.Clamp();
            ClampCenterToWorld(cam);

            int w = cam.WidthTiles;
            int h = cam.HeightTiles;
            if (w >= Main.maxTilesX - 12) w = Main.maxTilesX - 12;
            if (h >= Main.maxTilesY - 12) h = Main.maxTilesY - 12;
            int x0 = cam.CenterTileX - w / 2;
            int y0 = cam.CenterTileY - h / 2;
            if (x0 < 5) x0 = 5;
            if (y0 < 5) y0 = 5;
            if (x0 + w > Main.maxTilesX - 6) x0 = Main.maxTilesX - 6 - w;
            if (y0 + h > Main.maxTilesY - 6) y0 = Main.maxTilesY - 6 - h;

            activeJob = new CaptureJob
            {
                CameraId = cam.Id,
                CameraName = cam.Name,
                Manual = manual,
                X0 = x0,
                Y0 = y0,
                Width = w,
                Height = h,
                SkyMode = cam.SkyMode,
                MinChangedTiles = cam.MinChangedTiles,
                ShowNpcs = cam.ShowNpcs,
                ShowPlayer = cam.ShowPlayer,
                IsDay = Main.dayTime,
                Time = Main.time,
                GameTimeText = FormatGameTime(Main.dayTime, Main.time),
                CurrentRow = 0,
                Rgba = new byte[w * h * 4]
            };

            nextAutoCaptureAt[cam.Id] = elapsedSeconds + cam.IntervalSeconds;
            if (manual) StatusText = "正在抓拍 " + cam.Name + " (" + w + "×" + h + ")...";
            return true;
        }

        internal bool LoadFramePixels(string cameraId, int frameIndex, out int width, out int height, out byte[] rgba, out byte[] prevRgba)
        {
            width = 0;
            height = 0;
            rgba = null;
            prevRgba = null;

            List<TimelapseFrameMeta> list = GetFrames(cameraId);
            if (frameIndex < 0 || frameIndex >= list.Count) return false;

            if (!TryLoadSingleFrame(cameraId, list[frameIndex], out width, out height, out rgba))
            {
                return false;
            }

            if (frameIndex > 0)
            {
                int pw, ph;
                byte[] pr;
                if (TryLoadSingleFrame(cameraId, list[frameIndex - 1], out pw, out ph, out pr) && pw == width && ph == height)
                {
                    prevRgba = pr;
                }
            }
            return true;
        }

        internal void DeleteFrame(string cameraId, int frameIndex)
        {
            List<TimelapseFrameMeta> list = GetFrames(cameraId);
            if (frameIndex < 0 || frameIndex >= list.Count) return;

            TimelapseFrameMeta meta = list[frameIndex];
            list.RemoveAt(frameIndex);
            RemoveCachedFrame(cameraId + "/" + meta.FileName);

            string camDir = GetCameraDirectory(cameraId);
            try
            {
                string filePath = Path.Combine(camDir, meta.FileName);
                if (File.Exists(filePath)) File.Delete(filePath);
                TimelapseJsonCodec.WriteFrames(Path.Combine(camDir, "frames.json"), list);
            }
            catch
            {
            }

            StatusText = "已删除帧 " + meta.FileName;
            DataRevision++;
        }

        internal bool StartExportGif(string cameraId, int fps, int scale)
        {
            if (isExporting)
            {
                StatusText = "正在导出 GIF，请稍候...";
                return false;
            }

            List<TimelapseFrameMeta> list = GetFrames(cameraId);
            if (list.Count == 0)
            {
                StatusText = "当前机位暂无帧可导出";
                return false;
            }

            string camDir = GetCameraDirectory(cameraId);
            string exportsDir = GetExportsDirectory();
            var snapshotMetas = new List<TimelapseFrameMeta>(list);
            TimelapseFrameMeta refMeta = snapshotMetas[snapshotMetas.Count - 1];
            int targetW = refMeta.Width;
            int targetH = refMeta.Height;
            if (scale != 1 && scale != 2) scale = 2;
            if (targetW * scale > 1200) scale = 1;

            string fileName = cameraId + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".gif";
            string outPath = Path.Combine(exportsDir, fileName);

            isExporting = true;
            cancelExport = false;
            lock (syncLock)
            {
                exportDone = 0;
                exportTotal = snapshotMetas.Count;
                exportStatus = "准备导出 GIF...";
            }
            StatusText = "后台导出 GIF 中：" + fileName;

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                string err = null;
                try
                {
                    if (!Directory.Exists(exportsDir)) Directory.CreateDirectory(exportsDir);
                    ok = TimelapseGifEncoder.ExportGif(
                        outPath,
                        snapshotMetas.Count,
                        idx =>
                        {
                            string fp = Path.Combine(camDir, snapshotMetas[idx].FileName);
                            int fw, fh;
                            byte[] rgba;
                            if (!TimelapsePngCodec.TryReadRgbaPng(fp, out fw, out fh, out rgba)) return null;
                            if (fw != targetW || fh != targetH)
                            {
                                rgba = FitRgbaCentered(rgba, fw, fh, targetW, targetH);
                            }
                            return rgba;
                        },
                        targetW,
                        targetH,
                        scale,
                        fps,
                        (done, total) =>
                        {
                            lock (syncLock)
                            {
                                exportDone = done;
                                exportTotal = total;
                            }
                        },
                        () => cancelExport || disposed);
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                    ok = false;
                }

                lock (syncLock)
                {
                    isExporting = false;
                    if (ok)
                    {
                        lastExportPath = outPath;
                        exportStatus = "导出完成：" + fileName + " (" + (targetW * scale) + "×" + (targetH * scale) + ")";
                        StatusText = exportStatus;
                    }
                    else if (cancelExport)
                    {
                        exportStatus = "已取消导出";
                        StatusText = exportStatus;
                    }
                    else
                    {
                        exportStatus = "导出失败" + (string.IsNullOrEmpty(err) ? string.Empty : ": " + err);
                        StatusText = exportStatus;
                    }
                }
            });

            return true;
        }

        internal void OpenFolder(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch
            {
                StatusText = "无法打开目录：" + path;
            }
        }

        internal void Clear()
        {
            activeJob = null;
        }

        internal void Dispose()
        {
            disposed = true;
            cancelExport = true;
            activeJob = null;
            frameCache.Clear();
            lastSavedTerrainByCamera.Clear();
            lastSavedDimsByCamera.Clear();
        }

        private void SwitchWorld(string worldKey, string worldName)
        {
            if (!string.IsNullOrEmpty(currentWorldKey))
            {
                SaveManifest();
            }

            cancelExport = true;
            activeJob = null;
            frameCache.Clear();
            framesByCamera.Clear();
            nextAutoCaptureAt.Clear();
            lastSavedTerrainByCamera.Clear();
            lastSavedDimsByCamera.Clear();

            currentWorldKey = worldKey;
            currentWorldDir = Path.Combine(rootDir, worldKey);
            string manifestPath = Path.Combine(currentWorldDir, "cameras.json");
            Manifest = TimelapseJsonCodec.ReadManifest(manifestPath, worldKey, worldName);

            for (int i = 0; i < Manifest.Cameras.Count; i++)
            {
                TimelapseCameraConfig cam = Manifest.Cameras[i];
                string framesPath = Path.Combine(currentWorldDir, cam.Id, "frames.json");
                List<TimelapseFrameMeta> list = TimelapseJsonCodec.ReadFrames(framesPath);
                framesByCamera[cam.Id] = list;
                nextAutoCaptureAt[cam.Id] = elapsedSeconds + cam.IntervalSeconds;
            }

            if (string.IsNullOrEmpty(Manifest.SelectedCameraId) && Manifest.Cameras.Count > 0)
            {
                Manifest.SelectedCameraId = Manifest.Cameras[0].Id;
            }

            StatusText = Manifest.Cameras.Count > 0
                ? "已加载世界「" + (worldName ?? worldKey) + "」· " + Manifest.Cameras.Count + " 个机位"
                : "点击「+ 当前位置建机位」开始记录基地成长";
            DataRevision++;
        }

        private void DetachWorld()
        {
            SaveManifest();
            cancelExport = true;
            activeJob = null;
            currentWorldKey = string.Empty;
            currentWorldDir = string.Empty;
            framesByCamera.Clear();
            nextAutoCaptureAt.Clear();
            lastSavedTerrainByCamera.Clear();
            lastSavedDimsByCamera.Clear();
            frameCache.Clear();
            Manifest = TimelapseWorldManifest.CreateDefault(string.Empty, string.Empty);
        }

        private void StepActiveJob()
        {
            CaptureJob job = activeJob;
            int rowsPerTick = Math.Max(1, TilesPerTickBudget / Math.Max(1, job.Width));
            int endRow = Math.Min(job.Height, job.CurrentRow + rowsPerTick);

            double surface = Main.worldSurface;
            double rock = Main.rockLayer;
            int hellY = Main.maxTilesY - 200;
            byte[] rgba = job.Rgba;

            for (int y = job.CurrentRow; y < endRow; y++)
            {
                int wy = job.Y0 + y;
                int rowOffset = y * job.Width * 4;
                Color bgFallback = ComputeBackgroundColor(0, wy, surface, rock, hellY, job.SkyMode, job.IsDay, job.Time);

                for (int x = 0; x < job.Width; x++)
                {
                    int wx = job.X0 + x;
                    int o = rowOffset + x * 4;

                    // Fair-play guard: never reveal unexplored fog-of-war tiles.
                    if (Main.Map == null || Main.Map[wx, wy].Light == 0)
                    {
                        rgba[o] = 10;
                        rgba[o + 1] = 14;
                        rgba[o + 2] = 18;
                        rgba[o + 3] = 255;
                        continue;
                    }

                    Tile tile = Main.tile[wx, wy];
                    if (tile == null)
                    {
                        rgba[o] = bgFallback.R;
                        rgba[o + 1] = bgFallback.G;
                        rgba[o + 2] = bgFallback.B;
                        rgba[o + 3] = 255;
                        continue;
                    }

                    MapTile mt = MapHelper.CreateMapTile(wx, wy, 255, 0);
                    Color c;
                    if (mt.Type == 0)
                    {
                        c = ComputeBackgroundColor(wx, wy, surface, rock, hellY, job.SkyMode, job.IsDay, job.Time);
                    }
                    else
                    {
                        c = MapHelper.GetMapTileXnaColor(mt, wx, wy);
                    }

                    rgba[o] = c.R;
                    rgba[o + 1] = c.G;
                    rgba[o + 2] = c.B;
                    rgba[o + 3] = 255;
                }
            }

            job.CurrentRow = endRow;
            if (job.CurrentRow < job.Height) return;

            activeJob = null;
            FinalizeCaptureJob(job);
        }

        private void FinalizeCaptureJob(CaptureJob job)
        {
            int dimKey = (job.Width << 16) | job.Height;
            int changedTiles = 0;
            bool hasBaseline = false;

            byte[] prevTerrain;
            int prevDim;
            if (lastSavedTerrainByCamera.TryGetValue(job.CameraId, out prevTerrain)
                && lastSavedDimsByCamera.TryGetValue(job.CameraId, out prevDim)
                && prevDim == dimKey
                && prevTerrain != null
                && prevTerrain.Length == job.Rgba.Length)
            {
                hasBaseline = true;
                int pixels = job.Width * job.Height;
                for (int i = 0; i < pixels; i++)
                {
                    int o = i * 4;
                    int dr = job.Rgba[o] - prevTerrain[o];
                    int dg = job.Rgba[o + 1] - prevTerrain[o + 1];
                    int db = job.Rgba[o + 2] - prevTerrain[o + 2];
                    if (dr > 6 || dr < -6 || dg > 6 || dg < -6 || db > 6 || db < -6)
                    {
                        changedTiles++;
                    }
                }
            }
            else
            {
                changedTiles = job.Width * job.Height;
            }

            if (!job.Manual && hasBaseline && changedTiles < job.MinChangedTiles)
            {
                StatusText = job.CameraName + "：变动 " + changedTiles + " 格（低于阈值 " + job.MinChangedTiles + "），已跳过";
                return;
            }

            // Copy pure terrain snapshot BEFORE drawing NPC/player markers so moving NPCs never pollute diff deduplication.
            byte[] terrainCopy = new byte[job.Rgba.Length];
            Buffer.BlockCopy(job.Rgba, 0, terrainCopy, 0, job.Rgba.Length);
            lastSavedTerrainByCamera[job.CameraId] = terrainCopy;
            lastSavedDimsByCamera[job.CameraId] = dimKey;

            // Overlay optional town NPC and player markers.
            if (job.ShowNpcs && Main.npc != null)
            {
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active || !npc.townNPC) continue;
                    int nx = (int)(npc.Center.X / 16f);
                    int ny = (int)(npc.Center.Y / 16f);
                    if (Main.Map == null || nx < 0 || ny < 0 || nx >= Main.maxTilesX || ny >= Main.maxTilesY || Main.Map[nx, ny].Light == 0) continue;
                    int px = nx - job.X0;
                    int py = ny - job.Y0;
                    DrawMarkerDot(job.Rgba, job.Width, job.Height, px, py, 255, 209, 102);
                }
            }

            if (job.ShowPlayer && Main.LocalPlayer != null && Main.LocalPlayer.active)
            {
                int px = (int)(Main.LocalPlayer.Center.X / 16f) - job.X0;
                int py = (int)(Main.LocalPlayer.Center.Y / 16f) - job.Y0;
                DrawMarkerDot(job.Rgba, job.Width, job.Height, px, py, 77, 240, 200);
            }

            List<TimelapseFrameMeta> list;
            if (!framesByCamera.TryGetValue(job.CameraId, out list))
            {
                list = new List<TimelapseFrameMeta>();
                framesByCamera[job.CameraId] = list;
            }

            int nextNum = ComputeNextFrameNumber(list);
            string fileName = "frame_" + nextNum.ToString("00000") + ".png";
            string camDir = GetCameraDirectory(job.CameraId);
            string filePath = Path.Combine(camDir, fileName);
            string framesPath = Path.Combine(camDir, "frames.json");
            string worldKey = currentWorldKey;

            var meta = new TimelapseFrameMeta
            {
                FileName = fileName,
                CapturedUtcTicks = DateTime.UtcNow.Ticks,
                Width = job.Width,
                Height = job.Height,
                ChangedTiles = hasBaseline ? changedTiles : 0,
                IsDay = job.IsDay,
                GameTimeText = job.GameTimeText,
                Note = job.Manual ? "手动" : "自动"
            };

            var pendingList = new List<TimelapseFrameMeta>(list);
            pendingList.Add(meta);
            byte[] rgbaToSave = job.Rgba;
            savingInBackground = true;

            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = null;
                try
                {
                    TimelapsePngCodec.WriteRgbaPng(filePath, job.Width, job.Height, rgbaToSave);
                    TimelapseJsonCodec.WriteFrames(framesPath, pendingList);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                lock (syncLock)
                {
                    completedSaves.Enqueue(new SavedNotification
                    {
                        CameraId = job.CameraId,
                        WorldKey = worldKey,
                        Meta = meta,
                        Error = error
                    });
                }
            });
        }

        private void DrainCompletedSaves()
        {
            while (true)
            {
                SavedNotification note = null;
                lock (syncLock)
                {
                    if (completedSaves.Count == 0) break;
                    note = completedSaves.Dequeue();
                }

                savingInBackground = false;
                if (note == null || !string.Equals(note.WorldKey, currentWorldKey, StringComparison.Ordinal)) continue;

                if (!string.IsNullOrEmpty(note.Error))
                {
                    StatusText = "保存失败：" + note.Error;
                    continue;
                }

                List<TimelapseFrameMeta> list;
                if (!framesByCamera.TryGetValue(note.CameraId, out list))
                {
                    list = new List<TimelapseFrameMeta>();
                    framesByCamera[note.CameraId] = list;
                }
                list.Add(note.Meta);

                TimelapseCameraConfig cam = GetCamera(note.CameraId);
                string camLabel = cam != null ? cam.Name : note.CameraId;
                StatusText = camLabel + " 已抓拍第 " + list.Count + " 帧" +
                    (note.Meta.ChangedTiles > 0 ? "（变动 " + note.Meta.ChangedTiles + " 格）" : string.Empty);
                DataRevision++;
            }
        }

        private bool TryLoadSingleFrame(string cameraId, TimelapseFrameMeta meta, out int width, out int height, out byte[] rgba)
        {
            string key = cameraId + "/" + meta.FileName;
            for (int i = 0; i < frameCache.Count; i++)
            {
                CachedFrame cf = frameCache[i];
                if (cf.Key == key)
                {
                    cf.LastUse = ++clockUseCounter;
                    width = cf.Width;
                    height = cf.Height;
                    rgba = cf.Rgba;
                    return true;
                }
            }

            string filePath = Path.Combine(GetCameraDirectory(cameraId), meta.FileName);
            if (!TimelapsePngCodec.TryReadRgbaPng(filePath, out width, out height, out rgba))
            {
                return false;
            }

            if (frameCache.Count >= MaxCachedFrames)
            {
                int evictIdx = 0;
                long oldest = frameCache[0].LastUse;
                for (int i = 1; i < frameCache.Count; i++)
                {
                    if (frameCache[i].LastUse < oldest)
                    {
                        oldest = frameCache[i].LastUse;
                        evictIdx = i;
                    }
                }
                frameCache.RemoveAt(evictIdx);
            }

            frameCache.Add(new CachedFrame
            {
                Key = key,
                Width = width,
                Height = height,
                Rgba = rgba,
                LastUse = ++clockUseCounter
            });
            return true;
        }

        private void RemoveCachedFrame(string key)
        {
            for (int i = frameCache.Count - 1; i >= 0; i--)
            {
                if (frameCache[i].Key == key) frameCache.RemoveAt(i);
            }
        }

        private void ClearCacheForCamera(string cameraId)
        {
            string prefix = cameraId + "/";
            for (int i = frameCache.Count - 1; i >= 0; i--)
            {
                if (frameCache[i].Key.StartsWith(prefix, StringComparison.Ordinal)) frameCache.RemoveAt(i);
            }
        }

        private int FindNextCameraNumber()
        {
            int max = 0;
            for (int i = 0; i < Manifest.Cameras.Count; i++)
            {
                string id = Manifest.Cameras[i].Id;
                if (id != null && id.StartsWith("cam_", StringComparison.Ordinal))
                {
                    int n;
                    if (int.TryParse(id.Substring(4), out n) && n > max) max = n;
                }
            }
            return max + 1;
        }

        private static int ComputeNextFrameNumber(List<TimelapseFrameMeta> list)
        {
            int max = 0;
            for (int i = 0; i < list.Count; i++)
            {
                string name = list[i].FileName;
                if (string.IsNullOrEmpty(name) || !name.StartsWith("frame_", StringComparison.Ordinal)) continue;
                int dot = name.IndexOf('.');
                if (dot <= 6) continue;
                int n;
                if (int.TryParse(name.Substring(6, dot - 6), out n) && n > max) max = n;
            }
            return max + 1;
        }

        private static void ClampCenterToWorld(TimelapseCameraConfig cam)
        {
            int halfW = cam.WidthTiles / 2;
            int halfH = cam.HeightTiles / 2;
            if (cam.CenterTileX < halfW + 5) cam.CenterTileX = halfW + 5;
            if (cam.CenterTileY < halfH + 5) cam.CenterTileY = halfH + 5;
            if (Main.maxTilesX > 20 && cam.CenterTileX > Main.maxTilesX - halfW - 6)
                cam.CenterTileX = Math.Max(halfW + 5, Main.maxTilesX - halfW - 6);
            if (Main.maxTilesY > 20 && cam.CenterTileY > Main.maxTilesY - halfH - 6)
                cam.CenterTileY = Math.Max(halfH + 5, Main.maxTilesY - halfH - 6);
        }

        private static void DrawMarkerDot(byte[] rgba, int width, int height, int cx, int cy, byte r, byte g, byte b)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                int py = cy + dy;
                if (py < 0 || py >= height) continue;
                for (int dx = -2; dx <= 2; dx++)
                {
                    int px = cx + dx;
                    if (px < 0 || px >= width) continue;
                    int adx = dx < 0 ? -dx : dx;
                    int ady = dy < 0 ? -dy : dy;
                    if (adx + ady > 3) continue;

                    int o = (py * width + px) * 4;
                    if (adx <= 1 && ady <= 1)
                    {
                        rgba[o] = r;
                        rgba[o + 1] = g;
                        rgba[o + 2] = b;
                    }
                    else
                    {
                        rgba[o] = 16;
                        rgba[o + 1] = 22;
                        rgba[o + 2] = 28;
                    }
                    rgba[o + 3] = 255;
                }
            }
        }

        private static Color ComputeBackgroundColor(int wx, int wy, double surface, double rock, int hellY, int skyMode, bool isDay, double time)
        {
            if (wy >= hellY)
            {
                return new Color(48, 24, 28);
            }
            if (wy >= rock)
            {
                return new Color(56, 56, 62);
            }
            if (wy >= surface)
            {
                return new Color(88, 61, 46);
            }

            float t = (float)(wy / Math.Max(1.0, surface));
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;

            if (skyMode == (int)TimelapseSkyMode.StarryNight)
            {
                Color night = LerpRgb(12, 18, 42, 30, 44, 82, t);
                if (wx > 0 && t < 0.85f)
                {
                    int h = unchecked(wx * 73856093 ^ wy * 19349663);
                    if ((h & 0x1FF) == 1)
                    {
                        byte boost = (byte)(155 + ((h >> 9) & 63));
                        return new Color(boost, (byte)Math.Min(255, boost + 10), (byte)255);
                    }
                }
                return night;
            }

            if (skyMode == (int)TimelapseSkyMode.LiveTime)
            {
                if (!isDay)
                {
                    Color night = LerpRgb(14, 20, 48, 34, 46, 86, t);
                    if (wx > 0 && t < 0.8f)
                    {
                        int h = unchecked(wx * 73856093 ^ wy * 19349663);
                        if ((h & 0x3FF) == 1)
                        {
                            return new Color(210, 224, 255);
                        }
                    }
                    return night;
                }

                // Dawn/dusk warm tint near day boundaries (0..54000)
                if (time < 5400.0)
                {
                    float d = (float)(time / 5400.0);
                    Color dawn = LerpRgb(92, 92, 158, 240, 174, 126, t);
                    Color day = LerpRgb(74, 146, 224, 168, 214, 248, t);
                    return Color.Lerp(dawn, day, d);
                }
                if (time > 48600.0)
                {
                    float d = (float)((54000.0 - time) / 5400.0);
                    if (d < 0f) d = 0f;
                    Color dusk = LerpRgb(78, 66, 134, 232, 134, 98, t);
                    Color day = LerpRgb(74, 146, 224, 168, 214, 248, t);
                    return Color.Lerp(dusk, day, d);
                }
            }

            return LerpRgb(74, 146, 224, 168, 214, 248, t);
        }

        private static Color LerpRgb(int r0, int g0, int b0, int r1, int g1, int b1, float t)
        {
            return new Color(
                (byte)(r0 + (r1 - r0) * t),
                (byte)(g0 + (g1 - g0) * t),
                (byte)(b0 + (b1 - b0) * t));
        }

        private static byte[] FitRgbaCentered(byte[] src, int srcW, int srcH, int dstW, int dstH)
        {
            var dst = new byte[dstW * dstH * 4];
            for (int i = 0; i < dstW * dstH; i++)
            {
                int o = i * 4;
                dst[o] = 11;
                dst[o + 1] = 20;
                dst[o + 2] = 26;
                dst[o + 3] = 255;
            }

            int copyW = Math.Min(srcW, dstW);
            int copyH = Math.Min(srcH, dstH);
            int srcX0 = (srcW - copyW) / 2;
            int srcY0 = (srcH - copyH) / 2;
            int dstX0 = (dstW - copyW) / 2;
            int dstY0 = (dstH - copyH) / 2;
            int rowBytes = copyW * 4;
            for (int y = 0; y < copyH; y++)
            {
                Buffer.BlockCopy(src, ((srcY0 + y) * srcW + srcX0) * 4, dst, ((dstY0 + y) * dstW + dstX0) * 4, rowBytes);
            }
            return dst;
        }

        private static string FormatGameTime(bool isDay, double time)
        {
            double totalHours = (isDay ? 4.5 : 19.5) + (time / 3600.0);
            while (totalHours >= 24.0) totalHours -= 24.0;
            int hh = (int)totalHours;
            int mm = (int)((totalHours - hh) * 60.0);
            return (isDay ? "昼 " : "夜 ") + hh.ToString("00") + ":" + mm.ToString("00");
        }
    }
}
