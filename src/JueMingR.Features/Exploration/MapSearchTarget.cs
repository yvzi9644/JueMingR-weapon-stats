using System;

namespace JueMingR.Features.Exploration
{
    public readonly struct MapSearchCell : IComparable<MapSearchCell>
    {
        public MapSearchCell(int x, int y) { X = x; Y = y; }
        public int X { get; }
        public int Y { get; }
        internal int Key => (X << 16) | Y;
        public int CompareTo(MapSearchCell other) => Key.CompareTo(other.Key);
        internal double Distance(float x, float y)
        {
            double dx = X + 0.5 - x, dy = Y + 0.5 - y;
            return dx * dx + dy * dy;
        }
    }

    [Flags]
    public enum MapSearchEdges : byte
    {
        None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8,
        All = Left | Right | Top | Bottom
    }

    // Session-owned. No references to the query or its map. The NPC token
    // is opaque and checked by the host only, never used for world reads here.
    public sealed class MapSearchTarget
    {
        private readonly int tileType, style, origin;
        private readonly object token;
        private readonly MapSearchEdges[] edges;
        private float bodyX, bodyY;
        public string Name { get; }
        public bool IsNpc => token != null;
        public bool Visible { get; private set; }
        public float X { get; private set; }
        public float Y { get; private set; }
        public MapSearchCell[] Members { get; }
        public MapSearchEdges ExposedEdges(int member) => edges[member];
        public int Slot { get; }
        public int Generation { get; }
        public bool IsInstance(object instance) => ReferenceEquals(token, instance);

        // The caller transfers the member array. Canonical order keeps repeated
        // groups identical even when the second walk starts at another seed.
        public MapSearchTarget(string name, int tileType, MapSearchCell[] members, int origin = -1, int style = -1)
        {
            this.tileType = tileType; this.style = style; this.origin = origin;
            Name = name; Members = members; Visible = true;
            Array.Sort(members);
            edges = Outline(members);
            int minY = members[0].Y, maxY = minY;
            foreach (var cell in members) { minY = Math.Min(minY, cell.Y); maxY = Math.Max(maxY, cell.Y); }
            X = (members[0].X + members[members.Length - 1].X + 1) * 0.5f;
            Y = (minY + maxY + 1) * 0.5f;
        }

        // Members are sorted by column then row. Remove each shared edge
        // from both cells once, leaving holes and concave boundaries intact.
        // The camera can move every frame without rebuilding the outline.
        private static MapSearchEdges[] Outline(MapSearchCell[] cells)
        {
            var result = new MapSearchEdges[cells.Length];
            for (int i = 0; i < cells.Length; i++) result[i] = MapSearchEdges.All;
            for (int i = 0; i < cells.Length; i++)
            {
                var cell = cells[i];
                if (i + 1 < cells.Length && cells[i + 1].X == cell.X && cells[i + 1].Y == cell.Y + 1)
                {
                    result[i] &= ~MapSearchEdges.Bottom;
                    result[i + 1] &= ~MapSearchEdges.Top;
                }
                int right = Array.BinarySearch(cells, new MapSearchCell(cell.X + 1, cell.Y));
                if (right < 0) continue;
                result[i] &= ~MapSearchEdges.Right;
                result[right] &= ~MapSearchEdges.Left;
            }
            return result;
        }

        public MapSearchTarget(string name, object token, int slot, int generation)
        {
            Name = name; this.token = token; Slot = slot; Generation = generation;
            Members = Array.Empty<MapSearchCell>();
            edges = Array.Empty<MapSearchEdges>();
        }

        // Invalid sightings must not disclose even a previous direction through
        // stale positions. Keep the stop action bound to the same token.
        public void UpdateNpc(bool visible, float x, float y, float centerX, float centerY)
        {
            Visible = visible;
            X = visible ? x : 0; Y = visible ? y : 0;
            bodyX = visible ? centerX : 0; bodyY = visible ? centerY : 0;
        }

        public bool Same(MapSearchTarget other)
        {
            if (other == null || other.IsNpc != IsNpc) return false;
            if (IsNpc) return other.Slot == Slot && other.Generation == Generation && other.IsInstance(token);
            if (tileType != other.tileType) return false;
            if (origin >= 0 && other.origin >= 0) return origin == other.origin && style == other.style;
            if (Members.Length != other.Members.Length) return false;
            for (int i = 0; i < Members.Length; i++) if (Members[i].Key != other.Members[i].Key) return false;
            return true;
        }

        // Coordinates and distance are in tile units. Compare squared distance
        // to 225 before rounding the display. Map framing uses X/Y separately.
        public double Nearest(float playerX, float playerY, out float x, out float y)
        {
            x = bodyX; y = bodyY;
            if (!Visible) return double.PositiveInfinity;
            if (IsNpc)
            {
                double dx = (double)x - playerX, dy = (double)y - playerY;
                return dx * dx + dy * dy;
            }
            double best = double.PositiveInfinity;
            foreach (var member in Members)
            {
                double distance = member.Distance(playerX, playerY);
                if (distance >= best) continue;
                best = distance; x = member.X + 0.5f; y = member.Y + 0.5f;
            }
            return best;
        }
    }
}
