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
        bool HoikOverlayEnabled { get; }
        void SetHoikOverlayEnabled(bool enabled);
        int HoikOverlayOpacityPercent { get; }
        void SetHoikOverlayOpacityPercent(int percent);
        string UiThemeId { get; }
        void SetUiThemeId(string themeId);
        bool CraftTreeEnabled { get; }
        void SetCraftTreeEnabled(bool enabled);
        void OpenCraftExplorer();
        bool ChestSearchEnabled { get; }
        void SetChestSearchEnabled(bool enabled);
        bool PartyStatusEnabled { get; }
        void SetPartyStatusEnabled(bool enabled);
        bool PartyStatusLocked { get; }
        void SetPartyStatusLocked(bool locked);
        bool PartyStatusPreviewActive { get; }
        void TogglePartyStatusPreview();
        bool RareDropRadarEnabled { get; }
        void SetRareDropRadarEnabled(bool enabled);
        bool TravelingMerchantHudEnabled { get; }
        void SetTravelingMerchantHudEnabled(bool enabled);
        bool TravelingMerchantLocked { get; }
        void SetTravelingMerchantLocked(bool locked);
        bool MapWorldHintsEnabled { get; }
        void SetMapWorldHintsEnabled(bool enabled);
        bool NpcDiscountHudEnabled { get; }
        void SetNpcDiscountHudEnabled(bool enabled);
        bool WorldTimingCapsuleEnabled { get; }
        void SetWorldTimingCapsuleEnabled(bool enabled);
        bool WorldTimingCapsuleLocked { get; }
        void SetWorldTimingCapsuleLocked(bool locked);
        void OpenPixelArtConverter();
        void OpenVanityWardrobe();
        bool VfxAtmosphereEnabled { get; }
        void SetVfxAtmosphereEnabled(bool enabled);
        void OpenVfxAtmosphereWorkshop();
        bool MusicPlayerIslandVisible { get; }
        void SetMusicPlayerIslandVisible(bool visible);
        bool MusicPlayerIslandLocked { get; }
        void SetMusicPlayerIslandLocked(bool locked);
        void OpenMusicPlayerPanel();
        void OpenBaseTimelapse();
        void CaptureBaseTimelapseNow();
        void OpenArcadeHall();
        void OpenBuildLab();
        void OpenBestiaryTracker();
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
        private readonly PreferenceDocument<WindowPosition> craftTreePosition;
        private readonly PreferenceDocument<WindowPosition> chestSearchPosition;
        private readonly PreferenceDocument<WindowPosition> partyStatusPosition;
        private readonly PreferenceDocument<WindowPosition> travelingMerchantPosition;
        private readonly PreferenceDocument<WindowPosition> worldTimingPosition;
        private readonly WeaponStatsTracker tracker = new WeaponStatsTracker();
        private readonly BossDebuffTracker debuffTracker = new BossDebuffTracker();
        private readonly HoverDpsPreviewTracker hoverTracker = new HoverDpsPreviewTracker();
        private readonly Stopwatch startup = Stopwatch.StartNew();
        private WindowPosition draftPosition;
        private WindowPosition draftDebuffPosition;
        private WindowPosition draftBossRefPosition;
        private WindowPosition draftSpawnZonePosition;
        private WindowPosition draftFarmStatsPosition;
        private WindowPosition draftCraftTreePosition;
        private WindowPosition draftChestSearchPosition;
        private int? draftChestSearchScalePercent;
        private WindowPosition draftPartyStatusPosition;
        private int? draftPartyStatusScalePercent;
        private WindowPosition draftTravelingMerchantPosition;
        private WindowPosition draftWorldTimingPosition;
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
        internal readonly HoikOverlayHud HoikHud;
        internal readonly CraftTreeTrackerHud CraftTreeHud;
        internal readonly ChestSearchHud ChestSearchHud;
        internal readonly PartyStatusHud PartyStatusHud;
        internal readonly RareDropRadarHud RareDropRadarHud;
        internal readonly TravelingMerchantHud TravelingMerchantHud;
        internal readonly NpcDiscountDiagnosticHud NpcDiscountHud;
        internal readonly WorldTimingCapsuleHud WorldTimingCapsuleHud;
        internal readonly PixelArtBlueprintHud PixelArtHud;
        internal readonly VanityWardrobeHud VanityWardrobeHud;
        internal readonly VfxAtmosphereRenderer VfxAtmosphereRenderer;
        internal readonly VfxAtmosphereHud VfxAtmosphereHud;
        internal readonly MusicPlayerHud MusicPlayerHud;
        internal readonly BaseTimelapseService BaseTimelapseService;
        internal readonly BaseTimelapseHud BaseTimelapseHud;
        internal readonly ArcadeHallHud ArcadeHallHud;
        internal readonly BuildLabHud BuildLabHud;
        internal readonly BestiaryTrackerHud BestiaryTrackerHud;
        internal readonly MapWorldHintsOverlay MapWorldHintsOverlay;
        internal readonly string GameDirectory;

        internal delegate bool TryBeginPixelArtSaveDelegate(string name, Features.Blueprint.CaptureCell[] cells, int width, int height, out string error);
        internal delegate void GetPixelArtSaveStateDelegate(out bool busy, out bool succeeded, out string message);

        internal BuildComparisonSnapshot SavedBuildBaseline { get; private set; }

        internal Func<bool> GetUnifiedWhipEnabled;
        internal Action<bool> SetUnifiedWhipEnabled;
        internal Func<int, bool> CanSearchMap;
        internal Func<int, bool> SearchMap;
        internal TryBeginPixelArtSaveDelegate TryBeginPixelArtSave;
        internal GetPixelArtSaveStateDelegate GetPixelArtSaveState;
        internal Func<bool> OpenSavedPixelArtInLibrary;
        internal Func<IntPtr> GetGameWindowHandle;

        internal WeaponStatsViewModel CurrentViewModel { get; private set; }
        internal BossDebuffViewModel CurrentDebuffViewModel { get; private set; }
        internal HoverDpsPreviewViewModel CurrentHoverPreview { get; private set; }

        internal HostWeaponStats(string gameDirectory)
        {
            GameDirectory = gameDirectory;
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
            craftTreePosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "craft-tree-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            chestSearchPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "chest-search-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            partyStatusPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "party-status-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            travelingMerchantPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "traveling-merchant-window.json"), 65536, true),
                new UiPreferenceCodec(),
                null);
            worldTimingPosition = new PreferenceDocument<WindowPosition>(
                new AtomicFileDocument(Path.Combine(config, "world-timing-window.json"), 65536, true),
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
            HoikHud = new HoikOverlayHud(this);
            CraftTreeHud = new CraftTreeTrackerHud(this);
            ChestSearchHud = new ChestSearchHud(this);
            PartyStatusHud = new PartyStatusHud(this);
            RareDropRadarHud = new RareDropRadarHud(this);
            TravelingMerchantHud = new TravelingMerchantHud(this);
            NpcDiscountHud = new NpcDiscountDiagnosticHud(this);
            WorldTimingCapsuleHud = new WorldTimingCapsuleHud(this);
            PixelArtHud = new PixelArtBlueprintHud(this);
            VanityWardrobeHud = new VanityWardrobeHud(this);
            VfxAtmosphereRenderer = new VfxAtmosphereRenderer(this);
            VfxAtmosphereHud = new VfxAtmosphereHud(this);
            MusicPlayerHud = new MusicPlayerHud(this);
            BaseTimelapseService = new BaseTimelapseService(gameDirectory);
            BaseTimelapseHud = new BaseTimelapseHud(this, BaseTimelapseService);
            ArcadeHallHud = new ArcadeHallHud(this);
            BuildLabHud = new BuildLabHud(this);
            BestiaryTrackerHud = new BestiaryTrackerHud(this);
            MapWorldHintsOverlay = new MapWorldHintsOverlay(this);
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

            Action toggleHoik = () => { if (CanConfigure) SetHoikOverlayEnabled(!HoikOverlayEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.HoikOverlayActionId,
                "Hoik斜坡方向",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleHoik : feedback.Immediate(WeaponStatsControls.HoikOverlayActionId, "Hoik斜坡方向", toggleHoik, () => HoikOverlayEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleCraftTree = () => { if (CanConfigure) CraftTreeHud.ToggleExplorerOrFeature(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.CraftTreeActionId,
                "合成百科与钉选",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                toggleCraftTree));

            Action pinHoveredCraft = () => { if (CanConfigure) CraftTreeHud.PinHoveredOrShowFeedback(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.CraftTreePinHoverActionId,
                "一键钉住悬停物",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                pinHoveredCraft));

            Action searchHoveredChest = () =>
            {
                if (!CanConfigure) return;
                int id = CraftTreeHud.ResolveHoveredItemIdForExternal(true);
                ChestSearchHud.SearchItem(id);
            };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.ChestSearchActionId,
                "箱内寻物导航",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                searchHoveredChest));

            Action togglePartyStatus = () => { if (CanConfigure) SetPartyStatusEnabled(!PartyStatusEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.PartyStatusActionId,
                "小队状态栏",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? togglePartyStatus : feedback.Immediate(WeaponStatsControls.PartyStatusActionId, "小队状态栏", togglePartyStatus, () => PartyStatusEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleRareDrop = () => { if (CanConfigure) SetRareDropRadarEnabled(!RareDropRadarEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.RareDropRadarActionId,
                "稀有掉落雷达",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleRareDrop : feedback.Immediate(WeaponStatsControls.RareDropRadarActionId, "稀有掉落雷达", toggleRareDrop, () => RareDropRadarEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleTravelShop = () => { if (CanConfigure) SetTravelingMerchantHudEnabled(!TravelingMerchantHudEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.TravelingMerchantActionId,
                "旅商货架胶囊",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleTravelShop : feedback.Immediate(WeaponStatsControls.TravelingMerchantActionId, "旅商货架胶囊", toggleTravelShop, () => TravelingMerchantHudEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleMapHints = () => { if (CanConfigure) SetMapWorldHintsEnabled(!MapWorldHintsEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.MapWorldHintsActionId,
                "地图微光与标点",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleMapHints : feedback.Immediate(WeaponStatsControls.MapWorldHintsActionId, "地图微光与标点", toggleMapHints, () => MapWorldHintsEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleNpcDiscount = () => { if (CanConfigure) SetNpcDiscountHudEnabled(!NpcDiscountHudEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.NpcDiscountHudActionId,
                "NPC折扣诊断",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleNpcDiscount : feedback.Immediate(WeaponStatsControls.NpcDiscountHudActionId, "NPC折扣诊断", toggleNpcDiscount, () => NpcDiscountHudEnabled ? 1 : 0, () => CanConfigure)));

            Action toggleWorldTiming = () => { if (CanConfigure) SetWorldTimingCapsuleEnabled(!WorldTimingCapsuleEnabled); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.WorldTimingCapsuleActionId,
                "草药与时机胶囊",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleWorldTiming : feedback.Immediate(WeaponStatsControls.WorldTimingCapsuleActionId, "草药与时机胶囊", toggleWorldTiming, () => WorldTimingCapsuleEnabled ? 1 : 0, () => CanConfigure)));

            Action togglePixelArt = () => { if (CanConfigure) OpenPixelArtConverter(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.PixelArtActionId,
                "图片转像素画",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? togglePixelArt : feedback.Immediate(WeaponStatsControls.PixelArtActionId, "图片转像素画", togglePixelArt, () => PixelArtHud.Visible ? 1 : 0, () => CanConfigure)));

            Action toggleWardrobe = () => { if (CanConfigure) OpenVanityWardrobe(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.VanityWardrobeActionId,
                "泰拉暖暖试衣间",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleWardrobe : feedback.Immediate(WeaponStatsControls.VanityWardrobeActionId, "泰拉暖暖试衣间", toggleWardrobe, () => VanityWardrobeHud.Visible ? 1 : 0, () => CanConfigure)));

            Action toggleVfx = () => { if (CanConfigure) OpenVfxAtmosphereWorkshop(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.VfxAtmosphereActionId,
                "粒子与天象工坊",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleVfx : feedback.Immediate(WeaponStatsControls.VfxAtmosphereActionId, "粒子与天象工坊", toggleVfx, () => VfxAtmosphereHud.Visible ? 1 : 0, () => CanConfigure)));

            Action toggleMusic = () => { if (CanConfigure) OpenMusicPlayerPanel(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.MusicPlayerActionId,
                "随身音乐台",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleMusic : feedback.Immediate(WeaponStatsControls.MusicPlayerActionId, "随身音乐台", toggleMusic, () => MusicPlayerHud.PanelVisible ? 1 : 0, () => CanConfigure)));

            Action snapTimelapse = () => { if (CanConfigure) CaptureBaseTimelapseNow(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.BaseTimelapseActionId,
                "基地延时摄影抓拍",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? snapTimelapse : feedback.Immediate(WeaponStatsControls.BaseTimelapseActionId, "基地延时摄影抓拍", snapTimelapse, () => BaseTimelapseHud.Visible ? 1 : 0, () => CanConfigure)));

            Action toggleArcade = () => { if (CanConfigure) OpenArcadeHall(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.ArcadeHallActionId,
                "摸鱼街机厅",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleArcade : feedback.Immediate(WeaponStatsControls.ArcadeHallActionId, "摸鱼街机厅", toggleArcade, () => ArcadeHallHud.Visible ? 1 : 0, () => CanConfigure)));

            Action toggleBuildLab = () => { if (CanConfigure) OpenBuildLab(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.BuildLabActionId,
                "配装对比实验室",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleBuildLab : feedback.Immediate(WeaponStatsControls.BuildLabActionId, "配装对比实验室", toggleBuildLab, () => BuildLabHud.Visible ? 1 : 0, () => CanConfigure)));

            Action toggleBestiary = () => { if (CanConfigure) OpenBestiaryTracker(); };
            registry.Register(new HotkeyAction(
                WeaponStatsControls.BestiaryTrackerActionId,
                "图鉴缺漏追踪",
                HotkeyContext.Gameplay,
                () => CanConfigure,
                feedback == null ? toggleBestiary : feedback.Immediate(WeaponStatsControls.BestiaryTrackerActionId, "图鉴缺漏追踪", toggleBestiary, () => BestiaryTrackerHud.Visible ? 1 : 0, () => CanConfigure)));
        }

        public void OpenPixelArtConverter()
        {
            if (!CanConfigure) return;
            if (PixelArtHud.Visible) PixelArtHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                VanityWardrobeHud.Close();
                VfxAtmosphereHud.Close();
                MusicPlayerHud.ClosePanel();
                BaseTimelapseHud.Close();
                ArcadeHallHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Close();
                PixelArtHud.Open();
            }
        }

        public void OpenVanityWardrobe()
        {
            if (!CanConfigure) return;
            if (VanityWardrobeHud.Visible) VanityWardrobeHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VfxAtmosphereHud.Close();
                MusicPlayerHud.ClosePanel();
                BaseTimelapseHud.Close();
                ArcadeHallHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Close();
                VanityWardrobeHud.Open();
            }
        }

        public bool VfxAtmosphereEnabled
        {
            get { return VfxAtmosphereRenderer.Settings.Enabled; }
        }

        public void SetVfxAtmosphereEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            VfxAtmosphereRenderer.SetEnabled(enabled);
        }

        public void OpenVfxAtmosphereWorkshop()
        {
            if (!CanConfigure) return;
            if (VfxAtmosphereHud.Visible) VfxAtmosphereHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VanityWardrobeHud.Close();
                MusicPlayerHud.ClosePanel();
                BaseTimelapseHud.Close();
                ArcadeHallHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Close();
                VfxAtmosphereHud.Open();
            }
        }

        public bool MusicPlayerIslandVisible
        {
            get { return MusicPlayerHud.IslandVisible; }
        }

        public void SetMusicPlayerIslandVisible(bool visible)
        {
            if (!CanConfigure) return;
            MusicPlayerHud.SetIslandVisible(visible);
        }

        public bool MusicPlayerIslandLocked
        {
            get { return MusicPlayerHud.IslandLocked; }
        }

        public void SetMusicPlayerIslandLocked(bool locked)
        {
            if (!CanConfigure) return;
            MusicPlayerHud.SetIslandLocked(locked);
        }

        public void OpenMusicPlayerPanel()
        {
            if (!CanConfigure) return;
            if (MusicPlayerHud.PanelVisible) MusicPlayerHud.ClosePanel();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VanityWardrobeHud.Close();
                VfxAtmosphereHud.Close();
                BaseTimelapseHud.Close();
                ArcadeHallHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Close();
                MusicPlayerHud.OpenPanel();
            }
        }

        public void OpenBaseTimelapse()
        {
            if (!CanConfigure) return;
            if (BaseTimelapseHud.Visible) BaseTimelapseHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VanityWardrobeHud.Close();
                VfxAtmosphereHud.Close();
                MusicPlayerHud.ClosePanel();
                ArcadeHallHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Close();
                BaseTimelapseHud.Open();
            }
        }

        public void OpenArcadeHall()
        {
            if (!CanConfigure) return;
            if (ArcadeHallHud.Visible) ArcadeHallHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VanityWardrobeHud.Close();
                VfxAtmosphereHud.Close();
                MusicPlayerHud.ClosePanel();
                BaseTimelapseHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Close();
                ArcadeHallHud.Open();
            }
        }

        public void OpenBuildLab()
        {
            if (!CanConfigure) return;
            if (BuildLabHud.Visible) BuildLabHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VanityWardrobeHud.Close();
                VfxAtmosphereHud.Close();
                MusicPlayerHud.ClosePanel();
                BaseTimelapseHud.Close();
                ArcadeHallHud.Close();
                BestiaryTrackerHud.Close();
                BuildLabHud.Open();
            }
        }

        public void OpenBestiaryTracker()
        {
            if (!CanConfigure) return;
            if (BestiaryTrackerHud.Visible) BestiaryTrackerHud.Close();
            else
            {
                WhipConfigPanel.Close();
                BossDebuffConfigPanel.Close();
                CraftTreeHud.CloseExplorer();
                PixelArtHud.Close();
                VanityWardrobeHud.Close();
                VfxAtmosphereHud.Close();
                MusicPlayerHud.ClosePanel();
                BaseTimelapseHud.Close();
                ArcadeHallHud.Close();
                BuildLabHud.Close();
                BestiaryTrackerHud.Open();
            }
        }

        public void CaptureBaseTimelapseNow()
        {
            if (!CanConfigure) return;
            Player player = Main.LocalPlayer;
            var cam = BaseTimelapseService.GetSelectedCamera();
            if (cam == null && player != null && player.active)
            {
                cam = BaseTimelapseService.CreateCameraAtPlayer(player);
            }
            if (cam != null)
            {
                BaseTimelapseService.RequestCapture(cam.Id, true);
            }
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
            get { return GetUnifiedWhipEnabled != null ? GetUnifiedWhipEnabled() : Preferences.Value.WhipSwitchEnabled; }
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

        public bool HoikOverlayEnabled
        {
            get { return Preferences.Value.HoikOverlayEnabled; }
        }

        public void SetHoikOverlayEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithHoikOverlayEnabled(enabled));
            if (!enabled)
            {
                HoikHud.Clear();
            }
        }

        public int HoikOverlayOpacityPercent
        {
            get { return Preferences.Value.HoikOverlayOpacityPercent; }
        }

        public void SetHoikOverlayOpacityPercent(int percent)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithHoikOverlayOpacityPercent(percent));
        }

        public string UiThemeId
        {
            get { return Preferences.Value.UiThemeId; }
        }

        public void SetUiThemeId(string themeId)
        {
            string normalized = WeaponStatsPreferences.NormalizeUiThemeId(themeId);
            F5.UiTheme.SetTheme(normalized);
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithUiThemeId(normalized));
        }

        public bool CraftTreeEnabled
        {
            get { return Preferences.Value.CraftTreeEnabled; }
        }

        public bool ChestSearchEnabled
        {
            get { return Preferences.Value.ChestSearchEnabled; }
        }

        public void SetChestSearchEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithChestSearchEnabled(enabled));
            if (!enabled)
            {
                ChestSearchHud.ClearActiveTarget();
            }
        }

        internal WindowPosition CurrentChestSearchPosition
        {
            get { return draftChestSearchPosition ?? chestSearchPosition.Snapshot.Value; }
        }

        internal int ActiveChestSearchScalePercent
        {
            get { return draftChestSearchScalePercent ?? Preferences.Value.ChestSearchScalePercent; }
        }

        internal void SetDraftChestSearchPosition(WindowPosition draft)
        {
            draftChestSearchPosition = draft;
        }

        internal void SaveChestSearchPosition(WindowPosition saved)
        {
            draftChestSearchPosition = null;
            if (!stopping && chestSearchPosition.Snapshot.IsLoaded && saved != null)
            {
                chestSearchPosition.Set(saved);
            }
        }

        internal void ResetChestSearchPosition()
        {
            draftChestSearchPosition = null;
            if (!stopping && chestSearchPosition.Snapshot.IsLoaded)
            {
                chestSearchPosition.Set(null);
            }
        }

        internal void SetDraftChestSearchScale(int percent)
        {
            draftChestSearchScalePercent = WeaponStatsPreferences.ClampChestSearchScalePercent(percent);
        }

        internal void SaveChestSearchScale(int percent)
        {
            draftChestSearchScalePercent = null;
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithChestSearchScalePercent(percent));
        }

        public bool PartyStatusEnabled
        {
            get { return Preferences.Value.PartyStatusEnabled; }
        }

        public bool PartyStatusPreviewActive
        {
            get { return PartyStatusHud.PreviewInSinglePlayer; }
        }

        internal bool PartyStatusTeamOnly
        {
            get { return Preferences.Value.PartyStatusTeamOnly; }
        }

        internal bool PartyStatusBossOnly
        {
            get { return Preferences.Value.PartyStatusBossOnly; }
        }

        public void SetPartyStatusEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithPartyStatusEnabled(enabled));
            if (!enabled)
            {
                PartyStatusHud.Clear();
            }
        }

        public void TogglePartyStatusPreview()
        {
            if (!CanConfigure) return;
            PartyStatusHud.ToggleSinglePlayerPreview();
        }

        public bool PartyStatusLocked
        {
            get { return Preferences.Value.PartyStatusLocked; }
        }

        public void SetPartyStatusLocked(bool locked)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithPartyStatusLocked(locked));
        }

        internal void TogglePartyStatusTeamOnly()
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithPartyStatusTeamOnly(!Preferences.Value.PartyStatusTeamOnly));
        }

        internal void TogglePartyStatusBossOnly()
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithPartyStatusBossOnly(!Preferences.Value.PartyStatusBossOnly));
        }

        internal WindowPosition CurrentPartyStatusPosition
        {
            get { return draftPartyStatusPosition ?? partyStatusPosition.Snapshot.Value; }
        }

        internal int ActivePartyStatusScalePercent
        {
            get { return draftPartyStatusScalePercent ?? Preferences.Value.PartyStatusScalePercent; }
        }

        internal void SetDraftPartyStatusPosition(WindowPosition draft)
        {
            draftPartyStatusPosition = draft;
        }

        internal void SavePartyStatusPosition(WindowPosition saved)
        {
            draftPartyStatusPosition = null;
            if (!stopping && partyStatusPosition.Snapshot.IsLoaded && saved != null)
            {
                partyStatusPosition.Set(saved);
            }
        }

        internal void ResetPartyStatusPosition()
        {
            draftPartyStatusPosition = null;
            if (!stopping && partyStatusPosition.Snapshot.IsLoaded)
            {
                partyStatusPosition.Set(null);
            }
        }

        internal void SetDraftPartyStatusScale(int percent)
        {
            draftPartyStatusScalePercent = WeaponStatsPreferences.ClampPartyStatusScalePercent(percent);
        }

        internal void SavePartyStatusScale(int percent)
        {
            draftPartyStatusScalePercent = null;
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithPartyStatusScalePercent(percent));
        }

        internal void CaptureBuildBaseline()
        {
            if (CurrentViewModel == null) return;
            SavedBuildBaseline = BuildComparisonSnapshot.FromViewModel(CurrentViewModel);
        }

        internal void ClearBuildBaseline()
        {
            SavedBuildBaseline = null;
        }

        public bool RareDropRadarEnabled
        {
            get { return Preferences.Value.RareDropRadarEnabled; }
        }

        public void SetRareDropRadarEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithRareDropRadarEnabled(enabled));
            if (!enabled)
            {
                RareDropRadarHud.Clear();
            }
        }

        public bool TravelingMerchantHudEnabled
        {
            get { return Preferences.Value.TravelingMerchantHudEnabled; }
        }

        public void SetTravelingMerchantHudEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithTravelingMerchantHudEnabled(enabled));
            if (!enabled)
            {
                TravelingMerchantHud.Clear();
            }
        }

        public bool TravelingMerchantLocked
        {
            get { return Preferences.Value.TravelingMerchantLocked; }
        }

        public void SetTravelingMerchantLocked(bool locked)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithTravelingMerchantLocked(locked));
        }

        internal WindowPosition CurrentTravelingMerchantPosition
        {
            get { return draftTravelingMerchantPosition ?? travelingMerchantPosition.Snapshot.Value; }
        }

        internal void SetDraftTravelingMerchantPosition(WindowPosition draft)
        {
            draftTravelingMerchantPosition = draft;
        }

        internal void SaveTravelingMerchantPosition(WindowPosition saved)
        {
            draftTravelingMerchantPosition = null;
            if (!stopping && travelingMerchantPosition.Snapshot.IsLoaded && saved != null)
            {
                travelingMerchantPosition.Set(saved);
            }
        }

        internal void ResetTravelingMerchantPosition()
        {
            draftTravelingMerchantPosition = null;
            if (!stopping && travelingMerchantPosition.Snapshot.IsLoaded)
            {
                travelingMerchantPosition.Set(null);
            }
        }

        public bool NpcDiscountHudEnabled
        {
            get { return Preferences.Value.NpcDiscountHudEnabled; }
        }

        public void SetNpcDiscountHudEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithNpcDiscountHudEnabled(enabled));
        }

        public bool WorldTimingCapsuleEnabled
        {
            get { return Preferences.Value.WorldTimingCapsuleEnabled; }
        }

        public void SetWorldTimingCapsuleEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWorldTimingCapsuleEnabled(enabled));
            if (!enabled)
            {
                WorldTimingCapsuleHud.Clear();
            }
        }

        public bool WorldTimingCapsuleLocked
        {
            get { return Preferences.Value.WorldTimingCapsuleLocked; }
        }

        public void SetWorldTimingCapsuleLocked(bool locked)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWorldTimingCapsuleLocked(locked));
        }

        internal WindowPosition CurrentWorldTimingPosition
        {
            get { return draftWorldTimingPosition ?? worldTimingPosition.Snapshot.Value; }
        }

        internal void SetDraftWorldTimingPosition(WindowPosition draft)
        {
            draftWorldTimingPosition = draft;
        }

        internal void SaveWorldTimingPosition(WindowPosition saved)
        {
            draftWorldTimingPosition = null;
            if (!stopping && worldTimingPosition.Snapshot.IsLoaded && saved != null)
            {
                worldTimingPosition.Set(saved);
            }
        }

        internal void ResetWorldTimingPosition()
        {
            draftWorldTimingPosition = null;
            if (!stopping && worldTimingPosition.Snapshot.IsLoaded)
            {
                worldTimingPosition.Set(null);
            }
        }

        public bool MapWorldHintsEnabled
        {
            get { return Preferences.Value.MapWorldHintsEnabled; }
        }

        public void SetMapWorldHintsEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithMapWorldHintsEnabled(enabled));
            if (!enabled)
            {
                MapWorldHintsOverlay.Clear();
            }
        }

        internal WindowPosition CurrentCraftTreePosition
        {
            get { return draftCraftTreePosition ?? craftTreePosition.Snapshot.Value; }
        }

        public void SetCraftTreeEnabled(bool enabled)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithCraftTreeEnabled(enabled));
            if (!enabled)
            {
                CraftTreeHud.Clear();
            }
            else if (string.IsNullOrEmpty(Preferences.Value.CraftTreePinnedIds))
            {
                // When enabling with no items pinned yet, open the QER explorer so the player can search & pin immediately
                CraftTreeHud.OpenExplorer();
            }
        }

        public void OpenCraftExplorer()
        {
            if (!CanConfigure) return;
            WhipConfigPanel.Close();
            BossDebuffConfigPanel.Close();
            CraftTreeHud.OpenExplorer();
        }

        internal void SetCraftTreeTargetItemId(int itemId)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithCraftTreeTargetItemId(itemId));
        }

        internal bool ToggleCraftTreePin(int itemId)
        {
            if (!CanConfigure) return false;
            bool pinnedNow;
            string updated = CraftPinListCodec.Toggle(Preferences.Value.CraftTreePinnedIds, itemId, out pinnedNow);
            preferences.Set(Preferences.Value.WithCraftTreePinnedIds(updated));
            return pinnedNow;
        }

        internal void RemoveCraftTreePin(int itemId)
        {
            if (!CanConfigure) return;
            string updated = CraftPinListCodec.Remove(Preferences.Value.CraftTreePinnedIds, itemId);
            preferences.Set(Preferences.Value.WithCraftTreePinnedIds(updated));
        }

        internal void SetDraftCraftTreePosition(WindowPosition draft)
        {
            draftCraftTreePosition = draft;
        }

        internal void SaveCraftTreePosition(WindowPosition saved)
        {
            draftCraftTreePosition = null;
            if (!stopping && craftTreePosition.Snapshot.IsLoaded && saved != null)
            {
                craftTreePosition.Set(saved);
            }
        }

        internal void ResetCraftTreePosition()
        {
            draftCraftTreePosition = null;
            if (!stopping && craftTreePosition.Snapshot.IsLoaded)
            {
                craftTreePosition.Set(null);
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

        internal int WhipSwitchMode
        {
            get { return Preferences.Value.WhipSwitchMode; }
        }

        internal bool WhipSmartUseCustomList
        {
            get { return Preferences.Value.WhipSmartUseCustomList; }
        }

        internal int WhipSmartRefreshFrames
        {
            get { return Preferences.Value.WhipSmartRefreshFrames; }
        }

        internal bool WhipSmartSingleSlotSpeedBuff
        {
            get { return Preferences.Value.WhipSmartSingleSlotSpeedBuff; }
        }

        internal int WhipSmartRetryCooldownFrames
        {
            get { return Preferences.Value.WhipSmartRetryCooldownFrames; }
        }

        internal bool WhipSmartSkipSpeedWhipWhileBuffActive
        {
            get { return Preferences.Value.WhipSmartSkipSpeedWhipWhileBuffActive; }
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
            if (SetUnifiedWhipEnabled != null)
            {
                SetUnifiedWhipEnabled(enabled);
                if (!enabled) WhipSwitcher.Reset();
                return;
            }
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

        internal void SetWhipSwitchMode(int mode)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSwitchMode(mode));
            WhipSwitcher.Reset();
        }

        internal void SetWhipSmartUseCustomList(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSmartUseCustomList(value));
        }

        internal void SetWhipSmartRefreshFrames(int frames)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSmartRefreshFrames(frames));
        }

        internal void SetWhipSmartSingleSlotSpeedBuff(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSmartSingleSlotSpeedBuff(value));
        }

        internal void SetWhipSmartRetryCooldownFrames(int frames)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSmartRetryCooldownFrames(frames));
        }

        internal void SetWhipSmartSkipSpeedWhipWhileBuffActive(bool value)
        {
            if (!CanConfigure) return;
            preferences.Set(Preferences.Value.WithWhipSmartSkipSpeedWhipWhileBuffActive(value));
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
                if (!craftTreePosition.Snapshot.IsLoaded) craftTreePosition.AbandonSlowLoad();
                if (!chestSearchPosition.Snapshot.IsLoaded) chestSearchPosition.AbandonSlowLoad();
                if (!partyStatusPosition.Snapshot.IsLoaded) partyStatusPosition.AbandonSlowLoad();
                if (!travelingMerchantPosition.Snapshot.IsLoaded) travelingMerchantPosition.AbandonSlowLoad();
                if (!worldTimingPosition.Snapshot.IsLoaded) worldTimingPosition.AbandonSlowLoad();
            }
            if (Preferences.IsLoaded)
            {
                string desired = Preferences.Value.UiThemeId;
                if (!string.Equals(F5.UiTheme.CurrentId, desired, StringComparison.OrdinalIgnoreCase))
                {
                    F5.UiTheme.SetTheme(desired);
                }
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
            draftCraftTreePosition = null;
            draftChestSearchPosition = null;
            draftChestSearchScalePercent = null;
            draftPartyStatusPosition = null;
            draftPartyStatusScalePercent = null;
            draftTravelingMerchantPosition = null;
            draftWorldTimingPosition = null;
            SavedBuildBaseline = null;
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
            HoikHud.Clear();
            CraftTreeHud.Clear();
            ChestSearchHud.Clear();
            PartyStatusHud.Clear();
            RareDropRadarHud.Clear();
            TravelingMerchantHud.Clear();
            WorldTimingCapsuleHud.Clear();
            PixelArtHud.Clear();
            VanityWardrobeHud.Clear();
            VfxAtmosphereRenderer.Clear();
            VfxAtmosphereHud.Clear();
            MusicPlayerHud.Clear();
            BaseTimelapseHud.Clear();
            BaseTimelapseService.Clear();
            ArcadeHallHud.Clear();
            BuildLabHud.Clear();
            BestiaryTrackerHud.Clear();
            MapWorldHintsOverlay.Clear();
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
            draftCraftTreePosition = null;
            draftChestSearchPosition = null;
            draftChestSearchScalePercent = null;
            draftPartyStatusPosition = null;
            draftPartyStatusScalePercent = null;
            draftTravelingMerchantPosition = null;
            draftWorldTimingPosition = null;
            SavedBuildBaseline = null;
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
            HoikHud.Clear();
            CraftTreeHud.Clear();
            ChestSearchHud.Clear();
            PartyStatusHud.Clear();
            RareDropRadarHud.Clear();
            TravelingMerchantHud.Clear();
            WorldTimingCapsuleHud.Clear();
            PixelArtHud.Clear();
            VanityWardrobeHud.Clear();
            VfxAtmosphereRenderer.Clear();
            VfxAtmosphereHud.Clear();
            MusicPlayerHud.Clear();
            BaseTimelapseHud.Clear();
            BaseTimelapseService.Clear();
            ArcadeHallHud.Clear();
            BuildLabHud.Clear();
            BestiaryTrackerHud.Clear();
            MapWorldHintsOverlay.Clear();
            WhipSwitcher.Reset();
            WhipConfigPanel.Close();
            OffhandTrigger.Reset();
            BossDebuffConfigPanel.Close();
        }

        public void Update(ulong tick)
        {
            if (!hudFailed && !Main.gameMenu && !Main.dedServ && !Main.ingameOptionsWindow && !Main.gamePaused)
            {
                Player pMap = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                    ? Main.player[Main.myPlayer]
                    : null;
                MapWorldHintsOverlay.StepTick(pMap);
            }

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
                if (CraftTreeHud.Visible) CraftTreeHud.Clear();
                return;
            }

            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            WeaponObservationSnapshot latestSnapshot = null;
            if (Enabled || BuildLabHud.IsRecording)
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

            CraftTreeHud.ObserveHoverTick();
            ChestSearchHud.ObserveTick(player);
            PartyStatusHud.SampleTick(player);
            RareDropRadarHud.SampleTick(player);
            TravelingMerchantHud.SampleTick(player);
            WorldTimingCapsuleHud.SampleTick(player);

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

            VfxAtmosphereRenderer.UpdateTick(player);
            MusicPlayerHud.UpdateTick(player);
            BaseTimelapseService.UpdateTick(player);
            BuildLabHud.UpdateTick(player, tracker);
        }

        public void FailClosed()
        {
            draftPosition = null;
            draftDebuffPosition = null;
            draftBossRefPosition = null;
            draftSpawnZonePosition = null;
            draftFarmStatsPosition = null;
            draftCraftTreePosition = null;
            draftChestSearchPosition = null;
            draftChestSearchScalePercent = null;
            draftPartyStatusPosition = null;
            draftPartyStatusScalePercent = null;
            draftTravelingMerchantPosition = null;
            draftWorldTimingPosition = null;
            SavedBuildBaseline = null;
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
            HoikHud.Clear();
            CraftTreeHud.Clear();
            ChestSearchHud.Clear();
            PartyStatusHud.Clear();
            RareDropRadarHud.Clear();
            TravelingMerchantHud.Clear();
            WorldTimingCapsuleHud.Clear();
            PixelArtHud.Clear();
            VanityWardrobeHud.Clear();
            VfxAtmosphereRenderer.Clear();
            VfxAtmosphereHud.Clear();
            MusicPlayerHud.Clear();
            BaseTimelapseHud.Clear();
            BaseTimelapseService.Clear();
            ArcadeHallHud.Clear();
            BuildLabHud.Clear();
            BestiaryTrackerHud.Clear();
            MapWorldHintsOverlay.Clear();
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
            craftTreePosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
            chestSearchPosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
            partyStatusPosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
            travelingMerchantPosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
            worldTimingPosition.Stop(Math.Max(0, 500 - (int)budget.ElapsedMilliseconds));
            MapWorldHintsOverlay.Dispose();
            MusicPlayerHud.Dispose();
            BaseTimelapseHud.Dispose();
            BaseTimelapseService.Dispose();
        }
    }
}
