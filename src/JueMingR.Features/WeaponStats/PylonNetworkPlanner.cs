using System;
using System.Collections.Generic;
using System.Globalization;

namespace JueMingR.Features.WeaponStats
{
    public enum PylonBiomeKind : byte
    {
        Forest = 0,
        Snow = 1,
        Desert = 2,
        Jungle = 3,
        Ocean = 4,
        Cavern = 5,
        Hallow = 6,
        Mushroom = 7,
        Universal = 8
    }

    public enum PylonSlotStatus : byte
    {
        Missing = 0,
        NeedsNpc = 1,
        Working = 2
    }

    public sealed class PylonWorldSnapshot
    {
        public readonly HashSet<int> PresentNpcTypes = new HashSet<int>();
        public readonly HashSet<PylonBiomeKind> PlacedPylons = new HashSet<PylonBiomeKind>();
        public readonly Dictionary<PylonBiomeKind, int> MissingNpcCountByPylon = new Dictionary<PylonBiomeKind, int>();
        public readonly Dictionary<PylonBiomeKind, List<string>> NearbyNpcNamesByPylon = new Dictionary<PylonBiomeKind, List<string>>();
        public bool HardMode;
        public float BestiaryCompletionPercent;
    }

    public sealed class PylonPlanRow
    {
        public PylonBiomeKind Kind;
        public string BiomeName;
        public PylonSlotStatus Status;
        public int MissingNpcNearPylon;
        public string RecommendedPair;
        public bool PairReadyNow;
        public string NearbyResidents = string.Empty;
        public string ActionHint;
    }

    public sealed class PylonNetworkSummary
    {
        public int PlacedBiomeCount;
        public int WorkingBiomeCount;
        public int BrokenCount;
        public readonly List<PylonPlanRow> Rows = new List<PylonPlanRow>(9);
        public string NextRelocationTip = string.Empty;
    }

    // Pure Terraria 1.4.6.2 Town NPC preference & Pylon optimal pairing planner.
    // Recommends guaranteed <=85% price pairings using NPCs already present in the
    // player's current world first, and provides exact NPC biome/neighbor cheat-sheet lines.
    public static class PylonNetworkPlanner
    {
        // Standard vanilla Town NPC IDs
        private const int NpcMerchant = 17;
        private const int NpcNurse = 18;
        private const int NpcArmsDealer = 19;
        private const int NpcDryad = 20;
        private const int NpcGuide = 22;
        private const int NpcDemolitionist = 38;
        private const int NpcClothier = 54;
        private const int NpcGoblin = 107;
        private const int NpcWizard = 108;
        private const int NpcMechanic = 124;
        private const int NpcSanta = 142;
        private const int NpcTruffle = 160;
        private const int NpcSteampunker = 178;
        private const int NpcDyeTrader = 207;
        private const int NpcPartyGirl = 208;
        private const int NpcCyborg = 209;
        private const int NpcPainter = 227;
        private const int NpcWitchDoctor = 228;
        private const int NpcPirate = 229;
        private const int NpcStylist = 353;
        private const int NpcAngler = 369;
        private const int NpcTaxCollector = 441;
        private const int NpcBartender = 550;
        private const int NpcGolfer = 588;
        private const int NpcZoologist = 633;
        private const int NpcPrincess = 663;

        private struct PylonPairOption
        {
            internal readonly int VendorNpcId;
            internal readonly int PartnerNpcId;
            internal readonly string Label;
            internal readonly bool IsUniversalFallback;

            internal PylonPairOption(int vendor, int partner, string label, bool fallback = false)
            {
                VendorNpcId = vendor;
                PartnerNpcId = partner;
                Label = label;
                IsUniversalFallback = fallback;
            }
        }

        private sealed class PylonBiomeSpec
        {
            internal readonly PylonBiomeKind Kind;
            internal readonly string Name;
            internal readonly PylonPairOption[] Pairs;

            internal PylonBiomeSpec(PylonBiomeKind kind, string name, PylonPairOption[] pairs)
            {
                Kind = kind;
                Name = name;
                Pairs = pairs;
            }
        }

        private static readonly Dictionary<int, string> NpcShortNames = new Dictionary<int, string>
        {
            { NpcMerchant, "商人" },
            { NpcNurse, "护士" },
            { NpcArmsDealer, "军火商" },
            { NpcDryad, "树妖" },
            { NpcGuide, "向导" },
            { NpcDemolitionist, "爆破专家" },
            { NpcClothier, "服装商" },
            { NpcGoblin, "哥布林" },
            { NpcWizard, "巫师" },
            { NpcMechanic, "机械师" },
            { NpcSanta, "圣诞老人" },
            { NpcTruffle, "松露人" },
            { NpcSteampunker, "蒸汽朋克人" },
            { NpcDyeTrader, "染料商" },
            { NpcPartyGirl, "派对女孩" },
            { NpcCyborg, "机器侠" },
            { NpcPainter, "油漆工" },
            { NpcWitchDoctor, "巫医" },
            { NpcPirate, "海盗" },
            { NpcStylist, "发型师" },
            { NpcAngler, "渔夫" },
            { NpcTaxCollector, "税收官" },
            { NpcBartender, "酒馆老板" },
            { NpcGolfer, "高尔夫球手" },
            { NpcZoologist, "动物学家" },
            { NpcPrincess, "公主" }
        };

        // Verified Terraria 1.4.6.2 Town NPC biome & neighbor preferences for live drag cards
        private static readonly Dictionary<int, string> NpcPreferenceLines = new Dictionary<int, string>
        {
            { NpcGuide, "喜[森林·服装商·动物学家] · 厌[海洋·蒸汽·油漆工]" },
            { NpcMerchant, "喜[森林·高尔夫·护士] · 厌[沙漠·税收官·渔夫]" },
            { NpcNurse, "爱[军火商] · 喜[神圣·巫师] · 厌[雪原·动物学家]" },
            { NpcArmsDealer, "爱[护士] · 喜[沙漠·蒸汽朋克人] · 厌[雪原·爆破]" },
            { NpcDryad, "喜[丛林·巫医·松露人] · 厌[沙漠·高尔夫·渔夫]" },
            { NpcDemolitionist, "爱[酒馆老板] · 喜[地下·机械师] · 厌[海洋·军火·哥布林]" },
            { NpcClothier, "爱[松露人] · 喜[地下·税收官] · 厌[神圣·机械师]" },
            { NpcGoblin, "爱[机械师] · 喜[地下·染料商] · 厌[丛林·发型师]" },
            { NpcWizard, "爱[高尔夫球手] · 喜[神圣·商人] · 厌[海洋·机器侠]" },
            { NpcMechanic, "爱[哥布林工匠] · 喜[雪原·机器侠] · 厌[地下·服装商]" },
            { NpcSanta, "爱[雪原] · 厌[沙漠·税收官]" },
            { NpcTruffle, "爱[向导] · 喜[蘑菇·树妖] · 厌[服装商·巫医]" },
            { NpcSteampunker, "爱[机器侠] · 喜[沙漠·油漆工] · 厌[丛林·树妖·巫师]" },
            { NpcDyeTrader, "喜[沙漠·军火商·油漆工] · 厌[森林·海盗]" },
            { NpcPartyGirl, "爱[巫师·动物学家] · 喜[神圣·发型师] · 厌[地下·税收官]" },
            { NpcCyborg, "喜[雪原·蒸汽·海盗·发型师] · 厌[丛林·巫师]" },
            { NpcPainter, "爱[树妖] · 喜[丛林·派对女孩] · 厌[森林·松露·机器侠]" },
            { NpcWitchDoctor, "喜[丛林·树妖·向导] · 厌[神圣·松露人]" },
            { NpcPirate, "爱[渔夫] · 喜[海洋·酒馆老板] · 厌[地下·向导]" },
            { NpcStylist, "爱[染料商] · 喜[海洋·海盗] · 厌[雪原·哥布林]" },
            { NpcAngler, "喜[海洋·爆破·派对·税收官] · 厌[沙漠·酒馆老板]" },
            { NpcTaxCollector, "爱[商人] · 喜[雪原·派对女孩] · 厌[神圣·圣诞老人]" },
            { NpcBartender, "爱[爆破专家] · 喜[神圣·哥布林] · 厌[雪原·染料商]" },
            { NpcGolfer, "爱[渔夫] · 喜[森林·油漆·动物学家] · 厌[地下·商人]" },
            { NpcZoologist, "爱[巫医] · 喜[森林·高尔夫球手] · 厌[沙漠·军火商]" },
            { NpcPrincess, "爱[所有邻近NPC(最多3位)] · 全员喜欢公主" }
        };

        private static readonly PylonBiomeSpec[] BiomeSpecs =
        {
            new PylonBiomeSpec(PylonBiomeKind.Forest, "森林晶塔", new[]
            {
                new PylonPairOption(NpcZoologist, NpcGolfer, "动物学家+高尔夫"),
                new PylonPairOption(NpcMerchant, NpcNurse, "商人+护士"),
                new PylonPairOption(NpcGolfer, NpcGuide, "高尔夫+向导"),
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士(万能)", true)
            }),
            new PylonBiomeSpec(PylonBiomeKind.Snow, "雪原晶塔", new[]
            {
                new PylonPairOption(NpcMechanic, NpcGoblin, "机械师+哥布林"),
                new PylonPairOption(NpcCyborg, NpcSteampunker, "机器侠+蒸汽朋克"),
                new PylonPairOption(NpcMechanic, NpcCyborg, "机械师+机器侠"),
                new PylonPairOption(NpcMechanic, NpcPrincess, "机械师+公主")
            }),
            new PylonBiomeSpec(PylonBiomeKind.Desert, "沙漠晶塔", new[]
            {
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士"),
                new PylonPairOption(NpcSteampunker, NpcCyborg, "蒸汽朋克+机器侠"),
                new PylonPairOption(NpcDyeTrader, NpcPainter, "染料商+油漆工"),
                new PylonPairOption(NpcSteampunker, NpcPainter, "蒸汽朋克+油漆工")
            }),
            new PylonBiomeSpec(PylonBiomeKind.Jungle, "丛林晶塔", new[]
            {
                new PylonPairOption(NpcDryad, NpcWitchDoctor, "树妖+巫医"),
                new PylonPairOption(NpcPainter, NpcDryad, "油漆工+树妖"),
                new PylonPairOption(NpcWitchDoctor, NpcGuide, "巫医+向导"),
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士(万能)", true)
            }),
            new PylonBiomeSpec(PylonBiomeKind.Ocean, "海洋晶塔", new[]
            {
                new PylonPairOption(NpcStylist, NpcDyeTrader, "发型师+染料商"),
                new PylonPairOption(NpcPirate, NpcAngler, "海盗+渔夫"),
                new PylonPairOption(NpcStylist, NpcPirate, "发型师+海盗"),
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士(万能)", true)
            }),
            new PylonBiomeSpec(PylonBiomeKind.Cavern, "洞穴晶塔", new[]
            {
                new PylonPairOption(NpcDemolitionist, NpcBartender, "爆破+酒馆老板"),
                new PylonPairOption(NpcGoblin, NpcMechanic, "哥布林+机械师"),
                new PylonPairOption(NpcClothier, NpcTruffle, "服装商+松露人"),
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士(万能)", true)
            }),
            new PylonBiomeSpec(PylonBiomeKind.Hallow, "神圣晶塔", new[]
            {
                new PylonPairOption(NpcWizard, NpcPartyGirl, "巫师+派对女孩"),
                new PylonPairOption(NpcPartyGirl, NpcZoologist, "派对女孩+动物学家"),
                new PylonPairOption(NpcBartender, NpcDemolitionist, "酒馆老板+爆破"),
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士(万能)", true)
            }),
            new PylonBiomeSpec(PylonBiomeKind.Mushroom, "蘑菇晶塔", new[]
            {
                new PylonPairOption(NpcTruffle, NpcGuide, "松露人+向导"),
                new PylonPairOption(NpcTruffle, NpcDryad, "松露人+树妖"),
                new PylonPairOption(NpcTruffle, NpcClothier, "松露人+服装商"),
                new PylonPairOption(NpcArmsDealer, NpcNurse, "军火商+护士(万能)", true)
            })
        };

        public static string GetNpcShortName(int npcId)
        {
            string n;
            return NpcShortNames.TryGetValue(npcId, out n) ? n : null;
        }

        public static string GetNpcPreferenceSummary(int npcType)
        {
            string line;
            return NpcPreferenceLines.TryGetValue(npcType, out line) ? line : string.Empty;
        }

        public static PylonNetworkSummary EvaluateNetwork(PylonWorldSnapshot snap)
        {
            var summary = new PylonNetworkSummary();
            if (snap == null) return summary;

            PylonPlanRow firstBroken = null;
            PylonPlanRow firstReadyMissing = null;

            for (int i = 0; i < BiomeSpecs.Length; i++)
            {
                PylonBiomeSpec spec = BiomeSpecs[i];
                bool placed = snap.PlacedPylons.Contains(spec.Kind);
                int missingNear = 0;
                snap.MissingNpcCountByPylon.TryGetValue(spec.Kind, out missingNear);

                PylonSlotStatus status = !placed
                    ? PylonSlotStatus.Missing
                    : (missingNear > 0 ? PylonSlotStatus.NeedsNpc : PylonSlotStatus.Working);

                if (placed) summary.PlacedBiomeCount++;
                if (status == PylonSlotStatus.Working) summary.WorkingBiomeCount++;
                if (status == PylonSlotStatus.NeedsNpc) summary.BrokenCount++;

                // Find best pairing available with current world's existing Town NPCs
                string bestPairText = spec.Pairs[0].Label;
                bool pairReady = false;
                bool foundPartial = false;

                for (int p = 0; p < spec.Pairs.Length; p++)
                {
                    PylonPairOption opt = spec.Pairs[p];
                    bool hasV = snap.PresentNpcTypes.Contains(opt.VendorNpcId);
                    bool hasP = snap.PresentNpcTypes.Contains(opt.PartnerNpcId);
                    if (hasV && hasP)
                    {
                        bestPairText = opt.Label;
                        pairReady = true;
                        break;
                    }
                    if (!foundPartial && (hasV || hasP) && !opt.IsUniversalFallback)
                    {
                        string missName = !hasV ? NameOf(opt.VendorNpcId) : NameOf(opt.PartnerNpcId);
                        bestPairText = opt.Label + "(缺" + missName + ")";
                        foundPartial = true;
                    }
                }

                List<string> residents;
                snap.NearbyNpcNamesByPylon.TryGetValue(spec.Kind, out residents);
                string residentsText = FormatResidents(residents);

                string actionHint;
                if (status == PylonSlotStatus.Working)
                {
                    actionHint = residentsText.Length > 0 ? residentsText : "已激活可用";
                }
                else if (status == PylonSlotStatus.NeedsNpc)
                {
                    actionHint = residentsText.Length > 0
                        ? ("缺" + missingNear.ToString(CultureInfo.InvariantCulture) + "位 · 现:" + residentsText)
                        : ("缺" + missingNear.ToString(CultureInfo.InvariantCulture) + "位 · 附近无NPC");
                }
                else if (pairReady)
                {
                    actionHint = "可配: " + bestPairText;
                }
                else
                {
                    actionHint = "推荐: " + bestPairText;
                }

                var row = new PylonPlanRow
                {
                    Kind = spec.Kind,
                    BiomeName = spec.Name,
                    Status = status,
                    MissingNpcNearPylon = missingNear,
                    RecommendedPair = bestPairText,
                    PairReadyNow = pairReady,
                    NearbyResidents = residentsText,
                    ActionHint = actionHint
                };
                summary.Rows.Add(row);

                if (status == PylonSlotStatus.NeedsNpc && firstBroken == null) firstBroken = row;
                if (status == PylonSlotStatus.Missing && pairReady && firstReadyMissing == null) firstReadyMissing = row;
            }

            // Universal Pylon status row (Zoologist 100% Bestiary)
            bool hasUniversal = snap.PlacedPylons.Contains(PylonBiomeKind.Universal);
            List<string> universalResidents;
            snap.NearbyNpcNamesByPylon.TryGetValue(PylonBiomeKind.Universal, out universalResidents);
            string universalResText = FormatResidents(universalResidents);
            summary.Rows.Add(new PylonPlanRow
            {
                Kind = PylonBiomeKind.Universal,
                BiomeName = "万能晶塔",
                Status = hasUniversal ? PylonSlotStatus.Working : PylonSlotStatus.Missing,
                RecommendedPair = "动物学家(图鉴100%)",
                PairReadyNow = snap.BestiaryCompletionPercent >= 99.9f,
                NearbyResidents = universalResText,
                ActionHint = hasUniversal
                    ? (universalResText.Length > 0 ? (universalResText + " (无需NPC)") : "已放置 (无需NPC)")
                    : ("动物学家出售 · 图鉴 " + snap.BestiaryCompletionPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%")
            });

            if (firstBroken != null)
            {
                summary.NextRelocationTip = "⚠ 优先修复: " + firstBroken.BiomeName + " 缺" +
                    firstBroken.MissingNpcNearPylon.ToString(CultureInfo.InvariantCulture) + "位邻近NPC";
            }
            else if (firstReadyMissing != null)
            {
                summary.NextRelocationTip = "✦ 推荐搬家: 将[" + firstReadyMissing.RecommendedPair + "]迁至对应生态买" + firstReadyMissing.BiomeName;
            }
            else if (summary.WorkingBiomeCount >= 8)
            {
                summary.NextRelocationTip = "✓ 全部 8 座生态晶塔已就绪！";
            }
            else
            {
                summary.NextRelocationTip = "提示: 军火商+护士几乎在任何非雪原生态均可购晶塔";
            }

            return summary;
        }

        private static string FormatResidents(List<string> names)
        {
            if (names == null || names.Count == 0) return string.Empty;
            if (names.Count <= 3) return string.Join("·", names.ToArray());
            return names[0] + "·" + names[1] + "·" + names[2] + " 等" + names.Count.ToString(CultureInfo.InvariantCulture) + "位";
        }

        private static string NameOf(int npcId)
        {
            string n;
            return NpcShortNames.TryGetValue(npcId, out n) ? n : ("#" + npcId.ToString(CultureInfo.InvariantCulture));
        }
    }
}
