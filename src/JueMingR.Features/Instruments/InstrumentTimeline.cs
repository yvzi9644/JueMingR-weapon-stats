using System;

namespace JueMingR.Features.Instruments
{
    // The local player's one playback session owns this cursor. Only accepted
    // world updates advance it; pauses never build up a wall-clock backlog.
    public sealed class InstrumentTimeline
    {
        // 60 updates/second * 60 seconds/minute. An update is exactly
        // Tempo * GridPerBeat units. Rounded display times never schedule
        // notes, even after switching versions part way through a grid.
        private const long UnitsPerGrid = 3600;
        private readonly InstrumentSong song;
        private readonly long length;
        private InstrumentVersion version;
        private int next;
        private long position;
        private int firstGrid;

        public InstrumentTimeline(InstrumentSong song)
        {
            this.song = song ?? throw new ArgumentNullException(nameof(song));
            length = song.TotalGrids * UnitsPerGrid;
        }

        public double Progress => position / (double)length;
        public long DurationUs => version == null ? song.DurationUs : version.DurationUs;
        public long ElapsedUs => (long)Math.Round(Progress * DurationUs);
        // A fast update can cross both the last onset and the song end.
        public bool Finished => position == length && !Due;
        private bool Due => version != null && next < version.Events.Count &&
            Read(next).Grid * UnitsPerGrid <= position;

#if DEBUG
        public long EventReads { get; private set; }
#endif
        private InstrumentEvent Read(int index)
        {
#if DEBUG
            EventReads++;
#endif
            return version.Events[index];
        }

        public void Switch(InstrumentVersion target)
        {
            // The host pauses with empty hands. Do not lose the previous
            // version's time display, or accidentally bind a different song.
            if (target == null || !target.Playable || ReferenceEquals(target, version) ||
                !ReferenceEquals(song.Find(target.ItemType), target)) return;
            version = target;
            // A fast update may cross several grids. The new part can
            // inherit only the current grid's unconfirmed onset, never an
            // earlier one (including when we have reached the song end).
            firstGrid = Math.Max(firstGrid, (int)(position / UnitsPerGrid));
            Locate();
        }

        public void Seek(double ratio)
        {
            if (double.IsNaN(ratio) || double.IsInfinity(ratio)) return;
            position = (long)Math.Round(Math.Min(1, Math.Max(0, ratio)) * length);
            // An explicit seek starts a new interval, including its left edge.
            firstGrid = (int)((position + UnitsPerGrid - 1) / UnitsPerGrid);
            Locate();
        }

        private void Locate()
        {
            if (firstGrid == 0) { next = 0; return; }
            int lo = 0, hi = version == null ? 0 : version.Events.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (Read(mid).Grid < firstGrid) lo = mid + 1;
                else hi = mid;
            }
            next = lo;
        }

        public bool TryPeek(out InstrumentEvent action)
        {
            if (Due) { action = Read(next); return true; }
            action = default(InstrumentEvent);
            return false;
        }

        // Confirm only after the host has observed the actual strike. During
        // a blocked use the same action stays due, even across many updates.
        public void Confirm()
        {
            if (!Due) return;
            next++;
            // Even an onset crossed before this grid consumes this update.
            // A handoff before Step must not authorize a second strike.
            firstGrid = (int)(position / UnitsPerGrid) + 1;
        }

        public void Step()
        {
            if (version == null || Due || position == length) return;
            firstGrid = (int)(position / UnitsPerGrid) + 1;
            position = Math.Min(length, position + version.Tempo * song.GridPerBeat);
        }
    }
}
