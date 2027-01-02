using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JueMingR.Features.WeaponStats
{
    public enum MusicSourceMode
    {
        TerrariaJukebox = 1,
        LocalLibrary = 2
    }

    public enum MusicRepeatMode
    {
        ListLoop = 0,
        SingleLoop = 1,
        Shuffle = 2
    }

    public enum MusicLyricStyle
    {
        Off = 0,
        TopBar = 1,
        WorldFloat = 2
    }

    public enum MusicTrackCategory
    {
        All = 0,
        VanillaBiome = 1,
        Boss = 2,
        EventTown = 3,
        Otherworldly = 4,
        Favorites = 5
    }

    public enum MusicSceneSlot
    {
        TownBase = 0,
        Overworld = 1,
        Underground = 2,
        BossFight = 3,
        RainEvent = 4
    }

    public sealed class TerrariaMusicTrack
    {
        public readonly int MusicId;
        public readonly string NameZh;
        public readonly string NameEn;
        public readonly MusicTrackCategory Category;
        public readonly byte AccentR;
        public readonly byte AccentG;
        public readonly byte AccentB;
        public readonly int IconItemId;

        public TerrariaMusicTrack(
            int musicId,
            string nameZh,
            string nameEn,
            MusicTrackCategory category,
            byte r,
            byte g,
            byte b,
            int iconItemId)
        {
            MusicId = musicId;
            NameZh = nameZh ?? string.Empty;
            NameEn = nameEn ?? string.Empty;
            Category = category;
            AccentR = r;
            AccentG = g;
            AccentB = b;
            IconItemId = iconItemId;
        }
    }

    // Complete verified Terraria 1.4.6.2 MusicID catalog (excluding None=0 and ambience-only 28/45).
    // Includes all 27 hidden Otherworldly tracks (62..88) and 1.4.4-1.4.6 additions (90..104).
    public static class TerrariaMusicCatalog
    {
        private static readonly TerrariaMusicTrack[] Tracks = BuildTracks();
        private static readonly Dictionary<int, TerrariaMusicTrack> ById = BuildIndex(Tracks);

        public static IReadOnlyList<TerrariaMusicTrack> AllTracks { get { return Tracks; } }

        public static TerrariaMusicTrack FindById(int musicId)
        {
            TerrariaMusicTrack found;
            return ById.TryGetValue(musicId, out found) ? found : null;
        }

        public static string GetCategoryName(MusicTrackCategory category)
        {
            switch (category)
            {
                case MusicTrackCategory.VanillaBiome: return "原版群系";
                case MusicTrackCategory.Boss: return "Boss战";
                case MusicTrackCategory.EventTown: return "事件/城镇";
                case MusicTrackCategory.Otherworldly: return "异界原声";
                case MusicTrackCategory.Favorites: return "收藏";
                default: return "全部";
            }
        }

        public static string GetSceneName(MusicSceneSlot slot)
        {
            switch (slot)
            {
                case MusicSceneSlot.TownBase: return "城镇/基地";
                case MusicSceneSlot.Overworld: return "地表探索";
                case MusicSceneSlot.Underground: return "地下洞穴";
                case MusicSceneSlot.BossFight: return "Boss战斗";
                case MusicSceneSlot.RainEvent: return "雨天/事件";
                default: return string.Empty;
            }
        }

        private static Dictionary<int, TerrariaMusicTrack> BuildIndex(TerrariaMusicTrack[] list)
        {
            var dict = new Dictionary<int, TerrariaMusicTrack>(list.Length);
            for (int i = 0; i < list.Length; i++)
            {
                dict[list[i].MusicId] = list[i];
            }
            return dict;
        }

        private static TerrariaMusicTrack[] BuildTracks()
        {
            const MusicTrackCategory Biome = MusicTrackCategory.VanillaBiome;
            const MusicTrackCategory Boss = MusicTrackCategory.Boss;
            const MusicTrackCategory Ev = MusicTrackCategory.EventTown;
            const MusicTrackCategory Ow = MusicTrackCategory.Otherworldly;

            return new[]
            {
                // Vanilla Biomes & Exploration
                new TerrariaMusicTrack(1,  "森林白昼",       "Overworld Day",         Biome, 96,  218, 128, 2),
                new TerrariaMusicTrack(18, "替代地表",       "Alt Overworld Day",     Biome, 118, 224, 152, 27),
                new TerrariaMusicTrack(3,  "森林夜晚",       "Overworld Night",       Biome, 108, 156, 252, 75),
                new TerrariaMusicTrack(4,  "地下",           "Underground",           Biome, 148, 178, 206, 3),
                new TerrariaMusicTrack(31, "替代地下",       "Alt Underground",       Biome, 168, 186, 212, 174),
                new TerrariaMusicTrack(2,  "诡异",           "Eerie",                 Biome, 224, 96,  118, 1326),
                new TerrariaMusicTrack(7,  "丛林白昼",       "Jungle",                Biome, 94,  214, 96,  210),
                new TerrariaMusicTrack(55, "丛林夜晚",       "Jungle Night",          Biome, 68,  178, 126, 331),
                new TerrariaMusicTrack(54, "地下丛林",       "Underground Jungle",    Biome, 86,  198, 112, 1006),
                new TerrariaMusicTrack(8,  "腐化之地",       "Corruption",            Biome, 176, 118, 252, 68),
                new TerrariaMusicTrack(10, "地下腐化",       "Underground Corruption",Biome, 158, 102, 242, 522),
                new TerrariaMusicTrack(16, "猩红之地",       "Crimson",               Biome, 246, 98,  104, 1330),
                new TerrariaMusicTrack(33, "地下猩红",       "Underground Crimson",   Biome, 232, 82,  92,  1332),
                new TerrariaMusicTrack(9,  "神圣之地",       "Hallow",                Biome, 124, 216, 255, 502),
                new TerrariaMusicTrack(11, "地下神圣",       "Underground Hallow",    Biome, 246, 146, 232, 520),
                new TerrariaMusicTrack(14, "雪原",           "Snow",                  Biome, 168, 226, 255, 593),
                new TerrariaMusicTrack(20, "地下冰雪",       "Ice",                   Biome, 136, 214, 252, 664),
                new TerrariaMusicTrack(15, "太空夜晚",       "Space Night",           Biome, 126, 168, 255, 75),
                new TerrariaMusicTrack(42, "太空白昼",       "Space Day",             Biome, 148, 206, 255, 575),
                new TerrariaMusicTrack(21, "沙漠",           "Desert",                Biome, 248, 202, 112, 169),
                new TerrariaMusicTrack(61, "地下沙漠",       "Underground Desert",    Biome, 238, 182, 98,  3271),
                new TerrariaMusicTrack(22, "海洋白昼",       "Ocean Day",             Biome, 74,  208, 238, 2625),
                new TerrariaMusicTrack(43, "海洋夜晚",       "Ocean Night",           Biome, 68,  156, 224, 2626),
                new TerrariaMusicTrack(23, "地牢",           "Dungeon",               Biome, 122, 178, 212, 327),
                new TerrariaMusicTrack(26, "丛林神庙",       "Temple",                Biome, 224, 152, 72,  1101),
                new TerrariaMusicTrack(29, "发光蘑菇",       "Mushroom",              Biome, 92,  148, 255, 183),
                new TerrariaMusicTrack(36, "地狱",           "Underworld",            Biome, 255, 118, 68,  174),
                new TerrariaMusicTrack(53, "墓地",           "Graveyard",             Biome, 166, 176, 194, 321),
                new TerrariaMusicTrack(91, "以太微光",       "Aether",                Biome, 214, 148, 255, 5340),
                new TerrariaMusicTrack(49, "颠倒主世界",     "Overworld Day Remix",   Biome, 255, 132, 182, 576),

                // Bosses
                new TerrariaMusicTrack(5,  "克苏鲁之眼/Boss1","Boss 1",               Boss,  248, 108, 108, 43),
                new TerrariaMusicTrack(12, "血肉墙/Boss2",   "Boss 2",                Boss,  255, 92,  92,  267),
                new TerrariaMusicTrack(13, "骷髅王/Boss3",   "Boss 3",                Boss,  238, 188, 96,  1307),
                new TerrariaMusicTrack(17, "石巨人",         "Golem",                 Boss,  242, 168, 72,  1293),
                new TerrariaMusicTrack(24, "世纪之花",       "Plantera",              Boss,  252, 118, 188, 2109),
                new TerrariaMusicTrack(25, "蜂王/Boss5",     "Boss 5",                Boss,  250, 206, 78,  1133),
                new TerrariaMusicTrack(38, "月亮领主",       "Moon Lord",             Boss,  92,  238, 214, 3601),
                new TerrariaMusicTrack(56, "史莱姆皇后",     "Queen Slime",           Boss,  238, 142, 252, 4988),
                new TerrariaMusicTrack(57, "光之女皇",       "Empress of Light",      Boss,  255, 224, 112, 4961),
                new TerrariaMusicTrack(58, "猪龙鱼公爵",     "Duke Fishron",          Boss,  84,  228, 212, 2673),
                new TerrariaMusicTrack(90, "独眼巨鹿",       "Deerclops",             Boss,  176, 204, 242, 5120),
                new TerrariaMusicTrack(92, "毁灭者",         "The Destroyer",         Boss,  224, 88,  98,  556),
                new TerrariaMusicTrack(93, "史莱姆王",       "King Slime",            Boss,  96,  186, 255, 560),
                new TerrariaMusicTrack(94, "拜月教邪教徒",   "Lunatic Cultist",       Boss,  118, 178, 255, 3369),
                new TerrariaMusicTrack(95, "蜂王（替代）",   "Queen Bee Alt",         Boss,  250, 198, 72,  1133),
                new TerrariaMusicTrack(96, "蜂王（新版）",   "Queen Bee",             Boss,  250, 214, 84,  1133),
                new TerrariaMusicTrack(97, "双子魔眼",       "The Twins",             Boss,  124, 238, 136, 544),
                new TerrariaMusicTrack(98, "机械骷髅王",     "Skeletron Prime",       Boss,  248, 118, 118, 557),
                new TerrariaMusicTrack(99, "世界吞噬怪",     "Eater of Worlds",       Boss,  186, 118, 248, 70),
                new TerrariaMusicTrack(104,"骷髅王（新版）", "Skeletron",             Boss,  238, 198, 118, 1307),
                new TerrariaMusicTrack(100,"火把神（人声）", "Torch God (Vocals)",    Boss,  255, 168, 72,  8),
                new TerrariaMusicTrack(101,"火把神（纯音）", "Torch God (Inst.)",     Boss,  255, 152, 64,  8),

                // Events, Town & Titles
                new TerrariaMusicTrack(46, "城镇白昼",       "Town Day",              Ev,    128, 224, 168, 576),
                new TerrariaMusicTrack(47, "城镇夜晚",       "Town Night",            Ev,    118, 178, 238, 576),
                new TerrariaMusicTrack(19, "雨天",           "Rain",                  Ev,    122, 194, 238, 667),
                new TerrariaMusicTrack(59, "晨雨",           "Morning Rain",          Ev,    156, 216, 242, 667),
                new TerrariaMusicTrack(44, "大风天",         "Windy Day",             Ev,    146, 232, 198, 4345),
                new TerrariaMusicTrack(52, "雷暴",           "Thunderstorm",          Ev,    128, 156, 238, 4299),
                new TerrariaMusicTrack(40, "沙尘暴",         "Sandstorm",             Ev,    246, 188, 92,  3783),
                new TerrariaMusicTrack(48, "史莱姆雨",       "Slime Rain",            Ev,    92,  198, 255, 23),
                new TerrariaMusicTrack(27, "日食",           "Eclipse",               Ev,    242, 128, 78,  2767),
                new TerrariaMusicTrack(30, "南瓜月",         "Pumpkin Moon",          Ev,    255, 146, 62,  1844),
                new TerrariaMusicTrack(32, "霜月",           "Frost Moon",            Ev,    138, 218, 255, 1958),
                new TerrariaMusicTrack(34, "天界四柱",       "Lunar Pillars",         Ev,    86,  218, 252, 3456),
                new TerrariaMusicTrack(35, "海盗入侵",       "Pirate Invasion",       Ev,    242, 188, 86,  1315),
                new TerrariaMusicTrack(37, "火星暴乱",       "Martian Madness",       Ev,    98,  238, 186, 2799),
                new TerrariaMusicTrack(39, "哥布林军队",     "Goblin Army",           Ev,    126, 206, 138, 361),
                new TerrariaMusicTrack(41, "撒旦军队",       "Old One's Army",        Ev,    224, 118, 242, 3816),
                new TerrariaMusicTrack(6,  "经典标题曲",     "Title (Classic)",       Ev,    138, 214, 156, 576),
                new TerrariaMusicTrack(50, "旅途开始（前奏）","Journey's Beginning",  Ev,    112, 224, 246, 576),
                new TerrariaMusicTrack(51, "旅途开始",       "Journey's Beginning",   Ev,    112, 224, 246, 576),
                new TerrariaMusicTrack(60, "替代标题曲",     "Alt Title",             Ev,    186, 152, 255, 576),
                new TerrariaMusicTrack(89, "旅途终点",       "Journey's End",         Ev,    255, 224, 128, 576),
                new TerrariaMusicTrack(102,"彩虹巨石（前奏）","Rainbow Boulder",      Ev,    255, 148, 224, 5353),
                new TerrariaMusicTrack(103,"彩虹巨石（循环）","Rainbow Boulder Loop", Ev,    255, 148, 224, 5353),

                // Hidden Otherworldly Soundtrack (62..88)
                new TerrariaMusicTrack(62, "异界·雨天",      "OW Rain",               Ow,    96,  204, 248, 5027),
                new TerrariaMusicTrack(63, "异界·白昼",      "OW Day",                Ow,    108, 232, 186, 5028),
                new TerrariaMusicTrack(64, "异界·夜晚",      "OW Night",              Ow,    124, 158, 255, 5029),
                new TerrariaMusicTrack(65, "异界·地下",      "OW Underground",        Ow,    142, 188, 226, 5030),
                new TerrariaMusicTrack(66, "异界·沙漠",      "OW Desert",             Ow,    250, 196, 108, 5031),
                new TerrariaMusicTrack(67, "异界·海洋",      "OW Ocean",              Ow,    78,  218, 246, 5032),
                new TerrariaMusicTrack(68, "异界·蘑菇",      "OW Mushroom",           Ow,    108, 148, 255, 5033),
                new TerrariaMusicTrack(69, "异界·地牢",      "OW Dungeon",            Ow,    118, 196, 224, 5034),
                new TerrariaMusicTrack(70, "异界·太空",      "OW Space",              Ow,    146, 178, 255, 5035),
                new TerrariaMusicTrack(71, "异界·地狱",      "OW Underworld",         Ow,    255, 112, 78,  5036),
                new TerrariaMusicTrack(72, "异界·雪原",      "OW Snow",               Ow,    162, 232, 255, 5037),
                new TerrariaMusicTrack(73, "异界·腐化",      "OW Corruption",         Ow,    188, 122, 255, 5038),
                new TerrariaMusicTrack(74, "异界·地下腐化",  "OW UG Corruption",      Ow,    168, 108, 246, 5039),
                new TerrariaMusicTrack(75, "异界·猩红",      "OW Crimson",            Ow,    252, 98,  112, 5040),
                new TerrariaMusicTrack(76, "异界·地下猩红",  "OW UG Crimson",         Ow,    236, 86,  102, 5041),
                new TerrariaMusicTrack(77, "异界·冰雪",      "OW Ice",                Ow,    138, 224, 255, 5042),
                new TerrariaMusicTrack(78, "异界·地下神圣",  "OW UG Hallow",          Ow,    248, 148, 238, 5043),
                new TerrariaMusicTrack(79, "异界·诡异",      "OW Eerie",              Ow,    232, 108, 138, 5044),
                new TerrariaMusicTrack(80, "异界·Boss2",     "OW Boss 2",             Ow,    255, 96,  96,  5045),
                new TerrariaMusicTrack(81, "异界·Boss1",     "OW Boss 1",             Ow,    252, 124, 104, 5046),
                new TerrariaMusicTrack(82, "异界·入侵",      "OW Invasion",           Ow,    242, 188, 92,  5047),
                new TerrariaMusicTrack(83, "异界·天界四柱",  "OW Lunar Pillars",      Ow,    86,  232, 248, 5048),
                new TerrariaMusicTrack(84, "异界·月亮领主",  "OW Moon Lord",          Ow,    96,  242, 212, 5049),
                new TerrariaMusicTrack(85, "异界·世纪之花",  "OW Plantera",           Ow,    255, 118, 198, 5050),
                new TerrariaMusicTrack(86, "异界·丛林",      "OW Jungle",             Ow,    98,  224, 118, 5051),
                new TerrariaMusicTrack(87, "异界·血肉墙",    "OW Wall of Flesh",      Ow,    255, 88,  104, 5052),
                new TerrariaMusicTrack(88, "异界·神圣",      "OW Hallow",             Ow,    132, 224, 255, 5053)
            };
        }
    }

    public struct LrcWord
    {
        public double TimeSeconds;
        public string Text;
    }

    public sealed class LrcLine
    {
        public double TimeSeconds;
        public string Text = string.Empty;
        public string Translation = string.Empty;
        public LrcWord[] Words;
    }

    // Standard LRC, Enhanced LRC (<mm:ss.xx> word-level karaoke), and bilingual duplicate-timestamp parser.
    public sealed class LrcDocument
    {
        public static readonly LrcDocument Empty = new LrcDocument(new List<LrcLine>(0));

        public readonly List<LrcLine> Lines;
        public bool HasLyrics { get { return Lines.Count > 0; } }

        public LrcDocument(List<LrcLine> lines)
        {
            Lines = lines ?? new List<LrcLine>(0);
        }

        public int FindLineIndex(double timeSeconds)
        {
            int count = Lines.Count;
            if (count == 0 || timeSeconds < Lines[0].TimeSeconds - 0.15) return -1;
            if (timeSeconds >= Lines[count - 1].TimeSeconds) return count - 1;

            int lo = 0;
            int hi = count - 1;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo + 1) >> 1);
                if (Lines[mid].TimeSeconds <= timeSeconds) lo = mid;
                else hi = mid - 1;
            }
            return lo;
        }

        public float GetLineProgress(int index, double timeSeconds)
        {
            if (index < 0 || index >= Lines.Count) return 0f;
            LrcLine line = Lines[index];
            double start = line.TimeSeconds;
            double end = (index + 1 < Lines.Count) ? Lines[index + 1].TimeSeconds : (start + 4.5);
            if (end <= start + 0.1) end = start + 3.0;
            if (end - start > 10.0) end = start + 6.0;

            if (line.Words != null && line.Words.Length > 0)
            {
                int totalChars = Math.Max(1, line.Text.Length);
                int doneChars = 0;
                for (int i = 0; i < line.Words.Length; i++)
                {
                    LrcWord w = line.Words[i];
                    double wEnd = (i + 1 < line.Words.Length) ? line.Words[i + 1].TimeSeconds : end;
                    if (timeSeconds >= wEnd)
                    {
                        doneChars += w.Text.Length;
                    }
                    else if (timeSeconds > w.TimeSeconds)
                    {
                        float wf = (float)((timeSeconds - w.TimeSeconds) / Math.Max(0.05, wEnd - w.TimeSeconds));
                        return Math.Max(0f, Math.Min(1f, (doneChars + w.Text.Length * wf) / totalChars));
                    }
                    else
                    {
                        return Math.Max(0f, Math.Min(1f, (float)doneChars / totalChars));
                    }
                }
                return 1f;
            }

            float prog = (float)((timeSeconds - start) / (end - start));
            return prog < 0f ? 0f : (prog > 1f ? 1f : prog);
        }

        // Parses an original LRC plus an optional translation LRC.
        // Lines sharing a timestamp become one bilingual line (original text + Translation).
        public static LrcDocument ParseBilingual(string mainLrc, string transLrc)
        {
            bool hasMain = !string.IsNullOrWhiteSpace(mainLrc);
            bool hasTrans = !string.IsNullOrWhiteSpace(transLrc);
            if (!hasMain && !hasTrans) return Empty;
            if (!hasTrans) return Parse(mainLrc);
            if (!hasMain) return Parse(transLrc);
            return Parse(mainLrc + "\n" + transLrc);
        }

        public static LrcDocument Parse(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return Empty;

            var rawLines = new List<LrcLine>(64);
            string[] rows = content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            double offsetSec = 0.0;

            for (int r = 0; r < rows.Length; r++)
            {
                string row = rows[r];
                if (string.IsNullOrWhiteSpace(row)) continue;

                // Optional [offset:+/-ms]
                string trimmed = row.Trim();
                if (trimmed.StartsWith("[offset:", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith("]", StringComparison.Ordinal))
                {
                    string numStr = trimmed.Substring(8, trimmed.Length - 9).Trim();
                    double ms;
                    if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out ms))
                    {
                        offsetSec = ms / 1000.0;
                    }
                    continue;
                }

                var stamps = new List<double>(2);
                int pos = 0;
                while (pos < trimmed.Length && trimmed[pos] == '[')
                {
                    int close = trimmed.IndexOf(']', pos + 1);
                    if (close <= pos + 1) break;
                    string tag = trimmed.Substring(pos + 1, close - pos - 1);
                    double tSec;
                    if (TryParseTimestamp(tag, out tSec))
                    {
                        stamps.Add(tSec);
                        pos = close + 1;
                    }
                    else
                    {
                        break;
                    }
                }

                if (stamps.Count == 0) continue;
                string body = trimmed.Substring(pos).Trim();
                if (body.Length == 0) continue;

                LrcWord[] words;
                string cleanText = ParseInlineWords(body, offsetSec, out words);
                if (string.IsNullOrWhiteSpace(cleanText)) continue;

                for (int s = 0; s < stamps.Count; s++)
                {
                    double t = stamps[s] - offsetSec;
                    if (t < 0.0) t = 0.0;
                    rawLines.Add(new LrcLine
                    {
                        TimeSeconds = t,
                        Text = cleanText,
                        Words = words
                    });
                }
            }

            if (rawLines.Count == 0) return Empty;

            // Stable sort (time, then original appearance order) so that when an original lyric block is
            // followed by its translation block, the original always precedes the translation on ties.
            // List.Sort is an unstable introsort and could otherwise swap original/translation randomly.
            int[] order = new int[rawLines.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = rawLines[a].TimeSeconds.CompareTo(rawLines[b].TimeSeconds);
                return c != 0 ? c : a.CompareTo(b);
            });

            // Merge bilingual lines sharing the same timestamp (within 0.05s)
            var merged = new List<LrcLine>(rawLines.Count);
            for (int oi = 0; oi < order.Length; oi++)
            {
                LrcLine cur = rawLines[order[oi]];
                if (merged.Count > 0 && Math.Abs(cur.TimeSeconds - merged[merged.Count - 1].TimeSeconds) <= 0.05 &&
                    string.IsNullOrEmpty(merged[merged.Count - 1].Translation))
                {
                    merged[merged.Count - 1].Translation = cur.Text;
                }
                else
                {
                    merged.Add(cur);
                }
            }

            return new LrcDocument(merged);
        }

        private static string ParseInlineWords(string body, double offsetSec, out LrcWord[] words)
        {
            words = null;
            if (body.IndexOf('<') < 0 || body.IndexOf('>') < 0) return body;

            var list = new List<LrcWord>(12);
            var sb = new StringBuilder(body.Length);
            int i = 0;
            bool hasCurrent = false;
            double curTime = 0.0;
            int chunkStart = 0;

            while (i < body.Length)
            {
                if (body[i] == '<')
                {
                    int close = body.IndexOf('>', i + 1);
                    if (close > i + 1)
                    {
                        double t;
                        if (TryParseTimestamp(body.Substring(i + 1, close - i - 1), out t))
                        {
                            if (hasCurrent && sb.Length > chunkStart)
                            {
                                list.Add(new LrcWord
                                {
                                    TimeSeconds = Math.Max(0.0, curTime - offsetSec),
                                    Text = sb.ToString(chunkStart, sb.Length - chunkStart)
                                });
                            }
                            curTime = t;
                            hasCurrent = true;
                            chunkStart = sb.Length;
                            i = close + 1;
                            continue;
                        }
                    }
                }
                sb.Append(body[i]);
                i++;
            }

            if (hasCurrent && sb.Length > chunkStart)
            {
                list.Add(new LrcWord
                {
                    TimeSeconds = Math.Max(0.0, curTime - offsetSec),
                    Text = sb.ToString(chunkStart, sb.Length - chunkStart)
                });
            }

            if (list.Count > 0) words = list.ToArray();
            return sb.ToString().Trim();
        }

        private static bool TryParseTimestamp(string tag, out double seconds)
        {
            seconds = 0.0;
            if (string.IsNullOrEmpty(tag)) return false;
            int colon = tag.IndexOf(':');
            if (colon <= 0 || colon >= tag.Length - 1) return false;
            int mins;
            if (!int.TryParse(tag.Substring(0, colon), NumberStyles.Integer, CultureInfo.InvariantCulture, out mins) || mins < 0)
            {
                return false;
            }
            double secs;
            if (!double.TryParse(tag.Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out secs) || secs < 0.0 || secs >= 120.0)
            {
                return false;
            }
            seconds = mins * 60.0 + secs;
            return true;
        }
    }

    public sealed class MusicPlayerSettings
    {
        public const int SceneCount = 5;

        public bool IslandVisible;
        public bool IslandLocked;
        public MusicSourceMode SourceMode = MusicSourceMode.TerrariaJukebox;
        public MusicRepeatMode RepeatMode = MusicRepeatMode.ListLoop;
        public MusicLyricStyle LyricStyle = MusicLyricStyle.TopBar;
        public bool AutoDuckVanillaBgm = true;
        public int DuckRemainingPercent; // 0..50
        public bool ShowSpectrum = true;
        public bool DynamicCoverColor = true;
        public bool LyricGlow = true;
        public int LyricScalePercent = 100; // 60..160
        public int LocalVolumePercent = 75;
        public int VanillaVolumeBoostPercent = 140; // 100..200 (compensates Terraria's -5.94 dB XACT curve)
        public int SelectedTerrariaTrackId;
        public bool TerrariaJukeboxActive;
        public float IslandX = -1f;
        public float IslandY = -1f;
        public readonly int[] SceneOverrides = new int[SceneCount];
        public readonly HashSet<int> FavoriteTracks = new HashSet<int>();

        public void Clamp()
        {
            if (SourceMode != MusicSourceMode.TerrariaJukebox && SourceMode != MusicSourceMode.LocalLibrary)
                SourceMode = MusicSourceMode.TerrariaJukebox;
            if ((int)RepeatMode < 0 || (int)RepeatMode > 2) RepeatMode = MusicRepeatMode.ListLoop;
            if ((int)LyricStyle < 0 || (int)LyricStyle > 2) LyricStyle = MusicLyricStyle.TopBar;
            if (DuckRemainingPercent < 0) DuckRemainingPercent = 0;
            if (DuckRemainingPercent > 50) DuckRemainingPercent = 50;
            if (LocalVolumePercent < 0) LocalVolumePercent = 0;
            if (LocalVolumePercent > 100) LocalVolumePercent = 100;
            if (LyricScalePercent < 60) LyricScalePercent = 60;
            if (LyricScalePercent > 160) LyricScalePercent = 160;
            if (VanillaVolumeBoostPercent < 100) VanillaVolumeBoostPercent = 100;
            if (VanillaVolumeBoostPercent > 200) VanillaVolumeBoostPercent = 200;
            if (SelectedTerrariaTrackId < 0 || SelectedTerrariaTrackId > 104) SelectedTerrariaTrackId = 0;
            for (int i = 0; i < SceneOverrides.Length; i++)
            {
                if (SceneOverrides[i] < 0 || SceneOverrides[i] > 104) SceneOverrides[i] = 0;
            }
        }
    }

    public static class MusicPlayerCodec
    {
        private const string Header = "JMR_MUSIC_PLAYER_V1";

        public static string Encode(MusicPlayerSettings s)
        {
            if (s == null) s = new MusicPlayerSettings();
            s.Clamp();
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(320);
            sb.AppendLine(Header);
            sb.Append("islandVisible=").AppendLine(s.IslandVisible ? "1" : "0");
            sb.Append("islandLocked=").AppendLine(s.IslandLocked ? "1" : "0");
            sb.Append("source=").AppendLine(((int)s.SourceMode).ToString(ci));
            sb.Append("repeat=").AppendLine(((int)s.RepeatMode).ToString(ci));
            sb.Append("lyric=").AppendLine(((int)s.LyricStyle).ToString(ci));
            sb.Append("autoDuck=").AppendLine(s.AutoDuckVanillaBgm ? "1" : "0");
            sb.Append("duckRem=").AppendLine(s.DuckRemainingPercent.ToString(ci));
            sb.Append("spectrum=").AppendLine(s.ShowSpectrum ? "1" : "0");
            sb.Append("dynColor=").AppendLine(s.DynamicCoverColor ? "1" : "0");
            sb.Append("lyricGlow=").AppendLine(s.LyricGlow ? "1" : "0");
            sb.Append("lyricScale=").AppendLine(s.LyricScalePercent.ToString(ci));
            sb.Append("localVol=").AppendLine(s.LocalVolumePercent.ToString(ci));
            sb.Append("vanillaBoost=").AppendLine(s.VanillaVolumeBoostPercent.ToString(ci));
            sb.Append("trackId=").AppendLine(s.SelectedTerrariaTrackId.ToString(ci));
            sb.Append("jukebox=").AppendLine(s.TerrariaJukeboxActive ? "1" : "0");
            sb.Append("ix=").AppendLine(s.IslandX.ToString("0.#", ci));
            sb.Append("iy=").AppendLine(s.IslandY.ToString("0.#", ci));

            sb.Append("scenes=");
            for (int i = 0; i < s.SceneOverrides.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(s.SceneOverrides[i].ToString(ci));
            }
            sb.AppendLine();

            sb.Append("favs=");
            bool first = true;
            foreach (int id in s.FavoriteTracks)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(id.ToString(ci));
            }
            sb.AppendLine();
            return sb.ToString();
        }

        public static MusicPlayerSettings Decode(string text)
        {
            MusicPlayerSettings s = new MusicPlayerSettings();
            if (string.IsNullOrEmpty(text)) return s;

            try
            {
                string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                if (lines.Length == 0 || !string.Equals(lines[0].Trim(), Header, StringComparison.Ordinal))
                {
                    return s;
                }

                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "islandVisible": s.IslandVisible = v == "1"; break;
                        case "islandLocked": s.IslandLocked = v == "1"; break;
                        case "source": s.SourceMode = (MusicSourceMode)ParseInt(v, (int)MusicSourceMode.TerrariaJukebox); break;
                        case "repeat": s.RepeatMode = (MusicRepeatMode)ParseInt(v, 0); break;
                        case "lyric": s.LyricStyle = (MusicLyricStyle)ParseInt(v, 1); break;
                        case "autoDuck": s.AutoDuckVanillaBgm = v == "1"; break;
                        case "duckRem": s.DuckRemainingPercent = ParseInt(v, 0); break;
                        case "spectrum": s.ShowSpectrum = v == "1"; break;
                        case "dynColor": s.DynamicCoverColor = v == "1"; break;
                        case "lyricGlow": s.LyricGlow = v == "1"; break;
                        case "lyricScale": s.LyricScalePercent = ParseInt(v, 100); break;
                        case "localVol": s.LocalVolumePercent = ParseInt(v, 75); break;
                        case "vanillaBoost": s.VanillaVolumeBoostPercent = ParseInt(v, 140); break;
                        case "trackId": s.SelectedTerrariaTrackId = ParseInt(v, 0); break;
                        case "jukebox": s.TerrariaJukeboxActive = v == "1"; break;
                        case "ix": s.IslandX = ParseFloat(v, -1f); break;
                        case "iy": s.IslandY = ParseFloat(v, -1f); break;
                        case "scenes":
                            string[] sp = v.Split(',');
                            for (int idx = 0; idx < sp.Length && idx < s.SceneOverrides.Length; idx++)
                            {
                                s.SceneOverrides[idx] = ParseInt(sp[idx], 0);
                            }
                            break;
                        case "favs":
                            s.FavoriteTracks.Clear();
                            if (!string.IsNullOrEmpty(v))
                            {
                                string[] fp = v.Split(',');
                                for (int idx = 0; idx < fp.Length; idx++)
                                {
                                    int id = ParseInt(fp[idx], 0);
                                    if (id > 0 && id <= 104) s.FavoriteTracks.Add(id);
                                }
                            }
                            break;
                    }
                }
                s.Clamp();
                return s;
            }
            catch
            {
                return new MusicPlayerSettings();
            }
        }

        private static int ParseInt(string raw, int fallback)
        {
            int val;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val) ? val : fallback;
        }

        private static float ParseFloat(string raw, float fallback)
        {
            float val;
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && !float.IsNaN(val) && !float.IsInfinity(val) ? val : fallback;
        }
    }
}
