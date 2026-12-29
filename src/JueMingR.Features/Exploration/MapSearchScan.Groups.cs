using System;
using System.Collections.Generic;

namespace JueMingR.Features.Exploration
{
    public sealed partial class MapSearchScan
    {
        private sealed class MapResourceGroups
        {
            private const int Large = 90, Take = 30, Gap = 30;
            private readonly MapSearchScan owner;
            private readonly int left, right;
            private readonly MapSearchCell[] queue = new MapSearchCell[4 * Take + 1];
            private readonly HashSet<int> visited = new HashSet<int>();
            private readonly MapSearchCell[][] selected = new MapSearchCell[3][];
            private readonly int[] types = new int[3];
            private int selectedCount, used, type;

            internal MapResourceGroups(MapSearchScan owner, int left, int right)
            { this.owner = owner; this.left = left; this.right = right; }

            internal MapSearchTarget Collect(MapSearchCell seed, int resource, string name)
            {
                type = resource;
                // Count the original visible component before clipping. A
                // stranded remnant of a large vein is never a new small vein.
                Walk(seed, false);
                if (used < Large) return Result(name, used);

                // Only remember proven large cells inside the exclusion band.
                // A separate small vein may legitimately sit in this band.
                for (int i = 0; i < used; i++) if (Excluded(queue[i])) owner.consumed.Add(queue[i].Key);
                if (owner.consumed.Contains(seed.Key)) return null;
                Walk(seed, true);
                if (used < Take)
                {
                    for (int i = 0; i < used; i++) owner.consumed.Add(queue[i].Key);
                    return null;
                }
                var result = Result(name, Take);
                if (selectedCount < selected.Length)
                {
                    types[selectedCount] = type;
                    selected[selectedCount++] = result.Members;
                }
                return result;
            }

            private MapSearchTarget Result(string name, int length)
            {
                var members = new MapSearchCell[length];
                Array.Copy(queue, members, length);
                return new MapSearchTarget(name, type, members);
            }

            private bool Excluded(MapSearchCell cell)
            {
                for (int i = 0; i < selectedCount; i++)
                {
                    if (types[i] != type) continue;
                    var group = selected[i];
                    if (cell.X < group[0].X - Gap || cell.X > group[Take - 1].X + Gap) continue;
                    foreach (var member in group)
                    {
                        int dx = member.X - cell.X, dy = member.Y - cell.Y;
                        if (dx * dx + dy * dy <= Gap * Gap) return true;
                    }
                }
                return false;
            }

            private void Walk(MapSearchCell seed, bool clipped)
            {
                visited.Clear(); visited.Add(seed.Key);
                queue[0] = seed; used = 1;
                for (int head = 0; head < used; head++)
                {
                    if (clipped)
                    {
                        // The queued frontier already touches the chosen set,
                        // so taking its nearest cell preserves connectivity.
                        int next = head;
                        double best = queue[head].Distance(owner.playerX, owner.playerY);
                        for (int i = head + 1; i < used; i++)
                        {
                            double d = queue[i].Distance(owner.playerX, owner.playerY);
                            if (d < best || d == best && queue[i].Key < queue[next].Key)
                            { next = i; best = d; }
                        }
                        var swap = queue[next]; queue[next] = queue[head]; queue[head] = swap;
                        if (head + 1 == Take) return;
                    }
                    var cell = queue[head];
                    Visit(cell.X - 1, cell.Y, clipped); Visit(cell.X + 1, cell.Y, clipped);
                    Visit(cell.X, cell.Y - 1, clipped); Visit(cell.X, cell.Y + 1, clipped);
                    if (!clipped && used >= Large) return;
                }
            }

            private void Visit(int x, int y, bool clipped)
            {
                if (x < left || x >= right || y < owner.top || y >= owner.bottom || !clipped && used >= Large) return;
                var cell = new MapSearchCell(x, y);
                if (!visited.Add(cell.Key)) return;
                owner.Work++;
                if (owner.source.SameResource(x, y, type) && (!clipped || !Excluded(cell))) queue[used++] = cell;
            }
        }
    }
}
