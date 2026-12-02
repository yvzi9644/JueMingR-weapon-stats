using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private CompanionFishingWater.Pond NewPondObservation(Point source) => new CompanionFishingWater.Pond(source)
        {
            MemoryEpoch = SharedWorldMemory?.Epoch ?? 0,
            TerrainRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0
        };

        private bool PondObservationCurrent(CompanionFishingWater.Pond pond)
        {
            if (pond == null) return false;
            var memory = SharedWorldMemory;
            if (pond.MemoryEpoch != (memory?.Epoch ?? 0) ||
                memory?.SiteTerrainChanged(pond.ProofBounds, pond.TerrainRevision) == true) return false;
            // Extending a measurement or using its result may advance the stamp
            // only after the exact already-observed region has been checked.
            pond.TerrainRevision = memory?.SiteTerrainStamp ?? 0;
            return true;
        }

        private CompanionFishingWater.Pond ContinuePondObservation(CompanionFishingWater.Pond prior, Point source) =>
            PondObservationCurrent(prior) ? prior : NewPondObservation(source);

        private sealed class FishingSurfaceAccess
        {
            internal readonly CompanionFishingWater.Pond Pond;
            internal readonly Rectangle Row;
            internal Rectangle Bounds { get; private set; }
            internal readonly float Speed;
            internal int Revision;
            // A larger launch step would need a wider contact collar.
            // In that case the caller keeps the geometric row bound.
            internal static bool CanRead(Item rod) => rod != null && rod.shootSpeed > 0 && rod.shootSpeed <= 16;
            private int next;
            private readonly List<int> possible = new List<int>();
            private readonly BankWall left, right;

            internal FishingSurfaceAccess(CompanionFishingWater.Pond pond, Rectangle row, float speed, int revision)
            {
                Pond = pond;
                Row = row;
                Speed = speed;
                Bounds = new Rectangle(row.Left - 1, row.Top - 1, row.Width + 2, 3);
                Revision = revision;
                next = row.Left;
                left = new BankWall(pond.SurfaceBounds.Left - 1, row.Top);
                right = new BankWall(pond.SurfaceBounds.Right, row.Top);
            }

            internal bool Advance(ref int budget)
            {
                while (next < Row.Right && budget >= 9)
                {
                    int x = next++;
                    budget -= 9;
                    if (!SealedCell(x)) possible.Add(x);
                }
                if (next < Row.Right) return false;
                int limit = (int)Math.Ceiling((CompanionFishingWater.Radius + CompanionFishingCast.UpwardTravelBound(Speed)) / 16) + 6;
                return left.Advance(this, limit, ref budget) && right.Advance(this, limit, ref budget);
            }

            internal bool Separates(Player body, Vector2 feet)
            {
                if (body.gravDir < 0 || body.mount.Active) return false;
                // Fixed site travel accepts at most one body width from the
                // offered feet. A complete native wall on that same side
                // must also span every upward route and every route which
                // could rise from below into an admissible first wet row.
                var wall = feet.X - body.width >= (right.X + 1) * 16 ? right :
                    feet.X + body.width <= left.X * 16 ? left : null;
                if (wall == null) return false;
                float rise = CompanionFishingCast.UpwardTravelBound(Speed);
                int top = (int)Math.Floor((Math.Min(feet.Y - body.height - 16, (Row.Top - 1) * 16) - rise) / 16);
                int bottom = (int)Math.Ceiling((Math.Max(feet.Y + 16, (Row.Top + 2) * 16) + rise) / 16);
                return wall.Top <= top && wall.Bottom >= bottom;
            }

            internal int? Closest(int reference, int left, int right)
            {
                if (left > right || possible.Count == 0) return null;
                int target = Math.Max(left, Math.Min(right, reference));
                int insertion = possible.BinarySearch(target);
                if (insertion >= 0) return target;
                insertion = ~insertion;
                int before = insertion > 0 ? possible[insertion - 1] : int.MinValue;
                int after = insertion < possible.Count ? possible[insertion] : int.MaxValue;
                int? closest = before >= left && before <= right ? before : (int?)null;
                if (after >= left && after <= right && (!closest.HasValue || after - target < target - closest.Value))
                    return after;
                return closest;
            }

            private bool SealedCell(int x)
            {
                // A first contact in a full cell below three solid roof
                // tiles can only come through an adjoining cell. Continuous
                // liquid or solid walls on those sides and below rule that
                // out. Leave gaps, sloped tiles and unknowns competitive.
                for (int column = x - 1; column <= x + 1; column++)
                {
                    var above = ReadFishingTile(column, Row.Top - 1);
                    var surface = ReadFishingTile(column, Row.Top);
                    var below = ReadFishingTile(column, Row.Top + 1);
                    if (!FishingFullSolid(above) || !ClosedSide(surface) || !ClosedSide(below)) return false;
                }
                return true;
            }

            private bool ClosedSide(Tile tile) => FishingFullSolid(tile) ||
                tile != null && tile.liquid == byte.MaxValue && tile.liquidType() == Pond.Liquid && CompanionFishingWater.MeasureTile(tile);

            private sealed class BankWall
            {
                internal readonly int X;
                internal int Top, Bottom;
                private readonly int row;
                private int phase;

                internal BankWall(int x, int row) { X = x; this.row = row; Top = row + 1; Bottom = row - 1; }

                internal bool Advance(FishingSurfaceAccess access, int limit, ref int budget)
                {
                    while (phase < 3 && budget > 0)
                    {
                        int y = phase == 0 ? row : phase == 1 ? Top - 1 : Bottom + 1;
                        if (Math.Abs(y - row) > limit) { phase++; continue; }
                        budget--;
                        access.Bounds = Rectangle.Union(access.Bounds, new Rectangle(X, y, 1, 1));
                        if (!FishingFullSolid(ReadFishingTile(X, y))) { phase = phase == 0 ? 3 : phase + 1; continue; }
                        if (phase == 0) { Top = Bottom = row; phase++; }
                        else if (phase == 1) Top = y;
                        else Bottom = y;
                    }
                    return phase == 3;
                }
            }
        }

        private static bool FishingFullSolid(Tile tile) => tile?.nactive() == true && !tile.halfBrick() && tile.slope() == 0 &&
            Main.tileSolid[tile.type] && !Main.tileSolidTop[tile.type];
    }
}
