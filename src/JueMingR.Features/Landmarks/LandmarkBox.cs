using System;

namespace JueMingR.Features.Landmarks
{
    public enum LandmarkKind { Shimmer, Island, Lake, Pillar }

    // Bounds are inclusive world tiles, independent of discovery, zoom or player.
    public sealed class LandmarkBox
    {
        public readonly LandmarkKind Kind;
        public readonly int Left, Top, Right, Bottom, NpcType;
        public readonly bool Estimated;

        public LandmarkBox(LandmarkKind kind, int left, int top, int right, int bottom, int npcType = 0, bool estimated = false)
        {
            Kind = kind; Left = left; Top = top; Right = right; Bottom = bottom;
            NpcType = npcType; Estimated = estimated;
        }
    }

    public sealed class PillarHistory
    {
        private readonly int width, height;
        private readonly LandmarkBox[] forecast;
        private readonly LandmarkBox[] known = new LandmarkBox[4];
        private readonly int[] x = new int[4], y = new int[4];
        private int observations;
        public int ActiveMask { get; private set; }
        public LandmarkBox[] Actual { get; private set; } = Array.Empty<LandmarkBox>();
        public LandmarkBox[] Display => Actual.Length == 0 ? forecast : Actual;

        public static int Slot(int type)
        {
            switch (type) { case 517: return 0; case 422: return 1; case 507: return 2; case 493: return 3; default: return -1; }
        }

        public PillarHistory(int width, int height, int surface, int rock, bool noSurface, bool remixWorthy)
        {
            this.width = width; this.height = height;
            forecast = new LandmarkBox[4];
            // WorldGen.TriggerLunarApocalypse uses a shuffled kind, +/-100
            // horizontal tiles, and a surface-40 fallback even in special worlds.
            int top = noSurface ? rock : remixWorthy ? surface : 100;
            int bottom = noSurface || remixWorthy ? height - 350 : surface;
            for (int i = 0; i < 4; i++)
            {
                int center = width / 5 * (i + 1);
                forecast[i] = new LandmarkBox(LandmarkKind.Pillar, Math.Max(0, center - 100),
                    Math.Max(0, Math.Min(top, surface - 40)), Math.Min(width - 1, center + 100),
                    Math.Min(height - 1, Math.Max(surface, bottom)), 0, true);
            }
        }

        public void Restore(LandmarkBox[] actual, int active)
        {
            foreach (var box in actual) known[Slot(box.NpcType)] = box;
            Actual = actual; ActiveMask = active;
        }

        public void Observe(int type, int tileX, int tileY)
        {
            int i = Slot(type);
            if (i < 0 || tileX < 0 || tileX >= width || tileY < 0 || tileY >= height) return;
            x[i] = tileX; y[i] = tileY; observations |= 1 << i;
        }

        // Publish immutable snapshots only for a changed position or event.
        // A missing NPC leaves its box. A reappearing defeated kind or a
        // relocated tower identifies a new round even across session gaps.
        public bool FinishSample(bool authoritative)
        {
            int current = observations; observations = 0;
            int previous = ActiveMask;
            bool reset = false;
            for (int i = 0; i < 4; i++)
            {
                var box = known[i];
                if ((current & 1 << i) == 0 || box == null) continue;
                // Pillars can descend into an excavated shaft. Height is
                // not a generation key, even across a leave/rejoin.
                if ((previous & 1 << i) == 0 || Math.Max(0, x[i] - 9) != box.Left) reset = true;
            }
            if (reset) Array.Clear(known, 0, known.Length);
            // In multiplayer, synchronization gaps are not proof of a defeat.
            ActiveMask = authoritative || reset ? current : previous | current;
            int count = 0;
            bool dirty = reset;
            for (int i = 0; i < 4; i++)
            {
                if ((current & 1 << i) != 0)
                {
                    var box = known[i];
                    int left = Math.Max(0, x[i] - 9), top = Math.Max(0, y[i] - 14);
                    if (box == null || box.Left != left || box.Top != top)
                    {
                        known[i] = new LandmarkBox(LandmarkKind.Pillar, left, top, Math.Min(width - 1, x[i] + 9),
                            Math.Min(height - 1, y[i] + 14), i == 0 ? 517 : i == 1 ? 422 : i == 2 ? 507 : 493);
                        dirty = true;
                    }
                }
                if (known[i] != null) count++;
            }
            if (dirty)
            {
                var next = new LandmarkBox[count];
                int index = 0;
                foreach (var box in known) if (box != null) next[index++] = box;
                Actual = next;
            }
            // Vertical NPC bobbing is reflected on screen. Save the final
            // position on defeat/leave instead of committing every oscillation.
            return reset || previous != ActiveMask;
        }
    }
}
