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
        internal const string BossRefActionId = "combat.boss-damage-ref.toggle";
        internal const string SpawnZoneActionId = "combat.spawn-zone.toggle";
        internal const string PlayerMicroBarsActionId = "combat.player-micro-bars.toggle";
        internal const string FarmStatsActionId = "combat.farm-stats.toggle";
        internal const string BossTacticalActionId = "combat.boss-tactical.toggle";

        private static readonly F5RowDescription Description = new F5RowDescription(
            ActionId,
            "显示手持武器增益识别、饰品/护甲/药水加成明细与攻速阈值收益面板（L 收缩，I 折叠加成明细，中键或 Alt+左键拖动）。");
        private static readonly F5RowDescription WhipDescription = new F5RowDescription(
            WhipActionId,
            "自定义快捷栏多把鞭子的轮切顺序与每把鞭子的攻击次数；按住左键自动按循环切鞭，松开左键自动归位。");
        private static readonly F5RowDescription BossDebuffDescription = new F5RowDescription(
            BossDebuffApplyActionId,
            "监控 Boss 灵液/双足翼龙诅咒/咒火及鞭子标记倒计时；右侧绑定快捷键可一键瞬切副手武器补挂一发并自动切回主武器（支持配置自动补挂）。");
        private static readonly F5RowDescription HoverDpsDescription = new F5RowDescription(
            "combat.hover-dps-preview",
            "鼠标悬停在背包/箱子/商店/装备栏/重铸槽中的饰品、护甲或武器上时，实时预览相对当前手持武器的理论 DPS 差值、攻速帧数变化及险恶/幸运/暴力词缀重铸收益。");
        private static readonly F5RowDescription BossRefDescription = new F5RowDescription(
            BossRefActionId,
            "独立的 Boss 承伤参考窗口：涵盖全部 18 个原版进度 Boss 的轻/中/重三档攻击承伤、±15% 上限波动、保底抗击次数与有效血量，支持实战自动锁定、分阶段跳转与手动切换（同步给悬停预览）。");
        private static readonly F5RowDescription SpawnZoneDescription = new F5RowDescription(
            SpawnZoneActionId,
            "MiniHUD 风格世界叠加层：实时显示安全/刷怪区、环境判定与范围、卡怪定位、场地Buff、水体格数、NPC快乐、火把运气、树木净空、房屋诊断、改造枪射程、仓储范围、建筑触及与吸附范围，支持锁定中心点。");
        private static readonly F5RowDescription PlayerMicroBarsDescription = new F5RowDescription(
            PlayerMicroBarsActionId,
            "在人物脚下显示极简实时状态条：翅膀剩余飞行时间、耐药性冷却、混沌状态倒计时、魔力病与仆从/哨兵已招数量，战斗时无需抬头看 Buff 栏。");
        private static readonly F5RowDescription FarmStatsDescription = new F5RowDescription(
            FarmStatsActionId,
            "刷怪场实时效率与掉落预警面板：统计击杀数、实时/每小时击杀与钱币收益、地面活跃掉落物上限预警(400)与稀有掉落记录，支持一键重置统计。");
        private static readonly F5RowDescription BossTacticalDescription = new F5RowDescription(
            BossTacticalActionId,
            "直接融入原版底部 Boss 血条：在血条左上方显示仇恨目标、当前阶段、狂暴与距离，右上方显示距下阶段剩余血量，血条上绘制转阶段刻度，濒临脱战时弹出方向预警。");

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
                "数值统计",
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

            layout.Row(
                ref y,
                0,
                522,
                "悬停DPS预览",
                new[] { "开启", "关闭" },
                MapHoverDpsCommand,
                HoverDpsDescription);

            layout.Row(
                ref y,
                0,
                522,
                "Boss承伤参考",
                new[] { "开启", "关闭", "键" },
                MapBossRefCommand,
                BossRefDescription);
            AttachHotkey(elements, BossRefActionId);

            layout.Row(
                ref y,
                0,
                522,
                "MiniHUD 视界",
                new[] { "开启", "关闭", "键" },
                MapSpawnZoneCommand,
                SpawnZoneDescription);
            AttachHotkey(elements, SpawnZoneActionId);

            layout.Row(
                ref y,
                0,
                522,
                "人物微状态条",
                new[] { "开启", "关闭", "键" },
                MapPlayerMicroBarsCommand,
                PlayerMicroBarsDescription);
            AttachHotkey(elements, PlayerMicroBarsActionId);

            layout.Row(
                ref y,
                0,
                522,
                "刷怪场效率",
                new[] { "开启", "关闭", "键" },
                MapFarmStatsCommand,
                FarmStatsDescription);
            AttachHotkey(elements, FarmStatsActionId);

            layout.Row(
                ref y,
                0,
                522,
                "Boss战况条",
                new[] { "开启", "关闭", "键" },
                MapBossTacticalCommand,
                BossTacticalDescription);
            AttachHotkey(elements, BossTacticalActionId);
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

        private static F5Command MapHoverDpsCommand(string label)
        {
            if (label == "开启") return F5Command.HoverDpsPreviewOn;
            if (label == "关闭") return F5Command.HoverDpsPreviewOff;
            return F5Command.None;
        }

        private static F5Command MapBossRefCommand(string label)
        {
            if (label == "开启") return F5Command.BossRefDamageOn;
            if (label == "关闭") return F5Command.BossRefDamageOff;
            return F5Command.None;
        }

        private static F5Command MapSpawnZoneCommand(string label)
        {
            if (label == "开启") return F5Command.SpawnZoneOn;
            if (label == "关闭") return F5Command.SpawnZoneOff;
            return F5Command.None;
        }

        private static F5Command MapPlayerMicroBarsCommand(string label)
        {
            if (label == "开启") return F5Command.PlayerMicroBarsOn;
            if (label == "关闭") return F5Command.PlayerMicroBarsOff;
            return F5Command.None;
        }

        private static F5Command MapFarmStatsCommand(string label)
        {
            if (label == "开启") return F5Command.FarmStatsOn;
            if (label == "关闭") return F5Command.FarmStatsOff;
            return F5Command.None;
        }

        private static F5Command MapBossTacticalCommand(string label)
        {
            if (label == "开启") return F5Command.BossTacticalOn;
            if (label == "关闭") return F5Command.BossTacticalOff;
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
                command == F5Command.BossDebuffOff ||
                command == F5Command.HoverDpsPreviewOn ||
                command == F5Command.HoverDpsPreviewOff ||
                command == F5Command.BossRefDamageOn ||
                command == F5Command.BossRefDamageOff ||
                command == F5Command.SpawnZoneOn ||
                command == F5Command.SpawnZoneOff ||
                command == F5Command.PlayerMicroBarsOn ||
                command == F5Command.PlayerMicroBarsOff ||
                command == F5Command.FarmStatsOn ||
                command == F5Command.FarmStatsOff ||
                command == F5Command.BossTacticalOn ||
                command == F5Command.BossTacticalOff;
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
            if (command == F5Command.HoverDpsPreviewOn || command == F5Command.HoverDpsPreviewOff)
            {
                bool on = command == F5Command.HoverDpsPreviewOn;
                return host.HoverDpsPreviewEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.BossRefDamageOn || command == F5Command.BossRefDamageOff)
            {
                bool on = command == F5Command.BossRefDamageOn;
                return host.BossRefHudEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.SpawnZoneOn || command == F5Command.SpawnZoneOff)
            {
                bool on = command == F5Command.SpawnZoneOn;
                return host.SpawnZoneEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.PlayerMicroBarsOn || command == F5Command.PlayerMicroBarsOff)
            {
                bool on = command == F5Command.PlayerMicroBarsOn;
                return host.PlayerMicroBarsEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.FarmStatsOn || command == F5Command.FarmStatsOff)
            {
                bool on = command == F5Command.FarmStatsOn;
                return host.FarmStatsEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.BossTacticalOn || command == F5Command.BossTacticalOff)
            {
                bool on = command == F5Command.BossTacticalOn;
                return host.BossTacticalHudEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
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
                return;
            }
            if (command == F5Command.HoverDpsPreviewOn || command == F5Command.HoverDpsPreviewOff)
            {
                host.SetHoverDpsPreviewEnabled(command == F5Command.HoverDpsPreviewOn);
                return;
            }
            if (command == F5Command.BossRefDamageOn || command == F5Command.BossRefDamageOff)
            {
                host.SetBossRefHudEnabled(command == F5Command.BossRefDamageOn);
                return;
            }
            if (command == F5Command.SpawnZoneOn || command == F5Command.SpawnZoneOff)
            {
                host.SetSpawnZoneEnabled(command == F5Command.SpawnZoneOn);
                return;
            }
            if (command == F5Command.PlayerMicroBarsOn || command == F5Command.PlayerMicroBarsOff)
            {
                host.SetPlayerMicroBarsEnabled(command == F5Command.PlayerMicroBarsOn);
                return;
            }
            if (command == F5Command.FarmStatsOn || command == F5Command.FarmStatsOff)
            {
                host.SetFarmStatsEnabled(command == F5Command.FarmStatsOn);
                return;
            }
            if (command == F5Command.BossTacticalOn || command == F5Command.BossTacticalOff)
            {
                host.SetBossTacticalHudEnabled(command == F5Command.BossTacticalOn);
            }
        }

        internal string Hint(F5Command command)
        {
            return Owns(command) && host != null ? host.UnavailableReason : null;
        }
    }
}
