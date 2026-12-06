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
        public int StatMana;
        public int StatManaMax;
        public float ManaRegenPerSecond;
        public float ManaCostMultiplier = 1f;
        public int WeaponBaseMana;
        public int WeaponLiveManaCost;
        public int PlayerMaxLife = 100;
        public int PlayerDefense;
        public float PlayerEndurance;
        public float PlayerLifeRegenPerSecond;
        public float DefenseEffectiveness = 0.5f;
        public int BossRefPresetId = 1;
        public int BossRefPresetCount = 18;
        public string BossRefStageTag = "肉前";
        public int BossRefHitDamage = 100;
        public int BossRefMedHitDamage = 120;
        public int BossRefHeavyHitDamage = 150;
        public string BossRefLabel = "经典·Boss";
        public string BossRefShortName = "Boss";
        public string BossRefDisplayName = "自动 · 血肉墙";
        public string BossRefLightLabel = "弹幕";
        public string BossRefMedLabel = "接触";
        public string BossRefHeavyLabel = "重击";
        public bool BossRefIsAuto = true;
        public bool BossRefIsLiveBoss;
        public bool IsMasterMode;
        public bool IsExpertMode;
        public bool IsWorldFtw;
        public bool IsWorldLegendary;
        public bool BossRefFtwActive;
        public string BossRefFtwSummary = "";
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
        public float NextThresholdDpsGainPercent;
        public bool HasCurrentThresholdFloor;
        public float CurrentThresholdMinSpeedPercent;
        public float CurrentThresholdOverflowSpeedPercent;
        public int OverflowViolentEquivalents;
        public int EquippedViolentCount;
        public float AttacksPerSecond;
    }

    public enum MissingBannerAvailability
    {
        None = 0,
        Claimable = 1,
        InBag = 2
    }

    public sealed class MissingBannerEntry
    {
        public readonly int BannerId;
        public readonly string MobName;
        public readonly int PriorityCount;
        public readonly MissingBannerAvailability Availability;

        public MissingBannerEntry(
            int bannerId,
            string mobName,
            int priorityCount,
            MissingBannerAvailability availability)
        {
            BannerId = bannerId;
            MobName = mobName ?? string.Empty;
            PriorityCount = priorityCount < 0 ? 0 : priorityCount;
            Availability = availability;
        }
    }

    public sealed class MissingBannerSummary
    {
        public int ActiveBannerCount;
        public bool HasUrgentOwnedOrClaimable;
        public readonly List<MissingBannerEntry> Entries = new List<MissingBannerEntry>();
    }

    public struct SpawnZoneDimensions
    {
        public int SafeWidth;
        public int SafeHeight;
        public int SpawnWidth;
        public int SpawnHeight;
        public int BaseSafeHalfX;
        public int BaseSafeHalfY;
        public int SpawnHalfX;
        public int SpawnHalfY;
        public bool IsScopeExpanded;
        public bool IsDualDungeonHalved;
        public string ExpansionTag;
    }

    public struct SpawnZoneTileBounds
    {
        public int OriginX;
        public int OriginY;
        public int SpawnLeft;
        public int SpawnTop;
        public int SpawnWidth;
        public int SpawnHeight;
        public int SafeLeft;
        public int SafeTop;
        public int SafeWidth;
        public int SafeHeight;
        public SpawnZoneDimensions Dimensions;
    }

    public sealed class BossAttackDamageRow
    {
        public string Name;
        public string Category;
        public int RawDamage;
        public int DamageTakenMin;
        public int DamageTaken;
        public int DamageTakenMax;
        public float MitigationPercent;
        public int HitsToDie;
        public int SafeHitsToDie;
        public bool IsOneShot;
        public bool IsInstantKill;
        public bool IsUnavailableInDifficulty;
        public bool FtwDamageBoost;
        public bool FtwMechanicChanged;
        public string FtwTag;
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
        public int StatMana;
        public int StatManaMax;
        public float ManaRegenPerSecond;
        public float ManaCostPercent;
        public int PlayerMaxLife;
        public int PlayerDefense;
        public float PlayerEndurancePercent;
        public float PlayerLifeRegenPerSecond;
        public float DefenseEffectiveness;
        public int BossRefPresetId;
        public int BossRefPresetCount;
        public string BossRefStageTag;
        public string BossRefLabel;
        public string BossRefShortName;
        public string BossRefDisplayName;
        public string BossRefLightLabel;
        public string BossRefMedLabel;
        public string BossRefHeavyLabel;
        public bool BossRefIsAuto;
        public bool BossRefIsLiveBoss;
        public bool IsWorldFtw;
        public bool IsWorldLegendary;
        public bool BossRefFtwActive;
        public string BossRefFtwSummary;
        public BossAttackDamageRow[] BossAttackRows;
        public int BossRefHitDamage;
        public int BossRefMedHitDamage;
        public int BossRefHeavyHitDamage;
        public int CurrentBossDamageTaken;
        public int CurrentBossDamageTakenMax;
        public float CurrentBossMitigationPercent;
        public int CurrentHitsToDie;
        public int CurrentSafeHitsToDie;
        public int CurrentEhp;
        public int CurrentBossMedTaken;
        public int CurrentBossMedTakenMax;
        public float CurrentBossMedMitigationPercent;
        public int CurrentMedHitsToDie;
        public int CurrentMedSafeHitsToDie;
        public int CurrentMedEhp;
        public int CurrentBossHeavyTaken;
        public int CurrentBossHeavyTakenMax;
        public float CurrentBossHeavyMitigationPercent;
        public int CurrentHeavyHitsToDie;
        public int CurrentHeavySafeHitsToDie;
        public int CurrentHeavyEhp;
    }

    public sealed class DefenseSourceEntry
    {
        public readonly StatSourceKind Kind;
        public readonly int IconId;
        public readonly bool IsBuffIcon;
        public readonly string DisplayName;
        public readonly int StackCount;
        public readonly int DefenseBonus;
        public readonly float EnduranceBonusPercent;
        public readonly float LifeRegenBonusPerSec;

        public DefenseSourceEntry(
            StatSourceKind kind,
            int iconId,
            bool isBuffIcon,
            string displayName,
            int stackCount,
            int defenseBonus,
            float enduranceBonusPercent,
            float lifeRegenBonusPerSec)
        {
            Kind = kind;
            IconId = iconId;
            IsBuffIcon = isBuffIcon;
            DisplayName = displayName ?? string.Empty;
            StackCount = stackCount;
            DefenseBonus = defenseBonus;
            EnduranceBonusPercent = enduranceBonusPercent;
            LifeRegenBonusPerSec = lifeRegenBonusPerSec;
        }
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
        public readonly List<DefenseSourceEntry> DefenseSources = new List<DefenseSourceEntry>();
        public float TotalNonWeaponDamagePercent;
        public float TotalNonWeaponSpeedPercent;
        public float TotalNonWeaponCritPercent;
    }
}
