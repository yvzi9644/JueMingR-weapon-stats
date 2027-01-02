using System;

namespace JueMingR.Features.Instruments
{
    // The radial coordinate belongs to the instrument, not the overlay.
    // Value is the native pitch for the pitched instruments and the native
    // range argument for chords/drums. Index always runs from inside to out.
    public readonly struct InstrumentPitch
    {
        public readonly int Index;
        public readonly float Ratio;
        public readonly float Value;

        private InstrumentPitch(int index, float ratio, float value)
        {
            Index = index;
            Ratio = ratio;
            Value = value;
        }

        public static int Count(int itemType, int notes)
        {
            switch (itemType)
            {
                case 507:
                case 508:
                case 1305: return notes > 0 && notes <= 12 ? notes * 2 + 1 : 0;
                case 4057:
                case 4372:
                case 4715: return 6;
                case 4673: return 10;
                case 494: return 25; // Nearest semitone for display only.
                default: return 0;
            }
        }

        // Geometric guides cannot resolve ties: classification must use the
        // original single-precision operations below, including their order.
        public static float Boundary(int itemType, int notes, int index)
        {
            int count = Count(itemType, notes);
            if (index <= 0 || count == 0) return 0;
            if (index >= count) return itemType == 494 ? 4f / 7f : 1f;
            if (itemType == 494) return (index - .5f) / 42f;
            if (count == 6 || count == 10) return (1f / count) * index;
            return (index - .5f) / (2 * notes);
        }

        public static InstrumentPitch Evaluate(int itemType, int notes, float ratio)
        {
            int count = Count(itemType, notes);
            if (count == 0 || !(ratio >= 0f)) throw new ArgumentOutOfRangeException();
            float r = Math.Min(1f, ratio);
            if (itemType == 494)
            {
                float pitch = Math.Min(1f, (r * 1.75f) * 2f - 1f);
                return new InstrumentPitch(12 + (int)Math.Round(pitch * 12f), r, pitch);
            }
            if (count == 6 || count == 10)
            {
                // The exact threshold belongs to the inner band. Multiplying
                // r by count and truncating changes both ties and near-ties.
                int band = 0;
                while (band + 1 < count && r > (1f / count) * (band + 1)) ++band;
                return new InstrumentPitch(band, r, r);
            }
            int step = (int)Math.Round((r * 2f - 1f) * notes);
            return new InstrumentPitch(notes + step, r, step / (float)notes);
        }
    }
}
