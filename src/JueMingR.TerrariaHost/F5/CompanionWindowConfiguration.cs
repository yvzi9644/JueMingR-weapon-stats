using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Hotkeys;
using Terraria;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private static readonly string[] SwitchActions = { "开启", "关闭", "键" };
        private static readonly string[] FishingStorageActions = { "所有", "任务鱼", "关闭", "键" };
        private static readonly string[] ConfigurableActions = { "配置", "开启", "关闭", "键" };
        private static readonly string[] LifeActions = { "配置", "智能", "快速", "关闭", "键" };
        private static readonly string[] RecallActions = { "传送", "键" };
        private static readonly string[] RecallButtonOnly = { "传送" };
        private const string ManualRecallControl = "manual-wormhole";
        private static readonly F5RowDescription autoTeleportDescription = new F5RowDescription("auto-warp",
            "到达条件后AI尝试自动传送到玩家");
        private static readonly F5RowDescription pathLineDescription = new F5RowDescription("path-line",
            "实线显示当前动作，虚线显示后续路线");
        private static readonly F5RowDescription captureDescription = new F5RowDescription("capture",
            "有虫网且能安全挥网时，顺手捕捉身边的小动物。");
        private static readonly F5RowDescription chumDescription = new F5RowDescription("fish-chum",
            Fishing.HostFishing.ChumHelp);
        private F5Rect configurationViewport, configurationNameRect;
        private string configurationName;
        private CompanionProfile deletionTarget;
        private long deletionSession;
        private IReadOnlyList<CompanionDeletion> shownDeletions;
        private readonly List<F5Element> rowElements = new List<F5Element>();
        private F5Rect ConfigurationScrollView => configurationViewport.Width > 0 ? configurationViewport : bodyView;

        private void RetireConfigurationInput()
        {
            // World actions keep their ID across profile switches, but their
            // first click and open recorder belong to the old view.
            ClearConstructionView();
            hotkeyAnchorSession = 0;
            rename.CancelEdit();
            RetireFishingPane();
            CloseConfigurationPopups();
            confirmingReset = false; deletionTarget = null; CancelEdit();
        }

        private void CloseConfigurationPopups()
        {
            CloseTint();
            CloseSupplyPopup();
            autoTeleportPopup.Close();
            nursePaymentPopup.Close();
        }

        // Editor disappears while a rename is in flight. Preserve its draft until
        // the receipt arrives, including the frame before a failed edit resumes.
        // Allow live profiles to be deleted, but never with a previous name.
        private bool CanMaintain(CompanionProfile displayed)
        {
            var current = CurrentProfile();
            return current != null && current.Id == displayed.Id && current.OwnerId == displayed.OwnerId &&
                current.Name == displayed.Name && !rename.HasDraft && !host.Renaming(displayed.Id);
        }

        private void BuildConfiguration(CompanionProfile profile, float row)
        {
            bool canMaintain = CanMaintain(profile);
            if (!canMaintain) confirmingReset = false;
            if (deletionTarget != null && !CanMaintain(deletionTarget)) deletionTarget = null;
            float x = bodyView.X + 8, width = bodyView.Width - 16, y = bodyView.Y;
            configurationName = host.ProfileLabel(profile);
            float nameWidth = BuildProfileName(profile, x, y, width, row);
            selectedStatusLabel = labels.Count;
            labels.Add(new F5Element(F5ElementKind.Text, new F5Rect(x + nameWidth + 8, y, width - nameWidth - 8, row),
                host.Status(selected), default(F5Size), .65f, F5Command.None));
            respawnLabel = labels.Count;
            labels.Add(new F5Element(F5ElementKind.Text, new F5Rect(x, y + row, width, 22),
                host.RespawnStatus(selected), default(F5Size), .65f, F5Command.None));
            y += row + 24;
            BeginSettings(x, y, width);
            if (host.HasUnconfirmedStorage(profile.Id))
                ConfigurationText(HostCompanions.FishingDepositUnconfirmedMessage, row);
            if (fishingPage)
            {
                BuildFishingRows(profile, row);
                return;
            }
            if (page == ActionPage)
            {
                BuildActionPage(profile, row);
                return;
            }
            BuildDeletionReceipts(row);
            SettingsHeading("行为");
            SettingsRows(profile, CompanionSetting.Attack, CompanionSetting.AutoCapture, CompanionSetting.Respawn,
                CompanionSetting.Life, CompanionSetting.Mana);
            SettingsHeading("增益");
            SettingsRows(profile, CompanionSetting.Buff, CompanionSetting.Growth, CompanionSetting.Nurse, CompanionSetting.Furniture);
            SettingsHeading("管理");
            if (!confirmingReset && deletionTarget == null) BuildRenameAction(profile, row);
            if (host.SaveFailed(selected))
                ConfigurationAction("retry-save", "保存失败 · 重试保存", () => Command(() => host.RetrySave(selected)), row);
            if (!confirmingReset && deletionTarget == null)
            {
                contentY = BuildAiActions(configurationViewport.X, contentY, configurationViewport.Width, configurationViewport,
                    new (string, string, Action, bool)[] {
                        ("restore-behavior", "恢复行为设置", () => { if (CanMaintain(profile)) Command(() => host.RestoreBehavior(selected)); }, canMaintain),
                        ("request-reset", "清空配置", () =>
                        {
                            if (!CanMaintain(profile)) return;
                            RetireConfigurationInput(); confirmingReset = true; Invalidate();
                        }, canMaintain),
                        ("request-delete", "删除人物", () =>
                        {
                            long session = host.DeletionViewSession;
                            if (session == 0 || !CanMaintain(profile)) return;
                            RetireConfigurationInput();
                            deletionTarget = profile; deletionSession = session;
                            Invalidate();
                        }, canMaintain)
                    }, alignLastRight: true);
            }
            else if (confirmingReset)
            {
                ConfigurationText("将清空「" + configurationName + "」的物品、装备、成长和 AI 设置。", row);
                ConfigurationText("保留名字、外观、难度和归属。", row);
                long session = host.DeletionViewSession;
                ConfigurationAction("confirm-reset", "确认清空配置", () =>
                {
                    if (!confirmingReset || !CanMaintain(profile) || session == 0 || host.DeletionViewSession != session) return;
                    if (host.Reset(profile.Id)) confirmingReset = false;
                    ShowNotice(host.Feedback); Invalidate();
                }, row);
                ConfigurationAction("cancel-reset", "取消", () => { confirmingReset = false; Invalidate(); }, row);
            }
            else
            {
                var target = deletionTarget;
                long session = deletionSession;
                ConfigurationText("删除「" + host.ProfileLabel(target) + "」及其物品、成长和专属配置。", row);
                ConfigurationText("删除后无法通过重新加入恢复。", row);
                ConfigurationAction("confirm-delete", "确认删除人物", () =>
                {
                    if (!ReferenceEquals(deletionTarget, target) || !CanMaintain(target) || host.DeletionViewSession != session) return;
                    RetireConfigurationInput();
                    if (host.DeleteCompanion(target.OwnerId, target.Id, session))
                    {
                        CancelSelectionModes(); pendingCreatedId = Guid.Empty; pendingCreatedName = null;
                        bodyOffset = 0;
                    }
                    ShowNotice(host.Feedback); Invalidate();
                }, row);
                ConfigurationAction("cancel-delete", "取消", () => { deletionTarget = null; Invalidate(); }, row);
            }
            FinishConfiguration();
        }

        private void BuildDeletionReceipts(float row)
        {
            long session = host.DeletionViewSession;
            if (session == 0) return;
            foreach (var deletion in host.Deletions)
            {
                string name = host.ProfileLabel(deletion);
                string status = deletion.Error ?? (deletion.Finishing ? "正在确认删除结果。" : deletion.FilesRemoved ? "正在清理快捷键。" : "正在删除人物。");
                string line = name + " · " + status;
                float width = configurationViewport.Width;
                if (measure(line, .65f).Width <= width) ConfigurationText(line, row);
                else
                {
                    ConfigurationText(name, row);
                    if (deletion.Error != null)
                    {
                        var bounds = new F5Rect(configurationViewport.X, contentY, width, row);
                        if (ConfigurationVisible(bounds)) Text(StatusFirstSentence(status), bounds, .65f);
                        contentY += row + 4;
                    }
                    else ConfigurationText(status, row);
                }
                if (deletion.Error != null)
                {
                    var retry = ConfigurationAction("retry-delete-" + deletion.ProfileId + "/" + deletion.OwnerId, "重试删除", () =>
                    {
                        // The receipt belongs to the physical archive; only
                        // this click belongs to the human who viewed it.
                        if (host.DeletionViewSession != session) return;
                        host.RetryCompanionDeletion(deletion.OwnerId, deletion.ProfileId);
                        ShowNotice(host.Feedback); Invalidate();
                    }, row);
                    if (retry != null) retry.Hint = name + "\n" + deletion.Error;
                }
            }
        }

        private static string StatusFirstSentence(string text)
        {
            int end = text.IndexOf('。');
            return end < 0 ? text : text.Substring(0, end + 1);
        }

        private void FinishConfiguration()
        {
            bodyMaximum = Math.Max(0, (int)Math.Ceiling(contentY + bodyOffset - configurationViewport.Bottom));
            if (bodyOffset > bodyMaximum) { bodyOffset = bodyMaximum; bodyOffsetClamped = true; Invalidate(); }
        }

        private void SettingsHeading(string title)
        {
            var size = measure(title, .7f);
            float height = Math.Max(24, size.Height + 6);
            var rect = new F5Rect(configurationViewport.X + 4, contentY, size.Width, height);
            if (ConfigurationVisible(rect))
            {
                labels.Add(new F5Element(F5ElementKind.Text,rect,title,size,.7f,F5Command.None));
                var divider = new F5Rect(rect.Right + 8, rect.Y + height / 2, configurationViewport.Right - rect.Right - 12, 1);
                if (divider.Width > 0) labels.Add(new F5Element(F5ElementKind.Divider, divider, null, default, 0, F5Command.None));
            }
            contentY += height + 3;
        }

        private void SettingsRows(CompanionProfile profile, params CompanionSetting[] settings)
        {
            var behavior = profile.Behavior;
            foreach (var setting in settings)
                ConfigurationRow(profile, behavior, setting, configurationViewport.X, configurationViewport.Width, ref contentY);
        }

        private void ConfigurationRecall(CompanionProfile profile, float x, float width, ref float y)
        {
            rowElements.Clear();
            new F5RowLayout(rowElements, measure).Row(ref y, x, width, CompanionHotkeys.RecallName,
                HotkeyClicked == null ? RecallButtonOnly : RecallActions);
            foreach (var element in rowElements)
            {
                var bounds = element.Rect;
                if (element.Kind == F5ElementKind.Panel) AddActorHeader(bounds, configurationViewport);
                else if (ConfigurationVisible(bounds))
                {
                    if (element.Kind == F5ElementKind.Text) labels.Add(element);
                    else if (element.Kind == F5ElementKind.Hotkey)
                        ConfigurationBinding(CompanionHotkeys.RecallId(profile), bounds, F5HotkeyHints.CompanionRecall);
                    else
                    {
                        var control = ManualRecallButton(ManualRecallControl, profile, bounds);
                        control.Element = element;
                    }
                }
            }
        }

        private Control ManualRecallButton(string key, CompanionProfile profile, F5Rect bounds)
        {
            bool manualRevive = host.ManualReviveState(profile.Id, out bool canRevive, out string reason);
            Action CreateAction(bool reviveAtCreation)
            {
                var pressedProfile = CurrentProfile();
                if (pressedProfile?.Id != profile.Id) return () => { };
                long activation = host.ActivationGeneration(profile.Id);
                long session = host.CreationSessionToken;
                long epoch = pressedProfile.DataEpoch;
                Player expectedBody = host.GetBody(profile.Id);
                Guid ownerId = pressedProfile.OwnerId;
                return () =>
                {
                    var current = CurrentProfile();
                    if (current?.Id == profile.Id && current.OwnerId == ownerId && current.DataEpoch == epoch &&
                        host.CreationSessionToken == session && host.ActivationGeneration(profile.Id) == activation &&
                        ReferenceEquals(host.GetBody(profile.Id), expectedBody))
                    {
                        bool currentManualRevive = host.ManualReviveState(profile.Id, out bool mayRevive, out _);
                        if (currentManualRevive != reviveAtCreation) return;
                        if (reviveAtCreation)
                        {
                            if (mayRevive) host.TryManualRevive(profile.Id, session, activation, epoch, expectedBody);
                        }
                        else if (host.QueryManualRecall(profile.Id, out _)) host.TryManualRecall(profile.Id);
                    }
                };
            }
            var control = ConfigurationButton(key, manualRevive ? "复活" : "传送", bounds, CreateAction(manualRevive));
            control.ProfileId = profile.Id;
            control.ManualRevive = manualRevive;
            control.ManualActionFactory = CreateAction;
            control.ManualActionBaseKey = control.Key;
            control.ManualActionMode = manualRevive;
            control.ManualActionEnabled = manualRevive ? canRevive : host.QueryManualRecall(profile.Id, out reason);
            control.ManualActionReason = reason;
            control.Enabled = control.ManualActionEnabled;
            if (reason != null) control.Hint = reason;
            control.ManualActionSession = host.CreationSessionToken;
            control.ManualActionActivation = host.ActivationGeneration(profile.Id);
            control.ManualActionEpoch = profile.DataEpoch;
            control.ManualActionBody = host.GetBody(profile.Id);
            control.ActionVersion = ++manualActionVersion;
            control.Key = control.ManualActionBaseKey + "/" + control.ManualActionSession + "/" +
                control.ManualActionActivation + "/" + control.ManualActionEpoch + "/manual/" + control.ActionVersion;
            control.ManualRecall = true;
            return control;
        }

        private void ConfigurationBinding(string id, F5Rect rect, string hint)
        {
            var control = Button("binding-" + id, "", rect, null, !rename.AwaitingReceipt);
            control.HotkeyId = id;
            // Freeze the human context from the first click, not just the
            // shared profile ID and the popup's final visible anchor.
            control.Execute = () =>
            {
                hotkeyAnchorSession = host.DeletionViewSession;
                if (hotkeyAnchorSession == 0 || !control.Enabled || rename.AwaitingReceipt) return;
                CloseConfigurationPopups();
                HotkeyClicked(id, control.Rect);
            };
            control.Hint = control.Enabled ? hint : host.Status(selected);
        }

        private void ConfigurationRow(CompanionProfile profile, CompanionBehavior behavior, CompanionSetting setting,
            float x, float width, ref float y)
        {
            bool building = (setting == CompanionSetting.Follow || setting == CompanionSetting.FishingMode) && host.Constructing(profile.Id);
            bool occupied = building || setting == CompanionSetting.Follow && host.IsFishing(profile.OwnerId, profile.Id);
            bool activity = setting == CompanionSetting.FishingMode;
            int mode = activity ? (host.IsFishing(profile.OwnerId, profile.Id) ? 1 : 0) :
                setting == CompanionSetting.Follow ? host.EffectiveFollow(profile) : behavior.SettingValue(setting);
            bool automaticTeleport = setting == CompanionSetting.AutoTeleportEnabled;
            bool available = !occupied && (activity ? mode != 0 || host.CanStartFishing(profile.OwnerId, profile.Id)
                : !CompanionBehavior.IsFishingSetting(setting) || host.CanUseFishingPreferences(profile.Id));
            string[] actions = setting == CompanionSetting.FishingStorage ? FishingStorageActions :
                setting == CompanionSetting.Life ? LifeActions :
                setting == CompanionSetting.Nurse || setting == CompanionSetting.Mana || setting == CompanionSetting.Buff ||
                    setting == CompanionSetting.Growth || automaticTeleport ? ConfigurableActions : SwitchActions;
            if (HotkeyClicked == null) actions = actions.Take(actions.Length - 1).ToArray();
            rowElements.Clear();
            new F5RowLayout(rowElements, measure).Row(ref y, x, width, CompanionHotkeys.Name(setting), actions,
                description: automaticTeleport ? autoTeleportDescription :
                    setting == CompanionSetting.AutoCapture ? captureDescription :
                    setting == CompanionSetting.FishingChum ? chumDescription :
                    setting == CompanionSetting.PathLine ? pathLineDescription : null);
            int actionIndex = 0;
            foreach (var element in rowElements)
            {
                var r = element.Rect;
                if (element.Kind == F5ElementKind.Panel)
                {
                    AddActorHeader(r, configurationViewport);
                    continue;
                }
                if (element.Kind == F5ElementKind.Text)
                {
                    if (ConfigurationVisible(r)) labels.Add(element);
                    continue;
                }
                string action = actions[actionIndex++];
                if (!ConfigurationVisible(r)) continue;
                if (action == "键")
                {
                    ConfigurationBinding(CompanionHotkeys.Id(profile, setting), r, F5HotkeyHints.Toggle);
                    continue;
                }
                int value = action == "关闭" ? 0 : action == "智能" || action == "任务鱼" ? 2 : 1;
                bool configure = action == "配置";
                bool current = !configure && value == mode;
                var button = ConfigurationButton("config-" + setting + "/" + action, action, r,
                    configure ? null : (Action)(() => SetConfigurationSetting(setting, value)),
                    current, current && mode == 0);
                button.Element = element;
                button.Enabled = available && !rename.AwaitingReceipt;
                if (rename.AwaitingReceipt) button.Hint = host.Status(profile.Id);
                else if (building) button.Hint = HostCompanions.ConstructionBusy;
                else if (occupied) button.Hint = "正在钓鱼";
                else if (activity && !available) button.Hint = "人物加入世界并可以行动后，才能开启钓鱼模式。";
                if (configure)
                {
                    if (setting == CompanionSetting.Nurse)
                    {
                        button.Execute = () => { CloseTint(); CloseSupplyPopup(); autoTeleportPopup.Close(); ToggleNursePaymentPopup(profile, button); hint.Hide(); };
                        nursePaymentAnchor = button;
                    }
                    else if (automaticTeleport)
                    {
                        button.Execute = () => { CloseTint(); CloseSupplyPopup(); nursePaymentPopup.Close(); autoTeleportPopup.Toggle(profile); hint.Hide(); };
                        autoTeleportAnchor = button;
                    }
                    else
                    {
                        button.Execute = () => { CloseTint(); autoTeleportPopup.Close(); nursePaymentPopup.Close(); ToggleSupplyPopup(profile, setting, button); };
                        if (supplySetting == setting) supplyAnchor = button;
                    }
                }
            }
        }

        private void SetConfigurationSetting(CompanionSetting setting, int value)
        {
            var profile = CurrentProfile();
            if (profile == null || setting == CompanionSetting.Follow && host.IsFishing(profile.OwnerId, profile.Id)) return;
            if (setting == CompanionSetting.Follow)
            {
                Command(() => host.SetManualFollow(profile.OwnerId,profile.Id,value!=0));
                return;
            }
            if (CompanionBehavior.IsFishingSetting(setting))
            {
                Command(() => host.SetFishingControl(profile.OwnerId, profile.Id, setting, value));
                return;
            }
            if (setting == CompanionSetting.AutoTeleportEnabled)
            {
                Command(() => host.SetAutoTeleportSetting(profile.OwnerId, profile.Id, host.CreationSessionToken, profile.DataEpoch, setting, value));
                return;
            }
            var behavior = profile.Behavior;
            if (behavior.SettingValue(setting) == value) return;
            ApplySetting(behavior, setting, value);
            Command(() => host.SetBehavior(selected, behavior));
        }

        private static void ApplySetting(CompanionBehavior b, CompanionSetting setting, int value)
        {
            switch (setting)
            {
                case CompanionSetting.Follow: b.Follow = value != 0; break;
                case CompanionSetting.Attack: b.AttackEnabled = value != 0; break;
                case CompanionSetting.Life:
                    b.HealthRecoveryEnabled = value != 0;
                    if (value != 0) b.HealthRecoveryMode = (CompanionHealthRecoveryMode)value;
                    break;
                case CompanionSetting.Mana: b.ManaRecoveryEnabled = value != 0; break;
                case CompanionSetting.Buff: b.BuffEnabled = value != 0; break;
                case CompanionSetting.Growth: b.GrowthEnabled = value != 0; break;
                case CompanionSetting.Nurse: b.AllowNurse = value != 0; break;
                case CompanionSetting.Furniture: b.FurnitureEnabled = value != 0; break;
                case CompanionSetting.Respawn: b.AutoRespawn = value != 0; break;
                case CompanionSetting.AutoCapture: b.AutoCaptureEnabled = value != 0; break;
                case CompanionSetting.PathLine: b.PathLineEnabled = value != 0; break;
            }
        }

        private static int[] SupplyTypes(CompanionBehavior b, CompanionSupplyKind kind)
        {
            switch (kind)
            {
                case CompanionSupplyKind.Life: return b.ExcludedHealingTypes;
                case CompanionSupplyKind.Mana: return b.ExcludedManaTypes;
                case CompanionSupplyKind.Growth: return b.AllowedGrowthTypes;
                default: return b.AllowedBuffTypes;
            }
        }

        private static void UpdateSupplyTypes(CompanionBehavior b, CompanionSupplyKind kind, int[] members, bool add)
        {
            // Edit only the displayed card's types; buff cards carry one type.
            // Retain existing permissions outside that selection.
            var types = new SortedSet<int>(SupplyTypes(b, kind));
            if (add) types.UnionWith(members); else types.ExceptWith(members);
            switch (kind)
            {
                case CompanionSupplyKind.Life: b.ExcludedHealingTypes = types.ToArray(); break;
                case CompanionSupplyKind.Mana: b.ExcludedManaTypes = types.ToArray(); break;
                case CompanionSupplyKind.Growth: b.AllowedGrowthTypes = types.ToArray(); break;
                case CompanionSupplyKind.Buff: b.AllowedBuffTypes = types.ToArray(); break;
            }
        }

        private float ConfigurationWidth(string text, float scale = .7f) => Math.Max(42, (float)Math.Ceiling(measure(text, scale).Width + 16));

        private Control ConfigurationButton(string key, string text, F5Rect rect, Action execute,
            bool selectedValue = false, bool off = false, float scale = .7f)
        {
            var control = Button(key, text, rect, execute, true, selectedValue, off);
            if (scale != .7f) control.Element = new F5Element(F5ElementKind.Button, rect, text, measure(text, scale), scale, F5Command.None);
            return control;
        }

        private bool ConfigurationVisible(F5Rect r) => ActorVisible(r, configurationViewport);

        private void ConfigurationText(string text, float height)
        {
            if (measure(text, .65f).Width > configurationViewport.Width)
            {
                rowElements.Clear();
                new F5RowLayout(rowElements, measure).TextLines(text, configurationViewport.X, ref contentY, configurationViewport.Width, .65f);
                foreach (var element in rowElements) if (ConfigurationVisible(element.Rect)) labels.Add(element);
                contentY += 4;
                return;
            }
            var rect = new F5Rect(configurationViewport.X, contentY, configurationViewport.Width, height);
            if (ConfigurationVisible(rect)) Text(text, rect, .65f);
            contentY += height + 4;
        }

        private Control ConfigurationAction(string key, string text, Action execute, float row)
        {
            var rect = new F5Rect(configurationViewport.X, contentY, Math.Min(configurationViewport.Width, ConfigurationWidth(text)), row);
            var control = ConfigurationVisible(rect) ? ConfigurationButton(key, text, rect, execute) : null;
            contentY += row + 6;
            return control;
        }
    }
}
