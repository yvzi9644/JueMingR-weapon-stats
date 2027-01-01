using System;
using System.Collections.Generic;

namespace JueMingR.Features.Blueprint
{
    // Membership is geometric. Neither world sampling nor a temporary empty
    // cell splits a region. A changed component receives a new identity.
    public sealed class RedRegion
    {
        internal RedRegion(long id, List<BlueprintSpan> spans)
        {
            Id = id; Spans = spans.AsReadOnly();
            int left = int.MaxValue, right = 0;
            foreach (var part in spans)
            {
                left = Math.Min(left, part.Left); right = Math.Max(right, part.RightExclusive);
                Area += part.RightExclusive - part.Left;
            }
            Bounds = new BlueprintRectangle(left, spans[0].Y, right, spans[spans.Count - 1].Y + 1);
        }
        public long Id { get; }
        public long Area { get; }
        public BlueprintRectangle Bounds { get; }
        public IReadOnlyList<BlueprintSpan> Spans { get; }
        public int FirstSpanAtOrAfter(int y) => LowerBound(Spans, int.MinValue, y);
        public bool Contains(int x, int y)
        {
            int i = LowerBound(Spans, x, y);
            return i < Spans.Count && Spans[i].Y == y && Spans[i].Left <= x;
        }
        internal static int LowerBound(IReadOnlyList<BlueprintSpan> spans, int x, int y)
        {
            int low = 0, high = spans.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                var span = spans[mid];
                if (span.Y < y || span.Y == y && span.RightExclusive <= x) low = mid + 1; else high = mid;
            }
            return low;
        }
        internal bool SameAs(List<BlueprintSpan> other)
        {
            if (Spans.Count != other.Count) return false;
            for (int i = 0; i < other.Count; i++)
                if (Spans[i].Y != other[i].Y || Spans[i].Left != other[i].Left || Spans[i].RightExclusive != other[i].RightExclusive) return false;
            return true;
        }
    }

    // Only the scene owner replaces this index, at publication time. Sorted
    // maximal spans are shared by storage, visible-range lookup and hit tests.
    public sealed class RedRegionMap
    {
        private RedRegion[] owners = Array.Empty<RedRegion>();
        private long nextId;
        public IReadOnlyList<RedRegion> Regions { get; private set; } = Array.Empty<RedRegion>();
        public IReadOnlyList<BlueprintSpan> Spans { get; private set; } = Array.Empty<BlueprintSpan>();

        public RedRegion At(int x, int y)
        {
            int i = RedRegion.LowerBound(Spans, x, y);
            return i < Spans.Count && Spans[i].Y == y && Spans[i].Left <= x ? owners[i] : null;
        }
        public bool Current(RedRegion region) => region != null && At(region.Spans[0].Left, region.Spans[0].Y) == region;

        public IEnumerable<BlueprintSpan> Visible(BlueprintRectangle box)
        {
            if (Spans.Count == 0 || box.IsEmpty) yield break;
            for (int y = box.Top; y < box.BottomExclusive; y++)
            {
                int i = RedRegion.LowerBound(Spans, box.Left, y);
                for (; i < Spans.Count && Spans[i].Y == y && Spans[i].Left < box.RightExclusive; i++)
                    yield return new BlueprintSpan(y, Math.Max(Spans[i].Left, box.Left), Math.Min(Spans[i].RightExclusive, box.RightExclusive));
            }
        }

        public bool Intersects(BlueprintRectangle box)
        {
            foreach (var span in Visible(box)) return true;
            return false;
        }

        // Removing a whole component cannot change connectivity of its
        // neighbors. Preserve their identity without sorting or unioning again.
        public bool Remove(RedRegion region)
        {
            if (!Current(region)) return false;
            var spans = new BlueprintSpan[Spans.Count - region.Spans.Count];
            var active = new RedRegion[spans.Length];
            var regions = new List<RedRegion>(Regions.Count - 1);
            foreach (var existing in Regions) if (existing != region) regions.Add(existing);
            for (int i = 0, j = 0; i < owners.Length; i++)
                if (owners[i] != region) { spans[j] = Spans[i]; active[j++] = owners[i]; }
            Spans = Array.AsReadOnly(spans); owners = active; Regions = regions.AsReadOnly();
            return true;
        }

        // Adjacent rows join only when their half-open X ranges overlap.
        // Build once per completed edit using a sweep, never on Draw or per hit.
        public void Replace(IReadOnlyList<BlueprintSpan> sorted)
        {
            int count = sorted.Count;
            var parent = new int[count];
            int Root(int n)
            {
                while (parent[n] != n) { parent[n] = parent[parent[n]]; n = parent[n]; }
                return n;
            }
            int prior = 0;
            for (int i = 0; i < count; i++)
            {
                parent[i] = i;
                var current = sorted[i];
                while (prior < i && (sorted[prior].Y < current.Y - 1 ||
                    sorted[prior].Y == current.Y - 1 && sorted[prior].RightExclusive <= current.Left)) prior++;
                for (int j = prior; j < i && sorted[j].Y < current.Y && sorted[j].Left < current.RightExclusive; j++)
                    parent[Root(j)] = i;
            }

            var groups = new Dictionary<int, List<BlueprintSpan>>();
            var order = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int root = Root(i);
                if (!groups.TryGetValue(root, out var group))
                { groups.Add(root, group = new List<BlueprintSpan>()); order.Add(root); }
                group.Add(sorted[i]);
            }
            var regions = new List<RedRegion>(order.Count);
            var bySpan = new RedRegion[count];
            foreach (int root in order)
            {
                var group = groups[root];
                var old = At(group[0].Left, group[0].Y);
                var region = old != null && old.SameAs(group) ? old : new RedRegion(++nextId, group);
                regions.Add(region); bySpan[root] = region;
            }
            for (int i = 0; i < count; i++) bySpan[i] = bySpan[Root(i)];
            Spans = sorted; owners = bySpan; Regions = regions.AsReadOnly();
        }
    }
}
