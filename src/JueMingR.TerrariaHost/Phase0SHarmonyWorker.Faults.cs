using System;
using System.Collections.Generic;
using JueMingR.Platform.Runtime;
using JueMingR.TerrariaHost.F5;
using Terraria;

namespace JueMingR.TerrariaHost
{
    internal static partial class Phase0SHarmonyWorker
    {
        private sealed partial class PostfixContext
        {
            internal readonly F5FailureReport Report;
            internal Exception PendingLayerFailure;
            private HashSet<string> paused;
            private long pausedGeneration;
            private string pendingFailureNotice;
            private long temporaryNoticeGeneration = -1;

            internal void ShowFailureNotices()
            {
                // Native text is a best-effort, local-only consumer. The notice
                // is retired before delivery so it cannot recurse or flood chat.
                if (pendingFailureNotice != null && !Main.gameMenu && !Main.dedServ && !Main.hideUI)
                {
                    string message = pendingFailureNotice;
                    pendingFailureNotice = null;
                    try { if (RuntimeFailed || temporaryNoticeGeneration < 0 || temporaryNoticeGeneration == runtime?.SharedRuntime.Generation) Main.NewText(message, 255, 180, 90); }
                    catch (Exception error) { Report.Report("runtime", "notice", error, "notice-skipped"); }
                }
                Report.ShowNotice();
            }

            private void NotifyPause(string owner, bool temporary)
            {
                if (RuntimeFailed) return;
                string name;
                switch (owner)
                {
                    case "HostItems": name = "物品自动处理"; break;
                    case "HostCoinDeposit": name = "自动存钱"; break;
                    case "HostQuickItems": name = "快捷物品"; break;
                    case "HostRecovery": name = "自动恢复"; break;
                    case "HostProcessing": name = "连续加工"; break;
                    case "HostTools": name = "工具辅助"; break;
                    case "HostBlueprint": name = "蓝图"; break;
                    case "HostFishing": name = "钓鱼辅助"; break;
                    case "HostCombat": name = "战斗辅助"; break;
                    case "HostAfkMode": name = "挂机模式"; break;
                    case "HostInstrumentLibrary": name = "自动演奏"; break;
                    case "HostInstrumentGuide":
                    case "instrument-guide": name = "乐器音区"; break;
                    case "HostCompanions": name = "AI 队友"; break;
                    case "HostCombatObservation": name = "战斗观测"; break;
                    case "MovementSession": name = "移动辅助"; break;
                    case "JourneySession": name = "旅行菜单"; break;
                    case "browser": name = "物品查询更新"; break;
                    case "browser-input": name = "物品点选"; break;
                    case "landmarks": name = "地标操作"; break;
                    case "footprints": name = "足迹操作"; break;
                    case "map-markers": name = "地图标记操作"; break;
                    case "notes": name = "笔记更新"; break;
                    case "blueprint": case "blueprint-toolbar": name = "蓝图显示"; break;
                    case "zones": name = "禁区显示"; break;
                    case "guidance": name = "方向提示"; break;
                    case "combat-markers": name = "战斗标记"; break;
                    case "explosion-range": name = "爆炸范围显示"; break;
                    case "grapple-range": name = "抓钩射程预览"; break;
                    case "mining": name = "采矿标记"; break;
                    case "chest-locator": name = "箱子定位显示"; break;
                    case "information": name = "信息显示"; break;
                    case "hotkey-feedback": name = "快捷键提示"; break;
                    case "worldgen-preview": name = "世界生成预览"; break;
                    default: name = temporary ? "部分设置更新" : "部分辅助功能"; break;
                }
                temporaryNoticeGeneration = temporary ? runtime?.SharedRuntime.Generation ?? 0 : -1;
                pendingFailureNotice = "决明的" + name + (temporary
                    ? "因异常暂停，重新进入世界后可再试。" : "因异常已停止。");
            }

            // Call sites pass noncapturing delegates. The normal path allocates
            // no callback list, strings or per-frame closure. Stateful owners
            // may already have borrowed an item or submitted a command: only
            // Runtime can withdraw their admission and continue finite returns.
            private void FeatureCall<T>(T owner, string phase, Action<T> call) where T : class, IRuntimeFeature
            {
                if (owner == null || runtime.SharedRuntime.IsFeatureFailed(owner)) return;
                try { call(owner); }
                catch (Exception error)
                {
                    if (phase == "input" || phase == "mapping") Input.RetireSample();
                    runtime.SharedRuntime.FailFeature(owner, phase, error);
                }
            }

            // Read-only and presentation adapters restart on a fresh session.
            // Do not retry an input, write or command inside its failing callback.
            // A broken cleanup is recorded alongside the primary, never thrown
            // through a native hook or used to skip the next independent owner.
            private void Optional(string owner, string phase, Action<PostfixContext> call,
                Action<PostfixContext, Exception> cancel = null, IRuntimeFeature feature = null)
            {
                if (feature != null && runtime.SharedRuntime.IsFeatureFailed(feature)) return;
                if (paused != null)
                {
                    if (pausedGeneration != (runtime?.SharedRuntime.Generation ?? 0)) paused = null;
                    else if (paused.Contains(owner))
                    {
                        // Existing display owners have finer recovery boundaries
                        // (explicit settings change or native resource replacement).
                        // Their local retry must not be shadowed by our outer gate.
                        // PrepareHud checks its own recovery signals even while
                        // suspended. Draw still waits for a successful prepare.
                        if (CanResumeDisplay(owner)) paused.Remove(owner);
                        else if (owner != "information" || phase != "prepare") return;
                    }
                }
                try { call(this); }
                catch (Exception error)
                {
                    // A callback may already have accepted the click. Continue
                    // dispatch for cancellation/returns, never reuse that edge.
                    if (phase == "input") Input.RetireSample();
                    if (paused == null) paused = new HashSet<string>(StringComparer.Ordinal);
                    pausedGeneration = runtime?.SharedRuntime.Generation ?? 0;
                    paused.Add(owner);
                    Exception cleanup = null;
                    try { cancel?.Invoke(this, error); }
                    catch (Exception exception) { cleanup = exception; }
                    if (cleanup == null && (owner == "labels" || owner == "world-targets" || owner == "world-objects" || owner == "information"))
                        return; // The layer already published its failure and owns the user feedback.
                    Report.Report(owner, phase, error, owner == "worldgen-preview" ? "disabled" : "suspended", cleanup: cleanup);
                    NotifyPause(owner, owner != "worldgen-preview");
                }
            }

            private bool CanResumeDisplay(string owner)
            {
                switch (owner)
                {
                    case "mining": return Tools?.Mining.DisplaySuspended == false;
                    case "guidance": return Guidance?.World.DisplaySuspended == false;
                    case "combat-markers": return CombatObservation?.World.Failed == false;
                    case "explosion-range": return CombatObservation?.Explosions.Failed == false;
                    case "labels": return Labels?.World.Failure == null;
                    case "world-targets": return WorldTargets?.World.Failure == null;
                    case "world-objects": return WorldObjects?.World.Failure == null;
                    case "information": return Information?.DisplaySuspended == false;
                    case "zones": return Shell?.CanResumeZones == true;
                    case "chest-locator": return Browser?.Locator.DisplaySuspended == false;
                    default: return false;
                }
            }

            private void ReportFeatureFailure(IRuntimeFeature feature, string phase, Exception error, Exception cleanup)
            {
                string outcome = phase == "return" || phase == "session-end" || phase == "runtime-stop"
                    ? "cleanup-incomplete" : feature == null ? "runtime-stopped" : "feature-stopped";
                Report.Report(feature?.GetType().Name ?? "runtime", phase, error, outcome, cleanup: cleanup);
                if (feature != null && outcome == "feature-stopped") NotifyPause(feature.GetType().Name, false);
            }

            private bool InputPaused(string owner, IRuntimeFeature feature)
            {
                return runtime.SharedRuntime.IsFeatureFailed(feature) ||
                    paused != null && pausedGeneration == runtime.SharedRuntime.Generation && paused.Contains(owner);
            }

            private void BindReports()
            {
                // Draw, map hit testing and input dispatch must consult the
                // same generation. Redrawing cannot resurrect a dead panel.
                if (MapFeatures != null)
                {
                    MapFeatures.Search.Layer.InputPaused = () => InputPaused("map-search", MapFeatures);
                    MapFeatures.Search.Layer.Report = Report;
                    MapFeatures.LandmarkLayer.InputPaused = () => InputPaused("landmarks", MapFeatures);
                    MapFeatures.Layer.InputPaused = () => InputPaused("map-markers", MapFeatures);
                }
                if (Footprints != null) Footprints.Layer.InputPaused = () => InputPaused("footprints", Footprints);
                if (Labels != null) Labels.World.Report = (phase, error) => Report.Report("labels", phase, error, "display-suspended");
                if (WorldTargets != null) WorldTargets.World.Report = (phase, error) => Report.Report("world-targets", phase, error,
                    phase == "dispose" ? "cleanup-incomplete" : "display-suspended");
                if (WorldObjects != null) WorldObjects.World.Report = (phase, error) => Report.Report("world-objects", phase, error,
                    phase == "opened" ? "observer-stopped" : "display-suspended");
                if (Information != null) Information.Report = Report;
                if (Guidance != null) Guidance.World.Report = Report;
                if (CombatObservation != null) CombatObservation.World.Report = Report;
                if (CombatExperiments != null) CombatExperiments.FaultReport = Report;
                if (Companions != null) Companions.FaultReport = Report;
                if (onboarding != null) onboarding.FaultReport = Report;
                if (Browser != null) Browser.Targets.Report = Browser.Report = Report;
                if (items != null) items.FaultReport = (phase, error, cleanup) => Report.Report("items", phase, error, "automation-stopped", cleanup: cleanup);
                // Local business failures can preserve the operation owner;
                // only the source shutdown above reports automation-stopped.
                if (items != null) items.BusinessReport = Report;
                if (Processing != null) Processing.BusinessReport = Report;
                if (Journey != null) Journey.FaultReport = Report;
                // Optional native hook installations have already decided local
                // availability. Persist their actual exception without retrying.
                SetupFailure(items, items?.SetupError);
                SetupFailure(KeepFavorited, KeepFavorited?.SetupError);
                SetupFailure(QuickItems, QuickItems?.SetupError);
                SetupFailure(CoinDeposit, CoinDeposit?.SetupError);
                SetupFailure(Recovery, Recovery?.SetupError);
                SetupFailure(Processing, Processing?.SetupError);
                SetupFailure(Journey, Journey?.SetupError);
                SetupFailure(Blueprint, Blueprint?.SetupError);
                SetupFailure(Tools, Tools?.SetupError);
                SetupFailure(Fishing, Fishing?.SetupError);
                SetupFailure(Combat, Combat?.SetupError);
                SetupFailure(Afk, Afk?.SetupError);
                Report.Report("instrument-guide", "setup", Guide?.Strikes.Failure, "strike-unavailable");
                SetupFailure(View, View?.SetupError);
                SetupFailure(Companions, Companions?.SetupError);
                SetupFailure(Movement, Movement?.SetupError);
                if (Movement != null)
                {
                    var fall = Movement.FallHost;
                    Report.Report("smart-fall", "mount-data", fall.MountSetupError, "mount-data-unavailable");
                    Report.Report("smart-fall", "cobweb-hook", fall.CobwebSetupError, "cobweb-unavailable", cleanup: fall.CobwebCleanupError);
                    Report.Report("smart-fall", "grapple-hook", JueMingR.TerrariaHost.Movement.SmartFallGrappleHooks.SetupError,
                        "grapple-unavailable", cleanup: JueMingR.TerrariaHost.Movement.SmartFallGrappleHooks.CleanupError);
                    if (fall.MountSetupError != null || fall.CobwebSetupError != null ||
                        JueMingR.TerrariaHost.Movement.SmartFallGrappleHooks.SetupError != null)
                        pendingFailureNotice = "部分防摔方式初始化失败，暂时无法使用。";
                }
            }

            private void SetupFailure(IRuntimeFeature owner, Exception error)
            {
                if (error != null) Report.Report(owner.GetType().Name, "setup", error, "capability-unavailable");
            }

            private void PollOwners()
            {
                Optional("preferences", "poll", c => c.preferences.Update());
                Optional("notes", "poll", c => c.notes.Update());
                Optional("onboarding", "poll", c => c.onboarding?.Poll(), feature: onboarding);
                // These pumps can publish command ownership, settle transactions,
                // or cancel existing operations. A partial result is not replayable.
                Optional("item-settings", "poll", c => c.items?.PollPreferences(), feature: items);
                FeatureCall(QuickItems, "poll", f => f.Poll());
                FeatureCall(CoinDeposit, "poll", f => f.Poll());
                FeatureCall(Recovery, "poll", f => f.Poll());
                Optional("processing-settings", "poll", c => c.Processing?.Poll(), feature: Processing);
                FeatureCall(Blueprint, "poll", f => f.Poll());
                FeatureCall(Tools, "poll", f => f.Poll());
                Optional("fishing-settings", "poll", c => c.Fishing?.Poll(), feature: Fishing);
                FeatureCall(Combat, "poll", f => f.Poll());
                FeatureCall(Afk, "poll", f => f.Poll());
                FeatureCall(Guide, "poll", f => f.Poll());
                FeatureCall(InstrumentLibrary, "poll", f => f.Poll());
                FeatureCall(CombatObservation, "poll", f => f.Poll());
                Optional("combat-experiments", "poll", c => c.CombatExperiments?.Poll(), feature: CombatExperiments);
                Optional("labels-settings", "poll", c => c.Labels?.PollPreferences(), feature: Labels);
                Optional("targets-settings", "poll", c => c.WorldTargets?.PollPreferences(), feature: WorldTargets);
                Optional("objects-settings", "poll", c => c.WorldObjects?.PollPreferences(), feature: WorldObjects);
                Optional("information-settings", "poll", c => c.Information?.PollPreferences(), feature: Information);
                Optional("weapon-stats-settings", "poll", c => c.WeaponStats?.PollPreferences(), feature: WeaponStats);
                Optional("guidance-settings", "poll", c => c.Guidance?.PollPreferences(), feature: Guidance);
                Optional("death-settings", "poll", c => c.DeathRecords?.PollPreferences(), feature: DeathRecords);
                Optional("map-settings", "poll", c => c.MapFeatures?.PollPreferences(), feature: MapFeatures);
                Optional("footprint-settings", "poll", c => c.Footprints?.PollPreferences(), feature: Footprints);
                Optional("biome-settings", "poll", c => c.runtime.SetFeatureEnabled(c.preferences.BiomeLoaded && c.preferences.BiomeEnabled));
            }

            internal void BeforeSearchInput()
            {
                Optional("map-search", "input", c => c.MapFeatures?.Search.Layer.BeforeInput(),
                    (c, e) => c.MapFeatures?.Search.Layer.Suspend(), MapFeatures);
            }

            internal void DispatchInput()
            {
                try { ProcessNativeCompanionCreationInput(); }
                catch (Exception error) { Input.RetireSample(); Shell?.FailClosed("creation-input", error); }
                Optional("browser-input", "input", c => c.Browser?.ProcessInput(), (c, e) => c.Browser?.SuspendTargets());
                Optional("map-search", "input", c => c.MapFeatures?.Search.Layer.ProcessInput(),
                    (c, e) => c.MapFeatures?.Search.Layer.Suspend(), MapFeatures);
                Optional("landmarks", "input", c => c.MapFeatures?.LandmarkLayer.ProcessInput(), (c, e) => c.MapFeatures?.LandmarkLayer.Invalidate(), MapFeatures);
                Optional("footprints", "input", c => c.Footprints?.Layer.ProcessInput(), (c, e) => c.Footprints?.Layer.Invalidate(), Footprints);
                // The footprint layer normally consumes these after landmarks.
                // Also retire them when its callback was suspended or failed.
                if (Input.OwnedMouseMask != 0 && (Footprints == null || InputPaused("footprints", Footprints)))
                    Input.ConsumeOwnedMouseEdges();
                try { Shell?.ProcessInput(); }
                catch (Exception error) { Input.RetireSample(); Shell?.FailClosed("input", error); }
                Optional("worldgen-preview", "input", c => c.ProcessWorldGenPreviewInput(), (c, e) => c.DisposeWorldGenPreview());
                Optional("map-markers", "input", c => c.MapFeatures?.Layer.ProcessInput(), (c, e) => c.MapFeatures?.Layer.SuspendInput(), MapFeatures);
                FeatureCall(Movement, "input", f => f.ObserveInput());
                FeatureCall(Combat, "input", f => f.Sample());
                FeatureCall(CombatObservation, "input", f => f.SampleMouse());
                FeatureCall(Blueprint, "input", f => f.ProcessInput());
                FeatureCall(Afk, "input", f => f.Sample());
            }

            private void PrepareDisplays()
            {
                Optional("information", "prepare", c => c.Information?.PrepareHud(), (c, e) => c.Information?.DisplayFailed(e), Information);
                Optional("guidance", "prepare", c => c.Guidance?.World.Prepare(), (c, e) => c.Guidance?.World.DisplayFailed(), Guidance);
                Optional("combat-markers", "prepare", c => c.CombatObservation?.World.Prepare(), (c, e) => c.CombatObservation?.World.DisplayFailed(), CombatObservation);
                Optional("explosion-range", "prepare", c => c.CombatObservation?.Explosions.Prepare(), (c, e) => c.CombatObservation?.Explosions.DisplayFailed(), CombatObservation);
            }

            internal void DrawInformation()
            {
                Optional("information", "draw", c =>
                {
                    var info = c.Information;
                    if (info == null) return;
                    if (info.Adjustment.Active) info.Pointer.Begin(info.Tick, info.Session);
                    info.Hud.Draw(Main.spriteBatch, info.Adjustment.Active);
                }, (c, e) => c.Information?.DisplayFailed(e), Information);
                Optional("weapon-stats", "draw", c =>
                {
                    var weaponStats = c.WeaponStats;
                    if (weaponStats == null) return;
                    // Draw order matches inverse input priority (back-to-front):
                    // Non-modal HUDs (bottom -> top) followed by ChestSearchHud (top non-modal) and any open modal panels on top.
                    weaponStats.Hud.Draw(Main.spriteBatch);
                    weaponStats.BossDebuffHud.Draw(Main.spriteBatch);
                    weaponStats.BossDamageRefHud.Draw(Main.spriteBatch);
                    weaponStats.SpawnZoneHud.DrawUi(Main.spriteBatch);
                    weaponStats.FarmStatsHud.DrawUi(Main.spriteBatch);
                    weaponStats.BossTacticalHud.DrawUi(Main.spriteBatch);
                    weaponStats.HousingAssistantHud.DrawUi(Main.spriteBatch);
                    if (weaponStats.CraftTreeHud.ExplorerVisible)
                    {
                        weaponStats.PartyStatusHud.DrawUi(Main.spriteBatch);
                        weaponStats.WorldTimingCapsuleHud.DrawUi(Main.spriteBatch);
                        weaponStats.TravelingMerchantHud.DrawUi(Main.spriteBatch);
                        weaponStats.MusicPlayerHud.DrawOverlayUi(Main.spriteBatch);
                        weaponStats.ChestSearchHud.DrawUi(Main.spriteBatch);
                        weaponStats.NpcDiscountHud.DrawUi(Main.spriteBatch);
                        weaponStats.CraftTreeHud.DrawUi(Main.spriteBatch);
                    }
                    else
                    {
                        weaponStats.CraftTreeHud.DrawUi(Main.spriteBatch);
                        weaponStats.PartyStatusHud.DrawUi(Main.spriteBatch);
                        weaponStats.WorldTimingCapsuleHud.DrawUi(Main.spriteBatch);
                        weaponStats.TravelingMerchantHud.DrawUi(Main.spriteBatch);
                        weaponStats.MusicPlayerHud.DrawOverlayUi(Main.spriteBatch);
                        weaponStats.ChestSearchHud.DrawUi(Main.spriteBatch);
                        weaponStats.NpcDiscountHud.DrawUi(Main.spriteBatch);
                    }
                    weaponStats.WhipConfigPanel.Draw(Main.spriteBatch);
                    weaponStats.BossDebuffConfigPanel.Draw(Main.spriteBatch);
                    weaponStats.PixelArtHud.DrawUi(Main.spriteBatch);
                    weaponStats.VanityWardrobeHud.DrawUi(Main.spriteBatch);
                    weaponStats.VfxAtmosphereHud.DrawUi(Main.spriteBatch);
                    weaponStats.MusicPlayerHud.DrawModalUi(Main.spriteBatch);
                    weaponStats.BaseTimelapseHud.DrawUi(Main.spriteBatch);
                    weaponStats.ArcadeHallHud.DrawUi(Main.spriteBatch);
                    weaponStats.BuildLabHud.DrawUi(Main.spriteBatch);
                    weaponStats.BestiaryTrackerHud.DrawUi(Main.spriteBatch);
                }, (c, e) => c.WeaponStats?.DisplayFailed(), WeaponStats);
            }

            internal void DrawWorldLayers()
            {
                Optional("labels", "draw", c => c.Labels?.World.Draw(), (c, e) => c.Labels?.World.Suspend(e), Labels);
                Optional("world-targets", "draw", c => c.WorldTargets?.World.Draw(), (c, e) => c.WorldTargets?.World.Suspend(e), WorldTargets);
                Optional("world-objects", "draw", c => c.WorldObjects?.World.Draw(), (c, e) => c.WorldObjects?.World.Suspend(e), WorldObjects);
                Optional("guidance", "draw", c => c.Guidance?.World.Draw(), (c, e) => c.Guidance?.World.DisplayFailed(), Guidance);
                if (entityLayerStatus == Rendering.WorldLayerStatus.Ready && MapFeatures?.Search.Selection.Tracking.Count > 0)
                    Optional("map-search-world", "draw", c => c.MapFeatures.Search.World.Draw(c.MapFeatures.Search, c.Guidance?.World), feature: MapFeatures);
                Optional("combat-markers", "draw", c => c.CombatObservation?.World.Draw(), (c, e) => c.CombatObservation?.World.DisplayFailed(), CombatObservation);
                Shell?.InvalidateZonePass();
                if (entityLayerStatus != Rendering.WorldLayerStatus.Ready) return;
                Optional("instrument-guide", "draw", c => c.Guide?.World.Draw(c.Guide),
                    (c, e) => c.Guide?.SuspendDisplay(), Guide);
                Optional("grapple-range", "draw", c => c.Movement?.DrawGrappleRange(), feature: Movement);
                Optional("explosion-range", "draw", c => c.CombatObservation?.Explosions.Draw(), (c, e) => c.CombatObservation?.Explosions.DisplayFailed(), CombatObservation);
                Optional("mining", "draw", c => c.Tools?.Mining.Draw(), (c, e) => c.Tools?.Mining.DisplayFailed(), Tools);
                Optional("chest-locator", "draw", c => c.Browser?.Locator.Draw(), (c, e) => c.Browser?.Locator.SuspendDisplay());
                // These overlays borrow the native batch without replacing its
                // state. A failed zone atlas upload cannot retire projections.
                Optional("zones", "draw", c => c.Blueprint?.World.DrawZones(), (c, e) => c.Shell?.SuspendZoneDrawing(), Blueprint);
                Optional("blueprint", "draw", c => c.Blueprint?.World.Draw(), (c, e) => c.Blueprint?.World.Suspend(), Blueprint);
                Optional("weapon-stats-world", "draw", c =>
                {
                    var ws = c.WeaponStats;
                    if (ws == null) return;
                    ws.VfxAtmosphereRenderer.DrawWorld();
                    ws.BaseTimelapseHud.DrawWorld();
                    ws.MusicPlayerHud.DrawWorldLyrics();
                    ws.SpawnZoneHud.DrawWorld();
                    ws.HousingAssistantHud.DrawWorld();
                    ws.HoikHud.DrawWorld();
                    ws.ChestSearchHud.DrawWorld();
                    ws.RareDropRadarHud.DrawWorld();
                }, (c, e) =>
                {
                    var ws = c.WeaponStats;
                    if (ws == null) return;
                    ws.VfxAtmosphereRenderer.Clear();
                    ws.BaseTimelapseHud.Clear();
                    ws.SpawnZoneHud.Clear();
                    ws.HousingAssistantHud.Clear();
                    ws.HoikHud.Clear();
                    ws.ChestSearchHud.Clear();
                    ws.RareDropRadarHud.Clear();
                }, WeaponStats);
            }

            internal void DrawToolbar()
            {
                if (paused != null && pausedGeneration == runtime.SharedRuntime.Generation && paused.Contains("blueprint-toolbar"))
                {
                    Blueprint?.Toolbar.OmitFromFrame();
                    return;
                }
                Optional("blueprint-toolbar", "draw", c => c.Blueprint?.Toolbar.Draw(), (c, e) => c.Blueprint?.Toolbar.Cancel(), Blueprint);
                Optional("hover-dps-preview", "draw", c => c.WeaponStats?.HoverDpsPreviewHud.Draw(Main.spriteBatch), feature: WeaponStats);
            }
        }
    }
}
