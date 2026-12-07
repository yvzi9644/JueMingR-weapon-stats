using System;
using System.Collections.Generic;
using System.Globalization;

namespace JueMingR.Features.WeaponStats
{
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

        public static void SortMembers(List<PartyMemberSnapshot> members)
        {
            if (members == null || members.Count <= 1) return;
            members.Sort(CompareMemberPriority);
        }

        private static int CompareMemberPriority(PartyMemberSnapshot a, PartyMemberSnapshot b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;

            // 1. Boss aggro target first (highest tactical urgency)
            if (a.HasBossAggro != b.HasBossAggro) return a.HasBossAggro ? -1 : 1;

            // 2. Dead / respawning teammates next (critical for avoiding Boss despawn)
            if (a.Dead != b.Dead) return a.Dead ? -1 : 1;
            if (a.Dead && b.Dead)
            {
                int rc = a.RespawnSecondsRemaining.CompareTo(b.RespawnSecondsRemaining);
                if (rc != 0) return rc;
            }

            // 3. Low HP (< 35%) teammates next
            bool aLow = !a.Dead && a.HealthRatio < 0.35f;
            bool bLow = !b.Dead && b.HealthRatio < 0.35f;
            if (aLow != bLow) return aLow ? -1 : 1;

            // 4. Closer teammates first, then player index for deterministic order
            int distCmp = a.DistanceTiles.CompareTo(b.DistanceTiles);
            if (distCmp != 0) return distCmp;
            return a.PlayerIndex.CompareTo(b.PlayerIndex);
        }
    }
}
