using System;
using System.Text;
using System.Xml.Linq;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.WeaponStats
{
    public sealed class WeaponStatsPreferences : IEquatable<WeaponStatsPreferences>
    {
        public static readonly WeaponStatsPreferences Default = new WeaponStatsPreferences(false, false, true, true);

        public readonly bool Enabled;
        public readonly bool Collapsed;
        public readonly bool SourcesExpanded;
        public readonly bool ShowSummonSection;

        public WeaponStatsPreferences(bool enabled, bool collapsed, bool sourcesExpanded, bool showSummonSection)
        {
            Enabled = enabled;
            Collapsed = collapsed;
            SourcesExpanded = sourcesExpanded;
            ShowSummonSection = showSummonSection;
        }

        public WeaponStatsPreferences WithEnabled(bool value)
        {
            return new WeaponStatsPreferences(value, Collapsed, SourcesExpanded, ShowSummonSection);
        }

        public WeaponStatsPreferences WithCollapsed(bool value)
        {
            return new WeaponStatsPreferences(Enabled, value, SourcesExpanded, ShowSummonSection);
        }

        public WeaponStatsPreferences WithSourcesExpanded(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, value, ShowSummonSection);
        }

        public WeaponStatsPreferences WithShowSummonSection(bool value)
        {
            return new WeaponStatsPreferences(Enabled, Collapsed, SourcesExpanded, value);
        }

        public bool Equals(WeaponStatsPreferences other)
        {
            return other != null &&
                Enabled == other.Enabled &&
                Collapsed == other.Collapsed &&
                SourcesExpanded == other.SourcesExpanded &&
                ShowSummonSection == other.ShowSummonSection;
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
            return hash;
        }
    }

    public sealed class WeaponStatsPreferenceCodec : IPreferenceCodec<WeaponStatsPreferences>
    {
        private const string Identity = "JueMingR.WeaponStats";

        public WeaponStatsPreferences Decode(byte[] contents)
        {
            XElement root = PreferenceJson.Read(
                contents,
                Identity,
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
            return new WeaponStatsPreferences(enabled, collapsed, sourcesExpanded, showSummon);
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
                "\"showSummonSection\":" + BoolJson(current.ShowSummonSection) +
                "}\n";
            return new UTF8Encoding(false, true).GetBytes(json);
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
