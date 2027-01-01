using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.WeaponStats
{
    public struct WhipCycleStep : IEquatable<WhipCycleStep>
    {
        public const int MinSlot = 0;
        public const int MaxSlot = 9;
        public const int MinHits = 1;
        public const int MaxHits = 20;

        public readonly int Slot;
        public readonly int Hits;
        public readonly bool IsTagRefresh;

        public WhipCycleStep(int slot, int hits, bool isTagRefresh = false)
        {
            Slot = slot < MinSlot ? MinSlot : (slot > MaxSlot ? MaxSlot : slot);
            IsTagRefresh = isTagRefresh;
            Hits = isTagRefresh ? 1 : (hits < MinHits ? MinHits : (hits > MaxHits ? MaxHits : hits));
        }

        public bool Equals(WhipCycleStep other)
        {
            return Slot == other.Slot && Hits == other.Hits && IsTagRefresh == other.IsTagRefresh;
        }

        public override bool Equals(object obj)
        {
            return obj is WhipCycleStep && Equals((WhipCycleStep)obj);
        }

        public override int GetHashCode()
        {
            int h = (Slot * 397) ^ Hits;
            return (h << 1) | (IsTagRefresh ? 1 : 0);
        }
    }

    public static class WhipCycleCodec
    {
        public const int MaxSteps = 8;

        public static string Normalize(string raw)
        {
            return Format(Parse(raw));
        }

        public static List<WhipCycleStep> Parse(string raw)
        {
            var steps = new List<WhipCycleStep>();
            if (string.IsNullOrWhiteSpace(raw)) return steps;

            string[] tokens = raw.Split(',');
            for (int i = 0; i < tokens.Length && steps.Count < MaxSteps; i++)
            {
                string token = tokens[i].Trim();
                if (token.Length == 0) continue;
                string[] parts = token.Split(':');
                if (parts.Length < 2) continue;
                int slot;
                int hits;
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)) continue;
                if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out hits)) continue;
                if (slot < WhipCycleStep.MinSlot || slot > WhipCycleStep.MaxSlot) continue;
                bool isTag = parts.Length >= 3 &&
                    (parts[2].Equals("T", StringComparison.OrdinalIgnoreCase) || parts[2] == "1");
                steps.Add(new WhipCycleStep(slot, hits, isTag));
            }
            return steps;
        }

        public static string Format(IReadOnlyList<WhipCycleStep> steps)
        {
            if (steps == null || steps.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            int limit = Math.Min(steps.Count, MaxSteps);
            for (int i = 0; i < limit; i++)
            {
                if (i > 0) sb.Append(',');
                WhipCycleStep s = new WhipCycleStep(steps[i].Slot, steps[i].Hits, steps[i].IsTagRefresh);
                sb.Append(s.Slot.ToString(CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(s.Hits.ToString(CultureInfo.InvariantCulture));
                if (s.IsTagRefresh)
                {
                    sb.Append(":T");
                }
            }
            return sb.ToString();
        }
    }

    public sealed class WeaponStatsPreferences : IEquatable<WeaponStatsPreferences>
    {
        public const int MinScalePercent = 50;
        public const int MaxScalePercent = 200;
        public const int DefaultScalePercent = 100;
        public const int MinWhipSwitchHits = 1;
        public const int MaxWhipSwitchHits = 20;
        public const int DefaultWhipSwitchHits = 2;
        public const int AutoOffhandSlot = -1;
        public const int MinOffhandThresholdSeconds = 1;
        public const int MaxOffhandThresholdSeconds = 10;
        public const int DefaultOffhandThresholdSeconds = 2;
        public const int MinBossDebuffScalePercent = 50;
        public const int MaxBossDebuffScalePercent = 150;
        public const int DefaultBossDebuffScalePercent = 100;
        public const int MinBossDebuffOpacityPercent = 20;
        public const int MaxBossDebuffOpacityPercent = 100;
        public const int DefaultBossDebuffOpacityPercent = 100;
        public const int MinHoikOverlayOpacityPercent = 10;
        public const int MaxHoikOverlayOpacityPercent = 100;
        public const int DefaultHoikOverlayOpacityPercent = 100;
        public const int MinChestSearchScalePercent = 70;
        public const int MaxChestSearchScalePercent = 160;
        public const int DefaultChestSearchScalePercent = 100;
        public const int MinPartyStatusScalePercent = 70;
        public const int MaxPartyStatusScalePercent = 150;
        public const int DefaultPartyStatusScalePercent = 100;
        public const string DefaultUiThemeId = "obsidian";
        public const int SectionSpeed = 1 << 0;
        public const int SectionDamage = 1 << 1;
        public const int SectionDot = 1 << 2;
        public const int SectionSummon = 1 << 3;
        public const int SectionDefense = 1 << 4;
        public const int SectionDefenseSources = 1 << 5;
        public const int SectionOther = 1 << 6;
        public const int AllSectionBitsMask = (1 << 7) - 1;
        public const int MaxBossRefPresetIndex = 18;
        public const int SpawnLayerSafe = 1 << 0;
        public const int SpawnLayerSpawn = 1 << 1;
        public const int SpawnLayerBiome = 1 << 2;
        public const int SpawnLayerStuckMobs = 1 << 3;
        public const int SpawnLayerBiomeContour = 1 << 4;
        public const int SpawnLayerLiquidPool = 1 << 5;
        public const int SpawnLayerNpcHappiness = 1 << 6;
        public const int SpawnLayerArenaBuffs = 1 << 7;
        public const int SpawnLayerTorchLuck = 1 << 8;
        public const int SpawnLayerHousing = 1 << 9;
        public const int SpawnLayerClentaminator = 1 << 10;
        public const int SpawnLayerPickupRange = 1 << 11;
        public const int SpawnLayerTreeClearance = 1 << 12;
        public const int SpawnLayerBuildReach = 1 << 13;
        public const int SpawnLayerStorageRange = 1 << 14;
        public const int SpawnLayerSpawnSurface = 1 << 15;
        public const int SpawnLayerBuildRuler = 1 << 16;
        public const int SpawnLayerWireDiag = 1 << 17;
        public const int SpawnLayerHerbBloom = 1 << 18;
        public const int AllSpawnZoneLayerMask = (1 << 19) - 1;
        public const int DefaultSpawnZoneLayerMask = AllSpawnZoneLayerMask & ~(SpawnLayerSpawnSurface | SpawnLayerBuildRuler | SpawnLayerWireDiag | SpawnLayerHerbBloom);
        public const int WhipModeSmartTag = 0;
        public const int WhipModeFixedCycle = 1;
        public const int DefaultWhipRefreshFrames = 60;
        public const int MinWhipRefreshFrames = 30;
        public const int MaxWhipRefreshFrames = 180;
        public const int DefaultWhipRetryCooldownFrames = 120;
        public const int MinWhipRetryCooldownFrames = 0;
        public const int MaxWhipRetryCooldownFrames = 300;

        public static readonly WeaponStatsPreferences Default =
            new WeaponStatsPreferences(
                false, false, true, true, DefaultScalePercent, DefaultScalePercent,
                false, DefaultWhipSwitchHits, string.Empty, true,
                false, AutoOffhandSlot, BossDebuffCatalog.BuffAuto, false, DefaultOffhandThresholdSeconds, true,
                BossDebuffCatalog.DefaultTargetMask);

        public readonly bool Enabled;
        public readonly bool Collapsed;
        public readonly bool SourcesExpanded;
        public readonly bool ShowSummonSection;
        public readonly int UiScaleXPercent;
        public readonly int UiScaleYPercent;
        public readonly bool WhipSwitchEnabled;
        public readonly int WhipSwitchEveryHits;
        public readonly string WhipCycle;
        public readonly bool WhipReturnToFirst;

        public readonly bool BossDebuffEnabled;
        public readonly int OffhandDebuffSlot;
        public readonly int OffhandDebuffBuffId;
        public readonly bool OffhandAutoRefresh;
        public readonly int OffhandThresholdSeconds;
        public readonly bool BossDebuffTrackWhipTags;
        public readonly int OffhandDebuffMask;
        public readonly int BossDebuffMultiPartMode;
        public readonly bool BossDebuffTrackRegularMobs;
        public readonly bool HoverDpsPreviewEnabled;
        public readonly int CollapsedSectionsMask;
        public readonly int BossRefPresetIndex;
        public readonly bool BossRefHudEnabled;
        public readonly bool BossRefHudCollapsed;
        public readonly int BossRefFtwMode;
        public readonly bool SpawnZoneEnabled;
        public readonly int SpawnZoneLayerMask;
        public readonly bool PlayerMicroBarsEnabled;
        public readonly bool FarmStatsEnabled;
        public readonly bool BossTacticalHudEnabled;
        public readonly bool BossDebuffFollowBossHead;
        public readonly int BossDebuffScalePercent;
        public readonly int BossDebuffOpacityPercent;
        public readonly bool BossDebuffShowFrame;
        public readonly bool HoikOverlayEnabled;
        public readonly bool CraftTreeEnabled;
        public readonly int CraftTreeTargetItemId;
        public readonly string CraftTreePinnedIds;
        public readonly int HoikOverlayOpacityPercent;
        public readonly string UiThemeId;
        public readonly bool ChestSearchEnabled;
        public readonly int ChestSearchScalePercent;
        public readonly bool PartyStatusEnabled;
        public readonly bool PartyStatusTeamOnly;
        public readonly bool PartyStatusBossOnly;
        public readonly int PartyStatusScalePercent;
        public readonly bool RareDropRadarEnabled;
        public readonly bool TravelingMerchantHudEnabled;
        public readonly bool MapWorldHintsEnabled;
        public readonly int WhipSwitchMode;
        public readonly bool WhipSmartUseCustomList;
        public readonly int WhipSmartRefreshFrames;
        public readonly bool WhipSmartSingleSlotSpeedBuff;
        public readonly int WhipSmartRetryCooldownFrames;
        public readonly bool WhipSmartSkipSpeedWhipWhileBuffActive;
        public readonly bool NpcDiscountHudEnabled;
        public readonly bool WorldTimingCapsuleEnabled;
        public readonly bool WorldTimingCapsuleLocked;
        public readonly bool TravelingMerchantLocked;
        public readonly bool PartyStatusLocked;

        public WeaponStatsPreferences(
            bool enabled,
            bool collapsed,
            bool sourcesExpanded,
            bool showSummonSection,
            int uiScaleXPercent = DefaultScalePercent,
            int uiScaleYPercent = DefaultScalePercent,
            bool whipSwitchEnabled = false,
            int whipSwitchEveryHits = DefaultWhipSwitchHits,
            string whipCycle = "",
            bool whipReturnToFirst = true,
            bool bossDebuffEnabled = false,
            int offhandDebuffSlot = AutoOffhandSlot,
            int offhandDebuffBuffId = BossDebuffCatalog.BuffAuto,
            bool offhandAutoRefresh = false,
            int offhandThresholdSeconds = DefaultOffhandThresholdSeconds,
            bool bossDebuffTrackWhipTags = true,
            int offhandDebuffMask = BossDebuffCatalog.DefaultTargetMask,
            int bossDebuffMultiPartMode = 0,
            bool bossDebuffTrackRegularMobs = false,
            bool hoverDpsPreviewEnabled = true,
            int collapsedSectionsMask = 0,
            int bossRefPresetIndex = 0,
            bool bossRefHudEnabled = false,
            bool bossRefHudCollapsed = false,
            int bossRefFtwMode = 0,
            bool spawnZoneEnabled = false,
            int spawnZoneLayerMask = DefaultSpawnZoneLayerMask,
            bool playerMicroBarsEnabled = false,
            bool farmStatsEnabled = false,
            bool bossTacticalHudEnabled = true,
            bool bossDebuffFollowBossHead = false,
            int bossDebuffScalePercent = DefaultBossDebuffScalePercent,
            int bossDebuffOpacityPercent = DefaultBossDebuffOpacityPercent,
            bool bossDebuffShowFrame = true,
            bool hoikOverlayEnabled = true,
            bool craftTreeEnabled = false,
            int craftTreeTargetItemId = CraftTreePlanner.DefaultPresetItemId,
            string craftTreePinnedIds = "",
            int hoikOverlayOpacityPercent = DefaultHoikOverlayOpacityPercent,
            string uiThemeId = DefaultUiThemeId,
            bool chestSearchEnabled = true,
            int chestSearchScalePercent = DefaultChestSearchScalePercent,
            bool partyStatusEnabled = true,
            bool partyStatusTeamOnly = false,
            bool partyStatusBossOnly = false,
            int partyStatusScalePercent = DefaultPartyStatusScalePercent,
            bool rareDropRadarEnabled = true,
            bool travelingMerchantHudEnabled = true,
            bool mapWorldHintsEnabled = true,
            int whipSwitchMode = WhipModeSmartTag,
            bool whipSmartUseCustomList = false,
            int whipSmartRefreshFrames = DefaultWhipRefreshFrames,
            bool whipSmartSingleSlotSpeedBuff = true,
            int whipSmartRetryCooldownFrames = DefaultWhipRetryCooldownFrames,
            bool whipSmartSkipSpeedWhipWhileBuffActive = true,
            bool npcDiscountHudEnabled = true,
            bool worldTimingCapsuleEnabled = false,
            bool worldTimingCapsuleLocked = false,
            bool travelingMerchantLocked = false,
            bool partyStatusLocked = false)
        {
            Enabled = enabled;
            Collapsed = collapsed;
            SourcesExpanded = sourcesExpanded;
            ShowSummonSection = showSummonSection;
            UiScaleXPercent = ClampScale(uiScaleXPercent);
            UiScaleYPercent = ClampScale(uiScaleYPercent);
            WhipSwitchEnabled = whipSwitchEnabled;
            WhipSwitchEveryHits = ClampWhipHits(whipSwitchEveryHits);
            WhipCycle = WhipCycleCodec.Normalize(whipCycle);
            WhipReturnToFirst = whipReturnToFirst;
            BossDebuffEnabled = bossDebuffEnabled;
            OffhandDebuffSlot = ClampOffhandSlot(offhandDebuffSlot);
            OffhandDebuffBuffId = BossDebuffCatalog.NormalizeTargetBuffId(offhandDebuffBuffId);
            OffhandAutoRefresh = offhandAutoRefresh;
            OffhandThresholdSeconds = ClampOffhandThresholdSeconds(offhandThresholdSeconds);
            BossDebuffTrackWhipTags = bossDebuffTrackWhipTags;
            OffhandDebuffMask = BossDebuffCatalog.NormalizeTargetMask(offhandDebuffMask);
            BossDebuffMultiPartMode = bossDebuffMultiPartMode == 1 ? 1 : 0;
            BossDebuffTrackRegularMobs = bossDebuffTrackRegularMobs;
            HoverDpsPreviewEnabled = hoverDpsPreviewEnabled;
            CollapsedSectionsMask = ClampSectionMask(collapsedSectionsMask);
            BossRefPresetIndex = ClampBossRefPresetIndex(bossRefPresetIndex);
            BossRefHudEnabled = bossRefHudEnabled;
            BossRefHudCollapsed = bossRefHudCollapsed;
            BossRefFtwMode = ClampBossRefFtwMode(bossRefFtwMode);
            SpawnZoneEnabled = spawnZoneEnabled;
            SpawnZoneLayerMask = ClampSpawnZoneLayerMask(spawnZoneLayerMask);
            PlayerMicroBarsEnabled = playerMicroBarsEnabled;
            FarmStatsEnabled = farmStatsEnabled;
            BossTacticalHudEnabled = bossTacticalHudEnabled;
            BossDebuffFollowBossHead = bossDebuffFollowBossHead;
            BossDebuffScalePercent = ClampBossDebuffScalePercent(bossDebuffScalePercent);
            BossDebuffOpacityPercent = ClampBossDebuffOpacityPercent(bossDebuffOpacityPercent);
            BossDebuffShowFrame = bossDebuffShowFrame;
            HoikOverlayEnabled = hoikOverlayEnabled;
            CraftTreeEnabled = craftTreeEnabled;
            CraftTreeTargetItemId = CraftTreePlanner.NormalizeTargetItemId(craftTreeTargetItemId);
            CraftTreePinnedIds = CraftPinListCodec.Normalize(craftTreePinnedIds);
            HoikOverlayOpacityPercent = ClampHoikOverlayOpacityPercent(hoikOverlayOpacityPercent);
            UiThemeId = NormalizeUiThemeId(uiThemeId);
            ChestSearchEnabled = chestSearchEnabled;
            ChestSearchScalePercent = ClampChestSearchScalePercent(chestSearchScalePercent);
            PartyStatusEnabled = partyStatusEnabled;
            PartyStatusTeamOnly = partyStatusTeamOnly;
            PartyStatusBossOnly = partyStatusBossOnly;
            PartyStatusScalePercent = ClampPartyStatusScalePercent(partyStatusScalePercent);
            RareDropRadarEnabled = rareDropRadarEnabled;
            TravelingMerchantHudEnabled = travelingMerchantHudEnabled;
            MapWorldHintsEnabled = mapWorldHintsEnabled;
            WhipSwitchMode = NormalizeWhipSwitchMode(whipSwitchMode);
            WhipSmartUseCustomList = whipSmartUseCustomList;
            WhipSmartRefreshFrames = ClampWhipRefreshFrames(whipSmartRefreshFrames);
            WhipSmartSingleSlotSpeedBuff = whipSmartSingleSlotSpeedBuff;
            WhipSmartRetryCooldownFrames = ClampWhipRetryCooldownFrames(whipSmartRetryCooldownFrames);
            WhipSmartSkipSpeedWhipWhileBuffActive = whipSmartSkipSpeedWhipWhileBuffActive;
            NpcDiscountHudEnabled = npcDiscountHudEnabled;
            WorldTimingCapsuleEnabled = worldTimingCapsuleEnabled;
            WorldTimingCapsuleLocked = worldTimingCapsuleLocked;
            TravelingMerchantLocked = travelingMerchantLocked;
            PartyStatusLocked = partyStatusLocked;
        }

        public static int ClampWhipRetryCooldownFrames(int value)
        {
            return value < MinWhipRetryCooldownFrames
                ? MinWhipRetryCooldownFrames
                : (value > MaxWhipRetryCooldownFrames ? MaxWhipRetryCooldownFrames : value);
        }

        public static int NormalizeWhipSwitchMode(int value)
        {
            return value == WhipModeFixedCycle ? WhipModeFixedCycle : WhipModeSmartTag;
        }

        public static int ClampWhipRefreshFrames(int value)
        {
            return value < MinWhipRefreshFrames
                ? MinWhipRefreshFrames
                : (value > MaxWhipRefreshFrames ? MaxWhipRefreshFrames : value);
        }

        public static int ClampPartyStatusScalePercent(int value)
        {
            return value < MinPartyStatusScalePercent
                ? MinPartyStatusScalePercent
                : (value > MaxPartyStatusScalePercent ? MaxPartyStatusScalePercent : value);
        }

        public static int ClampChestSearchScalePercent(int value)
        {
            return value < MinChestSearchScalePercent
                ? MinChestSearchScalePercent
                : (value > MaxChestSearchScalePercent ? MaxChestSearchScalePercent : value);
        }

        public static string NormalizeUiThemeId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return DefaultUiThemeId;
            string trimmed = value.Trim().ToLowerInvariant();
            switch (trimmed)
            {
                case "obsidian":
                case "mithril":
                case "nebula":
                case "forest":
                case "gilded":
                case "amber":
                case "graphite":
                case "boreal":
                case "crimson":
                case "stardust":
                    return trimmed;
                default:
                    return DefaultUiThemeId;
            }
        }

        public static int ClampHoikOverlayOpacityPercent(int value)
        {
            return value < MinHoikOverlayOpacityPercent
                ? MinHoikOverlayOpacityPercent
                : (value > MaxHoikOverlayOpacityPercent ? MaxHoikOverlayOpacityPercent : value);
        }

        public static int ClampBossDebuffScalePercent(int value)
        {
            return value < MinBossDebuffScalePercent
                ? MinBossDebuffScalePercent
                : (value > MaxBossDebuffScalePercent ? MaxBossDebuffScalePercent : value);
        }

        public static int ClampBossDebuffOpacityPercent(int value)
        {
            return value < MinBossDebuffOpacityPercent
                ? MinBossDebuffOpacityPercent
                : (value > MaxBossDebuffOpacityPercent ? MaxBossDebuffOpacityPercent : value);
        }

        public static int ClampSpawnZoneLayerMask(int value)
        {
            return value & AllSpawnZoneLayerMask;
        }

        public bool IsSpawnZoneLayerEnabled(int bit)
        {
            return (SpawnZoneLayerMask & bit) != 0;
        }

        public static int ClampBossRefFtwMode(int value)
        {
            return value == 1 || value == 2 ? value : 0;
        }

        public static int ClampBossRefPresetIndex(int value)
        {
            return value < 0 ? 0 : (value > MaxBossRefPresetIndex ? MaxBossRefPresetIndex : value);
        }

        public static int ClampSectionMask(int value)
        {
            return value & AllSectionBitsMask;
        }

        public bool IsSectionCollapsed(int sectionBit)
        {
            return (CollapsedSectionsMask & sectionBit) != 0;
        }

        public static int ClampScale(int value)
        {
            return value < MinScalePercent ? MinScalePercent : (value > MaxScalePercent ? MaxScalePercent : value);
        }

        public static int ClampWhipHits(int value)
        {
            return value < MinWhipSwitchHits ? MinWhipSwitchHits : (value > MaxWhipSwitchHits ? MaxWhipSwitchHits : value);
        }

        public static int ClampOffhandSlot(int value)
        {
            return value < AutoOffhandSlot ? AutoOffhandSlot : (value > 9 ? 9 : value);
        }

        public static int ClampOffhandThresholdSeconds(int value)
        {
            return value < MinOffhandThresholdSeconds
                ? MinOffhandThresholdSeconds
                : (value > MaxOffhandThresholdSeconds ? MaxOffhandThresholdSeconds : value);
        }

        public WeaponStatsPreferences WithEnabled(bool value)
        {
            return new WeaponStatsPreferences(value, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithCollapsed(bool value)
        {
            return new WeaponStatsPreferences(Enabled, value, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithSourcesExpanded(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, value, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithShowSummonSection(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, value, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithUiScalePercent(int xPercent, int yPercent)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, ClampScale(xPercent), ClampScale(yPercent), WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSwitchEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, value, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSwitchEveryHits(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, ClampWhipHits(value), WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipCycle(string cycle)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycleCodec.Normalize(cycle), WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipReturnToFirst(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, value, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, value, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithOffhandDebuffSlot(int slot)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, ClampOffhandSlot(slot), OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithOffhandDebuffBuffId(int buffId)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, BossDebuffCatalog.NormalizeTargetBuffId(buffId), OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithOffhandDebuffMask(int mask)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, BossDebuffCatalog.NormalizeTargetMask(mask), BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithOffhandAutoRefresh(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, value, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithOffhandThresholdSeconds(int seconds)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, ClampOffhandThresholdSeconds(seconds), BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffTrackWhipTags(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, value, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffMultiPartMode(int mode)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, mode == 1 ? 1 : 0, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffTrackRegularMobs(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, value, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithHoverDpsPreviewEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, value, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithCollapsedSectionsMask(int mask)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, ClampSectionMask(mask), BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossRefPresetIndex(int index)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, ClampBossRefPresetIndex(index), BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossRefHudEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, value, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossRefHudCollapsed(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, value, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossRefFtwMode(int mode)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, ClampBossRefFtwMode(mode), SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithSpawnZoneEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, value, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithSpawnZoneLayerMask(int mask)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, ClampSpawnZoneLayerMask(mask), PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences ToggleSpawnZoneLayer(int layerBit)
        {
            return WithSpawnZoneLayerMask(SpawnZoneLayerMask ^ (layerBit & AllSpawnZoneLayerMask));
        }

        public WeaponStatsPreferences WithPlayerMicroBarsEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, value, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithFarmStatsEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, value, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossTacticalHudEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, value, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffFollowBossHead(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, value, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffScalePercent(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, ClampBossDebuffScalePercent(value), BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffOpacityPercent(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, ClampBossDebuffOpacityPercent(value), BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithBossDebuffShowFrame(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, value, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithHoikOverlayEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, value, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithCraftTreeEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, value, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithCraftTreeTargetItemId(int itemId)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreePlanner.NormalizeTargetItemId(itemId), CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithCraftTreePinnedIds(string pinnedIds)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftPinListCodec.Normalize(pinnedIds), HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithHoikOverlayOpacityPercent(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, ClampHoikOverlayOpacityPercent(value), UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithUiThemeId(string value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, NormalizeUiThemeId(value), ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithChestSearchEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, value, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithChestSearchScalePercent(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ClampChestSearchScalePercent(value), PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithPartyStatusEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, value, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithPartyStatusTeamOnly(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, value, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithPartyStatusBossOnly(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, value, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithPartyStatusScalePercent(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, ClampPartyStatusScalePercent(value), RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithRareDropRadarEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, value, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithTravelingMerchantHudEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, value, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithMapWorldHintsEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, value, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSwitchMode(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, NormalizeWhipSwitchMode(value), WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSmartUseCustomList(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, value, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSmartRefreshFrames(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, ClampWhipRefreshFrames(value), WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSmartSingleSlotSpeedBuff(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, value, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSmartRetryCooldownFrames(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, ClampWhipRetryCooldownFrames(value), WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWhipSmartSkipSpeedWhipWhileBuffActive(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, value, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithNpcDiscountHudEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, value, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWorldTimingCapsuleEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, value, WorldTimingCapsuleLocked, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithWorldTimingCapsuleLocked(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, value, TravelingMerchantLocked, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithTravelingMerchantLocked(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, value, PartyStatusLocked);
        }

        public WeaponStatsPreferences WithPartyStatusLocked(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs, HoverDpsPreviewEnabled, CollapsedSectionsMask, BossRefPresetIndex, BossRefHudEnabled, BossRefHudCollapsed, BossRefFtwMode, SpawnZoneEnabled, SpawnZoneLayerMask, PlayerMicroBarsEnabled, FarmStatsEnabled, BossTacticalHudEnabled, BossDebuffFollowBossHead, BossDebuffScalePercent, BossDebuffOpacityPercent, BossDebuffShowFrame, HoikOverlayEnabled, CraftTreeEnabled, CraftTreeTargetItemId, CraftTreePinnedIds, HoikOverlayOpacityPercent, UiThemeId, ChestSearchEnabled, ChestSearchScalePercent, PartyStatusEnabled, PartyStatusTeamOnly, PartyStatusBossOnly, PartyStatusScalePercent, RareDropRadarEnabled, TravelingMerchantHudEnabled, MapWorldHintsEnabled, WhipSwitchMode, WhipSmartUseCustomList, WhipSmartRefreshFrames, WhipSmartSingleSlotSpeedBuff, WhipSmartRetryCooldownFrames, WhipSmartSkipSpeedWhipWhileBuffActive, NpcDiscountHudEnabled, WorldTimingCapsuleEnabled, WorldTimingCapsuleLocked, TravelingMerchantLocked, value);
        }
        public bool Equals(WeaponStatsPreferences other)
        {
            return other != null &&
                Enabled == other.Enabled &&
                Collapsed == other.Collapsed &&
                SourcesExpanded == other.SourcesExpanded &&
                ShowSummonSection == other.ShowSummonSection &&
                UiScaleXPercent == other.UiScaleXPercent &&
                UiScaleYPercent == other.UiScaleYPercent &&
                WhipSwitchEnabled == other.WhipSwitchEnabled &&
                WhipSwitchEveryHits == other.WhipSwitchEveryHits &&
                string.Equals(WhipCycle, other.WhipCycle, StringComparison.Ordinal) &&
                WhipReturnToFirst == other.WhipReturnToFirst &&
                BossDebuffEnabled == other.BossDebuffEnabled &&
                OffhandDebuffSlot == other.OffhandDebuffSlot &&
                OffhandDebuffBuffId == other.OffhandDebuffBuffId &&
                OffhandAutoRefresh == other.OffhandAutoRefresh &&
                OffhandThresholdSeconds == other.OffhandThresholdSeconds &&
                BossDebuffTrackWhipTags == other.BossDebuffTrackWhipTags &&
                OffhandDebuffMask == other.OffhandDebuffMask &&
                BossDebuffMultiPartMode == other.BossDebuffMultiPartMode &&
                BossDebuffTrackRegularMobs == other.BossDebuffTrackRegularMobs &&
                HoverDpsPreviewEnabled == other.HoverDpsPreviewEnabled &&
                CollapsedSectionsMask == other.CollapsedSectionsMask &&
                BossRefPresetIndex == other.BossRefPresetIndex &&
                BossRefHudEnabled == other.BossRefHudEnabled &&
                BossRefHudCollapsed == other.BossRefHudCollapsed &&
                BossRefFtwMode == other.BossRefFtwMode &&
                SpawnZoneEnabled == other.SpawnZoneEnabled &&
                SpawnZoneLayerMask == other.SpawnZoneLayerMask &&
                PlayerMicroBarsEnabled == other.PlayerMicroBarsEnabled &&
                FarmStatsEnabled == other.FarmStatsEnabled &&
                BossTacticalHudEnabled == other.BossTacticalHudEnabled &&
                BossDebuffFollowBossHead == other.BossDebuffFollowBossHead &&
                BossDebuffScalePercent == other.BossDebuffScalePercent &&
                BossDebuffOpacityPercent == other.BossDebuffOpacityPercent &&
                BossDebuffShowFrame == other.BossDebuffShowFrame &&
                HoikOverlayEnabled == other.HoikOverlayEnabled &&
                CraftTreeEnabled == other.CraftTreeEnabled &&
                CraftTreeTargetItemId == other.CraftTreeTargetItemId &&
                string.Equals(CraftTreePinnedIds, other.CraftTreePinnedIds, StringComparison.Ordinal) &&
                HoikOverlayOpacityPercent == other.HoikOverlayOpacityPercent &&
                string.Equals(UiThemeId, other.UiThemeId, StringComparison.Ordinal) &&
                ChestSearchEnabled == other.ChestSearchEnabled &&
                ChestSearchScalePercent == other.ChestSearchScalePercent &&
                PartyStatusEnabled == other.PartyStatusEnabled &&
                PartyStatusTeamOnly == other.PartyStatusTeamOnly &&
                PartyStatusBossOnly == other.PartyStatusBossOnly &&
                PartyStatusScalePercent == other.PartyStatusScalePercent &&
                RareDropRadarEnabled == other.RareDropRadarEnabled &&
                TravelingMerchantHudEnabled == other.TravelingMerchantHudEnabled &&
                MapWorldHintsEnabled == other.MapWorldHintsEnabled &&
                WhipSwitchMode == other.WhipSwitchMode &&
                WhipSmartUseCustomList == other.WhipSmartUseCustomList &&
                WhipSmartRefreshFrames == other.WhipSmartRefreshFrames &&
                WhipSmartSingleSlotSpeedBuff == other.WhipSmartSingleSlotSpeedBuff &&
                WhipSmartRetryCooldownFrames == other.WhipSmartRetryCooldownFrames &&
                WhipSmartSkipSpeedWhipWhileBuffActive == other.WhipSmartSkipSpeedWhipWhileBuffActive &&
                NpcDiscountHudEnabled == other.NpcDiscountHudEnabled &&
                WorldTimingCapsuleEnabled == other.WorldTimingCapsuleEnabled &&
                WorldTimingCapsuleLocked == other.WorldTimingCapsuleLocked &&
                TravelingMerchantLocked == other.TravelingMerchantLocked &&
                PartyStatusLocked == other.PartyStatusLocked;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as WeaponStatsPreferences);
        }

        public override int GetHashCode()
        {
            int hash = Enabled ? 1 : 0;
            hash = (hash << 1) | (Collapsed ? 1 : 0);
            hash = (hash << 1) | (SourcesExpanded ? 1 : 0);
            hash = (hash << 1) | (ShowSummonSection ? 1 : 0);
            hash = (hash << 1) | (WhipSwitchEnabled ? 1 : 0);
            hash = (hash << 1) | (WhipReturnToFirst ? 1 : 0);
            hash = (hash << 1) | (BossDebuffEnabled ? 1 : 0);
            hash = (hash << 1) | (OffhandAutoRefresh ? 1 : 0);
            hash = (hash << 1) | (BossDebuffTrackWhipTags ? 1 : 0);
            hash = (hash << 1) | (BossDebuffTrackRegularMobs ? 1 : 0);
            hash = (hash << 1) | (HoverDpsPreviewEnabled ? 1 : 0);
            hash = (hash * 397) ^ BossDebuffMultiPartMode;
            hash = (hash * 397) ^ UiScaleXPercent;
            hash = (hash * 397) ^ UiScaleYPercent;
            hash = (hash * 397) ^ WhipSwitchEveryHits;
            hash = (hash * 397) ^ (WhipCycle != null ? WhipCycle.GetHashCode() : 0);
            hash = (hash * 397) ^ OffhandDebuffSlot;
            hash = (hash * 397) ^ OffhandDebuffBuffId;
            hash = (hash * 397) ^ OffhandThresholdSeconds;
            hash = (hash * 397) ^ OffhandDebuffMask;
            hash = (hash * 397) ^ CollapsedSectionsMask;
            hash = (hash * 397) ^ BossRefPresetIndex;
            hash = (hash << 1) | (BossRefHudEnabled ? 1 : 0);
            hash = (hash << 1) | (BossRefHudCollapsed ? 1 : 0);
            hash = (hash * 397) ^ BossRefFtwMode;
            hash = (hash << 1) | (SpawnZoneEnabled ? 1 : 0);
            hash = (hash * 397) ^ SpawnZoneLayerMask;
            hash = (hash << 1) | (PlayerMicroBarsEnabled ? 1 : 0);
            hash = (hash << 1) | (FarmStatsEnabled ? 1 : 0);
            hash = (hash << 1) | (BossTacticalHudEnabled ? 1 : 0);
            hash = (hash << 1) | (BossDebuffFollowBossHead ? 1 : 0);
            hash = (hash * 397) ^ BossDebuffScalePercent;
            hash = (hash * 397) ^ BossDebuffOpacityPercent;
            hash = (hash << 1) | (BossDebuffShowFrame ? 1 : 0);
            hash = (hash << 1) | (HoikOverlayEnabled ? 1 : 0);
            hash = (hash << 1) | (CraftTreeEnabled ? 1 : 0);
            hash = (hash * 397) ^ CraftTreeTargetItemId;
            hash = (hash * 397) ^ (CraftTreePinnedIds != null ? CraftTreePinnedIds.GetHashCode() : 0);
            hash = (hash * 397) ^ HoikOverlayOpacityPercent;
            hash = (hash * 397) ^ (UiThemeId != null ? UiThemeId.GetHashCode() : 0);
            hash = (hash << 1) | (ChestSearchEnabled ? 1 : 0);
            hash = (hash * 397) ^ ChestSearchScalePercent;
            hash = (hash << 1) | (PartyStatusEnabled ? 1 : 0);
            hash = (hash << 1) | (PartyStatusTeamOnly ? 1 : 0);
            hash = (hash << 1) | (PartyStatusBossOnly ? 1 : 0);
            hash = (hash * 397) ^ PartyStatusScalePercent;
            hash = (hash << 1) | (RareDropRadarEnabled ? 1 : 0);
            hash = (hash << 1) | (TravelingMerchantHudEnabled ? 1 : 0);
            hash = (hash << 1) | (MapWorldHintsEnabled ? 1 : 0);
            hash = (hash * 397) ^ WhipSwitchMode;
            hash = (hash << 1) | (WhipSmartUseCustomList ? 1 : 0);
            hash = (hash * 397) ^ WhipSmartRefreshFrames;
            hash = (hash << 1) | (WhipSmartSingleSlotSpeedBuff ? 1 : 0);
            hash = (hash * 397) ^ WhipSmartRetryCooldownFrames;
            hash = (hash << 1) | (WhipSmartSkipSpeedWhipWhileBuffActive ? 1 : 0);
            hash = (hash << 1) | (NpcDiscountHudEnabled ? 1 : 0);
            hash = (hash << 1) | (WorldTimingCapsuleEnabled ? 1 : 0);
            hash = (hash << 1) | (WorldTimingCapsuleLocked ? 1 : 0);
            hash = (hash << 1) | (TravelingMerchantLocked ? 1 : 0);
            hash = (hash << 1) | (PartyStatusLocked ? 1 : 0);
            return hash;
        }
    }

    public sealed class WeaponStatsPreferenceCodec : IPreferenceCodec<WeaponStatsPreferences>
    {
        private const string Identity = "JueMingR.WeaponStats";
        private static readonly string[] OptionalFields =
        {
            "uiScalePercent",
            "uiScaleXPercent",
            "uiScaleYPercent",
            "whipSwitchEnabled",
            "whipSwitchEveryHits",
            "whipCycle",
            "whipReturnToFirst",
            "bossDebuffEnabled",
            "offhandDebuffSlot",
            "offhandDebuffBuffId",
            "offhandAutoRefresh",
            "offhandThresholdSeconds",
            "bossDebuffTrackWhipTags",
            "offhandDebuffMask",
            "bossDebuffMultiPartMode",
            "bossDebuffTrackRegularMobs",
            "hoverDpsPreviewEnabled",
            "collapsedSectionsMask",
            "bossRefPresetIndex", "bossRefHudEnabled", "bossRefHudCollapsed", "bossRefFtwMode", "spawnZoneEnabled", "spawnZoneLayerMask", "playerMicroBarsEnabled", "farmStatsEnabled", "bossTacticalHudEnabled", "bossDebuffFollowBossHead", "bossDebuffScalePercent", "bossDebuffOpacityPercent", "bossDebuffShowFrame", "hoikOverlayEnabled", "hoikOverlayOpacityPercent", "uiThemeId", "chestSearchEnabled", "chestSearchScalePercent", "partyStatusEnabled", "partyStatusTeamOnly", "partyStatusBossOnly", "partyStatusScalePercent", "rareDropRadarEnabled", "travelingMerchantHudEnabled", "mapWorldHintsEnabled", "whipSwitchMode", "whipSmartUseCustomList", "whipSmartRefreshFrames", "whipSmartSingleSlotSpeedBuff", "whipSmartRetryCooldownFrames", "whipSmartSkipSpeedWhipWhileBuffActive", "craftTreeEnabled", "craftTreeTargetItemId", "craftTreePinnedIds", "npcDiscountHudEnabled", "worldTimingCapsuleEnabled", "worldTimingCapsuleLocked", "travelingMerchantLocked", "partyStatusLocked"
        };

        public WeaponStatsPreferences Decode(byte[] contents)
        {
            XElement root = PreferenceJson.ReadOptionals(
                contents,
                Identity,
                OptionalFields,
                "format",
                "version",
                "enabled",
                "collapsed",
                "sourcesExpanded",
                "showSummonSection");

            bool enabled = ReadBoolean(root, "enabled");
            bool collapsed = ReadBoolean(root, "collapsed");
            bool sourcesExpanded = ReadBoolean(root, "sourcesExpanded");
            bool showSummon = ReadBoolean(root, "showSummonSection");

            int legacyScale = WeaponStatsPreferences.DefaultScalePercent;
            XElement legacyNode = root.Element("uiScalePercent");
            if (legacyNode != null)
            {
                if ((string)legacyNode.Attribute("type") != "number") throw PreferenceJson.Invalid();
                legacyScale = WeaponStatsPreferences.ClampScale(PreferenceJson.Integer(legacyNode));
            }

            int scaleX = ReadOptionalInt(root, "uiScaleXPercent", legacyScale, WeaponStatsPreferences.ClampScale);
            int scaleY = ReadOptionalInt(root, "uiScaleYPercent", legacyScale, WeaponStatsPreferences.ClampScale);
            bool whipEnabled = ReadOptionalBoolean(root, "whipSwitchEnabled", false);
            int whipHits = ReadOptionalInt(root, "whipSwitchEveryHits", WeaponStatsPreferences.DefaultWhipSwitchHits, WeaponStatsPreferences.ClampWhipHits);
            string whipCycle = ReadOptionalString(root, "whipCycle", string.Empty);
            bool whipReturnToFirst = ReadOptionalBoolean(root, "whipReturnToFirst", true);
            bool bossDebuffEnabled = ReadOptionalBoolean(root, "bossDebuffEnabled", false);
            int offhandSlot = ReadOptionalInt(root, "offhandDebuffSlot", WeaponStatsPreferences.AutoOffhandSlot, WeaponStatsPreferences.ClampOffhandSlot);
            int offhandBuffId = ReadOptionalInt(root, "offhandDebuffBuffId", BossDebuffCatalog.BuffAuto, BossDebuffCatalog.NormalizeTargetBuffId);
            bool offhandAutoRefresh = ReadOptionalBoolean(root, "offhandAutoRefresh", false);
            int offhandThreshold = ReadOptionalInt(root, "offhandThresholdSeconds", WeaponStatsPreferences.DefaultOffhandThresholdSeconds, WeaponStatsPreferences.ClampOffhandThresholdSeconds);
            bool trackWhipTags = ReadOptionalBoolean(root, "bossDebuffTrackWhipTags", true);
            int defaultMask = BossDebuffCatalog.MaskFromLegacyBuffId(offhandBuffId);
            int offhandMask = ReadOptionalInt(root, "offhandDebuffMask", defaultMask, BossDebuffCatalog.NormalizeTargetMask);
            int multiPartMode = ReadOptionalInt(root, "bossDebuffMultiPartMode", 0, v => v == 1 ? 1 : 0);
            bool trackMobs = ReadOptionalBoolean(root, "bossDebuffTrackRegularMobs", false);
            bool hoverDpsPreview = ReadOptionalBoolean(root, "hoverDpsPreviewEnabled", true);
            int collapsedSectionsMask = ReadOptionalInt(root, "collapsedSectionsMask", 0, WeaponStatsPreferences.ClampSectionMask);
            int bossRefPresetIndex = ReadOptionalInt(root, "bossRefPresetIndex", 0, WeaponStatsPreferences.ClampBossRefPresetIndex);
            bool bossRefHudEnabled = ReadOptionalBoolean(root, "bossRefHudEnabled", false);
            bool bossRefHudCollapsed = ReadOptionalBoolean(root, "bossRefHudCollapsed", false);
            int bossRefFtwMode = ReadOptionalInt(root, "bossRefFtwMode", 0, WeaponStatsPreferences.ClampBossRefFtwMode);
            bool spawnZoneEnabled = ReadOptionalBoolean(root, "spawnZoneEnabled", false);
            int spawnZoneLayerMask = ReadOptionalInt(root, "spawnZoneLayerMask", WeaponStatsPreferences.DefaultSpawnZoneLayerMask, WeaponStatsPreferences.ClampSpawnZoneLayerMask);
            bool playerMicroBarsEnabled = ReadOptionalBoolean(root, "playerMicroBarsEnabled", false);
            bool farmStatsEnabled = ReadOptionalBoolean(root, "farmStatsEnabled", false);
            bool bossTacticalHudEnabled = ReadOptionalBoolean(root, "bossTacticalHudEnabled", true);
            bool bossDebuffFollowBossHead = ReadOptionalBoolean(root, "bossDebuffFollowBossHead", false);
            int bossDebuffScalePercent = ReadOptionalInt(root, "bossDebuffScalePercent", WeaponStatsPreferences.DefaultBossDebuffScalePercent, WeaponStatsPreferences.ClampBossDebuffScalePercent);
            int bossDebuffOpacityPercent = ReadOptionalInt(root, "bossDebuffOpacityPercent", WeaponStatsPreferences.DefaultBossDebuffOpacityPercent, WeaponStatsPreferences.ClampBossDebuffOpacityPercent);
            bool bossDebuffShowFrame = ReadOptionalBoolean(root, "bossDebuffShowFrame", true);
            bool hoikOverlayEnabled = ReadOptionalBoolean(root, "hoikOverlayEnabled", true);
            int hoikOverlayOpacityPercent = ReadOptionalInt(root, "hoikOverlayOpacityPercent", WeaponStatsPreferences.DefaultHoikOverlayOpacityPercent, WeaponStatsPreferences.ClampHoikOverlayOpacityPercent);
            string uiThemeId = ReadOptionalNormalizedString(root, "uiThemeId", WeaponStatsPreferences.DefaultUiThemeId, WeaponStatsPreferences.NormalizeUiThemeId);
            bool chestSearchEnabled = ReadOptionalBoolean(root, "chestSearchEnabled", true);
            int chestSearchScalePercent = ReadOptionalInt(root, "chestSearchScalePercent", WeaponStatsPreferences.DefaultChestSearchScalePercent, WeaponStatsPreferences.ClampChestSearchScalePercent);
            bool partyStatusEnabled = ReadOptionalBoolean(root, "partyStatusEnabled", true);
            bool partyStatusTeamOnly = ReadOptionalBoolean(root, "partyStatusTeamOnly", false);
            bool partyStatusBossOnly = ReadOptionalBoolean(root, "partyStatusBossOnly", false);
            int partyStatusScalePercent = ReadOptionalInt(root, "partyStatusScalePercent", WeaponStatsPreferences.DefaultPartyStatusScalePercent, WeaponStatsPreferences.ClampPartyStatusScalePercent);
            bool rareDropRadarEnabled = ReadOptionalBoolean(root, "rareDropRadarEnabled", true);
            bool travelingMerchantHudEnabled = ReadOptionalBoolean(root, "travelingMerchantHudEnabled", true);
            bool mapWorldHintsEnabled = ReadOptionalBoolean(root, "mapWorldHintsEnabled", true);
            int whipSwitchMode = ReadOptionalInt(root, "whipSwitchMode", WeaponStatsPreferences.WhipModeSmartTag, WeaponStatsPreferences.NormalizeWhipSwitchMode);
            bool whipSmartUseCustomList = ReadOptionalBoolean(root, "whipSmartUseCustomList", false);
            int whipSmartRefreshFrames = ReadOptionalInt(root, "whipSmartRefreshFrames", WeaponStatsPreferences.DefaultWhipRefreshFrames, WeaponStatsPreferences.ClampWhipRefreshFrames);
            bool whipSmartSingleSlotSpeedBuff = ReadOptionalBoolean(root, "whipSmartSingleSlotSpeedBuff", true);
            int whipSmartRetryCooldownFrames = ReadOptionalInt(root, "whipSmartRetryCooldownFrames", WeaponStatsPreferences.DefaultWhipRetryCooldownFrames, WeaponStatsPreferences.ClampWhipRetryCooldownFrames);
            bool whipSmartSkipSpeedWhipWhileBuffActive = ReadOptionalBoolean(root, "whipSmartSkipSpeedWhipWhileBuffActive", true);
            bool craftTreeEnabled = ReadOptionalBoolean(root, "craftTreeEnabled", false);
            int craftTreeTargetItemId = ReadOptionalInt(root, "craftTreeTargetItemId", CraftTreePlanner.DefaultPresetItemId, CraftTreePlanner.NormalizeTargetItemId);
            string craftTreePinnedIds = ReadOptionalNormalizedString(root, "craftTreePinnedIds", string.Empty, CraftPinListCodec.Normalize);
            bool npcDiscountHudEnabled = ReadOptionalBoolean(root, "npcDiscountHudEnabled", true);
            bool worldTimingCapsuleEnabled = ReadOptionalBoolean(root, "worldTimingCapsuleEnabled", false);
            bool worldTimingCapsuleLocked = ReadOptionalBoolean(root, "worldTimingCapsuleLocked", false);
            bool travelingMerchantLocked = ReadOptionalBoolean(root, "travelingMerchantLocked", false);
            bool partyStatusLocked = ReadOptionalBoolean(root, "partyStatusLocked", false);
            return new WeaponStatsPreferences(
                enabled, collapsed, sourcesExpanded, showSummon, scaleX, scaleY,
                whipEnabled, whipHits, whipCycle, whipReturnToFirst,
                bossDebuffEnabled, offhandSlot, offhandBuffId, offhandAutoRefresh, offhandThreshold, trackWhipTags, offhandMask, multiPartMode, trackMobs, hoverDpsPreview, collapsedSectionsMask, bossRefPresetIndex, bossRefHudEnabled, bossRefHudCollapsed, bossRefFtwMode, spawnZoneEnabled, spawnZoneLayerMask, playerMicroBarsEnabled, farmStatsEnabled, bossTacticalHudEnabled, bossDebuffFollowBossHead, bossDebuffScalePercent, bossDebuffOpacityPercent, bossDebuffShowFrame, hoikOverlayEnabled, craftTreeEnabled, craftTreeTargetItemId, craftTreePinnedIds, hoikOverlayOpacityPercent, uiThemeId, chestSearchEnabled, chestSearchScalePercent, partyStatusEnabled, partyStatusTeamOnly, partyStatusBossOnly, partyStatusScalePercent, rareDropRadarEnabled, travelingMerchantHudEnabled, mapWorldHintsEnabled, whipSwitchMode, whipSmartUseCustomList, whipSmartRefreshFrames, whipSmartSingleSlotSpeedBuff, whipSmartRetryCooldownFrames, whipSmartSkipSpeedWhipWhileBuffActive, npcDiscountHudEnabled, worldTimingCapsuleEnabled, worldTimingCapsuleLocked, travelingMerchantLocked, partyStatusLocked);
        }

        public byte[] Encode(WeaponStatsPreferences value)
        {
            WeaponStatsPreferences current = value ?? WeaponStatsPreferences.Default;
            string cycleEscaped = EscapeJsonString(current.WhipCycle ?? string.Empty);
            string json = "{" +
                "\"format\":\"" + Identity + "\"," +
                "\"version\":1," +
                "\"enabled\":" + BoolJson(current.Enabled) + "," +
                "\"collapsed\":" + BoolJson(current.Collapsed) + "," +
                "\"sourcesExpanded\":" + BoolJson(current.SourcesExpanded) + "," +
                "\"showSummonSection\":" + BoolJson(current.ShowSummonSection) + "," +
                "\"uiScaleXPercent\":" + current.UiScaleXPercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"uiScaleYPercent\":" + current.UiScaleYPercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"whipSwitchEnabled\":" + BoolJson(current.WhipSwitchEnabled) + "," +
                "\"whipSwitchEveryHits\":" + current.WhipSwitchEveryHits.ToString(CultureInfo.InvariantCulture) + "," +
                "\"whipCycle\":\"" + cycleEscaped + "\"," +
                "\"whipReturnToFirst\":" + BoolJson(current.WhipReturnToFirst) + "," +
                "\"bossDebuffEnabled\":" + BoolJson(current.BossDebuffEnabled) + "," +
                "\"offhandDebuffSlot\":" + current.OffhandDebuffSlot.ToString(CultureInfo.InvariantCulture) + "," +
                "\"offhandDebuffBuffId\":" + current.OffhandDebuffBuffId.ToString(CultureInfo.InvariantCulture) + "," +
                "\"offhandAutoRefresh\":" + BoolJson(current.OffhandAutoRefresh) + "," +
                "\"offhandThresholdSeconds\":" + current.OffhandThresholdSeconds.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossDebuffTrackWhipTags\":" + BoolJson(current.BossDebuffTrackWhipTags) + "," +
                "\"offhandDebuffMask\":" + current.OffhandDebuffMask.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossDebuffMultiPartMode\":" + current.BossDebuffMultiPartMode.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossDebuffTrackRegularMobs\":" + BoolJson(current.BossDebuffTrackRegularMobs) + "," +
                "\"hoverDpsPreviewEnabled\":" + BoolJson(current.HoverDpsPreviewEnabled) + "," +
                "\"collapsedSectionsMask\":" + current.CollapsedSectionsMask.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossRefPresetIndex\":" + current.BossRefPresetIndex.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossRefHudEnabled\":" + BoolJson(current.BossRefHudEnabled) + "," +
                "\"bossRefHudCollapsed\":" + BoolJson(current.BossRefHudCollapsed) + "," +
                "\"bossRefFtwMode\":" + current.BossRefFtwMode.ToString(CultureInfo.InvariantCulture) + "," +
                "\"spawnZoneEnabled\":" + BoolJson(current.SpawnZoneEnabled) + "," +
                "\"spawnZoneLayerMask\":" + current.SpawnZoneLayerMask.ToString(CultureInfo.InvariantCulture) + "," +
                "\"playerMicroBarsEnabled\":" + BoolJson(current.PlayerMicroBarsEnabled) + "," +
                "\"farmStatsEnabled\":" + BoolJson(current.FarmStatsEnabled) + "," +
                "\"bossTacticalHudEnabled\":" + BoolJson(current.BossTacticalHudEnabled) + "," +
                "\"bossDebuffFollowBossHead\":" + BoolJson(current.BossDebuffFollowBossHead) + "," +
                "\"bossDebuffScalePercent\":" + current.BossDebuffScalePercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossDebuffOpacityPercent\":" + current.BossDebuffOpacityPercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"bossDebuffShowFrame\":" + BoolJson(current.BossDebuffShowFrame) + "," +
                "\"hoikOverlayEnabled\":" + BoolJson(current.HoikOverlayEnabled) + "," +
                "\"hoikOverlayOpacityPercent\":" + current.HoikOverlayOpacityPercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"uiThemeId\":\"" + EscapeJsonString(current.UiThemeId ?? WeaponStatsPreferences.DefaultUiThemeId) + "\"," +
                "\"chestSearchEnabled\":" + BoolJson(current.ChestSearchEnabled) + "," +
                "\"chestSearchScalePercent\":" + current.ChestSearchScalePercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"partyStatusEnabled\":" + BoolJson(current.PartyStatusEnabled) + "," +
                "\"partyStatusTeamOnly\":" + BoolJson(current.PartyStatusTeamOnly) + "," +
                "\"partyStatusBossOnly\":" + BoolJson(current.PartyStatusBossOnly) + "," +
                "\"partyStatusScalePercent\":" + current.PartyStatusScalePercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"rareDropRadarEnabled\":" + BoolJson(current.RareDropRadarEnabled) + "," +
                "\"travelingMerchantHudEnabled\":" + BoolJson(current.TravelingMerchantHudEnabled) + "," +
                "\"mapWorldHintsEnabled\":" + BoolJson(current.MapWorldHintsEnabled) + "," +
                "\"whipSwitchMode\":" + current.WhipSwitchMode.ToString(CultureInfo.InvariantCulture) + "," +
                "\"whipSmartUseCustomList\":" + BoolJson(current.WhipSmartUseCustomList) + "," +
                "\"whipSmartRefreshFrames\":" + current.WhipSmartRefreshFrames.ToString(CultureInfo.InvariantCulture) + "," +
                "\"whipSmartSingleSlotSpeedBuff\":" + BoolJson(current.WhipSmartSingleSlotSpeedBuff) + "," +
                "\"whipSmartRetryCooldownFrames\":" + current.WhipSmartRetryCooldownFrames.ToString(CultureInfo.InvariantCulture) + "," +
                "\"whipSmartSkipSpeedWhipWhileBuffActive\":" + BoolJson(current.WhipSmartSkipSpeedWhipWhileBuffActive) + "," +
                "\"craftTreeEnabled\":" + BoolJson(current.CraftTreeEnabled) + "," +
                "\"craftTreeTargetItemId\":" + current.CraftTreeTargetItemId.ToString(CultureInfo.InvariantCulture) + "," +
                "\"craftTreePinnedIds\":\"" + EscapeJsonString(current.CraftTreePinnedIds ?? string.Empty) + "\"," +
                "\"npcDiscountHudEnabled\":" + BoolJson(current.NpcDiscountHudEnabled) + "," +
                "\"worldTimingCapsuleEnabled\":" + BoolJson(current.WorldTimingCapsuleEnabled) + "," +
                "\"worldTimingCapsuleLocked\":" + BoolJson(current.WorldTimingCapsuleLocked) + "," +
                "\"travelingMerchantLocked\":" + BoolJson(current.TravelingMerchantLocked) + "," +
                "\"partyStatusLocked\":" + BoolJson(current.PartyStatusLocked) +
                "}\n";
            return new UTF8Encoding(false, true).GetBytes(json);
        }

        private static string EscapeJsonString(string text)
        {
            return text.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string ReadOptionalString(XElement root, string name, string fallback)
        {
            return ReadOptionalNormalizedString(root, name, fallback, WhipCycleCodec.Normalize);
        }

        private static string ReadOptionalNormalizedString(XElement root, string name, string fallback, Func<string, string> normalize)
        {
            XElement node = root.Element(name);
            if (node == null) return fallback;
            if ((string)node.Attribute("type") != "string") throw PreferenceJson.Invalid();
            string raw = node.Value ?? string.Empty;
            return normalize != null ? normalize(raw) : raw;
        }

        private static int ReadOptionalInt(XElement root, string name, int fallback, Func<int, int> clamp)
        {
            XElement node = root.Element(name);
            if (node == null) return fallback;
            if ((string)node.Attribute("type") != "number") throw PreferenceJson.Invalid();
            return clamp(PreferenceJson.Integer(node));
        }

        private static bool ReadOptionalBoolean(XElement root, string name, bool fallback)
        {
            XElement node = root.Element(name);
            if (node == null) return fallback;
            if ((string)node.Attribute("type") != "boolean") throw PreferenceJson.Invalid();
            if (node.Value != "true" && node.Value != "false") throw PreferenceJson.Invalid();
            return node.Value == "true";
        }

        private static bool ReadBoolean(XElement root, string name)
        {
            XElement node = PreferenceJson.Required(root, name, "boolean");
            if (node.Value != "true" && node.Value != "false") throw PreferenceJson.Invalid();
            return node.Value == "true";
        }

        private static string BoolJson(bool value)
        {
            return value ? "true" : "false";
        }
    }
}
