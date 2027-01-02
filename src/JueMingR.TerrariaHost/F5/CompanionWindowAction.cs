using System;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Hotkeys;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private CompanionZoneMap shownZones;
        private string shownZoneStatus;
        private bool zoneSaving;
        private static readonly string[] WorldSwitch = { "开启", "关闭" };
        private static readonly string[] Visibility = { "配置", "开启", "关闭" };
        private static readonly string[] StartEdit = { "开始" };
        private static readonly string[] StartEditWithKey = { "开始", "键" };

        private void BeginSettings(float x, float y, float width)
        {
            configurationViewport = new F5Rect(x, y, width, Math.Max(0, bodyView.Bottom - y));
            contentY = y - bodyOffset;
        }

        // A successful world save publishes a new immutable map. The profile
        // revision cannot invalidate this view, including on a failed write.
        private bool ZonesChanged => !ReferenceEquals(shownZones, CompanionZones.Current) ||
            shownZoneStatus != CompanionZones.Error || zoneSaving != CompanionZones.Saving;

        private void BuildActionPage(CompanionProfile profile, float row)
        {
            SettingsHeading("当前队友");
            SettingsRows(profile, CompanionSetting.Follow, CompanionSetting.AutoTeleportEnabled, CompanionSetting.PathLine);
            ConfigurationRecall(profile, configurationViewport.X, configurationViewport.Width, ref contentY);
            BuildConstructionRow(profile, row);
            BuildWorldRows(row);
        }

        private void BuildWorldRows(float row)
        {
            SettingsHeading("当前世界");
            shownZones = CompanionZones.Current;
            shownZoneStatus = CompanionZones.Error;
            zoneSaving = CompanionZones.Saving;
            // A retryable tint failure already has the world's one-shot feedback.
            // Inserting a status row above a narrow last entry would evict its anchor.
            if (!string.IsNullOrEmpty(shownZoneStatus) && !zoneSaving && !(tintPopup.Visible && CompanionZones.CanEdit))
                ConfigurationText(shownZoneStatus, row);
            tintAnchor = null;
            foreach (var action in new[] { CompanionZoneAction.Forbid, CompanionZoneAction.Edit,
                CompanionZoneAction.Build, CompanionZoneAction.Interact, CompanionZoneAction.Move })
                ZoneRow(action, configurationViewport.X, ref contentY);
            FinishConfiguration();
        }

        private void ZoneRow(CompanionZoneAction item, float x, ref float y)
        {
            rowElements.Clear();
            var map = shownZones;
            var kind = item.Kind;
            bool edit = item == CompanionZoneAction.Edit, active = item.Active(map);
            string[] actions = HotkeyClicked == null
                ? (edit ? StartEdit : kind == ZoneKind.None ? WorldSwitch : Visibility)
                : (edit ? StartEditWithKey : kind == ZoneKind.None ? SwitchActions : ConfigurableActions);
            new F5RowLayout(rowElements, measure).Row(ref y, x, configurationViewport.Width, item.Name, actions);
            foreach (var element in rowElements)
            {
                var r = element.Rect;
                if (element.Kind == F5ElementKind.Panel) { AddActorHeader(r, configurationViewport); continue; }
                if (!ConfigurationVisible(r)) continue;
                if (element.Kind == F5ElementKind.Text) { labels.Add(element); continue; }
                if (element.Kind == F5ElementKind.Hotkey)
                {
                    ConfigurationBinding(item.Id, r, edit ? "双击设置编辑禁区快捷键" : F5HotkeyHints.Toggle);
                    continue;
                }
                string action = element.Text;
                bool on = action == "开启", off = action == "关闭";
                var button = ConfigurationButton("zone-" + kind + "/" + action, action, r, () =>
                {
                    if (ZonesChanged || !ReferenceEquals(map, CompanionZones.Current) || CompanionZones.Saving) return;
                    if (action == "开始")
                    {
                        if (CreationShell?.StartZoneEditor() != true)
                            ShowNotice(string.IsNullOrEmpty(CompanionZones.Error) ? "请先关闭背包或结束当前操作。" : CompanionZones.Error);
                        return;
                    }
                    if (active != on) item.Set(on);
                }, on && active || off && !active, off && !active);
                button.Element = element;
                button.Enabled = CompanionZones.CanEdit && !rename.AwaitingReceipt;
                if (action == "配置")
                {
                    button.TintKind = kind;
                    button.Execute = () => ToggleTint(button, map);
                    if (tintPopup.Visible && kind == tintKind)
                    {
                        tintAnchor = button;
                        button.Enabled = true; // This entry may close even during an accepted write.
                    }
                }
                button.ActionVersion = map.Revision;
                button.Hint = !button.Enabled ? shownZoneStatus : kind != ZoneKind.None ? "隐藏后，禁区限制仍然生效。" :
                    action == "开始" ? "框选区域，确认后所有队友共用。" : "关闭后，拆建仍受禁区限制。";
            }
        }
    }
}
