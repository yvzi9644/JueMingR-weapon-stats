using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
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

        [DataContract]
        private sealed class PersistedChestEntry
        {
            [DataMember(Order = 0)]
            public int X { get; set; }

            [DataMember(Order = 1)]
            public int Y { get; set; }

            [DataMember(Order = 2)]
            public string Name { get; set; }

            [DataMember(Order = 3)]
            public List<int> ItemIds { get; set; }

            [DataMember(Order = 4)]
            public List<int> ItemCounts { get; set; }
        }

        [DataContract]
        private sealed class PersistedChestCache
        {
            [DataMember(Order = 0)]
            public string WorldKey { get; set; }

            [DataMember(Order = 1)]
            public long UpdatedUtcTicks { get; set; }

            [DataMember(Order = 2)]
            public List<PersistedChestEntry> Chests { get; set; }
        }

        private readonly string cacheDir;
        private readonly Dictionary<long, CachedChestSnapshot> cachedChests = new Dictionary<long, CachedChestSnapshot>(64);
        private string currentWorldKey = string.Empty;
        private bool cacheLoadedForWorld;
        private bool cacheDirty;
        private uint lastFlushTick;
        private int lastObservedChestIndex = -1;
        private uint lastObserveTick;

        internal int CachedChestCount { get { return cachedChests.Count; } }

        internal ChestSearchService() : this(null)
        {
        }

        internal ChestSearchService(string gameDirectory)
        {
            cacheDir = string.IsNullOrEmpty(gameDirectory)
                ? string.Empty
                : Path.Combine(gameDirectory, "JueMingRData", "cache");
        }

        internal void Clear()
        {
            FlushPersistedCache();
            cachedChests.Clear();
            currentWorldKey = string.Empty;
            cacheLoadedForWorld = false;
            cacheDirty = false;
            lastObservedChestIndex = -1;
            lastObserveTick = 0;
        }

        internal void ClearPersistedCache()
        {
            cachedChests.Clear();
            cacheDirty = false;
            string path = GetCacheFilePath();
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }

        internal int QueryTotalStock(Player player, int rawItemId)
        {
            if (player == null || rawItemId <= 0) return 0;
            EnsureWorldCacheLoaded();
            ChestSearchResult r = Search(player, rawItemId);
            return r.TotalInBackpack + r.TotalInBanks + r.TotalInChests;
        }

        // Lightweight tick observer: snapshots the currently open chest so multiplayer clients
        // remember every chest they have visited across sessions for the same world.
        internal void ObserveOpenChestTick(Player player)
        {
            if (player == null || Main.chest == null) return;
            EnsureWorldCacheLoaded();

            uint now = Main.GameUpdateCount;
            if (cacheDirty && (now - lastFlushTick) >= 180u)
            {
                FlushPersistedCache();
                lastFlushTick = now;
            }

            int idx = player.chest;
            if (idx < 0 || idx >= Main.chest.Length)
            {
                lastObservedChestIndex = -1;
                return;
            }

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
            if (Main.netMode == 1)
            {
                cacheDirty = true;
            }
        }

        private string GetCacheFilePath()
        {
            if (string.IsNullOrEmpty(cacheDir) || string.IsNullOrEmpty(currentWorldKey)) return string.Empty;
            return Path.Combine(cacheDir, "chest-cache-" + currentWorldKey + ".json");
        }

        private void EnsureWorldCacheLoaded()
        {
            if (Main.netMode != 1 || Main.gameMenu || string.IsNullOrEmpty(cacheDir)) return;
            string worldKey = TimelapseJsonCodec.SanitizeWorldKey(Main.worldID, Main.worldName);
            if (cacheLoadedForWorld && string.Equals(worldKey, currentWorldKey, StringComparison.Ordinal)) return;

            if (cacheDirty) FlushPersistedCache();
            cachedChests.Clear();
            currentWorldKey = worldKey;
            cacheLoadedForWorld = true;
            cacheDirty = false;

            string path = GetCacheFilePath();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                var serializer = new DataContractJsonSerializer(typeof(PersistedChestCache));
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var loaded = serializer.ReadObject(fs) as PersistedChestCache;
                    if (loaded == null || loaded.Chests == null) return;
                    for (int i = 0; i < loaded.Chests.Count; i++)
                    {
                        PersistedChestEntry e = loaded.Chests[i];
                        if (e == null || e.X <= 0 || e.Y <= 0) continue;
                        var snap = new CachedChestSnapshot { X = e.X, Y = e.Y, Name = e.Name ?? string.Empty };
                        if (e.ItemIds != null && e.ItemCounts != null)
                        {
                            int n = Math.Min(e.ItemIds.Count, e.ItemCounts.Count);
                            for (int j = 0; j < n; j++)
                            {
                                if (e.ItemIds[j] > 0 && e.ItemCounts[j] > 0)
                                {
                                    snap.Counts[e.ItemIds[j]] = e.ItemCounts[j];
                                }
                            }
                        }
                        cachedChests[MakeKey(e.X, e.Y)] = snap;
                    }
                }
            }
            catch
            {
            }
        }

        internal void FlushPersistedCache()
        {
            if (!cacheDirty || Main.netMode != 1) return;
            string path = GetCacheFilePath();
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);
                var dto = new PersistedChestCache
                {
                    WorldKey = currentWorldKey,
                    UpdatedUtcTicks = DateTime.UtcNow.Ticks,
                    Chests = new List<PersistedChestEntry>(cachedChests.Count)
                };
                foreach (KeyValuePair<long, CachedChestSnapshot> kv in cachedChests)
                {
                    CachedChestSnapshot s = kv.Value;
                    var entry = new PersistedChestEntry
                    {
                        X = s.X,
                        Y = s.Y,
                        Name = s.Name ?? string.Empty,
                        ItemIds = new List<int>(s.Counts.Count),
                        ItemCounts = new List<int>(s.Counts.Count)
                    };
                    foreach (KeyValuePair<int, int> ic in s.Counts)
                    {
                        entry.ItemIds.Add(ic.Key);
                        entry.ItemCounts.Add(ic.Value);
                    }
                    dto.Chests.Add(entry);
                }

                string tmp = path + ".tmp";
                var serializer = new DataContractJsonSerializer(typeof(PersistedChestCache));
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    serializer.WriteObject(fs, dto);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                cacheDirty = false;
            }
            catch
            {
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
