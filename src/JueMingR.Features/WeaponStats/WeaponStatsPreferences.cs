using System;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.WeaponStats
{
    public sealed class WeaponStatsPreferences : IEquatable<WeaponStatsPreferences>
    {
        public const int MinScalePercent = 50;
        public const int MaxScalePercent = 200;
        public const int DefaultScalePercent = 100;

        public static readonly WeaponStatsPreferences Default =
            new WeaponStatsPreferences(false, false, true, true, DefaultScalePercent, DefaultScalePercent);

        public readonly bool Enabled;
        public readonly bool Collapsed;
        public readonly bool SourcesExpanded;
        public readonly bool ShowSummonSection;
        public readonly int UiScaleXPercent;
        public readonly int UiScaleYPercent;

        public WeaponStatsPreferences(
            bool enabled,
            bool collapsed,
            bool sourcesExpanded,
            bool showSummonSection,
            int uiScaleXPercent = DefaultScalePercent,
            int uiScaleYPercent = DefaultScalePercent)
        {
            Enabled = enabled;
            Collapsed = collapsed;
            SourcesExpanded = sourcesExpanded;
            ShowSummonSection = showSummonSection;
            UiScaleXPercent = ClampScale(uiScaleXPercent);
            UiScaleYPercent = ClampScale(uiScaleYPercent);
        }

        public static int ClampScale(int value)
        {
            return value < MinScalePercent ? MinScalePercent : (value > MaxScalePercent ? MaxScalePercent : value);
        }

        public WeaponStatsPreferences WithEnabled(bool value)
        {
            return new WeaponStatsPreferences(value, Collapsed, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent);
        }

        public WeaponStatsPreferences WithCollapsed(bool value)
        {
            return new WeaponStatsPreferences(Enabled, value, SourcesExpanded, ShowSummonSection, UiScaleXPercent, UiScaleYPercent);
        }

        public WeaponStatsPreferences WithSourcesExpanded(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, value, ShowSummonSection, UiScaleXPercent, UiScaleYPercent);
        }

        public WeaponStatsPreferences WithShowSummonSection(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, value, UiScaleXPercent, UiScaleYPercent);
        }

        public WeaponStatsPreferences WithUiScalePercent(int xPercent, int yPercent)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, ShowSummonSection, ClampScale(xPercent), ClampScale(yPercent));
        }

        public bool Equals(WeaponStatsPreferences other)
        {
            return other != null &&
                Enabled == other.Enabled &&
                Collapsed == other.Collapsed &&
                SourcesExpanded == other.SourcesExpanded &&
                ShowSummonSection == other.ShowSummonSection &&
                UiScaleXPercent == other.UiScaleXPercent &&
                UiScaleYPercent == other.UiScaleYPercent;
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
            hash = (hash * 397) ^ UiScaleXPercent;
            hash = (hash * 397) ^ UiScaleYPercent;
            return hash;
        }
    }

    public sealed class WeaponStatsPreferenceCodec : IPreferenceCodec<WeaponStatsPreferences>
    {
        private const string Identity = "JueMingR.WeaponStats";
        private static readonly string[] OptionalFields = { "uiScalePercent", "uiScaleXPercent", "uiScaleYPercent" };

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

            int scaleX = ReadOptionalScale(root, "uiScaleXPercent", legacyScale);
            int scaleY = ReadOptionalScale(root, "uiScaleYPercent", legacyScale);
            return new WeaponStatsPreferences(enabled, collapsed, sourcesExpanded, showSummon, scaleX, scaleY);
        }

        public byte[] Encode(WeaponStatsPreferences value)
        {
            WeaponStatsPreferences current = value ?? WeaponStatsPreferences.Default;
            string json = "{" +
                "\"format\":\"" + Identity + "\"," +
                "\"version\":1," +
                "\"enabled\":" + BoolJson(current.Enabled) + "," +
                "\"collapsed\":" + BoolJson(current.Collapsed) + "," +
                "\"sourcesExpanded\":" + BoolJson(current.SourcesExpanded) + "," +
                "\"showSummonSection\":" + BoolJson(current.ShowSummonSection) + "," +
                "\"uiScaleXPercent\":" + current.UiScaleXPercent.ToString(CultureInfo.InvariantCulture) + "," +
                "\"uiScaleYPercent\":" + current.UiScaleYPercent.ToString(CultureInfo.InvariantCulture) +
                "}\n";
            return new UTF8Encoding(false, true).GetBytes(json);
        }

        private static int ReadOptionalScale(XElement root, string name, int fallback)
        {
            XElement node = root.Element(name);
            if (node == null) return fallback;
            if ((string)node.Attribute("type") != "number") throw PreferenceJson.Invalid();
            return WeaponStatsPreferences.ClampScale(PreferenceJson.Integer(node));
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
