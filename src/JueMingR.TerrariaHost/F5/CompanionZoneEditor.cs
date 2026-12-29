using System;
using JueMingR.TerrariaHost.Companions;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    // The editor owns one unpublished draft. A gesture belongs to its press
    // origin until physical release; crossing the toolbar never starts a tool.
    internal sealed class CompanionZoneEditor
    {
        internal enum Tool { Add = 3, Erase, Move, Delete }
        internal const int World = -1, Gap = -2;
        private const int Idle = -3;
        internal readonly CompanionZoneDraft Draft;
        internal ZoneKind Brush { get; private set; }
        internal Tool Mode { get; private set; } = Tool.Add;
        internal int Armed { get; private set; } = Idle;
        internal int Hover { get; private set; } = Gap;
        internal int X { get; private set; }
        internal int Y { get; private set; }
        private int startX, startY;
        private bool previousLeft, previousRight, needNeutral;
        internal bool Painting => Mode == Tool.Add || Mode == Tool.Erase;
        internal bool Pointing => Hover == World && !needNeutral && (Armed == Idle || Armed == World);
        internal Rectangle Box
        {
            get
            {
                if (!Pointing) return Rectangle.Empty;
                if (Armed != World || !Painting || Mode == Tool.Add && Brush == ZoneKind.None)
                    return new Rectangle(X, Y, 1, 1);
                return new Rectangle(Math.Min(startX, X), Math.Min(startY, Y), Math.Abs(startX - X) + 1, Math.Abs(startY - Y) + 1);
            }
        }

        internal CompanionZoneEditor(CompanionZoneDraft draft) { Draft = draft; }

        internal bool Selected(int index) => index < 3 ? (Brush & (ZoneKind)(1 << index)) != 0 : index == (int)Mode;
        internal bool Enabled(int index) => index == 7 ? Draft.CanUndo : index != 8 || !Draft.Holding;

        internal void Suspend()
        {
            Armed = Idle;
            Hover = Gap;
            needNeutral = true;
        }

        // Returns true to discard. Confirm only requests persistence; the
        // enclosing shell exits on a new committed map or world retirement.
        internal bool Sample(int hit, int x, int y, bool left, bool right, bool escape)
        {
            X = x; Y = y; Hover = hit;
            bool press = left && !previousLeft, release = !left && previousLeft;
            bool cancel = right && !previousRight;
            previousLeft = left; previousRight = right;
            if (escape || cancel)
            {
                bool exit = escape && !Draft.Holding && Armed == Idle;
                Draft.CancelPick(); Suspend();
                return exit;
            }
            if (needNeutral || right)
            {
                needNeutral = left || right;
                return false;
            }
            if (press)
            {
                Armed = hit;
                startX = x; startY = y;
            }
            if (Armed == World && hit != World) Armed = Gap;
            if (!release) return false;

            int origin = Armed;
            Armed = Idle;
            if (origin != hit || hit == Gap || hit == Idle) return false;
            if (hit == World)
            {
                if (Painting) Draft.Paint(startX, startY, x, y, Brush, Mode == Tool.Erase);
                else if (startX == x && startY == y)
                {
                    if (Mode == Tool.Delete) Draft.Delete(x, y);
                    else if (Draft.Holding) Draft.Drop(x, y);
                    else Draft.Pick(x, y);
                }
                return false;
            }
            if (!Enabled(hit)) return false;
            if (hit < 3) Brush ^= (ZoneKind)(1 << hit);
            else if (hit <= (int)Tool.Delete)
            {
                Draft.CancelPick();
                Mode = (Tool)hit;
            }
            else if (hit == 7) Draft.Undo();
            else if (hit == 8) CompanionZones.Confirm(Draft);
            else if (hit == 9) return true;
            return false;
        }
    }
}
