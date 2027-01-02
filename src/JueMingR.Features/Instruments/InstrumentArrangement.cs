using System;
using System.Collections.Generic;
using System.Threading;
using Hit = JueMingR.Features.Instruments.InstrumentScore.Hit;
using Part = JueMingR.Features.Instruments.InstrumentScore.Part;

namespace JueMingR.Features.Instruments
{
    internal static class InstrumentArrangement
    {
        private static readonly int[] ChordShifts = { 0, 1, -1, 2, -2, 3, -3, 4, -4, 5, -5, 6 };

        internal static InstrumentVersion[] Create(InstrumentScore score, CancellationToken token)
        {
            var versions = new InstrumentVersion[InstrumentScore.Items.Length];
            for (int i = 0; i < versions.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                int item = InstrumentScore.Items[i];
                // Selection precedes feasibility. An impossible solo must not
                // silently fall back to a playable group or generic part.
                Part part = score.Select(item);
                versions[i] = part == null ? new InstrumentVersion(item, "没有对应的谱", false)
                    : Arrange(score, part, item, token);
            }
            return versions;
        }

        private static InstrumentVersion Arrange(InstrumentScore score, Part part, int item, CancellationToken token)
        {
            int low = item == 507 ? 72 : 60;
            int step = item == 494 ? 1 : 2;
            int shift = 0;
            string conflict = null;
            if (part.Kind == "旋律") conflict = Melody(part.Hits, score.BarSize, low, step, token, out shift);
            if (part.Kind == "和弦") conflict = Chords(part.Hits, score.BarSize, token, out shift);
            if (conflict != null) return new InstrumentVersion(item, part.Label + "，" + conflict, true);

            var events = new InstrumentEvent[part.Hits.Count];
            int tempo = score.Tempo, minimumSteps = item == 1305 ? 24 : 13;
            for (int i = 0; i < events.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                Hit hit = part.Hits[i];
                int index = hit.Value;
                if (part.Kind == "旋律") index = (hit.Value + shift - low) / step;
                if (part.Kind == "和弦") index = ChordIndex(hit.Value, shift);
                float pitch = item == 494 ? (index - 12) / 12f : 0f;
                events[i] = new InstrumentEvent(score.TimeUs(hit.Grid, score.Tempo), hit.Grid, index, pitch);

                // Reserve a fresh use and release across every pair, including
                // bar lines. The resulting cap applies to the whole version.
                if (i == 0) continue;
                long gap = hit.Grid - events[i - 1].Grid;
                tempo = (int)Math.Min(tempo, 3600L * gap / (score.GridPerBeat * minimumSteps));
            }
            return new InstrumentVersion(item, part.Label, events, score, tempo, shift);
        }

        private static string Melody(List<Hit> hits, int barSize, int low, int step, CancellationToken token, out int shift)
        {
            shift = 0;
            Hit min = hits[0], max = hits[0];
            foreach (Hit hit in hits)
            {
                token.ThrowIfCancellationRequested();
                if (hit.Value < min.Value) min = hit;
                if (hit.Value > max.Value) max = hit;
                if (max.Value - min.Value > 24)
                    return $"{min.Location(barSize)}和{max.Location(barSize)}相距超过两个八度。";
                if ((hit.Value - hits[0].Value) % step != 0)
                    return $"{hits[0].Location(barSize)}和{hit.Location(barSize)}相差奇数个半音，无法同时落在全音档位上。";
            }

            // All pitches now share one residue. Only shifts that align the
            // minimum need testing, and the interval spans at most 25 values.
            shift = low - min.Value;
            for (int s = shift + step; s <= low + 24 - max.Value; s += step)
                if (Math.Abs(s) <= Math.Abs(shift)) shift = s; // Ascending order breaks ties upward.
            return null;
        }

        private static string Chords(List<Hit> hits, int barSize, CancellationToken token, out int shift)
        {
            shift = 0;
            // Only a change to the candidate set contributes a witness. The
            // first chord leaves three possible keys, so at most four source
            // locations explain even a conflict that has no conflicting pair.
            int remaining = (1 << ChordShifts.Length) - 1;
            var witnesses = new List<Hit>(4);
            foreach (Hit hit in hits)
            {
                token.ThrowIfCancellationRequested();
                int old = remaining;
                for (int i = 0; i < ChordShifts.Length; i++)
                    if ((remaining & (1 << i)) != 0 && ChordIndex(hit.Value, ChordShifts[i]) < 0)
                        remaining &= ~(1 << i);
                if (remaining == old) continue;
                witnesses.Add(hit);
                if (remaining == 0)
                    return string.Join("、", witnesses.ConvertAll(h => h.Location(barSize))) + "无法一起移到吉他的六个和弦上。";
            }
            for (int i = 0; i < ChordShifts.Length; i++)
                if ((remaining & (1 << i)) != 0) { shift = ChordShifts[i]; break; }
            return null;
        }

        // Preserve quality while rotating the root. Native band order is
        // G, Am, Bm, C, D, Em, from the player outwards.
        private static int ChordIndex(int chord, int shift)
        {
            switch ((chord + shift + 12) % 12 + (chord >= 12 ? 12 : 0))
            {
                case 7: return 0;
                case 21: return 1;
                case 23: return 2;
                case 0: return 3;
                case 2: return 4;
                case 16: return 5;
                default: return -1;
            }
        }
    }
}
