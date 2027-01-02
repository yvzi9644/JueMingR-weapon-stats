using System;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Movement
{
    public sealed class MovementPreferenceCodec : IPreferenceCodec<MovementOptions>
    {
        private static readonly string[] permissionNames = { "doubleJump", "rocketBoots", "carpet", "wings", "horseshoe", "umbrella", "grapple", "flyingMount", "djinnLegs", "safeMount", "teleportRod", "gravityGlobe", "cobweb" };
        public MovementOptions Decode(byte[] bytes)
        {
            var root = PreferenceJson.ReadOptionals(bytes, "JueMingR.Movement", new[] { "smartFallProtection", "grappleRange" },
                "format", "version", "simulatedJump", "continuousDash", "teleportCorrection", "dashMode");
            var mode = PreferenceJson.Required(root, "dashMode", "string");
            if (mode.HasElements || mode.Value != "hold" && mode.Value != "doubleTap") throw PreferenceJson.Invalid();
            var protection = new SmartFallProtectionOptions();
            if (root.Element("smartFallProtection") != null)
            {
                var node = PreferenceJson.Required(root, "smartFallProtection", "object");
                // The sole older shape has all twelve original permissions.
                // Missing cobweb enables the new default; missing any older
                // field, unknown fields and duplicate fields remain invalid.
                int length = node.Element("cobweb") == null ? permissionNames.Length - 1 : permissionNames.Length;
                var fields = new string[length + 1]; fields[0] = "enabled"; Array.Copy(permissionNames, 0, fields, 1, length);
                PreferenceJson.ExactFields(node, fields);
                protection = protection.WithEnabled(Boolean(node, "enabled"));
                for (int i = 0; i < length; i++) protection = protection.WithPermission(i, Boolean(node, permissionNames[i]));
            }
            // Earlier v1 files may omit the whole section. A partial or newer
            // section is protected together with all neighbouring preferences.
            GrappleRangeOptions range = null;
            if (root.Element("grappleRange") != null)
            {
                var node = PreferenceJson.Required(root, "grappleRange", "object");
                PreferenceJson.ExactFields(node, "enabled", "arcOnly", "emphasize", "opacity", "angle", "rgb");
                try
                {
                    range = new GrappleRangeOptions(Boolean(node, "enabled"), Boolean(node, "arcOnly"), Boolean(node, "emphasize"),
                        Number(node, "opacity"), Number(node, "angle"), Number(node, "rgb"));
                }
                catch (ArgumentOutOfRangeException) { throw PreferenceJson.Invalid(); }
            }
            return new MovementOptions(Boolean(root, "simulatedJump"), Boolean(root, "continuousDash"), Boolean(root, "teleportCorrection"), mode.Value == "hold" ? ContinuousDashMode.Hold : ContinuousDashMode.DoubleTap, protection, range);
        }
        private static int Number(XElement node, string name) => PreferenceJson.Integer(PreferenceJson.Required(node, name, "number"));
        private static bool Boolean(XElement root, string name)
        { var value = PreferenceJson.Required(root, name, "boolean"); if (value.HasElements || value.Value != "true" && value.Value != "false") throw PreferenceJson.Invalid(); return value.Value == "true"; }
        public byte[] Encode(MovementOptions value)
        {
            var text = new StringBuilder("{\"format\":\"JueMingR.Movement\",\"version\":1,\"simulatedJump\":").Append(Bool(value.SimulatedJumpEnabled))
                .Append(",\"continuousDash\":").Append(Bool(value.ContinuousDashEnabled)).Append(",\"teleportCorrection\":").Append(Bool(value.TeleportCorrectionEnabled))
                .Append(",\"dashMode\":\"").Append(value.DashMode == ContinuousDashMode.Hold ? "hold" : "doubleTap").Append("\",\"smartFallProtection\":{\"enabled\":").Append(Bool(value.SmartFallProtection.Enabled));
            for (int i = 0; i < permissionNames.Length; i++) text.Append(",\"").Append(permissionNames[i]).Append("\":").Append(Bool(value.SmartFallProtection.Allows(i)));
            var range = value.GrappleRange;
            text.Append("},\"grappleRange\":{\"enabled\":").Append(Bool(range.Enabled))
                .Append(",\"arcOnly\":").Append(Bool(range.ArcOnly)).Append(",\"emphasize\":").Append(Bool(range.Emphasize))
                .Append(",\"opacity\":").Append(range.Opacity.ToString(CultureInfo.InvariantCulture))
                .Append(",\"angle\":").Append(range.Angle.ToString(CultureInfo.InvariantCulture))
                .Append(",\"rgb\":").Append(range.Rgb.ToString(CultureInfo.InvariantCulture));
            return new UTF8Encoding(false, true).GetBytes(text.Append("}}\n").ToString());
        }
        private static string Bool(bool value) { return value ? "true" : "false"; }
    }
}
