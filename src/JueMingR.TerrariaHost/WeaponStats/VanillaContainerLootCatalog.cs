using System;
using System.Collections.Generic;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal struct CraftContainerSourceInfo
    {
        internal int SourceItemId;
        internal string Note;
        internal string ConditionText;
        internal bool IsSpecialSeedOnly;
    }

    // Verified Terraria 1.4.5 vanilla container loot index extracted from Player.OpenBossBag,
    // Player.OpenFishingCrate, Player.OpenLockBox, Player.OpenShadowLockbox, Player.OpenOyster,
    // Player.OpenGoodieBag, Player.OpenPresent, Player.OpenCanofWorms, and ExtractinatorHelper.
    internal static class VanillaContainerLootCatalog
    {
        private static readonly Dictionary<int, List<CraftContainerSourceInfo>> SourcesByOutput = BuildCatalog();

        internal static bool TryGetSources(int outputItemId, out List<CraftContainerSourceInfo> sources)
        {
            if (outputItemId <= 0)
            {
                sources = null;
                return false;
            }
            return SourcesByOutput.TryGetValue(outputItemId, out sources) && sources != null && sources.Count > 0;
        }

        private static Dictionary<int, List<CraftContainerSourceInfo>> BuildCatalog()
        {
            var map = new Dictionary<int, List<CraftContainerSourceInfo>>(512);

            // =========================================================================
            // 1. Boss Treasure Bags (Expert / Master Mode)
            // =========================================================================
            AddBag(map, 3318, new[] { 3090, 998 }, "必出", "专家及以上"); // 史莱姆王宝藏袋: 皇家凝胶, 固化机
            AddBag(map, 3318, new[] { 2430, 2493, 256, 257, 258, 2610, 2585, 1309 }, "随机掉落", "专家及以上");

            AddBag(map, 3319, new[] { 3097 }, "必出", "专家及以上"); // 克苏鲁之眼宝藏袋: 克苏鲁护盾
            AddBag(map, 3319, new[] { 2112, 1299, 56, 880, 59, 2171 }, "掉落", "专家及以上");

            AddBag(map, 3320, new[] { 3224 }, "必出", "专家及以上"); // 世界吞噬怪宝藏袋: 蠕虫围巾
            AddBag(map, 3320, new[] { 994, 2111, 56, 86 }, "掉落", "专家及以上");

            AddBag(map, 3321, new[] { 3223 }, "必出", "专家及以上"); // 克苏鲁之脑宝藏袋: 混乱之脑
            AddBag(map, 3321, new[] { 880, 1329, 2104, 3060 }, "掉落", "专家及以上");

            AddBag(map, 3322, new[] { 3333, 2431 }, "必出", "专家及以上"); // 蜂王宝藏袋: 蜂巢背包, 蜂蜡
            AddBag(map, 3322, new[] { 2108, 1121, 1123, 2888, 1132, 1170, 2502, 5483, 1129, 842, 843, 844, 1130 }, "随机掉落", "专家及以上");

            AddBag(map, 3323, new[] { 3245 }, "必出", "专家及以上"); // 骷髅王宝藏袋: 骨头手套
            AddBag(map, 3323, new[] { 1281, 1273, 1313 }, "随机掉落", "专家及以上");

            AddBag(map, 3324, new[] { 367 }, "必出", "专家及以上"); // 血肉墙宝藏袋: 神锤
            AddBag(map, 3324, new[] { 3335 }, "未解锁饰品槽必出", "专家及以上"); // 恶魔之心
            AddBag(map, 3324, new[] { 2105, 490, 491, 489, 2998, 514, 426, 434, 4912 }, "随机掉落", "专家及以上");

            AddBag(map, 3325, new[] { 3355, 548, 1225 }, "必出", "专家及以上"); // 毁灭者宝藏袋: 机械车体片, 力量之魂, 神圣锭
            AddBag(map, 3325, new[] { 2113 }, "随机掉落", "专家及以上");

            AddBag(map, 3326, new[] { 3354, 549, 1225 }, "必出", "专家及以上"); // 双子魔眼宝藏袋: 机械车轮片, 视域之魂, 神圣锭
            AddBag(map, 3326, new[] { 2106 }, "随机掉落", "专家及以上");

            AddBag(map, 3327, new[] { 3356, 547, 1225 }, "必出", "专家及以上"); // 机械骷髅王宝藏袋: 机械电池片, 恐惧之魂, 神圣锭
            AddBag(map, 3327, new[] { 2107 }, "随机掉落", "专家及以上");

            AddBag(map, 3328, new[] { 1141, 3336 }, "必出", "专家及以上"); // 世纪之花宝藏袋: 神庙钥匙, 孢子囊
            AddBag(map, 3328, new[] { 2109, 1182, 1305, 1157, 3021, 758, 771, 1255, 788, 1178, 1259, 1155, 3018, 5477 }, "随机掉落", "专家及以上");

            AddBag(map, 3329, new[] { 3337, 2218 }, "必出", "专家及以上"); // 石巨人宝藏袋: 闪亮石, 甲虫外壳
            AddBag(map, 3329, new[] { 2110, 6158, 1294, 1258, 1261, 1122, 899, 1248, 1295, 1296, 1297 }, "随机掉落", "专家及以上");

            AddBag(map, 3330, new[] { 3367 }, "必出", "专家及以上"); // 猪龙鱼公爵宝藏袋: 虾松露
            AddBag(map, 3330, new[] { 2588, 2609, 5526, 2624, 2622, 2621, 5478 }, "随机掉落", "专家及以上");
            AddSingle(map, 2623, 3330, "1/5", "专家及以上 · 普通世界(非颠倒)", false); // 泡泡枪
            AddSingle(map, 157, 3330, "1/5", "专家及以上 · 仅颠倒/天顶种子", true);  // 海蓝权杖(颠倒互换)

            AddBag(map, 3860, new[] { 3817 }, "必出", "专家及以上"); // 双足翼龙宝藏袋
            AddBag(map, 3860, new[] { 3863, 3859, 3827, 3870, 3858, 3883 }, "随机掉落", "专家及以上");

            AddBag(map, 4782, new[] { 4989 }, "必出", "专家及以上"); // 光之女皇宝藏袋: 翱翔徽章
            AddBag(map, 4782, new[] { 4784, 4823, 4715, 4778, 5075, 4923, 4952, 4953, 4914 }, "随机掉落", "专家及以上");

            AddBag(map, 4957, new[] { 4987, 4986 }, "必出", "专家及以上"); // 史莱姆皇后宝藏袋: 挥发明胶, 闪耀史莱姆气球
            AddBag(map, 4957, new[] { 4959, 4981, 4758, 4980, 4982, 4983, 4984 }, "随机掉落", "专家及以上");

            AddBag(map, 5111, new[] { 5100 }, "必出", "专家及以上"); // 独眼巨鹿宝藏袋: 骸骨头盔
            AddBag(map, 5111, new[] { 5109, 5385, 5098, 5101, 5113, 5117, 5118, 5119, 5095 }, "随机掉落", "专家及以上");

            AddBag(map, 3332, new[] { 3460, 1131, 3577, 4954, 3384 }, "必出", "专家及以上"); // 月亮领主宝藏袋: 夜明矿, 重力球, 可疑触手, 天界星盘, 传送枪
            AddBag(map, 3332, new[] { 3373, 4469, 3063, 3389, 3065, 1553, 3930, 3541, 3570, 3571, 3569, 5480 }, "随机掉落", "专家及以上");

            // =========================================================================
            // 2. Lock Boxes (Dungeon Golden Lock Box & Shadow Lock Box)
            // =========================================================================
            AddBag(map, 3085, new[] { 3317, 155, 156, 163, 113, 164 }, "1/7 (需金钥匙)", string.Empty);
            AddSingle(map, 157, 3085, "1/7 (需金钥匙)", "普通世界(非颠倒)", false); // 海蓝权杖
            AddSingle(map, 2623, 3085, "1/7 (需金钥匙)", "仅颠倒/天顶种子", true);  // 泡泡枪(颠倒互换)
            AddSingle(map, 329, 3085, "1/3 (需金钥匙)", string.Empty, false);       // 暗影钥匙
            AddSingle(map, 5465, 3085, "1/8 (需金钥匙)", string.Empty, false);      // 冲压符文
            AddSingle(map, 5515, 3085, "1/5 (需金钥匙)", "仅FTW/天顶种子", true);   // 月亮领主腿/躯干
            AddSingle(map, 6156, 3085, "1/4 (需金钥匙)", string.Empty, false);      // 银护腕

            AddBag(map, 4879, new[] { 274, 218, 220, 3019, 5010 }, "1/5 (持暗影钥匙)", string.Empty); // 黑曜石锁盒
            AddSingle(map, 112, 4879, "1/5 (持暗影钥匙)", "普通世界(非颠倒)", false); // 火之花
            AddSingle(map, 1910, 4879, "1/5 (持暗影钥匙)", "仅颠倒/天顶种子", true);  // 邪恶三叉戟(颠倒互换)

            // =========================================================================
            // 3. Fishing Crates (Pre-Hardmode & Hardmode pairs)
            // =========================================================================
            // Wooden / Pearlwood Crate (2334 / 3979)
            AddCratePair(map, 2334, 3979, new[] { 3200, 3201, 285, 953, 4341, 3068, 3084, 6165, 997, 2424 }, "开启概率掉落");
            AddSingle(map, 3064, 3979, "1/200", "困难模式(肉后)", false); // 附魔日晷

            // Iron / Mythril Crate (2335 / 3980)
            AddCratePair(map, 2335, 3980, new[] { 2501, 2587, 2608, 3200, 3201 }, "开启概率掉落");
            AddSingle(map, 3064, 3980, "1/60", "困难模式(肉后)", false);

            // Golden / Titanium Crate (2336 / 3981)
            AddCratePair(map, 2336, 3981, new[] { 2491, 989 }, "开启概率掉落"); // 坚固鞍具, 附魔剑
            AddSingle(map, 3064, 3981, "1/20", "困难模式(肉后)", false);

            // Ocean / Seaside Crate (5002 / 5003)
            AddCratePair(map, 5002, 5003, new[] { 863, 186, 4404, 277, 187, 5527, 4460, 4425 }, "开启概率掉落");

            // Corrupt / Defiled Crate (3203 / 3982)
            AddCratePair(map, 3203, 3982, new[] { 162, 96, 111, 115, 64, 3062 }, "开启概率掉落");
            AddBag(map, 3982, new[] { 521, 522 }, "开启概率掉落", "困难模式(肉后)"); // 暗影之魂, 诅咒焰

            // Crimson / Hematite Crate (3204 / 3983)
            AddCratePair(map, 3204, 3983, new[] { 800, 802, 1256, 1290, 3062 }, "开启概率掉落");
            AddBag(map, 3983, new[] { 521, 1332 }, "开启概率掉落", "困难模式(肉后)"); // 暗影之魂, 灵液

            // Dungeon / Stockade Crate (3205 / 3984)
            AddCratePair(map, 3205, 3984, new[] { 3085 }, "必出 (先开匣得锁盒)");

            // Sky / Azure Crate (3206 / 3985)
            AddCratePair(map, 3206, 3985, new[] { 65, 158, 159, 2219, 4978, 2197 }, "开启概率掉落"); // 星怒, 幸运马掌, 红气球, 天界磁石, 雏翼, 天磨

            // Jungle / Bramble Crate (3208 / 3987)
            AddCratePair(map, 3208, 3987, new[] { 3017, 212, 964, 211, 213, 2292, 753 }, "开启概率掉落");

            // Frozen / Boreal Crate (4405 / 4406)
            AddCratePair(map, 4405, 4406, new[] { 670, 950, 987, 724, 1579, 669, 2198 }, "开启概率掉落"); // 冰雪刃, 溜冰鞋, 冰雪镜, 冰雪回旋镖, 疾风雪靴, 鱼, 冰雪机
            AddSingle(map, 1319, 4405, "开启概率掉落", "普通世界(非颠倒)", false); // 雪球炮
            AddSingle(map, 1319, 4406, "开启概率掉落", "普通世界(非颠倒)", false);
            AddSingle(map, 725, 4405, "开启概率掉落", "仅颠倒/天顶种子", true);    // 冰雪弓(颠倒互换)
            AddSingle(map, 725, 4406, "开启概率掉落", "仅颠倒/天顶种子", true);

            // Oasis / Mirage Crate (4407 / 4408)
            AddCratePair(map, 4407, 4408, new[] { 4056, 4442, 4055, 4061, 4062, 4276, 4262, 4263, 4423, 3380, 857 }, "开启概率掉落");

            // Obsidian / Hellstone Crate (4877 / 4878)
            AddCratePair(map, 4877, 4878, new[] { 4879, 906, 4822, 4828, 4881, 4737, 4551, 4443, 221 }, "开启概率掉落");

            // Hallowed / Divine Crate (3207 / 3986)
            AddBag(map, 3986, new[] { 520, 502 }, "开启概率掉落", "困难模式(肉后)"); // 光明之魂, 水晶碎块

            // =========================================================================
            // 4. Other Openable Containers & Extractinator
            // =========================================================================
            AddBag(map, 4410, new[] { 4411 }, "必出", string.Empty);              // 牡蛎 -> 去壳牡蛎
            AddBag(map, 4410, new[] { 4412, 4413, 4414 }, "概率开出珍珠", string.Empty);
            AddBag(map, 4345, new[] { 2002, 3191, 2895 }, "开启获得", string.Empty); // 蠕虫罐头
            AddBag(map, 1774, new[] { 1810, 1800, 1809, 1824 }, "开启概率掉落", "万圣节期间"); // 礼袋
            AddBag(map, 1869, new[] { 1922, 1927, 1870, 1909, 1917, 1915, 1918, 1921, 1923, 1907, 1908 }, "开启概率掉落", "圣诞节期间"); // 礼物
            AddSingle(map, 602, 1869, "开启概率掉落", "圣诞节期间 · 困难模式(肉后)", false); // 水晶雪球

            // Extractinator (沙漠化石 / 泥沙 / 雪泥)
            AddSingle(map, 3380, 3347, "提炼机 10%", string.Empty, false);        // 沙漠化石 -> 坚固化石
            AddSingle(map, 999, 3347, "提炼机 ~0.06%", string.Empty, false);      // 沙漠化石 -> 琥珀蚊子
            AddSingle(map, 999, 424, "提炼机 ~0.02%", string.Empty, false);       // 泥沙 -> 琥珀蚊子
            AddSingle(map, 999, 1103, "提炼机 ~0.02%", string.Empty, false);      // 雪泥 -> 琥珀蚊子

            return map;
        }

        private static void AddCratePair(
            Dictionary<int, List<CraftContainerSourceInfo>> map,
            int preHmCrateId,
            int hmCrateId,
            int[] outputs,
            string note)
        {
            for (int i = 0; i < outputs.Length; i++)
            {
                AddSingle(map, outputs[i], preHmCrateId, note, string.Empty, false);
                AddSingle(map, outputs[i], hmCrateId, note, "困难模式(肉后)", false);
            }
        }

        private static void AddBag(
            Dictionary<int, List<CraftContainerSourceInfo>> map,
            int sourceItemId,
            int[] outputs,
            string note,
            string conditionText)
        {
            for (int i = 0; i < outputs.Length; i++)
            {
                AddSingle(map, outputs[i], sourceItemId, note, conditionText, false);
            }
        }

        private static void AddSingle(
            Dictionary<int, List<CraftContainerSourceInfo>> map,
            int outputItemId,
            int sourceItemId,
            string note,
            string conditionText,
            bool isSpecialSeedOnly)
        {
            if (outputItemId <= 0 || sourceItemId <= 0) return;
            List<CraftContainerSourceInfo> list;
            if (!map.TryGetValue(outputItemId, out list))
            {
                list = new List<CraftContainerSourceInfo>(4);
                map[outputItemId] = list;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].SourceItemId == sourceItemId &&
                    string.Equals(list[i].ConditionText ?? string.Empty, conditionText ?? string.Empty, StringComparison.Ordinal))
                {
                    return;
                }
            }
            list.Add(new CraftContainerSourceInfo
            {
                SourceItemId = sourceItemId,
                Note = note ?? string.Empty,
                ConditionText = conditionText ?? string.Empty,
                IsSpecialSeedOnly = isSpecialSeedOnly
            });
            list.Sort((a, b) => a.IsSpecialSeedOnly.CompareTo(b.IsSpecialSeedOnly));
        }
    }
}
