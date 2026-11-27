using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal sealed class WeaponStatsControls
    {
        internal const string ActionId = "combat.weapon-stats.toggle";
        private static readonly F5RowDescription Description = new F5RowDescription(
            ActionId,
            "显示手持武器增益识别、饰品/护甲/药水加成明细与攻速阈值收益面板（L 收缩，I 折叠加成明细，中键或 Alt+左键拖动）。");

        private readonly IWeaponStatsControls host;

        internal WeaponStatsControls(IWeaponStatsControls host)
        {
            this.host = host;
        }

        internal static void AddRow(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
        {
            new F5RowLayout(elements, measure).Row(
                ref y,
                0,
                522,
                "伤害数值面板",
                new[] { "开启", "关闭" },
                label => label == "开启" ? F5Command.WeaponStatsOn : F5Command.WeaponStatsOff,
                Description);
        }

        internal static bool Owns(F5Command command)
        {
            return command == F5Command.WeaponStatsOn || command == F5Command.WeaponStatsOff;
        }

        internal bool Available(F5Command command)
        {
            return Owns(command) && host != null && host.CanConfigure;
        }

        internal Color? Selected(F5Command command)
        {
            if (!Owns(command) || host == null) return null;
            bool on = command == F5Command.WeaponStatsOn;
            return host.Enabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
        }

        internal void Execute(F5Command command)
        {
            if (!Available(command)) return;
            host.SetEnabled(command == F5Command.WeaponStatsOn);
        }

        internal string Hint(F5Command command)
        {
            return Owns(command) && host != null ? host.UnavailableReason : null;
        }
    }
}
