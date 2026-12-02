using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // Candidate discovery is local to the fixed circle. A pond observation uses
    // the same horizontal row and continuous downward columns as vanilla.
    internal sealed class CompanionFishingWater
    {
        internal const int Radius = 320;
        internal const int ScanBudget = 160;

        internal readonly struct Entry
        {
            internal readonly Point Cell;
            internal readonly Vector2 Surface;
            internal readonly float Distance;

            internal Entry(Point cell, Vector2 surface, float distance)
            { Cell = cell; Surface = surface; Distance = distance; }
        }

        internal enum Result { Pending, Unknown, Ready }

        internal sealed class Pond
        {
            private int x, y, left, right, phase;
            private bool honey, lava;
            private int count;
            internal readonly int Row;
            internal readonly Point Start;
            internal long MemoryEpoch;
            internal int TerrainRevision;
            internal bool Eligible => Count >= 75;
            internal int Count => honey ? (int)(count * 1.5) : count;
            internal int Liquid => lava ? 1 : honey ? 2 : 0;
            internal Rectangle SurfaceBounds => RectangleFromRow(left + 1, right);
            internal Rectangle ProofBounds { get; private set; }
            internal bool Contains(int tileX, int tileY) => SurfaceBounds.Contains(tileX, tileY);
            private Rectangle RectangleFromRow(int first, int end) => new Rectangle(first, Row, Math.Max(0, end - first), 1);

            internal Pond(Point start)
            { Start = start; left = right = start.X; x = start.X; Row = y = start.Y; }

            internal Result Advance(ref int budget, Func<int, int, Tile> read) => Measure(ref budget, read,0);
            internal Result ReadSurface(ref int budget, Func<int, int, Tile> read) => Measure(ref budget, read, 0, surfaceOnly: true);

            // A stable cast only needs proof that the native minimum still
            // holds. Counting can stop at that proof; a failed check must
            // still exhaust the complete uncut pond, including its deep end.
            internal Result ValidateMinimum(ref int budget, Func<int, int, Tile> read,int minimum=75) => Measure(ref budget,read,minimum);

            private Result Measure(ref int budget, Func<int, int, Tile> read,int minimum, bool surfaceOnly = false)
            {
                while (budget > 0 && phase < 3)
                {
                    if (surfaceOnly && phase == 2) return Result.Ready;
                    budget--;
                    if (phase == 0 || phase == 1)
                    {
                        int column = phase == 0 ? left : right;
                        bool inRange = phase == 0 ? column > 10 : column < Main.maxTilesX - 10;
                        var tile = inRange ? Observe(column, Row, read) : null;
                        if (inRange && tile == null) return Result.Unknown;
                        if (inRange && MeasureTile(tile))
                        {
                            if (phase == 0) left--; else right++;
                        }
                        else if (++phase == 2) x = left;
                        continue;
                    }
                    var next = y < Main.maxTilesY - 10 ? Observe(x, y, read) : null;
                    if (next == null && y < Main.maxTilesY - 10) return Result.Unknown;
                    if (MeasureTile(next))
                    {
                        count++;
                        if (next.lava()) lava = true;
                        else if (next.honey()) honey = true;
                        y++;
                        if (minimum > 0 && Count >= minimum) return Result.Ready;
                    }
                    else
                    {
                        y = Row;
                        if (++x > right) phase = 3;
                    }
                }
                return phase == 3 || surfaceOnly && phase >= 2 ? Result.Ready : Result.Pending;
            }

            private Tile Observe(int column, int row, Func<int, int, Tile> read)
            {
                var tile = read(column, row);
                if (tile != null)
                    ProofBounds = ProofBounds.Width == 0 ? new Rectangle(column, row, 1, 1) :
                        Rectangle.Union(ProofBounds, new Rectangle(column, row, 1, 1));
                return tile;
            }
        }

        // Native volume remains a property of each entry. A local four-way
        // liquid path is separate evidence that two entries belong together.
        internal sealed class PondLink
        {
            private readonly Rectangle area, destination;
            private readonly int liquid;
            private readonly Queue<Point> frontier;
            private readonly HashSet<Point> visited;
            private List<Point> deferred;
            internal bool Connected { get; private set; }
            internal Point? Missing => deferred?.Count > 0 ? deferred[0] : (Point?)null;
            internal Rectangle ProofBounds { get; private set; }
            internal int TerrainRevision;
            internal readonly Pond Source, Target;

            internal PondLink(Pond from, Pond to)
            {
                Source = from;
                Target = to;
                ProofBounds = Rectangle.Union(from.ProofBounds, to.ProofBounds);
                liquid = from.Liquid;
                if (liquid != to.Liquid) return;
                var source = from.SurfaceBounds;
                destination = to.SurfaceBounds;
                if (source.IsEmpty || destination.IsEmpty) return;

                // Only candidates in the local cast search use the link.
                // Leave a local detour in all directions, without walking a
                // whole ocean to connect two unrelated surfaces.
                const int margin = Radius / 16;
                Point start = new Point(Math.Max(source.Left, Math.Min(source.Right - 1, to.Start.X)), from.Row);
                if (Math.Abs(start.X - to.Start.X) > margin * 3 || Math.Abs(start.Y - to.Start.Y) > margin * 3) return;
                area = new Rectangle(Math.Min(start.X, to.Start.X), Math.Min(start.Y, to.Start.Y),
                    Math.Abs(start.X - to.Start.X) + 1, Math.Abs(start.Y - to.Start.Y) + 1);
                area.Inflate(margin, margin);
                frontier = new Queue<Point>();
                visited = new HashSet<Point>();
                Enqueue(start);
            }

            internal Result Advance(ref int budget, Func<int, int, Tile> read)
            {
                if (Connected || frontier == null) return Result.Ready;
                if (frontier.Count == 0 && deferred != null)
                {
                    foreach (var cell in deferred) frontier.Enqueue(cell);
                    deferred.Clear();
                }
                while (budget > 0 && frontier.Count > 0)
                {
                    --budget;
                    Point cell = frontier.Dequeue();
                    var tile = read(cell.X, cell.Y);
                    if (tile == null)
                    {
                        if (deferred == null) deferred = new List<Point>();
                        deferred.Add(cell);
                        continue;
                    }
                    var observed = new Rectangle(cell.X, cell.Y, 1, 1);
                    ProofBounds = ProofBounds.Width == 0 ? observed : Rectangle.Union(ProofBounds, observed);
                    if (!MeasureTile(tile) || tile.liquidType() != liquid) continue;
                    if (destination.Contains(cell))
                    {
                        Connected = true;
                        return Result.Ready;
                    }
                    Enqueue(new Point(cell.X - 1, cell.Y));
                    Enqueue(new Point(cell.X + 1, cell.Y));
                    Enqueue(new Point(cell.X, cell.Y - 1));
                    Enqueue(new Point(cell.X, cell.Y + 1));
                }
                return frontier.Count > 0 ? Result.Pending : deferred?.Count > 0 ? Result.Unknown : Result.Ready;
            }

            private void Enqueue(Point cell)
            {
                if (area.Contains(cell) && WorldGen.InWorld(cell.X, cell.Y, 10) && visited.Add(cell)) frontier.Enqueue(cell);
            }
        }

        private readonly int minX, maxX, maxY;
        private int x, y;
        private readonly List<Entry> entries = new List<Entry>();
        private Dictionary<Point, Queue<Point>> missingSections;
        private int sorted;
        internal IReadOnlyList<Entry> Entries => entries;
        internal int PublishedCount => sorted;
        internal bool HasGaps => missingSections?.Count > 0;
        internal Vector2 Center { get; }

        internal CompanionFishingWater(Vector2 center)
        {
            Center = center;
            minX = x = Math.Max(10, (int)((center.X - Radius) / 16));
            maxX = Math.Min(Main.maxTilesX - 11, (int)((center.X + Radius) / 16));
            y = Math.Max(11, (int)((center.Y - Radius) / 16));
            maxY = Math.Min(Main.maxTilesY - 11, (int)((center.Y + Radius) / 16));
        }

        internal Result Advance(ref int budget, Func<int, int, Tile> read) =>
            AdvanceAroundGaps(ref budget, read, null);

        internal Result AdvanceAroundGaps(ref int budget, Func<int, int, Tile> read, Action<Point> request)
        {
            Point? ready = null;
            if (missingSections != null)
                foreach (var dependency in missingSections.Keys)
                {
                    if (WorldTileKnowledge.CellKnown(dependency.X, dependency.Y)) ready = ready ?? dependency;
                    else request?.Invoke(dependency);
                }
            if (ready is Point section)
            {
                var pending = missingSections[section];
                while (pending.Count != 0 && budget >= 2)
                {
                    budget -= 2;
                    var cell = pending.Dequeue();
                    Survey(cell);
                }
                if (pending.Count == 0) missingSections.Remove(section);
            }
            while (y <= maxY && budget >= 2)
            {
                budget -= 2;
                if (!Survey(new Point(x, y))) return Result.Unknown;
                if (++x > maxX) { x = minX; y++; }
            }
            if (y <= maxY || ready.HasValue && budget < 2) return Result.Pending;
            entries.Sort(sorted, entries.Count - sorted, Comparer<Entry>.Create(CompareEntries));
            sorted = entries.Count;
            return Result.Ready;

            bool Survey(Point candidate)
            {
                if (TryReadSurfaceEntry(candidate, Center, read, out var entry, out var missing)) entries.Add(entry);
                return !missing.HasValue || Defer(candidate, missing.Value);
            }

            bool Defer(Point candidate, Point missing)
            {
                if (request == null || WorldTileKnowledge.CellKnown(missing.X, missing.Y)) return false;
                if (missingSections == null) missingSections = new Dictionary<Point, Queue<Point>>();
                var key = new Point(Netplay.GetSectionX(missing.X) * Main.sectionWidth, Netplay.GetSectionY(missing.Y) * Main.sectionHeight);
                if (!missingSections.TryGetValue(key, out var deferred))
                {
                    missingSections.Add(key, deferred = new Queue<Point>());
                    request(missing);
                }
                deferred.Enqueue(candidate);
                return true;
            }
        }

        internal static bool TryReadSurfaceEntry(Point candidate, Vector2 center, Func<int, int, Tile> read,
            out Entry entry, out Point? missing)
        {
            entry = default;
            missing = null;
            float surfaceX = MathHelper.Clamp(center.X, candidate.X * 16, candidate.X * 16 + 15.99f);
            float nearestY = MathHelper.Clamp(center.Y, candidate.Y * 16, candidate.Y * 16 + 16);
            if (!WithinCircle(center, new Vector2(surfaceX, nearestY))) return false;
            var tile = read(candidate.X, candidate.Y);
            if (tile == null) { missing = candidate; return false; }
            if (!MeasureTile(tile) || tile.shimmer()) return false;
            var above = read(candidate.X, candidate.Y - 1);
            if (above == null) { missing = new Point(candidate.X, candidate.Y - 1); return false; }
            // A lower row with water above it cannot supply a new entry.
            if (MeasureTile(above)) return false;
            var surface = new Vector2(surfaceX, (candidate.Y + 1) * 16 - tile.liquid / 16);
            if (!WithinCircle(center, surface)) return false;
            entry = new Entry(candidate, surface, Vector2.DistanceSquared(center, surface));
            return true;
        }

        private static int CompareEntries(Entry a, Entry b)
        {
            int order = a.Distance.CompareTo(b.Distance);
            if (order != 0) return order;
            order = a.Cell.Y.CompareTo(b.Cell.Y);
            return order != 0 ? order : a.Cell.X.CompareTo(b.Cell.X);
        }

        internal static bool MeasureTile(Tile tile) => tile != null && tile.liquid > 0 && !WorldGen.SolidTile(tile);
        internal static bool WithinCircle(Vector2 center, Vector2 point) => Vector2.DistanceSquared(center, point) <= Radius * Radius;
    }
}
