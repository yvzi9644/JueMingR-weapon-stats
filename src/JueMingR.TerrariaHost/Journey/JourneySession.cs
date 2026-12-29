using System;
using System.Threading;
using JueMingR.Features.HiddenFeatures;
using JueMingR.Features.Journey;
using JueMingR.Platform.Runtime;
using JueMingR.TerrariaHost.F5;
using Terraria;

namespace JueMingR.TerrariaHost.Journey
{
    internal sealed class JourneySession : IJourneyControls, IRuntimeFeature
    {
        private readonly SingleFeatureRuntime runtime;
        private readonly HiddenFeatureAccess access;
        private readonly Func<bool> nativeInput;
        private readonly JourneyActivation state = new JourneyActivation();
        private long generation;
        private JourneyPowers baseline;
        private JourneyResearch research;
        private bool ready;
        internal Exception SetupError { get; private set; }
        internal F5.F5FailureReport FaultReport { get; set; }
        public string LastFailure { get; private set; }
        public bool Enabled { get { return state.Active; } }
        public bool IsActive { get { return state.Active && MatchesCurrent(); } }
        public bool IsMenuOpen { get { return Main.LocalPlayer != null && Main.CreativeMenu.Enabled && Main.playerInventory && !Main.CreativeMenu.Blocked; } }
        public bool CanEnable { get { return UnavailableReason == null; } }
        public string UnavailableReason
        {
            get
            {
                if (!ready || state.Failed) return "旅行菜单暂不可用。";
                if (!access.IsUnlocked) return "旅行菜单尚未解锁。";
                if (!runtime.IsSessionActive || Main.gameMenu || WorldGen.isGeneratingOrLoadingWorld)
                    return "请先进入世界并等待加载完成。";
                if (Main.ServerSideCharacter) return "旅行菜单暂不支持服务端角色。";
                var player = Main.LocalPlayer;
                if (player == null || !player.active || Main.ActivePlayerFileData == null || Main.ActiveWorldFileData == null ||
                    !ReferenceEquals(Main.ActivePlayerFileData.Player, player)) return "角色或世界尚未就绪。";
                // Cloud providers are left untouched. This candidate admits
                // local files only until a real provider's output is verified.
                // A connected world's descriptor comes from vanilla's world
                // packet, not a local file/provider owned by this client.
                if (Main.ActivePlayerFileData.IsCloudSave || Main.netMode == 0 && Main.ActiveWorldFileData.IsCloudSave)
                    return "旅行菜单暂不支持云存档。";
                if (!IsActive && JourneyHooks.UnprotectedSaveInFlight) return "正在保存，请稍后开启旅行菜单。";
                if (player.dead || Main.blockInput || Main.CreativeMenu.Blocked) return "请先结束当前交互。";
                return null;
            }
        }

        internal JourneySession(SingleFeatureRuntime runtime, HiddenFeatureAccess access, Func<bool> nativeInput = null)
        {
            this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            this.access = access ?? throw new ArgumentNullException(nameof(access));
            this.nativeInput = nativeInput ?? (() => false);
            try { JourneyHooks.Install(this); ready = true; }
            catch (Exception error) { SetupError = error; LastFailure = "旅行菜单暂不可用，原版操作不受影响。"; state.Fail(); }
        }

        public bool SetEnabled(bool enabled)
        {
            if (!enabled) return Stop(true);
            if (IsActive) return Open();
            string unavailable = UnavailableReason;
            if (unavailable != null) { LastFailure = unavailable; return false; }
            try
            {
                var availableResearch = research ?? new JourneyResearch();
                // The preliminary UI reason may race a background save. This
                // atomic admission also covers player and nested serializers;
                // an OFF save never needs a power snapshot or an I/O wait.
                if (!JourneyHooks.TryActivateWhileNotSaving(() =>
                {
                    var captured = new JourneyPowers(Main.LocalPlayer, Main.ActivePlayerFileData, Main.ActiveWorldFileData);
                    research = availableResearch; generation = runtime.Generation;
                    Volatile.Write(ref baseline, captured);
                    state.Activate(); captured.InitializeNeutral();
                }))
                { LastFailure = "正在保存，请稍后开启旅行菜单。"; return false; }
                JourneyResearch.InvalidateMenu();
                if (!Open())
                {
                    string openingFailure = LastFailure;
                    if (Stop(true)) LastFailure = openingFailure;
                    return false;
                }
                LastFailure = null; return true;
            }
            catch (Exception error)
            {
                // A failed restoration is the remaining user-visible duty;
                // do not replace it with the less specific opening failure.
                bool restored = Stop(true);
                if (restored) LastFailure = "旅行菜单未能开启。";
                FaultReport?.Report("journey", "enable", error, restored ? "inactive" : "restore-unconfirmed");
                return false;
            }
        }
        public bool Toggle() { return SetEnabled(!state.Active); }
        public bool Open()
        {
            if (!IsActive) { LastFailure = "请先开启旅行菜单。"; return false; }
            try
            {
                JourneyResearch.EnsureMenuReady();
                if (!Main.CreativeMenu.Enabled || !Main.playerInventory || Main.CreativeMenu.Blocked) Main.LocalPlayer.ToggleCreativeMenu();
                if (!IsMenuOpen) { LastFailure = "原版旅行菜单未能打开。"; return false; }
                LastFailure = null; return true;
            }
            catch (Exception error)
            {
                LastFailure = "原版旅行菜单未能打开。";
                // Open also serves an already active session. Restoration is
                // the caller's decision and can fail independently.
                FaultReport?.Report("journey", "open", error, "open-unconfirmed");
                return false;
            }
        }
        public bool CloseMenu()
        {
            try
            {
                // Native ToggleMenu returns the research slot to its player.
                // CloseMenu only hides it and would strand that real item.
                if (Main.CreativeMenu.Enabled) Main.CreativeMenu.ToggleMenu();
                return !Main.CreativeMenu.Enabled;
            }
            catch (Exception error)
            {
                LastFailure = "旅行菜单未能收起。";
                FaultReport?.Report("journey", "close", error, "close-unconfirmed");
                return false;
            }
        }
        private bool Stop(bool restore)
        {
            var saved = Volatile.Read(ref baseline);
            if (saved == null) { state.End(); return true; }
            // Revoke read-side admission first. Existing save contexts already
            // own immutable substreams and survive this reference retirement.
            state.End();
            bool same = saved.MatchesPowerContext;
            // A reused local Player still owns its research slot after a
            // connection edge. Close that old window, but never return its
            // slot to a different Player. Personal file protection is separate
            // from restoring world controls against the strict endpoint context.
            bool samePlayer = ReferenceEquals(Main.LocalPlayer, saved.Player) && ReferenceEquals(Main.ActivePlayerFileData, saved.PlayerFile);
            bool closed = !samePlayer || CloseMenu();
            try
            {
                if (restore && same) saved.Restore();
                else if (samePlayer)
                {
                    if (restore) saved.RestorePlayer();
                    saved.RetirePendingTargets();
                }
                JourneyResearch.InvalidateMenu();
                if (!closed)
                {
                    state.Fail(); LastFailure = "旅行菜单未能收起，已停止继续开启。"; return false;
                }
                Volatile.Write(ref baseline, null);
                LastFailure = null; return true;
            }
            catch (Exception error)
            {
                // Keep the baseline if restoration failed. Saving remains
                // protected, but new enable attempts must stay unavailable.
                state.Fail(); LastFailure = "旅行能力未能完全恢复，已停止继续开启。";
                FaultReport?.Report("journey", "restore", error, "baseline-retained");
                return false;
            }
        }
        private bool MatchesCurrent()
        {
            var saved = Volatile.Read(ref baseline);
            return saved != null && runtime.IsSessionActive && generation == runtime.Generation && !Main.gameMenu && saved.MatchesPowerContext;
        }
        internal bool OwnsPlayer(Player player) { return IsActive && ReferenceEquals(player, baseline.Player); }
        internal bool OwnsTracker(Terraria.GameContent.Creative.ItemsSacrificedUnlocksTracker tracker)
        { return IsActive && ReferenceEquals(tracker, baseline.Player.creativeTracker.ItemSacrifices); }
        internal JourneyResearch Research { get { return research; } }
        internal bool CanUseNativeInput { get { return IsActive && nativeInput(); } }
        internal JourneyPowers Persistence { get { return Volatile.Read(ref baseline); } }
        internal void BeforeNativeReset(bool playerOnly)
        {
            // ResetDataForNewPlayer (also used by vanilla Deserialize/clone)
            // does not reset world powers. Return single-player borrowed world
            // controls before retirement; connected shared controls stay current.
            // Full world Reset replaces all powers itself; writing an old world
            // baseline across that load boundary would be the wrong lifetime.
            Stop(playerOnly);
            // Full Reset now owns replacement of all native powers. Even if
            // returning the research slot failed, this old world's baseline
            // must never survive and be restored by a later session-end call.
            // Already entered saves retain their own immutable SaveView bytes.
            // Player-only reset still needs a failed restoration's protection.
            if (!playerOnly) Volatile.Write(ref baseline, null);
            research = null;
        }
        public void OnSessionStarted() { }
        public void OnSessionEnded() { Stop(true); research = null; }
        public void Update(ulong updateTick) { if (state.Active && !MatchesCurrent()) Stop(true); }
        public void FailClosed() { Stop(true); state.Fail(); }
    }
}
