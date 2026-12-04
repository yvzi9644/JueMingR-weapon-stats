using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    public enum HoverPreviewKind
    {
        None = 0,
        AccessoryEquip = 1,
        AccessoryUnequip = 2,
        AccessorySameTypeSwap = 3,
        ArmorSwap = 4,
        WeaponSwap = 5
    }

    public sealed class HoverItemObservation
    {
        public int ItemType;
        public int PrefixId;
        public string DisplayName = string.Empty;
        public string PrefixName = string.Empty;

        public bool IsAccessory;
        public int ArmorSlot = -1; // 0=Head, 1=Body, 2=Legs, -1=NotArmor
        public bool IsWeapon;

        public bool IsAlreadyEquipped;
        public int EquippedSlotIndex = -1;

        public int SameTypeEquippedSlot = -1;
        public int SameTypeEquippedPrefixId;
        public string SameTypeEquippedPrefixName = string.Empty;

        public SourceBonusDefinition ProbedBonus;

        public int ReplacedItemType;
        public string ReplacedItemName = string.Empty;
        public int ReplacedItemPrefixId;
        public SourceBonusDefinition ReplacedItemBonus;

        public SourceBonusDefinition CurrentSetBonus;
        public SourceBonusDefinition NewSetBonus;

        // Weapon-specific fields when hovering a weapon
        public WeaponDamageClass WeaponDamageClass;
        public int WeaponPrefixedDamage;
        public int WeaponFinalDamage;
        public float WeaponLiveDamageMultiplier;
        public int WeaponPrefixedUseTime;
        public int WeaponPrefixedUseAnimation;
        public int WeaponLiveTotalCrit;
        public bool WeaponUsesMeleeSpeed;
        public bool WeaponIsMeleeSwing;
        public bool WeaponScalesWithWhipSpeed;
        public float WeaponAttackSpeedCoefficient;
    }

    public sealed class PrefixCompareEntry
    {
        public int PrefixId;
        public string PrefixName = string.Empty;
        public string ShortStat = string.Empty;
        public float DpsDeltaPercent;
        public int FramesBefore;
        public int FramesAfter;
        public bool BreaksFrameThreshold;
        public bool IsCurrentPrefix;
        public bool IsBest;
    }

    public sealed class AccessorySwapCompareEntry
    {
        public int SlotIndex;
        public int EquippedItemType;
        public string EquippedName = string.Empty;
        public string EquippedPrefixName = string.Empty;
        public float DpsDeltaPercent;
        public int MinionSlotDelta;
        public int FramesBefore;
        public int FramesAfter;
        public bool BreaksFrameThreshold;
        public bool IsSameType;
        public float ManaCostDeltaPercent;
        public float DamageTakenDeltaPercent;
    }

    public sealed class HoverDpsPreviewViewModel
    {
        public bool Visible;
        public HoverPreviewKind Kind;
        public int ItemType;
        public string HeaderTitle = string.Empty;
        public string ActionLabel = string.Empty;
        public string CompareTargetLabel = string.Empty;

        public float BaselineDps;
        public float NewDps;
        public float DpsDeltaPercent;
        public float DpsDeltaFlat;

        public int DamageBefore;
        public int DamageAfter;
        public int CritBefore;
        public int CritAfter;
        public int FramesBefore;
        public int FramesAfter;
        public bool SpeedUnaffected;
        public float ApsBefore;
        public float ApsAfter;
        public int MinionSlotDelta;
        public int MinionSlotsBefore;
        public int MinionSlotsAfter;
        public bool MinionSlotsFoldedIntoDps;

        public bool HasManaCostChange;
        public float ManaCostDeltaPercent;
        public int ManaCostBefore;
        public int ManaCostAfter;
        public float ManaPerSecBefore;
        public float ManaPerSecAfter;
        public int MaxManaDelta;

        public bool HasDefenseChange;
        public int DefenseDelta;
        public float EnduranceDeltaPercent;
        public float LifeRegenDeltaPerSec;
        public string BossRefLabel = string.Empty;
        public string BossRefLightLabel = string.Empty;
        public string BossRefHeavyLabel = string.Empty;
        public int BossRefHitDamage;
        public int BossRefHeavyHitDamage;
        public int PlayerMaxLife;
        public int DefenseBefore;
        public int DefenseAfter;
        public float EnduranceBeforePercent;
        public float EnduranceAfterPercent;
        public int DamageTakenBefore;
        public int DamageTakenAfter;
        public int DamageTakenBeforeMax;
        public int DamageTakenAfterMax;
        public int DamageReducedFlat;
        public float DamageTakenDeltaPercent;
        public int HitsToDieBefore;
        public int HitsToDieAfter;
        public int EhpBefore;
        public int EhpAfter;
        public float EhpDeltaPercent;
        public int HeavyDamageTakenBefore;
        public int HeavyDamageTakenAfter;
        public int HeavyDamageTakenBeforeMax;
        public int HeavyDamageTakenAfterMax;
        public float HeavyDamageTakenDeltaPercent;
        public int MedDamageTakenBefore;
        public int MedDamageTakenAfter;
        public int HeavyHitsToDieBefore;
        public int HeavyHitsToDieAfter;
        public int HeavySafeHitsBefore;
        public int HeavySafeHitsAfter;

        public string StatDeltaSummary = string.Empty;
        public bool HasAnyCombatImpact;
        public readonly List<PrefixCompareEntry> PrefixComparisons = new List<PrefixCompareEntry>(3);
        public readonly List<AccessorySwapCompareEntry> EquippedSwapComparisons = new List<AccessorySwapCompareEntry>(7);
    }
}
