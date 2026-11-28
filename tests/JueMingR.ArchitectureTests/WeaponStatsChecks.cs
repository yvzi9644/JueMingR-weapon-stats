using System;
using System.Collections.Generic;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class WeaponStatsChecks
    {
        internal static void Check(List<string> failures)
        {
            CheckTerraBladeScreenshotScenario(failures);
            CheckClassFiltering(failures);
            CheckMinimumFrameCap(failures);
            CheckPreferenceCodecRoundTrip(failures);
        }

        private static void CheckTerraBladeScreenshotScenario(List<string> failures)
        {
            // Mirrors the user's reference screenshot:
            // Terra Blade (757) · Legendary (81), Melee, 0.75 attack speed coefficient
            // Accessories: Mechanical Glove (938), Fire Gauntlet (1343), Warrior Emblem (490),
            //              Avenger Emblem (935), Celestial Shell (3110)
            // Accessory prefixes: 3x Menacing (72), 2x Violent (80)
            // Armor: Beetle Helmet (2199), Beetle Scale Mail (2200), Beetle Leggings (2202)
            // Buffs: Exquisitely Stuffed (207), Wrath (117), Rage (115), Tipsy (25), Werewolf (28)
            var snapshot = new WeaponObservationSnapshot
            {
                HasWeapon = true,
                WeaponType = 757,
                WeaponName = "泰拉刃",
                WeaponPrefixId = 81,
                WeaponPrefixName = "传奇",
                DamageClass = WeaponDamageClass.Melee,
                BaseDamage = 85,
                PrefixedDamage = 98,
                FinalWeaponDamage = 217,
                LiveDamageMultiplier = 2.221f,
                BaseUseTime = 18,
                PrefixedUseTime = 16,
                BaseUseAnimation = 18,
                PrefixedUseAnimation = 16,
                UsesMeleeSpeed = true,
                IsMeleeSwing = true,
                ScalesWithWhipSpeed = false,
                WeaponAttackSpeedCoefficient = 0.75f,
                LiveCumulativeSpeedMultiplier = 1.791f,
                LiveEffectiveSpeedMultiplier = 1.59325f,
                WeaponBaseCrit = 0,
                WeaponPrefixCrit = 5,
                LiveTotalCritPercent = 37,
                MaxMinions = 2,
                MinionDamageBonus = 1.54f
            };

            snapshot.Buffs.Add(new ActiveBuffObservation(207, 3600, "酒足饭饱"));
            snapshot.Buffs.Add(new ActiveBuffObservation(117, 3600, "怒气"));
            snapshot.Buffs.Add(new ActiveBuffObservation(115, 3600, "暴怒"));
            snapshot.Buffs.Add(new ActiveBuffObservation(25, 3600, "踉跄"));
            snapshot.Buffs.Add(new ActiveBuffObservation(28, 3600, "狼人"));

            snapshot.Armor.Add(new EquipmentItemObservation(0, 2199, 0, "甲虫头盔", string.Empty));
            snapshot.Armor.Add(new EquipmentItemObservation(1, 2200, 0, "甲虫铠甲", string.Empty));
            snapshot.Armor.Add(new EquipmentItemObservation(2, 2202, 0, "甲虫护腿", string.Empty));

            snapshot.Accessories.Add(new EquipmentItemObservation(3, 938, 72, "机械手套", "险恶"));
            snapshot.Accessories.Add(new EquipmentItemObservation(4, 1343, 72, "烈火手套", "险恶"));
            snapshot.Accessories.Add(new EquipmentItemObservation(5, 490, 72, "战士徽章", "险恶"));
            snapshot.Accessories.Add(new EquipmentItemObservation(6, 935, 80, "复仇者徽章", "暴力"));
            snapshot.Accessories.Add(new EquipmentItemObservation(7, 3110, 80, "天界贝壳", "暴力"));

            WeaponStatsViewModel vm = WeaponStatsCalculator.Compute(snapshot);

            Require(failures, vm.HasWeapon, "Expected HasWeapon=true.");
            Require(failures, vm.WeaponHeaderText == "泰拉刃 · 传奇 (近战)", "Unexpected header: " + vm.WeaponHeaderText);
            Require(failures, Math.Abs(vm.AttackSpeed.CumulativeMultiplier - 1.791f) < 0.002f, "Cumulative speed mismatch.");
            Require(failures, Math.Abs(vm.AttackSpeed.EffectiveMultiplier - 1.59325f) < 0.002f, "Effective speed mismatch.");
            Require(failures, vm.AttackSpeed.RoundedUseTimeFrames == 10, "Expected rounded useTime 10, got " + vm.AttackSpeed.RoundedUseTimeFrames);
            Require(failures, vm.AttackSpeed.ActualSwingFrames == 9, "Expected actual swing frames 9, got " + vm.AttackSpeed.ActualSwingFrames);
            Require(failures, Math.Abs(vm.AttackSpeed.AttacksPerSecond - 6.0f) < 0.01f, "Expected 6.00 attacks/sec.");
            Require(failures, vm.AttackSpeed.HasNextThreshold && vm.AttackSpeed.NextThresholdRoundedFrames == 9, "Expected next threshold to reach 9 frames.");
            Require(failures, vm.Damage.MinDamage == 184 && vm.Damage.MaxDamage == 250, "Expected 184-250 damage range, got " + vm.Damage.MinDamage + "-" + vm.Damage.MaxDamage);
            Require(failures, vm.Damage.CritChancePercent == 37, "Expected 37% crit.");

            bool sawMenacing3 = false;
            bool sawViolent2 = false;
            for (int i = 0; i < vm.Sources.Count; i++)
            {
                if (vm.Sources[i].DisplayName == "险恶 ×3" && Math.Abs(vm.Sources[i].DamageBonus - 0.12f) < 0.001f) sawMenacing3 = true;
                if (vm.Sources[i].DisplayName == "暴力 ×2" && Math.Abs(vm.Sources[i].SpeedBonus - 0.08f) < 0.001f) sawViolent2 = true;
            }
            Require(failures, sawMenacing3, "Expected aggregated Menacing x3 (+12% damage).");
            Require(failures, sawViolent2, "Expected aggregated Violent x2 (+8% speed).");
        }

        private static void CheckClassFiltering(List<string> failures)
        {
            var snapshot = new WeaponObservationSnapshot
            {
                HasWeapon = true,
                WeaponType = 434,
                WeaponName = "发条式突击步枪",
                DamageClass = WeaponDamageClass.Ranged,
                BaseDamage = 19,
                PrefixedDamage = 19,
                FinalWeaponDamage = 21,
                LiveDamageMultiplier = 1.12f,
                BaseUseTime = 12,
                PrefixedUseTime = 12,
                BaseUseAnimation = 12,
                PrefixedUseAnimation = 12,
                UsesMeleeSpeed = false,
                ScalesWithWhipSpeed = false,
                WeaponAttackSpeedCoefficient = 0f,
                LiveCumulativeSpeedMultiplier = 1.24f,
                LiveTotalCritPercent = 4
            };
            // Melee-only glove should NOT appear for a ranged weapon; Avenger Emblem (all damage) SHOULD appear.
            snapshot.Accessories.Add(new EquipmentItemObservation(3, 938, 0, "机械手套", string.Empty));
            snapshot.Accessories.Add(new EquipmentItemObservation(4, 935, 0, "复仇者徽章", string.Empty));

            WeaponStatsViewModel vm = WeaponStatsCalculator.Compute(snapshot);
            Require(failures, vm.AttackSpeed.SpeedUnaffected, "Ranged weapon should be unaffected by melee speed.");
            for (int i = 0; i < vm.Sources.Count; i++)
            {
                Require(failures, vm.Sources[i].DisplayName != "机械手套", "Melee-only Mechanical Glove leaked into Ranged sources.");
            }
        }

        private static void CheckMinimumFrameCap(List<string> failures)
        {
            var snapshot = new WeaponObservationSnapshot
            {
                HasWeapon = true,
                WeaponType = 1,
                WeaponName = "极速测试剑",
                DamageClass = WeaponDamageClass.Melee,
                BaseUseTime = 2,
                PrefixedUseTime = 2,
                BaseUseAnimation = 2,
                PrefixedUseAnimation = 2,
                UsesMeleeSpeed = true,
                WeaponAttackSpeedCoefficient = 1.0f,
                LiveCumulativeSpeedMultiplier = 2.5f
            };
            AttackSpeedResult res = WeaponStatsCalculator.ComputeAttackSpeed(snapshot, 2.5f);
            Require(failures, res.RoundedUseTimeFrames == 1, "Expected frame floor clamped at 1.");
            Require(failures, res.IsAtMinimumFrame && !res.HasNextThreshold, "Expected IsAtMinimumFrame=true when at 1 frame.");
        }

        private static void CheckPreferenceCodecRoundTrip(List<string> failures)
        {
            var codec = new WeaponStatsPreferenceCodec();
            var original = new WeaponStatsPreferences(true, true, false, true, 125, 85);
            byte[] encoded = codec.Encode(original);
            WeaponStatsPreferences decoded = codec.Decode(encoded);
            Require(failures, original.Equals(decoded), "WeaponStatsPreferenceCodec round-trip mismatch.");
            Require(failures, decoded.UiScaleXPercent == 125 && decoded.UiScaleYPercent == 85, "Independent X/Y scale round-trip mismatch.");

            WeaponStatsPreferences legacyDecoded = codec.Decode(
                System.Text.Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.WeaponStats\",\"version\":1,\"enabled\":true,\"collapsed\":false,\"sourcesExpanded\":true,\"showSummonSection\":true,\"uiScalePercent\":110}"));
            Require(failures, legacyDecoded.UiScaleXPercent == 110 && legacyDecoded.UiScaleYPercent == 110, "Legacy uiScalePercent migration mismatch.");

            bool threw = false;
            try
            {
                codec.Decode(System.Text.Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.WeaponStats\",\"version\":1,\"enabled\":true,\"unknown\":1}"));
            }
            catch (PreferenceFormatException)
            {
                threw = true;
            }
            Require(failures, threw, "Codec must reject unknown fields.");
        }

        private static void Require(List<string> failures, bool condition, string message)
        {
            if (!condition) failures.Add("WeaponStatsChecks: " + message);
        }
    }
}
