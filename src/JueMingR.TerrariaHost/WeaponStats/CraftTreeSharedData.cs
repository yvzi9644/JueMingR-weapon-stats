using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.FishDropRules;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.IO;
using Terraria.Localization;
using Terraria.ObjectData;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal enum CraftItemCategory : byte
    {
        All = 0,
        Classic = 1,
        Weapon = 2,
        Accessory = 3,
        Armor = 4,
        ToolPotion = 5,
        Material = 6,
        CraftableOnly = 7
    }

    internal struct CraftDropSourceInfo
    {
        internal int NpcId;
        internal string NpcName;
        internal float DropRate;
        internal string ConditionText;
        internal bool IsSpecialSeedOnly;
    }

    internal struct CraftFishingSourceInfo
    {
        internal string ConditionText;
        internal bool IsSpecialSeedOnly;
        internal bool IsQuestFish;
        internal bool IsCrate;
    }

    internal struct CraftShimmerLinkInfo
    {
        internal int ItemId;
        internal int InputCount;
        internal int OutputMin;
        internal int OutputMax;
        internal string ConditionText;
        internal bool IsDecraft;
    }

    internal struct CraftCatalogItemEntry
    {
        internal int ItemId;
        internal string Name;
        internal string NameLower;
        internal string NamePinyinFull;
        internal string NamePinyinInitials;
        internal CraftItemCategory PrimaryCategory;
        internal bool HasRecipe;
    }

    // Shared runtime data service for the QER-style Recipe Explorer and Top-Right Pinned Checklist:
    //   - Lazy bidirectional recipe & Shimmer catalog from Main.recipe + RecipeGroup + ItemID.Sets
    //   - Time-sliced Main.ItemDropsDB drop-source indexer (auto-refreshes per world difficulty)
    //   - Time-sliced all-items encyclopedia index (for instant Chinese/English/#ID search)
    //   - Multi-source owned inventory scanner (Backpack + Armor + Piggy/Safe/Forge/Void + Open/Nearby Chests)
    internal static class CraftTreeSharedData
    {
        private const float NearbyChestRangePx = 37.5f * 16f;

        private static readonly Dictionary<int, string> CuratedObtainHints = new Dictionary<int, string>
        {
            { ItemID.RocketBoots, "哥布林工匠商店 (5金)" },
            { ItemID.HermesBoots, "地下金箱 / 钓鱼木匣·铁匣" },
            { ItemID.FlurryBoots, "雪原地下冰冻箱 / 冰冻匣" },
            { ItemID.SailfishBoots, "钓鱼木匣 / 铁匣" },
            { ItemID.SandBoots, "地下沙漠沙岩箱 / 绿洲匣" },
            { ItemID.Aglet, "地表木箱 / 钓鱼木匣" },
            { ItemID.AnkletoftheWind, "地下丛林常春藤箱 / 丛林匣" },
            { ItemID.IceSkates, "雪原地下冰冻箱 / 冰冻匣" },
            { ItemID.WaterWalkingBoots, "海洋水中箱 / 海洋匣" },
            { ItemID.LavaCharm, "洞穴底层金箱 / 地狱匣 / 微光(岩浆石)" },
            { ItemID.Obsidian, "水与熔岩接触挖掘" },
            { ItemID.MagicMirror, "地下金箱 / 合成" },
            { ItemID.IceMirror, "雪原地下冰冻箱" },
            { ItemID.MagicConch, "地下沙漠沙岩箱 / 绿洲匣" },
            { ItemID.DemonConch, "地狱熔岩钓鱼" },
            { ItemID.FishermansGuide, "渔夫钓鱼任务奖励 / 微光互转" },
            { ItemID.WeatherRadio, "渔夫钓鱼任务奖励 / 微光互转" },
            { ItemID.Sextant, "渔夫钓鱼任务奖励 / 微光互转" },
            { ItemID.Stopwatch, "旅商随机出售 (5金)" },
            { ItemID.DPSMeter, "旅商随机出售 (5金)" },
            { ItemID.LifeformAnalyzer, "旅商随机出售 (5金)" },
            { ItemID.CobaltShield, "地牢上锁金箱 / 地牢匣" },
            { ItemID.Radar, "地表木箱 / 钓鱼木匣" },
            { ItemID.GoldWatch, "桌椅处合成 (金锭+铁链)" },
            { ItemID.PlatinumWatch, "桌椅处合成 (铂金锭+铁链)" },
            { ItemID.EnchantedSword, "剑冢祭坛 / 钓鱼金匣·钛金匣" },
            { ItemID.Starfury, "空岛天域箱 / 天空匣" },
            { ItemID.CopperShortsword, "初始装备 / 铜锭合成" },
            { ItemID.BrickLayer, "旅商随机出售 (10金)" },
            { ItemID.PortableCementMixer, "旅商随机出售 (10金)" },
            { ItemID.ExtendoGrip, "旅商随机出售 (10金)" },
            { ItemID.PaintSprayer, "旅商随机出售 (10金)" },
            { ItemID.AncientChisel, "地下沙漠沙岩箱 / 绿洲匣" },
            { ItemID.TreasureMagnet, "地狱暗影箱 / 黑曜石锁盒" },
            { ItemID.PortableStool, "地表木箱 / 钓鱼木匣" },
            { ItemID.SunStone, "石巨人掉落 (12.5%)" },
            { ItemID.MoonStone, "日食吸血鬼掉落" },
            { ItemID.MoonCharm, "满月狼人掉落" },
            { ItemID.NeptunesShell, "日食水月怪掉落" },
            { ItemID.Terragrim, "剑冢祭坛(1/50替换附魔剑) / [仅十周年·血月]公主商店" },
            { ItemID.SandstorminaBottle, "金字塔箱 / 微光(法老面具) / [仅十周年·沙漠]公主商店" },
            { ItemID.SlimeStaff, "史莱姆极低掉落 / [仅十周年/天顶种子]公主商店" },
            { ItemID.RodofDiscord, "肉后地下神圣混沌元素 (普通0.2% / 十周年种子1%)" },
            { ItemID.MechdusaSummon, "[仅天顶/美杜莎种子] 秘银/山铜砧合成 (机械魔眼+机械蠕虫+机械骷髅头)" },
            { ItemID.WaffleIron, "[仅天顶/美杜莎种子] 机械美杜莎掉落" },
            { ItemID.RodOfHarmony, "击败月亮领主后将混沌传送杖投入微光" },

            // 染料：奇异植物兑换（按原版 Player.GetDyeTraderReward 进度池核对）
            { ItemID.RedAcidDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.BlueAcidDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.MushroomDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.AcidDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.PurpleOozeDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ReflectiveDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ReflectiveGoldDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ReflectiveSilverDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ReflectiveObsidianDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ReflectiveCopperDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ReflectiveMetalDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.NegativeDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.MirageDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },
            { ItemID.ShadowDye, "奇异植物交给染料商兑换 (每次×3 · 奇异植物肉后自然生长)" },

            { ItemID.TwilightDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.HadesDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.GrimDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.BurningHadesDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.ShadowflameHadesDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.PhaseDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.ShiftingSandsDye, "肉后奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.GelDye, "肉后奇异植物交给染料商兑换 (每次×3)" },

            { ItemID.ChlorophyteDye, "击败任意机械Boss后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.LivingFlameDye, "击败任意机械Boss后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.LivingOceanDye, "击败任意机械Boss后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.LivingRainbowDye, "击败任意机械Boss后，奇异植物交给染料商兑换 (每次×3)" },

            { ItemID.WispDye, "击败世纪之花后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.PixieDye, "击败世纪之花后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.UnicornWispDye, "击败世纪之花后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.InfernalWispDye, "击败世纪之花后，奇异植物交给染料商兑换 (每次×3)" },

            { ItemID.MartianArmorDye, "击败火星暴乱后，奇异植物交给染料商兑换 (每次×3)" },
            { ItemID.MidnightRainbowDye, "击败火星暴乱后，奇异植物交给染料商兑换 (每次×3)" },

            { ItemID.DevDye, "击败月亮领主后奇异植物交给染料商兑换 (每次×3) / 专家·大师肉后Boss宝藏袋(开发者套装)" },
            { ItemID.LokisDye, "专家/大师模式肉后Boss宝藏袋(洛基开发者套装附带×3)" },

            // 染料：商店 / Boss / 特殊 / 奇异植物本体
            { ItemID.TeamDye, "染料商商店出售 (仅多人联机 · 1金)" },
            { ItemID.SilverDye, "染料商商店出售 (1金)" },
            { ItemID.BrownDye, "染料商商店出售 (1金)" },
            { ItemID.FogboundDye, "染料商商店出售 (墓地生态 · 1金)" },
            { ItemID.BloodbathDye, "染料商商店出售 (血月期间 · 1金)" },
            { ItemID.HallowBossDye, "光之女皇掉落" },
            { ItemID.ColorOnlyDye, "原版未实装/仅内部物品ID，常规游玩无法获取" },
            { ItemID.StrangePlant1, "肉后在地表草地/泥土等自然生长采集，交给染料商兑换3瓶稀有染料" },
            { ItemID.StrangePlant2, "肉后在地表草地/泥土等自然生长采集，交给染料商兑换3瓶稀有染料" },
            { ItemID.StrangePlant3, "肉后在地表草地/泥土等自然生长采集，交给染料商兑换3瓶稀有染料" },
            { ItemID.StrangePlant4, "肉后在地表草地/泥土等自然生长采集，交给染料商兑换3瓶稀有染料" }
        };

        private static CraftRecipeCatalog recipeCatalog;
        private static bool contextInitialized;
        private static WorldFileData lastWorldData;
        private static int lastWorldId;
        private static int lastWorldSeedMask;
        private static int lastGameMode = -1;
        private static GameCulture lastCulture;

        private static int dropIndexCursor = -66;
        private static bool dropIndexReady;
        private static readonly Dictionary<int, List<CraftDropSourceInfo>> dropSourcesByItem = new Dictionary<int, List<CraftDropSourceInfo>>(512);

        private static bool fishingIndexLoaded;
        private static readonly Dictionary<int, List<CraftFishingSourceInfo>> fishingSourcesByItem = new Dictionary<int, List<CraftFishingSourceInfo>>(256);

        private static bool shimmerIndexLoaded;
        private static readonly Dictionary<int, List<CraftShimmerLinkInfo>> shimmerIncomingByItem = new Dictionary<int, List<CraftShimmerLinkInfo>>(512);
        private static readonly Dictionary<int, List<CraftShimmerLinkInfo>> shimmerOutgoingByItem = new Dictionary<int, List<CraftShimmerLinkInfo>>(2048);

        private static int itemCatalogCursor = 1;
        private static bool itemCatalogReady;
        private static int itemCatalogRevision;
        private static readonly List<CraftCatalogItemEntry> allItems = new List<CraftCatalogItemEntry>(5200);
        private static readonly Dictionary<int, int> tileTypeToItemId = new Dictionary<int, int>(700);
        private static readonly Dictionary<long, int> tileStyleToItemId = new Dictionary<long, int>(2600);
        private static readonly Dictionary<int, int> tileTypeStyleCount = new Dictionary<int, int>(700);
        private static readonly Dictionary<int, int> itemBuyValues = new Dictionary<int, int>(1024);
        private static readonly Item probeItem = new Item();
        private static readonly Dictionary<int, Texture2D> itemIconCache = new Dictionary<int, Texture2D>(256);

        private static bool mainMhInit;
        private static FieldInfo mainMhField;

        private static readonly int[] LunarBrickMoonTargets = { 5408, 5401, 5403, 5402, 5406, 5407, 5405, 5404 };
        private static readonly string[] LunarBrickMoonPhases = { "满月", "亏凸月", "下弦月", "残月", "新月", "蛾眉月", "上弦月", "盈凸月" };

        private sealed class ReferenceIdentityComparer : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object x, object y) { return ReferenceEquals(x, y); }
            int IEqualityComparer<object>.GetHashCode(object obj) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj); }
        }

        private static int ComputeWorldSeedMask()
        {
            int mask = 0;
            if (WorldGen.crimson) mask |= 1 << 0;
            if (Main.remixWorld) mask |= 1 << 1;
            if (Main.getGoodWorld) mask |= 1 << 2;
            if (Main.zenithWorld) mask |= 1 << 3;
            if (Main.drunkWorld) mask |= 1 << 4;
            if (Main.tenthAnniversaryWorld) mask |= 1 << 5;
            if (Main.dontStarveWorld) mask |= 1 << 6;
            if (Main.notTheBeesWorld) mask |= 1 << 7;
            if (Main.noTrapsWorld) mask |= 1 << 8;
            if (Main.skyblockWorld) mask |= 1 << 9;
            return mask;
        }

        // Automatically invalidates runtime caches when switching worlds, special seeds,
        // game mode/difficulty, or active localization language.
        private static void ObserveWorldAndLanguageContext()
        {
            WorldFileData worldData = Main.ActiveWorldFileData;
            int worldId = Main.worldID;
            int seedMask = ComputeWorldSeedMask();
            int mode = Main.GameMode;
            GameCulture culture = LanguageManager.Instance != null ? LanguageManager.Instance.ActiveCulture : null;

            if (!contextInitialized)
            {
                contextInitialized = true;
                lastWorldData = worldData;
                lastWorldId = worldId;
                lastWorldSeedMask = seedMask;
                lastGameMode = mode;
                lastCulture = culture;
                return;
            }

            bool worldChanged = !ReferenceEquals(worldData, lastWorldData) ||
                                worldId != lastWorldId ||
                                seedMask != lastWorldSeedMask ||
                                mode != lastGameMode;
            bool languageChanged = !ReferenceEquals(culture, lastCulture);

            if (!worldChanged && !languageChanged) return;

            lastWorldData = worldData;
            lastWorldId = worldId;
            lastWorldSeedMask = seedMask;
            lastGameMode = mode;
            lastCulture = culture;

            recipeCatalog = null;
            shimmerIndexLoaded = false;
            shimmerIncomingByItem.Clear();
            shimmerOutgoingByItem.Clear();

            dropIndexCursor = -66;
            dropIndexReady = false;
            dropSourcesByItem.Clear();

            if (languageChanged)
            {
                itemCatalogReady = false;
                itemCatalogCursor = 1;
                allItems.Clear();
                tileTypeToItemId.Clear();
                tileStyleToItemId.Clear();
                tileTypeStyleCount.Clear();
                itemCatalogRevision++;
            }
        }

        internal static CraftRecipeCatalog Recipes
        {
            get
            {
                EnsureRecipeCatalogLoaded();
                return recipeCatalog;
            }
        }

        internal static bool DropIndexReady { get { return dropIndexReady; } }
        internal static bool ItemCatalogReady { get { return itemCatalogReady; } }
        internal static int ItemCatalogRevision { get { return itemCatalogRevision; } }
        internal static IReadOnlyList<CraftCatalogItemEntry> AllItems { get { return allItems; } }

        internal static void EnsureRecipeCatalogLoaded()
        {
            ObserveWorldAndLanguageContext();
            if (recipeCatalog != null) return;
            var catalog = new CraftRecipeCatalog();
            catalog.RegisterEquivalenceGroup(CraftTreePlanner.ShellphoneEquivalentIds);

            try
            {
                int[] shim = ItemID.Sets.ShimmerTransformToItem;
                if (shim != null)
                {
                    for (int src = 1; src < shim.Length; src++)
                    {
                        int dst = shim[src];
                        if (dst > 0 && dst != src)
                        {
                            catalog.AddShimmerSource(src, dst);
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                if (Main.recipe != null)
                {
                    int limit = Math.Min(Recipe.numRecipes, Main.recipe.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        Recipe r = Main.recipe[i];
                        if (r == null || r.createItem == null || r.createItem.IsAir || r.createItem.type <= 0) continue;
                        if (r.requiredItem == null) continue;

                        var ings = new List<CraftIngredientSpec>(4);
                        for (int j = 0; j < r.requiredItem.Length; j++)
                        {
                            Item req = r.requiredItem[j];
                            if (req == null || req.IsAir || req.type <= 0 || req.stack <= 0) break;
                            int[] accepted = ResolveAcceptedGroupItems(r, req.type);
                            ings.Add(new CraftIngredientSpec(req.type, req.stack, accepted));
                        }
                        if (ings.Count == 0) continue;
                        if (IsReverseOrCycleRecipe(r, ings)) continue;

                        int outputId = CraftTreePlanner.NormalizeTargetItemId(r.createItem.type);
                        catalog.AddRecipe(new CraftRecipeSpec(
                            outputId,
                            r.createItem.stack,
                            r.requiredTile,
                            ings,
                            r.needWater,
                            r.needHoney,
                            r.needLava,
                            r.needSnowBiome,
                            r.needGraveyardBiome,
                            r.needMechdusa,
                            r.needTorchGodsFavor));
                    }
                }
            }
            catch
            {
            }

            recipeCatalog = catalog;
        }

        internal static void PumpDropDatabaseIndexSlice()
        {
            ObserveWorldAndLanguageContext();
            if (dropIndexReady || Main.ItemDropsDB == null) return;

            try
            {
                int budget = 64;
                var reports = new List<DropRateInfo>(16);
                while (budget-- > 0 && dropIndexCursor < NPCID.Count)
                {
                    int cursor = dropIndexCursor++;
                    if (cursor == 0) continue;
                    // -66 queries global drops; -65..-1 cover vanilla negative NetID variants (Pinky, colored slimes, etc.).
                    bool isGlobal = cursor == -66;
                    int npcId = isGlobal ? int.MinValue : cursor;
                    List<IItemDropRule> rules = Main.ItemDropsDB.GetRulesForNPCID(npcId, isGlobal);
                    if (rules == null || rules.Count == 0) continue;

                    string npcName = isGlobal ? "全局掉落" : Lang.GetNPCNameValue(npcId);
                    if (string.IsNullOrWhiteSpace(npcName)) continue;

                    for (int r = 0; r < rules.Count; r++)
                    {
                        IItemDropRule rule = rules[r];
                        if (rule == null) continue;
                        reports.Clear();
                        rule.ReportDroprates(reports, new DropRateInfoChainFeed(1f));
                        for (int k = 0; k < reports.Count; k++)
                        {
                            DropRateInfo info = reports[k];
                            if (info.itemId <= 0 || info.dropRate <= 0f) continue;
                            bool isSpecialSeedOnly;
                            bool neverTrue;
                            string condText = DescribeDropConditions(info.conditions, out isSpecialSeedOnly, out neverTrue);
                            if (neverTrue) continue;
                            RecordDropSource(info.itemId, npcId, npcName, info.dropRate, condText, isSpecialSeedOnly);
                        }
                    }
                }

                if (dropIndexCursor >= NPCID.Count)
                {
                    dropIndexReady = true;
                }
            }
            catch
            {
                dropIndexReady = true;
            }
        }

        internal static void PumpItemCatalogSlice()
        {
            ObserveWorldAndLanguageContext();
            if (itemCatalogReady) return;
            EnsureRecipeCatalogLoaded();

            int budget = 256;
            bool addedAny = false;
            try
            {
                while (budget-- > 0 && itemCatalogCursor < ItemID.Count)
                {
                    int id = itemCatalogCursor++;
                    // Skip alternate Shellphone runtime forms so Shellphone appears once cleanly
                    if (id == CraftTreePlanner.ItemShellphoneSpawn ||
                        id == CraftTreePlanner.ItemShellphoneOcean ||
                        id == CraftTreePlanner.ItemShellphoneHell ||
                        id == CraftTreePlanner.ItemShellphoneDummy)
                    {
                        continue;
                    }

                    string name = Lang.GetItemNameValue(id);
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    probeItem.SetDefaults(id);
                    if (probeItem.IsAir || probeItem.type <= 0) continue;

                    if (probeItem.value > 0)
                    {
                        itemBuyValues[id] = probeItem.value;
                    }

                    if (probeItem.createTile >= 0)
                    {
                        int ct = probeItem.createTile;
                        int style = probeItem.placeStyle >= 0 ? probeItem.placeStyle : 0;
                        long styleKey = MakeTileStyleKey(ct, style);
                        if (!tileStyleToItemId.ContainsKey(styleKey))
                        {
                            tileStyleToItemId[styleKey] = id;
                            int prevCnt;
                            tileTypeStyleCount.TryGetValue(ct, out prevCnt);
                            tileTypeStyleCount[ct] = prevCnt + 1;
                        }
                        if (!tileTypeToItemId.ContainsKey(ct))
                        {
                            tileTypeToItemId[ct] = id;
                        }
                    }

                    CraftItemCategory cat;
                    if (probeItem.accessory)
                    {
                        cat = CraftItemCategory.Accessory;
                    }
                    else if (probeItem.damage > 0 && probeItem.pick == 0 && probeItem.axe == 0 && probeItem.hammer == 0 && probeItem.ammo == 0)
                    {
                        cat = CraftItemCategory.Weapon;
                    }
                    else if (probeItem.defense > 0 && (probeItem.headSlot >= 0 || probeItem.bodySlot >= 0 || probeItem.legSlot >= 0))
                    {
                        cat = CraftItemCategory.Armor;
                    }
                    else if (probeItem.pick > 0 || probeItem.axe > 0 || probeItem.hammer > 0 ||
                             probeItem.fishingPole > 0 || probeItem.healLife > 0 || probeItem.healMana > 0 || probeItem.buffType > 0)
                    {
                        cat = CraftItemCategory.ToolPotion;
                    }
                    else
                    {
                        cat = CraftItemCategory.Material;
                    }

                    string pyFull;
                    string pyInit;
                    ChinesePinyinHelper.BuildPinyinKeys(name, out pyFull, out pyInit);

                    allItems.Add(new CraftCatalogItemEntry
                    {
                        ItemId = id,
                        Name = name,
                        NameLower = name.ToLowerInvariant(),
                        NamePinyinFull = pyFull,
                        NamePinyinInitials = pyInit,
                        PrimaryCategory = cat,
                        HasRecipe = recipeCatalog != null && recipeCatalog.HasRecipe(id)
                    });
                    addedAny = true;
                }

                if (itemCatalogCursor >= ItemID.Count)
                {
                    itemCatalogReady = true;
                }
            }
            catch
            {
                itemCatalogReady = true;
            }

            if (addedAny)
            {
                itemCatalogRevision++;
            }
        }

        internal static bool TryGetItemForTile(Tile tile, out int itemId)
        {
            itemId = 0;
            if (tile == null || !tile.active()) return false;
            int tileType = tile.type;

            // 1. Exact pure vanilla helpers for containers, dressers, and platforms (work immediately without catalog wait)
            try
            {
                if (tileType == TileID.Containers)
                {
                    itemId = WorldGen.GetItemDrop_Chests(tile.frameX / 36, false);
                    return itemId > 0;
                }
                if (tileType == TileID.Containers2)
                {
                    itemId = WorldGen.GetItemDrop_Chests(tile.frameX / 36, true);
                    return itemId > 0;
                }
                if (tileType == TileID.FakeContainers || tileType == TileID.FakeContainers2)
                {
                    itemId = WorldGen.GetItemDrop_FakeChests(tile.frameX / 36, tileType == TileID.FakeContainers2);
                    return itemId > 0;
                }
                if (tileType == TileID.Dressers)
                {
                    itemId = WorldGen.GetItemDrop_Dressers(tile.frameX / 54);
                    return itemId > 0;
                }
                if (tileType == TileID.Platforms)
                {
                    itemId = WorldGen.GetItemDrop_Platforms(tile.frameY / 18);
                    return itemId > 0;
                }
            }
            catch
            {
            }

            if (!itemCatalogReady)
            {
                // Finish item-to-tile style index on demand when player explicitly invokes world tile hover
                int safety = 40;
                while (!itemCatalogReady && safety-- > 0)
                {
                    PumpItemCatalogSlice();
                }
            }

            // 2. Style-aware lookup for multi-style tiles (tables, chairs, workbenches, torches, banners, statues, etc.)
            int style = TryComputeTilePlaceStyle(tile);
            if (style >= 0 && tileStyleToItemId.TryGetValue(MakeTileStyleKey(tileType, style), out itemId) && itemId > 0)
            {
                return true;
            }

            // 3. Only fall back to base tileType mapping when the tile has a single item style (or style == 0)
            int styleCount;
            tileTypeStyleCount.TryGetValue(tileType, out styleCount);
            if (styleCount <= 1 || style == 0)
            {
                return tileTypeToItemId.TryGetValue(tileType, out itemId) && itemId > 0;
            }

            itemId = 0;
            return false;
        }

        private static long MakeTileStyleKey(int tileType, int placeStyle)
        {
            return ((long)tileType << 16) | (uint)(placeStyle & 0xFFFF);
        }

        private static int TryComputeTilePlaceStyle(Tile tile)
        {
            int tileType = tile.type;
            if (tileType == TileID.Torches)
            {
                return tile.frameY / 22;
            }
            if (tileType == TileID.Banners)
            {
                int col = tile.frameX / 18;
                int row = tile.frameY / 54;
                return row * 111 + col;
            }

            try
            {
                TileObjectData tod = TileObjectData.GetTileData(tileType, 0, 0);
                if (tod != null && tod.CoordinateFullWidth > 0 && tod.CoordinateFullHeight > 0)
                {
                    int styleCol = tile.frameX / tod.CoordinateFullWidth;
                    int styleRow = tile.frameY / tod.CoordinateFullHeight;
                    int wrap = tod.StyleWrapLimit;
                    int rawStyle;
                    if (tod.StyleHorizontal)
                    {
                        rawStyle = (wrap > 0 ? styleRow * wrap : 0) + styleCol;
                    }
                    else
                    {
                        rawStyle = (wrap > 0 ? styleCol * wrap : 0) + styleRow;
                    }
                    int mult = tod.StyleMultiplier;
                    if (mult > 1)
                    {
                        rawStyle /= mult;
                    }
                    return rawStyle >= 0 ? rawStyle : 0;
                }
            }
            catch
            {
            }

            return -1;
        }

        internal static bool TryGetNpcShopSource(int itemId, out string vendorLabel, out string priceText)
        {
            string _;
            bool __;
            return TryGetNpcShopSource(itemId, out vendorLabel, out priceText, out _, out __);
        }

        internal static bool TryGetNpcShopSource(int itemId, out string vendorLabel, out string priceText, out string conditionLabel, out bool isSpecialSeedOnly)
        {
            priceText = string.Empty;
            conditionLabel = string.Empty;
            isSpecialSeedOnly = false;
            if (!VanillaNpcShopCatalog.TryGetVendor(itemId, out vendorLabel, out conditionLabel, out isSpecialSeedOnly))
            {
                return false;
            }

            // Tavernkeep's Old One's Army armor/sentries are bought with Defender Medals (except Ale #353)
            if (string.Equals(vendorLabel, "酒馆老板商店", StringComparison.Ordinal) && itemId != ItemID.Ale)
            {
                priceText = "护卫奖章";
                return true;
            }

            int val;
            if (!itemBuyValues.TryGetValue(itemId, out val))
            {
                try
                {
                    probeItem.SetDefaults(itemId);
                    val = probeItem.value;
                    if (val > 0) itemBuyValues[itemId] = val;
                }
                catch
                {
                    val = 0;
                }
            }

            if (val > 0)
            {
                priceText = VanillaNpcShopCatalog.FormatCoins(val);
            }
            return true;
        }

        internal static bool TryGetDrops(int itemId, out List<CraftDropSourceInfo> drops)
        {
            return dropSourcesByItem.TryGetValue(itemId, out drops) && drops != null && drops.Count > 0;
        }

        internal static bool TryGetContainerSources(int itemId, out List<CraftContainerSourceInfo> sources)
        {
            return VanillaContainerLootCatalog.TryGetSources(itemId, out sources);
        }

        internal static bool TryGetFishingSources(int itemId, out List<CraftFishingSourceInfo> sources)
        {
            EnsureFishingSourcesLoaded();
            return fishingSourcesByItem.TryGetValue(itemId, out sources) && sources != null && sources.Count > 0;
        }

        internal static bool TryGetShimmerIncoming(int itemId, out List<CraftShimmerLinkInfo> list)
        {
            EnsureShimmerIndexLoaded();
            return shimmerIncomingByItem.TryGetValue(itemId, out list) && list != null && list.Count > 0;
        }

        internal static bool TryGetShimmerOutgoing(int itemId, out List<CraftShimmerLinkInfo> list)
        {
            EnsureShimmerIndexLoaded();
            return shimmerOutgoingByItem.TryGetValue(itemId, out list) && list != null && list.Count > 0;
        }

        internal static bool TryGetCuratedHint(int itemId, out string hint)
        {
            return CuratedObtainHints.TryGetValue(itemId, out hint);
        }

        internal static string BuildSourceSummary(CraftMissingLeaf leaf, out Color color)
        {
            if (leaf.ShimmerSourceItemId > 0)
            {
                color = new Color(224, 148, 255);
                return "✦微光:" + GetItemName(leaf.ShimmerSourceItemId);
            }

            string curated;
            if (TryGetCuratedHint(leaf.ItemId, out curated))
            {
                color = new Color(255, 214, 134);
                return curated;
            }

            string shopVendor;
            string shopPrice;
            string shopCond;
            bool isSpecialSeedShop;
            bool hasShop = TryGetNpcShopSource(leaf.ItemId, out shopVendor, out shopPrice, out shopCond, out isSpecialSeedShop);
            bool isPrincessOnly = hasShop && string.Equals(shopVendor, "公主商店", StringComparison.Ordinal);

            // Regular NPC shop items take priority, while special-world-seed-only shop entries
            // never eclipse ordinary-world drops, crates/bags, or fishing sources.
            if (hasShop && !isPrincessOnly && !isSpecialSeedShop)
            {
                color = new Color(255, 214, 134);
                return string.IsNullOrEmpty(shopCond) ? shopVendor : (shopVendor + " [" + shopCond + "]");
            }

            List<CraftDropSourceInfo> drops;
            bool hasDrops = TryGetDrops(leaf.ItemId, out drops);
            if (hasDrops && !drops[0].IsSpecialSeedOnly)
            {
                CraftDropSourceInfo top = drops[0];
                color = new Color(138, 224, 255);
                string text = top.NpcName + " " + FormatRatePercent(top.DropRate);
                if (!string.IsNullOrEmpty(top.ConditionText)) text += " [" + top.ConditionText + "]";
                if (drops.Count > 1) text += " 等";
                return text;
            }

            List<CraftContainerSourceInfo> containers;
            bool hasContainers = TryGetContainerSources(leaf.ItemId, out containers);
            if (hasContainers && !containers[0].IsSpecialSeedOnly)
            {
                CraftContainerSourceInfo c = containers[0];
                color = new Color(172, 236, 178);
                string text = "开:" + GetItemName(c.SourceItemId);
                if (containers.Count > 1) text += " 等";
                return text;
            }

            List<CraftFishingSourceInfo> fishing;
            bool hasFishing = TryGetFishingSources(leaf.ItemId, out fishing);
            if (hasFishing && !fishing[0].IsSpecialSeedOnly)
            {
                CraftFishingSourceInfo f = fishing[0];
                color = new Color(122, 222, 255);
                return "钓鱼:" + f.ConditionText;
            }

            if (hasDrops)
            {
                CraftDropSourceInfo top = drops[0];
                color = new Color(255, 196, 112);
                string text = top.NpcName + " " + FormatRatePercent(top.DropRate);
                if (!string.IsNullOrEmpty(top.ConditionText)) text += " [" + top.ConditionText + "]";
                if (drops.Count > 1) text += " 等";
                return text;
            }

            if (hasShop)
            {
                color = isSpecialSeedShop ? new Color(255, 196, 112) : new Color(255, 214, 134);
                return string.IsNullOrEmpty(shopCond) ? shopVendor : (shopVendor + " [" + shopCond + "]");
            }

            if (hasContainers)
            {
                CraftContainerSourceInfo c = containers[0];
                color = new Color(255, 196, 112);
                string text = "开:" + GetItemName(c.SourceItemId);
                if (!string.IsNullOrEmpty(c.ConditionText)) text += " [" + c.ConditionText + "]";
                return text;
            }

            if (hasFishing)
            {
                CraftFishingSourceInfo f = fishing[0];
                color = new Color(255, 196, 112);
                return "钓鱼:" + f.ConditionText;
            }

            List<CraftShimmerLinkInfo> shimIn;
            if (TryGetShimmerIncoming(leaf.ItemId, out shimIn))
            {
                CraftShimmerLinkInfo s = shimIn[0];
                color = new Color(224, 148, 255);
                string text = "微光:" + GetItemName(s.ItemId);
                if (!string.IsNullOrEmpty(s.ConditionText)) text += " [" + s.ConditionText + "]";
                return text;
            }

            color = new Color(184, 196, 220);
            return dropIndexReady ? "宝箱/采集/事件" : "索引掉落中...";
        }

        internal static void ScanOwnedItems(Player player, Dictionary<int, int> counts)
        {
            counts.Clear();
            if (player == null) return;

            AccumulateArray(player.inventory, 58, counts);
            AccumulateArray(player.armor, 20, counts);
            if (player.bank != null) AccumulateArray(player.bank.item, 40, counts);
            if (player.bank2 != null) AccumulateArray(player.bank2.item, 40, counts);
            if (player.bank3 != null) AccumulateArray(player.bank3.item, 40, counts);
            if (player.bank4 != null) AccumulateArray(player.bank4.item, 40, counts);

            int openChestIdx = player.chest;
            if (openChestIdx >= 0 && Main.chest != null && openChestIdx < Main.chest.Length && Main.chest[openChestIdx] != null)
            {
                AccumulateArray(Main.chest[openChestIdx].item, 40, counts);
            }

            if (Main.chest != null)
            {
                Vector2 pCenter = player.Center;
                float maxDistSq = NearbyChestRangePx * NearbyChestRangePx;
                int limit = Math.Min(Main.maxChests, Main.chest.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (i == openChestIdx) continue;
                    Chest c = Main.chest[i];
                    if (c == null || c.item == null) continue;
                    float dx = (c.x + 1f) * 16f - pCenter.X;
                    float dy = (c.y + 1f) * 16f - pCenter.Y;
                    if (dx * dx + dy * dy <= maxDistSq)
                    {
                        AccumulateArray(c.item, 40, counts);
                    }
                }
            }
        }

        internal static int CountOwned(Dictionary<int, int> owned, int itemId, int[] acceptedIds = null)
        {
            if (owned == null || itemId <= 0) return 0;
            int total = 0;
            int v;
            if (owned.TryGetValue(itemId, out v)) total += v;

            int[] eq = Recipes.GetEquivalentIds(itemId);
            if (eq != null)
            {
                for (int i = 0; i < eq.Length; i++)
                {
                    if (eq[i] != itemId && owned.TryGetValue(eq[i], out v)) total += v;
                }
            }

            if (acceptedIds != null)
            {
                for (int i = 0; i < acceptedIds.Length; i++)
                {
                    if (acceptedIds[i] != itemId && owned.TryGetValue(acceptedIds[i], out v)) total += v;
                }
            }
            return total;
        }

        internal static string GetItemName(int itemId)
        {
            if (itemId <= 0) return "未知物品";
            string name = Lang.GetItemNameValue(itemId);
            return string.IsNullOrEmpty(name) ? ("#" + itemId.ToString(CultureInfo.InvariantCulture)) : name;
        }

        internal static string FormatRatePercent(float rate)
        {
            float pct = rate * 100f;
            if (pct >= 10f) return pct.ToString("0.#", CultureInfo.InvariantCulture) + "%";
            if (pct >= 1f) return pct.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            return pct.ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        internal static string ResolveStationName(int tileId)
        {
            if (tileId < 0) return "徒手";
            switch (tileId)
            {
                case TileID.WorkBenches: return "工作台";
                case TileID.Furnaces: return "熔炉";
                case TileID.Anvils: return "铁/铅砧";
                case TileID.Bottles: return "放置的瓶子";
                case TileID.Sawmill: return "锯木机";
                case TileID.Loom: return "织布机";
                case TileID.Tables: return "桌子";
                case TileID.Chairs: return "椅子";
                case TileID.CookingPots: return "烹饪锅";
                case TileID.TinkerersWorkbench: return "工匠作坊";
                case TileID.ImbuingStation: return "灌注站";
                case TileID.DemonAltar: return "恶魔/猩红祭坛";
                case TileID.Hellforge: return "地狱熔炉";
                case TileID.MythrilAnvil: return "秘银/山铜砧";
                case TileID.AdamantiteForge: return "精金/钛金熔炉";
                case TileID.Bookcases: return "书架";
                case TileID.CrystalBall: return "水晶球";
                case TileID.Autohammer: return "自动锤炼机";
                case TileID.HeavyWorkBench: return "重型工作台";
                case TileID.AlchemyTable: return "炼药桌";
                case TileID.LunarCraftingStation: return "远古操纵机";
                case TileID.SkyMill: return "天磨";
                case TileID.Solidifier: return "固化机";
                case TileID.Blendomatic: return "搅拌机";
                case TileID.MeatGrinder: return "绞肉机";
                case TileID.DyeVat: return "染缸";
                default: return "制作站#" + tileId.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal static string FormatRecipeConditions(CraftRecipeSpec recipe)
        {
            if (recipe == null) return string.Empty;
            var parts = new List<string>(3);
            string st = ResolveStationName(recipe.RequiredTileId);
            if (!string.IsNullOrEmpty(st)) parts.Add(st);
            if (recipe.NeedWater) parts.Add("近水");
            if (recipe.NeedHoney) parts.Add("近蜂蜜");
            if (recipe.NeedLava) parts.Add("近熔岩");
            if (recipe.NeedSnow) parts.Add("雪原");
            if (recipe.NeedGraveyard) parts.Add("墓地灵雾");
            if (recipe.NeedMechdusa) parts.Add("天顶/美杜莎特殊种子");
            if (recipe.NeedTorchGodsFavor) parts.Add("火把神的恩赐");
            return string.Join(" · ", parts.ToArray());
        }

        internal static void DrawItemSprite(SpriteBatch batch, int itemId, float x, float y, float boxSize, float alpha = 1f)
        {
            if (itemId <= 0 || TextureAssets.Item == null || itemId >= TextureAssets.Item.Length) return;
            Texture2D tex;
            if (!itemIconCache.TryGetValue(itemId, out tex) || tex == null || tex.IsDisposed)
            {
                try
                {
                    Main.instance.LoadItem(itemId);
                    tex = TextureAssets.Item[itemId]?.Value;
                }
                catch
                {
                    tex = null;
                }
                itemIconCache[itemId] = tex;
            }
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0) return;

            float scale = Math.Min(boxSize / tex.Width, boxSize / tex.Height);
            if (scale > 1.0f) scale = 1.0f;
            float dw = tex.Width * scale;
            float dh = tex.Height * scale;
            Vector2 pos = new Vector2((float)Math.Round(x + (boxSize - dw) * 0.5f), (float)Math.Round(y + (boxSize - dh) * 0.5f));
            batch.Draw(tex, pos, null, Color.White * alpha, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        internal static int ReadVanillaMinimapOffset()
        {
            if (!mainMhInit)
            {
                mainMhInit = true;
                try
                {
                    mainMhField = typeof(Main).GetField("mH", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                }
                catch
                {
                }
            }
            try
            {
                if (mainMhField != null)
                {
                    return (int)mainMhField.GetValue(null);
                }
            }
            catch
            {
            }
            return (Main.mapEnabled && !Main.mapFullscreen && Main.mapStyle == 1) ? 256 : 0;
        }

        private static void AccumulateArray(Item[] items, int maxLen, Dictionary<int, int> counts)
        {
            if (items == null) return;
            int lim = Math.Min(maxLen, items.Length);
            for (int i = 0; i < lim; i++)
            {
                Item it = items[i];
                if (it == null || it.IsAir || it.type <= 0 || it.stack <= 0) continue;
                int prev;
                counts.TryGetValue(it.type, out prev);
                counts[it.type] = prev + it.stack;
            }
        }

        private static bool IsReverseOrCycleRecipe(Recipe r, List<CraftIngredientSpec> ings)
        {
            if (ings.Count != 1) return false;
            Item req = r.requiredItem[0];
            if (req == null) return false;

            if (req.createWall > 0) return true;
            if (req.createTile >= 0 && req.createTile < TileID.Sets.Platforms.Length && TileID.Sets.Platforms[req.createTile])
            {
                return true;
            }

            int outNorm = CraftTreePlanner.NormalizeTargetItemId(r.createItem.type);
            int inNorm = CraftTreePlanner.NormalizeTargetItemId(req.type);
            if (outNorm == inNorm) return true;

            if (r.createItem.type == ItemID.Obsidian && req.stack > 1) return true;

            return false;
        }

        private static int[] ResolveAcceptedGroupItems(Recipe r, int reqItemId)
        {
            if (r.acceptedGroups == null || RecipeGroup.recipeGroups == null) return null;
            for (int g = 0; g < r.acceptedGroups.Length; g++)
            {
                int groupId = r.acceptedGroups[g];
                if (groupId < 0) continue;
                RecipeGroup grp;
                if (RecipeGroup.recipeGroups.TryGetValue(groupId, out grp) && grp != null &&
                    grp.ValidItems != null && grp.ValidItems.Contains(reqItemId))
                {
                    if (grp.Items != null && grp.Items.Count > 1)
                    {
                        return grp.Items.ToArray();
                    }
                }
            }
            return null;
        }

        internal static string DescribeSingleDropCondition(IItemDropRuleCondition condition, out bool isSpecialSeedOnly, out bool isNeverTrue)
        {
            isSpecialSeedOnly = false;
            isNeverTrue = false;
            if (condition == null) return string.Empty;

            string typeName = condition.GetType().Name;
            switch (typeName)
            {
                case "NeverTrue":
                    isNeverTrue = true;
                    return string.Empty;
                case "NotFromStatue":
                case "LegacyHack_IsABoss":
                case "DropExtraGel":
                case "NotDropExtraGel":
                case "MechanicalBossesDummyCondition":
                    return string.Empty;

                // Special World Seeds (特殊世界种子)
                case "TenthAnniversaryIsUp":
                    isSpecialSeedOnly = true;
                    return "十周年/天顶种子";
                case "TenthAnniversaryIsNotUp":
                    return "非十周年种子";
                case "RemixSeed":
                    isSpecialSeedOnly = true;
                    return "颠倒/天顶种子";
                case "RemixSeedEasymode":
                    isSpecialSeedOnly = true;
                    return "颠倒种子·肉前";
                case "RemixSeedHardmode":
                    isSpecialSeedOnly = true;
                    return "颠倒种子·肉后";
                case "NotRemixSeed":
                    return "普通世界(非颠倒)";
                case "NotRemixSeedEasymode":
                    return "普通世界·肉前";
                case "NotRemixSeedHardmode":
                    return "普通世界·肉后";
                case "DontStarveIsUp":
                    isSpecialSeedOnly = true;
                    return "饥荒/天顶种子";
                case "DontStarveIsNotUp":
                    return "非饥荒种子";
                case "MechdusaKill":
                    isSpecialSeedOnly = true;
                    return "天顶/美杜莎种子";
                case "SkyblockIsUp":
                    isSpecialSeedOnly = true;
                    return "空岛种子";
                case "SkyblockIsUpNoSickle":
                    isSpecialSeedOnly = true;
                    return "空岛种子(未持镰刀)";
                case "SkyblockIsNotUp":
                    return "非空岛种子";
                case "EyeOfCthulhuDefeatedAndNoAltarsInWorld":
                    isSpecialSeedOnly = true;
                    return "无祭坛/空岛世界·克眼后";

                // Difficulty / Progression / Events / Biomes
                case "IsExpert":
                case "LegacyHack_IsBossAndExpert":
                    return "专家及以上";
                case "NotExpert":
                case "LegacyHack_IsBossAndNotExpert":
                    return "经典模式";
                case "IsMasterMode":
                    return "大师模式";
                case "NotMasterMode":
                    return "非大师模式";
                case "IsHardmode":
                    return "困难模式(肉后)";
                case "Easymode":
                    return "困难模式前(肉前)";
                case "BeatAnyMechBoss":
                    return "击败任一机械Boss后";
                case "DownedAllMechBosses":
                    return "击败全部机械Boss后";
                case "DownedPlantera":
                    return "击败世纪之花后";
                case "FirstTimeKillingPlantera":
                    return "首次击败世纪之花";
                case "EmpressOfLightIsGenuinelyEnraged":
                    return "白天暴怒光之女皇";
                case "IsBloodMoonAndNotFromStatue":
                    return "血月";
                case "IsCorruption":
                    return "腐化世界";
                case "IsCorruptionAndNotExpert":
                    return "腐化世界·经典";
                case "IsCrimson":
                    return "猩红世界";
                case "IsCrimsonAndNotExpert":
                    return "猩红世界·经典";
                case "IsPumpkinMoon":
                case "PumpkinMoonDropGateForTrophies":
                case "PumpkinMoonDropGatingChance":
                    return "南瓜月";
                case "FrostMoonDropGateForTrophies":
                case "FrostMoonDropGatingChance":
                    return "霜月";
                case "IsChristmas":
                case "XmasPresentDrop":
                    return "圣诞节期间";
                case "HalloweenGoodieBagDrop":
                case "HalloweenWeapons":
                    return "万圣节期间";
                case "WindyEnoughForKiteDrops":
                    return "大风天";
                case "CorruptKeyCondition":
                    return "肉后腐化群系";
                case "CrimsonKeyCondition":
                    return "肉后猩红群系";
                case "HallowKeyCondition":
                    return "肉后神圣群系";
                case "JungleKeyCondition":
                    return "肉后丛林群系";
                case "FrozenKeyCondition":
                    return "肉后雪原群系";
                case "DesertKeyCondition":
                    return "肉后沙漠群系";
                case "SoulOfLight":
                    return "肉后地下神圣";
                case "SoulOfNight":
                    return "肉后地下腐化/猩红";
                case "PirateMap":
                    return "肉后海洋群系";
                case "LivingFlames":
                    return "肉后地狱";
                case "YoyoCascade":
                    return "骷髅王后·地狱";
                case "YoyosAmarok":
                    return "肉后雪原群系";
                case "YoyosHelFire":
                    return "肉后洞穴/地狱";
                case "YoyosKraken":
                    return "世纪之花后·地牢";
                case "YoyosYelets":
                    return "任一机械Boss后·丛林";
                case "MissingTwin":
                    return "击败双子魔眼另一只后";
                case "RedHatSkeletron":
                    return "特定条件(红帽服装商)";
                case "PlayerNeedsHealing":
                    return "玩家未满血时";
            }

            try
            {
                string desc = condition.GetConditionDescription();
                if (!string.IsNullOrWhiteSpace(desc))
                {
                    return desc.Trim();
                }
            }
            catch
            {
            }

            return string.Empty;
        }

        internal static string DescribeDropConditions(List<IItemDropRuleCondition> conditions, out bool isSpecialSeedOnly, out bool isNeverTrue)
        {
            isSpecialSeedOnly = false;
            isNeverTrue = false;
            if (conditions == null || conditions.Count == 0) return string.Empty;

            var parts = new List<string>(conditions.Count);
            for (int i = 0; i < conditions.Count; i++)
            {
                bool seedFlag;
                bool neverFlag;
                string part = DescribeSingleDropCondition(conditions[i], out seedFlag, out neverFlag);
                if (neverFlag)
                {
                    isNeverTrue = true;
                    return string.Empty;
                }
                if (seedFlag) isSpecialSeedOnly = true;
                if (!string.IsNullOrEmpty(part) && !parts.Contains(part))
                {
                    parts.Add(part);
                }
            }
            return parts.Count == 0 ? string.Empty : string.Join(" · ", parts.ToArray());
        }

        private static int CompareDropSources(CraftDropSourceInfo a, CraftDropSourceInfo b)
        {
            // Normal-world drops always sort ahead of special-world-seed-only drops so
            // summary views and top lines never hide ordinary-world drop rates.
            int seedCmp = a.IsSpecialSeedOnly.CompareTo(b.IsSpecialSeedOnly);
            if (seedCmp != 0) return seedCmp;
            int rateCmp = b.DropRate.CompareTo(a.DropRate);
            if (rateCmp != 0) return rateCmp;
            return string.CompareOrdinal(a.ConditionText ?? string.Empty, b.ConditionText ?? string.Empty);
        }

        private static void RecordDropSource(int itemId, int npcId, string npcName, float dropRate, string conditionText, bool isSpecialSeedOnly)
        {
            conditionText = conditionText ?? string.Empty;
            List<CraftDropSourceInfo> list;
            if (!dropSourcesByItem.TryGetValue(itemId, out list))
            {
                list = new List<CraftDropSourceInfo>(6);
                dropSourcesByItem[itemId] = list;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].NpcName, npcName, StringComparison.Ordinal) &&
                    string.Equals(list[i].ConditionText ?? string.Empty, conditionText, StringComparison.Ordinal))
                {
                    if (dropRate > list[i].DropRate)
                    {
                        list[i] = new CraftDropSourceInfo
                        {
                            NpcId = npcId,
                            NpcName = npcName,
                            DropRate = dropRate,
                            ConditionText = conditionText,
                            IsSpecialSeedOnly = isSpecialSeedOnly
                        };
                        list.Sort(CompareDropSources);
                    }
                    return;
                }
            }

            list.Add(new CraftDropSourceInfo
            {
                NpcId = npcId,
                NpcName = npcName,
                DropRate = dropRate,
                ConditionText = conditionText,
                IsSpecialSeedOnly = isSpecialSeedOnly
            });
            list.Sort(CompareDropSources);
            if (list.Count > 12)
            {
                list.RemoveRange(12, list.Count - 12);
            }
        }

        private static void EnsureFishingSourcesLoaded()
        {
            if (fishingIndexLoaded) return;
            fishingIndexLoaded = true;

            try
            {
                var list = new FishDropRuleList();
                var populator = new GameContentFishDropPopulator(list);
                populator.Populate();

                FieldInfo rulesField = typeof(FishDropRuleList).GetField("_rules", BindingFlags.NonPublic | BindingFlags.Instance);
                if (rulesField == null) return;
                var rules = rulesField.GetValue(list) as List<FishDropRule>;
                if (rules == null || rules.Count == 0) return;

                var condFieldNames = new Dictionary<object, string>(48, new ReferenceIdentityComparer());
                FieldInfo[] popFields = typeof(AFishDropRulePopulator).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                for (int i = 0; i < popFields.Length; i++)
                {
                    if (!typeof(AFishingCondition).IsAssignableFrom(popFields[i].FieldType)) continue;
                    object val = popFields[i].GetValue(populator);
                    if (val != null && !condFieldNames.ContainsKey(val))
                    {
                        condFieldNames[val] = popFields[i].Name;
                    }
                }

                for (int r = 0; r < rules.Count; r++)
                {
                    FishDropRule rule = rules[r];
                    if (rule == null || rule.PossibleItems == null || rule.PossibleItems.Length == 0) continue;

                    bool isSpecialSeedOnly;
                    bool isQuestFish;
                    bool isCrate;
                    string condText = DescribeFishingConditions(rule.Conditions, condFieldNames, out isSpecialSeedOnly, out isQuestFish, out isCrate);

                    for (int k = 0; k < rule.PossibleItems.Length; k++)
                    {
                        int itemId = rule.PossibleItems[k];
                        if (itemId <= 0) continue;
                        RecordFishingSource(itemId, condText, isSpecialSeedOnly, isQuestFish, isCrate);
                    }
                }
            }
            catch
            {
            }
        }

        private static string DescribeFishingConditions(
            AFishingCondition[] conditions,
            Dictionary<object, string> fieldNames,
            out bool isSpecialSeedOnly,
            out bool isQuestFish,
            out bool isCrate)
        {
            isSpecialSeedOnly = false;
            isQuestFish = false;
            isCrate = false;

            if (conditions == null || conditions.Length == 0)
            {
                return "普通水域";
            }

            var parts = new List<string>(conditions.Length);
            bool hasLava = false;
            for (int i = 0; i < conditions.Length; i++)
            {
                AFishingCondition c = conditions[i];
                if (c == null) continue;
                string fieldName;
                if (fieldNames.TryGetValue(c, out fieldName) && string.Equals(fieldName, "InLava", StringComparison.Ordinal))
                {
                    hasLava = true;
                    break;
                }
            }

            for (int i = 0; i < conditions.Length; i++)
            {
                AFishingCondition c = conditions[i];
                if (c == null) continue;

                string label = string.Empty;
                string fieldName;
                if (fieldNames.TryGetValue(c, out fieldName))
                {
                    switch (fieldName)
                    {
                        case "InLava": label = "熔岩"; break;
                        case "CanFishInLava": label = hasLava ? string.Empty : "需熔岩钓具"; break;
                        case "InHoney": label = "蜂蜜"; break;
                        case "HardMode": label = "困难模式(肉后)"; break;
                        case "EarlyMode": label = "困难模式前(肉前)"; break;
                        case "Crate": isCrate = true; label = "宝匣"; break;
                        case "Junk": label = "低渔力垃圾"; break;
                        case "BloodMoon": label = "血月"; break;
                        case "Remix": isSpecialSeedOnly = true; label = "颠倒/天顶种子"; break;
                        case "RemixOcean": isSpecialSeedOnly = true; label = "颠倒种子·海洋"; break;
                        case "OriginalOcean":
                        case "Ocean": label = "海洋"; break;
                        case "Beach": label = "海滩"; break;
                        case "Dungeon": label = "地牢"; break;
                        case "Hallow": label = "神圣"; break;
                        case "Corruption": label = "腐化"; break;
                        case "Crimson": label = "猩红"; break;
                        case "Jungle": label = "丛林"; break;
                        case "Snow":
                        case "TrueSnow": label = "雪原"; break;
                        case "Desert":
                        case "TrueDesert": label = "沙漠"; break;
                        case "RolledHallowDesert": label = "神圣沙漠"; break;
                        case "GlowingMushrooms": label = "发光蘑菇"; break;
                        case "Height0": label = "太空"; break;
                        case "Height1": label = "地表"; break;
                        case "Height2": label = "地下"; break;
                        case "Height3": label = "洞穴"; break;
                        case "Height1And2": label = "地表/地下"; break;
                        case "HeightAbove1":
                        case "HeightAboveAnd1": label = "太空/地表"; break;
                        case "HeightUnder2": label = "地下/洞穴"; break;
                        case "HeightAbove2": label = "地表以上"; break;
                        case "UnderRockLayer": label = "洞穴层"; break;
                        case "Water1000": label = "大水域"; break;
                        case "AnyEnemies":
                        case "DidNotUseCombatBook":
                            label = string.Empty;
                            break;
                    }
                }
                else
                {
                    string typeName = c.GetType().Name;
                    if (string.Equals(typeName, "QuestFishCondition", StringComparison.Ordinal))
                    {
                        isQuestFish = true;
                        label = "渔夫任务鱼";
                    }
                    else if (string.Equals(typeName, "QuestFishConditionRemix", StringComparison.Ordinal))
                    {
                        isQuestFish = true;
                        isSpecialSeedOnly = true;
                        label = "颠倒种子·渔夫任务鱼";
                    }
                }

                if (!string.IsNullOrEmpty(label) && !parts.Contains(label))
                {
                    parts.Add(label);
                }
            }

            return parts.Count == 0 ? "普通水域" : string.Join(" · ", parts.ToArray());
        }

        private static void RecordFishingSource(int itemId, string conditionText, bool isSpecialSeedOnly, bool isQuestFish, bool isCrate)
        {
            List<CraftFishingSourceInfo> list;
            if (!fishingSourcesByItem.TryGetValue(itemId, out list))
            {
                list = new List<CraftFishingSourceInfo>(4);
                fishingSourcesByItem[itemId] = list;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].ConditionText, conditionText, StringComparison.Ordinal))
                {
                    return;
                }
            }

            list.Add(new CraftFishingSourceInfo
            {
                ConditionText = conditionText,
                IsSpecialSeedOnly = isSpecialSeedOnly,
                IsQuestFish = isQuestFish,
                IsCrate = isCrate
            });
            list.Sort((a, b) =>
            {
                int seedCmp = a.IsSpecialSeedOnly.CompareTo(b.IsSpecialSeedOnly);
                if (seedCmp != 0) return seedCmp;
                return string.CompareOrdinal(a.ConditionText ?? string.Empty, b.ConditionText ?? string.Empty);
            });
            if (list.Count > 8)
            {
                list.RemoveRange(8, list.Count - 8);
            }
        }

        private static void EnsureShimmerIndexLoaded()
        {
            ObserveWorldAndLanguageContext();
            if (shimmerIndexLoaded) return;
            shimmerIndexLoaded = true;

            try
            {
                Dictionary<int, Item> samples = ContentSamples.ItemsByType;
                for (int itemId = 1; itemId < ItemID.Count; itemId++)
                {
                    Item sample = null;
                    if (samples != null)
                    {
                        samples.TryGetValue(itemId, out sample);
                    }
                    if (sample == null || sample.type != itemId || sample.IsAir)
                    {
                        probeItem.SetDefaults(itemId);
                        if (probeItem.IsAir || probeItem.type != itemId) continue;
                        sample = probeItem;
                    }

                    int equivalent = sample.GetShimmerEquivalentType();
                    if (equivalent <= 0 || equivalent >= ItemID.Count) continue;
                    if (ItemID.Sets.CommonCoin != null && equivalent < ItemID.Sets.CommonCoin.Length && ItemID.Sets.CommonCoin[equivalent])
                    {
                        continue;
                    }

                    bool postMl = ItemID.Sets.ShimmerPostMoonlord != null &&
                                  equivalent < ItemID.Sets.ShimmerPostMoonlord.Length &&
                                  ItemID.Sets.ShimmerPostMoonlord[equivalent];
                    string lockPrefix = postMl ? "需击败月亮领主后" : string.Empty;

                    // Moon-phase Shimmer transmutation for Lunar Brick (#3461)
                    if (equivalent == 3461)
                    {
                        for (int m = 0; m < LunarBrickMoonTargets.Length; m++)
                        {
                            string phaseCond = "月相: " + LunarBrickMoonPhases[m];
                            RecordShimmerLink(shimmerOutgoingByItem, itemId, LunarBrickMoonTargets[m], 1, 1, 1, phaseCond, false);
                            RecordShimmerLink(shimmerIncomingByItem, LunarBrickMoonTargets[m], itemId, 1, 1, 1, phaseCond, false);
                        }
                        continue;
                    }

                    // Direct Shimmer transmutation (takes precedence over decrafting in vanilla)
                    int target = ShimmerTransforms.GetTransformToItem(equivalent);
                    if (target > 0 && target != itemId)
                    {
                        RecordShimmerLink(shimmerOutgoingByItem, itemId, target, 1, 1, 1, lockPrefix, false);
                        RecordShimmerLink(shimmerIncomingByItem, target, itemId, 1, 1, 1, lockPrefix, false);
                        continue;
                    }

                    // Non-decraftable special Shimmer items (Queen Slime Balloon, Slime Crown, critter/NPC releases)
                    if (sample.type == 4986 || sample.type == 560 || sample.makeNPC > 0) continue;

                    // Vanilla Shimmer Decrafting
                    int decraftIdx = ShimmerTransforms.GetDecraftingRecipeIndex(sample.GetShimmerEquivalentType(true));
                    if (decraftIdx < 0 || Main.recipe == null || decraftIdx >= Recipe.numRecipes || decraftIdx >= Main.recipe.Length)
                    {
                        continue;
                    }
                    Recipe recipe = Main.recipe[decraftIdx];
                    if (recipe == null || recipe.notDecraftable) continue;

                    var condParts = new List<string>(3);
                    if (postMl) condParts.Add("需击败月亮领主后");
                    if (ShimmerTransforms.RecipeSets.PostSkeletron != null &&
                        decraftIdx < ShimmerTransforms.RecipeSets.PostSkeletron.Length &&
                        ShimmerTransforms.RecipeSets.PostSkeletron[decraftIdx])
                    {
                        condParts.Add("需击败骷髅王后");
                    }
                    if (ShimmerTransforms.RecipeSets.PostGolem != null &&
                        decraftIdx < ShimmerTransforms.RecipeSets.PostGolem.Length &&
                        ShimmerTransforms.RecipeSets.PostGolem[decraftIdx])
                    {
                        condParts.Add("需击败石巨人后");
                    }
                    if (recipe.alchemy) condParts.Add("炼药台随机返还");
                    string decraftCond = condParts.Count == 0 ? string.Empty : string.Join(" · ", condParts.ToArray());

                    int inCount = recipe.createItem != null && recipe.createItem.stack > 0 ? recipe.createItem.stack : 1;

                    if (recipe.customShimmerResults != null && recipe.customShimmerResults.Count > 0)
                    {
                        for (int k = 0; k < recipe.customShimmerResults.Count; k++)
                        {
                            Item res = recipe.customShimmerResults[k];
                            if (res == null || res.IsAir || res.type <= 0) continue;
                            int outMin = recipe.alchemy ? 0 : res.stack;
                            RecordShimmerLink(shimmerOutgoingByItem, itemId, res.type, inCount, outMin, res.stack, decraftCond, true);
                            RecordShimmerLink(shimmerIncomingByItem, res.type, itemId, inCount, outMin, res.stack, decraftCond, true);
                        }
                    }
                    else if (recipe.requiredItemQuickLookup != null)
                    {
                        for (int k = 0; k < recipe.requiredItemQuickLookup.Length; k++)
                        {
                            Recipe.RequiredItemEntry entry = recipe.requiredItemQuickLookup[k];
                            if (entry.stack <= 0) break;
                            int resId = entry.IsRecipeGroup && entry.RecipeGroup != null
                                ? entry.RecipeGroup.DecraftItemId
                                : entry.itemIdOrRecipeGroup;
                            if (resId <= 0) continue;
                            int outMin = recipe.alchemy ? 0 : entry.stack;
                            RecordShimmerLink(shimmerOutgoingByItem, itemId, resId, inCount, outMin, entry.stack, decraftCond, true);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static void RecordShimmerLink(
            Dictionary<int, List<CraftShimmerLinkInfo>> map,
            int keyItemId,
            int linkItemId,
            int inputCount,
            int outputMin,
            int outputMax,
            string conditionText,
            bool isDecraft)
        {
            if (keyItemId <= 0 || linkItemId <= 0) return;
            conditionText = conditionText ?? string.Empty;
            List<CraftShimmerLinkInfo> list;
            if (!map.TryGetValue(keyItemId, out list))
            {
                list = new List<CraftShimmerLinkInfo>(4);
                map[keyItemId] = list;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].ItemId == linkItemId &&
                    list[i].IsDecraft == isDecraft &&
                    string.Equals(list[i].ConditionText ?? string.Empty, conditionText, StringComparison.Ordinal))
                {
                    return;
                }
            }
            list.Add(new CraftShimmerLinkInfo
            {
                ItemId = linkItemId,
                InputCount = inputCount,
                OutputMin = outputMin,
                OutputMax = outputMax,
                ConditionText = conditionText,
                IsDecraft = isDecraft
            });
        }
    }
}
