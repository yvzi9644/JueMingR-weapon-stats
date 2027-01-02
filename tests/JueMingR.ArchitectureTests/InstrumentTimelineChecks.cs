using System;
using System.Linq;
using JueMingR.Features.Instruments;

namespace JueMingR.ArchitectureTests
{
    internal static partial class InstrumentMusicChecks
    {
        private static void Advance(InstrumentTimeline clock, int updates)
        {
            for (int i = 0; i < updates; i++) clock.Step();
        }

        private static void Handoff()
        {
            const string row = "0 1 1 1 |\n";
            var song = Parse("速度=240\n" + Tune + row + Axe + row);
            var harp = song.Find(508);
            var axe = song.Find(1305);
            var cursor = new InstrumentTimeline(song);
            cursor.Switch(harp);
            Advance(cursor, 14);
            Require(!cursor.TryPeek(out _), "respect initial rest");
            Advance(cursor, 201);
            Require(cursor.TryPeek(out var attack) && attack.SourceUs == 250000 && cursor.ElapsedUs == 250000,
                "a blocked strike does not accumulate time");
            cursor.Switch(axe);
            Require(cursor.TryPeek(out var pending) && pending.Grid == 1, "unconfirmed boundary survives switch");
            cursor.Confirm();
            cursor.Switch(harp);
            Require(!cursor.TryPeek(out _), "confirmed boundary cannot replay on handoff");
            cursor.Seek(.5);
            cursor.Switch(axe);
            Require(cursor.Progress == .5 && cursor.ElapsedUs == 800000 && cursor.TryPeek(out var midpoint) &&
                midpoint.SourceUs == 500000, "seek includes target and switch preserves progress");
            cursor.Confirm();
            cursor.Switch(null);
            cursor.Switch(song.Find(4673));
            cursor.Switch(Parse(Tune + row).Find(508));
            Require(cursor.ElapsedUs == 800000 && cursor.DurationUs == 1600000, "unavailable or foreign version ignored");
            Advance(cursor, 23);
            Require(!cursor.TryPeek(out _), "do not swing early");
            cursor.Step();
            Require(cursor.TryPeek(out var final) && final.SourceUs == 750000, "next legal swing");
            cursor.Confirm();
            Advance(cursor, 24);
            Require(cursor.Finished && !cursor.TryPeek(out _), "include the full tail");
            cursor.Seek(0);
            Require(!cursor.Finished && cursor.ElapsedUs == 0 && !cursor.TryPeek(out _), "rewind restores initial rest");
            cursor.Seek(1);
            Require(cursor.Finished && !cursor.TryPeek(out _), "seeking to end skips backlog");
        }

        private static void FractionalHandoff()
        {
            const string notes = "0 1 2 3 4 5 6 1|\n";
            var song = Parse("速度=150\n每拍格数=2\n" + Guitar + notes + Axe + notes + Drums + "1 - - - 0 0 0 0|");
            var cursor = new InstrumentTimeline(song);
            cursor.Switch(song.Find(4057));
            Advance(cursor, 13);
            Require(!cursor.TryPeek(out _), "138 BPM first due step is 14");
            cursor.Step();
            Require(cursor.TryPeek(out var hit) && hit.Grid == 1, "crossed grid still due");
            cursor.Switch(song.Find(4673));
            Require(!cursor.TryPeek(out _), "no re-strike on held note");
            cursor.Switch(song.Find(1305));
            Require(cursor.TryPeek(out hit) && hit.Grid == 1, "rest handoff preserves pending interval");
            cursor.Confirm();
            cursor.Switch(song.Find(4057));
            Require(!cursor.TryPeek(out _), "confirmation survives return");
            cursor.Switch(song.Find(1305));
            Advance(cursor, 22);
            Require(!cursor.TryPeek(out _), "preserve partial-grid offset before slower attack");
            cursor.Step();
            Require(cursor.TryPeek(out hit) && hit.Grid == 2, "resume at slower tempo with fractional progress");
            cursor.Seek(2.25 / 8);
            Require(!cursor.TryPeek(out _), "seek into a grid skips its past attack");
            cursor.Seek(2d / 8);
            Require(cursor.TryPeek(out hit) && hit.Grid == 2, "exact left edge included");
            cursor.Seek(0);
            cursor.Switch(song.Find(4057));
            // At 138 BPM each grid is just over 13 updates. Per-grid rounding
            // would skew all but the first due step.
            int previous = 0;
            for (int grid = 1; grid <= 7; grid++)
            {
                int due = (int)Math.Ceiling(3600d * grid / 276);
                Advance(cursor, due - previous - 1);
                Require(!cursor.TryPeek(out _), "absolute due step not early");
                cursor.Step();
                Require(cursor.TryPeek(out hit) && hit.Grid == grid, "absolute due step not late");
                cursor.Confirm();
                previous = due;
            }

            song = Parse("速度=999\n每拍格数=16\n拍号=1/16\n" + Tune + "0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 1|");
            cursor = new InstrumentTimeline(song);
            cursor.Switch(song.Find(494));
            Advance(cursor, 3);
            Require(!cursor.TryPeek(out _) && !cursor.Finished, "high tempo crosses multiple silent grids");
            cursor.Step();
            Require(cursor.TryPeek(out hit) && hit.Grid == 15 && !cursor.Finished, "last update retains its attack");
            cursor.Confirm();
            Require(cursor.Finished, "last crossed attack acknowledged");
            HighSpeedHandoff();
        }

        private static void HighSpeedHandoff()
        {
            // One step of the sparse version crosses four grids. A handoff
            // starts on grid 4, never on the oldest attack in grids 1..4.
            var song = Parse("速度=900\n每拍格数=16\n拍号=1/16\n" +
                Tune + "0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 1|\n" +
                Guitar + "0 1 - - - 0 0 0 0 0 0 0 0 0 0 0|\n" +
                Drums + "1 2 3 4 5 0 0 0 0 0 0 0 0 0 0 0|\n" +
                Axe + "0 0 0 0 1 0 0 0 0 0 0 0 0 1 0 0|");
            var cursor = new InstrumentTimeline(song);
            cursor.Switch(song.Find(508));
            cursor.Step();
            Require(cursor.Progress == .25 && !cursor.TryPeek(out _), "four silent grids crossed");
            cursor.Switch(song.Find(4057));
            Require(!cursor.TryPeek(out _), "a handoff at grid 4 must not replay the grid 1 hit during its hold");
            cursor.Switch(song.Find(4673));
            Require(cursor.TryPeek(out var hit) && hit.Grid == 4 && hit.Index == 4, "only grid 4 is due on the dense part");
            cursor.Confirm();
            cursor.Switch(song.Find(1305));
            Require(!cursor.TryPeek(out _), "confirmed grid stays consumed on a different instrument");
            cursor.Switch(song.Find(4673));
            Require(!cursor.TryPeek(out _), "confirmed grid stays consumed on return");

            cursor.Switch(song.Find(508));
            Advance(cursor, 3);
            Require(cursor.Progress == 1 && !cursor.Finished && cursor.TryPeek(out hit) && hit.Grid == 15,
                "without a handoff the final update must play its original attack");
            cursor.Switch(song.Find(1305));
            Require(cursor.Finished && !cursor.TryPeek(out _), "switch at the end must not resurrect grid 13");

            cursor.Seek(0);
            cursor.Switch(song.Find(4057));
            cursor.Step();
            Require(cursor.Progress == .25 && cursor.TryPeek(out hit) && hit.Grid == 1,
                "the original instrument still owns its attack from this update");
            cursor.Confirm();
            cursor.Switch(song.Find(4673));
            Require(!cursor.TryPeek(out _), "one confirmed use consumes this update even when it crossed four grids");
        }

        private static void DenseInput()
        {
            var song = Parse("速度=120\n" + Tune + string.Concat(Enumerable.Repeat("1 1 1 1|", 512)));
            var cursor = new InstrumentTimeline(song);
            cursor.Switch(song.Find(508));
            for (int i = 1023; i >= 0; i--)
            {
#if DEBUG
                long reads = cursor.EventReads;
#endif
                cursor.Seek(i / 1024d);
#if DEBUG
                Require(cursor.EventReads - reads <= 12, "binary search bound for 2048 attacks");
                reads = cursor.EventReads;
                cursor.Step();
                Require(cursor.EventReads - reads == 1, "waiting checks only the next event");
#endif
                Require(cursor.TryPeek(out var next) && next.SourceUs == i * 1000000L, "random access after large seeks");
            }
        }
    }
}
