using System;
using System.Collections.Generic;
using System.Globalization;

namespace JueMingR.Features.WeaponStats
{
    public enum PartyWeaponClass
    {
        Generic = 0,
        Melee = 1,
        RangedBow = 2,
        RangedGun = 3,
        Magic = 4,
        Summon = 5
    }

    public enum PartyBuffCategory
    {
        None = 0,
        Food = 1,
        Defense = 2,
        Offense = 3,
        Regen = 4
    }

    // Compact value-type snapshot of a player's pre-fight food & potion state (zero GC allocation per tick).
    public struct PartyBuffSnapshot
    {
        // 0 = none, 1 = 小 (WellFed), 2 = 中 (WellFed2), 3 = 大 (WellFed3)
        public byte FoodTier;

        // Defense potions (universal)
        public bool HasIronskin;
        public bool HasEndurance;
        public bool HasLifeforce;

        // Class-aware offense potions
        public PartyWeaponClass WeaponClass;
        public bool HasWrath;
        public bool HasRage;
        public bool HasArchery;
        public bool HasAmmoReservation;
        public bool HasMagicPower;
        public bool HasManaRegen;
        public bool HasSummoning;
        public bool HasWeaponImbue;

        // Recovery potion (universal)
        public bool HasRegeneration;

        public string FoodChipLabel
        {
            get
            {
                switch (FoodTier)
                {
                    case 1: return "食小";
                    case 2: return "食中";
                    case 3: return "食大";
                    default: return "食";
                }
            }
        }

        public string FoodTierLabel
        {
            get
            {
                switch (FoodTier)
                {
                    case 1: return "小（吃得好）";
                    case 2: return "中（很满意）";
                    case 3: return "大（酒足饭饱）";
                    default: return "未食用";
                }
            }
        }

        public int DefenseHaveCount
        {
            get { return (HasIronskin ? 1 : 0) + (HasEndurance ? 1 : 0) + (HasLifeforce ? 1 : 0); }
        }

        public int DefenseTotalCount
        {
            get { return 3; }
        }

        public string OffenseChipLabel
        {
            get
            {
                switch (WeaponClass)
                {
                    case PartyWeaponClass.RangedBow: return "弓";
                    case PartyWeaponClass.Magic: return "魔";
                    case PartyWeaponClass.Summon: return "召";
                    default: return "攻";
                }
            }
        }

        public string WeaponClassDisplayName
        {
            get
            {
                switch (WeaponClass)
                {
                    case PartyWeaponClass.Melee: return "近战";
                    case PartyWeaponClass.RangedBow: return "射手·弓/连弩";
                    case PartyWeaponClass.RangedGun: return "射手·枪/发射器";
                    case PartyWeaponClass.Magic: return "法师";
                    case PartyWeaponClass.Summon: return "召唤";
                    default: return "通用";
                }
            }
        }

        public int OffenseHaveCount
        {
            get
            {
                switch (WeaponClass)
                {
                    case PartyWeaponClass.Melee:
                        return (HasWrath ? 1 : 0) + (HasRage ? 1 : 0) + (HasWeaponImbue ? 1 : 0);
                    case PartyWeaponClass.RangedBow:
                        return (HasArchery ? 1 : 0) + (HasWrath ? 1 : 0) + (HasRage ? 1 : 0);
                    case PartyWeaponClass.RangedGun:
                        return (HasWrath ? 1 : 0) + (HasRage ? 1 : 0) + (HasAmmoReservation ? 1 : 0);
                    case PartyWeaponClass.Magic:
                        return (HasMagicPower ? 1 : 0) + (HasManaRegen ? 1 : 0) + (HasWrath ? 1 : 0) + (HasRage ? 1 : 0);
                    case PartyWeaponClass.Summon:
                        return (HasSummoning ? 1 : 0) + (HasWrath ? 1 : 0) + (HasWeaponImbue ? 1 : 0);
                    default:
                        return (HasWrath ? 1 : 0) + (HasRage ? 1 : 0);
                }
            }
        }

        public int OffenseTotalCount
        {
            get
            {
                switch (WeaponClass)
                {
                    case PartyWeaponClass.Magic: return 4;
                    case PartyWeaponClass.Generic: return 2;
                    default: return 3;
                }
            }
        }
    }

    public sealed class PartyMemberSnapshot
    {
        public int PlayerIndex;
        public string Name;
        public int Team;
        public int Life;
        public int LifeMax;
        public int Mana;
        public int ManaMax;
        public bool Dead;
        public float RespawnSecondsRemaining;
        public float RespawnSecondsTotal;
        public bool IsRespawnEstimated;
        public bool HasBossAggro;
        public bool HasPotionSickness;
        public PartyBuffSnapshot Buffs;
        public float DistanceTiles;
        public string DirectionArrow;
        public bool IsOffScreen;
        public bool CanWormhole;
        public bool IsPreviewSample;

        public float HealthRatio
        {
            get
            {
                if (Dead || LifeMax <= 0) return 0f;
                float r = (float)Life / LifeMax;
                return r < 0f ? 0f : (r > 1f ? 1f : r);
            }
        }

        public float ManaRatio
        {
            get
            {
                if (Dead || ManaMax <= 0) return 0f;
                float r = (float)Mana / ManaMax;
                return r < 0f ? 0f : (r > 1f ? 1f : r);
            }
        }

        public float RespawnProgress
        {
            get
            {
                if (!Dead || RespawnSecondsTotal <= 0.1f) return 0f;
                float p = 1f - (RespawnSecondsRemaining / RespawnSecondsTotal);
                return p < 0f ? 0f : (p > 1f ? 1f : p);
            }
        }
    }

    public sealed class PartyStatusViewModel
    {
        public bool IsMultiplayer;
        public bool IsPreviewMode;
        public bool AnyBossActive;
        public bool LocalHasWormholePotion;
        public int LocalTeam;
        public int AliveCount;
        public int TotalCount;
        public readonly List<PartyMemberSnapshot> Members = new List<PartyMemberSnapshot>(8);
    }

    // Pure multiplayer party state utilities (sorting, respawn timer estimation, directional arrow formatting).
    public static class PartyStatusPlanner
    {
        // Vanilla Terraria 1.4.6.2 respawn duration baseline (in ticks @ 60Hz):
        //   Classic: 10s normal / 20s boss
        //   Expert / Master: 15s normal / 30s boss (FTW/Legendary adds +5s during bosses)
        public static int EstimateRespawnTicks(bool anyBossActive, bool expertMode, bool forTheWorthy)
        {
            int ticks = 600;
            if (anyBossActive)
            {
                ticks += 600;
            }
            if (expertMode)
            {
                ticks = (int)(ticks * 1.5f);
            }
            if (forTheWorthy && anyBossActive)
            {
                ticks += 300;
            }
            return ticks;
        }

        public static string FormatDirectionArrow(float dx, float dy)
        {
            if (dx * dx + dy * dy < 1f) return "·";
            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
            if (angle < 0.0) angle += 360.0;
            int sector = (int)Math.Round(angle / 45.0) % 8;
            switch (sector)
            {
                case 0: return "→";
                case 1: return "↘";
                case 2: return "↓";
                case 3: return "↙";
                case 4: return "←";
                case 5: return "↖";
                case 6: return "↑";
                default: return "↗";
            }
        }

        public static string FormatRespawnText(float secondsRemaining, bool estimated)
        {
            float clamped = secondsRemaining < 0f ? 0f : secondsRemaining;
            string num = clamped.ToString("0.0", CultureInfo.InvariantCulture) + "s";
            return estimated ? ("复活 ~" + num) : ("复活 " + num);
        }

        // Fixed deterministic ordering by PlayerIndex so teammate cards never jump
        // around mid-fight or when clicking the Wormhole Potion teleport button.
        public static void SortMembers(List<PartyMemberSnapshot> members)
        {
            if (members == null || members.Count <= 1) return;
            members.Sort(CompareFixedOrder);
        }

        private static int CompareFixedOrder(PartyMemberSnapshot a, PartyMemberSnapshot b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            return a.PlayerIndex.CompareTo(b.PlayerIndex);
        }
    }
}
