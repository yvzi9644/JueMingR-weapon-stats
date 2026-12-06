using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Terraria 1.4.6.2 read-only banner coverage observer shared by FarmStatsHud and
    // SpawnZoneOverlayHud's Arena Buff layer. Tracks recent kills via native BannerSystem.GetKillCount
    // deltas and alerts only when recent kills for an enemy reach >= KillsToBanner (1 banner's worth)
    // while that banner buff is not currently active at the player's position.
    internal static class BannerCoverageObserver
    {
        private static readonly Color UrgentBannerColor = new Color(255, 212, 92);
        private static readonly Color MissingBannerColor = new Color(255, 168, 108);
        private static readonly Color CoveredBannerColor = new Color(136, 238, 170);
        private static readonly Color IdleBannerColor = new Color(165, 182, 210);

        private struct KillDeltaEvent
        {
            public int BannerId;
            public int Count;
            public DateTime TimeUtc;
        }

        // Rolling recent-kill tracker (10-minute window) shared across HUDs so alerts work
        // even when FarmStatsHud is closed (e.g. via MiniHUD Arena Buff layer).
        private const double RollingWindowMinutes = 10.0;
        private static int rollingWorldId = int.MinValue;
        private static bool rollingInitialized;
        private static int[] prevWorldKillCounts;
        private static readonly Queue<KillDeltaEvent> rollingEvents = new Queue<KillDeltaEvent>(256);
        private static readonly Dictionary<int, int> rollingKillsByBanner = new Dictionary<int, int>(32);

        internal static bool TryResolveBannerId(NPC npc, out int bannerId)
        {
            bannerId = 0;
            if (npc == null || !npc.active || npc.boss || npc.friendly || npc.townNPC || npc.CountsAsACritter)
            {
                return false;
            }
            if (npc.type == NPCID.TargetDummy || npc.type == NPCID.WindyBalloon ||
                npc.npcSlots <= 0f || (npc.dontTakeDamage && npc.immortal))
            {
                return false;
            }

            int sourceId = npc.BannerID();
            if (sourceId <= 0)
            {
                return false;
            }

            int resolved = BannerSystem.NPCtoBanner(sourceId);
            if (resolved <= 0)
            {
                return false;
            }
            if (BannerSystem.MaxBannerTypes > 0 && resolved >= BannerSystem.MaxBannerTypes)
            {
                return false;
            }
            if (BannerSystem.BannerToItem(resolved) <= 0)
            {
                return false;
            }

            bannerId = resolved;
            return true;
        }

        internal static int GetKillsNeededForBanner(int bannerId)
        {
            int fallback = ItemID.Sets.DefaultKillsForBannerNeeded > 0 ? ItemID.Sets.DefaultKillsForBannerNeeded : 50;
            if (bannerId <= 0) return fallback;
            int itemType = BannerSystem.BannerToItem(bannerId);
            if (itemType > 0 && ItemID.Sets.KillsToBanner != null && itemType < ItemID.Sets.KillsToBanner.Length)
            {
                int needed = ItemID.Sets.KillsToBanner[itemType];
                if (needed > 0) return needed;
            }
            return fallback;
        }

        internal static string ResolveBannerDisplayName(int bannerId)
        {
            int npcType = BannerSystem.BannerToNPC(bannerId);
            if (npcType > 0)
            {
                string npcName = Lang.GetNPCNameValue(npcType);
                if (!string.IsNullOrEmpty(npcName)) return npcName;
            }
            int itemType = BannerSystem.BannerToItem(bannerId);
            if (itemType > 0)
            {
                string itemName = Lang.GetItemNameValue(itemType);
                if (!string.IsNullOrEmpty(itemName))
                {
                    if (itemName.EndsWith("旗", StringComparison.Ordinal) && itemName.Length > 1)
                    {
                        return itemName.Substring(0, itemName.Length - 1);
                    }
                    return itemName;
                }
            }
            return "敌怪#" + bannerId.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool IsBannerCovered(Player player, int bannerId)
        {
            if (player == null || bannerId <= 0)
            {
                return false;
            }
            SceneMetrics metrics = Main.SceneMetrics;
            if (metrics == null || metrics.NPCBannerBuff == null || bannerId >= metrics.NPCBannerBuff.Length)
            {
                return false;
            }
            return player.HasNPCBannerBuff(bannerId);
        }

        internal static int CountActiveBanners(Player player)
        {
            if (player == null) return 0;
            SceneMetrics metrics = Main.SceneMetrics;
            if (metrics == null || !metrics.hasBanner || metrics.NPCBannerBuff == null)
            {
                return 0;
            }

            int count = 0;
            bool[] buffs = metrics.NPCBannerBuff;
            for (int i = 1; i < buffs.Length; i++)
            {
                if (buffs[i]) count++;
            }
            return count;
        }

        internal static void CollectOwnedBannerItems(Player player, HashSet<int> output)
        {
            if (output == null) return;
            output.Clear();
            if (player == null) return;

            if (player.inventory != null)
            {
                int limit = Math.Min(58, player.inventory.Length);
                for (int i = 0; i < limit; i++)
                {
                    Item it = player.inventory[i];
                    if (it != null && !it.IsAir && it.stack > 0 && it.createTile == TileID.Banners)
                    {
                        output.Add(it.type);
                    }
                }
            }

            if (player.bank4 != null && player.bank4.item != null)
            {
                int limit = Math.Min(40, player.bank4.item.Length);
                for (int i = 0; i < limit; i++)
                {
                    Item it = player.bank4.item[i];
                    if (it != null && !it.IsAir && it.stack > 0 && it.createTile == TileID.Banners)
                    {
                        output.Add(it.type);
                    }
                }
            }

            Item mouse = Main.mouseItem;
            if (mouse != null && !mouse.IsAir && mouse.stack > 0 && mouse.createTile == TileID.Banners)
            {
                output.Add(mouse.type);
            }
        }

        internal static MissingBannerAvailability GetBannerAvailability(int bannerId, HashSet<int> ownedBannerItems)
        {
            if (bannerId <= 0) return MissingBannerAvailability.None;

            int itemType = BannerSystem.BannerToItem(bannerId);
            if (itemType > 0 && ownedBannerItems != null && ownedBannerItems.Contains(itemType))
            {
                return MissingBannerAvailability.InBag;
            }

            ushort[] claimable = BannerSystem.GetClaimableBannerCounts();
            if (claimable != null && bannerId < claimable.Length && claimable[bannerId] > 0)
            {
                return MissingBannerAvailability.Claimable;
            }

            return MissingBannerAvailability.None;
        }

        // Captures a snapshot of native BannerSystem kill counts for a farm session baseline.
        internal static void CaptureKillCountBaseline(ref int[] baseline)
        {
            int max = BannerSystem.MaxBannerTypes > 0 ? BannerSystem.MaxBannerTypes : 293;
            if (baseline == null || baseline.Length != max)
            {
                baseline = new int[max];
            }
            for (int b = 1; b < max; b++)
            {
                baseline[b] = BannerSystem.GetKillCount(b);
            }
        }

        // Accumulates positive BannerSystem kill deltas since the last call into sessionKillsByBanner.
        internal static void AccumulateKillDeltas(ref int[] baseline, Dictionary<int, int> sessionKillsByBanner)
        {
            if (sessionKillsByBanner == null) return;
            int max = BannerSystem.MaxBannerTypes > 0 ? BannerSystem.MaxBannerTypes : 293;
            if (baseline == null || baseline.Length != max)
            {
                CaptureKillCountBaseline(ref baseline);
                return;
            }

            for (int b = 1; b < max; b++)
            {
                int cur = BannerSystem.GetKillCount(b);
                int delta = cur - baseline[b];
                if (delta > 0 && delta <= 500)
                {
                    int prev;
                    sessionKillsByBanner.TryGetValue(b, out prev);
                    sessionKillsByBanner[b] = prev + delta;
                }
                baseline[b] = cur;
            }
        }

        // Updates the shared 10-minute rolling kill window from native BannerSystem kill deltas.
        internal static void SampleRollingRecentKills()
        {
            int max = BannerSystem.MaxBannerTypes > 0 ? BannerSystem.MaxBannerTypes : 293;
            if (rollingWorldId != Main.worldID || !rollingInitialized || prevWorldKillCounts == null || prevWorldKillCounts.Length != max)
            {
                rollingWorldId = Main.worldID;
                rollingInitialized = true;
                rollingEvents.Clear();
                rollingKillsByBanner.Clear();
                CaptureKillCountBaseline(ref prevWorldKillCounts);
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            for (int b = 1; b < max; b++)
            {
                int cur = BannerSystem.GetKillCount(b);
                int delta = cur - prevWorldKillCounts[b];
                if (delta > 0 && delta <= 500)
                {
                    rollingEvents.Enqueue(new KillDeltaEvent { BannerId = b, Count = delta, TimeUtc = nowUtc });
                    int prev;
                    rollingKillsByBanner.TryGetValue(b, out prev);
                    rollingKillsByBanner[b] = prev + delta;
                }
                prevWorldKillCounts[b] = cur;
            }

            while (rollingEvents.Count > 0 && (nowUtc - rollingEvents.Peek().TimeUtc).TotalMinutes > RollingWindowMinutes)
            {
                KillDeltaEvent expired = rollingEvents.Dequeue();
                int cur;
                if (rollingKillsByBanner.TryGetValue(expired.BannerId, out cur))
                {
                    int next = cur - expired.Count;
                    if (next <= 0) rollingKillsByBanner.Remove(expired.BannerId);
                    else rollingKillsByBanner[expired.BannerId] = next;
                }
            }
        }

        // Evaluates uncovered banners whose recent kill count (from sessionKillsByBanner if provided,
        // otherwise the shared 10-minute rolling window) reached >= KillsToBanner (1 banner's worth).
        internal static MissingBannerSummary EvaluateRecentKillMissingBanners(
            Player player,
            Dictionary<int, int> sessionKillsByBanner,
            HashSet<int> scratchOwnedBannerItems,
            List<MissingBannerEntry> scratchRawEntries)
        {
            if (player == null || !player.active)
            {
                return new MissingBannerSummary();
            }

            CollectOwnedBannerItems(player, scratchOwnedBannerItems);
            scratchRawEntries.Clear();

            Dictionary<int, int> sourceKills = sessionKillsByBanner ?? rollingKillsByBanner;
            if (sourceKills != null && sourceKills.Count > 0)
            {
                foreach (KeyValuePair<int, int> kv in sourceKills)
                {
                    int bannerId = kv.Key;
                    int recentKills = kv.Value;
                    if (bannerId <= 0 || recentKills <= 0) continue;
                    if (BannerSystem.BannerToItem(bannerId) <= 0) continue;

                    int needed = GetKillsNeededForBanner(bannerId);
                    bool covered = IsBannerCovered(player, bannerId);
                    if (!WeaponStatsCalculator.ShouldAlertMissingBanner(recentKills, needed, covered))
                    {
                        continue;
                    }

                    string mobName = ResolveBannerDisplayName(bannerId);
                    MissingBannerAvailability avail = GetBannerAvailability(bannerId, scratchOwnedBannerItems);
                    scratchRawEntries.Add(new MissingBannerEntry(bannerId, mobName, recentKills, avail));
                }
            }

            return WeaponStatsCalculator.BuildMissingBannerSummary(scratchRawEntries, CountActiveBanners(player));
        }

        internal static bool TryGetHeldEnemyBannerName(Player player, out string bannerName)
        {
            bannerName = null;
            if (player == null) return false;
            Item held = player.HeldItem;
            if (held == null || held.IsAir || held.createTile != TileID.Banners)
            {
                return false;
            }
            bannerName = !string.IsNullOrEmpty(held.Name) ? held.Name : Lang.GetItemNameValue(held.type);
            if (string.IsNullOrEmpty(bannerName)) bannerName = "敌怪旗帜";
            return true;
        }

        internal static string FormatCompactMissingLine(
            MissingBannerSummary summary,
            DynamicSpriteFont font,
            float scale,
            float maxWidth,
            out Color lineColor,
            bool showCoveredWhenZero,
            bool showIdleWhenEmpty = false)
        {
            lineColor = MissingBannerColor;
            if (summary == null) return null;

            if (summary.Entries.Count > 0)
            {
                lineColor = summary.HasUrgentOwnedOrClaimable ? UrgentBannerColor : MissingBannerColor;
                string prefix = (summary.HasUrgentOwnedOrClaimable ? "⚠ 漏挂旗(" : "漏挂旗(") +
                    summary.Entries.Count.ToString(CultureInfo.InvariantCulture) + "): ";
                string built = prefix;
                int shown = 0;

                for (int i = 0; i < summary.Entries.Count; i++)
                {
                    MissingBannerEntry entry = summary.Entries[i];
                    string tag = entry.Availability == MissingBannerAvailability.InBag
                        ? "[背包]"
                        : (entry.Availability == MissingBannerAvailability.Claimable ? "[可领]" : string.Empty);
                    string shortMob = entry.MobName.Length > 8 ? (entry.MobName.Substring(0, 7) + "..") : entry.MobName;
                    string token = shortMob + tag;
                    string candidate = shown == 0 ? (built + token) : (built + " · " + token);

                    bool hasMore = i + 1 < summary.Entries.Count;
                    string probe = hasMore ? (candidate + " 等") : candidate;
                    if (shown > 0 && font != null && font.MeasureString(probe).X * scale > maxWidth)
                    {
                        built += " 等";
                        break;
                    }

                    built = candidate;
                    shown++;
                }

                return built;
            }

            if (showCoveredWhenZero && summary.ActiveBannerCount > 0)
            {
                lineColor = CoveredBannerColor;
                return "旗帜覆盖: 暂无漏挂 (附近生效 " +
                    summary.ActiveBannerCount.ToString(CultureInfo.InvariantCulture) + " 种)";
            }

            if (showIdleWhenEmpty)
            {
                lineColor = IdleBannerColor;
                return summary.ActiveBannerCount > 0
                    ? ("旗帜覆盖: 暂无漏挂 (附近生效 " + summary.ActiveBannerCount.ToString(CultureInfo.InvariantCulture) + " 种)")
                    : "旗帜覆盖: 暂无漏挂 (近期击杀满1旗未挂时提醒)";
            }

            return null;
        }
    }
}
