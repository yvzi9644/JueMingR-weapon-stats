using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JueMingR.Features.WeaponStats
{
    // Pure theoretical DPS delta calculator for hovered accessories, armor pieces,
    // accessory prefixes (Menacing / Lucky / Violent), and weapons.
    // Zero Terraria/XNA dependencies.
    public static class HoverDpsDeltaCalculator
    {
        private const int PrefixMenacing = 72;
        private const int PrefixLucky = 68;
        private const int PrefixViolent = 80;

        private struct CombatEval
        {
            public int FinalDamage;
            public int CritPercent;
            public int CycleFrames;
            public float AttacksPerSecond;
            public float TheoreticalDps;
            public bool SpeedUnaffected;
        }

        private struct StatDelta
        {
            public float Damage;
            public float DamageMult; // Multiplicative factor (e.g. 1.10 for Quivers / 1.15 for Shroomite); <=0 treated as 1
            public float Speed;
            public float Crit;
            public int MinionSlots;
            public float ManaCostDelta;
            public int MaxManaDelta;
            public int Defense;
            public float Endurance;
            public float LifeRegen;
        }

        private static float NormMult(float m)
        {
            return m > 0.01f ? m : 1f;
        }

        public static HoverDpsPreviewViewModel Compute(WeaponObservationSnapshot held, HoverItemObservation hover)
        {
            var vm = new HoverDpsPreviewViewModel();
            if (held == null || !held.HasWeapon || hover == null || hover.ItemType <= 0)
            {
                return vm;
            }

            if (!hover.IsAccessory && hover.ArmorSlot < 0 && !hover.IsWeapon)
            {
                return vm;
            }

            vm.ItemType = hover.ItemType;
            vm.HeaderTitle = string.IsNullOrEmpty(hover.PrefixName)
                ? hover.DisplayName
                : (hover.PrefixName + " " + hover.DisplayName);

            string heldLabel = string.IsNullOrEmpty(held.WeaponPrefixName)
                ? held.WeaponName
                : (held.WeaponName + " · " + held.WeaponPrefixName);

            CombatEval baseline = EvaluateWeapon(
                held.DamageClass,
                held.PrefixedDamage > 0 ? held.PrefixedDamage : held.BaseDamage,
                held.FinalWeaponDamage,
                held.LiveDamageMultiplier > 0.01f ? held.LiveDamageMultiplier : 1f,
                held.LiveTotalCritPercent,
                held.PrefixedUseTime > 0 ? held.PrefixedUseTime : held.BaseUseTime,
                held.PrefixedUseAnimation > 0 ? held.PrefixedUseAnimation : held.BaseUseAnimation,
                held.UsesMeleeSpeed,
                held.ScalesWithWhipSpeed,
                held.WeaponAttackSpeedCoefficient,
                held.LiveCumulativeSpeedMultiplier > 0.01f ? held.LiveCumulativeSpeedMultiplier : 1f,
                held.PlayerLuck,
                0f, 1f, 0f, 0f, 1f);

            if (hover.IsWeapon)
            {
                vm.Visible = true;
                vm.Kind = HoverPreviewKind.WeaponSwap;
                vm.ActionLabel = hover.ItemType == held.WeaponType ? "同武器词缀对比" : "武器DPS对比";
                vm.CompareTargetLabel = "对比当前手持: " + heldLabel;

                float hoverCumSpeed = hover.WeaponScalesWithWhipSpeed
                    ? (held.LiveWhipSpeedMultiplier > 0.01f ? held.LiveWhipSpeedMultiplier : held.LiveCumulativeSpeedMultiplier)
                    : (held.LiveCumulativeSpeedMultiplier > 0.01f ? held.LiveCumulativeSpeedMultiplier : 1f);

                CombatEval candidate = EvaluateWeapon(
                    hover.WeaponDamageClass,
                    hover.WeaponPrefixedDamage,
                    hover.WeaponFinalDamage,
                    hover.WeaponLiveDamageMultiplier > 0.01f ? hover.WeaponLiveDamageMultiplier : 1f,
                    hover.WeaponLiveTotalCrit,
                    hover.WeaponPrefixedUseTime,
                    hover.WeaponPrefixedUseAnimation,
                    hover.WeaponUsesMeleeSpeed,
                    hover.WeaponScalesWithWhipSpeed,
                    hover.WeaponAttackSpeedCoefficient,
                    hoverCumSpeed,
                    held.PlayerLuck,
                    0f, 1f, 0f, 0f, 1f);

                PopulateComparison(vm, held, baseline, candidate, 0, FormatWeaponDeltaSummary(baseline, candidate));
                return vm;
            }

            if (hover.ArmorSlot >= 0)
            {
                if (hover.IsAlreadyEquipped)
                {
                    // Hovering currently equipped armor piece: show loss if unequipped (including set bonus)
                    StatDelta removePiece = ExtractBonusForClass(hover.ProbedBonus, held, false);
                    StatDelta removeSet = ExtractBonusForClass(hover.CurrentSetBonus, held, false);
                    StatDelta net = Negate(Add(removePiece, removeSet));

                    CombatEval after = EvaluateWithDelta(held, net);
                    vm.Visible = true;
                    vm.Kind = HoverPreviewKind.ArmorSwap;
                    vm.ActionLabel = "已装备 (卸下变化)";
                    vm.CompareTargetLabel = "当前手持: " + heldLabel;
                    PopulateComparison(vm, held, baseline, after, net.MinionSlots, FormatStatDeltaSummary(net));
                    PopulateManaCostComparison(vm, held, baseline, after, net);
                    PopulateDefenseComparison(vm, held, net);
                    return vm;
                }

                StatDelta addPiece = ExtractBonusForClass(hover.ProbedBonus, held, false);
                StatDelta oldPiece = ExtractBonusForClass(hover.ReplacedItemBonus, held, false);
                StatDelta oldSet = ExtractBonusForClass(hover.CurrentSetBonus, held, false);
                StatDelta newSet = ExtractBonusForClass(hover.NewSetBonus, held, false);
                StatDelta swapDelta = Subtract(Add(addPiece, newSet), Add(oldPiece, oldSet));

                CombatEval swapEval = EvaluateWithDelta(held, swapDelta);
                vm.Visible = true;
                vm.Kind = HoverPreviewKind.ArmorSwap;
                vm.ActionLabel = string.IsNullOrEmpty(hover.ReplacedItemName) ? "护甲装备预览" : "护甲替换预览";
                vm.CompareTargetLabel = string.IsNullOrEmpty(hover.ReplacedItemName)
                    ? ("当前手持: " + heldLabel)
                    : ("替换: " + hover.ReplacedItemName + " | 手持: " + heldLabel);
                PopulateComparison(vm, held, baseline, swapEval, swapDelta.MinionSlots, FormatStatDeltaSummary(swapDelta));
                PopulateManaCostComparison(vm, held, baseline, swapEval, swapDelta);
                PopulateDefenseComparison(vm, held, swapDelta);
                return vm;
            }

            // Accessory preview
            StatDelta hoverBase = ExtractBonusForClass(hover.ProbedBonus, held, false);
            StatDelta hoverPrefix = ExtractAccessoryPrefixForClass(hover.PrefixId, held.DamageClass);
            StatDelta hoverTotal = Add(hoverBase, hoverPrefix);

            StatDelta netDelta;
            StatDelta baseForReforge; // Delta from current player state to "wearing this accessory with NO prefix"
            if (hover.IsAlreadyEquipped)
            {
                vm.Kind = HoverPreviewKind.AccessoryUnequip;
                vm.ActionLabel = "已装备 (卸下变化)";
                vm.CompareTargetLabel = "当前手持: " + heldLabel;
                netDelta = Negate(hoverTotal);
                baseForReforge = Negate(hoverPrefix);
            }
            else if (hover.SameTypeEquippedSlot >= 0)
            {
                vm.Kind = HoverPreviewKind.AccessorySameTypeSwap;
                vm.ActionLabel = "同饰品词缀对比";
                string oldPfx = string.IsNullOrEmpty(hover.SameTypeEquippedPrefixName) ? "无词缀" : hover.SameTypeEquippedPrefixName;
                vm.CompareTargetLabel = "对比已装备 (" + oldPfx + ") | 手持: " + heldLabel;
                StatDelta oldPrefix = ExtractAccessoryPrefixForClass(hover.SameTypeEquippedPrefixId, held.DamageClass);
                netDelta = Subtract(hoverPrefix, oldPrefix);
                baseForReforge = Negate(oldPrefix);
            }
            else
            {
                vm.Kind = HoverPreviewKind.AccessoryEquip;
                vm.ActionLabel = "饰品装备预览";
                vm.CompareTargetLabel = "当前手持: " + heldLabel;
                netDelta = hoverTotal;
                baseForReforge = hoverBase;
            }

            CombatEval resultEval = EvaluateWithDelta(held, netDelta);
            vm.Visible = true;
            PopulateComparison(vm, held, baseline, resultEval, netDelta.MinionSlots, FormatStatDeltaSummary(netDelta));
            PopulateManaCostComparison(vm, held, baseline, resultEval, netDelta);
            PopulateDefenseComparison(vm, held, netDelta);

            // Always attach 3-prefix reforge comparison (Menacing / Lucky / Violent)
            // measured relative to equipping/wearing THIS accessory with its current prefix.
            CombatEval currentItemState = EvaluateWithDelta(held, Add(baseForReforge, hoverPrefix));
            BuildPrefixComparisons(vm, held, baseForReforge, hover.PrefixId, currentItemState);

            if (!hover.IsAlreadyEquipped && held.Accessories != null && held.Accessories.Count > 0)
            {
                BuildEquippedSwapComparisons(vm, held, hover, baseline, hoverTotal, hoverPrefix);
            }

            return vm;
        }

        private static void BuildPrefixComparisons(
            HoverDpsPreviewViewModel vm,
            WeaponObservationSnapshot held,
            StatDelta baseWithoutPrefix,
            int currentPrefixId,
            CombatEval currentItemState)
        {
            int[] ids = { PrefixMenacing, PrefixLucky, PrefixViolent };
            string[] names = { "险恶", "幸运", "暴力" };
            string[] stats = { "+4%伤", "+4%暴", "+4%速" };

            float bestDelta = float.NegativeInfinity;
            int bestIndex = -1;

            for (int i = 0; i < ids.Length; i++)
            {
                int pid = ids[i];
                StatDelta pfx = ExtractAccessoryPrefixForClass(pid, held.DamageClass);
                CombatEval eval = EvaluateWithDelta(held, Add(baseWithoutPrefix, pfx));

                float deltaPct = currentItemState.TheoreticalDps > 0.01f
                    ? ((eval.TheoreticalDps - currentItemState.TheoreticalDps) / currentItemState.TheoreticalDps) * 100f
                    : 0f;
                if (Math.Abs(deltaPct) < 0.05f) deltaPct = 0f;

                var entry = new PrefixCompareEntry
                {
                    PrefixId = pid,
                    PrefixName = names[i],
                    ShortStat = stats[i],
                    DpsDeltaPercent = deltaPct,
                    FramesBefore = currentItemState.CycleFrames,
                    FramesAfter = eval.CycleFrames,
                    BreaksFrameThreshold = !eval.SpeedUnaffected && eval.CycleFrames < currentItemState.CycleFrames,
                    IsCurrentPrefix = pid == currentPrefixId,
                    IsBest = false
                };
                vm.PrefixComparisons.Add(entry);

                if (deltaPct > bestDelta + 0.05f)
                {
                    bestDelta = deltaPct;
                    bestIndex = i;
                }
            }

            if (bestIndex >= 0 && bestDelta > 0.05f)
            {
                vm.PrefixComparisons[bestIndex].IsBest = true;
            }
            else if (bestIndex >= 0)
            {
                // Highlight highest absolute value among the three when current prefix is already one of them
                float absBest = float.NegativeInfinity;
                int absIdx = -1;
                CombatEval zeroPrefixEval = EvaluateWithDelta(held, baseWithoutPrefix);
                for (int i = 0; i < vm.PrefixComparisons.Count; i++)
                {
                    StatDelta pfx = ExtractAccessoryPrefixForClass(vm.PrefixComparisons[i].PrefixId, held.DamageClass);
                    CombatEval eval = EvaluateWithDelta(held, Add(baseWithoutPrefix, pfx));
                    float gain = eval.TheoreticalDps - zeroPrefixEval.TheoreticalDps;
                    if (gain > absBest + 0.01f)
                    {
                        absBest = gain;
                        absIdx = i;
                    }
                }
                if (absIdx >= 0 && absBest > 0.01f)
                {
                    vm.PrefixComparisons[absIdx].IsBest = true;
                }
            }
        }

        private static void BuildEquippedSwapComparisons(
            HoverDpsPreviewViewModel vm,
            WeaponObservationSnapshot held,
            HoverItemObservation hover,
            CombatEval baseline,
            StatDelta hoverTotal,
            StatDelta hoverPrefix)
        {
            for (int i = 0; i < held.Accessories.Count; i++)
            {
                EquipmentItemObservation eq = held.Accessories[i];
                if (eq == null || eq.ItemType <= 0) continue;

                bool isSameType = eq.ItemType == hover.ItemType;
                StatDelta eqPrefix = ExtractAccessoryPrefixForClass(eq.PrefixId, held.DamageClass);
                StatDelta swapDelta;
                if (isSameType)
                {
                    swapDelta = Subtract(hoverPrefix, eqPrefix);
                }
                else
                {
                    StatDelta eqBase = ExtractBonusForClass(eq.ProbedBonus, held, false);
                    StatDelta eqTotal = Add(eqBase, eqPrefix);
                    swapDelta = Subtract(hoverTotal, eqTotal);
                }

                CombatEval swapEval = EvaluateWithDelta(held, swapDelta);
                float deltaPct = baseline.TheoreticalDps > 0.01f
                    ? ((swapEval.TheoreticalDps - baseline.TheoreticalDps) / baseline.TheoreticalDps) * 100f
                    : 0f;
                if (Math.Abs(deltaPct) < 0.05f) deltaPct = 0f;

                vm.EquippedSwapComparisons.Add(new AccessorySwapCompareEntry
                {
                    SlotIndex = eq.Slot,
                    EquippedItemType = eq.ItemType,
                    EquippedName = eq.Name ?? string.Empty,
                    EquippedPrefixName = eq.PrefixName ?? string.Empty,
                    DpsDeltaPercent = deltaPct,
                    MinionSlotDelta = swapDelta.MinionSlots,
                    FramesBefore = baseline.CycleFrames,
                    FramesAfter = swapEval.CycleFrames,
                    BreaksFrameThreshold = !swapEval.SpeedUnaffected && swapEval.CycleFrames < baseline.CycleFrames,
                    IsSameType = isSameType,
                    ManaCostDeltaPercent = held.WeaponBaseMana > 0 ? (swapDelta.ManaCostDelta * 100f) : 0f,
                    DamageTakenDeltaPercent = ComputeDamageTakenDeltaPercent(held, swapDelta)
                });
            }

            vm.EquippedSwapComparisons.Sort(delegate (AccessorySwapCompareEntry a, AccessorySwapCompareEntry b)
            {
                int cmp = b.DpsDeltaPercent.CompareTo(a.DpsDeltaPercent);
                if (cmp != 0) return cmp;
                return a.SlotIndex.CompareTo(b.SlotIndex);
            });
        }

        private static bool ShouldFoldMinionSlots(WeaponDamageClass cls)
        {
            return cls == WeaponDamageClass.Summon || cls == WeaponDamageClass.Whip;
        }

        private static CombatEval EvaluateWithDelta(WeaponObservationSnapshot held, StatDelta delta)
        {
            float minionSlotRatio = 1f;
            if (delta.MinionSlots != 0 && ShouldFoldMinionSlots(held.DamageClass))
            {
                int baseSlots = Math.Max(1, held.MaxMinions);
                int newSlots = Math.Max(1, baseSlots + delta.MinionSlots);
                minionSlotRatio = (float)newSlots / baseSlots;
            }

            return EvaluateWeapon(
                held.DamageClass,
                held.PrefixedDamage > 0 ? held.PrefixedDamage : held.BaseDamage,
                held.FinalWeaponDamage,
                held.LiveDamageMultiplier > 0.01f ? held.LiveDamageMultiplier : 1f,
                held.LiveTotalCritPercent,
                held.PrefixedUseTime > 0 ? held.PrefixedUseTime : held.BaseUseTime,
                held.PrefixedUseAnimation > 0 ? held.PrefixedUseAnimation : held.BaseUseAnimation,
                held.UsesMeleeSpeed,
                held.ScalesWithWhipSpeed,
                held.WeaponAttackSpeedCoefficient,
                held.LiveCumulativeSpeedMultiplier > 0.01f ? held.LiveCumulativeSpeedMultiplier : 1f,
                held.PlayerLuck,
                delta.Damage,
                NormMult(delta.DamageMult),
                delta.Speed,
                delta.Crit,
                minionSlotRatio);
        }

        private static CombatEval EvaluateWeapon(
            WeaponDamageClass damageClass,
            int prefixedDamage,
            int knownFinalDamage,
            float baseDamageMult,
            int baseCritPercent,
            int prefixedUseTime,
            int prefixedUseAnim,
            bool usesMeleeSpeed,
            bool scalesWithWhipSpeed,
            float speedCoeff,
            float baseCumulativeSpeed,
            float playerLuck,
            float deltaDamage,
            float deltaDamageMult,
            float deltaSpeed,
            float deltaCrit,
            float minionSlotRatio)
        {
            int dmgBase = Math.Max(1, prefixedDamage);
            float multFactor = NormMult(deltaDamageMult);
            float totalDmgMult = Math.Max(0.1f, (baseDamageMult + deltaDamage) * multFactor);
            bool unchangedDamage = Math.Abs(deltaDamage) < 0.0001f && Math.Abs(multFactor - 1f) < 0.0001f;
            int finalDamage = (knownFinalDamage > 0 && unchangedDamage)
                ? knownFinalDamage
                : Math.Max(1, (int)Math.Floor((dmgBase * totalDmgMult) + 1e-4f));

            bool canCrit = damageClass != WeaponDamageClass.Summon && damageClass != WeaponDamageClass.Whip;
            int critPct = canCrit ? Math.Max(0, Math.Min(100, (int)Math.Round(baseCritPercent + deltaCrit))) : 0;

            float clampedLuck = Math.Max(-1f, Math.Min(1f, playerLuck));
            float luckMult = 1f + 0.05f * clampedLuck;
            float expectedHit = finalDamage * luckMult * (1f + critPct / 100f);

            int useTime = Math.Max(1, prefixedUseTime);
            int useAnim = Math.Max(1, prefixedUseAnim > 0 ? prefixedUseAnim : useTime);

            bool scales = usesMeleeSpeed || scalesWithWhipSpeed;
            float coeff = scales ? Math.Max(0f, speedCoeff) : 0f;
            bool unaffected = !scales || coeff <= 0.0001f;

            int cycleFrames;
            if (unaffected)
            {
                cycleFrames = Math.Max(1, Math.Max(useTime, useAnim));
            }
            else
            {
                float cumSpeed = Math.Max(0.1f, baseCumulativeSpeed + deltaSpeed);
                float effSpeed = Math.Max(0.1f, 1f + (cumSpeed - 1f) * coeff);
                int rUse = Math.Max(1, (int)Math.Floor((useTime / effSpeed) + 1e-4f));
                int rAnim = Math.Max(1, (int)Math.Floor((useAnim / effSpeed) + 1e-4f));
                cycleFrames = Math.Max(1, Math.Max(rUse, rAnim));
            }

            float aps = 60f / cycleFrames;
            return new CombatEval
            {
                FinalDamage = finalDamage,
                CritPercent = critPct,
                CycleFrames = cycleFrames,
                AttacksPerSecond = aps,
                TheoreticalDps = expectedHit * aps * (minionSlotRatio > 0.01f ? minionSlotRatio : 1f),
                SpeedUnaffected = unaffected
            };
        }

        private static void PopulateComparison(
            HoverDpsPreviewViewModel vm,
            WeaponObservationSnapshot held,
            CombatEval before,
            CombatEval after,
            int minionSlotDelta,
            string summary)
        {
            vm.BaselineDps = before.TheoreticalDps;
            vm.NewDps = after.TheoreticalDps;
            vm.DpsDeltaFlat = after.TheoreticalDps - before.TheoreticalDps;
            vm.DpsDeltaPercent = before.TheoreticalDps > 0.01f
                ? (vm.DpsDeltaFlat / before.TheoreticalDps) * 100f
                : 0f;
            if (Math.Abs(vm.DpsDeltaPercent) < 0.05f) vm.DpsDeltaPercent = 0f;

            vm.DamageBefore = before.FinalDamage;
            vm.DamageAfter = after.FinalDamage;
            vm.CritBefore = before.CritPercent;
            vm.CritAfter = after.CritPercent;
            vm.FramesBefore = before.CycleFrames;
            vm.FramesAfter = after.CycleFrames;
            vm.SpeedUnaffected = before.SpeedUnaffected && after.SpeedUnaffected;
            vm.ApsBefore = before.AttacksPerSecond;
            vm.ApsAfter = after.AttacksPerSecond;
            vm.MinionSlotDelta = minionSlotDelta;
            vm.MinionSlotsBefore = Math.Max(1, held.MaxMinions);
            vm.MinionSlotsAfter = Math.Max(1, vm.MinionSlotsBefore + minionSlotDelta);
            vm.MinionSlotsFoldedIntoDps = minionSlotDelta != 0 && ShouldFoldMinionSlots(held.DamageClass);
            vm.StatDeltaSummary = summary ?? string.Empty;
            vm.HasAnyCombatImpact = Math.Abs(vm.DpsDeltaPercent) >= 0.05f ||
                before.FinalDamage != after.FinalDamage ||
                before.CritPercent != after.CritPercent ||
                before.CycleFrames != after.CycleFrames ||
                minionSlotDelta != 0 ||
                !string.IsNullOrEmpty(vm.StatDeltaSummary);
        }

        private static void PopulateManaCostComparison(
            HoverDpsPreviewViewModel vm,
            WeaponObservationSnapshot held,
            CombatEval before,
            CombatEval after,
            StatDelta delta)
        {
            if (held == null || held.WeaponBaseMana <= 0) return;
            bool hasCostDelta = Math.Abs(delta.ManaCostDelta) >= 0.004f;
            bool hasMaxDelta = delta.MaxManaDelta != 0;
            if (!hasCostDelta && !hasMaxDelta) return;

            float curMult = held.ManaCostMultiplier > 0.01f ? held.ManaCostMultiplier : 1f;
            float newMult = Math.Max(0.01f, curMult + delta.ManaCostDelta);
            int manaBefore = held.WeaponLiveManaCost > 0
                ? held.WeaponLiveManaCost
                : Math.Max(0, (int)Math.Floor((held.WeaponBaseMana * curMult) + 1e-4f));
            int manaAfter = !hasCostDelta
                ? manaBefore
                : Math.Max(0, (int)Math.Floor((held.WeaponBaseMana * newMult) + 1e-4f));

            vm.HasManaCostChange = true;
            vm.ManaCostDeltaPercent = delta.ManaCostDelta * 100f;
            vm.ManaCostBefore = manaBefore;
            vm.ManaCostAfter = manaAfter;
            vm.ManaPerSecBefore = manaBefore * before.AttacksPerSecond;
            vm.ManaPerSecAfter = manaAfter * after.AttacksPerSecond;
            vm.MaxManaDelta = delta.MaxManaDelta;
            vm.HasAnyCombatImpact = true;
        }

        private static float CalcDamageTaken(int rawHit, int defense, float endurance, float defCoeff, float varianceMultiplier = 1f)
        {
            float varied = Math.Max(1f, rawHit * varianceMultiplier);
            float dr = Math.Max(0f, Math.Min(0.95f, endurance));
            float afterDef = Math.Max(1f, varied - Math.Max(0, defense) * defCoeff);
            return Math.Max(1f, afterDef * (1f - dr));
        }

        private static float ComputeDamageTakenDeltaPercent(WeaponObservationSnapshot held, StatDelta delta)
        {
            if (held == null || (delta.Defense == 0 && Math.Abs(delta.Endurance) < 0.004f)) return 0f;
            int rawHit = held.BossRefHitDamage > 0 ? held.BossRefHitDamage : 100;
            float coeff = held.DefenseEffectiveness > 0.1f ? held.DefenseEffectiveness : 0.5f;
            float before = CalcDamageTaken(rawHit, held.PlayerDefense, held.PlayerEndurance, coeff, 1f);
            float after = CalcDamageTaken(rawHit, held.PlayerDefense + delta.Defense, held.PlayerEndurance + delta.Endurance, coeff, 1f);
            float pct = before > 0.01f ? ((after - before) / before) * 100f : 0f;
            return Math.Abs(pct) < 0.05f ? 0f : pct;
        }

        private static void PopulateDefenseComparison(
            HoverDpsPreviewViewModel vm,
            WeaponObservationSnapshot held,
            StatDelta delta)
        {
            if (held == null) return;
            bool hasDef = delta.Defense != 0;
            bool hasEnd = Math.Abs(delta.Endurance) >= 0.004f;
            bool hasRegen = Math.Abs(delta.LifeRegen) >= 0.25f;
            if (!hasDef && !hasEnd && !hasRegen) return;

            int rawHit = held.BossRefHitDamage > 0 ? held.BossRefHitDamage : 100;
            int medHit = held.BossRefMedHitDamage > 0 ? held.BossRefMedHitDamage : 120;
            int heavyHit = held.BossRefHeavyHitDamage > 0 ? held.BossRefHeavyHitDamage : 150;
            float coeff = held.DefenseEffectiveness > 0.1f ? held.DefenseEffectiveness : 0.5f;
            int defAfter = Math.Max(0, held.PlayerDefense + delta.Defense);
            float endAfter = held.PlayerEndurance + delta.Endurance;

            float before = CalcDamageTaken(rawHit, held.PlayerDefense, held.PlayerEndurance, coeff, 1f);
            float after = CalcDamageTaken(rawHit, defAfter, endAfter, coeff, 1f);
            float beforeMax = CalcDamageTaken(rawHit, held.PlayerDefense, held.PlayerEndurance, coeff, 1.15f);
            float afterMax = CalcDamageTaken(rawHit, defAfter, endAfter, coeff, 1.15f);
            float pct = before > 0.01f ? ((after - before) / before) * 100f : 0f;
            if (Math.Abs(pct) < 0.05f) pct = 0f;

            float mBefore = CalcDamageTaken(medHit, held.PlayerDefense, held.PlayerEndurance, coeff, 1f);
            float mAfter = CalcDamageTaken(medHit, defAfter, endAfter, coeff, 1f);

            float hBefore = CalcDamageTaken(heavyHit, held.PlayerDefense, held.PlayerEndurance, coeff, 1f);
            float hAfter = CalcDamageTaken(heavyHit, defAfter, endAfter, coeff, 1f);
            float hBeforeMax = CalcDamageTaken(heavyHit, held.PlayerDefense, held.PlayerEndurance, coeff, 1.15f);
            float hAfterMax = CalcDamageTaken(heavyHit, defAfter, endAfter, coeff, 1.15f);
            float hPct = hBefore > 0.01f ? ((hAfter - hBefore) / hBefore) * 100f : 0f;
            if (Math.Abs(hPct) < 0.05f) hPct = 0f;

            int maxLife = Math.Max(1, held.PlayerMaxLife);
            int takenBefore = (int)Math.Round(before);
            int takenAfter = (int)Math.Round(after);
            int hitsBefore = Math.Max(1, (int)Math.Ceiling(maxLife / before));
            int hitsAfter = Math.Max(1, (int)Math.Ceiling(maxLife / after));
            int heavyHitsBefore = Math.Max(1, (int)Math.Ceiling(maxLife / hBefore));
            int heavyHitsAfter = Math.Max(1, (int)Math.Ceiling(maxLife / hAfter));
            int heavySafeBefore = Math.Max(1, (int)Math.Ceiling(maxLife / hBeforeMax));
            int heavySafeAfter = Math.Max(1, (int)Math.Ceiling(maxLife / hAfterMax));
            float ehpBeforeRaw = maxLife * (rawHit / before);
            float ehpAfterRaw = maxLife * (rawHit / after);
            float ehpPct = ehpBeforeRaw > 0.01f ? ((ehpAfterRaw - ehpBeforeRaw) / ehpBeforeRaw) * 100f : 0f;
            if (Math.Abs(ehpPct) < 0.05f) ehpPct = 0f;

            vm.HasDefenseChange = true;
            vm.PlayerMaxLife = maxLife;
            vm.DefenseBefore = held.PlayerDefense;
            vm.DefenseAfter = defAfter;
            vm.EnduranceBeforePercent = Math.Max(0f, Math.Min(95f, held.PlayerEndurance * 100f));
            vm.EnduranceAfterPercent = Math.Max(0f, Math.Min(95f, endAfter * 100f));
            vm.DefenseDelta = delta.Defense;
            vm.EnduranceDeltaPercent = delta.Endurance * 100f;
            vm.LifeRegenDeltaPerSec = delta.LifeRegen;
            vm.BossRefLabel = held.BossRefLabel ?? "Boss";
            vm.BossRefLightLabel = string.IsNullOrEmpty(held.BossRefLightLabel) ? "弹幕" : held.BossRefLightLabel;
            vm.BossRefHeavyLabel = string.IsNullOrEmpty(held.BossRefHeavyLabel) ? "重击" : held.BossRefHeavyLabel;
            vm.BossRefHitDamage = rawHit;
            vm.BossRefHeavyHitDamage = heavyHit;
            vm.DamageTakenBefore = takenBefore;
            vm.DamageTakenAfter = takenAfter;
            vm.DamageTakenBeforeMax = (int)Math.Round(beforeMax);
            vm.DamageTakenAfterMax = (int)Math.Round(afterMax);
            vm.DamageReducedFlat = takenBefore - takenAfter;
            vm.DamageTakenDeltaPercent = pct;
            vm.HitsToDieBefore = hitsBefore;
            vm.HitsToDieAfter = hitsAfter;
            vm.EhpBefore = (int)Math.Round(ehpBeforeRaw);
            vm.EhpAfter = (int)Math.Round(ehpAfterRaw);
            vm.EhpDeltaPercent = ehpPct;
            vm.HeavyDamageTakenBefore = (int)Math.Round(hBefore);
            vm.HeavyDamageTakenAfter = (int)Math.Round(hAfter);
            vm.HeavyDamageTakenBeforeMax = (int)Math.Round(hBeforeMax);
            vm.HeavyDamageTakenAfterMax = (int)Math.Round(hAfterMax);
            vm.HeavyDamageTakenDeltaPercent = hPct;
            vm.MedDamageTakenBefore = (int)Math.Round(mBefore);
            vm.MedDamageTakenAfter = (int)Math.Round(mAfter);
            vm.HeavyHitsToDieBefore = heavyHitsBefore;
            vm.HeavyHitsToDieAfter = heavyHitsAfter;
            vm.HeavySafeHitsBefore = heavySafeBefore;
            vm.HeavySafeHitsAfter = heavySafeAfter;
            vm.HasAnyCombatImpact = true;
        }

        private static StatDelta ExtractAccessoryPrefixForClass(int prefixId, WeaponDamageClass cls)
        {
            if (prefixId <= 0) return default(StatDelta);
            SourceBonusDefinition def;
            string ignored;
            if (!WeaponStatsCatalog.TryGetAccessoryPrefix(prefixId, out def, out ignored) || def == null)
            {
                return default(StatDelta);
            }
            return ExtractBonusCore(def, cls, false, false, false, true);
        }

        private static StatDelta ExtractBonusForClass(SourceBonusDefinition def, WeaponObservationSnapshot held, bool isAccessoryPrefix)
        {
            return ExtractBonusCore(def, held.DamageClass, held.UsesArrowAmmo, held.UsesBulletAmmo, held.UsesSpecialistAmmo, isAccessoryPrefix);
        }

        private static StatDelta ExtractBonusCore(
            SourceBonusDefinition def,
            WeaponDamageClass cls,
            bool usesArrowAmmo,
            bool usesBulletAmmo,
            bool usesSpecialistAmmo,
            bool isAccessoryPrefix)
        {
            if (def == null) return default(StatDelta);
            float dmg = def.AllDamage;
            float mult = 1f;
            float spd = def.AllSpeed;
            float crit = def.AllCrit;

            switch (cls)
            {
                case WeaponDamageClass.Melee:
                    dmg += def.MeleeDamage;
                    spd += def.MeleeSpeed;
                    crit += def.MeleeCrit;
                    break;
                case WeaponDamageClass.Ranged:
                    dmg += def.RangedDamage;
                    crit += def.RangedCrit;
                    if (usesArrowAmmo && def.ArrowDamageMultiplier > 0.01f) mult *= def.ArrowDamageMultiplier;
                    else if (usesBulletAmmo && def.BulletDamageMultiplier > 0.01f) mult *= def.BulletDamageMultiplier;
                    else if (usesSpecialistAmmo && def.SpecialistDamageMultiplier > 0.01f) mult *= def.SpecialistDamageMultiplier;
                    break;
                case WeaponDamageClass.Magic:
                    dmg += def.MagicDamage;
                    crit += def.MagicCrit;
                    break;
                case WeaponDamageClass.Whip:
                    dmg += def.SummonDamage;
                    if (isAccessoryPrefix)
                    {
                        // Prefix catalog populates both MeleeSpeed and WhipSpeed with the same 1-4% value
                        spd += def.MeleeSpeed > 0f ? def.MeleeSpeed : def.WhipSpeed;
                    }
                    else
                    {
                        // Native equipment probe tracks p.meleeSpeed (e.g. Feral Claws / Gloves)
                        // separately from p.summonerWeaponSpeedBonus * p.whipUseTimeMultiplier
                        spd += def.MeleeSpeed + def.WhipSpeed;
                    }
                    crit = 0f;
                    break;
                case WeaponDamageClass.Summon:
                    dmg += def.SummonDamage;
                    crit = 0f;
                    break;
            }

            return new StatDelta
            {
                Damage = dmg,
                DamageMult = mult,
                Speed = spd,
                Crit = crit,
                MinionSlots = def.MinionSlots,
                ManaCostDelta = def.ManaCostDelta,
                MaxManaDelta = def.MaxManaDelta,
                Defense = def.DefenseDelta,
                Endurance = def.EnduranceDelta,
                LifeRegen = def.LifeRegenDelta
            };
        }

        private static StatDelta Add(StatDelta a, StatDelta b)
        {
            return new StatDelta
            {
                Damage = a.Damage + b.Damage,
                DamageMult = NormMult(a.DamageMult) * NormMult(b.DamageMult),
                Speed = a.Speed + b.Speed,
                Crit = a.Crit + b.Crit,
                MinionSlots = a.MinionSlots + b.MinionSlots,
                ManaCostDelta = a.ManaCostDelta + b.ManaCostDelta,
                MaxManaDelta = a.MaxManaDelta + b.MaxManaDelta,
                Defense = a.Defense + b.Defense,
                Endurance = a.Endurance + b.Endurance,
                LifeRegen = a.LifeRegen + b.LifeRegen
            };
        }

        private static StatDelta Subtract(StatDelta a, StatDelta b)
        {
            return new StatDelta
            {
                Damage = a.Damage - b.Damage,
                DamageMult = NormMult(a.DamageMult) / NormMult(b.DamageMult),
                Speed = a.Speed - b.Speed,
                Crit = a.Crit - b.Crit,
                MinionSlots = a.MinionSlots - b.MinionSlots,
                ManaCostDelta = a.ManaCostDelta - b.ManaCostDelta,
                MaxManaDelta = a.MaxManaDelta - b.MaxManaDelta,
                Defense = a.Defense - b.Defense,
                Endurance = a.Endurance - b.Endurance,
                LifeRegen = a.LifeRegen - b.LifeRegen
            };
        }

        private static StatDelta Negate(StatDelta a)
        {
            return new StatDelta
            {
                Damage = -a.Damage,
                DamageMult = 1f / NormMult(a.DamageMult),
                Speed = -a.Speed,
                Crit = -a.Crit,
                MinionSlots = -a.MinionSlots,
                ManaCostDelta = -a.ManaCostDelta,
                MaxManaDelta = -a.MaxManaDelta,
                Defense = -a.Defense,
                Endurance = -a.Endurance,
                LifeRegen = -a.LifeRegen
            };
        }

        private static string FormatStatDeltaSummary(StatDelta d)
        {
            var sb = new StringBuilder();
            if (Math.Abs(d.Damage) >= 0.004f)
            {
                sb.Append("伤害 ");
                sb.Append(FormatSignedPercent(d.Damage * 100f));
            }
            float mDelta = NormMult(d.DamageMult) - 1f;
            if (Math.Abs(mDelta) >= 0.004f)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("独立伤 ");
                sb.Append(FormatSignedPercent(mDelta * 100f));
            }
            if (Math.Abs(d.Speed) >= 0.004f)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("攻速 ");
                sb.Append(FormatSignedPercent(d.Speed * 100f));
            }
            if (Math.Abs(d.Crit) >= 0.5f)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("暴击 ");
                sb.Append(FormatSignedPercent(d.Crit));
            }
            if (d.MinionSlots != 0)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("召唤栏 ");
                sb.Append(d.MinionSlots > 0 ? "+" : "");
                sb.Append(d.MinionSlots.ToString(CultureInfo.InvariantCulture));
            }
            if (Math.Abs(d.ManaCostDelta) >= 0.004f)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("耗蓝 ");
                sb.Append(FormatSignedPercent(d.ManaCostDelta * 100f));
            }
            if (d.MaxManaDelta != 0)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("魔力 ");
                sb.Append(d.MaxManaDelta > 0 ? "+" : "");
                sb.Append(d.MaxManaDelta.ToString(CultureInfo.InvariantCulture));
            }
            if (d.Defense != 0)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("防御 ");
                sb.Append(d.Defense > 0 ? "+" : "");
                sb.Append(d.Defense.ToString(CultureInfo.InvariantCulture));
            }
            if (Math.Abs(d.Endurance) >= 0.004f)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("免伤 ");
                sb.Append(FormatSignedPercent(d.Endurance * 100f));
            }
            if (Math.Abs(d.LifeRegen) >= 0.25f)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("回血 ");
                sb.Append(d.LifeRegen > 0f ? "+" : "");
                sb.Append(d.LifeRegen.ToString("0.#", CultureInfo.InvariantCulture));
                sb.Append("/秒");
            }
            return sb.ToString();
        }

        private static string FormatWeaponDeltaSummary(CombatEval before, CombatEval after)
        {
            var sb = new StringBuilder();
            int dDmg = after.FinalDamage - before.FinalDamage;
            if (dDmg != 0)
            {
                sb.Append("面板 ");
                sb.Append(dDmg > 0 ? "+" : "");
                sb.Append(dDmg.ToString(CultureInfo.InvariantCulture));
            }
            int dCrit = after.CritPercent - before.CritPercent;
            if (dCrit != 0)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append("暴击 ");
                sb.Append(dCrit > 0 ? "+" : "");
                sb.Append(dCrit.ToString(CultureInfo.InvariantCulture));
                sb.Append("%");
            }
            int dFrames = after.CycleFrames - before.CycleFrames;
            if (dFrames != 0)
            {
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(dFrames < 0 ? ("快 " + (-dFrames) + " 帧") : ("慢 " + dFrames + " 帧"));
            }
            return sb.ToString();
        }

        private static string FormatSignedPercent(float pct)
        {
            string sign = pct > 0f ? "+" : "";
            return sign + pct.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }
    }
}
