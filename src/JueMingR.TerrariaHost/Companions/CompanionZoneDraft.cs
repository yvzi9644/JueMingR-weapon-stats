using System;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    // Only the tool owns a draft. Picking up is a view transform, not a
    // deletion: cancelling it never consumes the single completed-step undo.
    internal sealed class CompanionZoneDraft
    {
        internal CompanionZoneMap Map { get; private set; }
        internal readonly CompanionZoneMap Original;
        private CompanionZoneMap previous;
        private ZoneKind reveal, previousReveal;
        // Editor previews ignore display preferences. Only explicitly painted
        // or moved layers are revealed on commit, including a retraced mark.
        internal ZoneKind VisibleOnCommit => Original.Visible | (reveal & Map.Kinds);
        private int piece;
        private Rectangle bounds;
        internal int SourceX { get; private set; }
        internal int SourceY { get; private set; }
        internal bool Holding => piece != 0;
        internal bool CanUndo => !Holding && previous != null;
        internal bool Valid => ReferenceEquals(Original, CompanionZones.Current) && Original.Ready;

        internal CompanionZoneDraft(CompanionZoneMap map) { Original = Map = map; }

        private bool Apply(CompanionZoneMap next, ZoneKind show = ZoneKind.None)
        {
            if (next == null) { CompanionZones.TooFragmented(); return false; }
            if (ReferenceEquals(Map, next) && (show & ~VisibleOnCommit) == 0) return false;
            previous = Map;
            previousReveal = reveal;
            reveal = (reveal | show) & next.Kinds;
            Map = next;
            return true;
        }

        internal bool Paint(int x1, int y1, int x2, int y2, ZoneKind flags, bool erase)
        {
            // A freshly reopened editor has no selected buttons. Its eraser
            // clears the rectangle, while an empty add brush remains inert.
            if (erase && flags == ZoneKind.None) flags = ZoneKind.All;
            if (Holding || flags == ZoneKind.None || (flags & ~ZoneKind.All) != 0) return false;
            int left = Math.Max(0, Math.Min(x1, x2)), top = Math.Max(0, Math.Min(y1, y2));
            int right = Math.Min(Map.Width - 1, Math.Max(x1, x2)), bottom = Math.Min(Map.Height - 1, Math.Max(y1, y2));
            if (left > right || top > bottom) return false;
            return Apply(Map.Change(new Rectangle(left, top, right - left + 1, bottom - top + 1), flags, erase, 0, 0, 0),
                erase ? ZoneKind.None : flags);
        }

        internal bool Delete(int x, int y)
        {
            int target = Map.PieceAt(x, y);
            return !Holding && target != 0 && Apply(Map.Change(default, ZoneKind.None, true, target, 0, 0));
        }

        internal bool Pick(int x, int y)
        {
            if (Holding || (piece = Map.PieceAt(x, y)) == 0) return false;
            bounds = Map.Bounds(piece);
            SourceX = x; SourceY = y;
            return true;
        }

        internal bool Picked(int x, int y) => Holding && Map.PieceAt(x, y) == piece;
        internal bool CanDrop(int x, int y) => Holding &&
            x >= SourceX - bounds.Left && y >= SourceY - bounds.Top &&
            x <= Map.Width - bounds.Right + SourceX && y <= Map.Height - bounds.Bottom + SourceY;

        internal ZoneKind PreviewAt(int x, int y, int mouseX, int mouseY)
        {
            if (!Holding) return Map.At(x, y);
            int sx = x - mouseX + SourceX, sy = y - mouseY + SourceY;
            return (Picked(x, y) ? ZoneKind.None : Map.At(x, y)) |
                (Picked(sx, sy) ? Map.At(sx, sy) : ZoneKind.None);
        }

        internal bool Drop(int x, int y)
        {
            if (!CanDrop(x, y)) return false;
            if ((x != SourceX || y != SourceY) &&
                !Apply(Map.Change(default, ZoneKind.None, false, piece, x - SourceX, y - SourceY), Map.At(SourceX, SourceY))) return false;
            CancelPick();
            return true;
        }

        internal void CancelPick() { piece = 0; }
        internal bool Undo()
        {
            if (!CanUndo) return false;
            Map = previous;
            reveal = previousReveal;
            previous = null;
            return true;
        }
    }
}
