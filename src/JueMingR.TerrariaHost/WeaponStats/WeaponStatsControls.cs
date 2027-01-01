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
        internal const string HoikOverlayActionId = "combat.hoik-overlay.toggle";
        internal const string CraftTreeActionId = "combat.craft-tree.toggle";
        internal const string CraftTreePinHoverActionId = "combat.craft-tree.pin-hover";
        internal const string ChestSearchActionId = "combat.chest-search.hover";
        internal const string PartyStatusActionId = "combat.party-status.toggle";
        internal const string RareDropRadarActionId = "combat.rare-drop-radar.toggle";
        internal const string TravelingMerchantActionId = "combat.traveling-merchant.toggle";
        internal const string MapWorldHintsActionId = "combat.map-world-hints.toggle";
        internal const string NpcDiscountHudActionId = "weaponstats.npc-discount-hud";
        internal const string WorldTimingCapsuleActionId = "weaponstats.world-timing-capsule";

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
        private static readonly F5RowDescription HoikOverlayDescription = new F5RowDescription(
            HoikOverlayActionId,
            "建筑与机关辅助：手持锤子时在鼠标周围的斜坡砖（1~4）与半砖上实时绘制 Hoik 弹射推进方向箭头，并悬停显示精确齿向，不拿锤子时零开销。");
        private static readonly F5RowDescription CraftTreeDescription = new F5RowDescription(
            CraftTreeActionId,
            "类 Quite Enough Recipes 全物品合成百科与右上角持续钉选追踪清单：支持中文输入法模糊搜索全物品、双向查询（合成路线 / 怎么合成 / 能做什么 / 掉落与微光），右键任意物品或点「钉到右上角」即可持续在右上角追踪多个目标的实时材料缺口。");
        private static readonly F5RowDescription CraftTreePinHoverDescription = new F5RowDescription(
            CraftTreePinHoverActionId,
            "在右侧绑定快捷键后，游戏内将鼠标悬停在背包、箱子、商店或制作栏的任意物品上按一下，即可一键钉选/取消钉选到右上角持续追踪清单。");
        private static readonly F5RowDescription ChestSearchDescription = new F5RowDescription(
            ChestSearchActionId,
            "魔法存储式箱内寻物导航：悬停任意物品按快捷键、在合成百科点「箱内寻物」或在右上角合成清单右键任意材料，即可全图高亮含该物品的箱子并显示围绕人物的指向箭头（打开目标箱自动清除；联机客机支持本局已开过箱子的会话缓存）。");
        private static readonly F5RowDescription PartyStatusDescription = new F5RowDescription(
            PartyStatusActionId,
            "多人联机小队状态侧边栏：实时显示队友血条/蓝条、队伍色灯、Boss仇恨标记、耐药性状态、方位距离、阵亡复活倒计时与战前 Buff 体检徽章（点「预览」可在单人测试排版与缩放）。点击「锁定」后进入光标穿透模式，不再响应或影响鼠标操作（再次在 F5 点击「锁定」解除）。");
        private static readonly F5RowDescription RareDropRadarDescription = new F5RowDescription(
            RareDropRadarActionId,
            "稀有掉落物防漏雷达：实时监控地面未拾取物品，对合成清单所需物、高价值精选稀有物、掉率≤2%掉落及珍贵战利品绘制垂直光柱、脉冲边框与围绕人物的方向箭头，拾取后自动消失。");
        private static readonly F5RowDescription TravelingMerchantDescription = new F5RowDescription(
            TravelingMerchantActionId,
            "旅商在场倒计时与货架速览胶囊：仅在旅商现身时显示距 18:00 离开倒计时与热门/清单标注，悬停或点击即可查看全部商品价格，点击商品可直达合成百科（不在场时零开销）。点击「锁定」后进入光标穿透模式，不再响应或影响鼠标操作（再次在 F5 点击「锁定」解除）。");
        private static readonly F5RowDescription MapWorldHintsDescription = new F5RowDescription(
            MapWorldHintsActionId,
            "全屏地图微光带与已探索标点：在全屏地图合法绘制微光湖理论生成带（探索丛林后自动锁定单侧），并在已探索区域高亮世纪之花球茎、生命果、地牢环境箱、剑冢石与微光池，顶部工具栏支持独立筛选（不透视未探索黑雾）。");
        private static readonly F5RowDescription NpcDiscountHudDescription = new F5RowDescription(
            NpcDiscountHudActionId,
            "NPC 对话 / 哥布林重铸实时折扣诊断条：仅在与城镇 NPC 对话、浏览商店或重铸时显示当前价格倍率，并提示距 75% 最低底价还差多少及最优群系/邻居搭配（不对话时零开销）。");
        private static readonly F5RowDescription WorldTimingCapsuleDescription = new F5RowDescription(
            WorldTimingCapsuleActionId,
            "草药开花与世界时机零打扰胶囊：显示当前 7 种草药开花状态、月相、渔力环境倍率与血月/大风天/灯笼夜等事件，悬停或点击展开详单（左键查百科 · 右键查箱，关闭时零开销）。点击「锁定」后胶囊进入光标穿透模式，不再响应或影响鼠标操作（再次在 F5 点击「锁定」解除）。");

        private readonly IWeaponStatsControls host;

        internal WeaponStatsControls(IWeaponStatsControls host)
        {
            this.host = host;
        }

        internal static void AddCombatRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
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
                "Boss战况条",
                new[] { "开启", "关闭", "键" },
                MapBossTacticalCommand,
                BossTacticalDescription);
            AttachHotkey(elements, BossTacticalActionId);

            layout.Row(
                ref y,
                0,
                522,
                "人物微状态条",
                new[] { "开启", "关闭", "键" },
                MapPlayerMicroBarsCommand,
                PlayerMicroBarsDescription);
            AttachHotkey(elements, PlayerMicroBarsActionId);
        }

        internal static void AddItemsRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
        {
            var layout = new F5RowLayout(elements, measure);
            layout.Row(
                ref y,
                0,
                522,
                "合成百科与钉选",
                new[] { "百科", "开启", "关闭", "键" },
                MapCraftTreeCommand,
                CraftTreeDescription);
            AttachHotkey(elements, CraftTreeActionId);

            layout.Row(
                ref y,
                0,
                522,
                "一键钉住悬停物",
                new[] { "键" },
                _ => F5Command.None,
                CraftTreePinHoverDescription);
            AttachHotkey(elements, CraftTreePinHoverActionId);

            layout.Row(
                ref y,
                0,
                522,
                "箱内寻物导航",
                new[] { "开启", "关闭", "键" },
                MapChestSearchCommand,
                ChestSearchDescription);
            AttachHotkey(elements, ChestSearchActionId);

            layout.Row(
                ref y,
                0,
                522,
                "稀有掉落雷达",
                new[] { "开启", "关闭", "键" },
                MapRareDropRadarCommand,
                RareDropRadarDescription);
            AttachHotkey(elements, RareDropRadarActionId);
        }

        internal static void AddMapRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
        {
            var layout = new F5RowLayout(elements, measure);
            layout.Row(
                ref y,
                0,
                522,
                "地图微光与标点",
                new[] { "开启", "关闭", "键" },
                MapWorldHintsCommand,
                MapWorldHintsDescription);
            AttachHotkey(elements, MapWorldHintsActionId);
        }

        internal static void AddInformationRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
        {
            var layout = new F5RowLayout(elements, measure);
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
                "小队状态栏",
                new[] { "锁定", "预览", "开启", "关闭", "键" },
                MapPartyStatusCommand,
                PartyStatusDescription);
            AttachHotkey(elements, PartyStatusActionId);

            layout.Row(
                ref y,
                0,
                522,
                "旅商货架胶囊",
                new[] { "锁定", "开启", "关闭", "键" },
                MapTravelingMerchantCommand,
                TravelingMerchantDescription);
            AttachHotkey(elements, TravelingMerchantActionId);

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
                "NPC折扣诊断",
                new[] { "开启", "关闭", "键" },
                MapNpcDiscountHudCommand,
                NpcDiscountHudDescription);
            AttachHotkey(elements, NpcDiscountHudActionId);

            layout.Row(
                ref y,
                0,
                522,
                "草药与时机胶囊",
                new[] { "锁定", "开启", "关闭", "键" },
                MapWorldTimingCapsuleCommand,
                WorldTimingCapsuleDescription);
            AttachHotkey(elements, WorldTimingCapsuleActionId);
        }

        internal static void AddBlueprintRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y)
        {
            var layout = new F5RowLayout(elements, measure);
            layout.Row(
                ref y,
                0,
                522,
                "Hoik斜坡方向",
                new[] { null, "开启", "关闭", "键" },
                MapHoikOverlayCommand,
                HoikOverlayDescription,
                fieldWidth: 196);
            AttachHotkey(elements, HoikOverlayActionId);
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

        private static F5Command MapHoikOverlayCommand(string label)
        {
            if (label == null) return F5Command.HoikOverlayOpacity;
            if (label == "开启") return F5Command.HoikOverlayOn;
            if (label == "关闭") return F5Command.HoikOverlayOff;
            return F5Command.None;
        }

        private static F5Command MapCraftTreeCommand(string label)
        {
            if (label == "百科") return F5Command.CraftTreeOpenExplorer;
            if (label == "开启") return F5Command.CraftTreeOn;
            if (label == "关闭") return F5Command.CraftTreeOff;
            return F5Command.None;
        }

        private static F5Command MapChestSearchCommand(string label)
        {
            if (label == "开启") return F5Command.ChestSearchOn;
            if (label == "关闭") return F5Command.ChestSearchOff;
            return F5Command.None;
        }

        private static F5Command MapPartyStatusCommand(string label)
        {
            if (label == "锁定") return F5Command.PartyStatusLock;
            if (label == "预览") return F5Command.PartyStatusPreview;
            if (label == "开启") return F5Command.PartyStatusOn;
            if (label == "关闭") return F5Command.PartyStatusOff;
            return F5Command.None;
        }

        private static F5Command MapRareDropRadarCommand(string label)
        {
            if (label == "开启") return F5Command.RareDropRadarOn;
            if (label == "关闭") return F5Command.RareDropRadarOff;
            return F5Command.None;
        }

        private static F5Command MapTravelingMerchantCommand(string label)
        {
            if (label == "锁定") return F5Command.TravelingMerchantLock;
            if (label == "开启") return F5Command.TravelingMerchantOn;
            if (label == "关闭") return F5Command.TravelingMerchantOff;
            return F5Command.None;
        }

        private static F5Command MapWorldHintsCommand(string label)
        {
            if (label == "开启") return F5Command.MapWorldHintsOn;
            if (label == "关闭") return F5Command.MapWorldHintsOff;
            return F5Command.None;
        }

        private static F5Command MapNpcDiscountHudCommand(string label)
        {
            if (label == "开启") return F5Command.NpcDiscountHudOn;
            if (label == "关闭") return F5Command.NpcDiscountHudOff;
            return F5Command.None;
        }

        private static F5Command MapWorldTimingCapsuleCommand(string label)
        {
            if (label == "锁定") return F5Command.WorldTimingCapsuleLock;
            if (label == "开启") return F5Command.WorldTimingCapsuleOn;
            if (label == "关闭") return F5Command.WorldTimingCapsuleOff;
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
                command == F5Command.BossTacticalOff ||
                command == F5Command.HoikOverlayOn ||
                command == F5Command.HoikOverlayOff ||
                command == F5Command.CraftTreeOpenExplorer ||
                command == F5Command.CraftTreeOn ||
                command == F5Command.CraftTreeOff ||
                command == F5Command.ChestSearchOn ||
                command == F5Command.ChestSearchOff ||
                command == F5Command.PartyStatusLock ||
                command == F5Command.PartyStatusPreview ||
                command == F5Command.PartyStatusOn ||
                command == F5Command.PartyStatusOff ||
                command == F5Command.RareDropRadarOn ||
                command == F5Command.RareDropRadarOff ||
                command == F5Command.TravelingMerchantLock ||
                command == F5Command.TravelingMerchantOn ||
                command == F5Command.TravelingMerchantOff ||
                command == F5Command.MapWorldHintsOn ||
                command == F5Command.MapWorldHintsOff ||
                command == F5Command.NpcDiscountHudOn ||
                command == F5Command.NpcDiscountHudOff ||
                command == F5Command.WorldTimingCapsuleOn ||
                command == F5Command.WorldTimingCapsuleOff ||
                command == F5Command.WorldTimingCapsuleLock;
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
            if (command == F5Command.HoikOverlayOn || command == F5Command.HoikOverlayOff)
            {
                bool on = command == F5Command.HoikOverlayOn;
                return host.HoikOverlayEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.CraftTreeOn || command == F5Command.CraftTreeOff)
            {
                bool on = command == F5Command.CraftTreeOn;
                return host.CraftTreeEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.ChestSearchOn || command == F5Command.ChestSearchOff)
            {
                bool on = command == F5Command.ChestSearchOn;
                return host.ChestSearchEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.PartyStatusLock)
            {
                return host.PartyStatusLocked ? (Color?)Color.LightGreen : null;
            }
            if (command == F5Command.PartyStatusPreview)
            {
                return host.PartyStatusPreviewActive ? (Color?)Color.LightGreen : null;
            }
            if (command == F5Command.PartyStatusOn || command == F5Command.PartyStatusOff)
            {
                bool on = command == F5Command.PartyStatusOn;
                return host.PartyStatusEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.RareDropRadarOn || command == F5Command.RareDropRadarOff)
            {
                bool on = command == F5Command.RareDropRadarOn;
                return host.RareDropRadarEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.TravelingMerchantLock)
            {
                return host.TravelingMerchantLocked ? (Color?)Color.LightGreen : null;
            }
            if (command == F5Command.TravelingMerchantOn || command == F5Command.TravelingMerchantOff)
            {
                bool on = command == F5Command.TravelingMerchantOn;
                return host.TravelingMerchantHudEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.MapWorldHintsOn || command == F5Command.MapWorldHintsOff)
            {
                bool on = command == F5Command.MapWorldHintsOn;
                return host.MapWorldHintsEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.NpcDiscountHudOn || command == F5Command.NpcDiscountHudOff)
            {
                bool on = command == F5Command.NpcDiscountHudOn;
                return host.NpcDiscountHudEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
            }
            if (command == F5Command.WorldTimingCapsuleLock)
            {
                return host.WorldTimingCapsuleLocked ? (Color?)Color.LightGreen : null;
            }
            if (command == F5Command.WorldTimingCapsuleOn || command == F5Command.WorldTimingCapsuleOff)
            {
                bool on = command == F5Command.WorldTimingCapsuleOn;
                return host.WorldTimingCapsuleEnabled == on ? (Color?)(on ? Color.LightGreen : Color.IndianRed) : null;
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
                return;
            }
            if (command == F5Command.HoikOverlayOn || command == F5Command.HoikOverlayOff)
            {
                host.SetHoikOverlayEnabled(command == F5Command.HoikOverlayOn);
                return;
            }
            if (command == F5Command.CraftTreeOpenExplorer)
            {
                host.OpenCraftExplorer();
                return;
            }
            if (command == F5Command.CraftTreeOn || command == F5Command.CraftTreeOff)
            {
                host.SetCraftTreeEnabled(command == F5Command.CraftTreeOn);
                return;
            }
            if (command == F5Command.ChestSearchOn || command == F5Command.ChestSearchOff)
            {
                host.SetChestSearchEnabled(command == F5Command.ChestSearchOn);
                return;
            }
            if (command == F5Command.PartyStatusLock)
            {
                host.SetPartyStatusLocked(!host.PartyStatusLocked);
                return;
            }
            if (command == F5Command.PartyStatusPreview)
            {
                host.TogglePartyStatusPreview();
                return;
            }
            if (command == F5Command.PartyStatusOn || command == F5Command.PartyStatusOff)
            {
                host.SetPartyStatusEnabled(command == F5Command.PartyStatusOn);
                return;
            }
            if (command == F5Command.RareDropRadarOn || command == F5Command.RareDropRadarOff)
            {
                host.SetRareDropRadarEnabled(command == F5Command.RareDropRadarOn);
                return;
            }
            if (command == F5Command.TravelingMerchantLock)
            {
                host.SetTravelingMerchantLocked(!host.TravelingMerchantLocked);
                return;
            }
            if (command == F5Command.TravelingMerchantOn || command == F5Command.TravelingMerchantOff)
            {
                host.SetTravelingMerchantHudEnabled(command == F5Command.TravelingMerchantOn);
                return;
            }
            if (command == F5Command.MapWorldHintsOn || command == F5Command.MapWorldHintsOff)
            {
                host.SetMapWorldHintsEnabled(command == F5Command.MapWorldHintsOn);
                return;
            }
            if (command == F5Command.NpcDiscountHudOn || command == F5Command.NpcDiscountHudOff)
            {
                host.SetNpcDiscountHudEnabled(command == F5Command.NpcDiscountHudOn);
                return;
            }
            if (command == F5Command.WorldTimingCapsuleLock)
            {
                host.SetWorldTimingCapsuleLocked(!host.WorldTimingCapsuleLocked);
                return;
            }
            if (command == F5Command.WorldTimingCapsuleOn || command == F5Command.WorldTimingCapsuleOff)
            {
                host.SetWorldTimingCapsuleEnabled(command == F5Command.WorldTimingCapsuleOn);
            }
        }

        internal string Hint(F5Command command)
        {
            if (command == F5Command.HoikOverlayOpacity)
            {
                return "Hoik 斜坡指示透明度：10%—100%。拖动滑条可调整斜坡方向箭头、轮廓与悬停提示的透明程度。";
            }
            return Owns(command) && host != null ? host.UnavailableReason : null;
        }
    }
}
