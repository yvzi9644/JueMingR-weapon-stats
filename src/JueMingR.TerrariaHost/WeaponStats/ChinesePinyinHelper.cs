using System.Collections.Generic;
using System.Text;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Zero-dependency Simplified Chinese -> Pinyin converter for Craft Tree Encyclopedia search.
    // Combines the standard 396-bucket GB2312 Level-1 table (3,755 Hanzi) with exact entries for
    // all 148 Level-2/GBK Hanzi appearing in Terraria's zh-Hans item names plus common game polyphones.
    internal static class ChinesePinyinHelper
    {
        private static readonly Encoding GbEncoding = TryGetGbEncoding();

        // Standard GB2312 Level-1 (0xB0A1..0xD7F9) starting codes (396 buckets), strictly sorted ascending.
        private static readonly ushort[] GbCodes =
        {
            0xB0A1, 0xB0A3, 0xB0B0, 0xB0B9, 0xB0BC, 0xB0C5, 0xB0D7, 0xB0DF, 0xB0EE, 0xB0FA, 0xB1AD, 0xB1BC,
            0xB1C0, 0xB1C6, 0xB1DE, 0xB1EA, 0xB1EE, 0xB1F2, 0xB1F8, 0xB2A3, 0xB2B8, 0xB2C1, 0xB2C2, 0xB2CD,
            0xB2D4, 0xB2D9, 0xB2DE, 0xB2E3, 0xB2E5, 0xB2F0, 0xB2F3, 0xB2FD, 0xB3AC, 0xB3B5, 0xB3BB, 0xB3C5,
            0xB3D4, 0xB3E4, 0xB3E9, 0xB3F5, 0xB4A7, 0xB4A8, 0xB4AF, 0xB4B5, 0xB4BA, 0xB4C1, 0xB4C3, 0xB4CF,
            0xB4D5, 0xB4D6, 0xB4DA, 0xB4DD, 0xB4E5, 0xB4E8, 0xB4EE, 0xB4F4, 0xB5A2, 0xB5B1, 0xB5B6, 0xB5C2,
            0xB5C5, 0xB5CC, 0xB5DF, 0xB5EF, 0xB5F8, 0xB6A1, 0xB6AA, 0xB6AB, 0xB6B5, 0xB6BC, 0xB6CB, 0xB6D1,
            0xB6D5, 0xB6DE, 0xB6EA, 0xB6F7, 0xB6F8, 0xB7A2, 0xB7AA, 0xB7BB, 0xB7C6, 0xB7D2, 0xB7E1, 0xB7F0,
            0xB7F1, 0xB7F2, 0xB8C1, 0xB8C3, 0xB8C9, 0xB8D4, 0xB8DD, 0xB8E7, 0xB8F8, 0xB8F9, 0xB8FB, 0xB9A4,
            0xB9B3, 0xB9BC, 0xB9CE, 0xB9D4, 0xB9D7, 0xB9E2, 0xB9E5, 0xB9F5, 0xB9F8, 0xB9FE, 0xBAA1, 0xBAA8,
            0xBABB, 0xBABE, 0xBAC7, 0xBAD9, 0xBADB, 0xBADF, 0xBAE4, 0xBAEE, 0xBAF4, 0xBBA8, 0xBBB1, 0xBBB6,
            0xBBC4, 0xBBD2, 0xBBE7, 0xBBED, 0xBBF7, 0xBCD1, 0xBCE4, 0xBDAD, 0xBDBB, 0xBDD7, 0xBDF0, 0xBEA9,
            0xBEBC, 0xBEC0, 0xBED0, 0xBEE8, 0xBEEF, 0xBEF9, 0xBFA6, 0xBFAA, 0xBFAF, 0xBFB5, 0xBFBC, 0xBFC0,
            0xBFCF, 0xBFD3, 0xBFD5, 0xBFD9, 0xBFDD, 0xBFE4, 0xBFE9, 0xBFED, 0xBFEF, 0xBFF7, 0xC0A4, 0xC0A8,
            0xC0AC, 0xC0B3, 0xC0B6, 0xC0C5, 0xC0CC, 0xC0D5, 0xC0D7, 0xC0E2, 0xC0E5, 0xC1A9, 0xC1AA, 0xC1B8,
            0xC1C3, 0xC1D0, 0xC1D5, 0xC1E1, 0xC1EF, 0xC1FA, 0xC2A5, 0xC2AB, 0xC2BF, 0xC2CD, 0xC2D3, 0xC2D5,
            0xC2DC, 0xC2E8, 0xC2F1, 0xC2F7, 0xC3A2, 0xC3A8, 0xC3B4, 0xC3B5, 0xC3C5, 0xC3C8, 0xC3D0, 0xC3DE,
            0xC3E7, 0xC3EF, 0xC3F1, 0xC3F7, 0xC3FD, 0xC3FE, 0xC4B1, 0xC4B4, 0xC4C3, 0xC4CA, 0xC4CF, 0xC4D2,
            0xC4D3, 0xC4D8, 0xC4D9, 0xC4DB, 0xC4DC, 0xC4DD, 0xC4E8, 0xC4EF, 0xC4F1, 0xC4F3, 0xC4FA, 0xC4FB,
            0xC5A3, 0xC5A7, 0xC5AB, 0xC5AE, 0xC5AF, 0xC5B0, 0xC5B2, 0xC5B6, 0xC5B7, 0xC5BE, 0xC5C4, 0xC5CA,
            0xC5D2, 0xC5D7, 0xC5DE, 0xC5E7, 0xC5E9, 0xC5F7, 0xC6AA, 0xC6AE, 0xC6B2, 0xC6B4, 0xC6B9, 0xC6C2,
            0xC6CB, 0xC6DA, 0xC6FE, 0xC7B0, 0xC7B9, 0xC7C1, 0xC7D0, 0xC7D5, 0xC7E0, 0xC7ED, 0xC7EF, 0xC7F7,
            0xC8A6, 0xC8B1, 0xC8B9, 0xC8BB, 0xC8BF, 0xC8C4, 0xC8C7, 0xC8C9, 0xC8D3, 0xC8D5, 0xC8D6, 0xC8E0,
            0xC8E7, 0xC8ED, 0xC8EF, 0xC8F2, 0xC8F4, 0xC8F6, 0xC8F9, 0xC8FD, 0xC9A3, 0xC9A6, 0xC9AA, 0xC9AD,
            0xC9AE, 0xC9AF, 0xC9B8, 0xC9BA, 0xC9CA, 0xC9D2, 0xC9DD, 0xC9E9, 0xC9F9, 0xCAA6, 0xCAD5, 0xCADF,
            0xCBA2, 0xCBA4, 0xCBA8, 0xCBAA, 0xCBAD, 0xCBB1, 0xCBB5, 0xCBBF, 0xCBC9, 0xCBD1, 0xCBD5, 0xCBE1,
            0xCBE4, 0xCBEF, 0xCBF2, 0xCBFA, 0xCCA5, 0xCCAE, 0xCCC0, 0xCCCD, 0xCCD8, 0xCCDA, 0xCCDD, 0xCCEC,
            0xCCF4, 0xCCF9, 0xCCFC, 0xCDA8, 0xCDB5, 0xCDB9, 0xCDC4, 0xCDC6, 0xCDCC, 0xCDCF, 0xCDDA, 0xCDE1,
            0xCDE4, 0xCDF4, 0xCDFE, 0xCEC2, 0xCECC, 0xCECE, 0xCED8, 0xCEF7, 0xCFB9, 0xCFC9, 0xCFE7, 0xCFF7,
            0xD0A9, 0xD0BE, 0xD0C7, 0xD0D6, 0xD0DD, 0xD0E6, 0xD0F9, 0xD1A5, 0xD1AB, 0xD1B9, 0xD1C9, 0xD1EA,
            0xD1FB, 0xD2AC, 0xD2BB, 0xD2F0, 0xD3A2, 0xD3B4, 0xD3B5, 0xD3C4, 0xD3D9, 0xD4A7, 0xD4BB, 0xD4C5,
            0xD4D1, 0xD4D4, 0xD4DB, 0xD4DF, 0xD4E2, 0xD4F0, 0xD4F4, 0xD4F5, 0xD4F6, 0xD4FA, 0xD5AA, 0xD5B0,
            0xD5C1, 0xD5D0, 0xD5DC, 0xD5E4, 0xD5F4, 0xD6A5, 0xD6D0, 0xD6DB, 0xD6E9, 0xD7A5, 0xD7A7, 0xD7A8,
            0xD7AE, 0xD7B5, 0xD7BB, 0xD7BD, 0xD7C8, 0xD7D7, 0xD7DE, 0xD7E2, 0xD7EA, 0xD7EC, 0xD7F0, 0xD7F2
        };

        private static readonly string[] GbSyllables =
        {
            "a", "ai", "an", "ang", "ao", "ba", "bai", "ban", "bang", "bao",
            "bei", "ben", "beng", "bi", "bian", "biao", "bie", "bin", "bing", "bo",
            "bu", "ca", "cai", "can", "cang", "cao", "ce", "ceng", "cha", "chai",
            "chan", "chang", "chao", "che", "chen", "cheng", "chi", "chong", "chou", "chu",
            "chuai", "chuan", "chuang", "chui", "chun", "chuo", "ci", "cong", "cou", "cu",
            "cuan", "cui", "cun", "cuo", "da", "dai", "dan", "dang", "dao", "de",
            "deng", "di", "dian", "diao", "die", "ding", "diu", "dong", "dou", "du",
            "duan", "dui", "dun", "duo", "e", "en", "er", "fa", "fan", "fang",
            "fei", "fen", "feng", "fo", "fou", "fu", "ga", "gai", "gan", "gang",
            "gao", "ge", "gei", "gen", "geng", "gong", "gou", "gu", "gua", "guai",
            "guan", "guang", "gui", "gun", "guo", "ha", "hai", "han", "hang", "hao",
            "he", "hei", "hen", "heng", "hong", "hou", "hu", "hua", "huai", "huan",
            "huang", "hui", "hun", "huo", "ji", "jia", "jian", "jiang", "jiao", "jie",
            "jin", "jing", "jiong", "jiu", "ju", "juan", "jue", "jun", "ka", "kai",
            "kan", "kang", "kao", "ke", "ken", "keng", "kong", "kou", "ku", "kua",
            "kuai", "kuan", "kuang", "kui", "kun", "kuo", "la", "lai", "lan", "lang",
            "lao", "le", "lei", "leng", "li", "lia", "lian", "liang", "liao", "lie",
            "lin", "ling", "liu", "long", "lou", "lu", "lv", "luan", "lue", "lun",
            "luo", "ma", "mai", "man", "mang", "mao", "me", "mei", "men", "meng",
            "mi", "mian", "miao", "mie", "min", "ming", "miu", "mo", "mou", "mu",
            "na", "nai", "nan", "nang", "nao", "ne", "nei", "nen", "neng", "ni",
            "nian", "niang", "niao", "nie", "nin", "ning", "niu", "nong", "nu", "nv",
            "nuan", "nue", "nuo", "o", "ou", "pa", "pai", "pan", "pang", "pao",
            "pei", "pen", "peng", "pi", "pian", "piao", "pie", "pin", "ping", "po",
            "pu", "qi", "qia", "qian", "qiang", "qiao", "qie", "qin", "qing", "qiong",
            "qiu", "qu", "quan", "que", "qun", "ran", "rang", "rao", "re", "ren",
            "reng", "ri", "rong", "rou", "ru", "ruan", "rui", "run", "ruo", "sa",
            "sai", "san", "sang", "sao", "se", "sen", "seng", "sha", "shai", "shan",
            "shang", "shao", "she", "shen", "sheng", "shi", "shou", "shu", "shua", "shuai",
            "shuan", "shuang", "shui", "shun", "shuo", "si", "song", "sou", "su", "suan",
            "sui", "sun", "suo", "ta", "tai", "tan", "tang", "tao", "te", "teng",
            "ti", "tian", "tiao", "tie", "ting", "tong", "tou", "tu", "tuan", "tui",
            "tun", "tuo", "wa", "wai", "wan", "wang", "wei", "wen", "weng", "wo",
            "wu", "xi", "xia", "xian", "xiang", "xiao", "xie", "xin", "xing", "xiong",
            "xiu", "xu", "xuan", "xue", "xun", "ya", "yan", "yang", "yao", "ye",
            "yi", "yin", "ying", "yo", "yong", "you", "yu", "yuan", "yue", "yun",
            "za", "zai", "zan", "zang", "zao", "ze", "zei", "zen", "zeng", "zha",
            "zhai", "zhan", "zhang", "zhao", "zhe", "zhen", "zheng", "zhi", "zhong", "zhou",
            "zhu", "zhua", "zhuai", "zhuan", "zhuang", "zhui", "zhun", "zhuo", "zi", "zong",
            "zou", "zu", "zuan", "zui", "zun", "zuo"
        };

        // Complete exact mapping for all 148 Level-2/GBK Hanzi in Terraria zh-Hans Items.json
        // plus common game-domain polyphone overrides (e.g. 秘银=miyin, 血肉=xuerou, 宝藏=baozang).
        private static readonly Dictionary<char, string> ExtraCharPinyin = new Dictionary<char, string>(192)
        {
            // Common game polyphones where GB2312's default bucket differs from Terraria usage
            { '秘', "mi" }, { '血', "xue" }, { '藏', "zang" }, { '弹', "dan" }, { '重', "zhong" },
            { '长', "chang" }, { '传', "chuan" }, { '调', "tiao" }, { '乐', "le" }, { '绿', "lv" },
            { '地', "di" }, { '模', "mo" }, { '龟', "gui" }, { '炮', "pao" }, { '行', "xing" },
            { '壳', "ke" }, { '钥', "yao" }, { '匙', "shi" }, { '粘', "nian" }, { '颤', "chan" },

            // All 148 Level-2 / GBK Hanzi used in Terraria 1.4.5 zh-Hans.Items.json
            { '亘', "gen" }, { '侏', "zhu" }, { '冥', "ming" }, { '匕', "bi" }, { '呱', "gua" },
            { '咚', "dong" }, { '咧', "lie" }, { '咪', "mi" }, { '啬', "se" }, { '喔', "wo" },
            { '喙', "hui" }, { '嗯', "en" }, { '嘟', "du" }, { '噜', "lu" }, { '噢', "o" },
            { '妢', "fen" }, { '孢', "bao" }, { '寰', "huan" }, { '屐', "ji" }, { '岖', "qu" },
            { '弩', "nu" }, { '徙', "xi" }, { '戟', "ji" }, { '扉', "fei" }, { '晷', "gui" },
            { '曜', "yao" }, { '枭', "xiao" }, { '柚', "you" }, { '桉', "an" }, { '榄', "lan" },
            { '榈', "lv" }, { '槌', "chui" }, { '橄', "gan" }, { '氙', "xian" }, { '氩', "ya" },
            { '氪', "ke" }, { '沌', "dun" }, { '浣', "huan" }, { '淇', "qi" }, { '漩', "xuan" },
            { '炖', "dun" }, { '炫', "xuan" }, { '燧', "sui" }, { '犄', "ji" }, { '狩', "shou" },
            { '獠', "liao" }, { '珀', "po" }, { '琥', "hu" }, { '瑙', "nao" }, { '璀', "cui" },
            { '璨', "can" }, { '疱', "pao" }, { '痂', "jia" }, { '睐', "lai" }, { '瞌', "ke" },
            { '笞', "chi" }, { '笠', "li" }, { '筝', "zheng" }, { '篝', "gou" }, { '绯', "fei" },
            { '缤', "bin" }, { '羯', "jie" }, { '翡', "fei" }, { '胫', "jing" }, { '胭', "yan" },
            { '腌', "yan" }, { '腱', "jian" }, { '芙', "fu" }, { '茴', "hui" }, { '莓', "mei" },
            { '葩', "pa" }, { '蓓', "bei" }, { '蔻', "kou" }, { '蕨', "jue" }, { '薰', "xun" },
            { '藓', "xian" }, { '虔', "qian" }, { '蚣', "gong" }, { '蚱', "zha" }, { '蛉', "ling" },
            { '蛎', "li" }, { '蛱', "jia" }, { '蜈', "wu" }, { '蜓', "ting" }, { '蜢', "meng" },
            { '蜥', "xi" }, { '蜴', "yi" }, { '蜻', "qing" }, { '蝙', "bian" }, { '蝠', "fu" },
            { '蝾', "rong" }, { '螃', "pang" }, { '螈', "yuan" }, { '褛', "lv" }, { '褴', "lan" },
            { '谛', "di" }, { '豚', "tun" }, { '跷', "qiao" }, { '蹼', "pu" }, { '逅', "hou" },
            { '遢', "ta" }, { '邂', "xie" }, { '邋', "la" }, { '鎏', "liu" }, { '钛', "tai" },
            { '钯', "ba" }, { '钴', "gu" }, { '铐', "kao" }, { '铛', "dang" }, { '铠', "kai" },
            { '锵', "qiang" }, { '镋', "tang" }, { '镖', "biao" }, { '镯', "zhuo" }, { '阱', "jing" },
            { '雳', "li" }, { '霰', "xian" }, { '颌', "he" }, { '颚', "e" }, { '飙', "biao" },
            { '饪', "ren" }, { '馔', "zhuan" }, { '馨', "xin" }, { '骷', "ku" }, { '骼', "ge" },
            { '髅', "lou" }, { '髦', "mao" }, { '魅', "mei" }, { '魇', "yan" }, { '鲈', "lu" },
            { '鲦', "tiao" }, { '鲨', "sha" }, { '鲷', "diao" }, { '鳄', "e" }, { '鳉', "jiang" },
            { '鳍', "qi" }, { '鳕', "xue" }, { '鳗', "man" }, { '鳟', "zun" }, { '鹉', "wu" },
            { '鹦', "ying" }, { '麝', "she" }, { '黏', "nian" }, { '黯', "an" }, { '黾', "min" },
            { '鼬', "you" }, { '鼯', "wu" }, { '鼹', "yan" }
        };

        internal static void BuildPinyinKeys(string text, out string fullPinyin, out string initials)
        {
            if (string.IsNullOrEmpty(text))
            {
                fullPinyin = string.Empty;
                initials = string.Empty;
                return;
            }

            var full = new StringBuilder(text.Length * 4);
            var init = new StringBuilder(text.Length);
            var charBuf = new char[1];
            var byteBuf = new byte[4];

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    full.Append(ch);
                    init.Append(ch);
                    continue;
                }
                if (ch >= 'A' && ch <= 'Z')
                {
                    char low = (char)(ch + 32);
                    full.Append(low);
                    init.Append(low);
                    continue;
                }

                string py = ResolveHanziPinyin(ch, charBuf, byteBuf);
                if (!string.IsNullOrEmpty(py))
                {
                    full.Append(py);
                    init.Append(py[0]);
                }
            }

            fullPinyin = full.ToString();
            initials = init.ToString();
        }

        internal static string NormalizePinyinQuery(string lowerQuery)
        {
            if (string.IsNullOrEmpty(lowerQuery)) return string.Empty;
            var sb = new StringBuilder(lowerQuery.Length);
            for (int i = 0; i < lowerQuery.Length; i++)
            {
                char ch = lowerQuery[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                }
                else if (ch == ' ' || ch == '\'' || ch == '-' || ch == '_')
                {
                    continue;
                }
                else
                {
                    return string.Empty;
                }
            }
            return sb.ToString();
        }

        private static string ResolveHanziPinyin(char ch, char[] charBuf, byte[] byteBuf)
        {
            if (ch < 0x4E00 || ch > 0x9FFF) return null;

            string extra;
            if (ExtraCharPinyin.TryGetValue(ch, out extra))
            {
                return extra;
            }

            if (GbEncoding == null) return null;
            charBuf[0] = ch;
            int count = GbEncoding.GetBytes(charBuf, 0, 1, byteBuf, 0);
            if (count != 2) return null;

            int code = (byteBuf[0] << 8) | byteBuf[1];
            if (code < 0xB0A1 || code > 0xD7F9) return null;

            int lo = 0;
            int hi = GbCodes.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (GbCodes[mid] <= code) lo = mid + 1;
                else hi = mid - 1;
            }
            return hi >= 0 && hi < GbSyllables.Length ? GbSyllables[hi] : null;
        }

        private static Encoding TryGetGbEncoding()
        {
            try { return Encoding.GetEncoding(936); }
            catch { return null; }
        }
    }
}
