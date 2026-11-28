using System;
using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    public enum WeaponDamageClass
    {
        None = 0,
        Melee = 1,
        Ranged = 2,
        Magic = 3,
        Summon = 4,
        Whip = 5,
        Generic = 6
    }

    public enum StatSourceKind
    {
        AccessoryPrefix = 0,
        Buff = 1,
        Armor = 2,
        ArmorSet = 3,
        Accessory = 4,
        Weapon = 5,
        Other = 6
    }

    public sealed class WeaponPrefixInfo
    {
        public readonly int PrefixId;
        public readonly string Name;
        public readonly float DamagePercent;
        public readonly float UseTimePercent;
        public readonly float KnockbackPercent;
        public readonly float ScalePercent;
        public readonly int CritPercent;
        public readonly float ShootSpeedPercent;
        public readonly float ManaPercent;

        public WeaponPrefixInfo(
            int prefixId,
            string name,
            float damagePercent,
            float useTimePercent,
            float knockbackPercent,
            float scalePercent,
            int critPercent,
            float shootSpeedPercent,
            float manaPercent)
        {
            PrefixId = prefixId;
            Name = name ?? string.Empty;
            DamagePercent = damagePercent;
            UseTimePercent = useTimePercent;
            KnockbackPercent = knockbackPercent;
            ScalePercent = scalePercent;
            CritPercent = critPercent;
            ShootSpeedPercent = shootSpeedPercent;
            ManaPercent = manaPercent;
        }

        public bool HasAnyEffect
        {
            get
            {
                return Math.Abs(DamagePercent) > 0.01f ||
                    Math.Abs(UseTimePercent) > 0.01f ||
                    Math.Abs(KnockbackPercent) > 0.01f ||
                    Math.Abs(ScalePercent) > 0.01f ||
                    CritPercent != 0 ||
                    Math.Abs(ShootSpeedPercent) > 0.01f ||
                    Math.Abs(ManaPercent) > 0.01f;
            }
        }
    }

    public sealed class EquipmentItemObservation
    {
        public readonly int Slot;
        public readonly int ItemType;
        public readonly int PrefixId;
        public readonly string Name;
        public readonly string PrefixName;
        public readonly SourceBonusDefinition ProbedBonus;

        public EquipmentItemObservation(int slot, int itemType, int prefixId, string name, string prefixName, SourceBonusDefinition probedBonus = null)
        {
            Slot = slot;
            ItemType = itemType;
            PrefixId = prefixId;
            Name = name ?? string.Empty;
            PrefixName = prefixName ?? string.Empty;
            ProbedBonus = probedBonus;
        }
    }

    public sealed class ActiveBuffObservation
    {
        public readonly int BuffType;
        public readonly int BuffTime;
        public readonly string Name;

        public ActiveBuffObservation(int buffType, int buffTime, string name)
        {
            BuffType = buffType;
            BuffTime = buffTime;
            Name = name ?? string.Empty;
        }
    }

    public sealed class WeaponObservationSnapshot
    {
        public bool HasWeapon;
        public int WeaponType;
        public string WeaponName;
        public int WeaponPrefixId;
        public string WeaponPrefixName;
        public WeaponDamageClass DamageClass;

        public int BaseDamage;
        public int PrefixedDamage;
        public int FinalWeaponDamage;
        public float LiveDamageMultiplier;

        public int BaseUseTime;
        public int PrefixedUseTime;
        public int BaseUseAnimation;
        public int PrefixedUseAnimation;
        public bool UsesMeleeSpeed;
        public bool IsMeleeSwing;
        public bool ScalesWithWhipSpeed;
        public float WeaponAttackSpeedCoefficient;

        // Live player speed multipliers (converted to speed > 1 = faster).
        public float LiveCumulativeSpeedMultiplier;
        public float LiveEffectiveSpeedMultiplier;
        public float LiveWhipSpeedMultiplier;

        public int WeaponBaseCrit;
        public int WeaponPrefixCrit;
        public int LiveTotalCritPercent;

        public int VanillaDps;
        public int PluginDps;
        public float DotCurrentDps;
        public float DotAverageDps;

        // Summon stats
        public int MaxMinions;
        public float UsedMinionSlots;
        public float MinionDamageBonus;
        public float WhipRangeBonus;
        public int SummonTagSlots;
        public string SummonTagSlotSource;
        public float SummonTagDurationMultiplier;
        public float SummonTagDurationSeconds;
        public readonly List<ActiveMinionUsageEntry> ActiveMinions = new List<ActiveMinionUsageEntry>();

        // Environment conditions that affect certain accessories/buffs
        public bool IsNight;
        public bool IsDay;
        public bool IsInWater;
        public float PlayerLuck;
        public bool IsVortexStealth;
        public float ShroomiteStealthFactor;
        public bool UsesArrowAmmo;
        public bool UsesBulletAmmo;
        public bool UsesSpecialistAmmo;
        public float ProbedShroomiteMultiplier;
        public SourceBonusDefinition ProbedArmorSetBonus;
        public string ProbedArmorSetName;

        public readonly List<EquipmentItemObservation> Armor = new List<EquipmentItemObservation>();
        public readonly List<EquipmentItemObservation> Accessories = new List<EquipmentItemObservation>();
        public readonly List<ActiveBuffObservation> Buffs = new List<ActiveBuffObservation>();
    }

    public sealed class StatSourceEntry
    {
        public readonly StatSourceKind Kind;
        public readonly int IconId;
        public readonly bool IsBuffIcon;
        public readonly string DisplayName;
        public readonly int StackCount;
        public readonly float DamageBonus;
        public readonly string DamageLabel;
        public readonly float SpeedBonus;
        public readonly string SpeedLabel;
        public readonly float CritBonus;
        public readonly string CritLabel;
        public readonly bool IsMultiplicative;
        public readonly float MultiplicativeFactor;

        public StatSourceEntry(
            StatSourceKind kind,
            int iconId,
            bool isBuffIcon,
            string displayName,
            int stackCount,
            float damageBonus,
            string damageLabel,
            float speedBonus,
            string speedLabel,
            float critBonus,
            string critLabel,
            bool isMultiplicative = false,
            float multiplicativeFactor = 1f)
        {
            Kind = kind;
            IconId = iconId;
            IsBuffIcon = isBuffIcon;
            DisplayName = displayName ?? string.Empty;
            StackCount = stackCount;
            DamageBonus = damageBonus;
            DamageLabel = damageLabel ?? "伤害";
            SpeedBonus = speedBonus;
            SpeedLabel = speedLabel ?? "攻速";
            CritBonus = critBonus;
            CritLabel = critLabel ?? "暴击";
            IsMultiplicative = isMultiplicative;
            MultiplicativeFactor = multiplicativeFactor;
        }

        public bool HasAnyBonus
        {
            get
            {
                return Math.Abs(DamageBonus) > 0.0005f ||
                    Math.Abs(SpeedBonus) > 0.0005f ||
                    Math.Abs(CritBonus) > 0.05f;
            }
        }
    }

    public sealed class AttackSpeedResult
    {
        public float CumulativeMultiplier;
        public float CumulativeBonusPercent;
        public float WeaponCoefficient;
        public float EffectiveMultiplier;
        public float EffectiveBonusPercent;
        public float RawUseTimeFrames;
        public int RoundedUseTimeFrames;
        public int ActualSwingFrames;
        public bool ShowSwingFrames;
        public bool HasNextThreshold;
        public bool IsAtMinimumFrame;
        public bool SpeedUnaffected;
        public float NextThresholdExtraSpeedPercent;
        public float NextThresholdRawFrames;
        public int NextThresholdRoundedFrames;
        public float AttacksPerSecond;
    }

    public sealed class DamageResult
    {
        public float TotalDamageMultiplier;
        public float DamageBonusPercent;
        public int FinalDamage;
        public int MinDamage;
        public int MaxDamage;
        public int CritChancePercent;
        public int VanillaDps;
        public int PluginDps;
        public float PlayerLuck;
        public float LuckDamageBonusPercent;
        public float LuckExpectedHitDamage;
        public float LuckExpectedCritDamage;
    }

    public sealed class DotResult
    {
        public float CurrentDps;
        public float AverageDps;
    }

    public sealed class MinionSlotSourceEntry
    {
        public readonly int IconId;
        public readonly bool IsBuffIcon;
        public readonly string DisplayName;
        public readonly int SlotsBonus;

        public MinionSlotSourceEntry(int iconId, bool isBuffIcon, string displayName, int slotsBonus)
        {
            IconId = iconId;
            IsBuffIcon = isBuffIcon;
            DisplayName = displayName ?? string.Empty;
            SlotsBonus = slotsBonus;
        }
    }

    public sealed class ActiveMinionUsageEntry
    {
        public readonly int ProjectileType;
        public readonly string DisplayName;
        public readonly int Count;
        public readonly float TotalSlots;
        public readonly float SlotsPerUnit;

        public ActiveMinionUsageEntry(int projectileType, string displayName, int count, float totalSlots, float slotsPerUnit)
        {
            ProjectileType = projectileType;
            DisplayName = displayName ?? string.Empty;
            Count = count;
            TotalSlots = totalSlots;
            SlotsPerUnit = slotsPerUnit;
        }
    }

    public sealed class SummonResult
    {
        public int TagSlots;
        public string TagSlotSource;
        public float TagDurationMultiplier;
        public float TagDurationSeconds;
        public float WhipRangeBonusPercent;
        public float MinionDamageBonusPercent;
        public int MaxMinions;
        public float UsedMinionSlots;
        public readonly List<MinionSlotSourceEntry> SlotSources = new List<MinionSlotSourceEntry>();
        public readonly List<ActiveMinionUsageEntry> ActiveMinions = new List<ActiveMinionUsageEntry>();
    }

    public sealed class WeaponStatsViewModel
    {
        public bool HasWeapon;
        public int WeaponIconType;
        public string WeaponHeaderText;
        public string WeaponPrefixEffectText;
        public WeaponDamageClass DamageClass;

        public AttackSpeedResult AttackSpeed;
        public DamageResult Damage;
        public DotResult Dot;
        public SummonResult Summon;

        public readonly List<StatSourceEntry> Sources = new List<StatSourceEntry>();
        public float TotalNonWeaponDamagePercent;
        public float TotalNonWeaponSpeedPercent;
        public float TotalNonWeaponCritPercent;
    }
}
