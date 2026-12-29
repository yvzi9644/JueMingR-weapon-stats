using System;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Hotkeys;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private enum Pane { General, Action, Fishing }
        private Pane pane;
        private CompanionZoneMap shownZones;
        private string shownZoneStatus;
        private bool zoneSaving;
        private ZoneKind tintEditor;
        private Color tint;
        private static readonly string[] WorldSwitch = { "开启", "关闭" };
        private static readonly string[] Visibility = { "配置", "开启", "关闭" };
        private static readonly string[] StartEdit = { "开始" };
        private static readonly string[] StartEditWithKey = { "开始", "键" };
        private static readonly string[] ChannelNames = { "红", "绿", "蓝", "不透明度" };
        private static readonly Color[] ChannelInk = { Color.Salmon, Color.LightGreen, Color.LightBlue, Color.White };

        private void SelectPane(Pane value)
        {
            if (pane == value) return;
            RetireConfigurationInput();
            pane = value; bodyOffset = 0; notice = null; Invalidate();
        }

        private void ConfigurationTabs(float x, float y, float width, float row, bool hasProfile)
        {
            // World restrictions outlive the last character. Keep creation and
            // the world pane accessible without fabricating a personal profile.
            Button("configuration-general", "常规", new F5Rect(x, y, 64, row), () => SelectPane(Pane.General), true,
                pane == Pane.General || !hasProfile && fishingPage);
            Button("configuration-action", "行动", new F5Rect(x + 70, y, 64, row), () => SelectPane(Pane.Action), true, pane == Pane.Action);
            Button("configuration-fishing", "钓鱼", new F5Rect(x + 140, y, 64, row), () => SelectPane(Pane.Fishing), hasProfile, hasProfile && fishingPage);
            y += row + 6;
            configurationViewport = new F5Rect(x, y, width, Math.Max(0, bodyView.Bottom - y));
            contentY = y - bodyOffset;
        }

        // A successful world save publishes a new immutable map. The profile
        // revision cannot invalidate this view, including on a failed write.
        private bool ZonesChanged => !ReferenceEquals(shownZones, CompanionZones.Current) ||
            shownZoneStatus != CompanionZones.Error || zoneSaving != CompanionZones.Saving;

        private void BuildActionPage(CompanionProfile profile, float row)
        {
            ConfigurationText("当前队友", row);
            var behavior = profile.Behavior;
            ConfigurationPair(profile, behavior, CompanionSetting.Follow, CompanionSetting.AutoTeleportEnabled);
            ConfigurationPair(profile, behavior, CompanionSetting.PathLine, null, recall: true);
            BuildWorldRows(row);
        }

        private void BuildWorldRows(float row)
        {
            ConfigurationText("当前世界", row);
            shownZones = CompanionZones.Current;
            shownZoneStatus = CompanionZones.Error;
            zoneSaving = CompanionZones.Saving;
            if (!string.IsNullOrEmpty(shownZoneStatus) && !zoneSaving) ConfigurationText(shownZoneStatus, row);
            float top = contentY + bodyOffset - configurationViewport.Y;
            ZonePair(CompanionZoneAction.Forbid, CompanionZoneAction.Edit, row, ref top);
            ZonePair(CompanionZoneAction.Build, CompanionZoneAction.Interact, row, ref top);
            ZonePair(CompanionZoneAction.Move, null, row, ref top);
            FinishConfiguration();
        }

        private void ZonePair(CompanionZoneAction left, CompanionZoneAction right, float row, ref float top)
        {
            float x = configurationViewport.X, leftEnd = contentY, rightEnd = contentY;
            ZoneRow(left, x, top, ref leftEnd);
            if (right != null) ZoneRow(right, x + ConfigurationColumnWidth + 8, top, ref rightEnd);
            // Either column can wrap. Open the shared slider area below both
            // panels so the opposite column never covers a channel or button.
            // The next scroll target excludes any currently open sliders:
            // switching to a lower row first collapses the previous editor.
            float end = Math.Max(leftEnd, rightEnd);
            top += end - contentY;
            contentY = end;
            if (tintEditor != ZoneKind.None && (tintEditor == left.Kind || tintEditor == right?.Kind))
                BuildTint(tintEditor, row);
        }

        private void ZoneRow(CompanionZoneAction item, float x, float top, ref float y)
        {
            rowElements.Clear();
            var map = shownZones;
            var kind = item.Kind;
            bool edit = item == CompanionZoneAction.Edit, active = item.Active(map);
            string[] actions = HotkeyClicked == null
                ? (edit ? StartEdit : kind == ZoneKind.None ? WorldSwitch : Visibility)
                : (edit ? StartEditWithKey : kind == ZoneKind.None ? SwitchActions : ConfigurableActions);
            new F5RowLayout(rowElements, measure).Row(ref y, x, ConfigurationColumnWidth, item.Name, actions);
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
                    if (action == "配置")
                    {
                        CloseConfigurationPopups();
                        tintEditor = tintEditor == kind ? ZoneKind.None : kind;
                        tint = map.Tint(kind);
                        if (tintEditor != ZoneKind.None) bodyOffset = (int)Math.Floor(top);
                        Invalidate();
                        return;
                    }
                    if (active != on) item.Set(on);
                }, on && active || off && !active || action == "配置" && tintEditor == kind, off && !active);
                button.Element = element;
                button.Enabled = CompanionZones.CanEdit && !rename.AwaitingReceipt;
                button.ActionVersion = map.Revision;
                button.Hint = !button.Enabled ? shownZoneStatus : kind != ZoneKind.None ? "隐藏后，禁区限制仍然生效。" :
                    action == "开始" ? "框选区域，确认后所有队友共用。" : "关闭后，拆建仍受禁区限制。";
            }
        }

        // Sliders edit a local RGBA sample only. A drag never posts per-frame
        // writes. Reuse the window's physical tail, reflow and scroll checks.
        private void BuildTint(ZoneKind kind, float row)
        {
            float x = configurationViewport.X + 8;
            for (int i = 0; i < ChannelNames.Length; i++)
            {
                var r = new F5Rect(x, contentY, configurationViewport.Width - 16, row);
                if (ConfigurationVisible(r))
                {
                    Text(ChannelNames[i], new F5Rect(x, contentY, 82, row));
                    var c = Button("zone-slider-" + i, "", new F5Rect(x + 86, contentY, r.Width - 86, row), null,
                        !zoneSaving && !rename.AwaitingReceipt);
                    c.TintChannel = i + 1;
                }
                contentY += row + 2;
            }
            var rect = new F5Rect(x, contentY, configurationViewport.Width - 16, row);
            if (ConfigurationVisible(rect))
            {
                float reset = ConfigurationWidth("恢复默认"), apply = ConfigurationWidth("确定"), cancel = ConfigurationWidth("取消");
                Button("zone-sample", "", new F5Rect(x, contentY, rect.Width - reset - apply - cancel - 18, row), null, false).TintChannel = 5;
                Button("zone-default", "恢复默认", new F5Rect(rect.Right - reset - apply - cancel - 12, contentY, reset, row),
                    () => tint = CompanionZones.DefaultTint(kind), !zoneSaving);
                Button("zone-apply", "确定", new F5Rect(rect.Right - apply - cancel - 6, contentY, apply, row), () =>
                {
                    if (tintEditor != kind || ZonesChanged) return;
                    if (CompanionZones.SetTint(kind, tint)) { tintEditor = ZoneKind.None; Invalidate(); }
                }, !zoneSaving && !rename.AwaitingReceipt);
                Button("zone-discard", "取消", new F5Rect(rect.Right - cancel, contentY, cancel, row),
                    () => { tintEditor = ZoneKind.None; Invalidate(); });
            }
            contentY += row + 6;
        }

        private void UpdateTint(float x)
        {
            foreach (var c in controls)
            {
                if (c.Key != armedKey || !c.Enabled || c.TintChannel == 0) continue;
                byte value = (byte)Math.Round(Math.Max(0, Math.Min(1, (x - c.Rect.X) / c.Rect.Width)) * 255);
                switch (c.TintChannel)
                {
                    case 1: tint.R = value; break;
                    case 2: tint.G = value; break;
                    case 3: tint.B = value; break;
                    case 4: tint.A = value; break;
                }
                break;
            }
        }

        private void DrawTint(Control c)
        {
            var r = c.Rect;
            if (c.TintChannel == 5)
            {
                Fill(r, Color.FromNonPremultiplied(tint.R, tint.G, tint.B, tint.A));
                return;
            }
            float t = (c.TintChannel == 1 ? tint.R : c.TintChannel == 2 ? tint.G : c.TintChannel == 3 ? tint.B : tint.A) / 255f;
            float y = r.Y + r.Height / 2;
            Fill(new F5Rect(r.X, y - 3, r.Width, 6), Color.Black * .5f);
            Fill(new F5Rect(r.X, y - 3, r.Width * t, 6), ChannelInk[c.TintChannel - 1]);
            Fill(new F5Rect(r.X + r.Width * t - 2, y - 9, 4, 18), Color.White);
        }
    }
}
