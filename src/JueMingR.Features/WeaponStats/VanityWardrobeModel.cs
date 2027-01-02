using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace JueMingR.Features.WeaponStats
{
    public enum VanitySlotKind : byte
    {
        Head = 0,
        Body = 1,
        Legs = 2,
        Wings = 3,
        Back = 4,
        Face = 5,
        Acc1 = 6,
        Acc2 = 7
    }

    public static class VanityWardrobeModel
    {
        public const int SlotCount = 8;

        public static string SlotLabel(VanitySlotKind slot)
        {
            switch (slot)
            {
                case VanitySlotKind.Head: return "头饰";
                case VanitySlotKind.Body: return "上衣";
                case VanitySlotKind.Legs: return "下装";
                case VanitySlotKind.Wings: return "翅膀";
                case VanitySlotKind.Back: return "背饰";
                case VanitySlotKind.Face: return "面饰";
                case VanitySlotKind.Acc1: return "配饰1";
                case VanitySlotKind.Acc2: return "配饰2";
                default: return "槽位";
            }
        }
    }

    public sealed class VanityOutfitRecord
    {
        public string Name = string.Empty;
        public int[] ItemIds = new int[VanityWardrobeModel.SlotCount];
        public int[] DyeIds = new int[VanityWardrobeModel.SlotCount];
        public long SavedTicks;

        public VanityOutfitRecord Clone()
        {
            var copy = new VanityOutfitRecord
            {
                Name = Name ?? string.Empty,
                SavedTicks = SavedTicks,
                ItemIds = new int[VanityWardrobeModel.SlotCount],
                DyeIds = new int[VanityWardrobeModel.SlotCount]
            };
            if (ItemIds != null)
            {
                Array.Copy(ItemIds, copy.ItemIds, Math.Min(ItemIds.Length, copy.ItemIds.Length));
            }
            if (DyeIds != null)
            {
                Array.Copy(DyeIds, copy.DyeIds, Math.Min(DyeIds.Length, copy.DyeIds.Length));
            }
            return copy;
        }
    }

    // Minimal zero-dependency JSON codec for persisted vanity outfit wishlists.
    public static class VanityOutfitCodec
    {
        public static List<VanityOutfitRecord> LoadFromFile(string path)
        {
            var list = new List<VanityOutfitRecord>();
            if (string.IsNullOrEmpty(path)) return list;
            try
            {
                if (!File.Exists(path)) return list;
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return list;
                return ParseArray(json);
            }
            catch
            {
                return new List<VanityOutfitRecord>();
            }
        }

        public static void SaveToFile(string path, IReadOnlyList<VanityOutfitRecord> records)
        {
            if (string.IsNullOrEmpty(path)) return;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var sb = new StringBuilder(256 + (records != null ? records.Count : 0) * 160);
            sb.Append('[');
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    VanityOutfitRecord r = records[i];
                    if (r == null) continue;
                    sb.Append("{\"name\":\"");
                    AppendEscaped(sb, r.Name ?? string.Empty);
                    sb.Append("\",\"items\":[");
                    for (int s = 0; s < VanityWardrobeModel.SlotCount; s++)
                    {
                        if (s > 0) sb.Append(',');
                        int id = (r.ItemIds != null && s < r.ItemIds.Length) ? r.ItemIds[s] : 0;
                        sb.Append(id.ToString(CultureInfo.InvariantCulture));
                    }
                    sb.Append("],\"dyes\":[");
                    for (int s = 0; s < VanityWardrobeModel.SlotCount; s++)
                    {
                        if (s > 0) sb.Append(',');
                        int id = (r.DyeIds != null && s < r.DyeIds.Length) ? r.DyeIds[s] : 0;
                        sb.Append(id.ToString(CultureInfo.InvariantCulture));
                    }
                    sb.Append("],\"ticks\":");
                    sb.Append(r.SavedTicks.ToString(CultureInfo.InvariantCulture));
                    sb.Append('}');
                }
            }
            sb.Append(']');
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static List<VanityOutfitRecord> ParseArray(string json)
        {
            var result = new List<VanityOutfitRecord>();
            int pos = 0;
            SkipWs(json, ref pos);
            if (pos >= json.Length || json[pos] != '[') return result;
            pos++;

            while (pos < json.Length)
            {
                SkipWs(json, ref pos);
                if (pos >= json.Length || json[pos] == ']') break;
                if (json[pos] == ',') { pos++; continue; }
                if (json[pos] != '{') break;
                VanityOutfitRecord rec = ParseObject(json, ref pos);
                if (rec != null) result.Add(rec);
            }
            return result;
        }

        private static VanityOutfitRecord ParseObject(string json, ref int pos)
        {
            var rec = new VanityOutfitRecord();
            if (pos >= json.Length || json[pos] != '{') return null;
            pos++;

            while (pos < json.Length)
            {
                SkipWs(json, ref pos);
                if (pos >= json.Length) break;
                if (json[pos] == '}') { pos++; return rec; }
                if (json[pos] == ',') { pos++; continue; }

                string key = ReadString(json, ref pos);
                SkipWs(json, ref pos);
                if (pos >= json.Length || json[pos] != ':') return null;
                pos++;
                SkipWs(json, ref pos);

                if (string.Equals(key, "name", StringComparison.Ordinal))
                {
                    rec.Name = ReadString(json, ref pos);
                }
                else if (string.Equals(key, "items", StringComparison.Ordinal))
                {
                    ReadIntArray(json, ref pos, rec.ItemIds);
                }
                else if (string.Equals(key, "dyes", StringComparison.Ordinal))
                {
                    ReadIntArray(json, ref pos, rec.DyeIds);
                }
                else if (string.Equals(key, "ticks", StringComparison.Ordinal))
                {
                    rec.SavedTicks = ReadLong(json, ref pos);
                }
                else
                {
                    SkipValue(json, ref pos);
                }
            }
            return rec;
        }

        private static void ReadIntArray(string json, ref int pos, int[] dest)
        {
            if (pos >= json.Length || json[pos] != '[') { SkipValue(json, ref pos); return; }
            pos++;
            int idx = 0;
            while (pos < json.Length)
            {
                SkipWs(json, ref pos);
                if (pos >= json.Length) break;
                if (json[pos] == ']') { pos++; return; }
                if (json[pos] == ',') { pos++; continue; }
                long val = ReadLong(json, ref pos);
                if (idx < dest.Length) dest[idx] = val < 0 ? 0 : (int)Math.Min(int.MaxValue, val);
                idx++;
            }
        }

        private static long ReadLong(string json, ref int pos)
        {
            SkipWs(json, ref pos);
            int start = pos;
            if (pos < json.Length && json[pos] == '-') pos++;
            while (pos < json.Length && json[pos] >= '0' && json[pos] <= '9') pos++;
            long val;
            if (pos > start && long.TryParse(json.Substring(start, pos - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return val;
            }
            return 0L;
        }

        private static string ReadString(string json, ref int pos)
        {
            SkipWs(json, ref pos);
            if (pos >= json.Length || json[pos] != '"') return string.Empty;
            pos++;
            var sb = new StringBuilder();
            while (pos < json.Length)
            {
                char ch = json[pos++];
                if (ch == '"') return sb.ToString();
                if (ch == '\\' && pos < json.Length)
                {
                    char esc = json[pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (pos + 4 <= json.Length)
                            {
                                int code;
                                if (int.TryParse(json.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                }
                                pos += 4;
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        private static void SkipValue(string json, ref int pos)
        {
            SkipWs(json, ref pos);
            if (pos >= json.Length) return;
            char ch = json[pos];
            if (ch == '"') { ReadString(json, ref pos); return; }
            if (ch == '[' || ch == '{')
            {
                int depth = 0;
                while (pos < json.Length)
                {
                    char c = json[pos++];
                    if (c == '"')
                    {
                        pos--;
                        ReadString(json, ref pos);
                    }
                    else if (c == '[' || c == '{') depth++;
                    else if (c == ']' || c == '}')
                    {
                        depth--;
                        if (depth <= 0) return;
                    }
                }
                return;
            }
            while (pos < json.Length && json[pos] != ',' && json[pos] != '}' && json[pos] != ']') pos++;
        }

        private static void SkipWs(string json, ref int pos)
        {
            while (pos < json.Length)
            {
                char c = json[pos];
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n') return;
                pos++;
            }
        }

        private static void AppendEscaped(StringBuilder sb, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
        }
    }
}
