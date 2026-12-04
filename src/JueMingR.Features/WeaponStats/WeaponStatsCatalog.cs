using System;
using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    public sealed class SourceBonusDefinition
    {
        public readonly float AllDamage;
        public readonly float MeleeDamage;
        public readonly float RangedDamage;
        public readonly float MagicDamage;
        public readonly float SummonDamage;

        public readonly float AllSpeed;
        public readonly float MeleeSpeed;
        public readonly float WhipSpeed;

        public readonly float AllCrit;
        public readonly float MeleeCrit;
        public readonly float RangedCrit;
        public readonly float MagicCrit;
        public readonly int MinionSlots;
        public readonly float ArrowDamageMultiplier;
        public readonly float BulletDamageMultiplier;
        public readonly float SpecialistDamageMultiplier;
        public readonly float ManaCostDelta;
        public readonly int MaxManaDelta;
        public readonly int DefenseDelta;
        public readonly float EnduranceDelta;
        public readonly float LifeRegenDelta;

        public SourceBonusDefinition(
            float allDamage = 0f,
            float meleeDamage = 0f,
            float rangedDamage = 0f,
            float magicDamage = 0f,
            float summonDamage = 0f,
            float allSpeed = 0f,
            float meleeSpeed = 0f,
            float whipSpeed = 0f,
            float allCrit = 0f,
            float meleeCrit = 0f,
            float rangedCrit = 0f,
            float magicCrit = 0f,
            int minionSlots = 0,
            float arrowDamageMultiplier = 1f,
            float bulletDamageMultiplier = 1f,
            float specialistDamageMultiplier = 1f,
            float manaCostDelta = 0f,
            int maxManaDelta = 0,
            int defenseDelta = 0,
            float enduranceDelta = 0f,
            float lifeRegenDelta = 0f)
        {
            AllDamage = allDamage;
            MeleeDamage = meleeDamage;
            RangedDamage = rangedDamage;
            MagicDamage = magicDamage;
            SummonDamage = summonDamage;
            AllSpeed = allSpeed;
            MeleeSpeed = meleeSpeed;
            WhipSpeed = whipSpeed;
            AllCrit = allCrit;
            MeleeCrit = meleeCrit;
            RangedCrit = rangedCrit;
            MagicCrit = magicCrit;
            MinionSlots = minionSlots;
            ArrowDamageMultiplier = arrowDamageMultiplier > 0.01f ? arrowDamageMultiplier : 1f;
            BulletDamageMultiplier = bulletDamageMultiplier > 0.01f ? bulletDamageMultiplier : 1f;
            SpecialistDamageMultiplier = specialistDamageMultiplier > 0.01f ? specialistDamageMultiplier : 1f;
            ManaCostDelta = manaCostDelta;
            MaxManaDelta = maxManaDelta;
            DefenseDelta = defenseDelta;
            EnduranceDelta = enduranceDelta;
            LifeRegenDelta = lifeRegenDelta;
        }
    }

    public sealed class BossAttackSpec
    {
        public readonly string Name;
        public readonly string Category; // "近战", "弹幕", "召唤", "特殊"
        public readonly int ClassicDamage;
        public readonly int ExpertDamage;
        public readonly int MasterDamage;
        public readonly bool IsContact;
        public readonly bool FtwDamageBoost;
        public readonly float FtwExtraMult;
        public readonly bool FtwMechanicChanged;
        public readonly string FtwTag;
        public readonly bool IsInstantKill;

        public BossAttackSpec(
            string name,
            string category,
            int classicDamage,
            int expertDamage,
            int masterDamage,
            bool isContact,
            bool ftwDamageBoost,
            bool ftwMechanicChanged = false,
            string ftwTag = "",
            float ftwExtraMult = 1f,
            bool isInstantKill = false)
        {
            Name = name;
            Category = category;
            ClassicDamage = classicDamage;
            ExpertDamage = expertDamage;
            MasterDamage = masterDamage;
            IsContact = isContact;
            FtwDamageBoost = ftwDamageBoost;
            FtwMechanicChanged = ftwMechanicChanged;
            FtwTag = ftwTag ?? string.Empty;
            FtwExtraMult = ftwExtraMult > 0.01f ? ftwExtraMult : 1f;
            IsInstantKill = isInstantKill;
        }
    }

    public sealed class BossDamagePreset
    {
        public readonly int Id;
        public readonly string Name;
        public readonly string ShortName;
        public readonly string StageTag;
        public readonly string LightLabel;
        public readonly string MedLabel;
        public readonly string HeavyLabel;
        public readonly int ClassicLight;
        public readonly int ClassicMed;
        public readonly int ClassicHeavy;
        public readonly int ExpertLight;
        public readonly int ExpertMed;
        public readonly int ExpertHeavy;
        public readonly int MasterLight;
        public readonly int MasterMed;
        public readonly int MasterHeavy;
        public readonly string FtwSummary;
        public readonly BossAttackSpec[] Attacks;

        public BossDamagePreset(
            int id,
            string name,
            string shortName,
            string stageTag,
            string lightLabel,
            string medLabel,
            string heavyLabel,
            int classicLight,
            int classicMed,
            int classicHeavy,
            int expertLight,
            int expertMed,
            int expertHeavy,
            int masterLight,
            int masterMed,
            int masterHeavy,
            string ftwSummary,
            BossAttackSpec[] attacks)
        {
            Id = id;
            Name = name;
            ShortName = shortName;
            StageTag = stageTag;
            LightLabel = lightLabel;
            MedLabel = medLabel;
            HeavyLabel = heavyLabel;
            ClassicLight = classicLight;
            ClassicMed = classicMed;
            ClassicHeavy = classicHeavy;
            ExpertLight = expertLight;
            ExpertMed = expertMed;
            ExpertHeavy = expertHeavy;
            MasterLight = masterLight;
            MasterMed = masterMed;
            MasterHeavy = masterHeavy;
            FtwSummary = ftwSummary ?? string.Empty;
            Attacks = attacks ?? new BossAttackSpec[0];
        }
    }

    public sealed class ArmorSetBonusDefinition
    {
        public readonly int HeadId;
        public readonly int BodyId;
        public readonly int LegsId;
        public readonly string SetName;
        public readonly SourceBonusDefinition Bonus;

        public ArmorSetBonusDefinition(int headId, int bodyId, int legsId, string setName, SourceBonusDefinition bonus)
        {
            HeadId = headId;
            BodyId = bodyId;
            LegsId = legsId;
            SetName = setName;
            Bonus = bonus;
        }
    }

    // Pure vanilla Terraria 1.4.4 / 1.4.5 stat catalog for weapon/accessory
    // prefixes, buffs, armor pieces, armor sets, accessories, and weapon
    // melee-speed scaling coefficients.
    public static class WeaponStatsCatalog
    {
        public static readonly BossDamagePreset[] BossPresets = new BossDamagePreset[]
        {
            new BossDamagePreset(
                1, "史莱姆王", "史王", "肉前", "尖刺弹幕", "尖刺近战", "本体弹跳",
                15, 20, 40,  36, 28, 64,  54, 42, 96,
                "体积×2(穿透箭易二段命中) · 传奇近战/召唤伤×1.78 · 无独立AI改动",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("本体弹跳", "近战", 40, 64, 96, true, true, true, "体积2x·伤↑"),
                    new BossAttackSpec("尖刺史莱姆·弹幕", "弹幕", 0, 36, 54, false, false, false, ""),
                    new BossAttackSpec("尖刺史莱姆·近战", "召唤", 0, 28, 42, true, true, false, "伤↑"),
                    new BossAttackSpec("蓝色史莱姆", "召唤", 7, 14, 21, true, true, false, "伤↑")
                }),
            new BossDamagePreset(
                2, "克苏鲁之眼", "克眼", "肉前", "克眼仆从", "一阶冲刺", "二阶狂暴",
                12, 15, 23,  24, 30, 40,  36, 45, 60,
                "体积↑ · 一阶+1仆从且提速 · 二阶原地旋转召唤+反弹弹幕(二阶近战免受FTW增伤)",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("二阶残血狂暴冲", "近战", 23, 40, 60, true, false, true, "免FTW增伤"),
                    new BossAttackSpec("二阶冲刺/接触", "近战", 23, 36, 54, true, false, true, "旋转反弹·免增伤"),
                    new BossAttackSpec("一阶冲刺/接触", "近战", 15, 30, 45, true, true, true, "提速·伤↑"),
                    new BossAttackSpec("克苏鲁之仆", "召唤", 12, 24, 36, true, true, true, "数量↑·伤↑")
                }),
            new BossDamagePreset(
                3, "世界吞噬怪", "世吞", "肉前", "身体接触", "魔唾液", "头部啃咬",
                13, 18, 22,  20, 64, 48,  31, 96, 72,
                "体积↑ · 全节防+2且提速+20 · 地下也能吐魔唾液 · 击杀体节生成大型噬魂怪",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("魔唾液", "弹幕", 0, 64, 96, false, false, true, "地下也能吐"),
                    new BossAttackSpec("头部啃咬", "近战", 22, 48, 72, true, true, true, "提速·伤↑"),
                    new BossAttackSpec("身体接触", "近战", 13, 20, 31, true, true, true, "防+2·伤↑"),
                    new BossAttackSpec("尾部接触", "近战", 11, 17, 26, true, true, false, "伤↑")
                }),
            new BossDamagePreset(
                4, "克苏鲁之脑", "克脑", "肉前", "飞眼怪", "一阶接触", "二阶幻影",
                20, 30, 30,  36, 54, 54,  54, 81, 81,
                "全伤额外+20%/防+21 · 飞眼怪20→40只 · 二阶全程重力反转且幻影不透明",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("二阶幻影冲刺", "近战", 30, 54, 81, true, true, true, "伤+20%·重力反转", 1.2f),
                    new BossAttackSpec("一阶本体接触", "近战", 30, 54, 81, true, true, true, "伤+20%·3x移速", 1.2f),
                    new BossAttackSpec("飞眼怪接触", "召唤", 20, 36, 54, true, true, true, "40只·伤+20%", 1.2f)
                }),
            new BossDamagePreset(
                5, "蜂王", "蜂王", "肉前", "毒刺弹幕", "召唤蜜蜂", "冲撞接触",
                22, 22, 30,  44, 44, 54,  66, 66, 81,
                "体积↑ · 全程常驻+0.5狂暴(斜向高速冲刺/高频高准度毒刺) · 离开丛林会脱战",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("冲撞/悬停接触", "近战", 30, 54, 81, true, true, true, "常驻狂暴·伤↑"),
                    new BossAttackSpec("毒刺弹幕", "弹幕", 22, 44, 66, false, false, true, "弹速/准度↑"),
                    new BossAttackSpec("召唤蜜蜂", "召唤", 12, 24, 36, true, true, true, "数量↑·伤↑")
                }),
            new BossDamagePreset(
                6, "独眼巨鹿", "巨鹿", "肉前", "暗影之手", "地面冰刺", "碎石投掷",
                20, 26, 36,  40, 52, 72,  60, 78, 108,
                "仅受全局FTW/传奇近战倍率影响 · 体型与AI招式均无独立FTW改动",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("碎石投掷(穿墙)", "弹幕", 36, 72, 108, false, false, false, ""),
                    new BossAttackSpec("地面冰刺", "弹幕", 26, 52, 78, false, false, false, ""),
                    new BossAttackSpec("本体近战", "近战", 20, 40, 60, true, true, false, "伤↑"),
                    new BossAttackSpec("暗影之手", "弹幕", 0, 40, 60, false, false, false, "")
                }),
            new BossDamagePreset(
                7, "骷髅王", "骷髅王", "肉前", "手掌拍击", "追踪骷髅头", "头部旋转",
                20, 26, 32,  44, 68, 70,  66, 102, 105,
                "体积↑ · 旋转+30%速且双臂存活时反弹弹幕 · 骷髅头+25% · 断手后召暗黑法师",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("头部旋转/接触", "近战", 32, 70, 105, true, true, true, "旋速+30%·反弹"),
                    new BossAttackSpec("追踪骷髅头", "弹幕", 0, 68, 102, false, false, true, "射速+25%"),
                    new BossAttackSpec("手掌拍击", "近战", 20, 44, 66, true, true, false, "伤↑"),
                    new BossAttackSpec("白天狂暴(4:30)", "特殊", 1000, 1000, 1000, true, false, false, "", 1f, true)
                }),
            new BossDamagePreset(
                8, "血肉墙", "肉山", "肉前", "眼睛激光", "饿鬼(满血)", "本体/残血饿鬼",
                22, 30, 50,  44, 60, 150,  66, 90, 225,
                "血量额外×1.5/防+3/提速 · 持续召唤强化火焰小鬼(发射不可摧毁的烈焰球)",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("口部/眼睛接触", "近战", 50, 150, 225, true, true, true, "防+3·提速·伤↑"),
                    new BossAttackSpec("饿鬼(<25%血)", "召唤", 75, 150, 225, true, true, true, "体积↑·伤↑"),
                    new BossAttackSpec("饿鬼(50~75%血)", "召唤", 45, 90, 135, true, true, true, "体积↑·伤↑"),
                    new BossAttackSpec("饿鬼(>75%血)", "召唤", 30, 60, 90, true, true, true, "体积↑·伤↑"),
                    new BossAttackSpec("眼睛激光(残血)", "弹幕", 30, 60, 90, false, false, false, ""),
                    new BossAttackSpec("眼睛激光(满血)", "弹幕", 22, 44, 66, false, false, false, ""),
                    new BossAttackSpec("血蛭头部", "召唤", 26, 52, 78, true, true, false, "伤↑")
                }),
            new BossDamagePreset(
                9, "史莱姆皇后", "史莱姆后", "肉后", "尖刺弹幕", "皇家凝胶", "皇家猛砸",
                30, 60, 80,  68, 120, 160,  120, 180, 240,
                "一阶起跳猛砸无停顿且更快 · 二阶皇家凝胶10→15发且角度随机 · 近战吃传奇倍率",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("皇家猛砸", "近战", 80, 160, 240, true, true, true, "无停顿猛砸·伤↑"),
                    new BossAttackSpec("本体接触", "近战", 60, 120, 180, true, true, false, "伤↑"),
                    new BossAttackSpec("皇家凝胶弹幕", "弹幕", 60, 120, 180, false, false, true, "10→15发随机"),
                    new BossAttackSpec("飞天史莱姆", "召唤", 50, 100, 150, true, true, false, "伤↑"),
                    new BossAttackSpec("水晶/弹力史莱姆", "召唤", 40, 80, 120, true, true, false, "伤↑"),
                    new BossAttackSpec("水晶尖刺/弹凝胶", "弹幕", 30, 68, 120, false, false, false, "")
                }),
            new BossDamagePreset(
                10, "双子魔眼", "双子", "肉后", "一阶激光/咒火", "二阶死光/咒火", "魔焰二阶冲撞",
                40, 60, 75,  76, 108, 127,  114, 162, 190,
                "体型变小 · 激光眼每轮+5激光/魔焰眼+4咒火 · 全阶段移速与冲刺速度提升",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("魔焰眼·二阶冲撞", "近战", 75, 127, 190, true, true, true, "提速+15%·伤↑"),
                    new BossAttackSpec("激光眼·二阶接触", "近战", 67, 114, 171, true, true, true, "提速+15%·伤↑"),
                    new BossAttackSpec("魔焰眼·二阶咒火", "弹幕", 60, 108, 162, false, false, true, "移速+15%"),
                    new BossAttackSpec("激光眼·二阶死光", "弹幕", 50, 92, 138, false, false, true, "移速+15%"),
                    new BossAttackSpec("魔焰眼·一阶咒火", "弹幕", 50, 88, 132, false, false, true, "每轮+4发"),
                    new BossAttackSpec("魔焰眼·一阶冲撞", "近战", 50, 85, 127, true, true, true, "冲距+20%·伤↑"),
                    new BossAttackSpec("激光眼·一阶接触", "近战", 45, 76, 114, true, true, true, "提速·伤↑"),
                    new BossAttackSpec("激光眼·一阶激光", "弹幕", 40, 76, 114, false, false, true, "每轮+5发")
                }),
            new BossDamagePreset(
                11, "毁灭者", "毁灭者", "肉后", "死亡激光", "身体接触", "头部啃咬",
                44, 55, 70,  72, 93, 280,  108, 140, 420,
                "体节数量翻倍(82→162节) · 本体与探测器体积均增大 · 传奇头部近战极易秒杀",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("头部啃咬", "近战", 70, 280, 420, true, true, true, "体积↑·伤↑"),
                    new BossAttackSpec("身体接触", "近战", 55, 93, 140, true, true, true, "162节·伤↑"),
                    new BossAttackSpec("探测器·粉激光", "弹幕", 50, 88, 132, false, false, false, ""),
                    new BossAttackSpec("探测器·近战", "召唤", 50, 80, 120, true, true, true, "体积↑·伤↑"),
                    new BossAttackSpec("身体死亡激光", "弹幕", 44, 72, 108, false, false, false, ""),
                    new BossAttackSpec("尾部接触", "近战", 40, 68, 102, true, true, false, "伤↑")
                }),
            new BossDamagePreset(
                12, "机械骷髅王", "机械骷髅", "肉后", "机械激光", "机械炮炸弹", "头部旋转",
                50, 80, 94,  100, 160, 158,  150, 240, 238,
                "体积↑ · 机械炮炸弹会直接炸毁地形与平台(需用防爆砖) · 近战吃传奇倍率",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("机械炮·炸弹", "弹幕", 80, 160, 240, false, false, true, "摧毁方块!"),
                    new BossAttackSpec("头部旋转", "近战", 94, 158, 238, true, true, true, "体积↑·伤↑"),
                    new BossAttackSpec("机械激光·红激光", "弹幕", 50, 100, 150, false, false, false, ""),
                    new BossAttackSpec("机械锯近战", "近战", 56, 95, 142, true, true, false, "伤↑"),
                    new BossAttackSpec("机械钳近战", "近战", 52, 88, 132, true, true, false, "伤↑"),
                    new BossAttackSpec("头部常规接触", "近战", 47, 79, 119, true, true, false, "伤↑"),
                    new BossAttackSpec("炮/激光臂接触", "近战", 30, 51, 76, true, true, false, "伤↑"),
                    new BossAttackSpec("白天狂暴(4:30)", "特殊", 1000, 1000, 1000, true, false, false, "", 1f, true)
                }),
            new BossDamagePreset(
                13, "世纪之花", "世花", "花后", "一阶种子", "一阶刺球", "二阶本体",
                44, 62, 70,  76, 108, 140,  114, 162, 210,
                "体积↑ · 本体近战免受FTW增伤，二阶触手吃FTW增伤且增多/高频震荡 · 钩爪生粉荆棘",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("二阶本体接触", "近战", 70, 140, 210, true, false, true, "体积↑·免增伤"),
                    new BossAttackSpec("二阶漂浮孢子", "弹幕", 70, 140, 210, false, false, false, ""),
                    new BossAttackSpec("二阶触手", "召唤", 60, 138, 206, true, true, true, "伤↑·高频震荡"),
                    new BossAttackSpec("一阶弹跳刺球", "弹幕", 62, 108, 162, false, false, false, ""),
                    new BossAttackSpec("一阶本体接触", "近战", 50, 100, 150, true, false, true, "爪生粉荆棘·免增伤"),
                    new BossAttackSpec("一阶毒种子", "弹幕", 54, 96, 144, false, false, false, ""),
                    new BossAttackSpec("一阶普通种子", "弹幕", 44, 76, 114, false, false, false, "")
                }),
            new BossDamagePreset(
                14, "石巨人", "石巨人", "花后", "眼睛激光", "本体践踏", "二阶飞头",
                56, 72, 80,  112, 115, 128,  168, 172, 192,
                "体型变小 · 全招式攻速/激光频率与穿墙速度大幅提升 · 存活时施加黑暗/失明",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("二阶飞头接触", "近战", 80, 128, 192, true, true, true, "穿墙加速·伤↑"),
                    new BossAttackSpec("弹跳火球(残血)", "弹幕", 58, 116, 174, false, false, false, ""),
                    new BossAttackSpec("本体践踏", "近战", 72, 115, 172, true, true, true, "高跳提速·伤↑"),
                    new BossAttackSpec("眼睛激光(穿墙)", "弹幕", 56, 112, 168, false, false, true, "射速↑"),
                    new BossAttackSpec("一阶头部接触", "近战", 64, 102, 153, true, true, false, "伤↑"),
                    new BossAttackSpec("左右铁拳重击", "近战", 59, 94, 141, true, true, true, "攻速↑·伤↑")
                }),
            new BossDamagePreset(
                15, "猪龙鱼公爵", "猪鲨", "花后", "鲨鱼龙卷", "泡泡/一阶撞", "二阶冲撞",
                80, 100, 120,  100, 150, 201,  150, 225, 302,
                "无独立AI改动 · 但爆炸泡泡/鲨鱼龙卷/克苏鲁龙卷为特例弹幕，同样吃FTW增伤!",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("离海狂暴冲撞", "近战", 200, 280, 420, true, true, false, "伤↑"),
                    new BossAttackSpec("二阶冲撞", "近战", 120, 201, 302, true, true, false, "伤↑"),
                    new BossAttackSpec("克苏鲁龙卷", "弹幕", 160, 200, 300, false, true, false, "特例弹幕·伤↑"),
                    new BossAttackSpec("三阶隐身冲撞", "近战", 0, 184, 277, true, true, false, "伤↑"),
                    new BossAttackSpec("鲨鱼龙(二阶)", "召唤", 120, 180, 270, true, true, false, "伤↑"),
                    new BossAttackSpec("爆炸泡泡", "弹幕", 100, 150, 225, false, true, false, "特例弹幕·伤↑"),
                    new BossAttackSpec("一阶冲撞", "近战", 100, 140, 210, true, true, false, "伤↑"),
                    new BossAttackSpec("鲨鱼龙卷", "弹幕", 80, 100, 150, false, true, false, "特例弹幕·伤↑")
                }),
            new BossDamagePreset(
                16, "光之女皇", "光女", "花后", "一阶七彩矢", "二阶太阳舞", "水平冲刺",
                90, 120, 120,  120, 160, 165,  180, 240, 248,
                "招式切换冷却减半(0.75s→0.38s) · 近战吃传奇倍率(白昼地表狂暴为GFB独有)",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("水平冲刺", "近战", 120, 165, 248, true, true, true, "冷却减半·伤↑"),
                    new BossAttackSpec("二阶太阳舞", "弹幕", 120, 160, 240, false, false, true, "冷却减半"),
                    new BossAttackSpec("二阶空灵长枪", "弹幕", 120, 140, 210, false, false, true, "冷却减半"),
                    new BossAttackSpec("二阶七彩矢/彩虹", "弹幕", 100, 140, 210, false, false, true, "冷却减半"),
                    new BossAttackSpec("一阶太阳舞", "弹幕", 100, 140, 210, false, false, true, "冷却减半"),
                    new BossAttackSpec("一阶七彩矢/长枪", "弹幕", 90, 120, 180, false, false, true, "冷却减半"),
                    new BossAttackSpec("本体接触", "近战", 80, 110, 165, true, true, false, "伤↑"),
                    new BossAttackSpec("白天狂暴(全招)", "特殊", 99999, 99999, 99999, false, false, false, "无视神圣套", 1f, true)
                }),
            new BossDamagePreset(
                17, "拜月教邪教徒", "教徒", "月前", "火球/冰雾", "远古光明妖", "预言之末",
                60, 120, 60,  80, 160, 180,  120, 240, 402,
                "招式切换更快 · 远古光明妖与预言之末爆炸为特例弹幕，同样吃FTW增伤!",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("预言之末爆炸", "弹幕", 60, 180, 402, false, true, false, "特例弹幕·伤↑"),
                    new BossAttackSpec("远古幻影妖", "召唤", 90, 180, 270, true, true, false, "伤↑"),
                    new BossAttackSpec("远古光明妖", "弹幕", 120, 160, 240, false, true, false, "特例弹幕·伤↑"),
                    new BossAttackSpec("幻影龙头部", "召唤", 100, 150, 225, true, true, false, "伤↑"),
                    new BossAttackSpec("闪电珠", "弹幕", 90, 120, 180, false, false, true, "攻频↑"),
                    new BossAttackSpec("冰雪雾", "弹幕", 70, 100, 150, false, false, true, "攻频↑"),
                    new BossAttackSpec("追踪火球", "弹幕", 60, 80, 120, false, false, true, "攻频↑"),
                    new BossAttackSpec("本体接触", "近战", 50, 75, 112, true, true, false, "伤↑")
                }),
            new BossDamagePreset(
                18, "月球领主", "月总", "月前", "幻影矢/眼", "真眼幻影球", "额头幻影死光",
                60, 110, 150,  120, 220, 300,  180, 330, 450,
                "全招式(含近战)伤害与AI均不受FTW加成，仅反弹星星炮(月亮巨石为GFB独有)",
                new BossAttackSpec[]
                {
                    new BossAttackSpec("额头·幻影死光", "弹幕", 150, 300, 450, false, false, false, "免FTW增伤"),
                    new BossAttackSpec("真眼·幻影球", "弹幕", 110, 220, 330, false, false, false, ""),
                    new BossAttackSpec("真眼·小死光", "弹幕", 100, 200, 300, false, false, false, ""),
                    new BossAttackSpec("手眼·幻影球", "弹幕", 80, 160, 240, false, false, false, ""),
                    new BossAttackSpec("真眼·幻影矢/眼", "弹幕", 70, 140, 210, false, false, false, ""),
                    new BossAttackSpec("手/额·幻影矢/眼", "弹幕", 60, 120, 180, false, false, false, ""),
                    new BossAttackSpec("真眼·近战接触", "近战", 60, 120, 180, true, false, false, "免FTW增伤")
                })
        };

        private static readonly Dictionary<int, WeaponPrefixInfo> WeaponPrefixes = BuildWeaponPrefixes();
        private static readonly Dictionary<int, SourceBonusDefinition> AccessoryPrefixes = BuildAccessoryPrefixes();
        private static readonly Dictionary<int, string> AccessoryPrefixDefaultNames = BuildAccessoryPrefixNames();
        private static readonly Dictionary<int, SourceBonusDefinition> BuffBonuses = BuildBuffBonuses();
        private static readonly Dictionary<int, SourceBonusDefinition> ArmorBonuses = BuildArmorBonuses();
        private static readonly Dictionary<int, SourceBonusDefinition> AccessoryBonuses = BuildAccessoryBonuses();
        private static readonly List<ArmorSetBonusDefinition> ArmorSetBonuses = BuildArmorSetBonuses();
        private static readonly Dictionary<int, float> KnownMeleeSpeedCoefficients = BuildKnownMeleeSpeedCoefficients();

        public static bool TryGetWeaponPrefix(int prefixId, string localizedName, out WeaponPrefixInfo info)
        {
            WeaponPrefixInfo template;
            if (!WeaponPrefixes.TryGetValue(prefixId, out template))
            {
                info = null;
                return false;
            }
            string name = string.IsNullOrEmpty(localizedName) ? template.Name : localizedName;
            info = new WeaponPrefixInfo(
                prefixId,
                name,
                template.DamagePercent,
                template.UseTimePercent,
                template.KnockbackPercent,
                template.ScalePercent,
                template.CritPercent,
                template.ShootSpeedPercent,
                template.ManaPercent);
            return true;
        }

        public static bool TryGetAccessoryPrefix(int prefixId, out SourceBonusDefinition bonus, out string defaultName)
        {
            defaultName = string.Empty;
            if (!AccessoryPrefixes.TryGetValue(prefixId, out bonus))
            {
                return false;
            }
            AccessoryPrefixDefaultNames.TryGetValue(prefixId, out defaultName);
            return true;
        }

        public static bool TryGetBuffBonus(int buffType, out SourceBonusDefinition bonus)
        {
            return BuffBonuses.TryGetValue(buffType, out bonus);
        }

        public static bool TryGetArmorBonus(int itemType, out SourceBonusDefinition bonus)
        {
            return ArmorBonuses.TryGetValue(itemType, out bonus);
        }

        public static bool TryGetAccessoryBonus(int itemType, out SourceBonusDefinition bonus)
        {
            return AccessoryBonuses.TryGetValue(itemType, out bonus);
        }

        public static bool TryGetArmorSetBonus(int headId, int bodyId, int legsId, out ArmorSetBonusDefinition setBonus)
        {
            for (int i = 0; i < ArmorSetBonuses.Count; i++)
            {
                ArmorSetBonusDefinition entry = ArmorSetBonuses[i];
                if (entry.HeadId == headId && entry.BodyId == bodyId && entry.LegsId == legsId)
                {
                    setBonus = entry;
                    return true;
                }
            }
            setBonus = null;
            return false;
        }

        public static bool TryGetKnownMeleeSpeedCoefficient(int itemType, out float coefficient)
        {
            return KnownMeleeSpeedCoefficients.TryGetValue(itemType, out coefficient);
        }

        private static Dictionary<int, WeaponPrefixInfo> BuildWeaponPrefixes()
        {
            var map = new Dictionary<int, WeaponPrefixInfo>();
            // Universal prefixes
            AddPrefix(map, 36, "锋利", 10f, 0f, 0f, 0f, 3, 0f, 0f);
            AddPrefix(map, 37, "恶魔", 15f, 0f, 0f, 0f, 5, 0f, 0f);
            AddPrefix(map, 38, "狂热", 0f, 0f, 0f, 0f, 5, 0f, 0f);
            AddPrefix(map, 39, "伤人", 10f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 40, "破损", -15f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 41, "碎裂", -30f, 0f, -20f, 0f, 0, 0f, 0f);
            AddPrefix(map, 53, "强力", 15f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 54, "无情", 18f, 0f, -10f, 0f, 0, 0f, 0f);
            AddPrefix(map, 55, "凶险", 5f, 0f, 15f, 0f, 0, 0f, 0f);
            AddPrefix(map, 56, "弱小", -20f, 0f, -20f, 0f, 0, 0f, 0f);
            AddPrefix(map, 57, "无力", 18f, 0f, -10f, 0f, 0, 0f, 0f);
            AddPrefix(map, 59, "神级", 15f, 0f, 15f, 0f, 5, 0f, 0f);
            AddPrefix(map, 60, "恶魔", 15f, 0f, 0f, 0f, 5, 0f, 0f);
            AddPrefix(map, 61, "狂热", 0f, 0f, 0f, 0f, 5, 0f, 0f);

            // Common / Melee prefixes
            AddPrefix(map, 1, "大", 0f, 0f, 0f, 12f, 0, 0f, 0f);
            AddPrefix(map, 2, "巨大", 0f, 0f, 0f, 18f, 0, 0f, 0f);
            AddPrefix(map, 3, "危险", 5f, 0f, 0f, 5f, 2, 0f, 0f);
            AddPrefix(map, 4, "凶残", 10f, 0f, 10f, 10f, 0, 0f, 0f);
            AddPrefix(map, 5, "锋利", 15f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 6, "尖锐", 10f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 7, "微小", 0f, 0f, 0f, -18f, 0, 0f, 0f);
            AddPrefix(map, 8, "可怕", -15f, 0f, -15f, -13f, 0, 0f, 0f);
            AddPrefix(map, 9, "小", 0f, 0f, 0f, -10f, 0, 0f, 0f);
            AddPrefix(map, 10, "钝", -15f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 11, "倒霉", 0f, 0f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 12, "笨重", 0f, 0f, 10f, 15f, 0, 0f, 0f);
            AddPrefix(map, 13, "可耻", -10f, 0f, -20f, 0f, 0, 0f, 0f);
            AddPrefix(map, 14, "重", 0f, 10f, 15f, 0f, 0, 0f, 0f);
            AddPrefix(map, 15, "轻", 0f, -15f, -10f, 0f, 0, 0f, 0f);
            AddPrefix(map, 42, "迅速", 0f, -10f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 43, "致命", 10f, -10f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 44, "灵活", 0f, -10f, 0f, 0f, 3, 0f, 0f);
            AddPrefix(map, 45, "灵巧", 0f, -5f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 46, "残暴", 7f, -6f, 0f, 0f, 3, 0f, 0f);
            AddPrefix(map, 47, "缓慢", 0f, 15f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 48, "迟钝", 0f, 20f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 49, "懒惰", 0f, 8f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 50, "惹恼", -20f, 15f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 51, "讨厌", 5f, -10f, -10f, 0f, 2, 0f, 0f);
            AddPrefix(map, 81, "传奇", 15f, -10f, 15f, 10f, 5, 0f, 0f);

            // Ranged prefixes
            AddPrefix(map, 16, "精准", 0f, 0f, 0f, 0f, 3, 10f, 0f);
            AddPrefix(map, 17, "快速", 0f, -15f, 0f, 0f, 0, 10f, 0f);
            AddPrefix(map, 18, "急速", 0f, -10f, 0f, 0f, 0, 15f, 0f);
            AddPrefix(map, 19, "恐怖", 0f, 0f, 15f, 0f, 0, 5f, 0f);
            AddPrefix(map, 20, "致命", 10f, -5f, 5f, 0f, 2, 5f, 0f);
            AddPrefix(map, 21, "强力", 10f, 0f, 15f, 0f, 0, 0f, 0f);
            AddPrefix(map, 22, "狂躁", -15f, 0f, 0f, 0f, 0, -10f, 0f);
            AddPrefix(map, 23, "笨拙", 0f, 10f, 0f, 0f, 0, -10f, 0f);
            AddPrefix(map, 24, "昏睡", -10f, 10f, -10f, 0f, 0, -10f, 0f);
            AddPrefix(map, 25, "狂怒", 15f, 10f, 0f, 0f, 1, 0f, 0f);
            AddPrefix(map, 58, "狂热", 0f, -15f, 0f, 0f, 0, 0f, 0f);
            AddPrefix(map, 82, "虚幻", 15f, -10f, 15f, 0f, 5, 10f, 0f);

            // Magic / Summon prefixes
            AddPrefix(map, 26, "神秘", 10f, 0f, 0f, 0f, 0, 0f, -15f);
            AddPrefix(map, 27, "熟练", 0f, 0f, 0f, 0f, 0, 0f, -15f);
            AddPrefix(map, 28, "大师", 15f, 0f, 5f, 0f, 5, 0f, -20f);
            AddPrefix(map, 29, "笨拙", 0f, 0f, 0f, 0f, 0, 0f, 10f);
            AddPrefix(map, 30, "无知", -10f, 0f, 0f, 0f, 0, 0f, 20f);
            AddPrefix(map, 31, "错乱", -10f, 0f, -10f, 0f, 0, 0f, 0f);
            AddPrefix(map, 32, "强烈", 10f, 0f, 0f, 0f, 0, 0f, 15f);
            AddPrefix(map, 33, "禁忌", 0f, -10f, 10f, 0f, 0, 0f, 10f);
            AddPrefix(map, 34, "天界", 10f, 10f, 10f, 0f, 0, 0f, -10f);
            AddPrefix(map, 35, "狂怒", 15f, 0f, 15f, 0f, 0, 0f, 20f);
            AddPrefix(map, 52, "狂躁", -10f, -10f, 0f, 0f, 0, 0f, -10f);
            AddPrefix(map, 83, "神话", 15f, -10f, 15f, 0f, 5, 0f, -10f);
            AddPrefix(map, 84, "传奇", 15f, -10f, 15f, 0f, 5, 0f, 0f);
            return map;
        }

        private static void AddPrefix(
            Dictionary<int, WeaponPrefixInfo> map,
            int id,
            string name,
            float dmg,
            float useTime,
            float kb,
            float scale,
            int crit,
            float shootSpeed,
            float mana)
        {
            map[id] = new WeaponPrefixInfo(id, name, dmg, useTime, kb, scale, crit, shootSpeed, mana);
        }

        private static Dictionary<int, SourceBonusDefinition> BuildAccessoryPrefixes()
        {
            return new Dictionary<int, SourceBonusDefinition>
            {
                // Defense & Mana prefixes
                { 62, new SourceBonusDefinition(defenseDelta: 1) }, // Hard 坚硬
                { 63, new SourceBonusDefinition(defenseDelta: 2) }, // Guarding 守卫
                { 64, new SourceBonusDefinition(defenseDelta: 3) }, // Armored 装甲
                { 65, new SourceBonusDefinition(defenseDelta: 4) }, // Warding 护佑
                { 66, new SourceBonusDefinition(maxManaDelta: 20) }, // Arcane 奥秘
                // Crit prefixes
                { 67, new SourceBonusDefinition(allCrit: 2f) }, // Precise 精确
                { 68, new SourceBonusDefinition(allCrit: 4f) }, // Lucky 幸运
                // Damage prefixes
                { 69, new SourceBonusDefinition(allDamage: 0.01f) }, // Jagged 锯齿
                { 70, new SourceBonusDefinition(allDamage: 0.02f) }, // Spiked 尖刺
                { 71, new SourceBonusDefinition(allDamage: 0.03f) }, // Angry 愤怒
                { 72, new SourceBonusDefinition(allDamage: 0.04f) }, // Menacing 险恶
                // Melee/Whip Speed prefixes
                { 77, new SourceBonusDefinition(meleeSpeed: 0.01f, whipSpeed: 0.01f) }, // Wild 狂野
                { 78, new SourceBonusDefinition(meleeSpeed: 0.02f, whipSpeed: 0.02f) }, // Rash 鲁莽
                { 79, new SourceBonusDefinition(meleeSpeed: 0.03f, whipSpeed: 0.03f) }, // Intrepid 勇猛
                { 80, new SourceBonusDefinition(meleeSpeed: 0.04f, whipSpeed: 0.04f) }  // Violent 暴力
            };
        }

        private static Dictionary<int, string> BuildAccessoryPrefixNames()
        {
            return new Dictionary<int, string>
            {
                { 62, "坚硬" },
                { 63, "守卫" },
                { 64, "装甲" },
                { 65, "护佑" },
                { 66, "奥秘" },
                { 67, "精确" },
                { 68, "幸运" },
                { 69, "锯齿" },
                { 70, "尖刺" },
                { 71, "愤怒" },
                { 72, "险恶" },
                { 77, "狂野" },
                { 78, "鲁莽" },
                { 79, "勇猛" },
                { 80, "暴力" }
            };
        }

        private static Dictionary<int, SourceBonusDefinition> BuildBuffBonuses()
        {
            return new Dictionary<int, SourceBonusDefinition>
            {
                // Food tiers: Well Fed (26), Plenty Satisfied (206), Exquisitely Stuffed (207)
                { 26, new SourceBonusDefinition(allDamage: 0.05f, meleeSpeed: 0.05f, whipSpeed: 0.05f, allCrit: 2f, defenseDelta: 2) },
                { 206, new SourceBonusDefinition(allDamage: 0.075f, meleeSpeed: 0.075f, whipSpeed: 0.075f, allCrit: 3f, defenseDelta: 3) },
                { 207, new SourceBonusDefinition(allDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, allCrit: 4f, defenseDelta: 4) },
                // Wrath (117), Rage (115)
                { 117, new SourceBonusDefinition(allDamage: 0.10f) },
                { 115, new SourceBonusDefinition(allCrit: 10f) },
                // Tipsy (25): +10% melee damage, +10% melee speed, +2% melee crit, -4 defense
                { 25, new SourceBonusDefinition(meleeDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, meleeCrit: 2f, defenseDelta: -4) },
                // Werewolf (28): +5.1% melee dmg, +5.1% melee speed, +2% melee crit, +3 defense, +0.5/s regen
                { 28, new SourceBonusDefinition(meleeDamage: 0.051f, meleeSpeed: 0.051f, whipSpeed: 0.051f, meleeCrit: 2f, defenseDelta: 3, lifeRegenDelta: 0.5f) },
                // Defensive & regeneration buffs
                { 5, new SourceBonusDefinition(defenseDelta: 8) }, // Ironskin 铁皮
                { 114, new SourceBonusDefinition(enduranceDelta: 0.10f) }, // Endurance 耐力
                { 2, new SourceBonusDefinition(lifeRegenDelta: 2.0f) }, // Regeneration 再生
                { 215, new SourceBonusDefinition(defenseDelta: 5) }, // The Bast Defense 巴斯特防御
                { 165, new SourceBonusDefinition(defenseDelta: 8, lifeRegenDelta: 3.0f) }, // Dryad's Blessing 树妖祝福
                { 87, new SourceBonusDefinition(lifeRegenDelta: 0.5f) }, // Cozy Fire 篝火
                { 89, new SourceBonusDefinition(lifeRegenDelta: 1.0f) }, // Heart Lamp 红心灯笼
                { 48, new SourceBonusDefinition(lifeRegenDelta: 1.0f) }, // Honey 蜂蜜
                { 62, new SourceBonusDefinition(enduranceDelta: 0.25f) }, // Ice Barrier 冰障
                { 95, new SourceBonusDefinition(enduranceDelta: 0.15f) }, // Beetle Endurance 1
                { 96, new SourceBonusDefinition(enduranceDelta: 0.30f) }, // Beetle Endurance 2
                { 97, new SourceBonusDefinition(enduranceDelta: 0.45f) }, // Beetle Endurance 3
                { 170, new SourceBonusDefinition(enduranceDelta: 0.20f) }, // Solar Blaze 1
                { 171, new SourceBonusDefinition(enduranceDelta: 0.20f) }, // Solar Blaze 2
                { 172, new SourceBonusDefinition(enduranceDelta: 0.20f) }, // Solar Blaze 3
                { 173, new SourceBonusDefinition(lifeRegenDelta: 3.0f) }, // Nebula Life Booster 1
                { 174, new SourceBonusDefinition(lifeRegenDelta: 6.0f) }, // Nebula Life Booster 2
                { 175, new SourceBonusDefinition(lifeRegenDelta: 9.0f) }, // Nebula Life Booster 3
                { 69, new SourceBonusDefinition(defenseDelta: -15) }, // Ichor 灵液
                // Magic Power (7), Clairvoyance (29)
                { 7, new SourceBonusDefinition(magicDamage: 0.20f) },
                { 29, new SourceBonusDefinition(magicDamage: 0.05f, magicCrit: 2f) },
                // Feral Bite (148): +20% all damage
                { 148, new SourceBonusDefinition(allDamage: 0.20f) },
                // Beetle Might 1/2/3 (98/99/100)
                { 98, new SourceBonusDefinition(meleeDamage: 0.10f, meleeSpeed: 0.10f) },
                { 99, new SourceBonusDefinition(meleeDamage: 0.20f, meleeSpeed: 0.20f) },
                { 100, new SourceBonusDefinition(meleeDamage: 0.30f, meleeSpeed: 0.30f) },
                // Nebula Damage Booster 1/2/3 (179/180/181)
                { 179, new SourceBonusDefinition(allDamage: 0.15f) },
                { 180, new SourceBonusDefinition(allDamage: 0.30f) },
                { 181, new SourceBonusDefinition(allDamage: 0.45f) },
                // Summon slot buffs: Summoning Potion (110), Bewitched / Bewitching Table (150)
                { 110, new SourceBonusDefinition(minionSlots: 1) },
                { 150, new SourceBonusDefinition(minionSlots: 1) },
                // Whip speed buffs: Snapthorn (310), Durendal (315), Dark Harvest (316)
                { 310, new SourceBonusDefinition(meleeSpeed: 0.12f, whipSpeed: 0.12f) },
                { 315, new SourceBonusDefinition(meleeSpeed: 0.25f, whipSpeed: 0.25f) },
                { 316, new SourceBonusDefinition(meleeSpeed: 0.35f, whipSpeed: 0.35f) }
            };
        }

        private static Dictionary<int, SourceBonusDefinition> BuildArmorBonuses()
        {
            return new Dictionary<int, SourceBonusDefinition>
            {
                // Beetle Armor (2199 Helmet, 2200 Scale Mail, 2201 Shell, 2202 Leggings)
                { 2199, new SourceBonusDefinition(meleeDamage: 0.06f) },
                { 2200, new SourceBonusDefinition(meleeDamage: 0.08f, meleeSpeed: 0.06f, meleeCrit: 8f) },
                { 2201, new SourceBonusDefinition(meleeDamage: 0.05f, meleeCrit: 5f) },
                { 2202, new SourceBonusDefinition(meleeSpeed: 0.06f) },

                // Solar Flare Armor (2763, 2764, 2765)
                { 2763, new SourceBonusDefinition(meleeCrit: 26f) },
                { 2764, new SourceBonusDefinition(meleeDamage: 0.29f) },
                { 2765, new SourceBonusDefinition(meleeSpeed: 0.15f) },

                // Vortex Armor (2757, 2758, 2759)
                { 2757, new SourceBonusDefinition(rangedDamage: 0.16f, rangedCrit: 7f) },
                { 2758, new SourceBonusDefinition(rangedDamage: 0.12f, rangedCrit: 12f) },
                { 2759, new SourceBonusDefinition(rangedDamage: 0.08f, rangedCrit: 8f) },

                // Nebula Armor (2760, 2761, 2762)
                { 2760, new SourceBonusDefinition(magicDamage: 0.07f, magicCrit: 7f) },
                { 2761, new SourceBonusDefinition(magicDamage: 0.09f, magicCrit: 9f) },
                { 2762, new SourceBonusDefinition(magicDamage: 0.10f) },

                // Stardust Armor (3381, 3382, 3383)
                { 3381, new SourceBonusDefinition(summonDamage: 0.22f) },
                { 3382, new SourceBonusDefinition(summonDamage: 0.22f) },
                { 3383, new SourceBonusDefinition(summonDamage: 0.22f) },

                // Ancient Hallowed Armor (4896..4901)
                { 4896, new SourceBonusDefinition(meleeDamage: 0.10f, meleeSpeed: 0.10f, meleeCrit: 10f) },
                { 4897, new SourceBonusDefinition(rangedDamage: 0.15f, rangedCrit: 8f) },
                { 4898, new SourceBonusDefinition(magicDamage: 0.12f, magicCrit: 12f) },
                { 4899, new SourceBonusDefinition(summonDamage: 0.10f) },
                { 4900, new SourceBonusDefinition(allCrit: 7f) },
                { 4901, new SourceBonusDefinition(allDamage: 0.07f) },

                // Hallowed Armor (559 Mask, 553 Helmet, 558 Headgear, 4873 Hood, 551 Plate Mail, 552 Greaves)
                { 559, new SourceBonusDefinition(meleeDamage: 0.10f, meleeSpeed: 0.10f, meleeCrit: 10f) },
                { 553, new SourceBonusDefinition(rangedDamage: 0.15f, rangedCrit: 8f) },
                { 558, new SourceBonusDefinition(magicDamage: 0.12f, magicCrit: 12f) },
                { 4873, new SourceBonusDefinition(summonDamage: 0.10f) },
                { 551, new SourceBonusDefinition(allCrit: 7f) },
                { 552, new SourceBonusDefinition(allDamage: 0.07f) },

                // Chlorophyte Armor (1001 Mask, 1002 Helmet, 1003 Headgear, 1004 Plate Mail, 1005 Greaves)
                { 1001, new SourceBonusDefinition(meleeDamage: 0.16f, meleeCrit: 6f) },
                { 1002, new SourceBonusDefinition(rangedDamage: 0.16f) },
                { 1003, new SourceBonusDefinition(magicDamage: 0.16f) },
                { 1004, new SourceBonusDefinition(allDamage: 0.05f, allCrit: 7f) },
                { 1005, new SourceBonusDefinition(allCrit: 8f) },

                // Turtle Armor (1316, 1317, 1318)
                { 1316, new SourceBonusDefinition(meleeDamage: 0.06f) },
                { 1317, new SourceBonusDefinition(meleeDamage: 0.08f, meleeCrit: 8f) },
                { 1318, new SourceBonusDefinition(meleeCrit: 4f) },

                // Shroomite Armor (1546 Headgear, 1547 Mask, 1548 Helmet, 1549 Breastplate, 1550 Leggings)
                { 1546, new SourceBonusDefinition(rangedCrit: 5f) },
                { 1547, new SourceBonusDefinition(rangedCrit: 5f) },
                { 1548, new SourceBonusDefinition(rangedCrit: 5f) },
                { 1549, new SourceBonusDefinition(rangedDamage: 0.13f, rangedCrit: 13f) },
                { 1550, new SourceBonusDefinition(rangedCrit: 7f) },

                // Spectre Armor (1503 Hood, 2189 Mask, 1504 Robe, 1505 Pants)
                { 2189, new SourceBonusDefinition(magicDamage: 0.10f, magicCrit: 10f) },
                { 1504, new SourceBonusDefinition(magicDamage: 0.07f, magicCrit: 7f) },
                { 1505, new SourceBonusDefinition(magicDamage: 0.08f) },

                // Spooky Armor (1832, 1833, 1834)
                { 1832, new SourceBonusDefinition(summonDamage: 0.11f) },
                { 1833, new SourceBonusDefinition(summonDamage: 0.11f) },
                { 1834, new SourceBonusDefinition(summonDamage: 0.11f) },

                // Tiki Armor (1159, 1160, 1161)
                { 1159, new SourceBonusDefinition(summonDamage: 0.10f) },
                { 1160, new SourceBonusDefinition(summonDamage: 0.10f) },
                { 1161, new SourceBonusDefinition(summonDamage: 0.10f) },

                // Tavernkeep Tier 1 Armors (3797..3808)
                { 3798, new SourceBonusDefinition(magicDamage: 0.10f, summonDamage: 0.20f) }, // Apprentice's Robe
                { 3799, new SourceBonusDefinition(magicCrit: 20f, summonDamage: 0.10f) },   // Apprentice's Trousers
                { 3801, new SourceBonusDefinition(meleeDamage: 0.15f, summonDamage: 0.15f) }, // Squire's Plating
                { 3802, new SourceBonusDefinition(meleeCrit: 20f, summonDamage: 0.15f) },   // Squire's Greaves
                { 3803, new SourceBonusDefinition(rangedCrit: 10f) },                       // Huntress's Wig
                { 3804, new SourceBonusDefinition(rangedDamage: 0.20f, summonDamage: 0.20f) }, // Huntress's Jerkin
                { 3805, new SourceBonusDefinition(summonDamage: 0.10f) },                   // Huntress's Pants
                { 3806, new SourceBonusDefinition(meleeSpeed: 0.20f, whipSpeed: 0.20f) },   // Monk's Bushy Brow Bald Cap
                { 3807, new SourceBonusDefinition(meleeDamage: 0.20f, summonDamage: 0.20f) }, // Monk's Shirt
                { 3808, new SourceBonusDefinition(meleeCrit: 15f, summonDamage: 0.10f) },   // Monk's Pants

                // Tavernkeep Tier 2 Armors (Dark Artist 3874..3876, Red Riding 3877..3879)
                { 3874, new SourceBonusDefinition(magicDamage: 0.10f, summonDamage: 0.10f) },
                { 3875, new SourceBonusDefinition(magicDamage: 0.15f, summonDamage: 0.25f) },
                { 3876, new SourceBonusDefinition(magicCrit: 15f, summonDamage: 0.25f) },
                { 3877, new SourceBonusDefinition(rangedDamage: 0.25f, rangedCrit: 10f) },  // Red Riding Hood
                { 3878, new SourceBonusDefinition(rangedDamage: 0.20f, summonDamage: 0.25f) }, // Red Riding Dress
                { 3879, new SourceBonusDefinition(rangedCrit: 10f, summonDamage: 0.25f) },  // Red Riding Leggings

                // Valhalla Knight (3871, 3872, 3873)
                { 3871, new SourceBonusDefinition(summonDamage: 0.10f) },
                { 3872, new SourceBonusDefinition(summonDamage: 0.30f) },
                { 3873, new SourceBonusDefinition(summonDamage: 0.20f, meleeCrit: 20f) },

                // Shinobi Infiltrator (3880, 3881, 3882)
                { 3880, new SourceBonusDefinition(summonDamage: 0.20f, meleeDamage: 0.20f) },
                { 3881, new SourceBonusDefinition(summonDamage: 0.20f, meleeSpeed: 0.20f, whipSpeed: 0.20f) },
                { 3882, new SourceBonusDefinition(summonDamage: 0.20f, meleeCrit: 20f) },

                // Crystal Assassin (4982, 4983, 4984)
                { 4982, new SourceBonusDefinition(allCrit: 5f) },
                { 4983, new SourceBonusDefinition(allDamage: 0.05f) },
                { 4984, new SourceBonusDefinition(meleeSpeed: 0.10f, whipSpeed: 0.10f) },

                // Titanium Armor (1215 Mask, 1216 Helmet, 1217 Headgear, 1218 Breastplate, 1219 Leggings)
                { 1215, new SourceBonusDefinition(meleeDamage: 0.09f, meleeSpeed: 0.09f, meleeCrit: 8f) },
                { 1216, new SourceBonusDefinition(rangedDamage: 0.16f, rangedCrit: 7f) },
                { 1217, new SourceBonusDefinition(magicDamage: 0.16f, magicCrit: 7f) },
                { 1218, new SourceBonusDefinition(allDamage: 0.04f, allCrit: 3f) },
                { 1219, new SourceBonusDefinition(allDamage: 0.03f, allCrit: 3f) },

                // Molten Armor (231, 232, 233)
                { 231, new SourceBonusDefinition(meleeCrit: 7f) },
                { 232, new SourceBonusDefinition(meleeDamage: 0.07f) },
                { 233, new SourceBonusDefinition(meleeSpeed: 0.07f) },

                // Shadow Armor (102, 101, 100)
                { 102, new SourceBonusDefinition(allCrit: 5f) },
                { 101, new SourceBonusDefinition(allCrit: 5f) },
                { 100, new SourceBonusDefinition(allCrit: 5f) },

                // Crimson Armor (792, 793, 794)
                { 792, new SourceBonusDefinition(allDamage: 0.03f) },
                { 793, new SourceBonusDefinition(allDamage: 0.03f) },
                { 794, new SourceBonusDefinition(allDamage: 0.03f) },

                // Frost Armor (684, 685, 686)
                { 684, new SourceBonusDefinition(meleeDamage: 0.16f, rangedDamage: 0.16f) },
                { 685, new SourceBonusDefinition(meleeCrit: 11f, rangedCrit: 11f) },
                { 686, new SourceBonusDefinition(meleeSpeed: 0.08f) },

                // Forbidden Armor (3776, 3777, 3778)
                { 3776, new SourceBonusDefinition(summonDamage: 0.15f) },
                { 3777, new SourceBonusDefinition(magicDamage: 0.15f, summonDamage: 0.10f) },

                // Necro Armor (151, 152, 153) & Ancient Necro (959)
                { 151, new SourceBonusDefinition(rangedDamage: 0.05f) },
                { 959, new SourceBonusDefinition(rangedDamage: 0.05f) },
                { 152, new SourceBonusDefinition(rangedDamage: 0.05f) },
                { 153, new SourceBonusDefinition(rangedDamage: 0.05f) },

                // Adamantite Armor (403, 400, 401, 404, 402)
                { 403, new SourceBonusDefinition(meleeDamage: 0.14f, meleeCrit: 7f) },
                { 400, new SourceBonusDefinition(rangedDamage: 0.14f, rangedCrit: 10f) },
                { 401, new SourceBonusDefinition(magicDamage: 0.12f, magicCrit: 12f) },
                { 404, new SourceBonusDefinition(allDamage: 0.08f) },
                { 402, new SourceBonusDefinition(allCrit: 7f) },

                // Meteor Armor (123, 124, 125)
                { 123, new SourceBonusDefinition(magicDamage: 0.09f) },
                { 124, new SourceBonusDefinition(magicDamage: 0.09f) },
                { 125, new SourceBonusDefinition(magicDamage: 0.09f) },

                // Jungle Armor (228, 229, 230)
                { 228, new SourceBonusDefinition(magicCrit: 6f) },
                { 229, new SourceBonusDefinition(magicDamage: 0.06f) },
                { 230, new SourceBonusDefinition(magicCrit: 6f) },

                // Bee Armor (2361, 2362, 2363)
                { 2361, new SourceBonusDefinition(summonDamage: 0.04f) },
                { 2362, new SourceBonusDefinition(summonDamage: 0.04f) },
                { 2363, new SourceBonusDefinition(summonDamage: 0.05f) },

                // Spider Armor (2370, 2371, 2372)
                { 2370, new SourceBonusDefinition(summonDamage: 0.06f) },
                { 2371, new SourceBonusDefinition(summonDamage: 0.06f) },
                { 2372, new SourceBonusDefinition(summonDamage: 0.06f) },

                // Obsidian Armor (3266, 3267, 3268)
                { 3266, new SourceBonusDefinition(summonDamage: 0.08f) },
                { 3268, new SourceBonusDefinition(summonDamage: 0.08f) }
            };
        }

        private static Dictionary<int, SourceBonusDefinition> BuildAccessoryBonuses()
        {
            return new Dictionary<int, SourceBonusDefinition>
            {
                // Emblems
                { 490, new SourceBonusDefinition(meleeDamage: 0.15f) },   // Warrior Emblem 战士徽章
                { 491, new SourceBonusDefinition(rangedDamage: 0.15f) },  // Ranger Emblem 游侠徽章
                { 489, new SourceBonusDefinition(magicDamage: 0.15f) },   // Sorcerer Emblem 巫士徽章
                { 2998, new SourceBonusDefinition(summonDamage: 0.15f) }, // Summoner Emblem 召唤师徽章
                { 935, new SourceBonusDefinition(allDamage: 0.12f) },     // Avenger Emblem 复仇者徽章
                { 1301, new SourceBonusDefinition(allDamage: 0.10f, allCrit: 8f) }, // Destroyer Emblem 毁灭者徽章
                { 2220, new SourceBonusDefinition(magicDamage: 0.15f) },  // Celestial Emblem 天界徽章

                // Melee / Whip Gloves & Claws
                { 211, new SourceBonusDefinition(meleeSpeed: 0.12f, whipSpeed: 0.12f) }, // Feral Claws 狂爪手套
                { 936, new SourceBonusDefinition(meleeSpeed: 0.12f, whipSpeed: 0.12f) }, // Power Glove 强力手套
                { 938, new SourceBonusDefinition(meleeDamage: 0.12f, meleeSpeed: 0.12f, whipSpeed: 0.12f) }, // Mechanical Glove 机械手套
                { 1343, new SourceBonusDefinition(meleeDamage: 0.12f, meleeSpeed: 0.12f, whipSpeed: 0.12f) }, // Fire Gauntlet 烈火手套
                { 3992, new SourceBonusDefinition(meleeSpeed: 0.12f, whipSpeed: 0.12f) }, // Berserker's Glove 狂战士手套

                // Celestial / Sun / Moon accessories
                { 3110, new SourceBonusDefinition(allDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, allCrit: 2f) }, // Celestial Shell 天界贝壳
                { 1865, new SourceBonusDefinition(allDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, allCrit: 2f) }, // Celestial Stone 天界石
                { 899, new SourceBonusDefinition(allDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, allCrit: 2f) },  // Sun Stone 太阳石
                { 900, new SourceBonusDefinition(allDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, allCrit: 2f) },  // Moon Stone 月亮石

                // Crit / Ranged accessories
                { 1248, new SourceBonusDefinition(allCrit: 10f) }, // Eye of the Golem 石巨人之眼
                { 3016, new SourceBonusDefinition(allDamage: 0.05f, allCrit: 5f) }, // Putrid Scent 腐香囊
                { 1858, new SourceBonusDefinition(rangedDamage: 0.10f, rangedCrit: 10f) }, // Sniper Scope 狙击镜
                { 4005, new SourceBonusDefinition(rangedDamage: 0.10f, rangedCrit: 10f) }, // Recon Scope 侦察镜
                { 1321, new SourceBonusDefinition(rangedDamage: 0.10f) }, // Magic Quiver 魔法箭袋
                { 4006, new SourceBonusDefinition(rangedDamage: 0.10f) }, // Stalker's Quiver 潜行者箭袋
                { 4002, new SourceBonusDefinition(rangedDamage: 0.10f) }, // Molten Quiver 熔火箭袋

                // Summon accessories
                { 1157, new SourceBonusDefinition(minionSlots: 1) }, // Pygmy Necklace 矮人项链
                { 1864, new SourceBonusDefinition(summonDamage: 0.15f, minionSlots: 1) }, // Papyrus Scarab 甲虫莎草纸
                { 1845, new SourceBonusDefinition(summonDamage: 0.10f, minionSlots: 1) }, // Necromantic Scroll 死灵卷轴
                { 1158, new SourceBonusDefinition(summonDamage: 0.15f) }, // Hercules Beetle 大力士甲虫
                { 3809, new SourceBonusDefinition(summonDamage: 0.10f) }, // Apprentice's Scarf
                { 3810, new SourceBonusDefinition(summonDamage: 0.10f) }, // Squire's Shield
                { 3811, new SourceBonusDefinition(summonDamage: 0.10f) }, // Huntress's Buckler
                { 3812, new SourceBonusDefinition(summonDamage: 0.10f) }  // Monk's Belt
            };
        }

        private static List<ArmorSetBonusDefinition> BuildArmorSetBonuses()
        {
            return new List<ArmorSetBonusDefinition>
            {
                new ArmorSetBonusDefinition(231, 232, 233, "熔岩套装", new SourceBonusDefinition(meleeDamage: 0.10f)),
                new ArmorSetBonusDefinition(1832, 1833, 1834, "阴森套装", new SourceBonusDefinition(summonDamage: 0.25f)),
                new ArmorSetBonusDefinition(3266, 3267, 3268, "黑曜石套装", new SourceBonusDefinition(summonDamage: 0.15f, whipSpeed: 0.15f)),
                new ArmorSetBonusDefinition(4982, 4983, 4984, "水晶刺客套装", new SourceBonusDefinition(allDamage: 0.10f, allCrit: 10f)),
                new ArmorSetBonusDefinition(1503, 1504, 1505, "幽灵兜帽套装", new SourceBonusDefinition(magicDamage: -0.40f)),
                new ArmorSetBonusDefinition(403, 404, 402, "精金近战套装", new SourceBonusDefinition(meleeSpeed: 0.20f)),
                new ArmorSetBonusDefinition(684, 685, 686, "寒霜套装", new SourceBonusDefinition(meleeDamage: 0.10f, rangedDamage: 0.10f)),
                new ArmorSetBonusDefinition(2361, 2362, 2363, "蜜蜂套装", new SourceBonusDefinition(summonDamage: 0.10f)),
                new ArmorSetBonusDefinition(2370, 2371, 2372, "蜘蛛套装", new SourceBonusDefinition(summonDamage: 0.12f)),
                new ArmorSetBonusDefinition(151, 152, 153, "死灵套装", new SourceBonusDefinition(rangedCrit: 10f)),
                new ArmorSetBonusDefinition(959, 152, 153, "远古死灵套装", new SourceBonusDefinition(rangedCrit: 10f))
            };
        }

        private static Dictionary<int, float> BuildKnownMeleeSpeedCoefficients()
        {
            // Terraria 1.4.4+ ItemID.Sets.BonusMeleeSpeedMultiplier values
            // (used as fallback when reflection cannot read the live set).
            return new Dictionary<int, float>
            {
                { 757, 0.75f },  // Terra Blade 泰拉刃
                { 273, 0.50f },  // Night's Edge 永夜刃
                { 675, 0.50f },  // True Night's Edge 原版真永夜刃
                { 368, 0.50f },  // Excalibur 断钢剑
                { 674, 0.50f },  // True Excalibur 真断钢剑
                { 1826, 0.50f }, // The Horseman's Blade 无头骑士剑
                { 190, 0.50f },  // Blade of Grass 草剑
                { 121, 0.50f },  // Volcano 火山
                { 46, 0.50f },   // Light's Bane 魔光剑
                { 795, 0.50f },  // Blood Butcherer 血腥屠刀
                { 155, 0.50f },  // Muramasa 村正
                { 426, 0.50f }   // Breaker Blade 毁灭刃
            };
        }
    }
}
