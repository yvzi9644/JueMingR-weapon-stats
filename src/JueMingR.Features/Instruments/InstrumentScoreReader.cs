using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Part = JueMingR.Features.Instruments.InstrumentScore.Part;

namespace JueMingR.Features.Instruments
{
    internal sealed class InstrumentScoreReader
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly char[] Padding = { ' ', '\t' };
        private static readonly int[] Degrees = { 0, 2, 4, 5, 7, 9, 11 };
        private readonly byte[] source;
        private readonly CancellationToken cancellation;
        private readonly InstrumentScore score = new InstrumentScore();
        private readonly HashSet<string> fields = new HashSet<string>();
        private int offset, line, attacks;
        private Part part;
        private bool canExtend;

        internal InstrumentScoreReader(byte[] source, CancellationToken cancellation)
        {
            this.source = source;
            this.cancellation = cancellation;
            if (source.Length >= 3 && source[0] == 0xef && source[1] == 0xbb && source[2] == 0xbf) offset = 3;
        }

        // Decode one physical line at a time. Blank lines count, lone CRs
        // are invalid, and reading a name does not decode the score body.
        private string NextLine()
        {
            while (offset < source.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                line++;
                int start = offset;
                int end = Array.IndexOf(source, (byte)'\n', start);
                bool lf = end >= 0;
                if (!lf) end = source.Length;
                offset = lf ? end + 1 : end;
                if (lf && end > start && source[end - 1] == '\r') end--;
                string text;
                try { text = Utf8.GetString(source, start, end - start).Trim(Padding); }
                catch (DecoderFallbackException) { throw Error("文字无法读取，请用 UTF-8 保存乐谱。"); }
                if (text.Length == 0) continue;
                if (text.IndexOf('\r') >= 0) throw Error("请用 LF 或 CRLF 换行。");
                if (text.IndexOf('\ufeff') >= 0) throw Error("BOM 只能放在文件开头。");
                return text;
            }
            return null;
        }

        // Score headers and in-game rename drafts share the single-line
        // limit. Existing filenames are validated by the storage owner.
        internal static bool ValidName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 40 || name.Trim() != name) return false;
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsControl(name[i]) || name[i] == '\u2028' || name[i] == '\u2029') return false;
                if (!char.IsSurrogate(name[i])) continue;
                if (!char.IsSurrogatePair(name, i)) return false;
                i++;
            }
            return true;
        }

        internal string ReadName()
        {
            string text;
            while ((text = NextLine()) != null)
            {
                int split = text.IndexOf('=');
                if (split < 0) break;
                string field = text.Substring(0, split).TrimEnd(Padding);
                if (field == "类型") break;
                if (field != "曲名") continue;
                string name = text.Substring(split + 1).TrimStart(Padding);
                return ValidName(name) ? name : null;
            }
            return null;
        }

        internal InstrumentScore Read()
        {
            string text;
            while ((text = NextLine()) != null)
            {
                int split = text.IndexOf('=');
                string field = split < 0 ? null : text.Substring(0, split).TrimEnd(Padding);
                // Inside a part, an equals sign in a bar is a malformed
                // symbol. Keep the exact grid instead of inventing a field.
                if (split < 0 || (part != null && !KnownField(field) && text.IndexOf('|') >= 0)) Row(text);
                else Field(field, text.Substring(split + 1).TrimStart(Padding));
            }
            if (score.Name == null) throw new FormatException("文件头缺少曲名，请写「曲名=曲目名称」。");
            if (part == null) throw new FormatException("曲名下方缺少乐谱，请用「类型=」开始一段。");
            EndPart();
            return score;
        }

        private FormatException Error(string message) => new FormatException($"第 {line} 行，{message}");

        private static string Preview(string text)
        {
            int length = Math.Min(16, text.Length);
            for (int i = 0; i < length; i++)
                if (char.IsControl(text[i]) || char.IsSurrogate(text[i]) || text[i] == '\u2028' || text[i] == '\u2029')
                    return text.Substring(0, i) + "…";
            return text.Length > length ? text.Substring(0, length) + "…" : text;
        }

        private static bool KnownField(string field) => field == "曲名" || field == "版本" || field == "速度" ||
            field == "拍号" || field == "每拍格数" || field == "类型" || field == "乐器" || field == "调号";

        private void Field(string field, string value)
        {
            if (field.Length == 0) throw Error("等号前缺少字段名。");
            if (value.Length == 0) throw Error($"「{Preview(field)}」缺少内容。");
            if (field == "类型")
            {
                if (score.Name == null) throw Error("文件头缺少曲名，请写在第一段之前。");
                if (part != null) EndPart();
                if (value != "指法" && value != "旋律" && value != "和弦")
                    throw Error("类型只能写指法、旋律或和弦。");
                part = new Part { Number = part == null ? 1 : part.Number + 1, Line = line, Kind = value };
                fields.Clear();
                canExtend = false;
                return;
            }

            bool local = field == "乐器" || field == "调号";
            if (!KnownField(field)) throw Error($"不认识字段「{Preview(field)}」。");
            if (local && part == null) throw Error($"请把「{field}」写在本段类型之后。");
            if (!local && part != null) throw Error($"请把「{field}」写在第一段之前。");
            if (local && part.Grids != 0) throw Error($"请把「{field}」写在本段谱行之前。");
            if (!fields.Add(field)) throw Error($"「{field}」重复了。");

            switch (field)
            {
                case "曲名":
                    if (!ValidName(value))
                        throw Error("曲名最多 40 个 UTF-16 单元，请去掉首尾空白和控制字符。");
                    score.Name = value;
                    break;
                case "版本":
                    if (value != "1") throw Error("乐谱版本只支持 1。");
                    break;
                case "速度":
                    score.Tempo = Number(value, 999);
                    if (score.Tempo == 0) throw Error("速度请写 1 到 999 的整数。");
                    break;
                case "每拍格数":
                    score.GridPerBeat = Number(value, 16);
                    if (score.GridPerBeat == 0) throw Error("每拍格数请写 1 到 16 的整数。");
                    break;
                case "拍号":
                    int slash = value.IndexOf('/');
                    score.Beats = slash < 0 ? 0 : Number(value.Substring(0, slash), 32);
                    int unit = Number(value.Substring(slash + 1), 16);
                    if (score.Beats == 0 || (unit != 2 && unit != 4 && unit != 8 && unit != 16))
                        throw Error("拍号请按 4/4 的格式写，分子为 1 到 32，分母为 2、4、8 或 16。");
                    break;
                case "乐器":
                    part.Target = InstrumentScore.Item(value);
                    if (part.Target == 0) throw Error($"不认识乐器「{Preview(value)}」。");
                    part.Instrument = value;
                    if (part.Kind != "指法" && InstrumentScore.Family(part.Target) != part.Kind)
                        throw Error($"{value}不能用{part.Kind}谱。");
                    break;
                case "调号":
                    if (part.Kind != "旋律") throw Error("只有旋律谱可以写调号。");
                    if (!value.StartsWith("1=", StringComparison.Ordinal) || !Root(value, 2, value.Length, out int root))
                        throw Error("调号请写成 1=C、1=F# 或 1=Db 这样的形式。");
                    part.Key = 60 + root;
                    break;
            }
        }

        private void EndPart()
        {
            if (part.Hits.Count == 0)
                throw new FormatException($"第 {part.Line} 行开始的第 {part.Number} 段" +
                    (part.Grids == 0 ? "缺少谱行。" : "至少要有一次起音。"));
            score.Add(part);
        }

        private void Row(string text)
        {
            if (part == null) throw Error("请先写文件头和本段类型，字段名与内容用半角等号分开。");
            if (part.Kind == "指法" && part.Target == 0)
                throw new FormatException($"第 {part.Line} 行开始的第 {part.Number} 段是指法谱，缺少「乐器」。");

            int barSize = score.BarSize, cells = 0;
            int bar = part.Grids / barSize + 1;
            List<string> errors = null;
            for (int i = 0; i < text.Length;)
            {
                cancellation.ThrowIfCancellationRequested();
                char c = text[i];
                if (c == ' ' || c == '\t') { i++; continue; }
                if (c == '|')
                {
                    if (cells == 0) throw Error($"第 {part.Number} 段第 {bar} 小节为空，请检查竖线的位置。");
                    if (cells < barSize) throw Error($"第 {part.Number} 段第 {bar} 小节只有 {cells} 格，还差 {barSize - cells} 格。");
                    cells = 0;
                    bar++;
                    i++;
                    continue;
                }
                int start = i++;
                while (i < text.Length && text[i] != ' ' && text[i] != '\t' && text[i] != '|') i++;
                if (++cells > barSize) throw Error($"第 {part.Number} 段第 {bar} 小节第 {cells} 格超出了每小节的 {barSize} 格，请检查竖线。");
                if (part.Grids >= 60 * score.Tempo * score.GridPerBeat)
                    throw Error($"第 {part.Number} 段第 {bar} 小节第 {cells} 格超出了原速 60 分钟的上限。");

                // Entire bars may be rests or holds. Avoid allocating a
                // string per silent grid in a long, sparsely scored part.
                string problem = null;
                if (i == start + 1 && c == '0') canExtend = false;
                else if (i == start + 1 && c == '-')
                {
                    if (!canExtend) problem = part.Grids == 0 ? "段首不能写延音 -。" : "休止后不能写延音 -。";
                }
                else problem = Attack(text.Substring(start, i - start));
                if (problem != null)
                {
                    if (errors == null) errors = new List<string>();
                    errors.Add($"第 {line} 行第 {part.Number} 段第 {bar} 小节第 {cells} 格，{problem}");
                    if (errors.Count == 4) break;
                }
                part.Grids++;
            }
            // Report a bounded group from one row. Do not try to recover and
            // adapt a partially valid part, or cascade errors across rows.
            if (errors != null) throw new FormatException(string.Join("\n", errors));
            if (cells != 0) throw Error($"第 {part.Number} 段第 {bar} 小节写到第 {cells} 格，" +
                (cells < barSize ? $"还差 {barSize - cells} 格和结尾的 |，请在同一行写完。" : "缺少结尾的 |。"));
        }

        private string Attack(string symbol)
        {
            // A malformed attack is already diagnosed at this grid. A
            // subsequent hold must not misidentify it as a rest.
            canExtend = true;
            int value;
            if (part.Kind == "指法")
            {
                int count = InstrumentPitch.Count(part.Target == InstrumentScore.Guitars ? 4057 : part.Target, 6);
                value = Number(symbol, count) - 1;
                if (value < 0) return $"「{Preview(symbol)}」不是有效档号，{part.Instrument}只用 1 到 {count} 档。";
            }
            else if (part.Kind == "旋律")
            {
                if (!Melody(symbol, out value)) return $"「{Preview(symbol)}」不是旋律音，请用 1 到 7，检查升降号和八度符号。";
            }
            else
            {
                bool minor = symbol[symbol.Length - 1] == 'm';
                if (!Root(symbol, 0, minor ? symbol.Length - 1 : symbol.Length, out int root))
                    return $"「{Preview(symbol)}」不是和弦，请写成 C、Bb 或 F#m 这样的形式。";
                value = (root + 12) % 12 + (minor ? 12 : 0);
            }
            if (++attacks > 65536) return "各段合计最多写 65536 次起音。";
            part.Hits.Add(new InstrumentScore.Hit(part.Grids, value, line, Preview(symbol)));
            return null;
        }

        // Accept only ASCII decimal digits. Stop at the field's bound before
        // multiplying again, even for an arbitrarily long malformed number.
        private static int Number(string text, int maximum)
        {
            int value = 0;
            foreach (char c in text)
            {
                if (c < '0' || c > '9') return 0;
                value = 10 * value + (c - '0');
                if (value > maximum) return 0;
            }
            return value;
        }

        private static int Accidental(char c) => c == '#' ? 1 : c == 'b' ? -1 : 0;

        private static bool Root(string text, int start, int end, out int root)
        {
            root = 0;
            if (end - start < 1 || end - start > 2) return false;
            int degree = "CDEFGAB".IndexOf(text[start]);
            if (degree < 0) return false;
            int change = end == start + 2 ? Accidental(text[start + 1]) : 0;
            root = Degrees[degree] + change;
            return end == start + 1 || change != 0;
        }

        private bool Melody(string symbol, out int value)
        {
            int change = Accidental(symbol[0]);
            value = part.Key + change;
            int i = change == 0 ? 0 : 1;
            if (i == symbol.Length || symbol[i] < '1' || symbol[i] > '7') return false;
            value += Degrees[symbol[i++] - '1'];
            if (i == symbol.Length) return true;
            char octave = symbol[i];
            if (octave != '\'' && octave != ',') return false;
            for (; i < symbol.Length; i++)
            {
                if (symbol[i] != octave) return false;
                value += octave == '\'' ? 12 : -12;
            }
            return true;
        }
    }
}
