using System;
using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    public enum BossDespawnSeverity
    {
        Safe = 0,
        Caution = 1,
        Danger = 2,
        Despawning = 3
    }

    public sealed class BossPhaseThreshold
    {
        public readonly float HpFraction;
        public readonly string ShortLabel;
        public readonly string PhaseName;

        public BossPhaseThreshold(float hpFraction, string shortLabel, string phaseName)
        {
            HpFraction = hpFraction;
            ShortLabel = shortLabel ?? string.Empty;
            PhaseName = phaseName ?? string.Empty;
        }
    }

    public sealed class BossTacticalProfile
    {
        public readonly int NpcType;
        public readonly string DefaultName;
        public readonly float WarnRangeTiles;
        public readonly float DespawnRangeTiles;
        public readonly bool CanDespawnAtDawn;
        public readonly IReadOnlyList<BossPhaseThreshold> Phases;

        public BossTacticalProfile(
            int npcType,
            string defaultName,
            float warnRangeTiles,
            float despawnRangeTiles,
            bool canDespawnAtDawn,
            IReadOnlyList<BossPhaseThreshold> phases)
        {
            NpcType = npcType;
            DefaultName = defaultName ?? string.Empty;
            WarnRangeTiles = warnRangeTiles;
            DespawnRangeTiles = despawnRangeTiles;
            CanDespawnAtDawn = canDespawnAtDawn;
            Phases = phases ?? new BossPhaseThreshold[0];
        }
    }

    public sealed class BossTacticalEntry
    {
        public int NpcIndex = -1;
        public int NpcType;
        public string DisplayName = string.Empty;
        public int Life;
        public int LifeMax;
        public float HpFraction;
        public string CurrentPhaseLabel = "P1";
        public BossPhaseThreshold NextPhaseThreshold;
        public int HpToNextPhase;
        public float HpFractionToNextPhase;
        public int AggroPlayerIndex = -1;
        public string AggroPlayerName = string.Empty;
        public bool AggroIsLocalPlayer;
        public bool AggroIsValid;
        public bool AggroTargetDead;
        public float DistanceTiles;
        public float WarnRangeTiles;
        public float DespawnRangeTiles;
        public float DespawnRiskRatio;
        public BossDespawnSeverity DespawnSeverity;
        public bool DespawnEncouraged;
        public int TimeLeftTicks;
        public float DirectionX;
        public float DirectionY;
        public bool IsOffscreen;
        public string EnrageWarning = string.Empty;
        public string ExtraPartStatus = string.Empty;
        public IReadOnlyList<BossPhaseThreshold> Phases = new BossPhaseThreshold[0];
    }

    // Pure Terraria 1.4.6.2 active-Boss catalog and tactical evaluator for
    // phase-transition threshold ticks, aggro readout, and despawn distance risk.
    public static class BossTacticalCatalog
    {
        // Verified Terraria.ID.NPCID values
        public const int NpcEyeOfCthulhu = 4;
        public const int NpcEaterHead = 13;
        public const int NpcSkeletronHead = 35;
        public const int NpcKingSlime = 50;
        public const int NpcWallOfFlesh = 113;
        public const int NpcRetinazer = 125;
        public const int NpcSpazmatism = 126;
        public const int NpcSkeletronPrime = 127;
        public const int NpcTheDestroyer = 134;
        public const int NpcQueenBee = 222;
        public const int NpcGolemBody = 245;
        public const int NpcGolemHead = 246;
        public const int NpcPlantera = 262;
        public const int NpcBrainOfCthulhu = 266;
        public const int NpcMourningWood = 325;
        public const int NpcPumpking = 327;
        public const int NpcEverscream = 344;
        public const int NpcIceQueen = 345;
        public const int NpcSantaNk1 = 346;
        public const int NpcDukeFishron = 370;
        public const int NpcMartianSaucerCore = 395;
        public const int NpcMoonLordHead = 396;
        public const int NpcMoonLordHand = 397;
        public const int NpcMoonLordCore = 398;
        public const int NpcCultistBoss = 439;
        public const int NpcPirateShip = 491;
        public const int NpcBetsy = 551;
        public const int NpcEmpressOfLight = 636;
        public const int NpcQueenSlime = 657;
        public const int NpcDeerclops = 668;

        // Terraria 1.4.6.2 default NPC.activeRangeX = 1920 * 2.1 = 4032px (~252 tiles),
        // NPC.activeRangeY = 1200 * 2.1 = 2520px (~157.5 tiles).
        public const float DefaultWarnTiles = 150f;
        public const float DefaultDespawnTiles = 225f;

        private static readonly BossPhaseThreshold[] EmptyPhases = new BossPhaseThreshold[0];

        private static readonly BossPhaseThreshold[] EoCClassicPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 冲刺")
        };

        private static readonly BossPhaseThreshold[] EoCExpertPhases = new[]
        {
            new BossPhaseThreshold(0.65f, "65%", "P2 冲刺"),
            new BossPhaseThreshold(0.40f, "40%", "P2+ 高频连冲"),
            new BossPhaseThreshold(0.15f, "15%", "终局狂冲")
        };

        private static readonly BossPhaseThreshold[] KingSlimePhases = new[]
        {
            new BossPhaseThreshold(0.66f, "66%", "加速跳跃"),
            new BossPhaseThreshold(0.33f, "33%", "高频小体型")
        };

        private static readonly BossPhaseThreshold[] BrainExpertPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "幻象增强"),
            new BossPhaseThreshold(0.25f, "25%", "高频瞬移")
        };

        private static readonly BossPhaseThreshold[] QueenBeeClassicPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "加速冲刺"),
            new BossPhaseThreshold(0.25f, "25%", "高频冲刺")
        };

        private static readonly BossPhaseThreshold[] QueenBeeExpertPhases = new[]
        {
            new BossPhaseThreshold(0.75f, "75%", "提速1档"),
            new BossPhaseThreshold(0.50f, "50%", "提速2档"),
            new BossPhaseThreshold(0.25f, "25%", "高速冲刺"),
            new BossPhaseThreshold(0.10f, "10%", "极限狂冲")
        };

        private static readonly BossPhaseThreshold[] DeerclopsPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 冰刺/暗影手")
        };

        private static readonly BossPhaseThreshold[] WallOfFleshPhases = new[]
        {
            new BossPhaseThreshold(0.75f, "75%", "提速1档"),
            new BossPhaseThreshold(0.50f, "50%", "提速2档"),
            new BossPhaseThreshold(0.25f, "25%", "高速激光")
        };

        private static readonly BossPhaseThreshold[] QueenSlimePhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 展翅飞行")
        };

        private static readonly BossPhaseThreshold[] TwinsPhases = new[]
        {
            new BossPhaseThreshold(0.40f, "40%", "P2 狂暴形态")
        };

        private static readonly BossPhaseThreshold[] DestroyerPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "高频激光")
        };

        private static readonly BossPhaseThreshold[] PlanteraPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 触手狂咬")
        };

        private static readonly BossPhaseThreshold[] DukeClassicPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 龙卷三连冲")
        };

        private static readonly BossPhaseThreshold[] DukeExpertPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 龙卷三连冲"),
            new BossPhaseThreshold(0.15f, "15%", "P3 隐身1-2-3连冲")
        };

        private static readonly BossPhaseThreshold[] EmpressPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 强化弹幕循环")
        };

        private static readonly BossPhaseThreshold[] CultistPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 高频分身")
        };

        private static readonly BossPhaseThreshold[] BetsyPhases = new[]
        {
            new BossPhaseThreshold(0.50f, "50%", "P2 高频火球")
        };

        public static BossTacticalProfile GetProfile(int npcType, bool isExpertOrMaster)
        {
            switch (npcType)
            {
                case NpcKingSlime:
                    return new BossTacticalProfile(npcType, "史莱姆王", 160f, 240f, false, KingSlimePhases);
                case NpcEyeOfCthulhu:
                    return new BossTacticalProfile(npcType, "克苏鲁之眼", 145f, 210f, true, isExpertOrMaster ? EoCExpertPhases : EoCClassicPhases);
                case NpcEaterHead:
                    return new BossTacticalProfile(npcType, "世界吞噬怪", 130f, 195f, false, EmptyPhases);
                case NpcBrainOfCthulhu:
                    return new BossTacticalProfile(npcType, "克苏鲁之脑", 145f, 210f, false, isExpertOrMaster ? BrainExpertPhases : EmptyPhases);
                case NpcQueenBee:
                    return new BossTacticalProfile(npcType, "蜂王", 150f, 220f, false, isExpertOrMaster ? QueenBeeExpertPhases : QueenBeeClassicPhases);
                case NpcSkeletronHead:
                    return new BossTacticalProfile(npcType, "骷髅王", 150f, 220f, true, EmptyPhases);
                case NpcDeerclops:
                    return new BossTacticalProfile(npcType, "鹿角怪", 140f, 210f, false, DeerclopsPhases);
                case NpcWallOfFlesh:
                    return new BossTacticalProfile(npcType, "血肉墙", 135f, 187f, false, WallOfFleshPhases);
                case NpcQueenSlime:
                    return new BossTacticalProfile(npcType, "史莱姆皇后", 160f, 235f, false, QueenSlimePhases);
                case NpcRetinazer:
                    return new BossTacticalProfile(npcType, "激光眼", 160f, 235f, true, TwinsPhases);
                case NpcSpazmatism:
                    return new BossTacticalProfile(npcType, "魔焰眼", 160f, 235f, true, TwinsPhases);
                case NpcTheDestroyer:
                    return new BossTacticalProfile(npcType, "毁灭者", 170f, 250f, true, DestroyerPhases);
                case NpcSkeletronPrime:
                    return new BossTacticalProfile(npcType, "机械骷髅王", 165f, 240f, true, EmptyPhases);
                case NpcPlantera:
                    return new BossTacticalProfile(npcType, "世纪之花", 140f, 200f, false, PlanteraPhases);
                case NpcGolemBody:
                case NpcGolemHead:
                    return new BossTacticalProfile(npcType, "石巨人", 145f, 210f, false, EmptyPhases);
                case NpcDukeFishron:
                    return new BossTacticalProfile(npcType, "猪龙鱼公爵", 185f, 275f, false, isExpertOrMaster ? DukeExpertPhases : DukeClassicPhases);
                case NpcEmpressOfLight:
                    return new BossTacticalProfile(npcType, "光之女皇", 185f, 275f, false, EmpressPhases);
                case NpcCultistBoss:
                    return new BossTacticalProfile(npcType, "拜月教邪教徒", 165f, 240f, false, CultistPhases);
                case NpcMoonLordCore:
                    return new BossTacticalProfile(npcType, "月亮领主", 200f, 281f, false, EmptyPhases);
                case NpcBetsy:
                    return new BossTacticalProfile(npcType, "双足翼龙", 175f, 255f, false, BetsyPhases);
                case NpcMourningWood:
                case NpcPumpking:
                case NpcEverscream:
                case NpcSantaNk1:
                case NpcIceQueen:
                case NpcMartianSaucerCore:
                case NpcPirateShip:
                    return new BossTacticalProfile(npcType, string.Empty, 160f, 235f, false, EmptyPhases);
                default:
                    return new BossTacticalProfile(npcType, string.Empty, DefaultWarnTiles, DefaultDespawnTiles, false, EmptyPhases);
            }
        }

        public static void EvaluatePhaseAndDespawn(
            BossTacticalEntry entry,
            BossTacticalProfile profile,
            int life,
            int lifeMax,
            float distanceTiles,
            bool despawnEncouraged,
            int timeLeftTicks,
            string customPhaseOverride = null)
        {
            if (entry == null || profile == null) return;

            int safeMax = lifeMax > 0 ? lifeMax : 1;
            int safeLife = life < 0 ? 0 : (life > safeMax ? safeMax : life);
            float frac = (float)safeLife / safeMax;

            entry.Life = safeLife;
            entry.LifeMax = safeMax;
            entry.HpFraction = frac;
            entry.Phases = profile.Phases;
            entry.WarnRangeTiles = profile.WarnRangeTiles;
            entry.DespawnRangeTiles = profile.DespawnRangeTiles;
            entry.DistanceTiles = distanceTiles < 0f ? 0f : distanceTiles;
            entry.DespawnEncouraged = despawnEncouraged;
            entry.TimeLeftTicks = timeLeftTicks;

            // Phase thresholds are ordered descending (e.g. 0.65, 0.40, 0.15)
            BossPhaseThreshold latestPassed = null;
            BossPhaseThreshold nextUpcoming = null;
            for (int i = 0; i < profile.Phases.Count; i++)
            {
                BossPhaseThreshold t = profile.Phases[i];
                if (frac <= t.HpFraction + 0.0005f)
                {
                    latestPassed = t;
                }
                else
                {
                    nextUpcoming = t;
                    break;
                }
            }

            if (!string.IsNullOrEmpty(customPhaseOverride))
            {
                entry.CurrentPhaseLabel = customPhaseOverride;
            }
            else if (latestPassed != null)
            {
                entry.CurrentPhaseLabel = latestPassed.PhaseName;
            }
            else
            {
                entry.CurrentPhaseLabel = "P1";
            }

            entry.NextPhaseThreshold = nextUpcoming;
            if (nextUpcoming != null)
            {
                double cleanThreshold = Math.Round((double)nextUpcoming.HpFraction, 4);
                float diffFrac = Math.Max(0f, frac - (float)cleanThreshold);
                entry.HpFractionToNextPhase = diffFrac;
                int thresholdHp = (int)Math.Ceiling(safeMax * cleanThreshold);
                entry.HpToNextPhase = Math.Max(0, safeLife - thresholdHp);
            }
            else
            {
                entry.HpFractionToNextPhase = 0f;
                entry.HpToNextPhase = 0;
            }

            float despawnRef = profile.DespawnRangeTiles > 1f ? profile.DespawnRangeTiles : DefaultDespawnTiles;
            float warnRef = profile.WarnRangeTiles > 1f ? profile.WarnRangeTiles : DefaultWarnTiles;
            float risk = entry.DistanceTiles / despawnRef;
            entry.DespawnRiskRatio = risk < 0f ? 0f : risk;

            if (despawnEncouraged || (timeLeftTicks > 0 && timeLeftTicks < 180) || risk >= 0.98f)
            {
                entry.DespawnSeverity = BossDespawnSeverity.Despawning;
            }
            else if (risk >= 0.85f || (!entry.AggroIsValid && entry.DistanceTiles >= warnRef * 0.75f))
            {
                entry.DespawnSeverity = BossDespawnSeverity.Danger;
            }
            else if (entry.DistanceTiles >= warnRef || risk >= 0.68f)
            {
                entry.DespawnSeverity = BossDespawnSeverity.Caution;
            }
            else
            {
                entry.DespawnSeverity = BossDespawnSeverity.Safe;
            }
        }
    }
}
