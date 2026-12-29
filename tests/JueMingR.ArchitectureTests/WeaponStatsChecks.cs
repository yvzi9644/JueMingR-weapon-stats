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
            CheckAttackSpeedOverflowInvariants(failures);
            CheckMissingBannerSummary(failures);
            CheckSpawnZoneDimensions1462(failures);
            CheckTownNpcPlannerAndMovePreview(failures);
            CheckBossTacticalCatalogAndPhases(failures);
            CheckHoikSlopeClassifier(failures);
            CheckCraftTreePlanner(failures);
            CheckPreferenceCodecRoundTrip(failures);
            CheckBossDebuffCatalogAndRefresh(failures);
        }

        private static void CheckTerraBladeScreenshotScenario(List<string> failures)
        {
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
            Require(failures, Math.Abs(vm.AttackSpeed.NextThresholdDpsGainPercent - 11.111f) < 0.1f, "Expected ~11.1% next-threshold DPS gain, got " + vm.AttackSpeed.NextThresholdDpsGainPercent);
            Require(failures, vm.AttackSpeed.HasCurrentThresholdFloor, "Expected current threshold floor for melee weapon.");
            Require(failures, Math.Abs(vm.AttackSpeed.CurrentThresholdMinSpeedPercent - 60.7f) < 0.05f, "Expected 60.7% floor speed, got " + vm.AttackSpeed.CurrentThresholdMinSpeedPercent);
            Require(failures, Math.Abs(vm.AttackSpeed.CurrentThresholdOverflowSpeedPercent - 18.4f) < 0.05f, "Expected 18.4% overflow speed, got " + vm.AttackSpeed.CurrentThresholdOverflowSpeedPercent);
            Require(failures, vm.AttackSpeed.OverflowViolentEquivalents == 4 && vm.AttackSpeed.EquippedViolentCount == 2, "Expected 4 violent equivalents and 2 equipped violent accessories.");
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
            Require(failures, res.HasCurrentThresholdFloor && res.CurrentThresholdOverflowSpeedPercent > 149.0f, "Expected large overflow above 1-frame cap.");
        }

        private static void CheckAttackSpeedOverflowInvariants(List<string> failures)
        {
            var melee = new WeaponObservationSnapshot
            {
                HasWeapon = true,
                WeaponType = 757,
                WeaponName = "泰拉刃",
                DamageClass = WeaponDamageClass.Melee,
                BaseUseTime = 18,
                PrefixedUseTime = 16,
                BaseUseAnimation = 18,
                PrefixedUseAnimation = 16,
                UsesMeleeSpeed = true,
                WeaponAttackSpeedCoefficient = 0.75f
            };

            // Removing the exact reported overflow must keep the same rounded frame count,
            // while removing 0.1% more must slip by 1 frame.
            AttackSpeedResult at791 = WeaponStatsCalculator.ComputeAttackSpeed(melee, 1.791f);
            Require(failures, at791.RoundedUseTimeFrames == 10 && Math.Abs(at791.CurrentThresholdOverflowSpeedPercent - 18.4f) < 0.05f, "Expected 18.4% safe overflow at +79.1% speed.");

            AttackSpeedResult afterSafeDrop = WeaponStatsCalculator.ComputeAttackSpeed(melee, 1.791f - at791.CurrentThresholdOverflowSpeedPercent / 100f);
            Require(failures, afterSafeDrop.RoundedUseTimeFrames == 10, "Removing safe overflow must preserve 10 frames, got " + afterSafeDrop.RoundedUseTimeFrames);

            AttackSpeedResult afterOverDrop = WeaponStatsCalculator.ComputeAttackSpeed(melee, 1.791f - (at791.CurrentThresholdOverflowSpeedPercent + 0.1f) / 100f);
            Require(failures, afterOverDrop.RoundedUseTimeFrames == 11, "Removing 0.1% beyond overflow should drop to 11 frames, got " + afterOverDrop.RoundedUseTimeFrames);

            // Zero and negative bonuses must never report positive overflow.
            AttackSpeedResult atZero = WeaponStatsCalculator.ComputeAttackSpeed(melee, 1.0f);
            Require(failures, atZero.HasCurrentThresholdFloor && atZero.CurrentThresholdOverflowSpeedPercent == 0f && atZero.CurrentThresholdMinSpeedPercent == 0f, "Zero bonus should have 0% overflow.");

            AttackSpeedResult atSlow = WeaponStatsCalculator.ComputeAttackSpeed(melee, 0.90f);
            Require(failures, atSlow.HasCurrentThresholdFloor && atSlow.CurrentThresholdOverflowSpeedPercent == 0f, "Negative speed bonus should have 0% overflow.");
        }

        private static void CheckMissingBannerSummary(List<string> failures)
        {
            var raw = new List<MissingBannerEntry>
            {
                new MissingBannerEntry(21, "洞穴蝙蝠", 5, MissingBannerAvailability.None),
                new MissingBannerEntry(42, "装甲骷髅", 2, MissingBannerAvailability.None),
                new MissingBannerEntry(42, "装甲骷髅", 3, MissingBannerAvailability.Claimable),
                new MissingBannerEntry(99, "混沌精", 1, MissingBannerAvailability.InBag),
                new MissingBannerEntry(12, "蓝史莱姆", 20, MissingBannerAvailability.None),
                new MissingBannerEntry(0, "无效怪", 10, MissingBannerAvailability.InBag)
            };

            MissingBannerSummary summary = WeaponStatsCalculator.BuildMissingBannerSummary(raw, 4);
            Require(failures, summary.ActiveBannerCount == 4, "Expected ActiveBannerCount=4.");
            Require(failures, summary.HasUrgentOwnedOrClaimable, "Expected HasUrgentOwnedOrClaimable=true.");
            Require(failures, summary.Entries.Count == 4, "Expected 4 deduplicated valid missing banners, got " + summary.Entries.Count);

            // Order: InBag (99) -> Claimable (42, merged count 5) -> None by count desc (12:20 -> 21:5)
            Require(failures, summary.Entries[0].BannerId == 99 && summary.Entries[0].Availability == MissingBannerAvailability.InBag, "InBag banner should rank first.");
            Require(failures, summary.Entries[1].BannerId == 42 && summary.Entries[1].Availability == MissingBannerAvailability.Claimable && summary.Entries[1].PriorityCount == 5, "Duplicate banner should merge count and upgrade availability to Claimable.");
            Require(failures, summary.Entries[2].BannerId == 12 && summary.Entries[2].PriorityCount == 20, "Higher-count non-owned banner should precede lower-count.");
            Require(failures, summary.Entries[3].BannerId == 21 && summary.Entries[3].PriorityCount == 5, "Lowest priority banner should rank last.");

            MissingBannerSummary empty = WeaponStatsCalculator.BuildMissingBannerSummary(null, 3);
            Require(failures, empty.ActiveBannerCount == 3 && !empty.HasUrgentOwnedOrClaimable && empty.Entries.Count == 0, "Empty summary mismatch.");

            // Recent-kills threshold gate: only alert once recent kills reach >= KillsToBanner (1 banner's worth) and uncovered.
            Require(failures, !WeaponStatsCalculator.ShouldAlertMissingBanner(0, 50, false), "0 kills must not alert.");
            Require(failures, !WeaponStatsCalculator.ShouldAlertMissingBanner(49, 50, false), "49/50 kills must not alert yet.");
            Require(failures, WeaponStatsCalculator.ShouldAlertMissingBanner(50, 50, false), "50/50 uncovered kills must alert.");
            Require(failures, !WeaponStatsCalculator.ShouldAlertMissingBanner(80, 50, true), "Covered banner must not alert even above threshold.");
            Require(failures, WeaponStatsCalculator.ShouldAlertMissingBanner(10, 10, false), "Rare mob with 10-kill banner threshold must alert at 10 kills.");
            Require(failures, !WeaponStatsCalculator.ShouldAlertMissingBanner(9, 10, false), "Rare mob at 9/10 must not alert yet.");
        }

        private static void CheckSpawnZoneDimensions1462(List<string> failures)
        {
            // Terraria 1.4.6.2 standard: sWidth=1920 (120t), sHeight=1200 (75t) -> Safe 124x78, Spawn 168x104
            SpawnZoneDimensions std = WeaponStatsCalculator.ComputeVanillaSpawnZoneDimensions(1920, 1200, false, false, false, false);
            Require(failures, std.SafeWidth == 124 && std.SafeHeight == 78, "Expected 1.4.6.2 safe zone 124x78, got " + std.SafeWidth + "x" + std.SafeHeight);
            Require(failures, std.SpawnWidth == 168 && std.SpawnHeight == 104, "Expected 1.4.6.2 spawn zone 168x104, got " + std.SpawnWidth + "x" + std.SpawnHeight);
            Require(failures, !std.IsScopeExpanded && !std.IsDualDungeonHalved, "Standard dimensions should not report scope or dual dungeon flags.");

            // Scope accessory only (div=2.0 -> +30 X, +18 Y)
            SpawnZoneDimensions scope = WeaponStatsCalculator.ComputeVanillaSpawnZoneDimensions(1920, 1200, false, false, true, false);
            Require(failures, scope.SafeWidth == 184 && scope.SafeHeight == 114 && scope.SpawnWidth == 228 && scope.SpawnHeight == 140 && scope.IsScopeExpanded, "Scope-expanded 1.4.6.2 dimensions mismatch.");

            // Sniper Rifle or Binoculars (div=1.5 -> +40 X, +25 Y)
            SpawnZoneDimensions sniper = WeaponStatsCalculator.ComputeVanillaSpawnZoneDimensions(1920, 1200, true, false, false, false);
            Require(failures, sniper.SafeWidth == 204 && sniper.SafeHeight == 128 && sniper.SpawnWidth == 248 && sniper.SpawnHeight == 154, "Sniper-expanded 1.4.6.2 dimensions mismatch.");

            // Sniper Rifle + Scope (div=1.25 -> +48 X, +30 Y)
            SpawnZoneDimensions both = WeaponStatsCalculator.ComputeVanillaSpawnZoneDimensions(1920, 1200, true, false, true, false);
            Require(failures, both.SafeWidth == 220 && both.SafeHeight == 138 && both.SpawnWidth == 264 && both.SpawnHeight == 164, "Sniper+Scope 1.4.6.2 dimensions mismatch.");

            // Dual Dungeons underground halves safe area to safeRangeX x safeRangeY (62x39)
            SpawnZoneDimensions dual = WeaponStatsCalculator.ComputeVanillaSpawnZoneDimensions(1920, 1200, false, false, false, true);
            Require(failures, dual.SafeWidth == 62 && dual.SafeHeight == 39 && dual.SpawnWidth == 168 && dual.SpawnHeight == 104 && dual.IsDualDungeonHalved, "Dual Dungeons underground safe zone mismatch.");

            // Effective tile bounds anchored at player.position.ToTileCoordinates() (top-left tile)
            // + CheckNotSpawningOnScreen pixel rectangle around player.Center:
            // Player standing in 2-tile AFK slot [500,501] on floor 503 -> pos=(8006,8006), center=(8016,8027)
            SpawnZoneTileBounds live = WeaponStatsCalculator.ComputeVanillaSpawnZoneBounds(
                8006f, 8006f, 8016f, 8027f, 1920, 1200, false, false, false, false, false);
            Require(failures, live.OriginX == 500 && live.OriginY == 500, "Expected top-left origin (500,500).");
            Require(failures, live.SpawnLeft == 416 && live.SpawnWidth == 168 && live.SpawnTop == 449 && live.SpawnHeight == 103,
                "Expected ground-spawn bounds [416..583]x[449..551] (Ruler up 54, down 50, left 85, right 82).");
            // CheckNotSpawningOnScreen blocks [437..564]x[461..541] (128x81: left 63, right 64, up 39, down 41 from origin)
            Require(failures, live.SafeLeft == 437 && live.SafeWidth == 128 && live.SafeTop == 461 && live.SafeHeight == 81,
                "Expected effective safe bounds 128x81 at (437,461), got " + live.SafeWidth + "x" + live.SafeHeight + " at (" + live.SafeLeft + "," + live.SafeTop + ")");

            // Under Scope, expanded safeArea (184x114) dominates CheckNotSpawningOnScreen
            SpawnZoneTileBounds scoped = WeaponStatsCalculator.ComputeVanillaSpawnZoneBounds(
                8006f, 8006f, 8016f, 8027f, 1920, 1200, false, false, true, false, false);
            Require(failures, scoped.SafeWidth == 184 && scoped.SafeHeight == 114 && scoped.SpawnWidth == 228 && scoped.SpawnHeight == 139,
                "Expected scope-expanded effective bounds 184x114 / 228x139.");

            // Dual Dungeons inside unbreakable walls skips CheckNotSpawningOnScreen -> halved 62x39 safe zone
            SpawnZoneTileBounds dualSkip = WeaponStatsCalculator.ComputeVanillaSpawnZoneBounds(
                8006f, 8006f, 8016f, 8027f, 1920, 1200, false, false, false, true, true);
            Require(failures, dualSkip.SafeWidth == 62 && dualSkip.SafeHeight == 39,
                "Expected Dual Dungeons unbreakable-wall safe zone 62x39.");
        }

        private static void CheckTownNpcPlannerAndMovePreview(List<string> failures)
        {
            var snap = new TownNpcWorldSnapshot
            {
                AliveStandardTownNpcCount = 2,
                HardMode = false,
                IsChristmas = false,
                BestiaryCompletionPercent = 7.5f,
                DownedBoss1 = true,
                DownedGoblins = true,
                PlayerCoinsCopper = 6000,
                PlayerMaxLife = 120,
                PlayerHasExplosive = false,
                PlayerHasGunOrBullet = true
            };
            snap.PresentNpcTypes.Add(TownNpcPlanner.NpcGuide);
            snap.PresentNpcTypes.Add(TownNpcPlanner.NpcMerchant);

            TownNpcChecklistSummary checklist = TownNpcPlanner.EvaluateArrivalChecklist(snap);
            Require(failures, checklist.PresentCount == 2 && checklist.TotalStandardCount == 25,
                "Expected 2/25 present standard Town NPCs.");

            // Nurse (has Merchant + >100 HP), Arms Dealer (has gun/bullet), and Dryad (DownedBoss1) should be ReadyWaitingHouse
            bool hasNurseReady = checklist.ReadyEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcNurse);
            bool hasArmsReady = checklist.ReadyEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcArmsDealer);
            bool hasDryadReady = checklist.ReadyEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcDryad);
            Require(failures, hasNurseReady && hasArmsReady && hasDryadReady,
                "Expected Nurse, Arms Dealer, and Dryad in ReadyEntries.");

            // Demolitionist (missing bomb), Zoologist (7.5% < 10%), Goblin (downed goblins, not saved) should be ActionableNow
            bool hasDemoActionable = checklist.ActionableEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcDemolitionist);
            bool hasZooActionable = checklist.ActionableEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcZoologist && e.Hint.Contains("7.5%"));
            bool hasGoblinActionable = checklist.ActionableEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcGoblinTinkerer);
            Require(failures, hasDemoActionable && hasZooActionable && hasGoblinActionable,
                "Expected Demolitionist, Zoologist, and Goblin Tinkerer in ActionableEntries.");

            // Steampunker & Cyborg should be ProgressionLocked in pre-Hardmode
            bool hasSteampunkerLocked = checklist.LockedEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcSteampunker);
            bool hasCyborgLocked = checklist.LockedEntries.Exists(e => e.NpcType == TownNpcPlanner.NpcCyborg);
            Require(failures, hasSteampunkerLocked && hasCyborgLocked,
                "Expected Steampunker and Cyborg in LockedEntries.");

            // Verdict & candidate ranking checks
            Require(failures, TownNpcPlanner.BuildMovePreviewVerdict(95, 79, false, true, false, false) == "★解锁晶塔!",
                "Expected pylon unlock verdict when dropping from 95% to 79%.");
            Require(failures, TownNpcPlanner.BuildMovePreviewVerdict(85, 95, true, false, false, false) == "⚠失去晶塔资格",
                "Expected pylon loss verdict when rising from 85% to 95%.");
            Require(failures, TownNpcPlanner.BuildMovePreviewVerdict(100, 115, false, false, true, false) == "⚠拥挤涨价",
                "Expected overcrowded verdict.");
            Require(failures, TownNpcPlanner.BuildMovePreviewVerdict(100, 150, false, false, false, true).Contains("邪恶"),
                "Expected evil biome blocked verdict.");

            var ranked = TownNpcPlanner.RankRoomCandidates(new[]
            {
                new NpcRoomCandidate { NpcType = 17, NpcName = "商人", CurrentPricePercent = 100, PreviewPricePercent = 90, DeltaPercent = -10, PreviewCanSellPylon = false },
                new NpcRoomCandidate { NpcType = 124, NpcName = "机械师", CurrentPricePercent = 95, PreviewPricePercent = 79, DeltaPercent = -16, PreviewCanSellPylon = true },
                new NpcRoomCandidate { NpcType = 107, NpcName = "哥布林", CurrentPricePercent = 100, PreviewPricePercent = 85, DeltaPercent = -15, PreviewCanSellPylon = true }
            }, 2);
            Require(failures, ranked.Count == 2 && ranked[0].NpcType == 124 && ranked[1].NpcType == 107,
                "Room candidate ranking must prioritize pylon-capable lowest price NPCs.");
        }

        private static void CheckBossTacticalCatalogAndPhases(List<string> failures)
        {
            // Expert Eye of Cthulhu: hard P2 transition at 65%
            BossTacticalProfile eocExpert = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcEyeOfCthulhu, true);
            Require(failures, eocExpert.Phases.Count == 1 && Math.Abs(eocExpert.Phases[0].HpFraction - 0.65f) < 0.001f,
                "Expert EoC phase threshold mismatch.");

            // Continuous-scaling bosses without discrete hard phases must have no phase ticks
            BossTacticalProfile kingSlime = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcKingSlime, true);
            BossTacticalProfile wof = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcWallOfFlesh, true);
            BossTacticalProfile queenBee = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcQueenBee, true);
            BossTacticalProfile destroyer = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcTheDestroyer, true);
            Require(failures, kingSlime.Phases.Count == 0 && wof.Phases.Count == 0 && queenBee.Phases.Count == 0 && destroyer.Phases.Count == 0,
                "Bosses without hard phase transitions must not expose reference phase ticks.");
            var ksEntry = new BossTacticalEntry { AggroIsValid = true };
            BossTacticalCatalog.EvaluatePhaseAndDespawn(ksEntry, kingSlime, 2800, 2800, 80f, false, 750);
            Require(failures, ksEntry.CurrentPhaseLabel == string.Empty && ksEntry.NextPhaseThreshold == null,
                "King Slime should omit phase label and next-phase threshold.");

            // Classic EoC: 50%
            BossTacticalProfile eocClassic = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcEyeOfCthulhu, false);
            Require(failures, eocClassic.Phases.Count == 1 && Math.Abs(eocClassic.Phases[0].HpFraction - 0.50f) < 0.001f,
                "Classic EoC phase threshold mismatch.");

            // Evaluate Expert Duke Fishron at 60% HP (approaching 50% P2) and safe distance
            BossTacticalProfile duke = BossTacticalCatalog.GetProfile(BossTacticalCatalog.NpcDukeFishron, true);
            var entry = new BossTacticalEntry { AggroIsValid = true };
            BossTacticalCatalog.EvaluatePhaseAndDespawn(entry, duke, 36000, 60000, 60f, false, 750);
            Require(failures, entry.CurrentPhaseLabel == "P1" && entry.NextPhaseThreshold != null && entry.NextPhaseThreshold.ShortLabel == "50%" && entry.HpToNextPhase == 6000,
                "Duke Fishron P1->P2 threshold delta mismatch.");
            Require(failures, entry.DespawnSeverity == BossDespawnSeverity.Safe, "Expected Safe despawn severity at 60 tiles.");

            // Evaluate Expert Duke Fishron at 30% HP (in P2, approaching 15% P3) at danger distance
            BossTacticalCatalog.EvaluatePhaseAndDespawn(entry, duke, 18000, 60000, 240f, false, 750);
            Require(failures, entry.CurrentPhaseLabel.StartsWith("P2", StringComparison.Ordinal) && entry.NextPhaseThreshold != null && entry.NextPhaseThreshold.ShortLabel == "15%" && entry.HpToNextPhase == 9000,
                "Duke Fishron P2->P3 threshold delta mismatch.");
            Require(failures, entry.DespawnSeverity == BossDespawnSeverity.Danger, "Expected Danger despawn severity at 240/275 tiles.");

            // Live despawnEncouraged must always escalate to Despawning
            BossTacticalCatalog.EvaluatePhaseAndDespawn(entry, duke, 6000, 60000, 80f, true, 90);
            Require(failures, entry.CurrentPhaseLabel.StartsWith("P3", StringComparison.Ordinal) && entry.NextPhaseThreshold == null && entry.DespawnSeverity == BossDespawnSeverity.Despawning,
                "Expected P3 final phase and Despawning severity when despawnEncouraged is true.");
        }

        private static void CheckPreferenceCodecRoundTrip(List<string> failures)
        {
            var codec = new WeaponStatsPreferenceCodec();
            var original = new WeaponStatsPreferences(true, true, false, true, 125, 85, true, 3, "0:3,1:1,2:2", false);
            byte[] encoded = codec.Encode(original);
            WeaponStatsPreferences decoded = codec.Decode(encoded);
            Require(failures, original.Equals(decoded), "WeaponStatsPreferenceCodec round-trip mismatch.");
            Require(failures, decoded.UiScaleXPercent == 125 && decoded.UiScaleYPercent == 85, "Independent X/Y scale round-trip mismatch.");
            Require(failures, decoded.WhipSwitchEnabled && decoded.WhipCycle == "0:3,1:1,2:2" && !decoded.WhipReturnToFirst, "Custom whip cycle round-trip mismatch.");

            List<WhipCycleStep> parsed = WhipCycleCodec.Parse(decoded.WhipCycle);
            Require(failures, parsed.Count == 3 && parsed[0].Slot == 0 && parsed[0].Hits == 3 && parsed[2].Slot == 2 && parsed[2].Hits == 2, "WhipCycleCodec.Parse mismatch.");

            WeaponStatsPreferences legacyDecoded = codec.Decode(
                System.Text.Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.WeaponStats\",\"version\":1,\"enabled\":true,\"collapsed\":false,\"sourcesExpanded\":true,\"showSummonSection\":true,\"uiScalePercent\":110}"));
            Require(failures, legacyDecoded.UiScaleXPercent == 110 && legacyDecoded.UiScaleYPercent == 110 && !legacyDecoded.WhipSwitchEnabled && legacyDecoded.WhipCycle == string.Empty && legacyDecoded.WhipReturnToFirst && legacyDecoded.BossTacticalHudEnabled && !legacyDecoded.BossDebuffFollowBossHead && legacyDecoded.BossDebuffScalePercent == 100 && legacyDecoded.BossDebuffOpacityPercent == 100 && legacyDecoded.BossDebuffShowFrame && legacyDecoded.HoikOverlayEnabled && !legacyDecoded.CraftTreeEnabled && legacyDecoded.CraftTreeTargetItemId == CraftTreePlanner.DefaultPresetItemId, "Legacy migration mismatch.");

            WeaponStatsPreferences disabledTactical = original.WithBossTacticalHudEnabled(false);
            WeaponStatsPreferences decodedTactical = codec.Decode(codec.Encode(disabledTactical));
            Require(failures, disabledTactical.Equals(decodedTactical) && !decodedTactical.BossTacticalHudEnabled, "BossTacticalHudEnabled codec round-trip mismatch.");

            WeaponStatsPreferences followHead = original.WithBossDebuffFollowBossHead(true).WithBossDebuffScalePercent(70).WithBossDebuffOpacityPercent(60).WithBossDebuffShowFrame(false).WithHoikOverlayEnabled(false).WithCraftTreeEnabled(true).WithCraftTreeTargetItemId(CraftTreePlanner.ItemAnkhShield).WithCraftTreePinnedIds("5000,1613,4956");
            WeaponStatsPreferences decodedFollowHead = codec.Decode(codec.Encode(followHead));
            Require(failures, followHead.Equals(decodedFollowHead) && decodedFollowHead.BossDebuffFollowBossHead && decodedFollowHead.BossDebuffScalePercent == 70 && decodedFollowHead.BossDebuffOpacityPercent == 60 && !decodedFollowHead.BossDebuffShowFrame && !decodedFollowHead.HoikOverlayEnabled && decodedFollowHead.CraftTreeEnabled && decodedFollowHead.CraftTreeTargetItemId == CraftTreePlanner.ItemAnkhShield && decodedFollowHead.CraftTreePinnedIds == "5000,1613,4956", "BossDebuff/Hoik/CraftTree codec round-trip mismatch.");
            Require(failures, original.WithBossDebuffScalePercent(10).BossDebuffScalePercent == WeaponStatsPreferences.MinBossDebuffScalePercent && original.WithBossDebuffScalePercent(300).BossDebuffScalePercent == WeaponStatsPreferences.MaxBossDebuffScalePercent, "BossDebuffScalePercent clamp mismatch.");
            Require(failures, original.WithBossDebuffOpacityPercent(5).BossDebuffOpacityPercent == WeaponStatsPreferences.MinBossDebuffOpacityPercent && original.WithBossDebuffOpacityPercent(200).BossDebuffOpacityPercent == WeaponStatsPreferences.MaxBossDebuffOpacityPercent, "BossDebuffOpacityPercent clamp mismatch.");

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

        private static void CheckBossDebuffCatalogAndRefresh(List<string> failures)
        {
            BossDebuffDefinition ichor;
            Require(failures, BossDebuffCatalog.TryGetDebuff(BossDebuffCatalog.BuffIchor, out ichor) && ichor.ShortName == "灵液", "Expected Ichor debuff definition.");
            BossDebuffDefinition betsy;
            Require(failures, BossDebuffCatalog.TryGetDebuff(BossDebuffCatalog.BuffBetsysCurse, out betsy) && betsy.ShortName == "双足翼龙诅咒", "Expected Betsy's Curse debuff definition.");
            BossDebuffDefinition cursed;
            Require(failures, BossDebuffCatalog.TryGetDebuff(BossDebuffCatalog.BuffCursedInferno, out cursed) && cursed.ShortName == "咒火", "Expected Cursed Inferno debuff definition.");

            Require(failures, BossDebuffCatalog.ResolveTargetBuffId(BossDebuffCatalog.BuffAuto, BossDebuffCatalog.ItemBetsysWrath) == BossDebuffCatalog.BuffBetsysCurse, "Auto target should map Betsy's Wrath to Betsy's Curse.");
            Require(failures, BossDebuffCatalog.ResolveTargetBuffId(BossDebuffCatalog.BuffAuto, BossDebuffCatalog.ItemGoldenShower) == BossDebuffCatalog.BuffIchor, "Auto target should map Golden Shower to Ichor.");
            Require(failures, BossDebuffCatalog.ResolveTargetBuffId(BossDebuffCatalog.BuffAuto, BossDebuffCatalog.ItemCursedFlames) == BossDebuffCatalog.BuffCursedInferno, "Auto target should map Cursed Flames to Cursed Inferno.");
            Require(failures, BossDebuffCatalog.ResolveTargetBuffId(BossDebuffCatalog.BuffIchor, BossDebuffCatalog.ItemBetsysWrath) == BossDebuffCatalog.BuffIchor, "Explicit target buff should override weapon default.");

            Require(failures, BossDebuffCatalog.ShouldTriggerAutoRefresh(true, false, 0, 2), "Missing debuff on Boss should trigger auto refresh.");
            Require(failures, BossDebuffCatalog.ShouldTriggerAutoRefresh(true, false, 120, 2), "Debuff at exact threshold should trigger auto refresh.");
            Require(failures, !BossDebuffCatalog.ShouldTriggerAutoRefresh(true, false, 180, 2), "Debuff above threshold should not trigger auto refresh.");
            Require(failures, !BossDebuffCatalog.ShouldTriggerAutoRefresh(true, true, 0, 2), "Immune Boss should never trigger auto refresh.");
            Require(failures, !BossDebuffCatalog.ShouldTriggerAutoRefresh(false, false, 0, 2), "Non-Boss target should not trigger auto refresh.");

            var codec = new WeaponStatsPreferenceCodec();
            var prefs = WeaponStatsPreferences.Default
                .WithBossDebuffEnabled(true)
                .WithOffhandDebuffSlot(4)
                .WithOffhandDebuffBuffId(BossDebuffCatalog.BuffBetsysCurse)
                .WithOffhandAutoRefresh(true)
                .WithOffhandThresholdSeconds(4)
                .WithBossDebuffTrackWhipTags(false);
            WeaponStatsPreferences decoded = codec.Decode(codec.Encode(prefs));
            Require(failures, prefs.Equals(decoded), "BossDebuff preference round-trip mismatch.");
            Require(failures, decoded.BossDebuffEnabled && decoded.OffhandDebuffSlot == 4 && decoded.OffhandDebuffBuffId == BossDebuffCatalog.BuffBetsysCurse && decoded.OffhandAutoRefresh && decoded.OffhandThresholdSeconds == 4 && !decoded.BossDebuffTrackWhipTags, "BossDebuff decoded fields mismatch.");
        }

        private static void CheckHoikSlopeClassifier(List<string> failures)
        {
            // Verify all 4 Terraria 1.4.6.2 slope directions (horizontal + vertical polarity)
            HoikTileAnalysis s1 = HoikSlopeClassifier.Classify(1, false, false, false, false, true, false, false);
            Require(failures, s1.IsValid && s1.Shape == HoikTileShape.SlopeDownRight && s1.PrimaryDirection == HoikDirection.Right && s1.SecondaryDirection == HoikDirection.Up, "Slope 1 horizontal Hoik must push Right/Up.");

            HoikTileAnalysis s2 = HoikSlopeClassifier.Classify(2, false, false, false, false, true, false, false);
            Require(failures, s2.IsValid && s2.Shape == HoikTileShape.SlopeDownLeft && s2.PrimaryDirection == HoikDirection.Left && s2.SecondaryDirection == HoikDirection.Up, "Slope 2 horizontal Hoik must push Left/Up.");

            HoikTileAnalysis s3 = HoikSlopeClassifier.Classify(3, false, false, false, false, true, false, false);
            Require(failures, s3.IsValid && s3.Shape == HoikTileShape.SlopeUpRight && s3.PrimaryDirection == HoikDirection.Right && s3.SecondaryDirection == HoikDirection.Down, "Slope 3 horizontal Hoik must push Right/Down.");

            HoikTileAnalysis s4 = HoikSlopeClassifier.Classify(4, false, false, false, false, true, false, false);
            Require(failures, s4.IsValid && s4.Shape == HoikTileShape.SlopeUpLeft && s4.PrimaryDirection == HoikDirection.Left && s4.SecondaryDirection == HoikDirection.Down, "Slope 4 horizontal Hoik must push Left/Down.");

            // Vertical shaft context switches primary direction to Up (slope 1/2) or Down (slope 3/4)
            HoikTileAnalysis s1Vert = HoikSlopeClassifier.Classify(1, false, false, false, true, false, false, false);
            Require(failures, s1Vert.PrimaryDirection == HoikDirection.Up && s1Vert.SecondaryDirection == HoikDirection.Right, "Vertical shaft slope 1 must prioritize Up.");
            HoikTileAnalysis s4Vert = HoikSlopeClassifier.Classify(4, false, false, false, true, false, false, false);
            Require(failures, s4Vert.PrimaryDirection == HoikDirection.Down && s4Vert.SecondaryDirection == HoikDirection.Left, "Vertical shaft slope 4 must prioritize Down.");

            // Half-brick mounting step
            HoikTileAnalysis halfMount = HoikSlopeClassifier.Classify(0, true, false, false, false, false, true, false);
            Require(failures, halfMount.IsValid && halfMount.Shape == HoikTileShape.HalfBrick && halfMount.PrimaryDirection == HoikDirection.Up && halfMount.SecondaryDirection == HoikDirection.Right, "Half-brick next to right tooth must show Up + Right mount.");

            // Platform & actuated annotation
            HoikTileAnalysis plat = HoikSlopeClassifier.Classify(2, false, true, true, false, false, false, false);
            Require(failures, plat.IsValid && plat.IsPlatform && plat.IsActuated && plat.PrimaryDirection == HoikDirection.Left && plat.HoikSummary.Contains("虚化"), "Actuated hammered platform classification mismatch.");
        }

        private static void CheckCraftTreePlanner(List<string> failures)
        {
            var catalog = new CraftRecipeCatalog();
            catalog.RegisterEquivalenceGroup(CraftTreePlanner.ShellphoneEquivalentIds);

            // Mini Terraspark Boots tree: 5000 = 1862 (Frostspark) + 908 (LavaWaders)
            // 1862 = 405 (SpectreBoots) + 950 (IceSkates)
            // 405 = 54 (HermesBoots, accepts Flurry 1579) + 128 (RocketBoots)
            // 908 = 863 (WaterWalkingBoots) + 906 (LavaCharm) + 1323 (ObsidianRose)
            catalog.AddRecipe(new CraftRecipeSpec(5000, 1, 114, new List<CraftIngredientSpec>
            {
                new CraftIngredientSpec(1862, 1),
                new CraftIngredientSpec(908, 1)
            }));
            catalog.AddRecipe(new CraftRecipeSpec(1862, 1, 114, new List<CraftIngredientSpec>
            {
                new CraftIngredientSpec(405, 1),
                new CraftIngredientSpec(950, 1)
            }));
            catalog.AddRecipe(new CraftRecipeSpec(405, 1, 114, new List<CraftIngredientSpec>
            {
                new CraftIngredientSpec(54, 1, new[] { 54, 1579 }),
                new CraftIngredientSpec(128, 1)
            }));
            catalog.AddRecipe(new CraftRecipeSpec(908, 1, 114, new List<CraftIngredientSpec>
            {
                new CraftIngredientSpec(863, 1),
                new CraftIngredientSpec(906, 1),
                new CraftIngredientSpec(1323, 1)
            }));
            // Shimmer: MagmaStone (1322) -> LavaCharm (906)
            catalog.AddShimmerSource(1322, 906);

            // Owning Frostspark Boots (1862) must skip Hermes/Rocket/IceSkates;
            // owning spare MagmaStone (1322) must tag missing LavaCharm (906) with ShimmerSourceItemId=1322!
            var inv1 = new Dictionary<int, int>
            {
                { 1862, 1 },
                { 863, 1 },
                { 1322, 1 }
            };
            CraftTreePlan p1 = CraftTreePlanner.Evaluate(5000, catalog, inv1);
            Require(failures, !p1.IsCompleted && p1.MissingLeaves.Count == 2, "Owning Frostspark + WaterWalking should leave exactly 2 missing leaves (LavaCharm & ObsidianRose).");
            CraftMissingLeaf lavaLeaf = p1.MissingLeaves.Find(l => l.ItemId == 906);
            Require(failures, lavaLeaf != null && lavaLeaf.ShimmerSourceItemId == 1322, "Spare MagmaStone must surface Shimmer transmutation hint for LavaCharm.");

            // Owning FlurryBoots (1579) + RocketBoots (128) satisfies SpectreBoots (405) via RecipeGroup and marks 405 craftable now!
            var inv2 = new Dictionary<int, int> { { 1579, 1 }, { 128, 1 } };
            CraftTreePlan p2 = CraftTreePlanner.Evaluate(1862, catalog, inv2);
            Require(failures, p2.CraftableSteps.Exists(s => s.OutputItemId == 405) && p2.MissingLeaves.Count == 1 && p2.MissingLeaves[0].ItemId == 950, "RecipeGroup match should mark SpectreBoots craftable now and only miss IceSkates.");

            // Alternate recipe optimization: CellPhone (3124) accepts MagicMirror (50) OR IceMirror (3199)
            catalog.AddRecipe(new CraftRecipeSpec(3124, 1, 114, new List<CraftIngredientSpec> { new CraftIngredientSpec(3123, 1), new CraftIngredientSpec(50, 1) }));
            catalog.AddRecipe(new CraftRecipeSpec(3124, 1, 114, new List<CraftIngredientSpec> { new CraftIngredientSpec(3123, 1), new CraftIngredientSpec(3199, 1) }));
            CraftTreePlan p3 = CraftTreePlanner.Evaluate(3124, catalog, new Dictionary<int, int> { { 3199, 1 } });
            Require(failures, p3.MissingLeaves.Count == 1 && p3.MissingLeaves[0].ItemId == 3123, "Alternate recipe selector must choose IceMirror branch when IceMirror is owned.");

            // Shellphone 5-form equivalence: owning ShellphoneOcean (5360) completes Shellphone (5358)
            CraftTreePlan p4 = CraftTreePlanner.Evaluate(CraftTreePlanner.ItemShellphone, catalog, new Dictionary<int, int> { { CraftTreePlanner.ItemShellphoneOcean, 1 } });
            Require(failures, p4.IsCompleted && p4.ProgressPercent == 100, "Owning ShellphoneOcean must mark Shellphone plan completed.");

            // Bidirectional QER Uses & Shimmer output lookup
            List<CraftRecipeSpec> flurryUses;
            Require(failures, catalog.TryGetUses(1579, out flurryUses) && flurryUses.Exists(r => r.OutputItemId == 405), "QER Uses index must map RecipeGroup member FlurryBoots(1579) -> SpectreBoots(405).");
            int shimOut;
            Require(failures, catalog.TryGetShimmerOutput(1322, out shimOut) && shimOut == 906, "QER Shimmer output index must map MagmaStone(1322) -> LavaCharm(906).");

            // CraftPinListCodec multi-pin toggle, dedup, normalization, and max-8 cap
            bool pinned;
            string pins = CraftPinListCodec.Toggle("", 5000, out pinned);
            Require(failures, pinned && pins == "5000", "First pin toggle should add 5000.");
            pins = CraftPinListCodec.Toggle(pins, CraftTreePlanner.ItemShellphoneOcean, out pinned);
            Require(failures, pinned && pins == "5358,5000", "ShellphoneOcean must normalize to Shellphone(5358) and prepend.");
            pins = CraftPinListCodec.Toggle(pins, 5358, out pinned);
            Require(failures, !pinned && pins == "5000", "Re-toggling pinned item must remove it.");
            string capTest = CraftPinListCodec.Normalize("1,2,3,4,5,6,7,8,9,10");
            Require(failures, CraftPinListCodec.Parse(capTest).Count == CraftPinListCodec.MaxPinnedItems, "Pin list must cap at MaxPinnedItems.");

            // BuildComparisonSnapshot & BuildComparisonDelta
            var snapA = new BuildComparisonSnapshot
            {
                WeaponName = "武器A",
                EffectiveUseTimeTicks = 20f,
                CritChancePercent = 10,
                TheoreticalDps = 1000f,
                Defense = 30,
                EndurancePercent = 10f,
                EffectiveHp = 600,
                MaxMinions = 2
            };
            var snapB = new BuildComparisonSnapshot
            {
                WeaponName = "武器B",
                EffectiveUseTimeTicks = 17f,
                CritChancePercent = 18,
                TheoreticalDps = 1250f,
                Defense = 36,
                EndurancePercent = 12f,
                EffectiveHp = 660,
                MaxMinions = 3
            };
            BuildComparisonDelta cmp = BuildComparisonDelta.Compare(snapA, snapB);
            Require(failures, cmp != null && Math.Abs(cmp.DpsDeltaPercent - 25f) < 0.05f &&
                cmp.UseTimeTicksDelta == -3 && cmp.CritDeltaPercent == 8 && cmp.DefenseDelta == 6 &&
                Math.Abs(cmp.EhpDeltaPercent - 10f) < 0.05f && cmp.MaxMinionsDelta == 1,
                "BuildComparisonDelta math mismatch.");

            // AetherBandCalculator: unconfirmed returns 2 bands; confirmed jungle side returns 1 band
            AetherBandRect[] bothBands = AetherBandCalculator.ComputeBands(8400, 2400, 650, 880, 0, 0);
            Require(failures, bothBands.Length == 2 && !bothBands[0].IsJungleSideConfirmed && !bothBands[1].IsJungleSideConfirmed,
                "AetherBandCalculator must return 2 candidate bands when Jungle side is unconfirmed.");
            AetherBandRect[] rightBand = AetherBandCalculator.ComputeBands(8400, 2400, 650, 880, 5, 120);
            Require(failures, rightBand.Length == 1 && rightBand[0].IsJungleSideConfirmed && rightBand[0].LeftTile > 4200,
                "AetherBandCalculator must narrow to right band when right Jungle votes dominate.");

            // New preference flags codec roundtrip
            var prefCodec = new WeaponStatsPreferenceCodec();
            WeaponStatsPreferences toggled = WeaponStatsPreferences.Default
                .WithRareDropRadarEnabled(false)
                .WithTravelingMerchantHudEnabled(false)
                .WithMapWorldHintsEnabled(false)
                .WithWhipSwitchMode(WeaponStatsPreferences.WhipModeFixedCycle)
                .WithWhipSmartUseCustomList(true)
                .WithWhipSmartRefreshFrames(90)
                .WithWhipSmartSingleSlotSpeedBuff(false)
                .WithWhipSmartRetryCooldownFrames(60);
            WeaponStatsPreferences restored = prefCodec.Decode(prefCodec.Encode(toggled));
            Require(failures, !restored.RareDropRadarEnabled && !restored.TravelingMerchantHudEnabled && !restored.MapWorldHintsEnabled &&
                restored.WhipSwitchMode == WeaponStatsPreferences.WhipModeFixedCycle &&
                restored.WhipSmartUseCustomList &&
                restored.WhipSmartRefreshFrames == 90 &&
                !restored.WhipSmartSingleSlotSpeedBuff &&
                restored.WhipSmartRetryCooldownFrames == 60,
                "v56 preference flags round-trip mismatch.");
            Require(failures, WeaponStatsPreferences.ClampWhipRefreshFrames(5) == WeaponStatsPreferences.MinWhipRefreshFrames &&
                WeaponStatsPreferences.ClampWhipRefreshFrames(999) == WeaponStatsPreferences.MaxWhipRefreshFrames &&
                WeaponStatsPreferences.ClampWhipRetryCooldownFrames(-5) == WeaponStatsPreferences.MinWhipRetryCooldownFrames &&
                WeaponStatsPreferences.ClampWhipRetryCooldownFrames(999) == WeaponStatsPreferences.MaxWhipRetryCooldownFrames &&
                WeaponStatsPreferences.NormalizeWhipSwitchMode(42) == WeaponStatsPreferences.WhipModeSmartTag,
                "Unified whip switch clamps mismatch.");

            // Mixed per-whip WhipCycleCodec round-trip + legacy backward compatibility
            List<WhipCycleStep> mixed = WhipCycleCodec.Parse("0:2,1:1:T,2:3");
            Require(failures, mixed.Count == 3 &&
                mixed[0].Slot == 0 && mixed[0].Hits == 2 && !mixed[0].IsTagRefresh &&
                mixed[1].Slot == 1 && mixed[1].Hits == 1 && mixed[1].IsTagRefresh &&
                mixed[2].Slot == 2 && mixed[2].Hits == 3 && !mixed[2].IsTagRefresh &&
                WhipCycleCodec.Format(mixed) == "0:2,1:1:T,2:3",
                "Mixed WhipCycleCodec round-trip mismatch.");
        }

        private static void Require(List<string> failures, bool condition, string message)
        {
            if (!condition) failures.Add("WeaponStatsChecks: " + message);
        }
    }
}
