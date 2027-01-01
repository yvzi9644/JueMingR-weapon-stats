using System.Globalization;
using System.Text;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Blueprint
{
    public sealed class BlueprintPreferenceCodec : IPreferenceCodec<BlueprintPreferences>
    {
        public BlueprintPreferences Decode(byte[] contents)
        {
            // These additive v1 preferences may be absent independently. Reading
            // old bytes never requests a save; unknown fields/versions stay protected.
            var root = PreferenceJson.ReadOptionals(contents, "JueMingR.Blueprint",
                new[] { "autoBuild", "sameTypeReplacement", "replacementCategories", "autoDemolish", "removeConflicts" }, "format", "version", "gelToolbar");
            string value = PreferenceJson.Required(root, "gelToolbar", "boolean").Value;
            if (value != "true" && value != "false") throw PreferenceJson.Invalid();
            bool Enabled(string name)
            {
                if (root.Element(name) == null) return false;
                string flag = PreferenceJson.Required(root, name, "boolean").Value;
                if (flag != "true" && flag != "false") throw PreferenceJson.Invalid();
                return flag == "true";
            }
            int categories = BlueprintPreferences.AllReplacementCategories;
            if (root.Element("replacementCategories") != null)
            {
                categories = PreferenceJson.Integer(PreferenceJson.Required(root, "replacementCategories", "number"));
                if (categories < 0 || categories > BlueprintPreferences.AllReplacementCategories) throw PreferenceJson.Invalid();
            }
            return new BlueprintPreferences(value == "true", Enabled("autoBuild"), Enabled("sameTypeReplacement"), categories,
                Enabled("autoDemolish"), Enabled("removeConflicts"));
        }
        public byte[] Encode(BlueprintPreferences value)
        { return new UTF8Encoding(false, true).GetBytes("{\"format\":\"JueMingR.Blueprint\",\"version\":1,\"gelToolbar\":" + (value.GelToolbar ? "true" : "false") +
            ",\"autoBuild\":" + (value.AutoBuild ? "true" : "false") + ",\"sameTypeReplacement\":" + (value.SameTypeReplacement ? "true" : "false") +
            ",\"replacementCategories\":" + value.ReplacementCategories.ToString(CultureInfo.InvariantCulture) +
            ",\"autoDemolish\":" + (value.AutoDemolish ? "true" : "false") + ",\"removeConflicts\":" + (value.RemoveConflicts ? "true" : "false") + "}\n"); }
    }
}
