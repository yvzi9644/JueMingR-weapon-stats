using System.Text;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Instruments
{
    // Only the display switch persists. Notes, held items and playback
    // position belong to neither this schema nor the installation preference.
    public sealed class InstrumentGuidePreference : IPreferenceCodec<bool>
    {
        private const string Format = "JueMingR.InstrumentGuide";

        public bool Decode(byte[] contents)
        {
            var root = PreferenceJson.Read(contents, Format, "format", "version", "enabled");
            var value = PreferenceJson.Required(root, "enabled", "boolean").Value;
            if (value != "true" && value != "false") throw PreferenceJson.Invalid();
            return value == "true";
        }

        public byte[] Encode(bool value)
        {
            return Encoding.UTF8.GetBytes("{\"format\":\"" + Format + "\",\"version\":1,\"enabled\":" +
                (value ? "true" : "false") + "}\n");
        }
    }
}
