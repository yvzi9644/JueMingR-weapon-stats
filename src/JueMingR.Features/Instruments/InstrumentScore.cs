using System;
using System.Collections.Generic;

namespace JueMingR.Features.Instruments
{
    // Worker-local V1 data. Only the eight finished versions survive import.
    internal sealed class InstrumentScore
    {
        internal static readonly int[] Items = { 508, 507, 1305, 4057, 4372, 4715, 4673, 494 };
        private static readonly string[] Names = { "竖琴", "铃铛", "吉他斧", "雨歌", "常春藤", "星星吉他", "鼓槌", "魔法竖琴" };
        internal const int Guitars = -1;
        internal string Name;
        internal int Tempo = 90, Beats = 4, GridPerBeat = 1, TotalGrids;
        internal int BarSize => Beats * GridPerBeat;

        internal sealed class Part
        {
            internal int Number, Line, Target, Key = 60, Grids;
            internal string Kind, Instrument;
            internal readonly List<Hit> Hits = new List<Hit>();
            internal string Label => $"第 {Number} 段 · {Instrument ?? "通用"}{Kind}";
        }

        internal readonly struct Hit
        {
            // Value is a zero-based band, an absolute semitone, or a root
            // class (minor chords use classes 12..23). Rests have no Hit.
            internal readonly int Grid, Value, Line;
            internal readonly string Symbol;
            internal Hit(int grid, int value, int line, string symbol)
            {
                Grid = grid;
                Value = value;
                Line = line;
                Symbol = symbol;
            }

            internal string Location(int barSize) =>
                $"第 {Line} 行第 {Grid / barSize + 1} 小节第 {Grid % barSize + 1} 格「{Symbol}」";
        }

        internal static int Item(string name)
        {
            if (name == "吉他") return Guitars;
            int index = Array.IndexOf(Names, name);
            return index < 0 ? 0 : Items[index];
        }

        internal static string Family(int item)
        {
            switch (item)
            {
                case 508: case 507: case 494: return "旋律";
                case Guitars: case 4057: case 4372: case 4715: return "和弦";
                default: return null;
            }
        }

        // Each part has exactly one coverage key. Keep lower priorities even
        // when shadowed, so two group parts conflict in either file order.
        private readonly Dictionary<string, Part> parts = new Dictionary<string, Part>();

        internal void Add(Part part)
        {
            string key = part.Instrument ?? part.Kind;
            if (parts.TryGetValue(key, out Part earlier))
                throw new FormatException($"第 {earlier.Line} 行和第 {part.Line} 行都写了{key}的乐谱，请只保留一段。");
            if (TotalGrids != 0 && TotalGrids != part.Grids)
                throw new FormatException($"第 {part.Line} 行开始的第 {part.Number} 段有 {part.Grids / BarSize} 小节，" +
                    $"请与第 1 段的 {TotalGrids / BarSize} 小节保持一致。");
            parts.Add(key, part);
            TotalGrids = part.Grids;
        }

        internal Part Select(int item)
        {
            if (parts.TryGetValue(Names[Array.IndexOf(Items, item)], out Part part)) return part;
            string family = Family(item);
            if (family == "和弦" && parts.TryGetValue("吉他", out part)) return part;
            return family != null && parts.TryGetValue(family, out part) ? part : null;
        }

        internal long TimeUs(int grid, int tempo)
        {
            int units = tempo * GridPerBeat;
            return (60000000L * grid + units / 2) / units;
        }
    }
}
