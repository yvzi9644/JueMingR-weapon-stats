using System;
using System.Collections.Generic;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Reads live Boss (or nearby combat target) debuffs and detects all hotbar
    // weapons (direct spell/weapon OR ranged weapons loaded with debuff ammo)
    // for every selected target debuff in the multi-select bitmask.
    internal sealed class BossDebuffTracker
    {
        private static readonly object DynamicScanLock = new object();
        private static bool dynamicScanDone;
        private static bool[] tagBuffSet;
        private static readonly HashSet<int> DynamicWhipTagIds = new HashSet<int>();

        private static bool tagStackInitDone;
        private static FieldInfo playerTagStackField;
        private static FieldInfo stackStatesField;
        private static FieldInfo stackActiveCountField;
        private static PropertyInfo stateTypeProp;
        private static FieldInfo stateTimeLeftField;
        private static FieldInfo stateProcTimeLeftField;

        private static readonly Dictionary<int, int> WhipItemToBuffId = new Dictionary<int, int>
        {
            { 4672, BossDebuffCatalog.BuffLeatherWhipTag },       // Leather Whip (皮鞭)
            { 4913, BossDebuffCatalog.BuffThornWhipTag },         // Snapthorn (荆鞭)
            { 5074, BossDebuffCatalog.BuffBoneWhipTag },          // Spinal Tap (脊柱骨鞭)
            { 4912, BossDebuffCatalog.BuffFlameWhipTag },         // Firecracker (鞭炮)
            { 4911, BossDebuffCatalog.BuffCoolWhipTag },          // Cool Whip (冷鞭)
            { 4678, BossDebuffCatalog.BuffSwordWhipTag },         // Durendal (迪朗达尔)
            { 4679, BossDebuffCatalog.BuffMaceWhipTag },          // Morning Star (晨星)
            { 4680, BossDebuffCatalog.BuffScytheWhipTag },        // Dark Harvest (暗黑收割)
            { 4914, BossDebuffCatalog.BuffRainbowWhipTag },       // Kaleidoscope (万花筒)
            { 5473, BossDebuffCatalog.BuffCobWhipTag },           // Cobwhip (锥鞭)
            { 5474, BossDebuffCatalog.BuffCorruptWhipTag },       // Soulscourge (魂笞)
            { 5475, BossDebuffCatalog.BuffCrimsonWhipTag },       // Vasculash (脉鞭)
            { 5476, BossDebuffCatalog.BuffMeteorWhipTag },        // Starcrash (星坠)
            { 5477, BossDebuffCatalog.BuffFlowerWhipTag },        // Vulgar Display of Flower (花之粗鄙展示)
            { 5478, BossDebuffCatalog.BuffEelWhipTag },           // Electric Eel (电鳗)
            { 5479, BossDebuffCatalog.BuffConstellationWhipTag }, // Constellation (星座)
            { 5480, BossDebuffCatalog.BuffMoonLordWhipTag }       // Possession (私有物)
        };

        private sealed class MpBuffEstimate
        {
            public int NpcType;
            public uint LastUpdateCount;
            public int EstimatedTicks;
            public int LastRawTicks;
        }

        private const int MpServerSentinelMaxTicks = 65;
        private const uint MpPendingCastWindowTicks = 90;
        private const uint MpStaleEstimateTicks = 600;

        private readonly Dictionary<int, int> maxTicksByBuff = new Dictionary<int, int>(16);
        private readonly Dictionary<long, MpBuffEstimate> mpEstimates = new Dictionary<long, MpBuffEstimate>(32);
        private readonly Dictionary<int, int> mpLastNpcLife = new Dictionary<int, int>(16);
        private readonly Dictionary<int, uint> mpPendingOffhandCastTick = new Dictionary<int, uint>(8);
        private readonly List<long> mpPruneKeys = new List<long>(16);
        private int lastTargetNpcIndex = -1;
        private int lastTargetNpcType = -1;

        internal void Clear()
        {
            maxTicksByBuff.Clear();
            mpEstimates.Clear();
            mpLastNpcLife.Clear();
            mpPendingOffhandCastTick.Clear();
            lastTargetNpcIndex = -1;
            lastTargetNpcType = -1;
        }

        internal void NotifyLocalOffhandCast(int targetNpcIndex, int buffId)
        {
            if (buffId <= 0) return;
            uint nowTick = Main.GameUpdateCount;
            mpPendingOffhandCastTick[buffId] = nowTick;

            if (Main.netMode != 1 || targetNpcIndex < 0) return;

            long key = MakeNpcBuffKey(targetNpcIndex, buffId);
            MpBuffEstimate est;
            if (mpEstimates.TryGetValue(key, out est))
            {
                int defTicks = GetDefaultDurationTicks(buffId);
                if (defTicks > est.EstimatedTicks)
                {
                    est.EstimatedTicks = defTicks;
                }
                est.LastUpdateCount = nowTick;
            }
        }

        internal BossDebuffViewModel Sample(
            Player player,
            WeaponStatsPreferences prefs,
            string triggerStatusText)
        {
            var vm = new BossDebuffViewModel
            {
                AutoRefreshEnabled = prefs != null && prefs.OffhandAutoRefresh,
                ThresholdSeconds = prefs != null ? prefs.OffhandThresholdSeconds : WeaponStatsPreferences.DefaultOffhandThresholdSeconds,
                TriggerStatusText = triggerStatusText ?? string.Empty
            };

            if (player == null || !player.active || prefs == null) return vm;

            int mask = BossDebuffCatalog.NormalizeTargetMask(prefs.OffhandDebuffMask);

            // Resolve weapon candidates for all selected buffs in the bitmask
            List<OffhandRefreshCandidate> candidates = CollectCandidates(player, prefs.OffhandDebuffSlot, mask);
            for (int i = 0; i < candidates.Count; i++)
            {
                vm.Candidates.Add(candidates[i]);
            }

            // Summary offhand display (first candidate that actually has a weapon)
            for (int i = 0; i < vm.Candidates.Count; i++)
            {
                if (vm.Candidates[i].HotbarSlot >= 0)
                {
                    vm.OffhandSlot = vm.Candidates[i].HotbarSlot;
                    vm.OffhandWeaponName = vm.Candidates[i].WeaponName;
                    vm.PrimaryTargetBuffId = vm.Candidates[i].BuffId;
                    vm.PrimaryTargetName = vm.Candidates[i].BuffName;
                    break;
                }
            }
            if (vm.PrimaryTargetBuffId == 0 && vm.Candidates.Count > 0)
            {
                vm.PrimaryTargetBuffId = vm.Candidates[0].BuffId;
                vm.PrimaryTargetName = vm.Candidates[0].BuffName;
            }

            NPC target = FindTargetNpc(player, prefs.BossDebuffTrackWhipTags, prefs.BossDebuffTrackRegularMobs);
            if (target == null)
            {
                if (lastTargetNpcIndex >= 0) Clear();
                return vm;
            }

            if (target.whoAmI != lastTargetNpcIndex || target.type != lastTargetNpcType)
            {
                maxTicksByBuff.Clear();
                lastTargetNpcIndex = target.whoAmI;
                lastTargetNpcType = target.type;
            }

            vm.HasTarget = true;
            vm.TargetNpcIndex = target.whoAmI;
            vm.IsBoss = IsBossLike(target);
            vm.TargetLife = target.life;
            vm.TargetLifeMax = target.lifeMax;

            List<NPC> evalParts = CollectEvaluationParts(
                target,
                vm.IsBoss && prefs.BossDebuffMultiPartMode == (int)BossDebuffMultiPartMode.AllParts);
            string baseName = string.IsNullOrEmpty(target.FullName) ? (target.TypeName ?? "Boss") : target.FullName;
            vm.TargetName = evalParts.Count > 1 ? (baseName + " (" + evalParts.Count + "部位)") : baseName;

            var seenBuffIds = new HashSet<int>();
            for (int p = 0; p < evalParts.Count; p++)
            {
                NPC part = evalParts[p];
                if (part.buffType == null || part.buffTime == null) continue;
                int count = Math.Min(part.buffType.Length, part.buffTime.Length);
                for (int i = 0; i < count; i++)
                {
                    int buffId = part.buffType[i];
                    if (buffId > 0 && part.buffTime[i] > 0)
                    {
                        seenBuffIds.Add(buffId);
                    }
                }
            }

            // Terraria 1.4.5 / 1.4.6.2 stores active whip tags authoritatively in Player.TagEffectStack
            // (enforcing Player.maxTagEffects). When TagEffectStack is present, legacy npc.buffType[]
            // whip debuffs (e.g. Dark Harvest's ScytheWhipEnemyDebuff 310) may linger after eviction
            // and must not be displayed alongside the active stack.
            var stackWhipTicks = new Dictionary<int, int>(4);
            var stackWhipItemTypes = new Dictionary<int, int>(4);
            bool hasNativeTagStack = false;
            if (prefs.BossDebuffTrackWhipTags)
            {
                hasNativeTagStack = CollectPlayerTagEffectStack(player, evalParts, stackWhipTicks, stackWhipItemTypes);
                foreach (int buffId in stackWhipTicks.Keys)
                {
                    seenBuffIds.Add(buffId);
                }
            }

            bool isMpClient = Main.netMode == 1;
            vm.IsMultiplayerEstimated = isMpClient;
            uint nowTick = Main.GameUpdateCount;

            int heldKnownBuffId = 0;
            int flaskBuffId = 0;
            bool localAttacking = false;
            bool[] partDamaged = null;
            if (isMpClient)
            {
                Item held = player.HeldItem;
                TryGetKnownItemBuff(player, held, out heldKnownBuffId);
                if (IsMeleeOrWhipItem(held))
                {
                    flaskBuffId = GetActiveMeleeFlaskBuffId(player);
                }
                localAttacking = player.itemAnimation > 0 || player.channel;

                partDamaged = new bool[evalParts.Count];
                for (int p = 0; p < evalParts.Count; p++)
                {
                    NPC part = evalParts[p];
                    int prevLife;
                    if (mpLastNpcLife.TryGetValue(part.whoAmI, out prevLife) && part.life < prevLife)
                    {
                        partDamaged[p] = true;
                    }
                    mpLastNpcLife[part.whoAmI] = part.life;
                }
            }

            var activeTicksByBuff = new Dictionary<int, int>(16);
            foreach (int buffId in seenBuffIds)
            {
                BossDebuffDefinition def = null;
                bool known = buffId > 0 && BossDebuffCatalog.TryGetDebuff(buffId, out def);
                bool fromTagStack = stackWhipTicks.ContainsKey(buffId);
                bool dynamicWhip = !known && (fromTagStack || IsDynamicWhipTag(buffId));
                bool extraNewDebuff = !known && !dynamicWhip && buffId > 340 && IsNativeDebuff(buffId);
                bool selectedInMask = buffId > 0 && BossDebuffCatalog.IsBuffSelectedInMask(mask, buffId);
                if (!known && !dynamicWhip && !extraNewDebuff && !selectedInMask) continue;

                bool isWhipTag = (known && def.Category == BossDebuffCategory.WhipTag) || dynamicWhip;
                if (isWhipTag && !prefs.BossDebuffTrackWhipTags) continue;
                if (isWhipTag && hasNativeTagStack && !fromTagStack) continue;

                int defaultMaxTicks = known ? (int)Math.Round(def.DefaultDurationSeconds * 60f) : 240;

                int minTicks = int.MaxValue;
                int maxNpcTicks = 0;
                bool anyNonImmune = false;
                bool usedTagStack = false;
                if (isWhipTag && fromTagStack)
                {
                    int stackTicks;
                    if (stackWhipTicks.TryGetValue(buffId, out stackTicks) && stackTicks > 0)
                    {
                        maxNpcTicks = stackTicks;
                        anyNonImmune = true;
                        usedTagStack = true;
                    }
                }
                else
                {
                    for (int p = 0; p < evalParts.Count; p++)
                    {
                        NPC part = evalParts[p];
                        if (buffId > 0 && IsBuffImmune(part, buffId)) continue;
                        anyNonImmune = true;
                        int rawTicks = buffId > 0 ? GetNpcBuffTicks(part, buffId) : 0;
                        int partTicks = isMpClient && buffId > 0
                            ? UpdateMultiplayerPartEstimate(
                                part,
                                buffId,
                                rawTicks,
                                defaultMaxTicks,
                                partDamaged != null && partDamaged[p],
                                localAttacking,
                                heldKnownBuffId,
                                flaskBuffId,
                                nowTick)
                            : rawTicks;
                        if (partTicks < minTicks) minTicks = partTicks;
                        if (partTicks > maxNpcTicks) maxNpcTicks = partTicks;
                    }
                }

                int effectiveTicks = isWhipTag ? maxNpcTicks : minTicks;
                if (!anyNonImmune || effectiveTicks <= 0 || effectiveTicks == int.MaxValue) continue;
                activeTicksByBuff[buffId] = effectiveTicks;
                minTicks = effectiveTicks;

                int prevMax;
                if (!maxTicksByBuff.TryGetValue(buffId, out prevMax) || minTicks > prevMax)
                {
                    prevMax = Math.Max(minTicks, defaultMaxTicks);
                    maxTicksByBuff[buffId] = prevMax;
                }

                int priority = known ? def.Priority : (dynamicWhip ? 86 : 48);
                if (selectedInMask) priority += 200;

                string shortName;
                if (known)
                {
                    shortName = def.ShortName;
                }
                else if (buffId < 0)
                {
                    int whipItemId;
                    if (stackWhipItemTypes.TryGetValue(buffId, out whipItemId) && whipItemId > 0)
                    {
                        shortName = SafeGetItemDisplayName(whipItemId, "鞭子") + "标记";
                    }
                    else
                    {
                        shortName = "鞭子标记";
                    }
                }
                else
                {
                    shortName = SafeGetBuffDisplayName(buffId, dynamicWhip ? "鞭子标记" : BossDebuffCatalog.GetTargetBuffDisplayName(buffId));
                }
                string effectTag = known ? def.EffectTag : (dynamicWhip ? "鞭标" : string.Empty);
                BossDebuffCategory category = known
                    ? def.Category
                    : (dynamicWhip ? BossDebuffCategory.WhipTag : BossDebuffCategory.DamageOverTime);

                vm.Entries.Add(new BossDebuffEntry
                {
                    BuffId = buffId,
                    ShortName = shortName,
                    EffectTag = effectTag,
                    Category = category,
                    RemainingTicks = minTicks,
                    MaxObservedTicks = prevMax,
                    IsMissingWarning = false,
                    IsLowWarning = minTicks <= vm.ThresholdSeconds * 60,
                    IsPrimaryTarget = selectedInMask,
                    IsImmune = false,
                    IsEstimated = isMpClient && !usedTagStack && !fromTagStack,
                    Priority = priority
                });
            }

            if (isMpClient)
            {
                PruneExpiredMultiplayerEstimates(evalParts, seenBuffIds, nowTick);
            }

            bool eligibleForAuto = vm.IsBoss || (prefs.BossDebuffTrackRegularMobs && vm.TargetLifeMax >= 200);
            bool anyNeedsRefresh = false;

            for (int i = 0; i < vm.Candidates.Count; i++)
            {
                OffhandRefreshCandidate c = vm.Candidates[i];
                bool immune = AreAllPartsImmune(evalParts, c.BuffId);
                int remTicks;
                bool active = activeTicksByBuff.TryGetValue(c.BuffId, out remTicks);
                c.IsImmune = immune;
                c.RemainingTicks = active ? remTicks : 0;
                c.NeedsRefresh = c.HotbarSlot >= 0 &&
                    BossDebuffCatalog.ShouldTriggerAutoRefresh(eligibleForAuto, immune, c.RemainingTicks, vm.ThresholdSeconds);

                if (c.NeedsRefresh)
                {
                    anyNeedsRefresh = true;
                }

                if (!active && (vm.IsBoss || c.HotbarSlot >= 0))
                {
                    BossDebuffDefinition def;
                    BossDebuffCatalog.TryGetDebuff(c.BuffId, out def);
                    vm.Entries.Add(new BossDebuffEntry
                    {
                        BuffId = c.BuffId,
                        ShortName = def != null ? def.ShortName : c.BuffName,
                        EffectTag = def != null ? def.EffectTag : string.Empty,
                        Category = def != null ? def.Category : BossDebuffCategory.DefenseShred,
                        RemainingTicks = 0,
                        MaxObservedTicks = def != null ? (int)Math.Round(def.DefaultDurationSeconds * 60f) : 600,
                        IsMissingWarning = !immune,
                        IsLowWarning = !immune,
                        IsPrimaryTarget = true,
                        IsImmune = immune,
                        Priority = 300 + c.Priority
                    });
                }
            }

            vm.Entries.Sort(CompareEntries);
            vm.NeedsRefresh = anyNeedsRefresh;
            if (vm.Candidates.Count > 0)
            {
                vm.PrimaryTargetImmune = vm.Candidates[0].IsImmune;
            }
            return vm;
        }

        internal static List<OffhandRefreshCandidate> CollectCandidates(
            Player player,
            int configuredSlot,
            int targetMask)
        {
            var result = new List<OffhandRefreshCandidate>(4);
            int mask = BossDebuffCatalog.NormalizeTargetMask(targetMask);

            int selectedCount = 0;
            for (int i = 0; i < BossDebuffCatalog.MultiSelectBuffIds.Length; i++)
            {
                if (BossDebuffCatalog.IsBuffSelectedInMask(mask, BossDebuffCatalog.MultiSelectBuffIds[i]))
                {
                    selectedCount++;
                }
            }

            bool allowCustomFallback = selectedCount == 1;

            for (int i = 0; i < BossDebuffCatalog.MultiSelectBuffIds.Length; i++)
            {
                int buffId = BossDebuffCatalog.MultiSelectBuffIds[i];
                if (!BossDebuffCatalog.IsBuffSelectedInMask(mask, buffId)) continue;

                int slot;
                int itemId;
                string weaponName;
                string sourceKind;
                ResolveWeaponForBuff(player, configuredSlot, buffId, allowCustomFallback, out slot, out itemId, out weaponName, out sourceKind);

                BossDebuffDefinition def;
                int prio = BossDebuffCatalog.TryGetDebuff(buffId, out def) ? def.Priority : 50;

                result.Add(new OffhandRefreshCandidate
                {
                    BuffId = buffId,
                    BuffName = BossDebuffCatalog.GetTargetBuffDisplayName(buffId),
                    HotbarSlot = slot,
                    WeaponItemId = itemId,
                    WeaponName = weaponName,
                    SourceKind = sourceKind,
                    Priority = prio
                });
            }

            result.Sort(CompareCandidates);
            return result;
        }

        internal static void ResolveWeaponForBuff(
            Player player,
            int configuredSlot,
            int targetBuffId,
            bool allowCustomFallback,
            out int resolvedSlot,
            out int resolvedItemId,
            out string resolvedName,
            out string sourceKind)
        {
            resolvedSlot = -1;
            resolvedItemId = 0;
            resolvedName = string.Empty;
            sourceKind = string.Empty;

            if (player == null || player.inventory == null || player.inventory.Length < 10) return;

            // 1. Direct matching offhand weapon in hotbar (e.g. Betsy's Wrath, Golden Shower, Cursed Flames)
            //    Prefer configuredSlot if it matches targetBuffId.
            for (int slot = 0; slot < 10; slot++)
            {
                Item item = player.inventory[slot];
                if (item == null || item.IsAir || item.type <= 0) continue;
                OffhandWeaponRule rule;
                if (BossDebuffCatalog.TryGetOffhandWeapon(item.type, out rule) && rule.PrimaryBuffId == targetBuffId)
                {
                    string displayName = string.IsNullOrEmpty(item.Name) ? rule.DisplayName : item.Name;
                    if (slot == configuredSlot || resolvedSlot < 0)
                    {
                        resolvedSlot = slot;
                        resolvedItemId = item.type;
                        resolvedName = displayName;
                        sourceKind = "法术";
                        if (slot == configuredSlot) return;
                    }
                }
            }
            if (resolvedSlot >= 0) return;

            // 2. Ranged weapon in hotbar whose active vanilla ammo applies targetBuffId
            //    (e.g. gun + Ichor Bullet, bow + Ichor Arrow, dart rifle + Ichor Dart, Cursed/Venom ammo)
            int fallbackRangedSlot = -1;
            int fallbackRangedId = 0;
            string fallbackRangedName = string.Empty;

            for (int slot = 0; slot < 10; slot++)
            {
                Item weapon = player.inventory[slot];
                if (weapon == null || weapon.IsAir || weapon.type <= 0 || weapon.useAmmo <= 0) continue;

                Item activeAmmo = FindActiveAmmoForWeapon(player, weapon.useAmmo);
                if (activeAmmo == null) continue;

                int ammoBuffId;
                if (BossDebuffCatalog.TryGetDebuffForAmmo(activeAmmo.type, out ammoBuffId) && ammoBuffId == targetBuffId)
                {
                    string displayName = string.IsNullOrEmpty(weapon.Name) ? ("槽位" + (slot + 1)) : weapon.Name;
                    if (slot == configuredSlot)
                    {
                        resolvedSlot = slot;
                        resolvedItemId = weapon.type;
                        resolvedName = displayName;
                        sourceKind = "弹药";
                        return;
                    }
                    if (slot != player.selectedItem && resolvedSlot < 0)
                    {
                        resolvedSlot = slot;
                        resolvedItemId = weapon.type;
                        resolvedName = displayName;
                        sourceKind = "弹药";
                    }
                    else if (fallbackRangedSlot < 0)
                    {
                        fallbackRangedSlot = slot;
                        fallbackRangedId = weapon.type;
                        fallbackRangedName = displayName;
                    }
                }
            }

            if (resolvedSlot >= 0) return;
            if (fallbackRangedSlot >= 0)
            {
                resolvedSlot = fallbackRangedSlot;
                resolvedItemId = fallbackRangedId;
                resolvedName = fallbackRangedName;
                sourceKind = "弹药";
                return;
            }

            // 3. Fallback to user-specified fixed hotbar slot ONLY when:
            //    - a single target buff is selected, AND
            //    - the item in configuredSlot is NOT a known debuff weapon or debuff-ammo weapon for another buff.
            //    This prevents e.g. Golden Shower in [0] from being falsely assigned to Betsy's Curse or Cursed Inferno.
            if (allowCustomFallback && configuredSlot >= 0 && configuredSlot < 10)
            {
                Item chosen = player.inventory[configuredSlot];
                if (chosen != null && !chosen.IsAir && chosen.type > 0)
                {
                    int knownBuffId;
                    if (!TryGetKnownItemBuff(player, chosen, out knownBuffId) || knownBuffId == targetBuffId)
                    {
                        resolvedSlot = configuredSlot;
                        resolvedItemId = chosen.type;
                        resolvedName = string.IsNullOrEmpty(chosen.Name) ? ("槽位" + (configuredSlot + 1)) : chosen.Name;
                        sourceKind = "指定";
                    }
                }
            }
        }

        private static bool TryGetKnownItemBuff(Player player, Item item, out int knownBuffId)
        {
            knownBuffId = 0;
            if (item == null || item.IsAir || item.type <= 0) return false;

            OffhandWeaponRule rule;
            if (BossDebuffCatalog.TryGetOffhandWeapon(item.type, out rule))
            {
                knownBuffId = rule.PrimaryBuffId;
                return true;
            }

            if (item.useAmmo > 0)
            {
                Item activeAmmo = FindActiveAmmoForWeapon(player, item.useAmmo);
                int ammoBuffId;
                if (activeAmmo != null && BossDebuffCatalog.TryGetDebuffForAmmo(activeAmmo.type, out ammoBuffId))
                {
                    knownBuffId = ammoBuffId;
                    return true;
                }
            }

            return false;
        }

        // Exact vanilla Terraria ammo lookup order: ammo slots 54..57 first, then main inventory 0..53.
        private static Item FindActiveAmmoForWeapon(Player player, int useAmmoType)
        {
            if (player == null || player.inventory == null || useAmmoType <= 0) return null;
            int len = player.inventory.Length;

            for (int i = 54; i < 58 && i < len; i++)
            {
                Item item = player.inventory[i];
                if (item != null && !item.IsAir && item.stack > 0 && item.ammo == useAmmoType)
                {
                    return item;
                }
            }
            for (int i = 0; i < 54 && i < len; i++)
            {
                Item item = player.inventory[i];
                if (item != null && !item.IsAir && item.stack > 0 && item.ammo == useAmmoType)
                {
                    return item;
                }
            }
            return null;
        }

        private static NPC FindTargetNpc(Player player, bool includeWhipTags, bool trackRegularMobs)
        {
            if (Main.npc == null) return null;

            NPC bestBoss = null;
            float bestBossScore = float.MaxValue;
            NPC bestDebuffed = null;
            float bestDebuffedDistSq = float.MaxValue;
            NPC bestCombatMob = null;
            float bestCombatCursorDistSq = float.MaxValue;
            Vector2 cursorWorld = Main.MouseWorld;

            for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || npc.friendly || npc.life <= 0 || npc.townNPC || npc.dontTakeDamage) continue;

                float distToPlayerSq = Vector2.DistanceSquared(player.Center, npc.Center);
                if (IsBossLike(npc))
                {
                    float distToCursorSq = Vector2.DistanceSquared(cursorWorld, npc.Center);
                    float score = distToCursorSq < 240f * 240f ? distToCursorSq * 0.25f : distToPlayerSq;
                    if (score < bestBossScore)
                    {
                        bestBossScore = score;
                        bestBoss = npc;
                    }
                    continue;
                }

                if (!trackRegularMobs) continue;

                if (bestBoss == null && distToPlayerSq <= 1200f * 1200f)
                {
                    if (HasAnyTrackedDebuff(npc, includeWhipTags) && distToPlayerSq < bestDebuffedDistSq)
                    {
                        bestDebuffedDistSq = distToPlayerSq;
                        bestDebuffed = npc;
                    }
                    else if (npc.lifeMax >= 200)
                    {
                        float cursorSq = Vector2.DistanceSquared(cursorWorld, npc.Center);
                        if (cursorSq <= 320f * 320f && cursorSq < bestCombatCursorDistSq)
                        {
                            bestCombatCursorDistSq = cursorSq;
                            bestCombatMob = npc;
                        }
                    }
                }
            }

            if (!trackRegularMobs) return bestBoss;
            return bestBoss ?? bestDebuffed ?? bestCombatMob;
        }

        private static List<NPC> CollectEvaluationParts(NPC primary, bool allParts)
        {
            var parts = new List<NPC>(8);
            if (primary == null) return parts;
            if (!allParts || Main.npc == null)
            {
                parts.Add(primary);
                return parts;
            }

            for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || npc.friendly || npc.life <= 0 || npc.townNPC || npc.dontTakeDamage) continue;
                if (IsBossLike(npc))
                {
                    parts.Add(npc);
                }
            }

            if (parts.Count == 0) parts.Add(primary);
            return parts;
        }

        private static int GetNpcBuffTicks(NPC npc, int buffId)
        {
            if (npc == null || npc.buffType == null || npc.buffTime == null) return 0;
            int count = Math.Min(npc.buffType.Length, npc.buffTime.Length);
            int max = 0;
            for (int i = 0; i < count; i++)
            {
                if (npc.buffType[i] == buffId && npc.buffTime[i] > max)
                {
                    max = npc.buffTime[i];
                }
            }
            return max;
        }

        private static bool AreAllPartsImmune(List<NPC> parts, int buffId)
        {
            if (parts == null || parts.Count == 0) return false;
            for (int i = 0; i < parts.Count; i++)
            {
                if (!IsBuffImmune(parts[i], buffId)) return false;
            }
            return true;
        }

        private static bool IsBestiaryBossType(int npcType)
        {
            return npcType >= 0 &&
                npcType < NPCID.Sets.ShouldBeCountedAsBossForBestiary.Length &&
                NPCID.Sets.ShouldBeCountedAsBossForBestiary[npcType];
        }

        private static bool IsBossLike(NPC npc)
        {
            if (npc.boss) return true;
            if (IsBestiaryBossType(npc.type)) return true;

            if (npc.realLife >= 0 && Main.npc != null && npc.realLife < Main.npc.Length)
            {
                NPC core = Main.npc[npc.realLife];
                if (core != null && core.active && (core.boss || IsBestiaryBossType(core.type)))
                {
                    return true;
                }
            }

            if (npc.type == NPCID.EaterofWorldsHead ||
                npc.type == NPCID.TheDestroyer ||
                npc.type == NPCID.WallofFlesh ||
                npc.type == NPCID.WallofFleshEye ||
                npc.type == NPCID.SkeletronHand ||
                npc.type == NPCID.Golem ||
                npc.type == NPCID.GolemHead ||
                npc.type == NPCID.GolemHeadFree ||
                npc.type == NPCID.GolemFistLeft ||
                npc.type == NPCID.GolemFistRight ||
                npc.type == NPCID.MoonLordCore ||
                npc.type == NPCID.MoonLordHead ||
                npc.type == NPCID.MoonLordHand)
            {
                return true;
            }

            if (npc.rarity >= 1 && npc.lifeMax >= 800)
            {
                return true;
            }

            return false;
        }

        private static bool HasAnyTrackedDebuff(NPC npc, bool includeWhipTags)
        {
            if (npc.buffType == null || npc.buffTime == null) return false;
            int count = Math.Min(npc.buffType.Length, npc.buffTime.Length);
            for (int i = 0; i < count; i++)
            {
                int buffId = npc.buffType[i];
                if (buffId <= 0 || npc.buffTime[i] <= 0) continue;
                BossDebuffDefinition def;
                if (BossDebuffCatalog.TryGetDebuff(buffId, out def))
                {
                    if (def.Category != BossDebuffCategory.WhipTag || includeWhipTags) return true;
                }
                else if (IsDynamicWhipTag(buffId))
                {
                    if (includeWhipTags) return true;
                }
                else if (buffId > 340 && IsNativeDebuff(buffId))
                {
                    return true;
                }
            }
            return false;
        }

        private static void EnsureDynamicWhipScan()
        {
            if (dynamicScanDone) return;
            lock (DynamicScanLock)
            {
                if (dynamicScanDone) return;
                try
                {
                    FieldInfo tagField = typeof(BuffID.Sets).GetField("IsAnNPCWhipDebuff", BindingFlags.Public | BindingFlags.Static)
                        ?? typeof(BuffID.Sets).GetField("IsATagBuff", BindingFlags.Public | BindingFlags.Static);
                    if (tagField != null)
                    {
                        tagBuffSet = tagField.GetValue(null) as bool[];
                    }

                    FieldInfo[] fields = typeof(BuffID).GetFields(BindingFlags.Public | BindingFlags.Static);
                    for (int i = 0; i < fields.Length; i++)
                    {
                        FieldInfo f = fields[i];
                        if (f.FieldType != typeof(int)) continue;
                        string name = f.Name;
                        if (string.IsNullOrEmpty(name)) continue;
                        if (name.IndexOf("Whip", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (name.IndexOf("Player", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (name.IndexOf("Debuff", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Tag", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Enemy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("NPC", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            object val = f.GetValue(null);
                            if (val is int)
                            {
                                int id = (int)val;
                                if (id > 0) DynamicWhipTagIds.Add(id);
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    dynamicScanDone = true;
                }
            }
        }

        private static bool IsDynamicWhipTag(int buffId)
        {
            if (buffId <= 0) return false;
            EnsureDynamicWhipScan();
            if (tagBuffSet != null && buffId < tagBuffSet.Length && tagBuffSet[buffId]) return true;
            return DynamicWhipTagIds.Contains(buffId);
        }

        private static bool IsNativeDebuff(int buffId)
        {
            return buffId > 0 && Main.debuff != null && buffId < Main.debuff.Length && Main.debuff[buffId];
        }

        private static void EnsureTagStackReflection()
        {
            if (tagStackInitDone) return;
            lock (DynamicScanLock)
            {
                if (tagStackInitDone) return;
                try
                {
                    playerTagStackField = typeof(Player).GetField("TagEffectStack", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (playerTagStackField != null)
                    {
                        Type stackType = playerTagStackField.FieldType;
                        stackStatesField = stackType.GetField("_effectStates", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        stackActiveCountField = stackType.GetField("_activeEffectCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        if (stackStatesField != null && stackStatesField.FieldType.IsArray)
                        {
                            Type stateType = stackStatesField.FieldType.GetElementType();
                            if (stateType != null)
                            {
                                stateTypeProp = stateType.GetProperty("Type", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                                stateTimeLeftField = stateType.GetField("TimeLeftOnNPC", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                                stateProcTimeLeftField = stateType.GetField("ProcTimeLeftOnNPC", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    tagStackInitDone = true;
                }
            }
        }

        private static bool CollectPlayerTagEffectStack(
            Player player,
            List<NPC> evalParts,
            Dictionary<int, int> ticksByBuffId,
            Dictionary<int, int> itemTypeByBuffId)
        {
            if (player == null || evalParts == null || evalParts.Count == 0) return false;
            EnsureTagStackReflection();
            if (playerTagStackField == null || stackStatesField == null || stackActiveCountField == null || stateTypeProp == null) return false;

            try
            {
                object stack = playerTagStackField.GetValue(player);
                if (stack == null) return false;
                Array states = stackStatesField.GetValue(stack) as Array;
                if (states == null || states.Length == 0) return true;

                int activeCount = (int)stackActiveCountField.GetValue(stack);
                int maxCap = player.maxTagEffects > 0 ? player.maxTagEffects : activeCount;
                int limit = Math.Min(Math.Min(activeCount, maxCap), states.Length);
                if (limit <= 0) return true;

                for (int i = 0; i < limit; i++)
                {
                    object state = states.GetValue(i);
                    if (state == null) continue;
                    int itemType = (int)stateTypeProp.GetValue(state, null);
                    if (itemType <= 0) continue;

                    int[] timeLeft = stateTimeLeftField != null ? stateTimeLeftField.GetValue(state) as int[] : null;
                    int[] procLeft = stateProcTimeLeftField != null ? stateProcTimeLeftField.GetValue(state) as int[] : null;

                    int maxTicks = 0;
                    for (int p = 0; p < evalParts.Count; p++)
                    {
                        int npcIdx = evalParts[p].whoAmI;
                        if (npcIdx < 0) continue;
                        if (timeLeft != null && npcIdx < timeLeft.Length && timeLeft[npcIdx] > maxTicks)
                        {
                            maxTicks = timeLeft[npcIdx];
                        }
                        if (procLeft != null && npcIdx < procLeft.Length && procLeft[npcIdx] > maxTicks)
                        {
                            maxTicks = procLeft[npcIdx];
                        }
                    }

                    if (maxTicks <= 0) continue;

                    int mappedBuffId;
                    if (!WhipItemToBuffId.TryGetValue(itemType, out mappedBuffId))
                    {
                        mappedBuffId = -itemType;
                    }

                    int prev;
                    if (!ticksByBuffId.TryGetValue(mappedBuffId, out prev) || maxTicks > prev)
                    {
                        ticksByBuffId[mappedBuffId] = maxTicks;
                    }
                    itemTypeByBuffId[mappedBuffId] = itemType;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string SafeGetItemDisplayName(int itemType, string fallback)
        {
            try
            {
                string name = Lang.GetItemNameValue(itemType);
                if (!string.IsNullOrEmpty(name)) return name;
            }
            catch
            {
            }
            return fallback;
        }

        private static string SafeGetBuffDisplayName(int buffId, string fallback)
        {
            try
            {
                string name = Lang.GetBuffName(buffId);
                if (!string.IsNullOrEmpty(name) && name != "BuffName") return name;
            }
            catch
            {
            }
            return string.IsNullOrEmpty(fallback) ? ("减益#" + buffId) : fallback;
        }

        private static bool IsBuffImmune(NPC npc, int buffId)
        {
            return buffId > 0 &&
                npc != null &&
                npc.buffImmune != null &&
                buffId < npc.buffImmune.Length &&
                npc.buffImmune[buffId];
        }

        private static int CompareEntries(BossDebuffEntry a, BossDebuffEntry b)
        {
            int cmp = b.Priority.CompareTo(a.Priority);
            if (cmp != 0) return cmp;
            return a.RemainingTicks.CompareTo(b.RemainingTicks);
        }


        private int UpdateMultiplayerPartEstimate(
            NPC part,
            int buffId,
            int rawTicks,
            int defaultMaxTicks,
            bool partDamaged,
            bool localAttacking,
            int heldKnownBuffId,
            int flaskBuffId,
            uint nowTick)
        {
            long key = MakeNpcBuffKey(part.whoAmI, buffId);
            if (rawTicks <= 0)
            {
                mpEstimates.Remove(key);
                return 0;
            }

            int fallbackTicks = defaultMaxTicks > 60 ? defaultMaxTicks : 360;
            MpBuffEstimate est;
            if (!mpEstimates.TryGetValue(key, out est) || est.NpcType != part.type)
            {
                int initTicks = rawTicks > MpServerSentinelMaxTicks ? rawTicks : fallbackTicks;
                est = new MpBuffEstimate
                {
                    NpcType = part.type,
                    LastUpdateCount = nowTick,
                    EstimatedTicks = initTicks,
                    LastRawTicks = rawTicks
                };
                mpEstimates[key] = est;
                ConsumeRecentOffhandCast(buffId, nowTick);
                return est.EstimatedTicks;
            }

            int elapsed = ComputeElapsedTicks(nowTick, est.LastUpdateCount);
            est.LastUpdateCount = nowTick;
            if (elapsed > 0)
            {
                est.EstimatedTicks -= elapsed;
            }

            // Signal 1: Local NPC.AddBuff wrote real remaining ticks before server packet 54 resets buffTime to sentinel 60
            if (rawTicks > MpServerSentinelMaxTicks && rawTicks > est.LastRawTicks)
            {
                if (rawTicks > est.EstimatedTicks)
                {
                    est.EstimatedTicks = rawTicks;
                }
                ConsumeRecentOffhandCast(buffId, nowTick);
            }
            // Signal 2: Target took damage while local player is attacking with a weapon/ammo/flask that applies this debuff
            else if (partDamaged && localAttacking && (heldKnownBuffId == buffId || flaskBuffId == buffId))
            {
                if (fallbackTicks > est.EstimatedTicks)
                {
                    est.EstimatedTicks = fallbackTicks;
                }
            }
            // Signal 3: Target took damage shortly after local OffhandDebuffTrigger cast this debuff
            else if (partDamaged && ConsumeRecentOffhandCast(buffId, nowTick))
            {
                if (fallbackTicks > est.EstimatedTicks)
                {
                    est.EstimatedTicks = fallbackTicks;
                }
            }

            // While server still reports the buff is active in buffType, keep >= 1 tick so HUD shows ~0.0s low warning
            // and OffhandDebuffTrigger triggers refresh instead of flickering to "Missing!".
            if (est.EstimatedTicks < 1)
            {
                est.EstimatedTicks = 1;
            }

            est.LastRawTicks = rawTicks;
            return est.EstimatedTicks;
        }

        private void PruneExpiredMultiplayerEstimates(List<NPC> evalParts, HashSet<int> seenBuffIds, uint nowTick)
        {
            if (mpEstimates.Count == 0) return;
            mpPruneKeys.Clear();

            foreach (KeyValuePair<long, MpBuffEstimate> kv in mpEstimates)
            {
                int npcIdx = (int)(kv.Key >> 32);
                int buffId = (int)(kv.Key & 0xFFFFFFFFL);
                bool stale = (nowTick - kv.Value.LastUpdateCount) > MpStaleEstimateTicks;
                bool missingOnTrackedPart = false;
                if (!stale && !seenBuffIds.Contains(buffId))
                {
                    for (int p = 0; p < evalParts.Count; p++)
                    {
                        if (evalParts[p].whoAmI == npcIdx)
                        {
                            missingOnTrackedPart = true;
                            break;
                        }
                    }
                }
                if (stale || missingOnTrackedPart)
                {
                    mpPruneKeys.Add(kv.Key);
                }
            }

            for (int i = 0; i < mpPruneKeys.Count; i++)
            {
                mpEstimates.Remove(mpPruneKeys[i]);
            }
        }

        private bool ConsumeRecentOffhandCast(int buffId, uint nowTick)
        {
            uint castTick;
            if (!mpPendingOffhandCastTick.TryGetValue(buffId, out castTick)) return false;
            uint age = nowTick - castTick;
            if (age <= MpPendingCastWindowTicks)
            {
                mpPendingOffhandCastTick.Remove(buffId);
                return true;
            }
            mpPendingOffhandCastTick.Remove(buffId);
            return false;
        }

        private static long MakeNpcBuffKey(int npcIndex, int buffId)
        {
            return ((long)npcIndex << 32) | (uint)buffId;
        }

        private static int ComputeElapsedTicks(uint nowTick, uint lastTick)
        {
            uint diff = nowTick - lastTick;
            if (diff > 120u) return 120;
            return (int)diff;
        }

        private static int GetDefaultDurationTicks(int buffId)
        {
            BossDebuffDefinition def;
            if (BossDebuffCatalog.TryGetDebuff(buffId, out def))
            {
                return (int)Math.Round(def.DefaultDurationSeconds * 60f);
            }
            return 360;
        }

        private static bool IsMeleeOrWhipItem(Item item)
        {
            if (item == null || item.IsAir || item.type <= 0) return false;
            return item.melee || (item.shoot > 0 && item.shoot < ProjectileID.Sets.IsAWhip.Length && ProjectileID.Sets.IsAWhip[item.shoot]);
        }

        private static int GetActiveMeleeFlaskBuffId(Player player)
        {
            if (player == null) return 0;
            // Terraria meleeEnchant values: 1=Venom, 2=CursedFlames, 3=Fire, 5=Ichor, 6=Nanites, 7=Confetti, 8=Poison
            switch (player.meleeEnchant)
            {
                case 1: return BossDebuffCatalog.BuffVenom;
                case 2: return BossDebuffCatalog.BuffCursedInferno;
                case 3: return BossDebuffCatalog.BuffOnFire;
                case 5: return BossDebuffCatalog.BuffIchor;
                default: return 0;
            }
        }

        private static int CompareCandidates(OffhandRefreshCandidate a, OffhandRefreshCandidate b)
        {
            return b.Priority.CompareTo(a.Priority);
        }
    }
}
