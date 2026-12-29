using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace JueMingR.Features.Exploration
{
    // First pass only reads lookup IDs. The host resolves actual names,
    // frames and objects only when a possible hit reaches the heap root.
    public interface IMapSearchSource
    {
        int Candidate(int x, int y);
        MapSearchTarget Resolve(int x, int y, int lookup, out int resource, out string name);
        bool SameResource(int x, int y, int resource);
    }

    public sealed partial class MapSearchScan
    {
        private struct Cursor
        {
            internal int X, Y, Step, Lookup;
            internal double Distance;
            internal bool Before(Cursor b) => Distance < b.Distance ||
                (Distance == b.Distance && (X < b.X || (X == b.X && Y < b.Y)));
        }

        private readonly IMapSearchSource source;
        private readonly Cursor[] heap;
        private readonly float playerX, playerY;
        private readonly int top, bottom;
        private readonly MapResourceGroups groups;
        private readonly HashSet<int> consumed = new HashSet<int>();
        private readonly MapSearchTarget[] results = new MapSearchTarget[3];
        private readonly double[] distances = new double[3];
        private int size, count;
        public int Work { get; private set; }
        public bool Complete => size == 0 || count == 3 && heap[0].Distance > distances[2];

        // Each column has at most two monotone runs. Start both sides of
        // the player's Y on cell centers, clamped at the exclusive bounds.
        public MapSearchScan(IMapSearchSource source, int left, int top, int right, int bottom, float x, float y)
        {
            this.source = source; this.top = top; this.bottom = bottom; playerX = x; playerY = y;
            groups = new MapResourceGroups(this, left, right);
            heap = new Cursor[2 * (right - left)];
            int split = Math.Max(top, Math.Min(bottom, (int)Math.Ceiling(y - 0.5)));
            for (int col = left; col < right; col++)
            {
                if (split > top) Add(col, split - 1, -1);
                if (split < bottom) Add(col, split, 1);
            }
            for (int i = size / 2 - 1; i >= 0; i--) Place(i, heap[i]);
        }

        private void Add(int x, int y, int step)
        {
            heap[size++] = new Cursor { X = x, Y = y, Step = step,
                Distance = new MapSearchCell(x, y).Distance(playerX, playerY) };
        }

        private void Place(int i, Cursor value)
        {
            while (2 * i + 1 < size)
            {
                int child = 2 * i + 1;
                if (child + 1 < size && heap[child + 1].Before(heap[child])) child++;
                if (!heap[child].Before(value)) break;
                heap[i] = heap[child]; i = child;
            }
            heap[i] = value;
        }

        // Deadlines are checked between small bursts, never per map read.
        // A burst can end with one bounded local probe (90 + 30 cells), or
        // one object resolution. Only the game thread advances this job.
        public bool Advance(int budget, long deadline)
        {
            Work = 0;
            int nextCheck = 2048;
            while (!Complete && Work < budget)
            {
                Cursor c = heap[0];
                if (c.Lookup != 0)
                {
                    Resolve(c); c.Lookup = 0; c.Y += c.Step;
                }
                else
                {
                    int steps = Math.Min(128, Math.Min(budget - Work, c.Step > 0 ? bottom - c.Y : c.Y - top + 1));
                    for (int i = 0; i < steps; i++, c.Y += c.Step)
                    {
                        Work++;
                        c.Lookup = source.Candidate(c.X, c.Y);
                        if (c.Lookup != 0) break;
                    }
                }
                // A hit late in one run may be farther than another run's
                // unread bound. Always reinsert before resolving it.
                if (c.Y < top || c.Y >= bottom) { if (--size != 0) Place(0, heap[size]); }
                else
                {
                    c.Distance = new MapSearchCell(c.X, c.Y).Distance(playerX, playerY);
                    Place(0, c);
                }
                if (Work >= nextCheck)
                {
                    if (Stopwatch.GetTimestamp() >= deadline) break;
                    nextCheck = Work + 2048;
                }
            }
            return Complete;
        }

        private void Resolve(Cursor cursor)
        {
            Work += 16;
            var seed = new MapSearchCell(cursor.X, cursor.Y);
            if (consumed.Contains(seed.Key)) return;
            var target = source.Resolve(seed.X, seed.Y, cursor.Lookup, out int resource, out string name);
            if (resource >= 0) target = groups.Collect(seed, resource, name);
            if (target == null) return;
            foreach (var cell in target.Members) consumed.Add(cell.Key);
            for (int i = 0; i < count; i++) if (results[i].Same(target)) return;
            // A resource's first independent hit is its nearest eligible
            // seed. Dim ore may extend the shape towards the player, but
            // cannot move an unvisited group ahead of the heap lower bound.
            Insert(target, resource >= 0 ? cursor.Distance : target.Nearest(playerX, playerY, out _, out _));
        }

        // Static ties use coordinate order. Dynamic ties follow them and
        // retain ascending slot order. Only merge NPCs at publication.
        public void IncludeNpc(MapSearchTarget npc)
        {
            double dx = (double)npc.X - playerX, dy = (double)npc.Y - playerY;
            Insert(npc, dx * dx + dy * dy);
        }

        private void Insert(MapSearchTarget target, double distance)
        {
            int i = count;
            while (i > 0 && distance < distances[i - 1])
            {
                if (i < 3) { distances[i] = distances[i - 1]; results[i] = results[i - 1]; }
                i--;
            }
            if (i >= 3) return;
            results[i] = target; distances[i] = distance;
            if (count < 3) count++;
        }

        public MapSearchTarget[] Results()
        {
            var copy = new MapSearchTarget[count];
            Array.Copy(results, copy, count);
            return copy;
        }
    }
}
