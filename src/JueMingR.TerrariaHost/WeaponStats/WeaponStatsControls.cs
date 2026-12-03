using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal sealed class WeaponStatsControls
    {
        internal const string ActionId = "combat.weapon-stats.toggle";
        internal const string WhipActionId = "combat.whip-switch.toggle";
        internal const string BossDebuffApplyActionId = "combat.boss-debuff.apply";

        private static readonly F5RowDescription Description = new F5RowDescription(
            ActionId,
            "显示手持武器增益识别、饰品/护甲/药水加成明细与攻速阈值收益面板（L 收缩，I 折叠加成明细，中键或 Alt+左键拖动）。");
        private static readonly F5RowDescription WhipDescription = new F5RowDescription(
            WhipActionId,
            "自定义快捷栏多把鞭子的轮切顺序与每把鞭子的攻击次数；按住左键自动按循环切鞭，松开左键自动归位。");
        private static readonly F5RowDescription BossDebuffDescription = new F5RowDescription(
            BossDebuffApplyActionId,
            "监控 Boss 灵液/贝特西/咒火及鞭子标记倒计时；右侧绑定快捷键可一键瞬切副手武器补挂一发并自动切回主武器（支持配置自动补挂）。");

        private readonly IWeaponStatsControls host;

        internal WeaponStatsControls(IWeaponStatsControls host)
        {
            this.host = host;
        }

        internal static void AddRow(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
        {
            var layout = new F5RowLayout(elements, measure);
            layout.Row(
                ref y,
                0,
                522,
                "伤害数值面板",
                new[] { "开启", "关闭", "键" },
                MapStatsCommand,
                Description);
            AttachHotkey(elements, ActionId);

            layout.Row(
                ref y,
                0,
                522,
                "自动切鞭",
                new[] { "配置", "开启", "关闭", "键" },
                MapWhipCommand,
                WhipDescription);
            AttachHotkey(elements, WhipActionId);

            layout.Row(
                ref y,
                0,
                522,
                "Boss减益补挂",
                new[] { "配置", "开启", "关闭", "键" },
                MapBossDebuffCommand,
                BossDebuffDescription);
            AttachHotkey(elements, BossDebuffApplyActionId);
        }

        private static void AttachHotkey(List<F5Element> elements, string actionId)
        {
            F5Element key = elements[elements.Count - 1];
            elements[elements.Count - 1] = new F5Element(
                key.Kind,
                key.Rect,
                key.Text,
                key.TextSize,
                key.TextScale,
                F5Command.None,
                actionId);
        }

        private static F5Command MapStatsCommand(string label)
        {
            if (label == "开启") return F5Command.WeaponStatsOn;
            if (label == "关闭") return F5Command.WeaponStatsOff;
            return F5Command.None;
        }

        private static F5Command MapWhipCommand(string label)
        {
            if (label == "配置") return F5Command.WhipSwitchConfigure;
            if (label == "开启") return F5Command.WhipSwitchOn;
            if (label == "关闭") return F5Command.WhipSwitchOff;
            return F5Command.None;
        }

        private static F5Command MapBossDebuffCommand(string label)
        {
            if (label == "配置") return F5Command.BossDebuffConfigure;
            if (label == "开启") return F5Command.BossDebuffOn;
            if (label == "关闭") return F5Command.BossDebuffOff;
            return F5Command.None;
        }

        internal static bool Owns(F5Command command)
        {
            return command == F5Command.WeaponStatsOn ||
                command == F5Command.WeaponStatsOff ||
                command == F5Command.WhipSwitchConfigure ||
                command == F5Command.WhipSwitchOn ||
                command == F5Command.WhipSwitchOff ||
                command == F5Command.BossDebuffConfigure ||
                command == F5Command.BossDebuffOn ||
                command == F5Command.BossDebuffOff;
        }

        internal bool Available(F5Command command)
        {
            return Owns(command) && host != null && host.CanConfigure;
        }

        internal Color? Selected(F5Command command)
        {
            if (!Owns(command) || host == null) return null;
            if (command == F5Command.WeaponStatsOn || command == F5Command.WeaponStatsOff)
            {
                bool on = command == F5Command.WeaponStatsOn;
                return host.Enabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.WhipSwitchOn || command == F5Command.WhipSwitchOff)
            {
                bool on = command == F5Command.WhipSwitchOn;
                return host.WhipSwitchEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.BossDebuffOn || command == F5Command.BossDebuffOff)
            {
                bool on = command == F5Command.BossDebuffOn;
                return host.BossDebuffEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            return null;
        }

        internal void Execute(F5Command command)
        {
            if (!Available(command)) return;
            if (command == F5Command.WeaponStatsOn || command == F5Command.WeaponStatsOff)
            {
                host.SetEnabled(command == F5Command.WeaponStatsOn);
                return;
            }
            if (command == F5Command.WhipSwitchConfigure)
            {
                host.OpenWhipConfig();
                return;
            }
            if (command == F5Command.WhipSwitchOn || command == F5Command.WhipSwitchOff)
            {
                host.SetWhipSwitchEnabled(command == F5Command.WhipSwitchOn);
                return;
            }
            if (command == F5Command.BossDebuffConfigure)
            {
                host.OpenBossDebuffConfig();
                return;
            }
            if (command == F5Command.BossDebuffOn || command == F5Command.BossDebuffOff)
            {
                host.SetBossDebuffEnabled(command == F5Command.BossDebuffOn);
            }
        }

        internal string Hint(F5Command command)
        {
            return Owns(command) && host != null ? host.UnavailableReason : null;
        }
    }
}
