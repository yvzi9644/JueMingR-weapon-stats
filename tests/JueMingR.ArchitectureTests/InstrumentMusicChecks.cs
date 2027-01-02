using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using JueMingR.Features.Instruments;

namespace JueMingR.ArchitectureTests
{
    internal static partial class InstrumentMusicChecks
    {
        private const string Title = "曲名=练习\n";
        private const string Tune = "类型=旋律\n";
        private const string Chords = "类型=和弦\n";
        private const string Guitar = "类型=指法\n乐器=吉他\n";
        private const string Axe = "类型=指法\n乐器=吉他斧\n";
        private const string Drums = "类型=指法\n乐器=鼓槌\n";

        // In-memory format, arrangement and playback boundaries. No audio,
        // shipped scores, library state or Terraria process.
        internal static void Check(List<string> failures)
        {
            foreach (Action test in new Action[] { Syntax, InvalidFields, InvalidRows, Limits, AllInstruments,
                Selection, Melody, GuitarChords, Timing, Handoff, FractionalHandoff, DenseInput })
                try { test(); }
                catch (Exception ex) { failures.Add("Instrument score " + test.Method.Name + ": " + ex); }
        }

        private static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
        private static InstrumentSong Parse(string body) => InstrumentSong.Parse(Bytes(Title + body));

        private static void Reject(byte[] bytes, params string[] details)
        {
            try { InstrumentSong.Parse(bytes); }
            catch (FormatException ex)
            {
                Require(ex.Message.Length > 0 && ex.Message.Length <= 512 && details.All(d => ex.Message.Contains(d)),
                    "expected " + string.Join(", ", details) + " in " + ex.Message);
                return;
            }
            throw new InvalidOperationException("accepted invalid input, expected " + string.Join(", ", details));
        }

        private static void Syntax()
        {
            byte[] bytes = Bytes("\ufeff\r\n 版本\t= 1\r\n\t曲名 = 名=称 \t\r\n \t \n" +
                "类型 = 指法\r\n 乐器=吉他\t\r\n1 0 5 -|1\t1 5 - |");
            var song = InstrumentSong.Parse(bytes);
            Require(song.Name == "名=称" && InstrumentSong.ReadName(bytes) == song.Name &&
                song.Tempo == 90 && song.GridPerBeat == 1 && song.TotalGrids == 8 && song.DurationUs == 5333333,
                "BOM, mixed line endings, first equals, last unterminated line and defaults");
            var guitar = song.Find(4057);
            Require(guitar.Events.Select(e => e.Grid).SequenceEqual(new[] { 0, 2, 4, 5, 6 }) &&
                guitar.Events.Select(e => e.Index).SequenceEqual(new[] { 0, 4, 0, 0, 4 }) &&
                guitar.Events.Select(e => e.SourceUs).SequenceEqual(new long[] { 0, 1333333, 2666667, 3333333, 4000000 }),
                "first exercise, no invented attacks at rests or holds");
            song = Parse("每拍格数=1\n拍号=6/8\n速度=180\n" + Tune + "0 0 0 0 0 1 |\n \n- - 1 0 0 0|");
            Require(song.DurationUs == 4000000 && song.TotalGrids == 12 &&
                song.Find(508).Events.Select(e => e.Grid).SequenceEqual(new[] { 5, 8 }), "6/8 and cross-row hold");
            var corrupt = Bytes(Title + Tune).Concat(new byte[] { 0xc0, 0xaf }).ToArray();
            Require(InstrumentSong.ReadName(corrupt) == "练习" && InstrumentSong.ReadName(Bytes(Tune + Title)) == null,
                "header hint ignores malformed body and never uses section data");
            Reject(corrupt, "第 3 行", "UTF-8");
            Reject(Bytes("曲名=坏\r类型=旋律\n1 2 3 0|"), "第 1 行", "换行");
            Reject(Bytes("\ufeff\ufeff" + Title + Tune + "1 2 3 0|"), "BOM");
            Reject(Bytes("MThd\0\0\0\u0006"), "第 1 行");
        }

        private static void InvalidFields()
        {
            const string row = "1 0 0 0 |";
            Reject(null, "为空");
            Reject(new byte[0], "为空");
            Reject(Bytes(Tune + row), "曲名");
            Reject(Bytes(Title), "类型");
            Reject(Bytes(Title + Tune), "第 2 行", "谱行");
            Reject(Bytes(Title + "类型=指法\n" + row), "第 2 行", "乐器");
            Reject(Bytes(Title + Tune + "乐器=吉他\n" + row), "第 3 行", "吉他");
            Reject(Bytes(Title + Chords + "乐器=吉他斧\nG 0 0 0|"), "第 3 行", "吉他斧");
            Reject(Bytes(Title + Guitar + "调号=1=C\n" + row), "调号");
            Reject(Bytes(Title + Tune + row + "\n乐器=竖琴"), "第 4 行", "谱行之前");
            Reject(Bytes(Title + Tune + "速度=110\n" + row), "第 3 行", "第一段之前");
            Reject(Bytes(Title + "乐器=竖琴\n" + Tune + row), "第 2 行", "类型之后");
            Reject(Bytes(Title + Title + Tune + row), "重复");
            Reject(Bytes(Title + Guitar + "乐器=雨歌\n" + row), "重复");
            Reject(Bytes(Title + Tune + "调号=1=C\n调号=1=G\n" + row), "重复");
            foreach (string field in new[] { "版本=2", "版本=01", "拍号=1/1", "拍号=32/32", "拍号=33/4", "拍号=4/8/4",
                "拍号=0/2", "拍号=3 /4", "每拍格数=0", "每拍格数=17", "速度=1.2", "速度=+1", "速度=０１", "速度=0",
                "速度=1000", "速度=" + new string('9', 5000), "节拍=90", "类型=合奏", "速度= \t", "类型＝和弦" })
                Reject(Bytes(Title + field + "\n" + Tune + row), "第 2 行");
            foreach (string field in new[] { "调号=1=", "调号=1=c", "调号=2=C", "调号=1=C##", "调号=1=Cb#",
                "调号=1= C", "调号=1=H", "乐器=吉它", "乐器=鼓槌" })
                Reject(Bytes(Title + Tune + field + "\n" + row), "第 3 行");
            foreach (string name in new[] { " ", "\u3000", "名\t称", "名\u2028称", "名\u2029称", "名\0称", new string('名', 41) })
            {
                var invalid = Bytes("曲名=" + name + "\n" + Tune + row);
                Require(InstrumentSong.ReadName(invalid) == null, "invalid name used for import");
                Reject(invalid, "曲名");
            }
        }

        private static void InvalidRows()
        {
            Reject(Bytes(Title + "\n" + Guitar + "1 0 5 |"), "第 5 行", "第 1 小节", "3 格", "还差 1 格");
            Reject(Bytes(Title + Guitar + "1 0 5 1 |\n\n1 0 - 5 |"), "第 6 行", "第 1 段", "第 2 小节", "第 3 格", "延音");
            Reject(Bytes(Title + Guitar + "1 0 5 1 |\n" + Drums + "- - 5 0|"), "第 2 段", "第 1 格");
            Reject(Bytes(Title + Guitar + "1 9 0 0 |"), "第 2 格", "1 到 6 档");
            Reject(Bytes(Title + Guitar + "1 9 10 0 |"), "第 2 格", "第 3 格");
            Reject(Bytes(Title + Tune + "1 2=3 3 0 |"), "第 3 行", "第 2 格", "2=3");
            Reject(Bytes(Title + Tune + "1 2\n3 0 |"), "第 3 行", "还差 2 格", "|");
            Reject(Bytes(Title + Tune + "曲名=错放|\n1 2 3 0|"), "曲名", "第一段之前");
            Reject(Bytes(Title + Guitar + "1 0 5 0 |\n" + Drums + "1 0 0 0|1 0 0 0|"), "第 5 行", "小节");
            Reject(Bytes(Title + Tune + "0 0 0 0 |"), "第 2 行", "起音");
            foreach (string row in new[] { "|1 2 3 0|", "1 2 3 0||", "1 2 3 0", "1 2\n3 0 |", "1 2 3 0 0|",
                "1 2 3 0｜", "1　2 3 0 0|", "1 2 3 0 | // 注释", "- 1 2 0 |" })
                Reject(Bytes(Title + Tune + row), "第 3 行");
            foreach (string symbol in new[] { "8", "11", "0'", "##4", "#", "bb7", "b", "1',", "1’", "1，", "♯4", "１", "C", "00" })
                Reject(Bytes(Title + Tune + symbol + " 0 0 0|"), "第 1 格", "旋律");
            foreach (string symbol in new[] { "G7", "G/B", "Am7", "am", "M", "m", "F##", "AbM", "Cmm", "Bm#", "A♭" })
                Reject(Bytes(Title + Chords + symbol + " 0 0 0|"), "第 1 格", "和弦");
        }

        private static void Limits()
        {
            var row = Bytes(Title + Tune + "1 0 0 0 |");
            var maximum = new byte[InstrumentSong.MaximumBytes];
            Array.Copy(row, maximum, row.Length);
            for (int i = row.Length; i < maximum.Length; i++) maximum[i] = 32;
            Require(InstrumentSong.Parse(maximum).TotalGrids == 4, "exact byte bound");
            Reject(new byte[InstrumentSong.MaximumBytes + 1], "4 MiB");
            const string fast = "速度=999\n每拍格数=2\n";
            string repeated = string.Concat(Enumerable.Repeat("1 1 1 1 1 1 1 1|", 8192));
            Require(Parse(fast + Tune + repeated).Find(508).Events.Count == 65536, "exact attack bound");
            Reject(Bytes(Title + fast + Tune + repeated + "1 0 0 0 0 0 0 0|"), "65536");
            Reject(Bytes(Title + fast + Tune + repeated + "\n" + Drums + "1 0 0 0 0 0 0 0|"), "65536");
            string hour = "速度=1\n" + Tune + string.Concat(Enumerable.Repeat("1 0 0 0|", 15));
            Require(Parse(hour).DurationUs == 3600000000L, "one hour, wide microsecond arithmetic");
            Reject(Bytes(Title + hour + "1 0 0 0|"), "60 分钟");
            // 640,000 silent grids push 3600 * gap beyond Int32. There are
            // still only two attacks, both playable at the original speed.
            string quiet = string.Concat(Enumerable.Repeat("0 ", 16)) + "|";
            string hit = "1" + quiet.Substring(1);
            var sparse = Parse("拍号=1/16\n速度=999\n每拍格数=16\n" + Axe + hit +
                string.Concat(Enumerable.Repeat(quiet, 40000)) + hit).Find(1305);
            Require(sparse.Tempo == 999 && sparse.Events.Count == 2 && sparse.Events[1].Grid == 640016,
                "long rests, wide gap arithmetic, no invented attacks");
            try { InstrumentSong.Parse(row, new CancellationToken(true)); }
            catch (OperationCanceledException) { return; }
            throw new InvalidOperationException("cancelled import published a score");
        }
    }
}
