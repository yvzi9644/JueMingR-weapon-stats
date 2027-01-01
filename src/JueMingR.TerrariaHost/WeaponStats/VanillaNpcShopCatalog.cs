using System.Collections.Generic;
using System.Globalization;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Complete Terraria 1.4.6.2 vanilla NPC shop catalog extracted directly from Chest.SetupShop
    // and Chest.SetupTravelShop* (covers all 24 Town/Traveling/Skeleton vendors regardless of
    // current biome, moon phase, or world progression, plus biome Pylons).
    internal static class VanillaNpcShopCatalog
    {
        private struct ShopCondition
        {
            internal string Text;
            internal bool SpecialSeedOnly;
        }

        private static readonly Dictionary<int, string> ItemVendors = BuildCatalog();
        private static readonly Dictionary<int, ShopCondition> ItemConditions = BuildConditions();

        internal static bool TryGetVendor(int itemId, out string vendorLabel)
        {
            string _;
            bool __;
            return TryGetVendor(itemId, out vendorLabel, out _, out __);
        }

        internal static bool TryGetVendor(int itemId, out string vendorLabel, out string conditionLabel, out bool isSpecialSeedOnly)
        {
            conditionLabel = string.Empty;
            isSpecialSeedOnly = false;
            if (itemId <= 0)
            {
                vendorLabel = null;
                return false;
            }
            if (!ItemVendors.TryGetValue(itemId, out vendorLabel))
            {
                return false;
            }
            ShopCondition cond;
            if (ItemConditions.TryGetValue(itemId, out cond))
            {
                conditionLabel = cond.Text ?? string.Empty;
                isSpecialSeedOnly = cond.SpecialSeedOnly;
            }
            return true;
        }

        internal static string FormatCoins(int copperValue)
        {
            if (copperValue <= 0) return string.Empty;
            int p = copperValue / 1000000;
            int g = (copperValue / 10000) % 100;
            int s = (copperValue / 100) % 100;
            int c = copperValue % 100;
            var parts = new List<string>(3);
            if (p > 0) parts.Add(p.ToString(CultureInfo.InvariantCulture) + "铂");
            if (g > 0) parts.Add(g.ToString(CultureInfo.InvariantCulture) + "金");
            if (s > 0 && p == 0) parts.Add(s.ToString(CultureInfo.InvariantCulture) + "银");
            if (c > 0 && p == 0 && g == 0) parts.Add(c.ToString(CultureInfo.InvariantCulture) + "铜");
            return string.Join(string.Empty, parts.ToArray());
        }

        private static Dictionary<int, string> BuildCatalog()
        {
            var map = new Dictionary<int, string>(800);

            Register(map, "商人商店", new[] { 8, 28, 33, 35, 40, 42, 87, 88, 110, 188, 189, 279, 282, 346, 488, 931, 
                965, 967, 1348, 1614, 1786, 1991, 3108, 3198, 3506, 3509, 4063, 4074, 4388, 4673, 5643 });
            Register(map, "军火商商店", new[] { 47, 95, 97, 98, 278, 324, 534, 1261, 1432, 1736, 1737, 1738, 1783, 1785, 1836, 2177, 
                3108, 4703, 4915 });
            Register(map, "树妖商店", new[] { 8, 27, 59, 62, 63, 66, 67, 114, 194, 369, 745, 746, 747, 1828, 1853, 1854, 
                2171, 2886, 3215, 3216, 3217, 3218, 3219, 3220, 3221, 3222, 4041, 4042, 4043, 4044, 4045, 4046, 
                4047, 4048, 4241, 4385, 4386, 4430, 4431, 4432, 4433, 4434, 4435, 4436, 4437, 4438, 4439, 4440, 
                4441, 4504, 4505, 4508, 5214, 5309 });
            Register(map, "爆破专家商店", new[] { 166, 167, 168, 265, 937, 1347, 4824, 4825, 4826, 4827, 5464, 5481, 5542 });
            Register(map, "服装商商店", new[] { 242, 245, 246, 254, 269, 270, 271, 322, 325, 326, 503, 504, 505, 864, 865, 869, 
                873, 874, 875, 981, 1275, 1276, 1288, 1289, 1429, 1740, 2856, 2857, 2858, 2859, 3242, 3243, 
                3244, 3246, 3247, 3362, 3363, 3730, 3731, 3733, 3734, 3735, 4685, 4686, 4704, 4705, 4706, 4707, 
                4708, 4709, 4744, 4994, 4995, 4996, 4997, 4998, 4999, 5308, 5630 });
            Register(map, "哥布林工匠商店", new[] { 84, 128, 161, 398, 407, 486, 5324 });
            Register(map, "巫师商店", new[] { 149, 487, 496, 500, 507, 508, 531, 576, 1739, 3186, 5461 });
            Register(map, "机械师商店", new[] { 509, 510, 513, 529, 530, 538, 541, 542, 543, 583, 584, 585, 849, 850, 851, 852, 
                853, 1263, 2295, 2739, 2799, 3612, 3616, 3619, 3627, 3629, 3707, 3725, 4261, 4409, 4484, 4485 });
            Register(map, "圣诞老人商店", new[] { 588, 589, 590, 596, 597, 598, 1873, 1874, 1875, 1876, 1877, 1878, 1879, 1880, 1881, 1882, 
                1883, 1884, 1885, 1886, 1887, 1888, 1889, 1890, 1891, 1892, 1893, 1894, 1895, 1896, 1897, 1898, 
                1899, 1900, 1901, 1902, 1903, 1904, 1905 });
            Register(map, "松露人商店", new[] { 756, 783, 787, 868, 1181, 1551, 5231 });
            Register(map, "蒸汽朋克人商店", new[] { 748, 779, 780, 781, 782, 784, 839, 840, 841, 948, 995, 1344, 1742, 2192, 2193, 2195, 
                2197, 2198, 2203, 2204, 3602, 3603, 3604, 3605, 3606, 3607, 3608, 3609, 3610, 3618, 3623, 3663, 
                4142, 4472, 5392, 5393, 5394 });
            Register(map, "染料商商店", new[] { 1037, 1120, 1741, 1969, 2871, 2872, 2874, 3248, 4662, 4663, 5920 });
            Register(map, "派对女孩商店", new[] { 859, 970, 971, 972, 973, 1000, 1168, 1345, 1449, 1450, 2700, 2738, 2868, 3214, 3253, 3369, 
                3546, 3548, 3732, 3736, 3737, 3738, 3739, 3740, 3741, 3742, 3743, 3744, 3745, 3746, 3747, 3749, 
                4470, 4552, 4553, 4681, 4682, 4702, 4743, 4791 });
            Register(map, "机器侠商店", new[] { 760, 771, 772, 773, 774, 1346, 1743, 1744, 1745, 2862, 3109, 3664, 4392, 4409, 4445, 4446, 
                4459, 5451, 5452, 5598, 5599, 5738, 5928 });
            Register(map, "油漆工商店", new[] { 1071, 1072, 1073, 1074, 1075, 1076, 1077, 1078, 1079, 1080, 1081, 1082, 1083, 1084, 1097, 1098, 
                1099, 1100, 1481, 1482, 1483, 1484, 1485, 1486, 1487, 1488, 1489, 1490, 1491, 1492, 1493, 1494, 
                1948, 1949, 1950, 1951, 1952, 1953, 1954, 1955, 1956, 1957, 1966, 1967, 1968, 2008, 2009, 2010, 
                2011, 2012, 2013, 2014, 2158, 2159, 2160, 4668, 4723, 4724, 4725, 4726, 4727, 4728, 4729, 5245, 
                5251, 5257, 5344, 5491 });
            Register(map, "巫医商店", new[] { 909, 910, 940, 941, 942, 943, 944, 945, 986, 1158, 1159, 1160, 1161, 1162, 1167, 1171, 
                1261, 1339, 1430, 1791, 1836, 2999, 4417, 4922, 6147 });
            Register(map, "海盗商店", new[] { 876, 877, 878, 928, 929, 1180, 1337, 2434, 5926 });
            Register(map, "发型师商店", new[] { 1977, 1978, 1979, 1980, 1981, 1982, 1983, 1984, 1985, 1986, 1990, 2863, 3259, 5104, 5577 });
            Register(map, "旅商商店", new[] { 1987, 1988, 2214, 2215, 2216, 2217, 2223, 2242, 2258, 2260, 2266, 2267, 2268, 2269, 2270, 2271, 
                2272, 2273, 2274, 2275, 2276, 2277, 2278, 2279, 2284, 2285, 2286, 2287, 2296, 2865, 2866, 2867, 
                3055, 3056, 3057, 3058, 3059, 3099, 3118, 3119, 3262, 3284, 3309, 3314, 3596, 3624, 3628, 3637, 
                4091, 4321, 4323, 4347, 4348, 4420, 4549, 4550, 4555, 4558, 4559, 4561, 4562, 4563, 4603, 4604, 
                4605, 4666, 4744, 4760, 4774, 5121, 5122, 5123, 5124, 5136, 5225, 5229, 5232, 5233, 5241, 5242, 
                5243, 5244, 5297, 5305, 5389, 5390, 5487, 5530, 5531, 5600, 5633, 5636, 5680, 5735, 5736 });
            Register(map, "骷髅商人商店", new[] { 8, 28, 40, 166, 188, 282, 284, 285, 517, 946, 953, 965, 3001, 3002, 3003, 3004,
                3043, 3068, 3069, 3084, 3258, 3310, 3311, 3312, 3313, 3316, 3334, 4341, 5326, 5377, 5540, 5640,
                5641, 5642 });
            Register(map, "酒馆老板商店", new[] { 353, 3797, 3798, 3799, 3800, 3801, 3802, 3803, 3804, 3805, 3806, 3807, 3808, 3813, 3816, 3818, 
                3819, 3820, 3824, 3825, 3826, 3828, 3829, 3830, 3831, 3832, 3833, 3834, 3871, 3872, 3873, 3874, 
                3875, 3876, 3877, 3878, 3879, 3880, 3881, 3882 });
            Register(map, "高尔夫球手商店", new[] { 3989, 4039, 4040, 4049, 4083, 4084, 4085, 4086, 4087, 4088, 4089, 4092, 4093, 4094, 4095, 4135, 
                4136, 4137, 4138, 4264, 4265, 4319, 4320, 4587, 4588, 4589, 4590, 4591, 4592, 4593, 4594, 4595, 
                4596, 4597, 4598, 4599, 4600, 4601, 4658, 4659, 4660, 4661 });
            Register(map, "动物学家商店", new[] { 8, 4560, 4672, 4676, 4677, 4701, 4716, 4735, 4736, 4759, 4762, 4763, 4765, 4766, 4767, 4768, 
                4769, 4770, 4771, 4772, 4773, 4775, 4776, 4777, 4785, 4786, 4787, 4788, 4829, 4830, 4871, 4907, 
                4910, 4951, 4955, 5253, 5285, 5466, 5635 });
            Register(map, "公主商店", new[] { 854, 855, 857, 905, 1309, 1358, 1859, 2584, 4144, 5044, 5071, 5072, 5073, 5076, 5077, 5078, 
                5079, 5080, 5081, 5082, 5083, 5084, 5085, 5086, 5087, 5088, 5222, 5228, 5266, 5310 });
            Register(map, "快乐城镇NPC商店", new[] { 4875, 4876, 4916, 4917, 4918, 4919, 4920, 4921, 5652, 5653 });
            return map;
        }

        private static Dictionary<int, ShopCondition> BuildConditions()
        {
            // Extracted from Terraria 1.4.5 Chest.SetupShop special-world-seed and
            // progression branches so players are never misled into expecting a
            // Celebrationmk10 / Remix / FTW shop item in an ordinary world.
            var map = new Dictionary<int, ShopCondition>(32);

            // Princess (Main.tenthAnniversaryWorld: Celebrationmk10 / Zenith seed)
            AddCond(map, 1309, "仅十周年/天顶种子", true);          // 史莱姆法杖
            AddCond(map, 1859, "仅十周年/天顶种子", true);          // 红心灯笼
            AddCond(map, 1358, "仅十周年/天顶种子", true);          // 派对药剂
            AddCond(map, 857, "仅十周年/天顶种子·沙漠", true);      // 沙暴瓶
            AddCond(map, 4144, "仅十周年/天顶种子·血月", true);     // 泰拉魔刃
            AddCond(map, 2584, "仅十周年/天顶种子·肉后海盗后", true); // 海盗法杖
            AddCond(map, 854, "仅十周年/天顶种子·肉后海盗后", true);  // 优惠卡
            AddCond(map, 855, "仅十周年/天顶种子·肉后海盗后", true);  // 幸运币
            AddCond(map, 905, "仅十周年/天顶种子·肉后海盗后", true);  // 钱币枪

            // Skeleton Merchant (Main.remixWorld: Remix / Zenith seed)
            AddCond(map, 517, "仅颠倒/天顶种子·下弦月", true);      // 魔法飞刀
            AddCond(map, 3069, "非颠倒种子·下弦月", false);         // 火花魔棒

            // Merchant (Main.remixWorld: Remix / Zenith seed)
            AddCond(map, 4388, "仅颠倒/天顶种子", true);            // 丛林火把

            // Steampunker (post-Moon Lord / FTW seed)
            AddCond(map, 5392, "击败月亮领主后", false);            // 黄溶液
            AddCond(map, 5393, "击败月亮领主后", false);            // 白溶液
            AddCond(map, 5394, "击败月亮领主后", false);            // 棕溶液
            AddCond(map, 783, "FTW/天顶种子蒸汽朋克人亦售", false); // 深蓝溶液

            // Dryad (Underworld biome)
            AddCond(map, 5214, "位于地狱时出售", false);            // 灰烬草种子

            return map;
        }

        private static void AddCond(Dictionary<int, ShopCondition> map, int itemId, string text, bool specialSeedOnly)
        {
            map[itemId] = new ShopCondition { Text = text, SpecialSeedOnly = specialSeedOnly };
        }

        private static void Register(Dictionary<int, string> map, string vendorName, int[] itemIds)
        {
            for (int i = 0; i < itemIds.Length; i++)
            {
                int id = itemIds[i];
                string existing;
                if (!map.TryGetValue(id, out existing))
                {
                    map[id] = vendorName;
                }
                else if (existing.IndexOf(vendorName, System.StringComparison.Ordinal) < 0)
                {
                    // Keep concise (at most 2 vendors in summary, e.g. "商人 / 骷髅商人商店")
                    if (existing.IndexOf('/') < 0)
                    {
                        string shortPrev = existing.EndsWith("商店", System.StringComparison.Ordinal)
                            ? existing.Substring(0, existing.Length - 2)
                            : existing;
                        map[id] = shortPrev + "/" + vendorName;
                    }
                }
            }
        }
    }
}
