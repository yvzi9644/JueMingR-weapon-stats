using System;
using JueMingR.Features.Text;

namespace JueMingR.Features.Blueprint
{
    public static class LibraryName
    {
        public const int MaximumElements = 48;
        public const int MaximumUtf8Bytes = 32768;
        public static bool TryValidate(string value, out string error)
        {
            if (!TryValidateLegacy(value, out error)) return false;
            if (value.Length > 250 || value.EndsWith(".", StringComparison.Ordinal) ||
                value.IndexOfAny(Forbidden) >= 0 || Reserved(value))
            { error = "请使用有效的 Windows 文件名，不能包含保留名、非法字符或末尾的点"; return false; }
            return true;
        }
        private static readonly char[] Forbidden = "<>:\"/\\|?*".ToCharArray();
        private static bool Reserved(string name)
        {
            int dot = name.IndexOf('.');
            string stem = (dot < 0 ? name : name.Substring(0, dot)).TrimEnd().ToUpperInvariant();
            return stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem == "CONIN$" || stem == "CONOUT$" ||
                stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                "0123456789¹²³".IndexOf(stem[3]) >= 0;
        }

        // Old titles are data, not paths. Decode those against the original
        // contract before assigning a Windows leaf during migration/import.
        internal static bool TryValidateLegacy(string value, out string error)
        {
            error = null;
            if (String.IsNullOrWhiteSpace(value)) { error = "名称不能为空"; return false; }
            if (Char.IsWhiteSpace(value[0]) || Char.IsWhiteSpace(value[value.Length - 1])) { error = "名称首尾不能有空白"; return false; }
            foreach (char c in value) if (Char.IsControl(c) || c == '\u2028' || c == '\u2029') { error = "名称不能包含换行或控制字符"; return false; }
            try { if (TextElements.Boundaries(value).Length - 1 > MaximumElements) { error = "名称最多48个文字元素"; return false; } }
            catch (ArgumentException) { error = "名称包含无效字符或过长组合字符"; return false; }
            if (System.Text.Encoding.UTF8.GetByteCount(value) > MaximumUtf8Bytes) { error = "名称的组合字符内容过长"; return false; }
            return true;
        }

        internal static string Safe(string title, string suffix)
        {
            string name = String.IsNullOrWhiteSpace(title) ? "新蓝图" : title.Trim();
            foreach (char c in Forbidden) name = name.Replace(c, '_');
            name = name.TrimEnd('.', ' ');
            if (name.Length == 0) name = "新蓝图";
            if (Reserved(name)) name = "_" + name;
            try
            {
                int[] ends = TextElements.Boundaries(name);
                int count = Math.Min(ends.Length - 1, MaximumElements - suffix.Length);
                while (count > 0 && ends[count] + suffix.Length > 250) count--;
                string candidate = name.Substring(0, ends[count]).TrimEnd('.', ' ') + suffix;
                if (TryValidate(candidate, out _)) return candidate;
            }
            catch (ArgumentException) { }
            return "新蓝图" + suffix;
        }
    }
}
