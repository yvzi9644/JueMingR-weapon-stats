using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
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
    }

    internal struct CraftCatalogItemEntry
    {
        internal int ItemId;
        internal string Name;
        internal string NameLower;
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
            { ItemID.NeptunesShell, "日食水月怪掉落" }
        };

        private static CraftRecipeCatalog recipeCatalog;
        private static int dropIndexGameMode = -1;
        private static int dropIndexCursor;
        private static bool dropIndexReady;
        private static readonly Dictionary<int, List<CraftDropSourceInfo>> dropSourcesByItem = new Dictionary<int, List<CraftDropSourceInfo>>(512);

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
                            r.needGraveyardBiome));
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
            int mode = Main.GameMode;
            if (dropIndexGameMode != mode)
            {
                dropIndexGameMode = mode;
                dropIndexCursor = 1;
                dropIndexReady = false;
                dropSourcesByItem.Clear();
            }
            if (dropIndexReady || Main.ItemDropsDB == null) return;

            try
            {
                int budget = 64;
                var reports = new List<DropRateInfo>(16);
                while (budget-- > 0 && dropIndexCursor < NPCID.Count)
                {
                    int npcId = dropIndexCursor++;
                    List<IItemDropRule> rules = Main.ItemDropsDB.GetRulesForNPCID(npcId, false);
                    if (rules == null || rules.Count == 0) continue;

                    string npcName = Lang.GetNPCNameValue(npcId);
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
                            RecordDropSource(info.itemId, npcId, npcName, info.dropRate);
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

                    allItems.Add(new CraftCatalogItemEntry
                    {
                        ItemId = id,
                        Name = name,
                        NameLower = name.ToLowerInvariant(),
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
            priceText = string.Empty;
            if (!VanillaNpcShopCatalog.TryGetVendor(itemId, out vendorLabel))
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
            bool hasShop = TryGetNpcShopSource(leaf.ItemId, out shopVendor, out shopPrice);
            bool isPrincessOnly = hasShop && string.Equals(shopVendor, "公主商店", StringComparison.Ordinal);

            // Regular NPC shop items take priority (e.g. 传送机 -> 机械师商店, 炸弹 -> 爆破专家商店, 迷你鲨 -> 军火商商店)
            if (hasShop && !isPrincessOnly)
            {
                color = new Color(255, 214, 134);
                return shopVendor;
            }

            List<CraftDropSourceInfo> drops;
            if (TryGetDrops(leaf.ItemId, out drops))
            {
                color = new Color(138, 224, 255);
                CraftDropSourceInfo top = drops[0];
                string text = top.NpcName + " " + FormatRatePercent(top.DropRate);
                if (drops.Count > 1) text += " 等";
                return text;
            }

            if (hasShop)
            {
                color = new Color(255, 214, 134);
                return shopVendor;
            }

            List<int> shim;
            if (Recipes.TryGetShimmerSources(leaf.ItemId, out shim) && shim.Count > 0)
            {
                color = new Color(224, 148, 255);
                return "微光:" + GetItemName(shim[0]);
            }

            color = new Color(184, 196, 220);
            return dropIndexReady ? "宝箱/商店/采集" : "索引掉落中...";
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

        private static void RecordDropSource(int itemId, int npcId, string npcName, float dropRate)
        {
            List<CraftDropSourceInfo> list;
            if (!dropSourcesByItem.TryGetValue(itemId, out list))
            {
                list = new List<CraftDropSourceInfo>(5);
                dropSourcesByItem[itemId] = list;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].NpcName, npcName, StringComparison.Ordinal))
                {
                    if (dropRate > list[i].DropRate)
                    {
                        list[i] = new CraftDropSourceInfo { NpcId = npcId, NpcName = npcName, DropRate = dropRate };
                        list.Sort((a, b) => b.DropRate.CompareTo(a.DropRate));
                    }
                    return;
                }
            }

            list.Add(new CraftDropSourceInfo { NpcId = npcId, NpcName = npcName, DropRate = dropRate });
            list.Sort((a, b) => b.DropRate.CompareTo(a.DropRate));
            if (list.Count > 8)
            {
                list.RemoveRange(8, list.Count - 8);
            }
        }
    }
}
