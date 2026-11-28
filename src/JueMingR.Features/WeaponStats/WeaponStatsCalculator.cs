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
                model.Damage = new DamageResult();
                model.Dot = new DotResult();
                model.Summon = BuildSummonResult(snapshot);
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
            int roundedUseTime = Math.Max(1, (int)Math.Floor(rawUseTime));
            int roundedUseAnim = Math.Max(1, (int)Math.Floor(rawUseAnim));

            result.RawUseTimeFrames = rawUseTime;
            result.RoundedUseTimeFrames = roundedUseTime;
            result.ShowSwingFrames = snapshot.IsMeleeSwing;
            result.ActualSwingFrames = snapshot.IsMeleeSwing ? Math.Max(1, roundedUseAnim - 1) : roundedUseAnim;

            int cycleFrames = Math.Max(1, Math.Max(roundedUseTime, roundedUseAnim));
            result.AttacksPerSecond = 60f / cycleFrames;

            // Breakpoint calculation: how much extra cumulative attack speed (%)
            // is required to drop roundedUseTime from N to N - 1.
            if (result.SpeedUnaffected)
            {
                result.HasNextThreshold = false;
                result.IsAtMinimumFrame = false;
            }
            else if (roundedUseTime <= 1)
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
                int nextRounded = Math.Max(1, (int)Math.Floor(nextRaw));

                result.HasNextThreshold = true;
                result.IsAtMinimumFrame = false;
                result.NextThresholdExtraSpeedPercent = extraPercent;
                result.NextThresholdRawFrames = nextRaw;
                result.NextThresholdRoundedFrames = nextRounded;
            }

            return result;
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
                LuckExpectedCritDamage = expectedWithCrit
            };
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
