using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    // Native placement updates the shared Main.tile before sending. The
    // prediction outlives a cancelled route, a failed send and even its actor.
    // Game thread only. Keep only the affected cells, never an actor or body.
    internal static class CompanionPendingSteps
    {
        private static readonly HashSet<Point> cells = new HashSet<Point>();

        internal static bool Contains(int x, int y) => cells.Count != 0 && cells.Contains(new Point(x, y));

        internal static Point? FirstIn(Rectangle bounds)
        {
            if (cells.Count == 0) return null;
            // Sweeps usually have no outstanding step. In a delayed session
            // cap work by the local footprint, not the lifetime of the room.
            if (cells.Count <= bounds.Width * bounds.Height)
            {
                foreach (var cell in cells) if (bounds.Contains(cell)) return cell;
            }
            else
                for (int y = bounds.Top; y < bounds.Bottom; y++)
                    for (int x = bounds.Left; x < bounds.Right; x++)
                        if (Contains(x, y)) return new Point(x, y);
            return null;
        }

        internal static void Predict(Point cell)
        {
            if (cells.Count == 0) WorldMemoryHooks.PrimarySectionDecoded += ReconcileArea;
            cells.Add(cell);
        }

        internal static void End()
        {
            if (cells.Count == 0) return;
            WorldMemoryHooks.PrimarySectionDecoded -= ReconcileArea;
            cells.Clear();
        }

        // An authoritative image resolves terrain only. It is not an item
        // receipt and cannot finish or resurrect the original PlaceStep.
        internal static void ReconcileArea(Rectangle bounds)
        {
            if (cells.Count == 0) return;
            List<Point> covered = null;
            foreach (var cell in cells)
                if (bounds.Contains(cell)) (covered ?? (covered = new List<Point>())).Add(cell);
            if (covered == null) return;
            foreach (var cell in covered) cells.Remove(cell);
            if (cells.Count == 0) WorldMemoryHooks.PrimarySectionDecoded -= ReconcileArea;
        }

        internal static void ReconcileEdit(byte[] data, int start, int length)
        {
            if (cells.Count == 0) return;
            int offset = data[start] == MessageID.TileManipulation && length >= 9 ? 2 :
                data[start] == MessageID.PlaceObject && length >= 12 ? 1 : 0;
            if (offset == 0) return;
            var cell = new Point(BitConverter.ToInt16(data, start + offset), BitConverter.ToInt16(data, start + offset + 2));
            if (!cells.Contains(cell)) return;
            var tile = Main.tile[cell.X, cell.Y];
            // Only a matching decoded placement/replacement or a confirmed
            // removal resolves the cell. Wire, paint, failed mining and a
            // mismatch between packet and post-image cannot certify support.
            int edit = offset == 1 ? 1 : data[start + 1];
            int value = BitConverter.ToInt16(data, start + offset + 4);
            if (tile == null) return;
            if (edit == 1 || edit == 21)
            {
                if (!tile.active() || tile.type != value) return;
            }
            else if ((edit != 0 && edit != 4 && edit != 20) || value != 0 || tile.active()) return;
            cells.Remove(cell);
            if (cells.Count == 0) WorldMemoryHooks.PrimarySectionDecoded -= ReconcileArea;
        }
    }
}
