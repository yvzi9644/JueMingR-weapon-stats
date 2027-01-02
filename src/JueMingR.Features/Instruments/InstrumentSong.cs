using System;
using System.Collections.Generic;
using System.Threading;

namespace JueMingR.Features.Instruments
{
    // Grid is the exact shared position. SourceUs is its rounded time at the
    // score's original tempo, never the clock used to schedule a strike.
    public readonly struct InstrumentEvent
    {
        public readonly long SourceUs;
        public readonly int Grid;
        public readonly int Index;
        public readonly float Pitch;

        internal InstrumentEvent(long sourceUs, int grid, int index, float pitch)
        {
            SourceUs = sourceUs;
            Grid = grid;
            Index = index;
            Pitch = pitch;
        }
    }

    public sealed class InstrumentVersion
    {
        public int ItemType { get; }
        public bool HasScore { get; }
        public bool Playable => Events.Count != 0;
        public bool Adapted { get; }
        public int Tempo { get; }
        public int Transpose { get; }
        public string Reason { get; }
        public long DurationUs { get; }

        // The worker publishes one ordered read-only view. Seeking and
        // switching versions never modify the library's cached events.
        public IReadOnlyList<InstrumentEvent> Events { get; }

        internal InstrumentVersion(int itemType, string reason, bool hasScore)
        {
            ItemType = itemType;
            Reason = reason;
            HasScore = hasScore;
            Events = Array.Empty<InstrumentEvent>();
        }

        internal InstrumentVersion(int itemType, string reason, InstrumentEvent[] events,
            InstrumentScore score, int tempo, int transpose) : this(itemType, reason, true)
        {
            Events = Array.AsReadOnly(events);
            DurationUs = score.TimeUs(score.TotalGrids, tempo);
            Tempo = tempo;
            Transpose = transpose;
            Adapted = tempo < score.Tempo;
        }
    }

    public sealed class InstrumentSong
    {
        public const int MaximumBytes = 4 * 1024 * 1024;
        public string Name { get; }
        public int Tempo { get; }
        public int GridPerBeat { get; }
        public int TotalGrids { get; }
        public long DurationUs { get; }
        public IReadOnlyList<InstrumentVersion> Versions { get; }

        private InstrumentSong(InstrumentScore score, InstrumentVersion[] versions)
        {
            Name = score.Name;
            Tempo = score.Tempo;
            GridPerBeat = score.GridPerBeat;
            TotalGrids = score.TotalGrids;
            DurationUs = score.TimeUs(TotalGrids, Tempo);
            Versions = Array.AsReadOnly(versions);
        }

        public InstrumentVersion Find(int itemType)
        {
            for (int i = 0; i < Versions.Count; i++)
                if (Versions[i].ItemType == itemType) return Versions[i];
            return null;
        }

        // This header hint may survive an invalid body. It does not validate
        // the score or determine the filename shown in the library.
        public static string ReadName(byte[] source)
        {
            if (source == null || source.Length > MaximumBytes) return null;
            try { return new InstrumentScoreReader(source, CancellationToken.None).ReadName(); }
            catch (FormatException) { return null; }
        }

        public static InstrumentSong Parse(byte[] source, CancellationToken cancellation = default(CancellationToken))
        {
            cancellation.ThrowIfCancellationRequested();
            if (source == null || source.Length == 0) throw new FormatException("乐谱文件为空。");
            if (source.Length > MaximumBytes) throw new FormatException("乐谱文件不能超过 4 MiB。");
            var score = new InstrumentScoreReader(source, cancellation).Read();
            var versions = InstrumentArrangement.Create(score, cancellation);
            cancellation.ThrowIfCancellationRequested();
            return new InstrumentSong(score, versions);
        }
    }
}
