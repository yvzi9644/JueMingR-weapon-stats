using System;
using System.Diagnostics;
using System.IO;
using JueMingR.Features.WeaponStats;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Runtime;
using JueMingR.Platform.Settings;
using Terraria;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal interface IWeaponStatsControls
    {
        bool CanConfigure { get; }
        bool Enabled { get; }
        void SetEnabled(bool enabled);
        bool WhipSwitchEnabled { get; }
        void SetWhipSwitchEnabled(bool enabled);
        void OpenWhipConfig();
        string UnavailableReason { get; }
    }

    // Session-scoped host owner for the Weapon Stats & Attack-Speed Threshold HUD
    // and the companion Auto Whip Switcher.
    internal sealed class HostWeaponStats : IWeaponStatsControls, IRuntimeFeature
    {
        private readonly PreferenceDocument<WeaponStatsPreferences> preferences;
        private readonly PreferenceDocument<WindowPosition> position;
        private readonly WeaponStatsTracker tracker = new WeaponStatsTracker();
        private readonly Stopwatch startup = Stopwatch.StartNew();
        private WindowPosition draftPosition;
        private int? draftUiScaleXPercent;
        private int? draftUiScaleYPercent;
        private bool stopping;
        private bool hudFailed;

        internal readonly WeaponStatsHud Hud;
        internal readonly WhipAutoSwitcher WhipSwitcher = new WhipAutoSwitcher();
        internal readonly WhipSwitchConfigPanel WhipConfigPanel;
        internal WeaponStatsViewModel CurrentViewModel { get; private set; }

        internal HostWeaponStats(string gameDirectory)
        {
            string config = Path.Combine(gameDirectory, "JueMingRData", "config");
            preferences = new PreferenceDocument<WeaponStatsPreferences>(
                new AtomicFileDocument(Path.Combine(config, "features", "weapon-stats.json"), 65536, true),
                new WeaponStatsPreferenceCodec(),
                WeaponStatsPreferences.Default);
            position = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "weapon-stats-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            Hud = new WeaponStatsHud(this);
            WhipConfigPanel = new WhipSwitchConfigPanel(this);
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }

        internal PreferenceSnapshot<WeaponStatsPreferences> Preferences
        {
            get { return preferences.Snapshot; }
        }

        public bool Enabled
        {
            get { return Preferences.Value.Enabled; }
        }

        public bool WhipSwitchEnabled
        {
            get { return Preferences.Value.WhipSwitchEnabled; }
        }

        internal int WhipSwitchEveryHits
        {
            get { return Preferences.Value.WhipSwitchEveryHits; }
        }

        internal string WhipCycle
        {
            get { return Preferences.Value.WhipCycle; }
        }

        internal bool WhipReturnToFirst
        {
            get { return Preferences.Value.WhipReturnToFirst; }
        }

        public bool CanConfigure
        {
            get { return !stopping && Preferences.IsLoaded && !hudFailed; }
        }

        public string UnavailableReason
        {
            get
            {
                if (hudFailed) return "伤害数值面板发生显示异常，本次会话已停用。";
                if (!Preferences.IsLoaded) return "正在加载伤害数值面板设置。";
                return null;
            }
        }

        internal WindowPosition ActivePosition
        {
            get { return draftPosition ?? position.Snapshot.Value; }
        }

        internal int ActiveUiScaleXPercent
        {
            get { return draftUiScaleXPercent ?? Preferences.Value.UiScaleXPercent; }
        }

        internal int ActiveUiScaleYPercent
        {
            get { return draftUiScaleYPercent ?? Preferences.Value.UiScaleYPercent; }
        }

        internal void SetDraftUiScale(int xPercent, int yPercent)
        {
            draftUiScaleXPercent = WeaponStatsPreferences.ClampScale(xPercent);
            draftUiScaleYPercent = WeaponStatsPreferences.ClampScale(yPercent);
        }

        internal void SaveUiScale(int xPercent, int yPercent)
        {
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithUiScalePercent(xPercent, yPercent));
        }

        public void SetEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithEnabled(enabled));
            if (enabled)
            {
                tracker.EnsureHook();
            }
            else
            {
                Hud.Clear();
                CurrentViewModel = null;
            }
        }

        public void SetWhipSwitchEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSwitchEnabled(enabled));
            if (!enabled)
            {
                WhipSwitcher.Reset();
            }
        }

        internal void SetWhipCycle(string cycle)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipCycle(cycle));
            WhipSwitcher.Reset();
        }

        internal void SetWhipReturnToFirst(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipReturnToFirst(value));
        }

        public void OpenWhipConfig()
        {
            if (!CanConfigure) return;
            WhipConfigPanel.Open();
        }

        internal void ToggleCollapsed()
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithCollapsed(!Preferences.Value.Collapsed));
        }

        internal void ToggleSourcesExpanded()
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithSourcesExpanded(!Preferences.Value.SourcesExpanded));
        }

        internal void SetDraftPosition(WindowPosition draft)
        {
            draftPosition = draft;
        }

        internal void SavePosition(WindowPosition saved)
        {
            draftPosition = null;
            if (!stopping && position.Snapshot.IsLoaded && saved != null)
            {
                position.Set(saved);
            }
        }

        internal void PollPreferences()
        {
            if (startup.ElapsedMilliseconds >= 2000)
            {
                if (!Preferences.IsLoaded) preferences.AbandonSlowLoad();
                if (!position.Snapshot.IsLoaded) position.AbandonSlowLoad();
            }
        }

        public void OnSessionStarted()
        {
            hudFailed = false;
            draftPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            CurrentViewModel = null;
            Hud.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
            if (Enabled) tracker.EnsureHook();
        }

        public void OnSessionEnded()
        {
            draftPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            CurrentViewModel = null;
            Hud.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
        }

        public void Update(ulong tick)
        {
            if (hudFailed || !Enabled || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI || Main.gamePaused)
            {
                if (Hud.Visible) Hud.Clear();
                return;
            }

            tracker.EnsureHook();

            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            tracker.SampleTick(player);

            // Recompute panel stats every 3 ticks (~20Hz) for crisp feedback with minimal overhead
            if (CurrentViewModel == null || tick % 3 == 0)
            {
                WeaponObservationSnapshot snapshot;
                if (WeaponStatsObservationReader.TryRead(player, tracker, out snapshot))
                {
                    CurrentViewModel = WeaponStatsCalculator.Compute(snapshot);
                }
                else
                {
                    CurrentViewModel = null;
                }
            }
        }

        public void FailClosed()
        {
            draftPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            CurrentViewModel = null;
            Hud.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
        }

        internal void DisplayFailed()
        {
            hudFailed = true;
            FailClosed();
        }

        private void OnExit(object sender, EventArgs args)
        {
            AppDomain.CurrentDomain.ProcessExit -= OnExit;
            stopping = true;
            var budget = Stopwatch.StartNew();
            preferences.Stop(500);
            position.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
        }
    }
}
