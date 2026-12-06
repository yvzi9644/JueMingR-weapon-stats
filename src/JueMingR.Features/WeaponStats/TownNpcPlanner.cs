using System;
using System.Collections.Generic;
using System.Globalization;

namespace JueMingR.Features.WeaponStats
{
    public enum TownNpcArrivalStatus
    {
        ReadyWaitingHouse = 0,
        ActionableNow = 1,
        ProgressionLocked = 2
    }

    public sealed class TownNpcWorldSnapshot
    {
        public readonly HashSet<int> PresentNpcTypes = new HashSet<int>();
        public readonly HashSet<int> VanillaCanSpawnTypes = new HashSet<int>();

        public int AliveStandardTownNpcCount;
        public bool HardMode;
        public bool IsChristmas;
        public float BestiaryCompletionPercent; // 0..100

        public bool DownedBoss1;       // Eye of Cthulhu
        public bool DownedBoss2;       // Eater of Worlds / Brain of Cthulhu
        public bool DownedBoss3;       // Skeletron
        public bool DownedQueenBee;
        public bool DownedGoblins;
        public bool DownedPirates;
        public bool DownedFrost;
        public bool DownedMechBossAny;
        public bool DownedPlantBoss;

        public bool SavedGoblin;
        public bool SavedMechanic;
        public bool SavedWizard;
        public bool SavedStylist;
        public bool SavedAngler;
        public bool SavedBartender;
        public bool SavedGolfer;
        public bool SavedTaxCollector;

        public bool UnlockedMerchant;
        public bool UnlockedNurse;
        public bool UnlockedDemolitionist;
        public bool UnlockedArmsDealer;
        public bool UnlockedDyeTrader;
        public bool UnlockedPartyGirl;
        public bool UnlockedTruffle;
        public bool UnlockedPrincess;

        public long PlayerCoinsCopper;
        public int PlayerMaxLife;
        public bool PlayerHasExplosive;
        public bool PlayerHasGunOrBullet;
        public bool PlayerHasDyeItem;
    }

    public sealed class TownNpcGapEntry
    {
        public int NpcType;
        public string Name = string.Empty;
        public TownNpcArrivalStatus Status;
        public string Hint = string.Empty;
        public int Priority;
    }

    public sealed class TownNpcChecklistSummary
    {
        public int PresentCount;
        public int TotalStandardCount;
        public readonly List<TownNpcGapEntry> ReadyEntries = new List<TownNpcGapEntry>(8);
        public readonly List<TownNpcGapEntry> ActionableEntries = new List<TownNpcGapEntry>(16);
        public readonly List<TownNpcGapEntry> LockedEntries = new List<TownNpcGapEntry>(16);
    }

    public sealed class NpcMoveNeighborImpact
    {
        public string NpcName = string.Empty;
        public int OldPricePercent;
        public int NewPricePercent;
        public bool OldCanSellPylon;
        public bool NewCanSellPylon;
        public bool BecameOvercrowded;

        public int DeltaPercent
        {
            get { return NewPricePercent - OldPricePercent; }
        }
    }

    public sealed class NpcMovePreviewResult
    {
        public bool Valid;
        public bool FromHousingDrag;
        public int NpcIndex = -1;
        public int NpcType;
        public string NpcName = string.Empty;
        public int CurrentPricePercent = 100;
        public int PreviewPricePercent = 100;
        public int DeltaPercent;
        public bool CurrentCanSellPylon;
        public bool PreviewCanSellPylon;
        public int PreviewNeighbors25;
        public int PreviewFarNeighbors120;
        public bool PreviewOvercrowded;
        public bool IsEvilBlocked;
        public int TargetTileX;
        public int TargetTileY;
        public string BiomeLabel = string.Empty;
        public string VerdictLabel = string.Empty;
        public readonly List<NpcMoveNeighborImpact> NeighborImpacts = new List<NpcMoveNeighborImpact>(4);
    }

    public sealed class NpcRoomCandidate
    {
        public int NpcIndex = -1;
        public int NpcType;
        public string NpcName = string.Empty;
        public int CurrentPricePercent = 100;
        public int PreviewPricePercent = 100;
        public int DeltaPercent;
        public bool PreviewCanSellPylon;
        public bool PreviewOvercrowded;
    }

    // Pure Terraria 1.4.6.2 Town NPC arrival checklist and pre-move happiness verdict evaluator.
    public static class TownNpcPlanner
    {
        // Vanilla Terraria 1.4.6.2 Town NPC IDs (verified against Terraria.ID.NPCID)
        public const int NpcGuide = 22;
        public const int NpcMerchant = 17;
        public const int NpcNurse = 18;
        public const int NpcDemolitionist = 38;
        public const int NpcDyeTrader = 207;
        public const int NpcAngler = 369;
        public const int NpcZoologist = 633;
        public const int NpcDryad = 20;
        public const int NpcPainter = 227;
        public const int NpcGolfer = 588;
        public const int NpcArmsDealer = 19;
        public const int NpcTavernkeep = 550;
        public const int NpcStylist = 353;
        public const int NpcGoblinTinkerer = 107;
        public const int NpcWitchDoctor = 228;
        public const int NpcClothier = 54;
        public const int NpcMechanic = 124;
        public const int NpcPartyGirl = 208;
        public const int NpcWizard = 108;
        public const int NpcTaxCollector = 441;
        public const int NpcTruffle = 160;
        public const int NpcPirate = 229;
        public const int NpcSteampunker = 178;
        public const int NpcCyborg = 209;
        public const int NpcSantaClaus = 142;
        public const int NpcPrincess = 663;

        // 24 non-Princess, non-Santa standard Town NPCs required for Princess arrival.
        private static readonly int[] PrincessRequiredNpcTypes = new[]
        {
            NpcGuide, NpcMerchant, NpcNurse, NpcDemolitionist, NpcDyeTrader, NpcAngler,
            NpcZoologist, NpcDryad, NpcPainter, NpcGolfer, NpcArmsDealer, NpcTavernkeep,
            NpcStylist, NpcGoblinTinkerer, NpcWitchDoctor, NpcClothier, NpcMechanic,
            NpcPartyGirl, NpcWizard, NpcTaxCollector, NpcTruffle, NpcPirate,
            NpcSteampunker, NpcCyborg
        };

        public static bool IsStandardTownNpcType(int npcType)
        {
            if (npcType == NpcPrincess || npcType == NpcSantaClaus) return true;
            for (int i = 0; i < PrincessRequiredNpcTypes.Length; i++)
            {
                if (PrincessRequiredNpcTypes[i] == npcType) return true;
            }
            return false;
        }

        public static TownNpcChecklistSummary EvaluateArrivalChecklist(TownNpcWorldSnapshot s)
        {
            var summary = new TownNpcChecklistSummary();
            if (s == null) return summary;

            bool includeSanta = s.IsChristmas || s.PresentNpcTypes.Contains(NpcSantaClaus);
            summary.TotalStandardCount = includeSanta ? 26 : 25;

            int presentStandard = 0;
            int missingBeforePrincess = 0;
            for (int i = 0; i < PrincessRequiredNpcTypes.Length; i++)
            {
                if (s.PresentNpcTypes.Contains(PrincessRequiredNpcTypes[i])) presentStandard++;
                else missingBeforePrincess++;
            }
            if (s.PresentNpcTypes.Contains(NpcPrincess)) presentStandard++;
            if (includeSanta && s.PresentNpcTypes.Contains(NpcSantaClaus)) presentStandard++;
            summary.PresentCount = presentStandard;

            bool hasMerchant = s.PresentNpcTypes.Contains(NpcMerchant);
            bool anyEarlyBoss = s.DownedBoss1 || s.DownedBoss2 || s.DownedBoss3;

            EvaluateOne(summary, s, NpcGuide, "向导", 1, true, true, "缺空房", null);

            EvaluateOne(
                summary, s, NpcMerchant, "商人", 2,
                s.UnlockedMerchant || s.PlayerCoinsCopper >= 5000,
                true,
                "缺空房",
                "背包需≥50银");

            EvaluateOne(
                summary, s, NpcNurse, "护士", 3,
                s.UnlockedNurse || (hasMerchant && s.PlayerMaxLife > 100),
                true,
                "缺空房",
                !hasMerchant ? "需商人入住且生命>100" : "使用生命水晶(>100血)");

            EvaluateOne(
                summary, s, NpcDemolitionist, "爆破专家", 4,
                s.UnlockedDemolitionist || (hasMerchant && s.PlayerHasExplosive),
                true,
                "缺空房",
                !hasMerchant ? "需商人入住且带炸药" : "背包带炸弹/手榴弹");

            EvaluateOne(
                summary, s, NpcArmsDealer, "军火商", 5,
                s.UnlockedArmsDealer || s.PlayerHasGunOrBullet,
                true,
                "缺空房",
                "背包带枪或子弹");

            EvaluateOne(
                summary, s, NpcDyeTrader, "染料商", 6,
                s.UnlockedDyeTrader || (s.PlayerHasDyeItem && (anyEarlyBoss || s.AliveStandardTownNpcCount >= 4)),
                true,
                "缺空房",
                s.PlayerHasDyeItem ? "再入住NPC或击败前期Boss" : "背包带染料/奇异植物");

            EvaluateOne(
                summary, s, NpcDryad, "树妖", 7,
                anyEarlyBoss,
                false,
                "缺空房",
                "击败克眼/世吞/克脑/骷髅王");

            EvaluateOne(
                summary, s, NpcZoologist, "动物学家", 8,
                s.BestiaryCompletionPercent >= 10f,
                true,
                "缺空房",
                "图鉴达10% (当前" + s.BestiaryCompletionPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%)");

            EvaluateOne(
                summary, s, NpcPainter, "油漆工", 9,
                s.AliveStandardTownNpcCount >= 8,
                true,
                "缺空房",
                "已有" + s.AliveStandardTownNpcCount.ToString(CultureInfo.InvariantCulture) + "/8位城镇NPC");

            EvaluateOne(
                summary, s, NpcAngler, "渔夫", 10,
                s.SavedAngler,
                true,
                "缺空房",
                "前往海边唤醒");

            EvaluateOne(
                summary, s, NpcGolfer, "高尔夫球手", 11,
                s.SavedGolfer,
                true,
                "缺空房",
                "地下沙漠解救");

            EvaluateOne(
                summary, s, NpcStylist, "发型师", 12,
                s.SavedStylist,
                true,
                "缺空房",
                "蜘蛛洞解救");

            EvaluateOne(
                summary, s, NpcGoblinTinkerer, "哥布林工匠", 13,
                s.SavedGoblin,
                s.DownedGoblins,
                "缺空房",
                s.DownedGoblins ? "地下/洞穴解救" : "击退哥布林入侵后地下解救");

            EvaluateOne(
                summary, s, NpcTavernkeep, "酒馆老板", 14,
                s.SavedBartender,
                s.DownedBoss2,
                "缺空房",
                s.DownedBoss2 ? "野外寻找唤醒" : "击败世吞/克脑后野外唤醒");

            EvaluateOne(
                summary, s, NpcWitchDoctor, "巫医", 15,
                s.DownedQueenBee,
                false,
                "缺空房",
                "击败蜂王");

            EvaluateOne(
                summary, s, NpcClothier, "服装商", 16,
                s.DownedBoss3,
                false,
                "缺空房",
                "击败骷髅王");

            EvaluateOne(
                summary, s, NpcMechanic, "机械师", 17,
                s.SavedMechanic,
                s.DownedBoss3,
                "缺空房",
                s.DownedBoss3 ? "地牢内解救" : "击败骷髅王后地牢解救");

            EvaluateOne(
                summary, s, NpcPartyGirl, "派对女孩", 18,
                s.UnlockedPartyGirl || s.AliveStandardTownNpcCount >= 14,
                true,
                "缺空房(低概率刷新)",
                "已有" + s.AliveStandardTownNpcCount.ToString(CultureInfo.InvariantCulture) + "/14位城镇NPC");

            // Hardmode NPCs
            EvaluateOne(
                summary, s, NpcWizard, "巫师", 19,
                s.SavedWizard,
                s.HardMode,
                "缺空房",
                s.HardMode ? "洞穴层解救" : "进入困难模式后洞穴解救");

            EvaluateOne(
                summary, s, NpcTaxCollector, "税收官", 20,
                s.SavedTaxCollector,
                s.HardMode,
                "缺空房",
                s.HardMode ? "地狱用净化粉转化痛苦亡魂" : "困难模式地狱净化痛苦亡魂");

            EvaluateOne(
                summary, s, NpcTruffle, "松露人", 21,
                s.UnlockedTruffle || s.VanillaCanSpawnTypes.Contains(NpcTruffle),
                s.HardMode,
                "缺地表发光蘑菇空房",
                s.HardMode ? "建造地表发光蘑菇群系空房" : "困难模式地表蘑菇房");

            EvaluateOne(
                summary, s, NpcPirate, "海盗", 22,
                s.DownedPirates,
                false,
                "缺空房",
                s.HardMode ? "击退海盗入侵" : "困难模式击退海盗入侵");

            EvaluateOne(
                summary, s, NpcSteampunker, "蒸汽朋克人", 23,
                s.DownedMechBossAny,
                false,
                "缺空房",
                "击败任意机械Boss");

            EvaluateOne(
                summary, s, NpcCyborg, "机器侠", 24,
                s.DownedPlantBoss,
                false,
                "缺空房",
                "击败世纪之花");

            if (includeSanta)
            {
                EvaluateOne(
                    summary, s, NpcSantaClaus, "圣诞老人", 25,
                    s.DownedFrost && s.IsChristmas,
                    false,
                    "缺空房",
                    "圣诞期间击退雪人军团");
            }

            EvaluateOne(
                summary, s, NpcPrincess, "公主", 26,
                s.UnlockedPrincess || missingBeforePrincess == 0,
                missingBeforePrincess <= 3 && s.HardMode,
                "缺空房",
                "还差其余" + missingBeforePrincess.ToString(CultureInfo.InvariantCulture) + "位城镇NPC全员入住");

            return summary;
        }

        private static void EvaluateOne(
            TownNpcChecklistSummary summary,
            TownNpcWorldSnapshot snapshot,
            int npcType,
            string name,
            int priority,
            bool conditionMet,
            bool actionableNow,
            string readyHint,
            string missingHint)
        {
            if (snapshot.PresentNpcTypes.Contains(npcType)) return;

            bool ready = conditionMet || snapshot.VanillaCanSpawnTypes.Contains(npcType);
            if (ready)
            {
                summary.ReadyEntries.Add(new TownNpcGapEntry
                {
                    NpcType = npcType,
                    Name = name,
                    Status = TownNpcArrivalStatus.ReadyWaitingHouse,
                    Hint = readyHint ?? "缺空房",
                    Priority = priority
                });
                return;
            }

            var entry = new TownNpcGapEntry
            {
                NpcType = npcType,
                Name = name,
                Status = actionableNow ? TownNpcArrivalStatus.ActionableNow : TownNpcArrivalStatus.ProgressionLocked,
                Hint = missingHint ?? "未满足条件",
                Priority = priority
            };

            if (actionableNow) summary.ActionableEntries.Add(entry);
            else summary.LockedEntries.Add(entry);
        }

        public static string BuildMovePreviewVerdict(
            int currentPricePercent,
            int previewPricePercent,
            bool currentCanSellPylon,
            bool previewCanSellPylon,
            bool previewOvercrowded,
            bool isEvilBlocked)
        {
            if (isEvilBlocked) return "邪恶群系(不可入住/极差)";
            if (previewCanSellPylon && !currentCanSellPylon) return "★解锁晶塔!";
            if (previewCanSellPylon) return "★可售晶塔";
            if (currentCanSellPylon && !previewCanSellPylon) return "⚠失去晶塔资格";
            if (previewOvercrowded) return "⚠拥挤涨价";
            int delta = previewPricePercent - currentPricePercent;
            if (delta <= -5) return "大幅更开心";
            if (delta < 0) return "更开心";
            if (delta == 0) return "快乐度持平";
            if (delta >= 5) return "明显变差";
            return "略微变差";
        }

        public static List<NpcRoomCandidate> RankRoomCandidates(IReadOnlyList<NpcRoomCandidate> rawCandidates, int maxCount)
        {
            var list = new List<NpcRoomCandidate>();
            if (rawCandidates == null || rawCandidates.Count == 0 || maxCount <= 0) return list;

            for (int i = 0; i < rawCandidates.Count; i++)
            {
                if (rawCandidates[i] != null) list.Add(rawCandidates[i]);
            }

            list.Sort((a, b) =>
            {
                int pylonCmp = b.PreviewCanSellPylon.CompareTo(a.PreviewCanSellPylon);
                if (pylonCmp != 0) return pylonCmp;
                int priceCmp = a.PreviewPricePercent.CompareTo(b.PreviewPricePercent);
                if (priceCmp != 0) return priceCmp;
                int deltaCmp = a.DeltaPercent.CompareTo(b.DeltaPercent);
                if (deltaCmp != 0) return deltaCmp;
                return a.NpcType.CompareTo(b.NpcType);
            });

            if (list.Count > maxCount)
            {
                list.RemoveRange(maxCount, list.Count - maxCount);
            }
            return list;
        }
    }
}
