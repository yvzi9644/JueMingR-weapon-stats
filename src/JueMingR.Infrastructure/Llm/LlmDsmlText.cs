using System;
using System.Text;
using System.Text.RegularExpressions;

namespace JueMingR.Infrastructure.Llm
{
    // A Chat Completions provider may put its serialized tool syntax into
    // public content. This reader only removes those spans; execution still
    // belongs entirely to the protocol's structured tool calls.
    internal sealed class LlmDsmlText
    {
        private static readonly Regex Tag = new Regex(
            @"\G<\s*(?<end>/)?\s*[|｜]\s*[|｜]?\s*DSML\s*[|｜]\s*[|｜]?\s*(?<name>function_calls|tool_calls|calls|invoke|parameter)(?=[\s>])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly string[] Leads =
        {
            "<|DSML|CALLS", "<|DSML|FUNCTION_CALLS", "<|DSML|TOOL_CALLS", "<|DSML|INVOKE", "<|DSML|PARAMETER",
            "</|DSML|CALLS", "</|DSML|FUNCTION_CALLS", "</|DSML|TOOL_CALLS", "</|DSML|INVOKE", "</|DSML|PARAMETER"
        };
        private readonly bool explain;
        private string pending = "";
        private string suppression;

        public LlmDsmlText(bool explain) { this.explain = explain; }
        public bool Suppressed { get; private set; }
        public bool SuppressedOrPending => Suppressed || pending.IndexOfAny(new[] { '|', '｜' }) >= 0;

        public static bool IsDiscussion(string userText) =>
            userText?.IndexOf("DSML", StringComparison.OrdinalIgnoreCase) >= 0 &&
            (userText.IndexOf("语法", StringComparison.Ordinal) >= 0 ||
                userText.IndexOf("示例", StringComparison.Ordinal) >= 0 ||
                userText.IndexOf("解释", StringComparison.Ordinal) >= 0 ||
                userText.IndexOf("格式", StringComparison.Ordinal) >= 0 ||
                userText.IndexOf("syntax", StringComparison.OrdinalIgnoreCase) >= 0 ||
                userText.IndexOf("example", StringComparison.OrdinalIgnoreCase) >= 0 ||
                userText.IndexOf("explain", StringComparison.OrdinalIgnoreCase) >= 0);

        public string Next(string value) => Read(value, false);
        public string Flush() => Read("", true);

        private string Read(string value, bool final)
        {
            if (explain) return value ?? "";
            string input = pending + value;
            pending = "";
            var output = new StringBuilder();
            int position = 0;
            while (position < input.Length)
            {
                int start = input.IndexOf('<', position);
                if (start < 0) start = input.Length;
                if (suppression == null) output.Append(input, position, start - position);
                if (start == input.Length) break;
                int remaining = input.Length - start;
                Match tag = Tag.Match(input, start);
                if (tag.Success)
                {
                    Suppressed = true;
                    int end = TagEnd(input, start + tag.Length);
                    if (end < 0)
                    {
                        // DSML tags have bounded headers. A broken or giant
                        // header must never spill its arguments to the UI.
                        if (!final && remaining < 1024) pending = input.Substring(start);
                        else suppression = tag.Groups["name"].Value;
                        break;
                    }
                    string name = tag.Groups["name"].Value;
                    if (!tag.Groups["end"].Success) suppression = suppression ?? name;
                    else if (string.Equals(suppression, name, StringComparison.OrdinalIgnoreCase)) suppression = null;
                    position = end + 1;
                    continue;
                }
                if (remaining <= 48 && CouldBeTag(input.Substring(start)))
                {
                    string tail = input.Substring(start);
                    if (!final) pending = tail;
                    else if (tail.IndexOfAny(new[] { '|', '｜' }) >= 0) Suppressed = true;
                    else if (suppression == null) output.Append(tail);
                    break;
                }
                if (suppression == null) output.Append('<');
                position = start + 1;
            }
            return output.ToString();
        }

        private static int TagEnd(string text, int start)
        {
            char quote = '\0';
            for (int index = start; index < text.Length; index++)
            {
                char ch = text[index];
                if (quote != '\0')
                {
                    if (ch == quote) quote = '\0';
                }
                else if (ch == '\'' || ch == '"') quote = ch;
                else if (ch == '>') return index;
            }
            return -1;
        }

        private static bool CouldBeTag(string tail)
        {
            var normalized = new StringBuilder(tail.Length);
            foreach (char ch in tail)
            {
                if (char.IsWhiteSpace(ch)) continue;
                char current = ch == '｜' ? '|' : char.ToUpperInvariant(ch);
                if (current != '|' || normalized.Length == 0 || normalized[normalized.Length - 1] != '|')
                    normalized.Append(current);
            }
            string prefix = normalized.ToString();
            foreach (string lead in Leads)
                if (lead.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
