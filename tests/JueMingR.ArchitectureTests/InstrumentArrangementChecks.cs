using System;
using System.Linq;
using JueMingR.Features.Instruments;

namespace JueMingR.ArchitectureTests
{
    internal static partial class InstrumentMusicChecks
    {
        private static void Bands(InstrumentVersion version, int shift, params int[] oneBased)
        {
            Require(version.HasScore && version.Playable && version.Transpose == shift &&
                version.Events.Select(e => e.Index + 1).SequenceEqual(oneBased), "wrong bands/shift: " + version.ItemType);
        }

        private static void AllInstruments()
        {
            string[] names = { "竖琴", "铃铛", "吉他斧", "雨歌", "常春藤", "星星吉他", "鼓槌", "魔法竖琴" };
            int[] items = { 508, 507, 1305, 4057, 4372, 4715, 4673, 494 };
            int[] counts = { 13, 13, 13, 6, 6, 6, 10, 25 };
            string body = "";
            for (int i = 0; i < items.Length; i++)
            {
                string intro = "类型=指法\n乐器=" + names[i] + "\n";
                body += intro + "1 " + counts[i] + " - 0 |\n";
                Reject(Bytes(Title + intro + (counts[i] + 1) + " 0 0 0|"), "第 1 格", names[i]);
            }
            var song = Parse(body);
            Require(song.Versions.Count == 8 && song.Find(1) == null && song.Versions.All(v =>
                v.Playable && !v.Adapted && v.Tempo == 90 && v.DurationUs == song.DurationUs && v.Reason.Length > 0),
                "eight named parts at source tempo");
            for (int i = 0; i < items.Length; i++) Bands(song.Find(items[i]), 0, 1, counts[i]);
            var magic = Parse("类型=指法\n乐器=魔法竖琴\n1 12 13 25|").Find(494);
            Require(magic.Events.Select(e => e.Pitch).SequenceEqual(new[] { -1f, -1f / 12, 0f, 1f }),
                "continuous native pitch at both ends and the centre");
        }

        private static void Selection()
        {
            const string generic = Chords + "C 0 0 0|\n";
            const string group = Guitar + "2 0 0 0|\n";
            const string rain = Chords + "乐器=雨歌\nC Cm 0 0 |\n";
            const string ivy = "类型=指法\n乐器=常春藤\n6 0 0 0|\n";
            foreach (string body in new[] { generic + group + rain + ivy, ivy + rain + group + generic })
            {
                var song = Parse(body);
                var impossible = song.Find(4057);
                Require(impossible.HasScore && !impossible.Playable && !impossible.Adapted &&
                    impossible.DurationUs == 0 && impossible.Tempo == 0 && impossible.Reason.Contains("雨歌") &&
                    impossible.Reason.Contains("第 1 格") && impossible.Reason.Contains("第 2 格"), "never fall back from solo");
                Bands(song.Find(4715), 0, 2);
                Bands(song.Find(4372), 0, 6);
                Require(song.Versions.Count(v => v.HasScore) == 3 && !song.Find(1305).HasScore, "axe is not in guitar group");
            }
            Bands(Parse(generic + ivy).Find(4057), 0, 4);
            Reject(Bytes(Title + generic + generic), "第 2 行", "第 4 行");
            Reject(Bytes(Title + group + Chords + "乐器=吉他\nG 0 0 0|"), "第 2 行", "第 5 行");
            Reject(Bytes(Title + rain + "类型=指法\n乐器=雨歌\n2 0 0 0|"), "第 2 行", "第 5 行");
            Reject(Bytes(Title + ivy + "类型=指法\n1 0 0 0|"), "第 5 行", "乐器");
            var unavailable = Parse(Chords + "C Cm 0 0|");
            Require(unavailable.Versions.All(v => !v.Playable && !string.IsNullOrEmpty(v.Reason)) &&
                unavailable.Versions.Count(v => v.HasScore) == 3, "valid but no playable version");
        }

        private static void Melody()
        {
            var song = Parse(Tune + "调号=1=C\n1 2 3 - | 3 2 1 - |");
            Bands(song.Find(508), 0, 1, 2, 3, 3, 2, 1);
            Bands(song.Find(507), 12, 1, 2, 3, 3, 2, 1);
            Bands(song.Find(494), 0, 1, 3, 5, 5, 3, 1);
            Require(!song.Find(507).Adapted, "transposition alone retains original-speed grade");
            Bands(Parse(Tune + "4 5 0 0 |").Find(508), 1, 4, 5);
            Bands(Parse(Tune + "调号=1=Db\n#4 b7 1' 1,|").Find(494), 11, 19, 23, 25, 1);
            Bands(Parse(Tune + "调号=1=Cb\n1 1' 1'' -|").Find(508), 1, 1, 7, 13);
            Bands(Parse(Tune + "调号=1=B#\n1 1' 1'' -|").Find(508), -12, 1, 7, 13);
            Bands(Parse(Tune + "1,, 1, 1 0 |").Find(508), 24, 1, 7, 13);
            song = Parse(Tune + "调号=1=D\n乐器=竖琴\n1 2 0 0|\n" + Tune + "1 2 0 0|");
            Bands(song.Find(508), 0, 2, 3);
            Bands(song.Find(494), 0, 1, 3);
            song = Parse(Tune + "3 - - -|\n0 0 4 0|");
            Bands(song.Find(494), 0, 5, 6);
            foreach (int item in new[] { 507, 508 })
                Require(!song.Find(item).Playable && song.Find(item).HasScore &&
                    song.Find(item).Reason.Contains("第 3 行第 1 小节第 1 格") &&
                    song.Find(item).Reason.Contains("第 4 行第 2 小节第 3 格"), "odd semitone conflict points to both notes");
            song = Parse(Tune + "1, 1 1' #1'|");
            Require(song.Versions.All(v => !v.Playable) && song.Find(494).Reason.Contains("两个八度"),
                "no octave wrapping or omitted pitch");
        }

        private static void GuitarChords()
        {
            var song = Parse(Chords + "乐器=吉他\nD A Bm F#m | G D G A |");
            foreach (int item in new[] { 4057, 4372, 4715 })
                Bands(song.Find(item), 5, 1, 5, 6, 3, 4, 1, 4, 5);
            Bands(Parse(Chords + "G Am Bm C|D Em B# Cbm|").Find(4057), 0, 1, 2, 3, 4, 5, 6, 4, 3);
            Bands(Parse(Chords + "C# Db 0 0|").Find(4057), 1, 5, 5);
            var conflict = Parse(Chords + "G 0 0 0|\n0 0 Gm 0|").Find(4715);
            Require(!conflict.Playable && conflict.Reason.Contains("第 3 行") && conflict.Reason.Contains("第 4 行") &&
                conflict.Reason.Contains("Gm"), "no silent chord quality conversion");
        }

        private static void Timing()
        {
            const string header = "每拍格数=2\n速度=150\n";
            const string pair = "0 0 0 0 0 0 0 1 |\n1 0 0 0 0 0 0 0 |\n";
            const string single = "0 0 0 0 0 0 0 1 |\n- - - - 0 0 0 0 |\n";
            var song = Parse(header + Guitar + pair + Axe + pair + Drums + single);
            var guitar = song.Find(4057);
            var axe = song.Find(1305);
            Require(guitar.Adapted && guitar.Tempo == 138 && guitar.DurationUs == 3478261 &&
                axe.Adapted && axe.Tempo == 75 && axe.DurationUs == 6400000 && song.DurationUs == 3200000,
                "minimum gap over bar line, absolute tempo and duration");
            Require(axe.Events[0].SourceUs == 1400000 && guitar.Events[1].SourceUs == 1600000,
                "shared original positions despite slowdown");
            var drum = song.Find(4673);
            Require(!drum.Adapted && drum.Tempo == 150 && drum.DurationUs == song.DurationUs && drum.Events.Count == 1,
                "single attack with leading and trailing silence never slowed");
            const string dense = "1 2 3 4 0 0 0 0 0 0 0 0 0 0 0 0|\n";
            song = Parse("速度=999\n每拍格数=4\n" + Guitar + dense + Axe + dense);
            Require(song.Find(4372).Tempo == 69 && song.Find(1305).Tempo == 37, "four grids per beat speed caps");
            song = Parse("速度=120\n每拍格数=2\n" + Guitar + "1 - 5 - 1 1 5 - | 1 - 0 0 5 - - 0 |\n" +
                Drums + "1 0 5 0 1 0 5 0 | 1 0 5 0 1 0 5 0 |");
            Require(song.DurationUs == 4000000 && song.Find(4057).Events.Count == 7 && song.Find(4673).Events.Count == 8 &&
                song.Versions.Where(v => v.Playable).All(v => v.Tempo == 120), "alternate versions share one duration");
        }
    }
}
