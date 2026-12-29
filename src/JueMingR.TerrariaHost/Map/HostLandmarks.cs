using System;
using System.Diagnostics;
using System.IO;
using JueMingR.Features.Landmarks;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using Terraria;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed class HostLandmarks : ILandmarkControls
    {
        private readonly HostMapFeatures owner;
        private readonly LandmarkLaunch launch;
        private LandmarkRecord transient;
        private object transientWorld;
        private readonly PreferenceDocument<int> preferences;
        private readonly LandmarkIo io = new LandmarkIo();
        private readonly Stopwatch timer = new Stopwatch();
        private LandmarkRequest request;
        private TerrainScan scan;
        private PillarHistory history;
        private LandmarkBox[] savedPillars;
        private int savedActive;
        private long version;
        private LandmarkRecord pending;
        private LandmarkSaveReceipt seen;
        private bool sending, queueWarning;
        private int retryDelay, retries;
        private bool ready, restored, needSave, warned;
        private string feedback, warning;
        private int sampleDelay;
#if DEBUG
        internal long Reads, ScanSteps, NpcSamples, Saves;
#endif
        internal HostLandmarks(HostMapFeatures owner, string root)
        {
            this.owner = owner;
            preferences = new PreferenceDocument<int>(new AtomicFileDocument(Path.Combine(root, "config", "features",
                "landmarks.json"), PreferenceJson.MaximumBytes, true), new LandmarkPreferenceCodec(), LandmarkPreferenceCodec.Default);
            launch = new LandmarkLaunch(root, () => Enabled, io);
        }

        public long Session => owner.OwnershipCurrent ? owner.Session : -1;
        public bool Enabled => (preferences.Snapshot.Value & LandmarkPreferenceCodec.Enabled) != 0;
        public bool Reading => Enabled && !ready && Session >= 0;
        public bool Available => preferences.Snapshot.IsLoaded && Session >= 0 && !Reading;
        public bool Visible => ready && Enabled && Session >= 0 && Matches();
        public LandmarkBox[] Terrain { get; private set; } = Array.Empty<LandmarkBox>();
        public LandmarkBox[] Pillars => history?.Display ?? Array.Empty<LandmarkBox>();
        public bool IsShown(LandmarkKind kind) => (preferences.Snapshot.Value & 1 << (int)kind) != 0;
        public bool Toggle(LandmarkKind kind) => Visible && (uint)kind <= (uint)LandmarkKind.Pillar &&
            preferences.Set(preferences.Snapshot.Value ^ (1 << (int)kind));

        public bool SetEnabled(bool value)
        {
            if (!Available || value == Enabled || !preferences.Set(preferences.Snapshot.Value ^ LandmarkPreferenceCodec.Enabled)) return false;
            if (!value) ResetReading();
            return true;
        }
        internal void PollPreferences()
        {
            if (!preferences.Snapshot.IsLoaded) preferences.AbandonSlowLoad();
        }
        internal string TakeFeedback()
        {
            if (feedback != null) { var value = feedback; feedback = null; return value; }
            if (warning != null) { var value = warning; warning = null; return value; }
            if (!warned && preferences.Snapshot.IsProtected)
            {
                warned = true;
                var status = preferences.Snapshot.Status;
                if (status == PreferenceStatus.UnknownFields || status == PreferenceStatus.UnsupportedVersion)
                    return "地标设置格式不兼容，请更新决明 R。原文件已保留。";
                if (status == PreferenceStatus.Invalid) return "地标设置损坏，已保留原文件，本次更改不会保存。";
                return "地标设置无法保存，请检查权限或文件占用。";
            }
            return io.TakeError();
        }

        private bool Matches() => request != null && Main.ActiveWorldFileData?.UniqueId == request.World &&
            request.Width == Main.maxTilesX && request.Height == Main.maxTilesY && request.Multiplayer == (Main.netMode == 1);

        internal void Update()
        {
            if (!Enabled) return;
            try
            {
                if (request != null && !Matches()) End();
                if (Main.gameMenu || WorldGen.isGeneratingOrLoadingWorld || Main.ActiveWorldFileData == null) return;
                if (request == null)
                {
                    var id = Main.ActiveWorldFileData.UniqueId;
                    if (Main.maxTilesX <= 0 || Main.maxTilesY <= 0) { Fail("地标读取失败，世界尚未就绪。"); return; }
                    request = launch.Begin(id, Main.maxTilesX, Main.maxTilesY, Main.netMode == 1);
                    if (request == null) { Fail("地标读取失败，文件任务繁忙，请稍后重试。"); return; }
                    history = new PillarHistory(request.Width, request.Height, (int)Main.worldSurface, (int)Main.rockLayer,
                        !Main.isThereAWorldSurface, Main.remixWorld && Main.getGoodWorld);
                    timer.Restart();
#if DEBUG
                    Reads++;
#endif
                    SamplePillars();
                    return;
                }
                if (!request.Complete)
                {
                    SamplePillars();
                    if (timer.ElapsedMilliseconds > 30000) Fail("地标读取超时，请稍后重试。");
                    return;
                }
                if (!restored)
                {
                    restored = true;
                    var prior = request.World == Guid.Empty && ReferenceEquals(transientWorld, Main.ActiveWorldFileData)
                        ? transient : request.Prior;
                    warning = request.Warning;
                    if (prior != null) history.Restore(prior.Pillars, prior.Active);
                    savedPillars = history.Actual;
                    savedActive = history.ActiveMask;
                    // Fold observations from the asynchronous read into
                    // the restored history before checking current occupancy.
                    needSave = history.FinishSample(false);
                    sampleDelay = 0;
                    if (request.FromFile != null) Terrain = request.FromFile;
                    else if (!request.Partial && prior != null && prior.Terrain.Length > 0 && TerrainScan.ValidateLive(prior.Terrain)) Terrain = prior.Terrain;
                    else scan = new TerrainScan(request.Width, request.Height, request.Partial);
                    needSave |= !request.Partial && (prior == null || !ReferenceEquals(Terrain, prior.Terrain) || request.Signature != prior.Signature);
                }
                SamplePillars();
                if (scan != null)
                {
#if DEBUG
                    ScanSteps++;
#endif
                    var result = scan.Step(65536);
                    if (result == null) return;
                    Terrain = request.Partial && !request.Guest
                        ? TerrainScan.WithUnseenHistory(result, request.Prior?.Terrain) : result;
                    scan = null;
                }
                if (!ready)
                {
                    ready = true;
                    feedback = request.Partial && !request.Guest ? "地标读取完成，未同步区域沿用已有记录，位置可能已变化。保持开启并重新开房可尝试完整读取。" :
                        request.Partial ? "地标读取完成，仅显示已同步区域的地形。" :
                        request.World == Guid.Empty ? "地标读取完成，无法识别世界，本次不保存。" : "地标读取完成";
                }
                if (needSave) StageSave();
                if (pending != null) SubmitSave(false);
            }
            catch { Fail("地标读取失败，世界数据暂不可用，请稍后重试。"); }
        }

        private void SamplePillars()
        {
            // This is independent of map/category visibility. Sample while
            // the terrain scan is running, including before its first result.
            if (sampleDelay-- > 0) return;
            sampleDelay = 5;
            var npcs = Main.npc;
            if (npcs == null) return;
#if DEBUG
            NpcSamples++;
#endif
            int limit = Math.Min(Main.maxNPCs, npcs.Length);
            for (int i = 0; i < limit; i++)
            {
                var npc = npcs[i];
                if (npc == null || !npc.active || PillarHistory.Slot(npc.type) < 0) continue;
                var center = npc.Center;
                history.Observe(npc.type, (int)(center.X / 16f), (int)(center.Y / 16f));
            }
            if (restored) needSave |= history.FinishSample(Main.netMode == 0);
        }

        private void StageSave(bool retry = false)
        {
            needSave = false;
            var target = request;
            if (target.World == Guid.Empty)
            {
                transientWorld = Main.ActiveWorldFileData;
                transient = new LandmarkRecord(Array.Empty<LandmarkBox>(), history.Actual, history.ActiveMask, 0, 0);
                return;
            }
            if (!target.CanSave) return;
            // A cloud host can know its world and towers without possessing
            // a full terrain snapshot. A leave mid-scan has the same restriction:
            // carry forward the original terrain bytes' meaning and file stamp.
            bool retain = !ready || target.Partial;
            var prior = target.Guest ? null : target.Prior;
            pending = new LandmarkRecord(retain ? prior?.Terrain ?? Array.Empty<LandmarkBox>() : Terrain,
                history.Actual, history.ActiveMask, retain ? prior?.Length ?? 0 : target.Length,
                retain ? prior?.Signature ?? 0 : target.Signature);
            version++;
            if (!retry) retries = retryDelay = 0;
#if DEBUG
            Saves++;
#endif
        }

        // A pending snapshot outlives admission. Vertical animation alone does
        // not start a new write but is folded into a retry or final snapshot.
        private void SubmitSave(bool final)
        {
            var receipt = request.LastSave;
            if (receipt != null && receipt.Status == LandmarkSaveStatus.Failed) { pending = null; return; }
            if (receipt != null && !ReferenceEquals(receipt, seen))
            {
                seen = receipt;
                sending = false;
                if (receipt.Status == LandmarkSaveStatus.Saved)
                {
                    savedPillars = receipt.Record.Pillars;
                    savedActive = receipt.Record.Active;
                    if (receipt.Version == version) { pending = null; return; }
                }
                else if (receipt.Version == version) { retries++; retryDelay = 30; }
            }
            if (!final && (sending || retries > 2)) return;
            if (!final && retryDelay > 0) { retryDelay--; return; }
            if (!final && queueWarning && !io.Available) return;
            if ((final || queueWarning || retries != 0) &&
                (pending.Pillars != history.Actual || pending.Active != history.ActiveMask)) StageSave(retry: true);
            if (io.ScheduleSave(request, version, pending, final))
            { sending = true; queueWarning = false; }
            else
            {
                queueWarning = true;
                warning = "地标记录保存任务繁忙，最新位置尚未保存。";
            }
        }

        private void Fail(string error)
        {
            ResetReading();
            preferences.Set(preferences.Snapshot.Value & ~LandmarkPreferenceCodec.Enabled);
            feedback = error;
        }
        internal void End()
        {
            ResetReading();
            launch.Reset();
            transient = null; transientWorld = null;
        }

        private void ResetReading()
        {
            if (restored)
            {
                if (pending == null && (savedPillars != history.Actual || savedActive != history.ActiveMask) ||
                    pending != null && (pending.Pillars != history.Actual || pending.Active != history.ActiveMask)) StageSave();
                if (pending != null) SubmitSave(true);
            }
            request?.Cancel();
            request = null; history = null; scan = null; savedPillars = null;
            pending = null; seen = null; sending = queueWarning = false;
            version = retries = retryDelay = 0;
            sampleDelay = 0; ready = restored = needSave = false;
            Terrain = Array.Empty<LandmarkBox>(); feedback = null; timer.Reset();
        }
        internal void Stop(int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            End(); launch.Dispose(); preferences.Stop(milliseconds);
            io.Stop(Math.Max(0, milliseconds - (int)clock.ElapsedMilliseconds));
        }
    }
}
