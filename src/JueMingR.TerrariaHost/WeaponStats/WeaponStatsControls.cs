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
        private static readonly F5RowDescription Description = new F5RowDescription(
            ActionId,
            "显示手持武器增益识别、饰品/护甲/药水加成明细与攻速阈值收益面板（L 收缩，I 折叠加成明细，中键或 Alt+左键拖动）。");
        private static readonly F5RowDescription WhipDescription = new F5RowDescription(
            WhipActionId,
            "自定义快捷栏多把鞭子的轮切顺序与每把鞭子的攻击次数；按住左键自动按循环切鞭，松开左键自动归位。");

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
                new[] { "开启", "关闭" },
                label => label == "开启" ? F5Command.WeaponStatsOn : F5Command.WeaponStatsOff,
                Description);
            layout.Row(
                ref y,
                0,
                522,
                "自动切鞭",
                new[] { "配置", "开启", "关闭" },
                MapWhipCommand,
                WhipDescription);
        }

        private static F5Command MapWhipCommand(string label)
        {
            if (label == "配置") return F5Command.WhipSwitchConfigure;
            return label == "开启" ? F5Command.WhipSwitchOn : F5Command.WhipSwitchOff;
        }

        internal static bool Owns(F5Command command)
        {
            return command == F5Command.WeaponStatsOn ||
                command == F5Command.WeaponStatsOff ||
                command == F5Command.WhipSwitchConfigure ||
                command == F5Command.WhipSwitchOn ||
                command == F5Command.WhipSwitchOff;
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
            }
        }

        internal string Hint(F5Command command)
        {
            return Owns(command) && host != null ? host.UnavailableReason : null;
        }
    }
}
