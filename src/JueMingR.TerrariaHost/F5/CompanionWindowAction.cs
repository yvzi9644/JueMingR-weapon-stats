using System;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Hotkeys;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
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
            if (!string.IsNullOrEmpty(shownZoneStatus) && !zoneSaving) ConfigurationText(shownZoneStatus, row);
            float top = contentY + bodyOffset - configurationViewport.Y;
            // Scroll targets exclude an open slider. Switching to another
            // row first collapses the old editor, then scrolls the new one in.
            foreach (var action in new[] { CompanionZoneAction.Forbid, CompanionZoneAction.Edit,
                CompanionZoneAction.Build, CompanionZoneAction.Interact, CompanionZoneAction.Move })
            {
                float start = contentY;
                ZoneRow(action, configurationViewport.X, top, ref contentY);
                top += contentY - start;
                if (tintEditor != ZoneKind.None && tintEditor == action.Kind) BuildTint(tintEditor, row);
            }
            FinishConfiguration();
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
