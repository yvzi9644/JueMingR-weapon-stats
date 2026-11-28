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
            int minionSlots = 0)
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
                { 26, new SourceBonusDefinition(allDamage: 0.05f, meleeSpeed: 0.05f, whipSpeed: 0.05f, allCrit: 2f) },
                { 206, new SourceBonusDefinition(allDamage: 0.075f, meleeSpeed: 0.075f, whipSpeed: 0.075f, allCrit: 3f) },
                { 207, new SourceBonusDefinition(allDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, allCrit: 4f) },
                // Wrath (117), Rage (115)
                { 117, new SourceBonusDefinition(allDamage: 0.10f) },
                { 115, new SourceBonusDefinition(allCrit: 10f) },
                // Tipsy (25): +10% melee damage, +10% melee speed, +2% melee crit
                { 25, new SourceBonusDefinition(meleeDamage: 0.10f, meleeSpeed: 0.10f, whipSpeed: 0.10f, meleeCrit: 2f) },
                // Werewolf (28): +5.1% melee dmg, +5.1% melee speed, +2% melee crit
                { 28, new SourceBonusDefinition(meleeDamage: 0.051f, meleeSpeed: 0.051f, whipSpeed: 0.051f, meleeCrit: 2f) },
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
