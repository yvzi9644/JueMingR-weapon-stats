using System;
using System.Diagnostics;
using System.IO;
using JueMingR.Features.WeaponStats;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Runtime;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.Hotkeys;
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
        bool BossDebuffEnabled { get; }
        void SetBossDebuffEnabled(bool enabled);
        void OpenBossDebuffConfig();
        string UnavailableReason { get; }
    }

    // Session-scoped host owner for the Weapon Stats & Attack-Speed Threshold HUD,
    // the companion Auto Whip Switcher, and Boss Debuff Countdown + Offhand Refresh.
    internal sealed class HostWeaponStats : IWeaponStatsControls, IRuntimeFeature
    {
        private readonly PreferenceDocument<WeaponStatsPreferences> preferences;
        private readonly PreferenceDocument<WindowPosition> position;
        private readonly PreferenceDocument<WindowPosition> debuffPosition;
        private readonly WeaponStatsTracker tracker = new WeaponStatsTracker();
        private readonly BossDebuffTracker debuffTracker = new BossDebuffTracker();
        private readonly Stopwatch startup = Stopwatch.StartNew();
        private WindowPosition draftPosition;
        private WindowPosition draftDebuffPosition;
        private int? draftUiScaleXPercent;
        private int? draftUiScaleYPercent;
        private bool stopping;
        private bool hudFailed;

        internal readonly WeaponStatsHud Hud;
        internal readonly WhipAutoSwitcher WhipSwitcher = new WhipAutoSwitcher();
        internal readonly WhipSwitchConfigPanel WhipConfigPanel;
        internal readonly OffhandDebuffTrigger OffhandTrigger = new OffhandDebuffTrigger();
        internal readonly BossDebuffHud BossDebuffHud;
        internal readonly BossDebuffConfigPanel BossDebuffConfigPanel;

        internal WeaponStatsViewModel CurrentViewModel { get; private set; }
        internal BossDebuffViewModel CurrentDebuffViewModel { get; private set; }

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
            debuffPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "boss-debuff-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            Hud = new WeaponStatsHud(this);
            WhipConfigPanel = new WhipSwitchConfigPanel(this);
            BossDebuffHud = new BossDebuffHud(this);
            BossDebuffConfigPanel = new BossDebuffConfigPanel(this);
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }

        internal void Register(HotkeyRegistry registry, HotkeyStateFeedback feedback)
        {
            if (registry == null) return;

            Action toggleStats = () => { if (CanConfigure) SetEnabled(!Enabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.ActionId,
                "伤害数值面板",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleStats : feedback.Immediate(WeaponStatsControls.ActionId, "伤害数值面板", toggleStats, () => Enabled ? 1 : 0, () => CanConfigure)));

            Action toggleWhip = () => { if (CanConfigure) SetWhipSwitchEnabled(!WhipSwitchEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.WhipActionId,
                "自动切鞭",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleWhip : feedback.Immediate(WeaponStatsControls.WhipActionId, "自动切鞭", toggleWhip, () => WhipSwitchEnabled ? 1 : 0, () => CanConfigure)));

            registry.Register(new HotkeyAction(
                WeaponStatsControls.BossDebuffApplyActionId,
                "一键补挂减益",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                TriggerOffhandDebuffFromHotkey));
        }

        internal void TriggerOffhandDebuffFromHotkey()
        {
            if (!CanConfigure) return;
            OffhandTrigger.RequestManualTrigger();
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

        public bool BossDebuffEnabled
        {
            get { return Preferences.Value.BossDebuffEnabled; }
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

        internal WindowPosition ActiveDebuffPosition
        {
            get { return draftDebuffPosition ?? debuffPosition.Snapshot.Value; }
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
            BossDebuffConfigPanel.Close();
            WhipConfigPanel.Open();
        }

        public void SetBossDebuffEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffEnabled(enabled));
            if (!enabled)
            {
                BossDebuffHud.Clear();
                debuffTracker.Clear();
                CurrentDebuffViewModel = null;
            }
        }

        internal void SetOffhandDebuffSlot(int slot)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithOffhandDebuffSlot(slot));
        }

        internal void ToggleOffhandDebuffMask(int buffId)
        {
            if (!CanConfigure) return;
            int next = BossDebuffCatalog.ToggleMaskBit(Preferences.Value.OffhandDebuffMask, buffId);
            preferences.Set(Preferences.Value.WithOffhandDebuffMask(next));
        }

        internal void SetOffhandDebuffBuffId(int buffId)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithOffhandDebuffBuffId(buffId));
        }

        internal void SetOffhandAutoRefresh(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithOffhandAutoRefresh(value));
        }

        internal void SetOffhandThresholdSeconds(int seconds)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithOffhandThresholdSeconds(seconds));
        }

        internal void SetBossDebuffMultiPartMode(int mode)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffMultiPartMode(mode));
        }

        internal void SetBossDebuffTrackRegularMobs(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffTrackRegularMobs(value));
        }

        internal void SetBossDebuffTrackWhipTags(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffTrackWhipTags(value));
        }

        public void OpenBossDebuffConfig()
        {
            if (!CanConfigure) return;
            WhipConfigPanel.Close();
            BossDebuffConfigPanel.Open();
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

        internal void SetDraftDebuffPosition(WindowPosition draft)
        {
            draftDebuffPosition = draft;
        }

        internal void SaveDebuffPosition(WindowPosition saved)
        {
            draftDebuffPosition = null;
            if (!stopping && debuffPosition.Snapshot.IsLoaded && saved != null)
            {
                debuffPosition.Set(saved);
            }
        }

        internal void PollPreferences()
        {
            if (startup.ElapsedMilliseconds >= 2000)
            {
                if (!Preferences.IsLoaded) preferences.AbandonSlowLoad();
                if (!position.Snapshot.IsLoaded) position.AbandonSlowLoad();
                if (!debuffPosition.Snapshot.IsLoaded) debuffPosition.AbandonSlowLoad();
            }
        }

        public void OnSessionStarted()
        {
            hudFailed = false;
            draftPosition = null;
            draftDebuffPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            debuffTracker.Clear();
            CurrentViewModel = null;
            CurrentDebuffViewModel = null;
            Hud.Clear();
            BossDebuffHud.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
            OffhandTrigger.Reset();
            BossDebuffConfigPanel.Close();
            if (Enabled) tracker.EnsureHook();
        }

        public void OnSessionEnded()
        {
            draftPosition = null;
            draftDebuffPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            debuffTracker.Clear();
            CurrentViewModel = null;
            CurrentDebuffViewModel = null;
            Hud.Clear();
            BossDebuffHud.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
            OffhandTrigger.Reset();
            BossDebuffConfigPanel.Close();
        }

        public void Update(ulong tick)
        {
            if (hudFailed || Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI || Main.gamePaused)
            {
                if (Hud.Visible) Hud.Clear();
                if (BossDebuffHud.Visible) BossDebuffHud.Clear();
                return;
            }

            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            if (Enabled)
            {
                tracker.EnsureHook();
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
            else if (Hud.Visible)
            {
                Hud.Clear();
            }

            if (BossDebuffEnabled || BossDebuffConfigPanel.Visible)
            {
                if (CurrentDebuffViewModel == null || tick % 2 == 0)
                {
                    CurrentDebuffViewModel = debuffTracker.Sample(player, Preferences.Value, OffhandTrigger.StatusText);
                }
            }
            else if (BossDebuffHud.Visible)
            {
                BossDebuffHud.Clear();
            }
        }

        public void FailClosed()
        {
            draftPosition = null;
            draftDebuffPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            debuffTracker.Clear();
            CurrentViewModel = null;
            CurrentDebuffViewModel = null;
            Hud.Clear();
            BossDebuffHud.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
            OffhandTrigger.Reset();
            BossDebuffConfigPanel.Close();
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
            debuffPosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
        }
    }
}
