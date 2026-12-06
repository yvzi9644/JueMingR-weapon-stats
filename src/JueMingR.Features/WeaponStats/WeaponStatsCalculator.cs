using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JueMingR.Features.WeaponStats
{
    // Pure, deterministic weapon stat and attack-speed breakpoint calculator.
    // Zero Terraria/XNA dependencies so it can be thoroughly unit-tested.
    public static class WeaponStatsCalculator
    {
        public static WeaponStatsViewModel Compute(WeaponObservationSnapshot snapshot)
        {
            var model = new WeaponStatsViewModel();
            if (snapshot == null || !snapshot.HasWeapon)
            {
                model.HasWeapon = false;
                model.WeaponHeaderText = "当前未手持武器";
                model.WeaponPrefixEffectText = string.Empty;
                model.AttackSpeed = new AttackSpeedResult();
                model.Damage = snapshot != null ? ComputeDamage(snapshot, 1f) : new DamageResult();
                model.Dot = new DotResult();
                model.Summon = BuildSummonResult(snapshot);
                if (snapshot != null) CollectDefenseSources(snapshot, model.DefenseSources);
                return model;
            }

            model.HasWeapon = true;
            model.WeaponIconType = snapshot.WeaponType;
            model.DamageClass = snapshot.DamageClass;

            WeaponPrefixInfo prefixInfo;
            WeaponStatsCatalog.TryGetWeaponPrefix(snapshot.WeaponPrefixId, snapshot.WeaponPrefixName, out prefixInfo);

            string classDisplay = FormatDamageClass(snapshot.DamageClass);
            string prefixName = !string.IsNullOrEmpty(snapshot.WeaponPrefixName)
                ? snapshot.WeaponPrefixName
                : (prefixInfo != null ? prefixInfo.Name : string.Empty);

            model.WeaponHeaderText = string.IsNullOrEmpty(prefixName)
                ? string.Format(CultureInfo.InvariantCulture, "{0} ({1})", snapshot.WeaponName, classDisplay)
                : string.Format(CultureInfo.InvariantCulture, "{0} · {1} ({2})", snapshot.WeaponName, prefixName, classDisplay);

            model.WeaponPrefixEffectText = FormatPrefixEffects(prefixInfo);

            // 1. Collect itemized sources (accessory prefixes, buffs, armor, armor set, accessories, weapon crit).
            float sumDamage = 0f;
            float sumSpeed = 0f;
            float sumCrit = 0f;
            CollectSources(snapshot, model.Sources, ref sumDamage, ref sumSpeed, ref sumCrit);

            // 2. Reconcile against live player totals so every displayed total matches the live game.
            float liveDamageMultiplier = snapshot.LiveDamageMultiplier > 0.01f
                ? snapshot.LiveDamageMultiplier
                : (1f + sumDamage);
            float liveDamageBonus = liveDamageMultiplier - 1f;

            float liveCumulativeSpeed = snapshot.LiveCumulativeSpeedMultiplier > 0.01f
                ? snapshot.LiveCumulativeSpeedMultiplier
                : (1f + sumSpeed);
            float liveSpeedBonus = liveCumulativeSpeed - 1f;

            int weaponCritTotal = Math.Max(0, snapshot.WeaponBaseCrit + snapshot.WeaponPrefixCrit);
            int basePlayerCrit = snapshot.DamageClass == WeaponDamageClass.Summon || snapshot.DamageClass == WeaponDamageClass.Whip ? 0 : 4;
            float liveNonWeaponCritBonus = Math.Max(0f, snapshot.LiveTotalCritPercent - weaponCritTotal - basePlayerCrit);

            float deltaDamage = liveDamageBonus - sumDamage;
            float deltaSpeed = (snapshot.UsesMeleeSpeed || snapshot.ScalesWithWhipSpeed) ? (liveSpeedBonus - sumSpeed) : 0f;
            float deltaCrit = (snapshot.DamageClass != WeaponDamageClass.Summon && snapshot.DamageClass != WeaponDamageClass.Whip)
                ? (liveNonWeaponCritBonus - sumCrit)
                : 0f;

            // Multiplicative ranged bonuses applied after additive damage bonuses:
            // 1) Shroomite headpieces (1546 Headgear: Arrow ×1.15, 1547 Mask: Bullet ×1.15, 1548 Helmet: Rocket/Special ×1.15)
            // 2) Archery Potion (BuffID 16: Arrow ×1.10)
            float runningMult = 1f + sumDamage;

            if (snapshot.DamageClass == WeaponDamageClass.Ranged)
            {
                int shroomiteId = 0;
                string shroomiteLabel = null;
                for (int i = 0; i < snapshot.Armor.Count; i++)
                {
                    var p = snapshot.Armor[i];
                    if (p == null) continue;
                    if (p.ItemType == 1546 && snapshot.UsesArrowAmmo) { shroomiteId = 1546; shroomiteLabel = "箭矢伤害"; break; }
                    if (p.ItemType == 1547 && snapshot.UsesBulletAmmo) { shroomiteId = 1547; shroomiteLabel = "子弹伤害"; break; }
                    if (p.ItemType == 1548 && snapshot.UsesSpecialistAmmo) { shroomiteId = 1548; shroomiteLabel = "火箭/特殊伤害"; break; }
                }

                if (shroomiteId > 0)
                {
                    float shroomFactor = snapshot.ProbedShroomiteMultiplier > 1.005f ? snapshot.ProbedShroomiteMultiplier : 1.12f;
                    float shroomContribution = runningMult * (shroomFactor - 1f);
                    runningMult *= shroomFactor;
                    // Merge into the existing Shroomite headpiece row (which already has +5% ranged crit)
                    bool merged = false;
                    for (int i = 0; i < model.Sources.Count; i++)
                    {
                        StatSourceEntry existing = model.Sources[i];
                        if (existing.Kind == StatSourceKind.Armor && existing.IconId == shroomiteId)
                        {
                            model.Sources[i] = new StatSourceEntry(
                                existing.Kind,
                                existing.IconId,
                                existing.IsBuffIcon,
                                existing.DisplayName,
                                existing.StackCount,
                                shroomContribution,
                                shroomiteLabel,
                                existing.SpeedBonus,
                                existing.SpeedLabel,
                                existing.CritBonus,
                                existing.CritLabel,
                                true,
                                shroomFactor);
                            merged = true;
                            break;
                        }
                    }
                    if (!merged)
                    {
                        string fallbackName = shroomiteId == 1546 ? "蘑菇矿头饰" : shroomiteId == 1547 ? "蘑菇矿面具" : "蘑菇矿头盔";
                        model.Sources.Add(new StatSourceEntry(
                            StatSourceKind.Armor,
                            shroomiteId,
                            false,
                            fallbackName,
                            1,
                            shroomContribution,
                            shroomiteLabel,
                            0f,
                            "攻速",
                            0f,
                            "远程暴击",
                            true,
                            shroomFactor));
                    }
                    sumDamage += shroomContribution;
                    deltaDamage = liveDamageBonus - sumDamage;
                }
            }

            if (snapshot.UsesArrowAmmo)
            {
                ActiveBuffObservation archeryBuff = null;
                for (int i = 0; i < snapshot.Buffs.Count; i++)
                {
                    if (snapshot.Buffs[i] != null && snapshot.Buffs[i].BuffType == 16)
                    {
                        archeryBuff = snapshot.Buffs[i];
                        break;
                    }
                }
                if (archeryBuff != null)
                {
                    float archeryContribution = runningMult * 0.10f;
                    runningMult *= 1.10f;
                    string archeryName = string.IsNullOrEmpty(archeryBuff.Name) ? "箭术" : archeryBuff.Name;
                    model.Sources.Add(new StatSourceEntry(
                        StatSourceKind.Buff,
                        16,
                        true,
                        archeryName,
                        1,
                        archeryContribution,
                        "箭矢伤害",
                        0f,
                        "攻速",
                        0f,
                        "暴击",
                        true,
                        1.10f));
                    sumDamage += archeryContribution;
                    deltaDamage = liveDamageBonus - sumDamage;
                }
            }

            if (Math.Abs(deltaDamage) > 0.008f || Math.Abs(deltaSpeed) > 0.008f || Math.Abs(deltaCrit) >= 1f)
            {
                model.Sources.Add(new StatSourceEntry(
                    StatSourceKind.Other,
                    0,
                    false,
                    "其他增益",
                    1,
                    Math.Abs(deltaDamage) > 0.008f ? deltaDamage : 0f,
                    "伤害",
                    Math.Abs(deltaSpeed) > 0.008f ? deltaSpeed : 0f,
                    "攻速",
                    Math.Abs(deltaCrit) >= 1f ? deltaCrit : 0f,
                    "暴击"));
                if (Math.Abs(deltaDamage) > 0.008f) sumDamage += deltaDamage;
                if (Math.Abs(deltaSpeed) > 0.008f) sumSpeed += deltaSpeed;
                if (Math.Abs(deltaCrit) >= 1f) sumCrit += deltaCrit;
            }

            // Weapon's own crit entry (matches screenshot e.g. "泰拉刃 | 近战暴击 +5.0%")
            if (weaponCritTotal > 0 && snapshot.DamageClass != WeaponDamageClass.Summon && snapshot.DamageClass != WeaponDamageClass.Whip)
            {
                model.Sources.Add(new StatSourceEntry(
                    StatSourceKind.Weapon,
                    snapshot.WeaponType,
                    false,
                    snapshot.WeaponName,
                    1,
                    0f,
                    "伤害",
                    0f,
                    "攻速",
                    weaponCritTotal,
                    FormatClassCritLabel(snapshot.DamageClass)));
            }

            // 3. Compute Attack Speed & Breakpoint (攻速与下一阈值)
            model.AttackSpeed = ComputeAttackSpeed(snapshot, liveCumulativeSpeed);

            // 4. Compute Damage & Variance (0.85 - 1.15)
            model.Damage = ComputeDamage(snapshot, liveDamageMultiplier);

            // 5. DoT & Summon
            model.Dot = new DotResult
            {
                CurrentDps = Math.Max(0f, snapshot.DotCurrentDps),
                AverageDps = Math.Max(0f, snapshot.DotAverageDps)
            };
            model.Summon = BuildSummonResult(snapshot);
            CollectDefenseSources(snapshot, model.DefenseSources);

            // 6. Footer totals (independent of weapon's own crit)
            model.TotalNonWeaponDamagePercent = liveDamageBonus * 100f;
            model.TotalNonWeaponSpeedPercent = liveSpeedBonus * 100f;
            model.TotalNonWeaponCritPercent = Math.Max(0f, snapshot.LiveTotalCritPercent - weaponCritTotal);

            return model;
        }

        public static AttackSpeedResult ComputeAttackSpeed(WeaponObservationSnapshot snapshot, float cumulativeSpeedMultiplier)
        {
            var result = new AttackSpeedResult();
            int prefixedUseTime = Math.Max(1, snapshot.PrefixedUseTime > 0 ? snapshot.PrefixedUseTime : snapshot.BaseUseTime);
            int prefixedUseAnim = Math.Max(1, snapshot.PrefixedUseAnimation > 0 ? snapshot.PrefixedUseAnimation : prefixedUseTime);

            float cumulative = Math.Max(0.1f, cumulativeSpeedMultiplier);
            float cumulativeBonus = cumulative - 1f;

            bool scales = snapshot.UsesMeleeSpeed || snapshot.ScalesWithWhipSpeed;
            float coeff = scales ? Math.Max(0f, snapshot.WeaponAttackSpeedCoefficient) : 0f;

            result.CumulativeMultiplier = cumulative;
            result.CumulativeBonusPercent = cumulativeBonus * 100f;
            result.WeaponCoefficient = coeff;
            result.SpeedUnaffected = !scales || coeff <= 0.0001f;

            float effectiveMultiplier;
            if (result.SpeedUnaffected)
            {
                effectiveMultiplier = 1f;
            }
            else if (snapshot.LiveEffectiveSpeedMultiplier > 0.01f)
            {
                effectiveMultiplier = snapshot.LiveEffectiveSpeedMultiplier;
            }
            else
            {
                effectiveMultiplier = Math.Max(0.1f, 1f + cumulativeBonus * coeff);
            }

            result.EffectiveMultiplier = effectiveMultiplier;
            result.EffectiveBonusPercent = (effectiveMultiplier - 1f) * 100f;

            float rawUseTime = prefixedUseTime / effectiveMultiplier;
            float rawUseAnim = prefixedUseAnim / effectiveMultiplier;
            int roundedUseTime = Math.Max(1, (int)Math.Floor(rawUseTime + 1e-4f));
            int roundedUseAnim = Math.Max(1, (int)Math.Floor(rawUseAnim + 1e-4f));

            result.RawUseTimeFrames = rawUseTime;
            result.RoundedUseTimeFrames = roundedUseTime;
            result.ShowSwingFrames = snapshot.IsMeleeSwing;
            result.ActualSwingFrames = snapshot.IsMeleeSwing ? Math.Max(1, roundedUseAnim - 1) : roundedUseAnim;

            int cycleFrames = Math.Max(1, Math.Max(roundedUseTime, roundedUseAnim));
            result.AttacksPerSecond = 60f / cycleFrames;

            // Breakpoint calculation:
            // 1) Next threshold: extra cumulative attack speed (%) required to drop roundedUseTime
            //    from N to N - 1 (rounded UP to 0.1% so adding it always reaches the next frame).
            // 2) Current floor & overflow: safe cumulative attack speed (%) above the floor of the
            //    current frame N (rounded DOWN to 0.1% so removing it never slips to N + 1).
            int equippedViolent = 0;
            if (snapshot.Accessories != null)
            {
                for (int i = 0; i < snapshot.Accessories.Count; i++)
                {
                    if (snapshot.Accessories[i] != null && snapshot.Accessories[i].PrefixId == 80)
                    {
                        equippedViolent++;
                    }
                }
            }
            result.EquippedViolentCount = equippedViolent;

            if (result.SpeedUnaffected)
            {
                result.HasNextThreshold = false;
                result.IsAtMinimumFrame = false;
                result.HasCurrentThresholdFloor = false;
            }
            else
            {
                // Current frame N requires prefixedUseTime / eff < N + 1.
                // Use symmetric 0.001-frame margin so dropping by OverflowSpeedPercent stays inside N.
                float floorRaw = (roundedUseTime + 1) - 0.001f;
                float minEffective = Math.Max(1f, prefixedUseTime / floorRaw);
                float minEffectiveBonus = minEffective - 1f;
                float minCumulativeBonus = minEffectiveBonus / coeff;

                float minSpeedPercent = (float)(Math.Ceiling(Math.Max(0.0, minCumulativeBonus) * 1000.0) / 10.0);
                if (cumulativeBonus >= 0f)
                {
                    float currentBonusFloor = (float)(Math.Floor(cumulativeBonus * 1000.0) / 10.0);
                    if (minSpeedPercent > currentBonusFloor)
                    {
                        minSpeedPercent = currentBonusFloor;
                    }
                }

                float rawOverflowBonus = cumulativeBonus > 0f ? (cumulativeBonus - minCumulativeBonus) : 0f;
                float overflowPercent = rawOverflowBonus > 0.0005f
                    ? (float)(Math.Floor(rawOverflowBonus * 1000.0) / 10.0)
                    : 0f;

                result.HasCurrentThresholdFloor = true;
                result.CurrentThresholdMinSpeedPercent = minSpeedPercent;
                result.CurrentThresholdOverflowSpeedPercent = overflowPercent;
                result.OverflowViolentEquivalents = overflowPercent >= 4.0f
                    ? (int)Math.Floor(overflowPercent / 4.0)
                    : 0;

                if (roundedUseTime <= 1)
                {
                    result.HasNextThreshold = false;
                    result.IsAtMinimumFrame = true;
                }
                else
                {
                    // Target: prefixedUseTime / nextEff < roundedUseTime
                    // Use a tiny float safety margin (0.001 frames) so Terraria's
                    // (int)(useTime / speed) reliably truncates to roundedUseTime - 1.
                    float targetRaw = roundedUseTime - 0.001f;
                    float requiredEffective = prefixedUseTime / targetRaw;
                    float requiredEffectiveBonus = requiredEffective - 1f;
                    float requiredCumulativeBonus = requiredEffectiveBonus / coeff;
                    float deltaBonus = requiredCumulativeBonus - cumulativeBonus;

                    // Round up to 0.1% so the displayed requirement is always sufficient.
                    float extraPercent = (float)(Math.Ceiling(Math.Max(0.0001, deltaBonus) * 1000.0) / 10.0);
                    float nextCumulativeBonus = cumulativeBonus + extraPercent / 100f;
                    float nextEffective = 1f + nextCumulativeBonus * coeff;
                    float nextRaw = prefixedUseTime / nextEffective;
                    int nextRounded = Math.Max(1, (int)Math.Floor(nextRaw + 1e-4f));

                    result.HasNextThreshold = true;
                    result.IsAtMinimumFrame = false;
                    result.NextThresholdExtraSpeedPercent = extraPercent;
                    result.NextThresholdRawFrames = nextRaw;
                    result.NextThresholdRoundedFrames = nextRounded;
                    result.NextThresholdDpsGainPercent = nextRounded > 0 && nextRounded < roundedUseTime
                        ? (((float)roundedUseTime / nextRounded) - 1f) * 100f
                        : 0f;
                }
            }

            return result;
        }

        public static bool ShouldAlertMissingBanner(int recentKills, int killsPerBanner, bool isCovered)
        {
            if (isCovered) return false;
            int threshold = killsPerBanner > 0 ? killsPerBanner : 50;
            return recentKills >= threshold;
        }

        // Deduplicates uncovered banner candidates by BannerId, merges highest availability
        // (InBag > Claimable > None) and summed kill/nearby priority, and sorts most actionable first.
        public static MissingBannerSummary BuildMissingBannerSummary(
            IReadOnlyList<MissingBannerEntry> rawEntries,
            int activeBannerCount)
        {
            var summary = new MissingBannerSummary
            {
                ActiveBannerCount = activeBannerCount > 0 ? activeBannerCount : 0
            };
            if (rawEntries == null || rawEntries.Count == 0)
            {
                return summary;
            }

            var merged = new Dictionary<int, MissingBannerEntry>(rawEntries.Count);
            for (int i = 0; i < rawEntries.Count; i++)
            {
                MissingBannerEntry item = rawEntries[i];
                if (item == null || item.BannerId <= 0) continue;

                MissingBannerEntry existing;
                if (merged.TryGetValue(item.BannerId, out existing))
                {
                    string name = !string.IsNullOrEmpty(existing.MobName) ? existing.MobName : item.MobName;
                    int count = existing.PriorityCount + item.PriorityCount;
                    MissingBannerAvailability avail = item.Availability > existing.Availability
                        ? item.Availability
                        : existing.Availability;
                    merged[item.BannerId] = new MissingBannerEntry(item.BannerId, name, count, avail);
                }
                else
                {
                    merged[item.BannerId] = item;
                }
            }

            foreach (KeyValuePair<int, MissingBannerEntry> kv in merged)
            {
                MissingBannerEntry entry = kv.Value;
                if (entry.Availability != MissingBannerAvailability.None)
                {
                    summary.HasUrgentOwnedOrClaimable = true;
                }
                summary.Entries.Add(entry);
            }

            summary.Entries.Sort(delegate (MissingBannerEntry a, MissingBannerEntry b)
            {
                int availCmp = ((int)b.Availability).CompareTo((int)a.Availability);
                if (availCmp != 0) return availCmp;
                int countCmp = b.PriorityCount.CompareTo(a.PriorityCount);
                if (countCmp != 0) return countCmp;
                int nameCmp = string.CompareOrdinal(a.MobName, b.MobName);
                if (nameCmp != 0) return nameCmp;
                return a.BannerId.CompareTo(b.BannerId);
            });

            return summary;
        }

        // Exact replica of Terraria 1.4.6.2 NPC.Spawner.GetSpawnArea tile dimensions.
        // In Terraria 1.4.5+ / 1.4.6.2, NPC.sWidth = 1920 (120 tiles) and NPC.sHeight = 1200 (75 tiles),
        // giving standard Safe = 124x78 (+/-62, +/-39) and Spawn = 168x104 (+/-84, +/-52),
        // with dynamic Sniper Rifle / Binoculars / Scope expansion and Dual Dungeons underground safe-zone halving.
        public static SpawnZoneDimensions ComputeVanillaSpawnZoneDimensions(
            int screenWidthPx,
            int screenHeightPx,
            bool holdingSniperRifle,
            bool holdingBinoculars,
            bool hasScopeAccessory,
            bool isDualDungeonUnderground)
        {
            int tilesW = (screenWidthPx > 0 ? screenWidthPx : 1920) / 16;
            int tilesH = (screenHeightPx > 0 ? screenHeightPx : 1200) / 16;

            int spawnHalfX = (int)((double)tilesW * 0.7);
            int spawnHalfY = (int)((double)tilesH * 0.7);
            int safeHalfX = (int)((double)tilesW * 0.52);
            int safeHalfY = (int)((double)tilesH * 0.52);

            bool expanded = holdingSniperRifle || holdingBinoculars || hasScopeAccessory;
            string expansionTag = string.Empty;
            if (expanded)
            {
                float div;
                if (holdingSniperRifle && hasScopeAccessory)
                {
                    div = 1.25f;
                    expansionTag = "狙击+镜";
                }
                else if (holdingSniperRifle)
                {
                    div = 1.5f;
                    expansionTag = "狙击枪";
                }
                else if (holdingBinoculars)
                {
                    div = 1.5f;
                    expansionTag = "望远镜";
                }
                else
                {
                    div = 2.0f;
                    expansionTag = "瞄准镜";
                }

                int addX = (int)((double)tilesW * 0.5 / (double)div);
                int addY = (int)((double)tilesH * 0.5 / (double)div);
                spawnHalfX += addX;
                spawnHalfY += addY;
                safeHalfX += addX;
                safeHalfY += addY;
            }

            return new SpawnZoneDimensions
            {
                SafeWidth = isDualDungeonUnderground ? safeHalfX : (safeHalfX * 2),
                SafeHeight = isDualDungeonUnderground ? safeHalfY : (safeHalfY * 2),
                SpawnWidth = spawnHalfX * 2,
                SpawnHeight = spawnHalfY * 2,
                BaseSafeHalfX = safeHalfX,
                BaseSafeHalfY = safeHalfY,
                SpawnHalfX = spawnHalfX,
                SpawnHalfY = spawnHalfY,
                IsScopeExpanded = expanded,
                IsDualDungeonHalved = isDualDungeonUnderground,
                ExpansionTag = expansionTag
            };
        }

        // Exact tile-coordinate replica of BOTH Terraria 1.4.6.2 spawning gates:
        //   1) Spawner.GetSpawnArea(player): centered on player.position.ToTileCoordinates() (top-left tile)
        //   2) Spawner.CheckNotSpawningOnScreen(tx, ty): blocks any 16x16 tile intersecting
        //      [Center.X - sWidth/2 - safeRangeX, Center.Y - sHeight/2 - safeRangeY,
        //       sWidth + 2*safeRangeX, sHeight + 2*safeRangeY] (unless Dual Dungeons insideUnbreakableWalls).
        // Under normal non-scope conditions, CheckNotSpawningOnScreen (~128x81 tiles) is strictly wider
        // than safeArea (124x78 tiles), so the effective no-spawn safe zone is their exact union.
        public static SpawnZoneTileBounds ComputeVanillaSpawnZoneBounds(
            float playerPosX,
            float playerPosY,
            float playerCenterX,
            float playerCenterY,
            int screenWidthPx,
            int screenHeightPx,
            bool holdingSniperRifle,
            bool holdingBinoculars,
            bool hasScopeAccessory,
            bool isDualDungeonUnderground,
            bool skipOnScreenCheck)
        {
            int sWidth = screenWidthPx > 0 ? screenWidthPx : 1920;
            int sHeight = screenHeightPx > 0 ? screenHeightPx : 1200;
            SpawnZoneDimensions dims = ComputeVanillaSpawnZoneDimensions(
                sWidth,
                sHeight,
                holdingSniperRifle,
                holdingBinoculars,
                hasScopeAccessory,
                isDualDungeonUnderground);

            int originX = FloorDiv16((int)Math.Floor(playerPosX));
            int originY = FloorDiv16((int)Math.Floor(playerPosY));

            // FindSpawnTile picks (x, y) in [originY - SpawnHalfY .. originY + SpawnHalfY - 1],
            // rejects if tile[x, y] is solid, then scans downward (y++) to the solid floor tile.
            // Thus the highest spawnable solid ground tile is originY - SpawnHalfY + 1 (e.g. oy - 51,
            // matching vanilla Ruler 54 tiles up), giving effective ground-spawn height SpawnHeight - 1 (103).
            int spawnLeft = originX - (dims.SpawnWidth / 2);
            int spawnTop = originY - (dims.SpawnHeight / 2) + 1;
            int spawnHeight = Math.Max(1, dims.SpawnHeight - 1);

            int safeLeft = originX - (dims.SafeWidth / 2);
            int safeTop = originY - (dims.SafeHeight / 2);
            int safeRightExcl = safeLeft + dims.SafeWidth;
            int safeBottomExcl = safeTop + dims.SafeHeight;

            if (!skipOnScreenCheck)
            {
                int halfW = sWidth / 2;
                int halfH = sHeight / 2;
                int screenLeftPx = (int)(playerCenterX - halfW - dims.BaseSafeHalfX);
                int screenTopPx = (int)(playerCenterY - halfH - dims.BaseSafeHalfY);
                int screenRightPx = screenLeftPx + sWidth + dims.BaseSafeHalfX * 2;
                int screenBottomPx = screenTopPx + sHeight + dims.BaseSafeHalfY * 2;

                int screenSafeLeft = FloorDiv16(screenLeftPx);
                int screenSafeRightExcl = FloorDiv16(screenRightPx - 1) + 1;
                int screenSafeTop = FloorDiv16(screenTopPx);
                int screenSafeBottomExcl = FloorDiv16(screenBottomPx - 1) + 1;

                if (screenSafeLeft < safeLeft) safeLeft = screenSafeLeft;
                if (screenSafeRightExcl > safeRightExcl) safeRightExcl = screenSafeRightExcl;
                if (screenSafeTop < safeTop) safeTop = screenSafeTop;
                if (screenSafeBottomExcl > safeBottomExcl) safeBottomExcl = screenSafeBottomExcl;
            }

            return new SpawnZoneTileBounds
            {
                OriginX = originX,
                OriginY = originY,
                SpawnLeft = spawnLeft,
                SpawnTop = spawnTop,
                SpawnWidth = dims.SpawnWidth,
                SpawnHeight = spawnHeight,
                SafeLeft = safeLeft,
                SafeTop = safeTop,
                SafeWidth = safeRightExcl - safeLeft,
                SafeHeight = safeBottomExcl - safeTop,
                Dimensions = dims
            };
        }

        private static int FloorDiv16(int value)
        {
            return value >= 0 ? (value >> 4) : -(((-value) + 15) >> 4);
        }

        private static DamageResult ComputeDamage(WeaponObservationSnapshot snapshot, float totalDamageMultiplier)
        {
            int finalDamage = snapshot.FinalWeaponDamage;
            if (finalDamage <= 0)
            {
                int baseDmg = snapshot.PrefixedDamage > 0 ? snapshot.PrefixedDamage : snapshot.BaseDamage;
                finalDamage = Math.Max(0, (int)Math.Round(baseDmg * totalDamageMultiplier));
            }

            int minDamage = finalDamage > 0 ? Math.Max(1, (int)Math.Round(finalDamage * 0.85f)) : 0;
            int maxDamage = finalDamage > 0 ? Math.Max(1, (int)Math.Round(finalDamage * 1.15f)) : 0;
            int critPct = Math.Max(0, Math.Min(100, snapshot.LiveTotalCritPercent));

            // Vanilla Terraria Main.DamageVar(dmg, luck):
            // With probability |clamp(luck, -1, 1)|, re-rolls Uniform(-0.15, +0.15) and takes max (luck > 0) or min (luck < 0).
            // E[max(U1, U2)] = +0.05, E[min(U1, U2)] = -0.05 => E[multiplier] = 1 + 0.05 * clamp(luck, -1, 1).
            float clampedLuck = Math.Max(-1f, Math.Min(1f, snapshot.PlayerLuck));
            float luckMult = 1f + 0.05f * clampedLuck;
            float expectedHit = finalDamage * luckMult;
            float expectedWithCrit = expectedHit * (1f + critPct / 100f);

            return new DamageResult
            {
                TotalDamageMultiplier = totalDamageMultiplier,
                DamageBonusPercent = (totalDamageMultiplier - 1f) * 100f,
                FinalDamage = finalDamage,
                MinDamage = minDamage,
                MaxDamage = maxDamage,
                CritChancePercent = critPct,
                VanillaDps = Math.Max(0, snapshot.VanillaDps),
                PluginDps = Math.Max(0, snapshot.PluginDps),
                PlayerLuck = snapshot.PlayerLuck,
                LuckDamageBonusPercent = 5f * clampedLuck,
                LuckExpectedHitDamage = expectedHit,
                LuckExpectedCritDamage = expectedWithCrit,
                StatMana = snapshot.StatMana,
                StatManaMax = snapshot.StatManaMax,
                ManaRegenPerSecond = snapshot.ManaRegenPerSecond,
                ManaCostPercent = snapshot.ManaCostMultiplier * 100f,
                PlayerMaxLife = Math.Max(1, snapshot.PlayerMaxLife),
                PlayerDefense = snapshot.PlayerDefense,
                PlayerEndurancePercent = snapshot.PlayerEndurance * 100f,
                PlayerLifeRegenPerSecond = snapshot.PlayerLifeRegenPerSecond,
                DefenseEffectiveness = snapshot.DefenseEffectiveness > 0.1f ? snapshot.DefenseEffectiveness : 0.5f,
                BossRefPresetId = snapshot.BossRefPresetId,
                BossRefPresetCount = snapshot.BossRefPresetCount > 0 ? snapshot.BossRefPresetCount : WeaponStatsCatalog.BossPresets.Length,
                BossRefStageTag = string.IsNullOrEmpty(snapshot.BossRefStageTag) ? "" : snapshot.BossRefStageTag,
                BossRefLabel = string.IsNullOrEmpty(snapshot.BossRefLabel) ? "经典·Boss" : snapshot.BossRefLabel,
                BossRefShortName = string.IsNullOrEmpty(snapshot.BossRefShortName) ? "Boss" : snapshot.BossRefShortName,
                BossRefDisplayName = string.IsNullOrEmpty(snapshot.BossRefDisplayName) ? "自动 · Boss" : snapshot.BossRefDisplayName,
                BossRefLightLabel = string.IsNullOrEmpty(snapshot.BossRefLightLabel) ? "弹幕" : snapshot.BossRefLightLabel,
                BossRefMedLabel = string.IsNullOrEmpty(snapshot.BossRefMedLabel) ? "接触" : snapshot.BossRefMedLabel,
                BossRefHeavyLabel = string.IsNullOrEmpty(snapshot.BossRefHeavyLabel) ? "重击" : snapshot.BossRefHeavyLabel,
                BossRefIsAuto = snapshot.BossRefIsAuto,
                BossRefIsLiveBoss = snapshot.BossRefIsLiveBoss,
                IsWorldFtw = snapshot.IsWorldFtw,
                IsWorldLegendary = snapshot.IsWorldLegendary,
                BossRefFtwActive = snapshot.BossRefFtwActive,
                BossRefFtwSummary = snapshot.BossRefFtwSummary ?? string.Empty,
                BossAttackRows = BuildBossAttackRows(snapshot),
                BossRefHitDamage = snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100,
                BossRefMedHitDamage = snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120,
                BossRefHeavyHitDamage = snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150,
                CurrentBossDamageTaken = ComputeBossDamageTaken(snapshot, snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100, 1f),
                CurrentBossDamageTakenMax = ComputeBossDamageTaken(snapshot, snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100, 1.15f),
                CurrentBossMitigationPercent = ComputeBossMitigationPercent(snapshot, snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100),
                CurrentHitsToDie = ComputeBossHitsToDie(snapshot, snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100, 1f),
                CurrentSafeHitsToDie = ComputeBossHitsToDie(snapshot, snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100, 1.15f),
                CurrentEhp = ComputeBossEhp(snapshot, snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100),
                CurrentBossMedTaken = ComputeBossDamageTaken(snapshot, snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120, 1f),
                CurrentBossMedTakenMax = ComputeBossDamageTaken(snapshot, snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120, 1.15f),
                CurrentBossMedMitigationPercent = ComputeBossMitigationPercent(snapshot, snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120),
                CurrentMedHitsToDie = ComputeBossHitsToDie(snapshot, snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120, 1f),
                CurrentMedSafeHitsToDie = ComputeBossHitsToDie(snapshot, snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120, 1.15f),
                CurrentMedEhp = ComputeBossEhp(snapshot, snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120),
                CurrentBossHeavyTaken = ComputeBossDamageTaken(snapshot, snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150, 1f),
                CurrentBossHeavyTakenMax = ComputeBossDamageTaken(snapshot, snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150, 1.15f),
                CurrentBossHeavyMitigationPercent = ComputeBossMitigationPercent(snapshot, snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150),
                CurrentHeavyHitsToDie = ComputeBossHitsToDie(snapshot, snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150, 1f),
                CurrentHeavySafeHitsToDie = ComputeBossHitsToDie(snapshot, snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150, 1.15f),
                CurrentHeavyEhp = ComputeBossEhp(snapshot, snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150)
            };
        }

        private static BossAttackDamageRow[] BuildBossAttackRows(WeaponObservationSnapshot snapshot)
        {
            BossDamagePreset[] presets = WeaponStatsCatalog.BossPresets;
            BossDamagePreset preset = null;
            if (snapshot.BossRefPresetId > 0 && snapshot.BossRefPresetId <= presets.Length)
            {
                preset = presets[snapshot.BossRefPresetId - 1];
            }

            if (preset == null || preset.Attacks == null || preset.Attacks.Length == 0)
            {
                int light = snapshot.BossRefHitDamage > 0 ? snapshot.BossRefHitDamage : 100;
                int med = snapshot.BossRefMedHitDamage > 0 ? snapshot.BossRefMedHitDamage : 120;
                int heavy = snapshot.BossRefHeavyHitDamage > 0 ? snapshot.BossRefHeavyHitDamage : 150;
                return new BossAttackDamageRow[]
                {
                    BuildSingleAttackRow(snapshot, string.IsNullOrEmpty(snapshot.BossRefHeavyLabel) ? "重击/本体" : snapshot.BossRefHeavyLabel, "近战", heavy, false, false, false, ""),
                    BuildSingleAttackRow(snapshot, string.IsNullOrEmpty(snapshot.BossRefMedLabel) ? "常规接触" : snapshot.BossRefMedLabel, "近战", med, false, false, false, ""),
                    BuildSingleAttackRow(snapshot, string.IsNullOrEmpty(snapshot.BossRefLightLabel) ? "弹幕/普攻" : snapshot.BossRefLightLabel, "弹幕", light, false, false, false, "")
                };
            }

            BossAttackSpec[] specs = preset.Attacks;
            BossAttackDamageRow[] rows = new BossAttackDamageRow[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                BossAttackSpec spec = specs[i];
                int raw = ResolveAttackRawDamage(spec, snapshot.IsMasterMode, snapshot.IsExpertMode, snapshot.IsWorldFtw, snapshot.IsWorldLegendary, snapshot.BossRefFtwActive);
                rows[i] = BuildSingleAttackRow(
                    snapshot,
                    spec.Name,
                    spec.Category,
                    raw,
                    spec.IsInstantKill,
                    spec.FtwDamageBoost,
                    spec.FtwMechanicChanged,
                    spec.FtwTag);
            }
            return rows;
        }

        private static int ResolveAttackRawDamage(BossAttackSpec spec, bool isMaster, bool isExpert, bool isWorldFtw, bool isWorldLegendary, bool ftwActive)
        {
            if (spec.IsInstantKill)
            {
                return spec.MasterDamage;
            }

            // Underlying pre-FTW world difficulty tier:
            // 3 = Master (Master+FTW = Legendary 4.0)
            // 2 = Expert (Expert+FTW = displayed as Master 3.0; projectiles stay 2x Expert, contact = 4x Classic = 2x Expert!)
            // 1 = Classic (Classic+FTW = displayed as Expert 2.0; projectiles stay 1x Classic, contact = 2x Classic!)
            // 0 = Journey 0.5x (Journey+FTW = displayed as Classic 1.0; projectiles 0.5x, contact 1.5x)
            int baseTier = isWorldFtw
                ? (isWorldLegendary ? 3 : (isMaster ? 2 : (isExpert ? 1 : 0)))
                : (isMaster ? 3 : (isExpert ? 2 : 1));

            int baseRaw;
            if (baseTier >= 3)
            {
                baseRaw = spec.MasterDamage;
            }
            else if (baseTier == 2)
            {
                baseRaw = spec.ExpertDamage;
            }
            else if (baseTier == 1)
            {
                baseRaw = spec.ClassicDamage;
            }
            else
            {
                baseRaw = spec.ClassicDamage > 0 ? Math.Max(1, (int)Math.Round(spec.ClassicDamage * 0.5)) : 0;
            }

            if (!ftwActive)
            {
                return baseRaw;
            }

            // Classic+FTW enables Expert AI (Main.expertMode == true), so Expert-only attacks become active
            if (baseTier == 1 && baseRaw <= 0 && spec.ExpertDamage > 0)
            {
                baseRaw = spec.ExpertDamage;
            }

            if (baseRaw <= 0)
            {
                return 0;
            }

            double scaled = baseRaw;
            if (spec.FtwDamageBoost)
            {
                if (baseTier >= 3)
                {
                    // Master + FTW (Legendary): (3x + 1x) * 4/3 = 5.333x Classic = 16/9 (~1.7778x) Master
                    scaled = spec.MasterDamage * (16.0 / 9.0);
                }
                else if (baseTier == 2)
                {
                    // Expert + FTW (displayed as Master): (2x + 1x) * 4/3 = 4.0x Classic = 2.0x Expert
                    scaled = spec.ExpertDamage * 2.0;
                }
                else if (baseTier == 1)
                {
                    // Classic + FTW (displayed as Expert): (1x + 1x) = 2.0x Classic = Expert
                    scaled = spec.ExpertDamage > 0 ? spec.ExpertDamage : spec.ClassicDamage * 2.0;
                }
                else
                {
                    // Journey 0.5x + FTW (displayed as Classic): (0.5x + 1x) = 1.5x Classic
                    scaled = spec.ClassicDamage * 1.5;
                }
            }

            if (Math.Abs(spec.FtwExtraMult - 1f) > 0.001f)
            {
                scaled = scaled * spec.FtwExtraMult;
            }

            return Math.Max(1, (int)Math.Round(scaled));
        }

        private static BossAttackDamageRow BuildSingleAttackRow(
            WeaponObservationSnapshot snapshot,
            string name,
            string category,
            int rawDamage,
            bool isInstantKill,
            bool ftwDamageBoost,
            bool ftwMechanicChanged,
            string ftwTag)
        {
            if (rawDamage <= 0 && !isInstantKill)
            {
                return new BossAttackDamageRow
                {
                    Name = name,
                    Category = category,
                    RawDamage = 0,
                    IsUnavailableInDifficulty = true,
                    FtwDamageBoost = ftwDamageBoost,
                    FtwMechanicChanged = ftwMechanicChanged,
                    FtwTag = ftwTag ?? string.Empty
                };
            }

            if (isInstantKill)
            {
                return new BossAttackDamageRow
                {
                    Name = name,
                    Category = category,
                    RawDamage = rawDamage,
                    DamageTakenMin = rawDamage,
                    DamageTaken = rawDamage,
                    DamageTakenMax = rawDamage,
                    MitigationPercent = 0f,
                    HitsToDie = 1,
                    SafeHitsToDie = 1,
                    IsOneShot = true,
                    IsInstantKill = true,
                    FtwDamageBoost = ftwDamageBoost,
                    FtwMechanicChanged = ftwMechanicChanged,
                    FtwTag = ftwTag ?? string.Empty
                };
            }

            int takenMin = ComputeBossDamageTaken(snapshot, rawDamage, 0.85f);
            int taken = ComputeBossDamageTaken(snapshot, rawDamage, 1f);
            int takenMax = ComputeBossDamageTaken(snapshot, rawDamage, 1.15f);
            float mit = ComputeBossMitigationPercent(snapshot, rawDamage);
            int hits = ComputeBossHitsToDie(snapshot, rawDamage, 1f);
            int safeHits = ComputeBossHitsToDie(snapshot, rawDamage, 1.15f);
            bool oneShot = snapshot.PlayerMaxLife > 0 && takenMax >= snapshot.PlayerMaxLife;

            return new BossAttackDamageRow
            {
                Name = name,
                Category = category,
                RawDamage = rawDamage,
                DamageTakenMin = takenMin,
                DamageTaken = taken,
                DamageTakenMax = takenMax,
                MitigationPercent = mit,
                HitsToDie = hits,
                SafeHitsToDie = safeHits,
                IsOneShot = oneShot,
                IsInstantKill = false,
                FtwDamageBoost = ftwDamageBoost,
                FtwMechanicChanged = ftwMechanicChanged,
                FtwTag = ftwTag ?? string.Empty
            };
        }

        private static float CalcRawBossDamageTaken(WeaponObservationSnapshot snapshot, int rawHit, float varianceMultiplier)
        {
            float varied = Math.Max(1f, rawHit * varianceMultiplier);
            float coeff = snapshot.DefenseEffectiveness > 0.1f ? snapshot.DefenseEffectiveness : 0.5f;
            float dr = Math.Max(0f, Math.Min(0.95f, snapshot.PlayerEndurance));
            float afterDef = Math.Max(1f, varied - Math.Max(0, snapshot.PlayerDefense) * coeff);
            return Math.Max(1f, afterDef * (1f - dr));
        }

        private static int ComputeBossDamageTaken(WeaponObservationSnapshot snapshot, int rawHit, float varianceMultiplier)
        {
            return (int)Math.Round(CalcRawBossDamageTaken(snapshot, rawHit, varianceMultiplier));
        }

        private static float ComputeBossMitigationPercent(WeaponObservationSnapshot snapshot, int rawHit)
        {
            float taken = CalcRawBossDamageTaken(snapshot, rawHit, 1f);
            return rawHit > 0 ? Math.Max(0f, (1f - taken / rawHit) * 100f) : 0f;
        }

        private static int ComputeBossHitsToDie(WeaponObservationSnapshot snapshot, int rawHit, float varianceMultiplier)
        {
            int maxLife = Math.Max(1, snapshot.PlayerMaxLife);
            float taken = CalcRawBossDamageTaken(snapshot, rawHit, varianceMultiplier);
            return Math.Max(1, (int)Math.Ceiling(maxLife / taken));
        }

        private static int ComputeBossEhp(WeaponObservationSnapshot snapshot, int rawHit)
        {
            int maxLife = Math.Max(1, snapshot.PlayerMaxLife);
            float taken = CalcRawBossDamageTaken(snapshot, rawHit, 1f);
            return (int)Math.Round(maxLife * (rawHit / taken));
        }

        private static void CollectDefenseSources(WeaponObservationSnapshot snapshot, List<DefenseSourceEntry> output)
        {
            if (snapshot == null || output == null) return;

            int accountedDef = 0;
            float accountedEnd = 0f;

            // 1. Equipped armor pieces
            int headId = 0;
            for (int i = 0; i < snapshot.Armor.Count; i++)
            {
                EquipmentItemObservation piece = snapshot.Armor[i];
                if (piece == null || piece.ItemType <= 0) continue;
                if (piece.Slot == 0) headId = piece.ItemType;
                SourceBonusDefinition def = piece.ProbedBonus;
                if (def == null) continue;
                if (def.DefenseDelta != 0 || Math.Abs(def.EnduranceDelta) > 0.004f || Math.Abs(def.LifeRegenDelta) >= 0.25f)
                {
                    output.Add(new DefenseSourceEntry(
                        StatSourceKind.Armor,
                        piece.ItemType,
                        false,
                        piece.Name,
                        1,
                        def.DefenseDelta,
                        def.EnduranceDelta * 100f,
                        def.LifeRegenDelta));
                    accountedDef += def.DefenseDelta;
                    accountedEnd += def.EnduranceDelta;
                }
            }

            // 2. Armor set bonus
            if (snapshot.ProbedArmorSetBonus != null)
            {
                SourceBonusDefinition setDef = snapshot.ProbedArmorSetBonus;
                if (setDef.DefenseDelta != 0 || Math.Abs(setDef.EnduranceDelta) > 0.004f || Math.Abs(setDef.LifeRegenDelta) >= 0.25f)
                {
                    string setName = string.IsNullOrEmpty(snapshot.ProbedArmorSetName) ? "套装奖励" : snapshot.ProbedArmorSetName;
                    output.Add(new DefenseSourceEntry(
                        StatSourceKind.ArmorSet,
                        headId,
                        false,
                        setName,
                        1,
                        setDef.DefenseDelta,
                        setDef.EnduranceDelta * 100f,
                        setDef.LifeRegenDelta));
                    accountedDef += setDef.DefenseDelta;
                    accountedEnd += setDef.EnduranceDelta;
                }
            }

            // 3. Equipped accessories (deduplicated by type) & grouped defense prefixes
            var seenAcc = new HashSet<int>();
            var prefixCounts = new Dictionary<int, int>();
            var prefixNames = new Dictionary<int, string>();
            for (int i = 0; i < snapshot.Accessories.Count; i++)
            {
                EquipmentItemObservation acc = snapshot.Accessories[i];
                if (acc == null || acc.ItemType <= 0) continue;

                if (acc.PrefixId > 0)
                {
                    SourceBonusDefinition pDef;
                    string defaultName;
                    if (WeaponStatsCatalog.TryGetAccessoryPrefix(acc.PrefixId, out pDef, out defaultName) &&
                        pDef != null && pDef.DefenseDelta != 0)
                    {
                        int c;
                        prefixCounts.TryGetValue(acc.PrefixId, out c);
                        prefixCounts[acc.PrefixId] = c + 1;
                        if (!prefixNames.ContainsKey(acc.PrefixId))
                        {
                            prefixNames[acc.PrefixId] = !string.IsNullOrEmpty(acc.PrefixName) ? acc.PrefixName : defaultName;
                        }
                    }
                }

                if (!seenAcc.Add(acc.ItemType)) continue;
                SourceBonusDefinition def = acc.ProbedBonus;
                if (def == null) continue;
                if (def.DefenseDelta != 0 || Math.Abs(def.EnduranceDelta) > 0.004f || Math.Abs(def.LifeRegenDelta) >= 0.25f)
                {
                    output.Add(new DefenseSourceEntry(
                        StatSourceKind.Accessory,
                        acc.ItemType,
                        false,
                        acc.Name,
                        1,
                        def.DefenseDelta,
                        def.EnduranceDelta * 100f,
                        def.LifeRegenDelta));
                    accountedDef += def.DefenseDelta;
                    accountedEnd += def.EnduranceDelta;
                }
            }

            foreach (KeyValuePair<int, int> kv in prefixCounts)
            {
                SourceBonusDefinition pDef;
                string defaultName;
                if (!WeaponStatsCatalog.TryGetAccessoryPrefix(kv.Key, out pDef, out defaultName) || pDef == null) continue;
                int totalDef = pDef.DefenseDelta * kv.Value;
                string pName = prefixNames[kv.Key];
                string display = kv.Value > 1
                    ? string.Format(CultureInfo.InvariantCulture, "饰品词缀: {0} ×{1}", pName, kv.Value)
                    : string.Format(CultureInfo.InvariantCulture, "饰品词缀: {0}", pName);
                output.Add(new DefenseSourceEntry(
                    StatSourceKind.AccessoryPrefix,
                    0,
                    false,
                    display,
                    kv.Value,
                    totalDef,
                    0f,
                    0f));
                accountedDef += totalDef;
            }

            // 4. Active defensive / regen buffs
            for (int i = 0; i < snapshot.Buffs.Count; i++)
            {
                ActiveBuffObservation buff = snapshot.Buffs[i];
                if (buff == null || buff.BuffType <= 0) continue;
                SourceBonusDefinition bDef;
                if (!WeaponStatsCatalog.TryGetBuffBonus(buff.BuffType, out bDef) || bDef == null) continue;
                if (bDef.DefenseDelta != 0 || Math.Abs(bDef.EnduranceDelta) > 0.004f || Math.Abs(bDef.LifeRegenDelta) >= 0.25f)
                {
                    output.Add(new DefenseSourceEntry(
                        StatSourceKind.Buff,
                        buff.BuffType,
                        true,
                        buff.Name,
                        1,
                        bDef.DefenseDelta,
                        bDef.EnduranceDelta * 100f,
                        bDef.LifeRegenDelta));
                    accountedDef += bDef.DefenseDelta;
                    accountedEnd += bDef.EnduranceDelta;
                }
            }

            // 5. Reconcile any unaccounted defense / endurance (e.g. Aegis Fruit +4, Broken Armor /2, weapon defense)
            int diffDef = snapshot.PlayerDefense - accountedDef;
            float diffEnd = snapshot.PlayerEndurance - accountedEnd;
            if (diffDef != 0 || Math.Abs(diffEnd) >= 0.008f)
            {
                string label = diffDef < 0 ? "其他防御/减益" : "其他防御/永久加成";
                output.Add(new DefenseSourceEntry(
                    StatSourceKind.Other,
                    0,
                    false,
                    label,
                    1,
                    diffDef,
                    Math.Abs(diffEnd) >= 0.008f ? diffEnd * 100f : 0f,
                    0f));
            }
        }

        private static SummonResult BuildSummonResult(WeaponObservationSnapshot snapshot)
        {
            if (snapshot == null)
            {
                var empty = new SummonResult
                {
                    TagSlots = 1,
                    TagSlotSource = "基础 1",
                    TagDurationMultiplier = 1f,
                    TagDurationSeconds = 4f,
                    MaxMinions = 1,
                    UsedMinionSlots = 0f
                };
                empty.SlotSources.Add(new MinionSlotSourceEntry(0, false, "基础栏位", 1));
                return empty;
            }

            var res = new SummonResult
            {
                TagSlots = snapshot.SummonTagSlots > 0 ? snapshot.SummonTagSlots : 1,
                TagSlotSource = string.IsNullOrEmpty(snapshot.SummonTagSlotSource) ? "基础 1" : snapshot.SummonTagSlotSource,
                TagDurationMultiplier = snapshot.SummonTagDurationMultiplier > 0f ? snapshot.SummonTagDurationMultiplier : 1f,
                TagDurationSeconds = snapshot.SummonTagDurationSeconds > 0f ? snapshot.SummonTagDurationSeconds : 4f,
                WhipRangeBonusPercent = snapshot.WhipRangeBonus * 100f,
                MinionDamageBonusPercent = snapshot.MinionDamageBonus * 100f,
                MaxMinions = Math.Max(1, snapshot.MaxMinions),
                UsedMinionSlots = Math.Max(0f, snapshot.UsedMinionSlots)
            };

            // Build itemized minion slot sources (matching the style of damage sources)
            int accountedSlots = 1;
            res.SlotSources.Add(new MinionSlotSourceEntry(0, false, "基础栏位", 1));

            for (int i = 0; i < snapshot.Buffs.Count; i++)
            {
                ActiveBuffObservation buff = snapshot.Buffs[i];
                if (buff == null || buff.BuffType <= 0) continue;
                SourceBonusDefinition def;
                if (WeaponStatsCatalog.TryGetBuffBonus(buff.BuffType, out def) && def.MinionSlots > 0)
                {
                    res.SlotSources.Add(new MinionSlotSourceEntry(buff.BuffType, true, buff.Name, def.MinionSlots));
                    accountedSlots += def.MinionSlots;
                }
            }

            int headId = 0;
            for (int i = 0; i < snapshot.Armor.Count; i++)
            {
                EquipmentItemObservation piece = snapshot.Armor[i];
                if (piece == null || piece.ItemType <= 0) continue;
                if (piece.Slot == 0) headId = piece.ItemType;
                SourceBonusDefinition def = piece.ProbedBonus;
                if (def == null) WeaponStatsCatalog.TryGetArmorBonus(piece.ItemType, out def);
                if (def != null && def.MinionSlots > 0)
                {
                    res.SlotSources.Add(new MinionSlotSourceEntry(piece.ItemType, false, piece.Name, def.MinionSlots));
                    accountedSlots += def.MinionSlots;
                }
            }

            if (snapshot.ProbedArmorSetBonus != null && snapshot.ProbedArmorSetBonus.MinionSlots > 0)
            {
                string setName = string.IsNullOrEmpty(snapshot.ProbedArmorSetName) ? "套装奖励" : snapshot.ProbedArmorSetName;
                res.SlotSources.Add(new MinionSlotSourceEntry(headId, false, setName, snapshot.ProbedArmorSetBonus.MinionSlots));
                accountedSlots += snapshot.ProbedArmorSetBonus.MinionSlots;
            }

            var seenAcc = new HashSet<int>();
            for (int i = 0; i < snapshot.Accessories.Count; i++)
            {
                EquipmentItemObservation acc = snapshot.Accessories[i];
                if (acc == null || acc.ItemType <= 0 || !seenAcc.Add(acc.ItemType)) continue;
                SourceBonusDefinition def = acc.ProbedBonus;
                if (def == null) WeaponStatsCatalog.TryGetAccessoryBonus(acc.ItemType, out def);
                if (def != null && def.MinionSlots > 0)
                {
                    res.SlotSources.Add(new MinionSlotSourceEntry(acc.ItemType, false, acc.Name, def.MinionSlots));
                    accountedSlots += def.MinionSlots;
                }
            }

            int remainingSlots = res.MaxMinions - accountedSlots;
            if (remainingSlots > 0)
            {
                res.SlotSources.Add(new MinionSlotSourceEntry(0, false, "其他栏位增益", remainingSlots));
            }

            for (int i = 0; i < snapshot.ActiveMinions.Count; i++)
            {
                res.ActiveMinions.Add(snapshot.ActiveMinions[i]);
            }

            return res;
        }

        private static void CollectSources(
            WeaponObservationSnapshot snapshot,
            List<StatSourceEntry> output,
            ref float totalDamage,
            ref float totalSpeed,
            ref float totalCrit)
        {
            WeaponDamageClass cls = snapshot.DamageClass;

            // 1. Aggregate accessory prefixes (e.g. "险恶 ×3", "暴力 ×2")
            var prefixCounts = new Dictionary<int, int>();
            var prefixNames = new Dictionary<int, string>();
            var prefixOrder = new List<int>();
            for (int i = 0; i < snapshot.Accessories.Count; i++)
            {
                EquipmentItemObservation acc = snapshot.Accessories[i];
                if (acc == null || acc.PrefixId <= 0) continue;
                SourceBonusDefinition def;
                string defaultName;
                if (!WeaponStatsCatalog.TryGetAccessoryPrefix(acc.PrefixId, out def, out defaultName)) continue;

                int count;
                if (!prefixCounts.TryGetValue(acc.PrefixId, out count))
                {
                    prefixOrder.Add(acc.PrefixId);
                    prefixNames[acc.PrefixId] = !string.IsNullOrEmpty(acc.PrefixName) ? acc.PrefixName : defaultName;
                }
                prefixCounts[acc.PrefixId] = count + 1;
            }

            for (int i = 0; i < prefixOrder.Count; i++)
            {
                int pid = prefixOrder[i];
                int count = prefixCounts[pid];
                SourceBonusDefinition def;
                string defaultName;
                if (!WeaponStatsCatalog.TryGetAccessoryPrefix(pid, out def, out defaultName)) continue;

                float dmg, spd, crit;
                string dmgLabel, spdLabel, critLabel;
                ExtractApplicable(def, cls, snapshot.UsesMeleeSpeed, snapshot.ScalesWithWhipSpeed,
                    out dmg, out dmgLabel, out spd, out spdLabel, out crit, out critLabel);

                dmg *= count;
                spd *= count;
                crit *= count;

                if (Math.Abs(dmg) > 0.0005f || Math.Abs(spd) > 0.0005f || Math.Abs(crit) > 0.05f)
                {
                    string display = count > 1
                        ? string.Format(CultureInfo.InvariantCulture, "{0} ×{1}", prefixNames[pid], count)
                        : prefixNames[pid];
                    output.Add(new StatSourceEntry(
                        StatSourceKind.AccessoryPrefix,
                        pid,
                        false,
                        display,
                        count,
                        dmg,
                        dmgLabel,
                        spd,
                        spdLabel,
                        crit,
                        critLabel));
                    totalDamage += dmg;
                    totalSpeed += spd;
                    totalCrit += crit;
                }
            }

            // 2. Active Buffs / Potions
            for (int i = 0; i < snapshot.Buffs.Count; i++)
            {
                ActiveBuffObservation buff = snapshot.Buffs[i];
                if (buff == null || buff.BuffType <= 0) continue;
                SourceBonusDefinition def;
                if (!WeaponStatsCatalog.TryGetBuffBonus(buff.BuffType, out def)) continue;

                float dmg, spd, crit;
                string dmgLabel, spdLabel, critLabel;
                ExtractApplicable(def, cls, snapshot.UsesMeleeSpeed, snapshot.ScalesWithWhipSpeed,
                    out dmg, out dmgLabel, out spd, out spdLabel, out crit, out critLabel);

                if (Math.Abs(dmg) > 0.0005f || Math.Abs(spd) > 0.0005f || Math.Abs(crit) > 0.05f)
                {
                    output.Add(new StatSourceEntry(
                        StatSourceKind.Buff,
                        buff.BuffType,
                        true,
                        buff.Name,
                        1,
                        dmg,
                        dmgLabel,
                        spd,
                        spdLabel,
                        crit,
                        critLabel));
                    totalDamage += dmg;
                    totalSpeed += spd;
                    totalCrit += crit;
                }
            }

            // 3. Armor pieces + Armor Set Bonus
            int headId = 0, bodyId = 0, legsId = 0;
            for (int i = 0; i < snapshot.Armor.Count; i++)
            {
                EquipmentItemObservation piece = snapshot.Armor[i];
                if (piece == null || piece.ItemType <= 0) continue;
                if (piece.Slot == 0) headId = piece.ItemType;
                else if (piece.Slot == 1) bodyId = piece.ItemType;
                else if (piece.Slot == 2) legsId = piece.ItemType;

                SourceBonusDefinition def = piece.ProbedBonus;
                if (def == null && !WeaponStatsCatalog.TryGetArmorBonus(piece.ItemType, out def)) continue;

                float dmg, spd, crit;
                string dmgLabel, spdLabel, critLabel;
                ExtractApplicable(def, cls, snapshot.UsesMeleeSpeed, snapshot.ScalesWithWhipSpeed,
                    out dmg, out dmgLabel, out spd, out spdLabel, out crit, out critLabel);

                if (Math.Abs(dmg) > 0.0005f || Math.Abs(spd) > 0.0005f || Math.Abs(crit) > 0.05f)
                {
                    output.Add(new StatSourceEntry(
                        StatSourceKind.Armor,
                        piece.ItemType,
                        false,
                        piece.Name,
                        1,
                        dmg,
                        dmgLabel,
                        spd,
                        spdLabel,
                        crit,
                        critLabel));
                    totalDamage += dmg;
                    totalSpeed += spd;
                    totalCrit += crit;
                }
            }

            SourceBonusDefinition activeSetBonus = snapshot.ProbedArmorSetBonus;
            string activeSetName = snapshot.ProbedArmorSetName;
            if (activeSetBonus == null && headId > 0 && bodyId > 0 && legsId > 0)
            {
                ArmorSetBonusDefinition staticSet;
                if (WeaponStatsCatalog.TryGetArmorSetBonus(headId, bodyId, legsId, out staticSet))
                {
                    activeSetBonus = staticSet.Bonus;
                    activeSetName = staticSet.SetName;
                }
            }
            if (activeSetBonus != null)
            {
                float dmg, spd, crit;
                string dmgLabel, spdLabel, critLabel;
                ExtractApplicable(activeSetBonus, cls, snapshot.UsesMeleeSpeed, snapshot.ScalesWithWhipSpeed,
                    out dmg, out dmgLabel, out spd, out spdLabel, out crit, out critLabel);

                if (Math.Abs(dmg) > 0.0005f || Math.Abs(spd) > 0.0005f || Math.Abs(crit) > 0.05f)
                {
                    output.Add(new StatSourceEntry(
                        StatSourceKind.ArmorSet,
                        headId,
                        false,
                        string.IsNullOrEmpty(activeSetName) ? "护甲套装加成" : activeSetName,
                        1,
                        dmg,
                        dmgLabel,
                        spd,
                        spdLabel,
                        crit,
                        critLabel));
                    totalDamage += dmg;
                    totalSpeed += spd;
                    totalCrit += crit;
                }
            }

            // 4. Accessories (deduplicate by item type, respecting Terraria's no-duplicate-accessory rule)
            var seenAccessories = new HashSet<int>();
            for (int i = 0; i < snapshot.Accessories.Count; i++)
            {
                EquipmentItemObservation acc = snapshot.Accessories[i];
                if (acc == null || acc.ItemType <= 0 || !seenAccessories.Add(acc.ItemType)) continue;

                // Time-gated stones: Sun Stone (899) only active at day; Moon Stone (900) only active at night
                if (acc.ItemType == 899 && snapshot.IsNight) continue;
                if (acc.ItemType == 900 && snapshot.IsDay) continue;

                SourceBonusDefinition def = acc.ProbedBonus;
                if (def == null && !WeaponStatsCatalog.TryGetAccessoryBonus(acc.ItemType, out def)) continue;

                float dmg, spd, crit;
                string dmgLabel, spdLabel, critLabel;
                ExtractApplicable(def, cls, snapshot.UsesMeleeSpeed, snapshot.ScalesWithWhipSpeed,
                    out dmg, out dmgLabel, out spd, out spdLabel, out crit, out critLabel);

                if (Math.Abs(dmg) > 0.0005f || Math.Abs(spd) > 0.0005f || Math.Abs(crit) > 0.05f)
                {
                    output.Add(new StatSourceEntry(
                        StatSourceKind.Accessory,
                        acc.ItemType,
                        false,
                        acc.Name,
                        1,
                        dmg,
                        dmgLabel,
                        spd,
                        spdLabel,
                        crit,
                        critLabel));
                    totalDamage += dmg;
                    totalSpeed += spd;
                    totalCrit += crit;
                }
            }

            // 5. Stealth & Special Stance Buffs (Vortex Stealth, Shroomite Stealth)
            if (cls == WeaponDamageClass.Ranged)
            {
                if (snapshot.IsVortexStealth)
                {
                    output.Add(new StatSourceEntry(
                        StatSourceKind.ArmorSet,
                        2758,
                        false,
                        "星旋隐身",
                        1,
                        0.80f,
                        "远程伤害",
                        0f,
                        "攻速",
                        20f,
                        "远程暴击"));
                    totalDamage += 0.80f;
                    totalCrit += 20f;
                }
                else if (snapshot.ShroomiteStealthFactor > 0.01f)
                {
                    // Terraria 1.4.5.7+ / 1.4.6.1 reduced Shroomite Stealth max ranged damage bonus from 60% to 50%.
                    float sDmg = snapshot.ShroomiteStealthFactor * 0.50f;
                    float sCrit = (float)Math.Floor(snapshot.ShroomiteStealthFactor * 10f);
                    if (sDmg > 0.005f || sCrit >= 1f)
                    {
                        output.Add(new StatSourceEntry(
                            StatSourceKind.ArmorSet,
                            1549,
                            false,
                            "蘑菇隐身",
                            1,
                            sDmg,
                            "远程伤害",
                            0f,
                            "攻速",
                            sCrit,
                            "远程暴击"));
                        totalDamage += sDmg;
                        totalCrit += sCrit;
                    }
                }
            }
        }

        private static void ExtractApplicable(
            SourceBonusDefinition def,
            WeaponDamageClass cls,
            bool usesMeleeSpeed,
            bool scalesWithWhipSpeed,
            out float dmg,
            out string dmgLabel,
            out float spd,
            out string spdLabel,
            out float crit,
            out string critLabel)
        {
            dmg = def.AllDamage;
            dmgLabel = "伤害";
            crit = (cls == WeaponDamageClass.Summon || cls == WeaponDamageClass.Whip) ? 0f : def.AllCrit;
            critLabel = "暴击";
            spd = 0f;
            spdLabel = "攻速";

            switch (cls)
            {
                case WeaponDamageClass.Melee:
                    if (Math.Abs(def.MeleeDamage) > 0.0005f)
                    {
                        dmg += def.MeleeDamage;
                        if (Math.Abs(def.AllDamage) <= 0.0005f) dmgLabel = "近战伤害";
                    }
                    if (Math.Abs(def.MeleeCrit) > 0.05f)
                    {
                        crit += def.MeleeCrit;
                        if (Math.Abs(def.AllCrit) <= 0.05f) critLabel = "近战暴击";
                    }
                    break;
                case WeaponDamageClass.Ranged:
                    if (Math.Abs(def.RangedDamage) > 0.0005f)
                    {
                        dmg += def.RangedDamage;
                        if (Math.Abs(def.AllDamage) <= 0.0005f) dmgLabel = "远程伤害";
                    }
                    if (Math.Abs(def.RangedCrit) > 0.05f)
                    {
                        crit += def.RangedCrit;
                        if (Math.Abs(def.AllCrit) <= 0.05f) critLabel = "远程暴击";
                    }
                    break;
                case WeaponDamageClass.Magic:
                    if (Math.Abs(def.MagicDamage) > 0.0005f)
                    {
                        dmg += def.MagicDamage;
                        if (Math.Abs(def.AllDamage) <= 0.0005f) dmgLabel = "魔法伤害";
                    }
                    if (Math.Abs(def.MagicCrit) > 0.05f)
                    {
                        crit += def.MagicCrit;
                        if (Math.Abs(def.AllCrit) <= 0.05f) critLabel = "魔法暴击";
                    }
                    break;
                case WeaponDamageClass.Summon:
                case WeaponDamageClass.Whip:
                    if (Math.Abs(def.SummonDamage) > 0.0005f)
                    {
                        dmg += def.SummonDamage;
                        if (Math.Abs(def.AllDamage) <= 0.0005f) dmgLabel = "召唤伤害";
                    }
                    break;
            }

            if (usesMeleeSpeed)
            {
                spd = def.AllSpeed + def.MeleeSpeed;
                spdLabel = Math.Abs(def.MeleeSpeed) > 0.0005f && Math.Abs(def.AllSpeed) <= 0.0005f ? "近战攻速" : "攻速";
            }
            else if (scalesWithWhipSpeed)
            {
                spd = def.AllSpeed + def.WhipSpeed;
                spdLabel = Math.Abs(def.WhipSpeed) > 0.0005f && Math.Abs(def.AllSpeed) <= 0.0005f ? "近战攻速" : "攻速";
            }
        }

        public static string FormatDamageClass(WeaponDamageClass cls)
        {
            switch (cls)
            {
                case WeaponDamageClass.Melee: return "近战";
                case WeaponDamageClass.Ranged: return "远程";
                case WeaponDamageClass.Magic: return "魔法";
                case WeaponDamageClass.Summon: return "召唤";
                case WeaponDamageClass.Whip: return "召唤·鞭";
                case WeaponDamageClass.Generic: return "通用";
                default: return "无职业";
            }
        }

        private static string FormatClassCritLabel(WeaponDamageClass cls)
        {
            switch (cls)
            {
                case WeaponDamageClass.Melee: return "近战暴击";
                case WeaponDamageClass.Ranged: return "远程暴击";
                case WeaponDamageClass.Magic: return "魔法暴击";
                default: return "暴击";
            }
        }

        private static string FormatPrefixEffects(WeaponPrefixInfo info)
        {
            if (info == null || !info.HasAnyEffect) return "无前缀加成";
            var sb = new StringBuilder(64);
            AppendSignedPercent(sb, "伤害", info.DamagePercent);
            AppendSignedPercent(sb, "使用时间", info.UseTimePercent);
            AppendSignedPercent(sb, "击退", info.KnockbackPercent);
            AppendSignedPercent(sb, "体积", info.ScalePercent);
            if (info.CritPercent != 0)
            {
                if (sb.Length > 0) sb.Append("  ");
                sb.Append("暴击 ");
                sb.Append(info.CritPercent > 0 ? "+" : string.Empty);
                sb.Append(info.CritPercent.ToString(CultureInfo.InvariantCulture));
                sb.Append("%");
            }
            AppendSignedPercent(sb, "射弹速度", info.ShootSpeedPercent);
            AppendSignedPercent(sb, "魔力消耗", info.ManaPercent);
            return sb.ToString();
        }

        private static void AppendSignedPercent(StringBuilder sb, string label, float value)
        {
            if (Math.Abs(value) <= 0.01f) return;
            if (sb.Length > 0) sb.Append("  ");
            sb.Append(label);
            sb.Append(" ");
            sb.Append(value > 0f ? "+" : string.Empty);
            sb.Append(((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture));
            sb.Append("%");
        }
    }
}
