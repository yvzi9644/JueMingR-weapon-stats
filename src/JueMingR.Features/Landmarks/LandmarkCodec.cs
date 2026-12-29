using System;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Landmarks
{
    public sealed class LandmarkPreferenceCodec : IPreferenceCodec<int>
    {
        public const int Enabled = 16, Default = 15;
        public int Decode(byte[] bytes)
        {
            var root = PreferenceJson.Read(bytes, "JueMingR.Landmarks", "format", "version", "switches");
            int switches = PreferenceJson.Integer(PreferenceJson.Required(root, "switches", "number"));
            if (switches < 0 || switches > 31) throw PreferenceJson.Invalid();
            return switches;
        }
        public byte[] Encode(int value)
        {
            return Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.Landmarks\",\"version\":1,\"switches\":" +
                value.ToString(CultureInfo.InvariantCulture) + "}");
        }
    }

    public sealed class LandmarkRecord
    {
        public readonly LandmarkBox[] Terrain, Pillars;
        public readonly int Active;
        public readonly long Length, Signature;

        public LandmarkRecord(LandmarkBox[] terrain, LandmarkBox[] pillars, int active, long length, long signature)
        { Terrain = terrain; Pillars = pillars; Active = active; Length = length; Signature = signature; }
    }

    public sealed class LandmarkCodec
    {
        private readonly Guid world;
        private readonly int width, height;
        public LandmarkCodec(Guid world, int width, int height)
        { this.world = world; this.width = width; this.height = height; }

        private static int Int(XElement root, string key)
        { return PreferenceJson.Integer(PreferenceJson.Required(root, key, "number")); }
        private static long PositiveOrZero(XElement root, string key)
        {
            long value;
            if (!long.TryParse(PreferenceJson.Required(root, key, "number").Value, NumberStyles.None, CultureInfo.InvariantCulture, out value))
                throw PreferenceJson.Invalid();
            return value;
        }
        private LandmarkBox[] Boxes(XElement root, string key, bool pillars, out int mask)
        {
            mask = 0;
            var boxes = new System.Collections.Generic.List<LandmarkBox>();
            foreach (var item in PreferenceJson.Required(root, key, "array").Elements())
            {
                if ((string)item.Attribute("type") != "object" || boxes.Count >= (pillars ? 4 : 128)) throw PreferenceJson.Invalid();
                PreferenceJson.ExactFields(item, "kind", "left", "top", "right", "bottom", "npc");
                int kind = Int(item, "kind"), npc = Int(item, "npc");
                int l = Int(item, "left"), t = Int(item, "top"), r = Int(item, "right"), b = Int(item, "bottom");
                if (l < 0 || t < 0 || r < l || r >= width || b < t || b >= height) throw PreferenceJson.Invalid();
                if (pillars)
                {
                    int slot = PillarHistory.Slot(npc);
                    if (kind != (int)LandmarkKind.Pillar || slot < 0 || (mask & 1 << slot) != 0 || r - l > 18 || b - t > 28)
                        throw PreferenceJson.Invalid();
                    mask |= 1 << slot;
                }
                else if (kind < 0 || kind >= (int)LandmarkKind.Pillar || npc != 0) throw PreferenceJson.Invalid();
                boxes.Add(new LandmarkBox((LandmarkKind)kind, l, t, r, b, npc));
            }
            return boxes.ToArray();
        }
        public LandmarkRecord Decode(byte[] bytes)
        {
            var root = PreferenceJson.Read(bytes, "JueMingR.WorldLandmarks", "format", "version", "world", "width", "height",
                "length", "signature", "terrain", "pillars", "active");
            if (world == Guid.Empty || PreferenceJson.Required(root, "world", "string").Value != world.ToString("N") ||
                Int(root, "width") != width || Int(root, "height") != height) throw PreferenceJson.Invalid();
            int mask, active = Int(root, "active");
            var terrain = Boxes(root, "terrain", false, out mask);
            var pillars = Boxes(root, "pillars", true, out mask);
            if ((active & ~mask) != 0) throw PreferenceJson.Invalid();
            return new LandmarkRecord(terrain, pillars, active, PositiveOrZero(root, "length"), PositiveOrZero(root, "signature"));
        }
        private static void Append(StringBuilder text, LandmarkBox[] boxes)
        {
            for (int i = 0; i < boxes.Length; i++)
            {
                var box = boxes[i];
                if (box.Estimated) throw PreferenceJson.Invalid();
                if (i != 0) text.Append(',');
                text.AppendFormat(CultureInfo.InvariantCulture,
                    "{{\"kind\":{0},\"left\":{1},\"top\":{2},\"right\":{3},\"bottom\":{4},\"npc\":{5}}}",
                    (int)box.Kind, box.Left, box.Top, box.Right, box.Bottom, box.NpcType);
            }
        }
        public byte[] Encode(LandmarkRecord record)
        {
            var text = new StringBuilder();
            text.AppendFormat(CultureInfo.InvariantCulture,
                "{{\"format\":\"JueMingR.WorldLandmarks\",\"version\":1,\"world\":\"{0:N}\",\"width\":{1},\"height\":{2},\"length\":{3},\"signature\":{4},\"active\":{5},\"terrain\":[",
                world, width, height, record.Length, record.Signature, record.Active);
            Append(text, record.Terrain);
            text.Append("],\"pillars\":[");
            Append(text, record.Pillars);
            byte[] bytes = Encoding.UTF8.GetBytes(text.Append("]}").ToString());
            Decode(bytes);
            return bytes;
        }
    }
}
