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

        public static readonly WeaponStatsPreferences Default =
            new WeaponStatsPreferences(false, false, true, true, DefaultScalePercent, DefaultScalePercent, false, DefaultWhipSwitchHits, string.Empty, true);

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
            bool whipReturnToFirst = true)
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
        }

        public static int ClampScale(int value)
        {
            return value < MinScalePercent ? MinScalePercent : (value > MaxScalePercent ? MaxScalePercent : value);
        }

        public static int ClampWhipHits(int value)
        {
            return value < MinWhipSwitchHits ? MinWhipSwitchHits : (value > MaxWhipSwitchHits ? MaxWhipSwitchHits : value);
        }

        public WeaponStatsPreferences WithEnabled(bool value)
        {
            return new WeaponStatsPreferences(value, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithCollapsed(bool value)
        {
            return new WeaponStatsPreferences(Enabled, value, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithSourcesExpanded(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, value, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithShowSummonSection(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, value, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithUiScalePercent(int xPercent, int yPercent)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, ClampScale(xPercent), ClampScale(yPercent), WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithWhipSwitchEnabled(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, value, WhipSwitchEveryHits, WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithWhipSwitchEveryHits(int value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, ClampWhipHits(value), WhipCycle, WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithWhipCycle(string cycle)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycleCodec.Normalize(cycle), WhipReturnToFirst);
        }

        public WeaponStatsPreferences WithWhipReturnToFirst(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent, WhipSwitchEnabled, WhipSwitchEveryHits, WhipCycle, value);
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
                WhipReturnToFirst == other.WhipReturnToFirst;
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
            hash = (hash * 397) ^ UiScaleXPercent;
            hash = (hash * 397) ^ UiScaleYPercent;
            hash = (hash * 397) ^ WhipSwitchEveryHits;
            hash = (hash * 397) ^ (WhipCycle != null ? WhipCycle.GetHashCode() : 0);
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
            "whipReturnToFirst"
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
            return new WeaponStatsPreferences(enabled, collapsed, sourcesExpanded, showSummon, scaleX, scaleY, whipEnabled, whipHits, whipCycle, whipReturnToFirst);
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
                "\"whipReturnToFirst\":" + BoolJson(current.WhipReturnToFirst) +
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
