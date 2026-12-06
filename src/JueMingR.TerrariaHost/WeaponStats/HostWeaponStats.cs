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
        bool HoverDpsPreviewEnabled { get; }
        void SetHoverDpsPreviewEnabled(bool enabled);
        bool BossRefHudEnabled { get; }
        void SetBossRefHudEnabled(bool enabled);
        bool SpawnZoneEnabled { get; }
        void SetSpawnZoneEnabled(bool enabled);
        bool PlayerMicroBarsEnabled { get; }
        void SetPlayerMicroBarsEnabled(bool enabled);
        bool FarmStatsEnabled { get; }
        void SetFarmStatsEnabled(bool enabled);
        bool BossTacticalHudEnabled { get; }
        void SetBossTacticalHudEnabled(bool enabled);
        string UnavailableReason { get; }
    }

    // Session-scoped host owner for the Weapon Stats & Attack-Speed Threshold HUD,
    // the companion Auto Whip Switcher, and Boss Debuff Countdown + Offhand Refresh.
    internal sealed class HostWeaponStats : IWeaponStatsControls, IRuntimeFeature
    {
        private readonly PreferenceDocument<WeaponStatsPreferences> preferences;
        private readonly PreferenceDocument<WindowPosition> position;
        private readonly PreferenceDocument<WindowPosition> debuffPosition;
        private readonly PreferenceDocument<WindowPosition> bossRefPosition;
        private readonly PreferenceDocument<WindowPosition> spawnZonePosition;
        private readonly PreferenceDocument<WindowPosition> farmStatsPosition;
        private readonly WeaponStatsTracker tracker = new WeaponStatsTracker();
        private readonly BossDebuffTracker debuffTracker = new BossDebuffTracker();
        private readonly HoverDpsPreviewTracker hoverTracker = new HoverDpsPreviewTracker();
        private readonly Stopwatch startup = Stopwatch.StartNew();
        private WindowPosition draftPosition;
        private WindowPosition draftDebuffPosition;
        private WindowPosition draftBossRefPosition;
        private WindowPosition draftSpawnZonePosition;
        private WindowPosition draftFarmStatsPosition;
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
        internal readonly HoverDpsPreviewHud HoverDpsPreviewHud;
        internal readonly BossDamageRefHud BossDamageRefHud;
        internal readonly SpawnZoneOverlayHud SpawnZoneHud;
        internal readonly FarmStatsHud FarmStatsHud;
        internal readonly BossTacticalHud BossTacticalHud;
        internal readonly VanillaHousingAssistantHud HousingAssistantHud = new VanillaHousingAssistantHud();

        internal WeaponStatsViewModel CurrentViewModel { get; private set; }
        internal BossDebuffViewModel CurrentDebuffViewModel { get; private set; }
        internal HoverDpsPreviewViewModel CurrentHoverPreview { get; private set; }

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
                new AtomicFileDocument(Path.Combine(config, "boss-debuff-dock-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            bossRefPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "boss-damage-ref-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            spawnZonePosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "spawn-zone-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            farmStatsPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "farm-stats-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            Hud = new WeaponStatsHud(this);
            WhipConfigPanel = new WhipSwitchConfigPanel(this);
            BossDebuffHud = new BossDebuffHud(this);
            BossDebuffConfigPanel = new BossDebuffConfigPanel(this);
            HoverDpsPreviewHud = new HoverDpsPreviewHud(this);
            BossDamageRefHud = new BossDamageRefHud(this);
            SpawnZoneHud = new SpawnZoneOverlayHud(this);
            FarmStatsHud = new FarmStatsHud(this);
            BossTacticalHud = new BossTacticalHud(this);
            OffhandTrigger.OnLocalBuffCast = debuffTracker.NotifyLocalOffhandCast;
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }

        internal void Register(HotkeyRegistry registry, HotkeyStateFeedback feedback)
        {
            if (registry == null) return;

            Action toggleStats = () => { if (CanConfigure) SetEnabled(!Enabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.ActionId,
                "数值统计",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleStats : feedback.Immediate(WeaponStatsControls.ActionId, "数值统计", toggleStats, () => Enabled ? 1 : 0, () => CanConfigure)));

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

            Action toggleBossRef = () => { if (CanConfigure) SetBossRefHudEnabled(!BossRefHudEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.BossRefActionId,
                "Boss承伤参考",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleBossRef : feedback.Immediate(WeaponStatsControls.BossRefActionId, "Boss承伤参考", toggleBossRef, () => BossRefHudEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleSpawnZone = () => { if (CanConfigure) SetSpawnZoneEnabled(!SpawnZoneEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.SpawnZoneActionId,
                "MiniHUD 视界",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleSpawnZone : feedback.Immediate(WeaponStatsControls.SpawnZoneActionId, "MiniHUD 视界", toggleSpawnZone, () => SpawnZoneEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleMicroBars = () => { if (CanConfigure) SetPlayerMicroBarsEnabled(!PlayerMicroBarsEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.PlayerMicroBarsActionId,
                "人物微状态条",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleMicroBars : feedback.Immediate(WeaponStatsControls.PlayerMicroBarsActionId, "人物微状态条", toggleMicroBars, () => PlayerMicroBarsEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleFarmStats = () => { if (CanConfigure) SetFarmStatsEnabled(!FarmStatsEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.FarmStatsActionId,
                "刷怪场效率",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleFarmStats : feedback.Immediate(WeaponStatsControls.FarmStatsActionId, "刷怪场效率", toggleFarmStats, () => FarmStatsEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleBossTactical = () => { if (CanConfigure) SetBossTacticalHudEnabled(!BossTacticalHudEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.BossTacticalActionId,
                "Boss战况条",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleBossTactical : feedback.Immediate(WeaponStatsControls.BossTacticalActionId, "Boss战况条", toggleBossTactical, () => BossTacticalHudEnabled ? 1 : 0, () => CanConfigure)));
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

        public bool HoverDpsPreviewEnabled
        {
            get { return Preferences.Value.HoverDpsPreviewEnabled; }
        }

        public bool BossRefHudEnabled
        {
            get { return Preferences.Value.BossRefHudEnabled; }
        }

        internal bool BossRefHudCollapsed
        {
            get { return Preferences.Value.BossRefHudCollapsed; }
        }

        internal WindowPosition CurrentBossRefPosition
        {
            get { return draftBossRefPosition ?? bossRefPosition.Snapshot.Value; }
        }

        public bool SpawnZoneEnabled
        {
            get { return Preferences.Value.SpawnZoneEnabled; }
        }

        public bool PlayerMicroBarsEnabled
        {
            get { return Preferences.Value.PlayerMicroBarsEnabled; }
        }

        public void SetPlayerMicroBarsEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithPlayerMicroBarsEnabled(enabled));
        }

        public bool FarmStatsEnabled
        {
            get { return Preferences.Value.FarmStatsEnabled; }
        }

        internal WindowPosition CurrentFarmStatsPosition
        {
            get { return draftFarmStatsPosition ?? farmStatsPosition.Snapshot.Value; }
        }

        public void SetFarmStatsEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithFarmStatsEnabled(enabled));
            if (!enabled)
            {
                FarmStatsHud.Clear();
            }
        }

        internal void SetDraftFarmStatsPosition(WindowPosition draft)
        {
            draftFarmStatsPosition = draft;
        }

        internal void SaveFarmStatsPosition(WindowPosition saved)
        {
            draftFarmStatsPosition = null;
            if (!stopping && farmStatsPosition.Snapshot.IsLoaded && saved != null)
            {
                farmStatsPosition.Set(saved);
            }
        }

        public bool BossTacticalHudEnabled
        {
            get { return Preferences.Value.BossTacticalHudEnabled; }
        }

        public void SetBossTacticalHudEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossTacticalHudEnabled(enabled));
            if (!enabled)
            {
                BossTacticalHud.Clear();
            }
        }

        internal WindowPosition CurrentSpawnZonePosition
        {
            get { return draftSpawnZonePosition ?? spawnZonePosition.Snapshot.Value; }
        }

        public void SetSpawnZoneEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithSpawnZoneEnabled(enabled));
            if (!enabled)
            {
                SpawnZoneHud.Clear();
            }
        }

        internal void ToggleSpawnZoneLayer(int layerBit)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.ToggleSpawnZoneLayer(layerBit));
        }

        internal void SetDraftSpawnZonePosition(WindowPosition draft)
        {
            draftSpawnZonePosition = draft;
        }

        internal void SaveSpawnZonePosition(WindowPosition saved)
        {
            draftSpawnZonePosition = null;
            if (!stopping && spawnZonePosition.Snapshot.IsLoaded && saved != null)
            {
                spawnZonePosition.Set(saved);
            }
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
                if (hudFailed) return "数值统计发生显示异常，本次会话已停用。";
                if (!Preferences.IsLoaded) return "正在加载数值统计设置。";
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
            BossDamageRefHud.Clear();
            SpawnZoneHud.Clear();
            FarmStatsHud.Clear();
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

        internal void SetBossDebuffFollowBossHead(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffFollowBossHead(value));
        }

        internal void SetBossDebuffScalePercent(int value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffScalePercent(value));
        }

        internal void SetBossDebuffOpacityPercent(int value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffOpacityPercent(value));
        }

        internal void SetBossDebuffShowFrame(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossDebuffShowFrame(value));
        }

        public void OpenBossDebuffConfig()
        {
            if (!CanConfigure) return;
            WhipConfigPanel.Close();
            BossDebuffConfigPanel.Open();
        }

        public void SetHoverDpsPreviewEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithHoverDpsPreviewEnabled(enabled));
            if (!enabled)
            {
                hoverTracker.Clear();
                CurrentHoverPreview = null;
            }
        }

        public void SetBossRefHudEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossRefHudEnabled(enabled));
            if (!enabled)
            {
                BossDamageRefHud.Clear();
            SpawnZoneHud.Clear();
            FarmStatsHud.Clear();
            }
        }

        internal void ToggleBossRefHudCollapsed()
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossRefHudCollapsed(!Preferences.Value.BossRefHudCollapsed));
        }

        internal void SetBossRefPresetIndex(int index)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithBossRefPresetIndex(index));
        }

        internal void SetDraftBossRefPosition(WindowPosition value)
        {
            draftBossRefPosition = value;
        }

        internal void SaveBossRefPosition(WindowPosition value)
        {
            draftBossRefPosition = null;
            draftSpawnZonePosition = null;
            draftFarmStatsPosition = null;
            if (!stopping && bossRefPosition.Snapshot.IsLoaded && value != null)
            {
                bossRefPosition.Set(value);
            }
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

        internal void ToggleSectionCollapsed(int sectionBit)
        {
            if (!CanConfigure) return;
            int next = Preferences.Value.CollapsedSectionsMask ^ sectionBit;
            preferences.Set(Preferences.Value.WithCollapsedSectionsMask(next));
        }

        internal void CycleBossRefPreset(int delta)
        {
            if (!CanConfigure) return;
            int total = WeaponStatsPreferences.MaxBossRefPresetIndex + 1;
            int cur = Preferences.Value.BossRefPresetIndex;
            int next = (cur + delta) % total;
            if (next < 0) next += total;
            preferences.Set(Preferences.Value.WithBossRefPresetIndex(next));
        }

        internal void ResetBossRefPresetAuto()
        {
            if (!CanConfigure) return;
            if (Preferences.Value.BossRefPresetIndex != 0)
            {
                preferences.Set(Preferences.Value.WithBossRefPresetIndex(0));
            }
        }

        internal void ToggleBossRefFtwMode(bool isWorldFtw)
        {
            if (!CanConfigure) return;
            int cur = Preferences.Value.BossRefFtwMode;
            int next;
            if (isWorldFtw)
            {
                next = cur == 2 ? 0 : 2;
            }
            else
            {
                next = cur == 1 ? 0 : 1;
            }
            preferences.Set(Preferences.Value.WithBossRefFtwMode(next));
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
            draftBossRefPosition = null;
            draftSpawnZonePosition = null;
            draftFarmStatsPosition = null;
            if (!stopping && debuffPosition.Snapshot.IsLoaded && saved != null)
            {
                debuffPosition.Set(saved);
            }
        }

        internal void ResetDebuffPosition()
        {
            draftDebuffPosition = null;
            if (!stopping && debuffPosition.Snapshot.IsLoaded)
            {
                debuffPosition.Set(null);
            }
        }

        internal void PollPreferences()
        {
            if (startup.ElapsedMilliseconds >= 2000)
            {
                if (!Preferences.IsLoaded) preferences.AbandonSlowLoad();
                if (!position.Snapshot.IsLoaded) position.AbandonSlowLoad();
                if (!debuffPosition.Snapshot.IsLoaded) debuffPosition.AbandonSlowLoad();
                if (!bossRefPosition.Snapshot.IsLoaded) bossRefPosition.AbandonSlowLoad();
                if (!spawnZonePosition.Snapshot.IsLoaded) spawnZonePosition.AbandonSlowLoad();
                if (!farmStatsPosition.Snapshot.IsLoaded) farmStatsPosition.AbandonSlowLoad();
            }
        }

        public void OnSessionStarted()
        {
            hudFailed = false;
            draftPosition = null;
            draftDebuffPosition = null;
            draftBossRefPosition = null;
            draftSpawnZonePosition = null;
            draftFarmStatsPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            debuffTracker.Clear();
            hoverTracker.Clear();
            CurrentViewModel = null;
            CurrentDebuffViewModel = null;
            CurrentHoverPreview = null;
            Hud.Clear();
            BossDebuffHud.Clear();
            BossDamageRefHud.Clear();
            SpawnZoneHud.Clear();
            FarmStatsHud.Clear();
            BossTacticalHud.Clear();
            HousingAssistantHud.Clear();
            SpawnZoneHud.ResetAnchor();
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
            draftBossRefPosition = null;
            draftSpawnZonePosition = null;
            draftFarmStatsPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            debuffTracker.Clear();
            hoverTracker.Clear();
            CurrentViewModel = null;
            CurrentDebuffViewModel = null;
            CurrentHoverPreview = null;
            Hud.Clear();
            BossDebuffHud.Clear();
            BossDamageRefHud.Clear();
            SpawnZoneHud.Clear();
            FarmStatsHud.Clear();
            BossTacticalHud.Clear();
            HousingAssistantHud.Clear();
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
                if (BossDamageRefHud.Visible) BossDamageRefHud.Clear();
                if (SpawnZoneHud.Visible) SpawnZoneHud.Clear();
                if (FarmStatsHud.Visible) FarmStatsHud.Clear();
                if (BossTacticalHud.Visible) BossTacticalHud.Clear();
                if (HousingAssistantHud.Visible) HousingAssistantHud.Clear();
                return;
            }

            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            WeaponObservationSnapshot latestSnapshot = null;
            if (Enabled)
            {
                tracker.EnsureHook();
                tracker.SampleTick(player);
            }
            else if (Hud.Visible)
            {
                Hud.Clear();
            }

            if (Enabled || BossRefHudEnabled)
            {
                // Recompute stats every 3 ticks (~20Hz) for crisp feedback with minimal overhead
                if (CurrentViewModel == null || tick % 3 == 0)
                {
                    WeaponObservationSnapshot snapshot;
                    if (WeaponStatsObservationReader.TryRead(player, tracker, out snapshot, Preferences.Value.BossRefPresetIndex, Preferences.Value.BossRefFtwMode))
                    {
                        latestSnapshot = snapshot;
                        CurrentViewModel = WeaponStatsCalculator.Compute(snapshot);
                    }
                    else
                    {
                        CurrentViewModel = null;
                    }
                }
            }
            else
            {
                CurrentViewModel = null;
            }

            if (!BossRefHudEnabled && BossDamageRefHud.Visible)
            {
                BossDamageRefHud.Clear();
            SpawnZoneHud.Clear();
            FarmStatsHud.Clear();
            }

            if (HoverDpsPreviewEnabled && Main.HoverItem != null && !Main.HoverItem.IsAir && Main.HoverItem.type > 0)
            {
                if (latestSnapshot == null)
                {
                    WeaponStatsObservationReader.TryRead(player, tracker, out latestSnapshot, Preferences.Value.BossRefPresetIndex, Preferences.Value.BossRefFtwMode);
                }
                CurrentHoverPreview = hoverTracker.Sample(player, latestSnapshot, tick);
            }
            else if (CurrentHoverPreview != null)
            {
                CurrentHoverPreview = null;
                hoverTracker.Clear();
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

            if (BossTacticalHudEnabled)
            {
                BossTacticalHud.SampleTick(player);
            }
            else if (BossTacticalHud.Visible)
            {
                BossTacticalHud.Clear();
            }
        }

        public void FailClosed()
        {
            draftPosition = null;
            draftDebuffPosition = null;
            draftBossRefPosition = null;
            draftSpawnZonePosition = null;
            draftFarmStatsPosition = null;
            draftUiScaleXPercent = null;
            draftUiScaleYPercent = null;
            tracker.Clear();
            debuffTracker.Clear();
            hoverTracker.Clear();
            CurrentViewModel = null;
            CurrentDebuffViewModel = null;
            CurrentHoverPreview = null;
            Hud.Clear();
            BossDebuffHud.Clear();
            BossDamageRefHud.Clear();
            SpawnZoneHud.Clear();
            FarmStatsHud.Clear();
            BossTacticalHud.Clear();
            HousingAssistantHud.Clear();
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
            bossRefPosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
        }
    }
}
