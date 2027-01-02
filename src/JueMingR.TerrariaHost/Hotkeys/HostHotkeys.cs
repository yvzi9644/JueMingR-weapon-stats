using System;
using System.IO;
using JueMingR.Platform.Hotkeys;
using JueMingR.Infrastructure.Storage;
using JueMingR.Features.Items;
using JueMingR.TerrariaHost.Items;
using JueMingR.TerrariaHost.Settings;
using Terraria;

namespace JueMingR.TerrariaHost.Hotkeys
{
    internal sealed class HostHotkeys
    {
        internal readonly HotkeyRegistry Registry = new HotkeyRegistry();
        internal readonly HotkeyBindings Bindings;
        internal readonly HotkeyStateFeedback Feedback;
        private readonly JourneyHotkeys journey;
        private readonly Combat.HostCombatExperiments experiments;
        private readonly F5.IMovementControls movementOwner;
        private readonly Action movementModeChanged;
        internal readonly CompanionHotkeys CompanionSettings;
        internal void PollHiddenRegistration() { journey?.Refresh(); experiments?.RefreshHiddenRegistration(); }
        internal HostHotkeys(string gameDirectory, Phase0TBiomeRuntime biome, HostPreferences preferences, HostItems items, EntityLabels.HostEntityLabels labels = null, WorldTargets.HostWorldTargets targets = null, WorldObjectText.HostWorldObjectText worldObjects = null,
            Information.HostInformation information = null, Func<bool> canAdjustInformation = null, Action adjustInformation = null, Guidance.HostGuidance guidance = null, F5.IDeathControls deaths = null, F5.IMapControls maps = null, F5.IFootprintControls footprints = null, Func<bool> canAnnounce = null, Action<HotkeyChord> announce = null, F5.IAnnouncementControls announcements = null, QuickItems.HostQuickItems quickItems = null, CoinDeposit.HostCoinDeposit coinDeposit = null, Recovery.HostRecovery recovery = null, Processing.HostProcessing processing = null, Feedback.LocalShortFeedback display = null, Tools.HostTools tools = null, Fishing.HostFishing fishing = null, Combat.HostCombat combat = null, Combat.HostCombatObservation combatObservation=null, F5.IJourneyControls journey = null, Features.HiddenFeatures.HiddenFeatureAccess hiddenAccess = null, Action journeyToggle = null, F5.IMovementControls movement = null, Blueprint.HostBlueprint blueprint = null, F5.IViewControls view = null, Combat.HostCombatExperiments experiments = null, AfkMode.HostAfkMode afk = null, Func<bool> canToggleCompanions = null, Action<HotkeyChord> toggleCompanions = null,
            Instruments.HostInstrumentGuide instrumentGuide = null, ItemBrowser.HostItemBrowser browser = null,
            Instruments.HostInstrumentLibrary library = null, Action<HotkeyChord> openLibrary = null, WeaponStats.HostWeaponStats weaponStats = null)
        {
            if (display != null) Feedback = new HotkeyStateFeedback(display);
            RegisterSwitch(HotkeyActionIds.Biome, "群系显示",
                () => preferences.BiomeLoaded && !biome.FeatureFailed && biome.CanObserveLocalPlayer,
                () => preferences.SetBiomeEnabled(!preferences.BiomeEnabled), () => biome.FeatureEnabled ? 1 : 0,
                () => biome.SetFeatureEnabled(preferences.BiomeLoaded && preferences.BiomeEnabled));
            if (items != null)
                for (int i = 0; i < HotkeyActionIds.Items.Length; i++)
                {
                    var action = (ItemActionKind)i;
                    RegisterSwitch(HotkeyActionIds.Items[i], ItemsPresentation.Name(action),
                        () => items.ControlsEnabled,
                        () => items.Change(items.Preferences.Value.WithEnabled(action, !items.Preferences.Value.Enabled(action))),
                        () => items.Preferences.Value.Enabled(action) ? 1 : 0, items.PollPreferences);
                }
            if (labels != null)
                for (int i = 0; i < HotkeyActionIds.EntityLabels.Length; i++)
                {
                    var kind = (Features.EntityLabels.EntityLabelKind)i;
                    RegisterSwitch(HotkeyActionIds.EntityLabels[i], EntityLabels.StylePopupLayout.Name(kind),
                        () => labels.ControlsEnabled, () => labels.Toggle(kind),
                        () => kind == Features.EntityLabels.EntityLabelKind.Npc ? (int)labels.Preferences.Value.NpcMode : labels.Preferences.Value.Enabled(kind) ? 1 : 0,
                        labels.PollPreferences, kind == Features.EntityLabels.EntityLabelKind.Npc ? (Func<int, string>)(value => value == 2 ? "类型" : "名字") : null);
                }
            if (targets != null)
                foreach (Platform.WorldTargets.WorldTargetKind target in Enum.GetValues(typeof(Platform.WorldTargets.WorldTargetKind)))
                {
                    var kind = target;
                    RegisterSwitch(HotkeyActionIds.WorldTarget(kind), F5.WorldTargetControls.Name(kind),
                        () => targets.ControlsEnabled, () => targets.Toggle(kind), () => targets.Preferences.Value.Enabled(kind) ? 1 : 0);
                }
            if (worldObjects != null)
                for (int i = 0; i < 3; i++)
                {
                    var kind = (Platform.WorldObjectText.WorldObjectKind)i;
                    RegisterSwitch(HotkeyActionIds.WorldObject(kind), F5.WorldObjectControls.Name(kind),
                        () => worldObjects.ControlsEnabled, () => worldObjects.Toggle(kind), () => (int)worldObjects.Preferences.Value.Style(kind).Mode,
                        mode: value => value == 1 ? "始终" : value == 2 ? "开过" : value == 3 ? "全部" : value == 4 ? "前几行" : "前几字");
                }
            if (information != null)
            {
                for (int i = 1; i < 6; i++)
                {
                    var kind = (Platform.Information.InformationKind)i;
                    RegisterSwitch(HotkeyActionIds.Information(kind), Information.InformationControls.Name(kind),
                        () => information.CanConfigure, () => information.Toggle(kind), () => information.Enabled(kind) ? 1 : 0);
                }
                Registry.Register(new HotkeyAction(HotkeyActionIds.AdjustInformation, "调整信息窗位置", HotkeyContext.Gameplay,
                    canAdjustInformation ?? (() => false), adjustInformation ?? (() => { })));
            }
            if (guidance != null)
                for (int i = 0; i < HotkeyActionIds.Guidance.Length; i++)
                {
                    var kind = (Features.Guidance.GuidanceKind)i;
                    RegisterSwitch(HotkeyActionIds.Guidance[i], F5.GuidanceControls.Name(kind),
                        () => guidance.ControlsEnabled, () => guidance.Toggle(kind), () => guidance.IsEnabled(kind) ? 1 : 0);
                }
            if (deaths != null) RegisterSwitch(F5.DeathControls.ActionId, "死亡点常驻",
                () => deaths.ControlsEnabled, () => deaths.SetEnabled(!deaths.Settings.Enabled), () => deaths.Settings.Enabled ? 1 : 0);
            // Register before Bindings freezes the registry, using the same
            // owner as F5. Permission changes never write the native zoom target.
            if (view != null) RegisterSwitch(F5.ViewControls.ActionId, "视距解锁",
                () => view.ControlsEnabled, () => view.SetUnlockEnabled(!view.UnlockEnabled), () => view.UnlockEnabled ? 1 : 0);
            if (maps != null)
            {
                // As with zone commands, reserve the new action separately:
                // a full existing quick-item list must still fit after upgrade.
                Func<bool> available = () => maps.SpelunkerAvailable;
                Action toggle = () => maps.SetSpelunker(!maps.SpelunkerEnabled);
                if (Feedback != null) toggle = Feedback.Immediate(F5.MapControls.SpelunkerId, F5.MapControls.SpelunkerName, toggle, () => maps.SpelunkerEnabled ? 1 : 0, available);
                var action = new HotkeyAction(F5.MapControls.SpelunkerId, F5.MapControls.SpelunkerName, HotkeyContext.Gameplay, available, toggle);
                if (!Registry.CreateDynamicOwner("spelunker.", 1).TryReplace(new[] { action }, out string error))
                    throw new InvalidOperationException(error);
            }
            if (maps != null) RegisterSwitch(F5.MapControls.ActionId, "地图标记", () => maps.ControlsEnabled, () => maps.SetMarkers(!maps.MarkersEnabled), () => maps.MarkersEnabled ? 1 : 0);
            if (maps != null)
            {
                Func<bool> available = () => maps.SearchAvailable;
                Action toggle = () => maps.SetSearch(!maps.SearchEnabled);
                if (Feedback != null) toggle = Feedback.Immediate(F5.MapControls.SearchId, F5.MapControls.SearchName, toggle, () => maps.SearchEnabled ? 1 : 0, available);
                var action = new HotkeyAction(F5.MapControls.SearchId, F5.MapControls.SearchName, HotkeyContext.Gameplay, available, toggle);
                if (!Registry.CreateDynamicOwner("map-search.", 1).TryReplace(new[] { action }, out string error))
                    throw new InvalidOperationException(error);
            }
            if (maps?.Landmarks != null)
            {
                var owner = maps.Landmarks;
                // The accepted preference takes effect immediately. Reading
                // prevents a second command, not the first command's feedback.
                Action toggle = () => owner.SetEnabled(!owner.Enabled);
                if (Feedback != null) toggle = Feedback.Immediate(F5.MapControls.LandmarkId, F5.MapControls.LandmarkName,
                    toggle, () => owner.Enabled ? 1 : 0, () => owner.Available || owner.Reading);
                // Reserve one slot separately, as for spelunker, so upgrading
                // never displaces an existing full quick-item binding list.
                var action = new HotkeyAction(F5.MapControls.LandmarkId, F5.MapControls.LandmarkName,
                    HotkeyContext.Gameplay, () => owner.Available && !owner.Reading, toggle);
                if (!Registry.CreateDynamicOwner("map-landmarks.", 1).TryReplace(new[] { action }, out string error))
                    throw new InvalidOperationException(error);
            }
            if (footprints != null) RegisterSwitch(F5.FootprintControls.ActionId, "足迹", () => footprints.ControlsEnabled, () => footprints.SetDisplay(!footprints.Display), () => footprints.Display ? 1 : 0);
            if (browser != null)
            {
                Registry.RegisterReserved(new HotkeyAction(ItemBrowser.HostItemBrowser.QueryActionId, "查询物品", HotkeyContext.Gameplay, browser.CanBrowse, browser.Query));
                Registry.RegisterReserved(new HotkeyAction(ItemBrowser.HostItemBrowser.PickActionId, "点选物品", HotkeyContext.Gameplay, browser.CanBrowse, browser.Pick));
            }
            if (canAnnounce != null && announce != null) Registry.Register(new HotkeyAction(F5.AnnouncementControls.SendActionId, "宣告指向内容", HotkeyContext.Gameplay, canAnnounce, announce));
            // Preserve existing send bindings. The switch is a distinct shared
            // action and must remain available while announcements are disabled.
            if (announcements != null) RegisterSwitch(F5.AnnouncementControls.ToggleActionId, "快捷宣告", () => announcements.CanConfigure, () => announcements.SetEnabled(!announcements.Enabled), () => announcements.Enabled ? 1 : 0, registryName: "快捷宣告开关");
            if (movement != null)
            {
                movementOwner = movement;
                if (display != null)
                {
                    movementModeChanged = () => { try { display.Remove(F5.MovementControls.ActionIds[1]); } catch { } };
                    movement.DashModeChanged += movementModeChanged;
                }
                for (int i = 0; i < F5.MovementControls.ActionIds.Length; i++)
                {
                    int feature = i;
                    RegisterSwitch(F5.MovementControls.ActionIds[i], F5.MovementControls.Names[i], () => movement.Available(feature), () => movement.SetEnabled(feature, !movement.IsEnabled(feature)),
                        () => !movement.IsEnabled(feature) ? 0 : feature == 1 && movement.DashMode == Features.Movement.ContinuousDashMode.DoubleTap ? 2 : 1,
                        reserved: feature == 4, mode: feature == 1 ? (Func<int, string>)(value => value == 1 ? "按住" : "双击") : null);
                }
            }
            quickItems?.Register(Registry, Feedback);
            coinDeposit?.Register(Registry, Feedback);
            recovery?.Register(Registry, Feedback);
            processing?.Register(Registry, Feedback);
            tools?.Register(Registry, Feedback);
            fishing?.Register(Registry, Feedback);
            combat?.Register(Registry, Feedback);
            afk?.Register(Registry, Feedback);
            instrumentGuide?.Register(Registry, Feedback);
            if (library != null && openLibrary != null)
                Registry.RegisterReserved(new HotkeyAction(Instruments.HostInstrumentLibrary.ActionId, "自动演奏",
                    HotkeyContext.Gameplay, () => library.Available, openLibrary));
            this.experiments=experiments;
            experiments?.Register(Registry, Feedback);
            combatObservation?.Register(Registry, Feedback);
            if (journey != null) this.journey = new JourneyHotkeys(Registry, hiddenAccess, journey, journeyToggle ?? throw new ArgumentNullException(nameof(journeyToggle)));
            blueprint?.Register(Registry, Feedback);
            weaponStats?.Register(Registry, Feedback);
            if (canToggleCompanions != null && toggleCompanions != null)
            {
                Registry.Register(new HotkeyAction(F5.CompanionWindow.ActionId, "AI 队友管理窗", HotkeyContext.Gameplay, canToggleCompanions, toggleCompanions));
                CompanionSettings = new CompanionHotkeys(Registry, Feedback);
                CompanionZoneAction.Register(Registry, Feedback, () => blueprint?.Shell?.CanInvokeZoneHotkey == true,
                    () => blueprint.Shell.StartZoneEditor());
            }
            HotkeyChord defaultAnnouncement; string defaultReason;
            if (!HotkeyChord.TryParse("LeftShift+LeftAlt+Mouse1", out defaultAnnouncement, out defaultReason)) throw new InvalidOperationException(defaultReason);
            Bindings = new HotkeyBindings(Registry, new AtomicFileDocument(Path.Combine(gameDirectory, "JueMingRData", "config", "hotkeys.json"), 65536, true), new System.Collections.Generic.Dictionary<string, HotkeyChord> { { F5.AnnouncementControls.SendActionId, defaultAnnouncement } });
            quickItems?.Attach(this);
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }
        private void RegisterSwitch(string id, string name, Func<bool> available, Action command, Func<int> state, Action apply = null, Func<int, string> mode = null, string registryName = null, bool reserved = false)
        {
            var action = new HotkeyAction(id, registryName ?? name, HotkeyContext.Gameplay, available,
                Feedback == null ? command : Feedback.Immediate(id, name, command, state, available, apply, mode));
            if (reserved) Registry.RegisterReserved(action);
            else Registry.Register(action);
        }
        private void OnExit(object sender, EventArgs args)
        { AppDomain.CurrentDomain.ProcessExit -= OnExit; if (movementOwner != null && movementModeChanged != null) movementOwner.DashModeChanged -= movementModeChanged; Bindings.Stop(750); }
    }
}
