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

        public WhipCycleStep(int slot, int hits)
        {
            Slot = slot < MinSlot ? MinSlot : (slot > MaxSlot ? MaxSlot : slot);
            Hits = hits < MinHits ? MinHits : (hits > MaxHits ? MaxHits : hits);
        }

        public bool Equals(WhipCycleStep other)
        {
            return Slot == other.Slot && Hits == other.Hits;
        }

        public override bool Equals(object obj)
        {
            return obj is WhipCycleStep && Equals((WhipCycleStep)obj);
        }

        public override int GetHashCode()
        {
            return (Slot * 397) ^ Hits;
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
                int sep = token.IndexOf(':');
                if (sep <= 0 || sep >= token.Length - 1) continue;
                int slot;
                int hits;
                if (!int.TryParse(token.Substring(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)) continue;
                if (!int.TryParse(token.Substring(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out hits)) continue;
                if (slot < WhipCycleStep.MinSlot || slot > WhipCycleStep.MaxSlot) continue;
                steps.Add(new WhipCycleStep(slot, hits));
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
                WhipCycleStep s = new WhipCycleStep(steps[i].Slot, steps[i].Hits);
                sb.Append(s.Slot.ToString(CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(s.Hits.ToString(CultureInfo.InvariantCulture));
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
            bool bossDebuffTrackRegularMobs = false)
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
            return new WeaponStatsPreferences(value, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithCollapsed(bool value)
        {
            return new WeaponStatsPreferences(Enabled, value, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithSourcesExpanded(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, value, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithShowSummonSection(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, value, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithUiScalePercent(int xPercent, int yPercent)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, ClampScale(xPercent), ClampScale(yPercent), WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithWhipSwitchEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, value, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithWhipSwitchEveryHits(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, ClampWhipHits(value), WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithWhipCycle(string cycle)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycleCodec.Normalize(cycle), WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithWhipReturnToFirst(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, value, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithBossDebuffEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, value, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithOffhandDebuffSlot(int slot)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, ClampOffhandSlot(slot), OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithOffhandDebuffBuffId(int buffId)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, BossDebuffCatalog.NormalizeTargetBuffId(buffId), OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithOffhandDebuffMask(int mask)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, BossDebuffCatalog.NormalizeTargetMask(mask), BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithOffhandAutoRefresh(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, value, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithOffhandThresholdSeconds(int seconds)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, ClampOffhandThresholdSeconds(seconds), BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithBossDebuffTrackWhipTags(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, value, OffhandDebuffMask, BossDebuffMultiPartMode, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithBossDebuffMultiPartMode(int mode)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, mode == 1 ? 1 : 0, BossDebuffTrackRegularMobs);
        }

        public WeaponStatsPreferences WithBossDebuffTrackRegularMobs(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst, BossDebuffEnabled, OffhandDebuffSlot, OffhandDebuffBuffId, OffhandAutoRefresh, OffhandThresholdSeconds, BossDebuffTrackWhipTags, OffhandDebuffMask, BossDebuffMultiPartMode, value);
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
                BossDebuffTrackRegularMobs == other.BossDebuffTrackRegularMobs;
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
            hash = (hash * 397) ^ BossDebuffMultiPartMode;
            hash = (hash * 397) ^ UiScaleXPercent;
            hash = (hash * 397) ^ UiScaleYPercent;
            hash = (hash * 397) ^ WhipSwitchEveryHits;
            hash = (hash * 397) ^ (WhipCycle != null ? WhipCycle.GetHashCode() : 0);
            hash = (hash * 397) ^ OffhandDebuffSlot;
            hash = (hash * 397) ^ OffhandDebuffBuffId;
            hash = (hash * 397) ^ OffhandThresholdSeconds;
            hash = (hash * 397) ^ OffhandDebuffMask;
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
            "bossDebuffTrackRegularMobs" 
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
            return new WeaponStatsPreferences(
                enabled, collapsed, sourcesExpanded, showSummon, scaleX, scaleY,
                whipEnabled, whipHits, whipCycle, whipReturnToFirst,
                bossDebuffEnabled, offhandSlot, offhandBuffId, offhandAutoRefresh, offhandThreshold, trackWhipTags, offhandMask, multiPartMode, trackMobs);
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
                "\"bossDebuffTrackRegularMobs\":" + BoolJson(current.BossDebuffTrackRegularMobs) +
                "}\n";
            return new UTF8Encoding(false, true).GetBytes(json);
        }

        private static string EscapeJsonString(string text)
        {
            return text.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string ReadOptionalString(XElement root, string name, string fallback)
        {
            XElement node = root.Element(name);
            if (node == null) return fallback;
            if ((string)node.Attribute("type") != "string") throw PreferenceJson.Invalid();
            return WhipCycleCodec.Normalize(node.Value ?? string.Empty);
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
