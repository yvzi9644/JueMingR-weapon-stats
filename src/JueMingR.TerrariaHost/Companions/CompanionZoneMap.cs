using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    [Flags]
    internal enum ZoneKind : byte { None = 0, Build = 1, Interact = 2, Move = 4, All = 7 }

    // Immutable world tiles. Closed intervals keep the last tile of a brush
    // and a body query consistent. Only rows with markings contain runs.
    internal sealed partial class CompanionZoneMap
    {
        private struct Run
        {
            internal int Left, Right, Piece;
            internal ZoneKind Kind;

            internal Run(int left, int right, ZoneKind kind)
            { Left = left; Right = right; Kind = kind; Piece = 0; }
        }

        private readonly Run[][] rows;
        private readonly int[] sizes;
        private readonly byte[] axes;
        private readonly Color build, interact, move;
        internal int Width { get; }
        internal int Height => rows.Length;
        internal long Revision { get; }
        internal bool Ready { get; }
        internal bool ForbidBuild { get; }
        internal ZoneKind Kinds { get; }
        internal ZoneKind Visible { get; }
        internal int RunCount { get; }
        private const int MaxRuns = 262144;

        internal static CompanionZoneMap Empty(int width, int height) =>
            new CompanionZoneMap(width, new Run[height][], 0, true, ZoneKind.None,
                CompanionZones.DefaultTint(ZoneKind.Build), CompanionZones.DefaultTint(ZoneKind.Interact),
                CompanionZones.DefaultTint(ZoneKind.Move));

        private CompanionZoneMap(int width, Run[][] data, int count, bool forbid, ZoneKind visible,
            Color build, Color interact, Color move)
        {
            Width = width; rows = data; RunCount = count; ForbidBuild = forbid; Visible = visible;
            Ready = width > 0 && data.Length > 0;
            this.build = build; this.interact = interact; this.move = move;
            sizes = new int[count + 1];
            axes = new byte[count + 1];
            Kinds = Ready ? Connect() : ZoneKind.All;
        }

        // A display change reuses all geometry and leaves the route revision
        // untouched. A draft publishes under a fresh revision only on success.
        internal CompanionZoneMap With(long revision, bool forbid, ZoneKind visible,
            ZoneKind replace = ZoneKind.None, Color tint = default) =>
            new CompanionZoneMap(this, revision, forbid, visible, replace, tint);

        private CompanionZoneMap(CompanionZoneMap source, long revision, bool forbid, ZoneKind visible,
            ZoneKind replace, Color tint)
        {
            Width = source.Width; rows = source.rows; sizes = source.sizes; axes = source.axes; RunCount = source.RunCount;
            Ready = source.Ready; Kinds = source.Kinds; Revision = revision; ForbidBuild = forbid; Visible = visible;
            build = replace == ZoneKind.Build ? tint : source.build;
            interact = replace == ZoneKind.Interact ? tint : source.interact;
            move = replace == ZoneKind.Move ? tint : source.move;
        }

        internal Color Tint(ZoneKind kind) => kind == ZoneKind.Build ? build : kind == ZoneKind.Interact ? interact : move;

        // A run connects vertically only through a shared column with an
        // identical mask. Flatten the union forest once; hover/size queries
        // never flood-fill or depend on the camera's visible rectangle.
        private ZoneKind Connect()
        {
            if (RunCount == 0) return ZoneKind.None;
            var parents = new int[sizes.Length];
            ZoneKind kinds = ZoneKind.None;
            int id = 0;
            for (int y = 0; y < Height; y++)
            {
                var row = rows[y];
                if (row == null) continue;
                var above = y == 0 ? null : rows[y - 1];
                int first = 0;
                for (int i = 0; i < row.Length; i++)
                {
                    var run = row[i];
                    kinds |= run.Kind;
                    row[i].Piece = ++id;
                    parents[id] = id;
                    if (above == null) continue;
                    while (first < above.Length && above[first].Right < run.Left) first++;
                    for (int a = first; a < above.Length && above[a].Left <= run.Right; a++)
                        if (above[a].Kind == run.Kind)
                            parents[Root(above[a].Piece)] = id;
                }
            }
            foreach (var row in rows)
                if (row != null)
                    for (int i = 0; i < row.Length; i++)
                    {
                        int piece = row[i].Piece = Root(row[i].Piece);
                        // Runs are maximal. Any second run in one connected
                        // piece proves it spans rows. A non-unit run proves
                        // it spans columns. Cache once, independently of view.
                        if (sizes[piece] != 0) axes[piece] |= 2;
                        if (row[i].Right != row[i].Left) axes[piece] |= 1;
                        sizes[piece] += row[i].Right - row[i].Left + 1;
                    }
            return kinds;

            int Root(int node)
            {
                while (parents[node] != node) node = parents[node] = parents[parents[node]];
                return node;
            }
        }

        private static int First(Run[] row, int x)
        {
            int lo = 0, hi = row.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (row[mid].Right < x) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private Run Find(int x, int y)
        {
            if ((uint)y >= (uint)Height || rows[y] == null) return default;
            var row = rows[y];
            int i = First(row, x);
            return i < row.Length && row[i].Left <= x ? row[i] : default;
        }

        internal ZoneKind At(int x, int y) => Find(x, y).Kind;
        internal int SizeAt(int x, int y) => MeasureAt(x, y, out _);
        internal int MeasureAt(int x, int y, out bool singleRowOrColumn)
        {
            int piece = PieceAt(x, y);
            singleRowOrColumn = axes[piece] != 3;
            return sizes[piece];
        }
        internal int PieceAt(int x, int y) => Find(x, y).Piece;
        internal bool Has(int x, int y, ZoneKind flags) => (flags & Kinds) != 0 && (!Ready || (At(x, y) & flags) != 0);
        internal bool Intersects(int left, int top, int right, int bottom, ZoneKind flags)
        {
            if ((flags & Kinds) == 0 || right < left || bottom < top) return false;
            if (!Ready) return true;
            bottom = Math.Min(Height - 1, bottom);
            for (int y = Math.Max(top, 0); y <= bottom; y++)
            {
                var row = rows[y];
                if (row == null) continue;
                for (int i = First(row, left); i < row.Length && row[i].Left <= right; i++)
                    if ((row[i].Kind & flags) != 0) return true;
            }
            return false;
        }

        internal Rectangle Bounds(int piece)
        {
            int left = Width, right = -1, top = Height, bottom = -1;
            for (int y = 0; y < Height; y++)
                if (rows[y] != null)
                    foreach (var run in rows[y])
                        if (run.Piece == piece)
                        {
                            left = Math.Min(left, run.Left); right = Math.Max(right, run.Right);
                            top = Math.Min(top, y); bottom = y;
                        }
            return new Rectangle(left, top, right - left + 1, bottom - top + 1);
        }

        // For a move, first omit the source component, then OR the original
        // runs at the destination. Reading both sides from this snapshot also
        // handles overlap with the source and preserves unrelated markings.
        internal CompanionZoneMap Change(Rectangle rect, ZoneKind brush, bool erase, int piece, int dx, int dy)
        {
            var result = new Run[Height][];
            var output = new List<Run>();
            int count = 0;
            bool changed = false;
            for (int y = 0; y < Height; y++)
            {
                var row = rows[y];
                var source = !erase && piece != 0 && (uint)(y - dy) < (uint)Height ? rows[y - dy] : null;
                bool paint = piece == 0 && y >= rect.Top && y < rect.Bottom;
                if (row == null && source == null && !paint) continue;
                output.Clear();
                int i = 0, j = 0;
                // Sweep only run boundaries, even across a world-sized brush.
                for (int x = 0; x < Width;)
                {
                    int end = Width;
                    ZoneKind before = ZoneKind.None, after = ZoneKind.None;
                    if (row != null)
                    {
                        while (i < row.Length && row[i].Right < x) i++;
                        if (i < row.Length)
                        {
                            var r = row[i];
                            if (x < r.Left) end = r.Left;
                            else
                            {
                                end = r.Right + 1; before = r.Kind;
                                if (r.Piece != piece) after = before;
                            }
                        }
                    }
                    if (paint)
                    {
                        if (x < rect.Left) end = Math.Min(end, rect.Left);
                        else if (x < rect.Right)
                        {
                            end = Math.Min(end, rect.Right);
                            after = erase ? after & ~brush : after | brush;
                        }
                    }
                    if (source != null)
                    {
                        while (j < source.Length && (source[j].Piece != piece || source[j].Right + dx < x)) j++;
                        if (j < source.Length)
                        {
                            var r = source[j];
                            if (x < r.Left + dx) end = Math.Min(end, r.Left + dx);
                            else { end = Math.Min(end, r.Right + dx + 1); after |= r.Kind; }
                        }
                    }
                    changed |= before != after;
                    if (after != ZoneKind.None)
                    {
                        int last = output.Count - 1;
                        if (last >= 0 && output[last].Kind == after && output[last].Right == x - 1)
                            output[last] = new Run(output[last].Left, end - 1, after);
                        else output.Add(new Run(x, end - 1, after));
                    }
                    x = end;
                }
                count += output.Count;
                if (count > MaxRuns) return null;
                if (output.Count > 0) result[y] = output.ToArray();
            }
            return changed ? new CompanionZoneMap(Width, result, count, ForbidBuild, Visible, build, interact, move) : this;
        }
    }
}
