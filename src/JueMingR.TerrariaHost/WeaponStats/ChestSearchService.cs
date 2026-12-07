using System;
using System.Collections.Generic;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal sealed class ChestMatchEntry
    {
        internal int ChestX;
        internal int ChestY;
        internal string ChestName;
        internal int Count;
        internal float DistanceTiles;
        internal string DirectionLabel;
        internal bool FromCache;
    }

    internal sealed class ChestSearchResult
    {
        internal int TargetItemId;
        internal int TotalInBackpack;
        internal int TotalInBanks;
        internal int TotalInChests;
        internal string BankSummary = string.Empty;
        internal bool IsMultiplayerClient;
        internal int CachedChestCount;
        internal readonly List<ChestMatchEntry> Matches = new List<ChestMatchEntry>(16);
    }

    // Multiplayer-safe chest item indexer & searcher:
    //   - Singleplayer / Host: reads live Main.chest[] directly across the entire world.
    //   - Multiplayer client: observes player.chest whenever any chest is opened and caches
    //     a lightweight (x, y) -> item counts snapshot for the current world session.
    //   - Also scans portable banks (Piggy / Safe / Defender's Forge / Void Bag) & backpack.
    internal sealed class ChestSearchService
    {
        private sealed class CachedChestSnapshot
        {
            internal int X;
            internal int Y;
            internal string Name;
            internal readonly Dictionary<int, int> Counts = new Dictionary<int, int>(24);
        }

        private readonly Dictionary<long, CachedChestSnapshot> cachedChests = new Dictionary<long, CachedChestSnapshot>(64);
        private int lastObservedChestIndex = -1;
        private uint lastObserveTick;

        internal int CachedChestCount { get { return cachedChests.Count; } }

        internal void Clear()
        {
            cachedChests.Clear();
            lastObservedChestIndex = -1;
            lastObserveTick = 0;
        }

        // Lightweight tick observer: snapshots the currently open chest so multiplayer clients
        // remember every chest they have visited in this session.
        internal void ObserveOpenChestTick(Player player)
        {
            if (player == null || Main.chest == null) return;
            int idx = player.chest;
            if (idx < 0 || idx >= Main.chest.Length)
            {
                lastObservedChestIndex = -1;
                return;
            }

            uint now = Main.GameUpdateCount;
            if (idx == lastObservedChestIndex && (now - lastObserveTick) < 12u)
            {
                return;
            }
            lastObservedChestIndex = idx;
            lastObserveTick = now;

            Chest c = Main.chest[idx];
            if (c == null || c.item == null || c.x <= 0 || c.y <= 0) return;

            long key = MakeKey(c.x, c.y);
            CachedChestSnapshot snap;
            if (!cachedChests.TryGetValue(key, out snap))
            {
                snap = new CachedChestSnapshot { X = c.x, Y = c.y };
                cachedChests[key] = snap;
            }
            snap.Name = c.name ?? string.Empty;
            snap.Counts.Clear();

            int lim = Math.Min(40, c.item.Length);
            for (int i = 0; i < lim; i++)
            {
                Item it = c.item[i];
                if (it == null || it.IsAir || it.type <= 0 || it.stack <= 0) continue;
                int prev;
                snap.Counts.TryGetValue(it.type, out prev);
                snap.Counts[it.type] = prev + it.stack;
            }
        }

        internal ChestSearchResult Search(Player player, int rawItemId)
        {
            var result = new ChestSearchResult
            {
                TargetItemId = rawItemId,
                IsMultiplayerClient = Main.netMode == 1,
                CachedChestCount = cachedChests.Count
            };
            if (player == null || rawItemId <= 0) return result;

            int[] matchIds = ResolveMatchIds(rawItemId);

            // 1. Backpack + armor/equip
            result.TotalInBackpack = CountInArray(player.inventory, 58, matchIds) + CountInArray(player.armor, 20, matchIds);

            // 2. Portable banks
            var bankParts = new List<string>(4);
            int piggy = player.bank != null ? CountInArray(player.bank.item, 40, matchIds) : 0;
            int safe = player.bank2 != null ? CountInArray(player.bank2.item, 40, matchIds) : 0;
            int forge = player.bank3 != null ? CountInArray(player.bank3.item, 40, matchIds) : 0;
            int voidBag = player.bank4 != null ? CountInArray(player.bank4.item, 40, matchIds) : 0;
            result.TotalInBanks = piggy + safe + forge + voidBag;
            if (piggy > 0) bankParts.Add("猪猪×" + piggy);
            if (safe > 0) bankParts.Add("保险箱×" + safe);
            if (forge > 0) bankParts.Add("护卫熔炉×" + forge);
            if (voidBag > 0) bankParts.Add("虚空袋×" + voidBag);
            if (bankParts.Count > 0) result.BankSummary = string.Join(" · ", bankParts.ToArray());

            Vector2 playerTile = player.Center / 16f;
            var seenKeys = new HashSet<long>();

            // 3. Live Main.chest[] scan (full world on SP/Host; open/synced chests on MP client)
            if (Main.chest != null)
            {
                int limit = Math.Min(Main.maxChests, Main.chest.Length);
                for (int i = 0; i < limit; i++)
                {
                    Chest c = Main.chest[i];
                    if (c == null || c.item == null || c.x <= 0 || c.y <= 0) continue;
                    int cnt = CountInArray(c.item, 40, matchIds);
                    if (cnt <= 0) continue;

                    long key = MakeKey(c.x, c.y);
                    seenKeys.Add(key);
                    AddMatch(result, c.x, c.y, c.name, cnt, playerTile, false);
                }
            }

            // 4. Cached session chest snapshots (critical for Multiplayer clients!)
            if (Main.netMode == 1 && cachedChests.Count > 0)
            {
                List<long> staleKeys = null;
                foreach (KeyValuePair<long, CachedChestSnapshot> kv in cachedChests)
                {
                    if (seenKeys.Contains(kv.Key)) continue;
                    CachedChestSnapshot snap = kv.Value;
                    if (!IsChestTileStillPresent(snap.X, snap.Y))
                    {
                        if (staleKeys == null) staleKeys = new List<long>(4);
                        staleKeys.Add(kv.Key);
                        continue;
                    }
                    int cnt = CountInDict(snap.Counts, matchIds);
                    if (cnt > 0)
                    {
                        AddMatch(result, snap.X, snap.Y, snap.Name, cnt, playerTile, true);
                    }
                }
                if (staleKeys != null)
                {
                    for (int i = 0; i < staleKeys.Count; i++) cachedChests.Remove(staleKeys[i]);
                }
            }

            result.Matches.Sort((a, b) => a.DistanceTiles.CompareTo(b.DistanceTiles));
            return result;
        }

        private static void AddMatch(
            ChestSearchResult result,
            int cx,
            int cy,
            string name,
            int count,
            Vector2 playerTile,
            bool fromCache)
        {
            float dx = (cx + 1f) - playerTile.X;
            float dy = (cy + 1f) - playerTile.Y;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            result.TotalInChests += count;
            result.Matches.Add(new ChestMatchEntry
            {
                ChestX = cx,
                ChestY = cy,
                ChestName = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim(),
                Count = count,
                DistanceTiles = dist,
                DirectionLabel = FormatDirection(dx, dy),
                FromCache = fromCache
            });
        }

        private static bool IsChestTileStillPresent(int x, int y)
        {
            if (Main.tile == null || x < 1 || x >= Main.maxTilesX - 1 || y < 1 || y >= Main.maxTilesY - 1) return false;
            Tile t = Main.tile[x, y];
            if (t == null || !t.active()) return false;
            int tt = t.type;
            return tt == TileID.Containers || tt == TileID.Containers2 || tt == TileID.Dressers;
        }

        private static int[] ResolveMatchIds(int rawItemId)
        {
            int[] eq = CraftTreeSharedData.Recipes.GetEquivalentIds(rawItemId);
            if (eq != null && eq.Length > 0) return eq;
            return new[] { rawItemId };
        }

        private static int CountInArray(Item[] items, int maxLen, int[] matchIds)
        {
            if (items == null) return 0;
            int total = 0;
            int lim = Math.Min(maxLen, items.Length);
            for (int i = 0; i < lim; i++)
            {
                Item it = items[i];
                if (it == null || it.IsAir || it.type <= 0 || it.stack <= 0) continue;
                for (int k = 0; k < matchIds.Length; k++)
                {
                    if (it.type == matchIds[k])
                    {
                        total += it.stack;
                        break;
                    }
                }
            }
            return total;
        }

        private static int CountInDict(Dictionary<int, int> counts, int[] matchIds)
        {
            int total = 0;
            for (int k = 0; k < matchIds.Length; k++)
            {
                int v;
                if (counts.TryGetValue(matchIds[k], out v)) total += v;
            }
            return total;
        }

        private static long MakeKey(int x, int y)
        {
            return ((long)x << 16) | (uint)(y & 0xFFFF);
        }

        internal static string FormatDirection(float dx, float dy)
        {
            if (Math.Abs(dx) < 2f && Math.Abs(dy) < 2f) return "脚下";
            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
            if (angle < -157.5 || angle >= 157.5) return "← 正西";
            if (angle < -112.5) return "↖ 西北";
            if (angle < -67.5) return "↑ 正北";
            if (angle < -22.5) return "↗ 东北";
            if (angle < 22.5) return "→ 正东";
            if (angle < 67.5) return "↘ 东南";
            if (angle < 112.5) return "↓ 正南";
            return "↙ 西南";
        }
    }
}
