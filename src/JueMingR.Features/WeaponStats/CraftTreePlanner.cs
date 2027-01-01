using System;
using System.Collections.Generic;

namespace JueMingR.Features.WeaponStats
{
    public sealed class CraftPreset
    {
        public readonly int ItemId;
        public readonly string ShortLabel;
        public readonly string DisplayName;

        public CraftPreset(int itemId, string shortLabel, string displayName)
        {
            ItemId = itemId;
            ShortLabel = shortLabel ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
        }
    }

    public sealed class CraftIngredientSpec
    {
        public readonly int ItemId;
        public readonly int Count;
        public readonly int[] AcceptedItemIds;

        public CraftIngredientSpec(int itemId, int count, int[] acceptedItemIds = null)
        {
            ItemId = itemId;
            Count = count < 1 ? 1 : count;
            AcceptedItemIds = acceptedItemIds;
        }
    }

    public sealed class CraftRecipeSpec
    {
        public readonly int OutputItemId;
        public readonly int OutputStack;
        public readonly int RequiredTileId;
        public readonly bool NeedWater;
        public readonly bool NeedHoney;
        public readonly bool NeedLava;
        public readonly bool NeedSnow;
        public readonly bool NeedGraveyard;
        public readonly bool NeedMechdusa;
        public readonly bool NeedTorchGodsFavor;
        public readonly List<CraftIngredientSpec> Ingredients;

        public CraftRecipeSpec(
            int outputItemId,
            int outputStack,
            int requiredTileId,
            List<CraftIngredientSpec> ingredients,
            bool needWater = false,
            bool needHoney = false,
            bool needLava = false,
            bool needSnow = false,
            bool needGraveyard = false,
            bool needMechdusa = false,
            bool needTorchGodsFavor = false)
        {
            OutputItemId = outputItemId;
            OutputStack = outputStack < 1 ? 1 : outputStack;
            RequiredTileId = requiredTileId;
            NeedWater = needWater;
            NeedHoney = needHoney;
            NeedLava = needLava;
            NeedSnow = needSnow;
            NeedGraveyard = needGraveyard;
            NeedMechdusa = needMechdusa;
            NeedTorchGodsFavor = needTorchGodsFavor;
            Ingredients = ingredients ?? new List<CraftIngredientSpec>();
        }
    }

    public sealed class CraftRecipeCatalog
    {
        private readonly Dictionary<int, List<CraftRecipeSpec>> recipesByOutput = new Dictionary<int, List<CraftRecipeSpec>>(512);
        private readonly Dictionary<int, List<CraftRecipeSpec>> usesByIngredient = new Dictionary<int, List<CraftRecipeSpec>>(1024);
        private readonly Dictionary<int, List<int>> shimmerSourcesByOutput = new Dictionary<int, List<int>>(64);
        private readonly Dictionary<int, int> shimmerOutputBySource = new Dictionary<int, int>(64);
        private readonly Dictionary<int, int[]> equivalenceGroups = new Dictionary<int, int[]>(8);

        public void AddRecipe(CraftRecipeSpec recipe)
        {
            if (recipe == null || recipe.OutputItemId <= 0 || recipe.Ingredients.Count == 0) return;
            List<CraftRecipeSpec> list;
            if (!recipesByOutput.TryGetValue(recipe.OutputItemId, out list))
            {
                list = new List<CraftRecipeSpec>(2);
                recipesByOutput[recipe.OutputItemId] = list;
            }
            if (list.Count < 10)
            {
                list.Add(recipe);
            }

            // Register reverse index ("What can this item craft into?" / Guide-style Uses lookup)
            for (int i = 0; i < recipe.Ingredients.Count; i++)
            {
                CraftIngredientSpec ing = recipe.Ingredients[i];
                RegisterUse(ing.ItemId, recipe);
                if (ing.AcceptedItemIds != null)
                {
                    for (int j = 0; j < ing.AcceptedItemIds.Length; j++)
                    {
                        if (ing.AcceptedItemIds[j] != ing.ItemId)
                        {
                            RegisterUse(ing.AcceptedItemIds[j], recipe);
                        }
                    }
                }
            }
        }

        private void RegisterUse(int ingredientItemId, CraftRecipeSpec recipe)
        {
            if (ingredientItemId <= 0) return;
            List<CraftRecipeSpec> uses;
            if (!usesByIngredient.TryGetValue(ingredientItemId, out uses))
            {
                uses = new List<CraftRecipeSpec>(4);
                usesByIngredient[ingredientItemId] = uses;
            }
            // Deduplicate by OutputItemId so multi-variant recipes don't spam the Uses list
            for (int i = 0; i < uses.Count; i++)
            {
                if (uses[i].OutputItemId == recipe.OutputItemId) return;
            }
            if (uses.Count < 160)
            {
                uses.Add(recipe);
            }
        }

        public void AddShimmerSource(int sourceItemId, int outputItemId)
        {
            if (sourceItemId <= 0 || outputItemId <= 0 || sourceItemId == outputItemId) return;
            List<int> list;
            if (!shimmerSourcesByOutput.TryGetValue(outputItemId, out list))
            {
                list = new List<int>(2);
                shimmerSourcesByOutput[outputItemId] = list;
            }
            if (!list.Contains(sourceItemId))
            {
                list.Add(sourceItemId);
            }
            shimmerOutputBySource[sourceItemId] = outputItemId;
        }

        public void RegisterEquivalenceGroup(int[] itemIds)
        {
            if (itemIds == null || itemIds.Length < 2) return;
            for (int i = 0; i < itemIds.Length; i++)
            {
                if (itemIds[i] > 0)
                {
                    equivalenceGroups[itemIds[i]] = itemIds;
                }
            }
        }

        public bool TryGetRecipes(int outputItemId, out List<CraftRecipeSpec> recipes)
        {
            return recipesByOutput.TryGetValue(outputItemId, out recipes);
        }

        public bool TryGetUses(int ingredientItemId, out List<CraftRecipeSpec> uses)
        {
            return usesByIngredient.TryGetValue(ingredientItemId, out uses);
        }

        public bool TryGetShimmerSources(int outputItemId, out List<int> sources)
        {
            return shimmerSourcesByOutput.TryGetValue(outputItemId, out sources);
        }

        public bool TryGetShimmerOutput(int sourceItemId, out int outputItemId)
        {
            return shimmerOutputBySource.TryGetValue(sourceItemId, out outputItemId);
        }

        public bool HasRecipe(int itemId)
        {
            List<CraftRecipeSpec> list;
            return recipesByOutput.TryGetValue(itemId, out list) && list != null && list.Count > 0;
        }

        public int[] GetEquivalentIds(int itemId)
        {
            int[] group;
            return equivalenceGroups.TryGetValue(itemId, out group) ? group : null;
        }
    }

    public static class CraftPinListCodec
    {
        public const int MaxPinnedItems = 8;

        public static List<int> Parse(string raw)
        {
            var result = new List<int>(MaxPinnedItems);
            if (string.IsNullOrWhiteSpace(raw)) return result;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length && result.Count < MaxPinnedItems; i++)
            {
                int id;
                if (!int.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out id))
                {
                    continue;
                }
                if (id <= 0) continue;
                int norm = CraftTreePlanner.NormalizeTargetItemId(id);
                if (!result.Contains(norm))
                {
                    result.Add(norm);
                }
            }
            return result;
        }

        public static string Format(IReadOnlyList<int> ids)
        {
            if (ids == null || ids.Count == 0) return string.Empty;
            var sb = new System.Text.StringBuilder();
            int written = 0;
            var seen = new HashSet<int>();
            for (int i = 0; i < ids.Count && written < MaxPinnedItems; i++)
            {
                if (ids[i] <= 0) continue;
                int norm = CraftTreePlanner.NormalizeTargetItemId(ids[i]);
                if (!seen.Add(norm)) continue;
                if (written > 0) sb.Append(',');
                sb.Append(norm.ToString(System.Globalization.CultureInfo.InvariantCulture));
                written++;
            }
            return sb.ToString();
        }

        public static string Normalize(string raw)
        {
            return Format(Parse(raw));
        }

        public static bool Contains(string raw, int itemId)
        {
            if (itemId <= 0) return false;
            int norm = CraftTreePlanner.NormalizeTargetItemId(itemId);
            return Parse(raw).Contains(norm);
        }

        public static string Toggle(string raw, int itemId, out bool pinnedNow)
        {
            List<int> list = Parse(raw);
            if (itemId <= 0)
            {
                pinnedNow = false;
                return Format(list);
            }
            int norm = CraftTreePlanner.NormalizeTargetItemId(itemId);
            int idx = list.IndexOf(norm);
            if (idx >= 0)
            {
                list.RemoveAt(idx);
                pinnedNow = false;
                return Format(list);
            }
            if (list.Count >= MaxPinnedItems)
            {
                list.RemoveAt(list.Count - 1);
            }
            list.Insert(0, norm);
            pinnedNow = true;
            return Format(list);
        }

        public static string Remove(string raw, int itemId)
        {
            List<int> list = Parse(raw);
            if (itemId > 0)
            {
                list.Remove(CraftTreePlanner.NormalizeTargetItemId(itemId));
            }
            return Format(list);
        }
    }

    public sealed class CraftableNowStep
    {
        public int OutputItemId;
        public int RequiredTileId;
        public bool IsFinalTarget;
    }

    public sealed class CraftMissingLeaf
    {
        public int ItemId;
        public int RequiredCount;
        public int OwnedCount;
        public int MissingCount;
        public int ShimmerSourceItemId;
        public readonly List<int> ParentItemIds = new List<int>(4);
    }

    public sealed class CraftTreePlan
    {
        public int TargetItemId;
        public bool IsCompleted;
        public int CompletedLeaves;
        public int TotalLeaves;
        public readonly List<CraftableNowStep> CraftableSteps = new List<CraftableNowStep>(8);
        public readonly List<CraftMissingLeaf> MissingLeaves = new List<CraftMissingLeaf>(16);

        public int ProgressPercent
        {
            get
            {
                if (IsCompleted) return 100;
                if (TotalLeaves <= 0) return 0;
                int pct = (int)Math.Round(CompletedLeaves * 100.0 / TotalLeaves);
                return pct < 0 ? 0 : (pct > 99 ? 99 : pct);
            }
        }
    }

    // Pure recursive crafting tree evaluator with:
    //   1) Top-down owned-inventory consumption (owning Frostspark Boots skips all its sub-ingredients),
    //   2) RecipeGroup & alternate-recipe optimization (picks the recipe with fewest missing items for current inventory),
    //   3) Equivalence sets (e.g. any of the 5 Shellphone forms counts as owning Shellphone),
    //   4) Cycle-safe traversal + spare-item Shimmer transmutation detection (e.g. spare Armor Polish -> Vitamins).
    public static class CraftTreePlanner
    {
        public const int ItemTerrasparkBoots = 5000;
        public const int ItemShellphone = 5358;
        public const int ItemShellphoneSpawn = 5359;
        public const int ItemShellphoneOcean = 5360;
        public const int ItemShellphoneHell = 5361;
        public const int ItemShellphoneDummy = 5437;
        public const int ItemCellPhone = 3124;
        public const int ItemAnkhShield = 1613;
        public const int ItemZenith = 4956;
        public const int ItemCelestialShell = 3110;
        public const int ItemHandOfCreation = 5126;

        public const int DefaultPresetItemId = ItemTerrasparkBoots;
        private const int MaxDepth = 10;

        public static readonly int[] ShellphoneEquivalentIds =
        {
            ItemShellphone,
            ItemShellphoneSpawn,
            ItemShellphoneOcean,
            ItemShellphoneHell,
            ItemShellphoneDummy
        };

        public static readonly CraftPreset[] Presets =
        {
            new CraftPreset(ItemTerrasparkBoots, "泰拉靴", "泰拉闪耀靴"),
            new CraftPreset(ItemShellphone, "贝壳电话", "贝壳电话"),
            new CraftPreset(ItemCellPhone, "手机", "手机"),
            new CraftPreset(ItemAnkhShield, "十字章", "十字章护盾"),
            new CraftPreset(ItemZenith, "天顶剑", "天顶剑"),
            new CraftPreset(ItemCelestialShell, "天界壳", "天界壳"),
            new CraftPreset(ItemHandOfCreation, "创造之手", "创造之手")
        };

        public static int NormalizeTargetItemId(int itemId)
        {
            if (itemId <= 0) return DefaultPresetItemId;
            for (int i = 0; i < ShellphoneEquivalentIds.Length; i++)
            {
                if (ShellphoneEquivalentIds[i] == itemId) return ItemShellphone;
            }
            return itemId;
        }

        public static CraftTreePlan Evaluate(
            int rawTargetItemId,
            CraftRecipeCatalog catalog,
            IDictionary<int, int> ownedCounts)
        {
            int targetId = NormalizeTargetItemId(rawTargetItemId);
            var plan = new CraftTreePlan { TargetItemId = targetId };
            if (catalog == null || targetId <= 0) return plan;

            var remaining = CloneInventory(ownedCounts);
            if (ConsumeOwned(remaining, targetId, 1, null, catalog) >= 1)
            {
                plan.IsCompleted = true;
                plan.CompletedLeaves = 1;
                plan.TotalLeaves = 1;
                return plan;
            }

            var missingByItem = new Dictionary<int, CraftMissingLeaf>(16);
            var craftableSeen = new HashSet<int>();
            var visited = new HashSet<int>();

            int completedLeaves = 0;
            int totalLeaves = 0;
            ExpandNode(
                targetId,
                1,
                null,
                0,
                0,
                catalog,
                remaining,
                visited,
                missingByItem,
                plan.CraftableSteps,
                craftableSeen,
                ref completedLeaves,
                ref totalLeaves);

            plan.CompletedLeaves = completedLeaves;
            plan.TotalLeaves = Math.Max(totalLeaves, completedLeaves);

            foreach (KeyValuePair<int, CraftMissingLeaf> kv in missingByItem)
            {
                CraftMissingLeaf leaf = kv.Value;
                if (leaf.MissingCount <= 0) continue;

                // Check if player has an unconsumed spare Shimmer source for this missing leaf
                List<int> shimmerSources;
                if (catalog.TryGetShimmerSources(leaf.ItemId, out shimmerSources))
                {
                    for (int i = 0; i < shimmerSources.Count; i++)
                    {
                        int srcId = shimmerSources[i];
                        int spare;
                        if (remaining.TryGetValue(srcId, out spare) && spare > 0)
                        {
                            leaf.ShimmerSourceItemId = srcId;
                            break;
                        }
                    }
                }

                plan.MissingLeaves.Add(leaf);
            }

            plan.MissingLeaves.Sort((a, b) =>
            {
                // Highlight Shimmer-ready items first, then higher missing count, then ItemId
                bool aShim = a.ShimmerSourceItemId > 0;
                bool bShim = b.ShimmerSourceItemId > 0;
                if (aShim != bShim) return aShim ? -1 : 1;
                int cmp = a.ItemId.CompareTo(b.ItemId);
                return cmp;
            });

            return plan;
        }

        private static bool ExpandNode(
            int itemId,
            int needCount,
            int[] acceptedIds,
            int parentItemId,
            int depth,
            CraftRecipeCatalog catalog,
            Dictionary<int, int> remaining,
            HashSet<int> visited,
            Dictionary<int, CraftMissingLeaf> missingByItem,
            List<CraftableNowStep> craftableSteps,
            HashSet<int> craftableSeen,
            ref int completedLeaves,
            ref int totalLeaves)
        {
            if (needCount <= 0) return true;

            int consumed = ConsumeOwned(remaining, itemId, needCount, acceptedIds, catalog);
            int stillNeed = needCount - consumed;

            if (stillNeed <= 0)
            {
                // Entire branch satisfied by an already-owned item (no need to recurse!)
                int weight = EstimateLeafWeight(itemId, catalog, depth, visited);
                completedLeaves += weight;
                totalLeaves += weight;
                return true;
            }

            List<CraftRecipeSpec> recipes = null;
            bool canExpand = depth < MaxDepth &&
                             !visited.Contains(itemId) &&
                             catalog.TryGetRecipes(itemId, out recipes) &&
                             recipes != null &&
                             recipes.Count > 0;

            CraftRecipeSpec chosen = canExpand
                ? PickBestRecipe(itemId, stillNeed, recipes, catalog, remaining, visited, depth)
                : null;

            if (chosen == null)
            {
                totalLeaves += 1;
                if (consumed > 0)
                {
                    // Partial ownership of a stackable leaf (e.g., 10/20 Obsidian)
                    completedLeaves += 0;
                }
                RecordMissing(missingByItem, itemId, needCount, consumed, stillNeed, parentItemId);
                return false;
            }

            int batches = (stillNeed + chosen.OutputStack - 1) / chosen.OutputStack;
            visited.Add(itemId);

            bool allDirectIngredientsOwned = true;
            // Snapshot remaining before direct-child check to see if EVERY direct ingredient is already owned right now
            var probe = CloneInventory(remaining);
            for (int i = 0; i < chosen.Ingredients.Count; i++)
            {
                CraftIngredientSpec ing = chosen.Ingredients[i];
                int req = ing.Count * batches;
                int got = ConsumeOwned(probe, ing.ItemId, req, ing.AcceptedItemIds, catalog);
                if (got < req)
                {
                    allDirectIngredientsOwned = false;
                    break;
                }
            }

            bool allChildrenSatisfied = true;
            for (int i = 0; i < chosen.Ingredients.Count; i++)
            {
                CraftIngredientSpec ing = chosen.Ingredients[i];
                int req = ing.Count * batches;
                bool ok = ExpandNode(
                    ing.ItemId,
                    req,
                    ing.AcceptedItemIds,
                    itemId,
                    depth + 1,
                    catalog,
                    remaining,
                    visited,
                    missingByItem,
                    craftableSteps,
                    craftableSeen,
                    ref completedLeaves,
                    ref totalLeaves);
                if (!ok) allChildrenSatisfied = false;
            }

            visited.Remove(itemId);

            if (allDirectIngredientsOwned && craftableSeen.Add(itemId))
            {
                craftableSteps.Add(new CraftableNowStep
                {
                    OutputItemId = itemId,
                    RequiredTileId = chosen.RequiredTileId,
                    IsFinalTarget = (depth == 0)
                });
            }

            return allChildrenSatisfied;
        }

        private static CraftRecipeSpec PickBestRecipe(
            int outputItemId,
            int stillNeed,
            List<CraftRecipeSpec> recipes,
            CraftRecipeCatalog catalog,
            Dictionary<int, int> remaining,
            HashSet<int> visited,
            int depth)
        {
            CraftRecipeSpec best = null;
            int bestMissingCount = int.MaxValue;
            int bestTotalLeaves = int.MaxValue;

            for (int i = 0; i < recipes.Count; i++)
            {
                CraftRecipeSpec r = recipes[i];
                if (r == null || r.Ingredients.Count == 0) continue;

                // Reject cyclic recipe whose ingredients include an already-visited ancestor
                bool hasCycle = false;
                for (int j = 0; j < r.Ingredients.Count; j++)
                {
                    int ingId = r.Ingredients[j].ItemId;
                    if (ingId == outputItemId || visited.Contains(ingId))
                    {
                        hasCycle = true;
                        break;
                    }
                }
                if (hasCycle) continue;

                if (recipes.Count == 1) return r;

                // Score this candidate recipe on a throwaway inventory snapshot
                var simInv = CloneInventory(remaining);
                var simMissing = new Dictionary<int, CraftMissingLeaf>(8);
                var simSteps = new List<CraftableNowStep>(4);
                var simSeen = new HashSet<int>();
                var simVisited = new HashSet<int>(visited);
                simVisited.Add(outputItemId);

                int simCompleted = 0;
                int simTotal = 0;
                int batches = (stillNeed + r.OutputStack - 1) / r.OutputStack;
                for (int j = 0; j < r.Ingredients.Count; j++)
                {
                    CraftIngredientSpec ing = r.Ingredients[j];
                    ExpandNode(
                        ing.ItemId,
                        ing.Count * batches,
                        ing.AcceptedItemIds,
                        outputItemId,
                        depth + 1,
                        catalog,
                        simInv,
                        simVisited,
                        simMissing,
                        simSteps,
                        simSeen,
                        ref simCompleted,
                        ref simTotal);
                }

                int missingTypes = simMissing.Count;
                if (missingTypes < bestMissingCount ||
                    (missingTypes == bestMissingCount && simTotal < bestTotalLeaves))
                {
                    best = r;
                    bestMissingCount = missingTypes;
                    bestTotalLeaves = simTotal;
                    if (missingTypes == 0) break;
                }
            }

            return best;
        }

        private static int EstimateLeafWeight(int itemId, CraftRecipeCatalog catalog, int depth, HashSet<int> visited)
        {
            if (depth >= MaxDepth || visited.Contains(itemId)) return 1;
            List<CraftRecipeSpec> recipes;
            if (!catalog.TryGetRecipes(itemId, out recipes) || recipes == null || recipes.Count == 0)
            {
                return 1;
            }
            CraftRecipeSpec first = recipes[0];
            if (first == null || first.Ingredients.Count == 0) return 1;

            visited.Add(itemId);
            int sum = 0;
            for (int i = 0; i < first.Ingredients.Count; i++)
            {
                int ingId = first.Ingredients[i].ItemId;
                if (ingId == itemId || visited.Contains(ingId))
                {
                    sum += 1;
                }
                else
                {
                    sum += EstimateLeafWeight(ingId, catalog, depth + 1, visited);
                }
            }
            visited.Remove(itemId);
            return Math.Max(1, sum);
        }

        private static void RecordMissing(
            Dictionary<int, CraftMissingLeaf> missingByItem,
            int itemId,
            int req,
            int owned,
            int miss,
            int parentItemId)
        {
            CraftMissingLeaf entry;
            if (!missingByItem.TryGetValue(itemId, out entry))
            {
                entry = new CraftMissingLeaf { ItemId = itemId };
                missingByItem[itemId] = entry;
            }
            entry.RequiredCount += req;
            entry.OwnedCount += owned;
            entry.MissingCount += miss;
            if (parentItemId > 0 && !entry.ParentItemIds.Contains(parentItemId))
            {
                entry.ParentItemIds.Add(parentItemId);
            }
        }

        private static int ConsumeOwned(
            Dictionary<int, int> remaining,
            int itemId,
            int need,
            int[] acceptedIds,
            CraftRecipeCatalog catalog)
        {
            if (need <= 0 || remaining == null || remaining.Count == 0) return 0;

            int taken = TakeFrom(remaining, itemId, need);
            if (taken >= need) return taken;

            int[] eq = catalog.GetEquivalentIds(itemId);
            if (eq != null)
            {
                for (int i = 0; i < eq.Length && taken < need; i++)
                {
                    if (eq[i] != itemId)
                    {
                        taken += TakeFrom(remaining, eq[i], need - taken);
                    }
                }
            }

            if (acceptedIds != null)
            {
                for (int i = 0; i < acceptedIds.Length && taken < need; i++)
                {
                    if (acceptedIds[i] != itemId)
                    {
                        taken += TakeFrom(remaining, acceptedIds[i], need - taken);
                    }
                }
            }

            return taken;
        }

        private static int TakeFrom(Dictionary<int, int> remaining, int itemId, int need)
        {
            int avail;
            if (!remaining.TryGetValue(itemId, out avail) || avail <= 0) return 0;
            int take = avail < need ? avail : need;
            remaining[itemId] = avail - take;
            return take;
        }

        private static Dictionary<int, int> CloneInventory(IDictionary<int, int> source)
        {
            var copy = new Dictionary<int, int>(source != null ? source.Count : 8);
            if (source == null) return copy;
            foreach (KeyValuePair<int, int> kv in source)
            {
                if (kv.Key > 0 && kv.Value > 0)
                {
                    copy[kv.Key] = kv.Value;
                }
            }
            return copy;
        }
    }
}
