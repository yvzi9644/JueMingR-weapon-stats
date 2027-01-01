using System;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    // 路线层交给现选层的"方向"：一条从出发点通向目标的粗折线，不含任何脚步。
    //
    // 为什么只给折线：路线层是粗格子、后台算的，它不知道身体这一帧到底能跳多高、落在哪一格。
    // 如果它写死"站到这一格、再跳到那一格"，身体真实的一跳只要和预估不一样，整条路线就作废。
    // 所以现选层不追某个点，而是按"沿这条折线还剩多远、离它有多偏"给每个备选动作打分，
    // 由它自己决定怎么走；路线只负责说明大方向，不否决任何动作。
    //
    // 落点不在预估的那一格也没关系：只要它在这条折线上更靠后，就算进展。
    internal sealed class CompanionRoutePath
    {
        // A short crossing has the same route identity, geometry and display as
        // a worker path. These points are objectives, never proof of a landing.
        // A tether ends at its measured destination, possibly under a ledge.
        internal static CompanionRoutePath Connect(Vector2 start, Vector2 goal, float entryX, Vector2 dock,
            bool direct, bool tether, float floor)
        {
            var entry = new Vector2(entryX, floor);
            bool land = !tether && !direct && Math.Abs(start.Y - floor) > 2;
            var points = tether ? new[] { start, entry, dock } :
                land ? new[] { start, new Vector2(start.X, floor), entry, dock, goal } :
                direct ? new[] { start, dock, goal } : new[] { start, entry, dock, goal };
            var moves = tether ? new[] { CompanionRouteMove.Approach, CompanionRouteMove.Grapple } :
                land ? new[] { CompanionRouteMove.Recover, CompanionRouteMove.Approach, CompanionRouteMove.Rise, CompanionRouteMove.Receive } :
                direct ? new[] { CompanionRouteMove.Rise, CompanionRouteMove.Receive } :
                new[] { CompanionRouteMove.Approach, CompanionRouteMove.Rise, CompanionRouteMove.Receive };
            var cells = new Point[points.Length];
            for (int i = 0; i < points.Length; i++)
                cells[i] = new Point((int)(points[i].X / 16), (int)(points[i].Y / 16));
            return Create(cells, points, moves, goal, false);
        }

        // 折线经过的落脚格（粗格子）与对应的世界坐标脚点。
        internal Point[] Cells;
        internal Vector2[] Points;
        // Steering, progress and presentation use the same edge metadata.
        // An edge drop first clears the support, then descends.
        internal CompanionRouteMove[] Moves;
        // 这条路线是为哪个目标算的；主人走远了就作废。
        internal Vector2 RequestGoal;
        internal float Length;
        internal bool Partial;
        private float[] along;
        private int cursor;
        // Presentation reads progress but must not call Observe or move it.
        internal int Cursor => cursor;
        // Search one local stretch during the many simulated steps. Only real
        // observations move the cursor, never the order in which candidates run.
        internal const int PreviewSegments = 24;

        // The first step into a stacked platform shaft can be a one-row
        // Walk followed by Drop. Its diagonal chord penalises the last
        // horizontal pixels that the trailing foot must clear before Down
        // can work. Use the same corner for distance and observation, in
        // either gravity. Keep ordinary slopes and uphill approaches intact.
        private static bool ClearsLip(Vector2[] points, CompanionRouteMove[] moves, int i) =>
            moves[i] == CompanionRouteMove.EdgeDrop ||
            moves[i] == CompanionRouteMove.Walk && i + 1 < moves.Length &&
            moves[i + 1] == CompanionRouteMove.PlatformDrop &&
            (points[i+1].Y - points[i].Y) * (points[i+2].Y - points[i+1].Y) > 0;

        internal static CompanionRoutePath From(CompanionRouteResult result)
        {
            if (result.Nodes == null || result.Nodes.Length == 0) return null;
            var cells = new Point[result.Nodes.Length + 1];
            cells[0] = new Point(result.StartX, result.StartY);
            Array.Copy(result.Nodes, 0, cells, 1, result.Nodes.Length);
            return Create(cells, result.FootPoints, result.Moves, result.RequestGoal,
                result.Status == CompanionRouteStatus.Partial);
        }

        private static CompanionRoutePath Create(Point[] cells, Vector2[] points, CompanionRouteMove[] moves,
            Vector2 goal, bool partial)
        {
            var along = new float[cells.Length];
            float length = 0f;
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0)
                {
                    var step = points[i] - points[i - 1];
                    length += ClearsLip(points, moves, i - 1)
                        ? Math.Abs(step.X) + Math.Abs(step.Y) : step.Length();
                }
                along[i] = length;
            }
            if (length <= 0f) return null;
            return new CompanionRoutePath
            {
                Cells = cells,
                Points = points,
                Moves = moves,
                RequestGoal = goal,
                Partial = partial,
                along = along,
                Length = length,
            };
        }

        // A door may be required on the way to (or away from) the owner's
        // X. Limit the query to the contiguous floor ahead of the real cursor.
        internal bool TryFloorSpan(Vector2 feet, out float end)
        {
            end = feet.X;
            int last = Math.Min(Points.Length - 1, cursor + 8);
            for (int i = cursor; i < last; i++)
            {
                var next = Points[i + 1];
                if (Math.Abs(next.Y - feet.Y) > 17f || Math.Abs(Points[i].Y - feet.Y) > 17f ||
                    Moves[i] == CompanionRouteMove.EdgeDrop || Moves[i] == CompanionRouteMove.PlatformDrop) break;
                if ((end - feet.X) * (next.X - end) < 0f) break;
                if (Math.Abs(next.X - feet.X) > 2f) end = next.X;
            }
            return end != feet.X;
        }

        internal float Observe(Vector2 feet, out float off, bool attach = false)
        {
            float remaining = Project(feet, out off, out int segment, attach);
            cursor = segment;
            return remaining;
        }

        internal float Remaining(Vector2 feet, out float off) => Project(feet, out off, out _, false);

        // Flat Jump chords also describe uninterrupted ground. Leave those
        // to the physical lane sweep. A turn, a change of level or a drop
        // needs control at its entrance, before the destination is reached.
        internal float? DashBoundary(int side)
        {
            int end = Math.Min(Moves.Length, cursor + PreviewSegments);
            for (int i = cursor; i < end; i++)
            {
                Vector2 delta = Points[i + 1] - Points[i];
                if (delta.X * side < 0 || Math.Abs(delta.Y) > 16f ||
                    Moves[i] != CompanionRouteMove.Walk && Moves[i] != CompanionRouteMove.Jump &&
                    Moves[i] != CompanionRouteMove.Approach)
                    return Points[i].X;
            }
            return end < Moves.Length || Partial ? Points[end].X : (float?)null;
        }

        // A run-up needs a real turn into an upward edge. The projection
        // can stop just before its take-off vertex. Do not treat arbitrary
        // sideways travel along an unrelated route as a better launch.
        internal bool BacksUpForRise(Vector2 feet, float displacement, float gravity, int width)
        {
            for (int i = cursor; i < Moves.Length && i <= cursor + 1; i++)
            {
                Vector2 entry = Points[i];
                if (Moves[i] == CompanionRouteMove.Jump && Math.Abs(entry.Y - feet.Y) <= 2f &&
                    Math.Abs(entry.X - feet.X) <= width && (entry.Y - Points[i+1].Y) * gravity > 16f &&
                    (Points[i+1].X - entry.X) * displacement < 0f) return true;
            }
            return false;
        }

        // A shared vertex may still project to the previous segment.
        // Use only an adjacent rising jump with a real horizontal offset.
        // A projected point is a trial target, not a landing receipt.
        internal bool TryJumpEntry(Vector2 feet, float gravity, int width, out int edge)
        {
            for (edge = cursor; edge < Moves.Length && edge <= cursor + 1; edge++)
            {
                if (Moves[edge] != CompanionRouteMove.Jump) continue;
                var from = Points[edge];
                var delta = Points[edge + 1] - from;
                if (Math.Abs(from.X - feet.X) <= width && Math.Abs(from.Y - feet.Y) <= 2f &&
                    -delta.Y * gravity > 16f && Math.Abs(delta.X) >= width) return true;
            }
            return false;
        }

        // The cursor can still be on the final approach segment at its
        // endpoint. Do not skip a different level to take a later lift.
        internal bool TryPlatformRise(Vector2 feet, out Vector2 landing)
        {
            landing = default;
            for (int i = cursor; i < Moves.Length && i <= cursor + 2; i++)
            {
                // At a shared endpoint projection deliberately keeps the
                // preceding segment. Its landing can be the next takeoff.
                if (Math.Abs(Points[i].Y - feet.Y) > 2f)
                {
                    if (i == cursor && Math.Abs(Points[i + 1].Y - feet.Y) <= 2f) continue;
                    break;
                }
                if (Moves[i] != CompanionRouteMove.PlatformRise) continue;
                landing = Points[i + 1];
                return Math.Abs(Points[i].X - feet.X) <= 16f;
            }
            return false;
        }

        // A platform can be continuous across a sealed pit. Projection
        // alone can credit the far side of the wall while falling inside it.
        internal bool ApproachingDrop(Vector2 feet, out float inlet)
        {
            inlet = feet.X;
            int end = Math.Min(Moves.Length, cursor + PreviewSegments);
            for (int i = cursor; i < end; i++)
            {
                if (Math.Abs(Points[i].Y - feet.Y) > 17f) break;
                if (Moves[i] == CompanionRouteMove.PlatformDrop)
                {
                    inlet = Points[i].X;
                    return true;
                }
                if (Moves[i] == CompanionRouteMove.EdgeDrop)
                {
                    inlet = Points[i + 1].X;
                    // The body must clear the wall underneath, not just
                    // overlap the outermost pixel of the upper platform.
                    inlet += Math.Sign(inlet - Points[i].X) * 12f;
                    return true;
                }
            }
            return false;
        }

        private float Project(Vector2 feet, out float off, out int segment, bool attach)
        {
            float best = float.MaxValue, bestAlong = 0f;
            int first = attach ? 0 : Math.Max(0, cursor - 3);
            int end = attach ? Points.Length - 1 : Math.Min(Points.Length - 1, cursor + PreviewSegments);
            segment = first;
            // Twenty-four short edges can already include the entire return
            // corridor downstairs. Bound projection by displacement as well:
            // a right-angled turn takes at most sqrt(2) times its chord, plus
            // a cell of footing tolerance. A wall cannot grant that detour.
            float limit = along[cursor] + 16f + (float)Math.Sqrt(2f * Vector2.DistanceSquared(feet, Points[cursor]));
            for (int i = first; i < end && along[i] <= limit; i++)
            {
                Vector2 a = Points[i], b = Points[i + 1];
                float origin = along[i];
                if (ClearsLip(Points,Moves,i))
                {
                    // 折角与路径线一致。脚没完全迈出，还在上层的横段；
                    // 直接投到斜弦会把最后一点横移当成偏航，诱发原地跳。
                    float x = MathHelper.Clamp(feet.X, Math.Min(a.X, b.X), Math.Max(a.X, b.X));
                    float horizontal = origin + Math.Abs(x - a.X);
                    float gap = Vector2.DistanceSquared(feet, new Vector2(x, a.Y));
                    if (horizontal <= limit && gap < best)
                    {
                        best = gap;
                        bestAlong = horizontal;
                        segment = i;
                    }
                    origin += Math.Abs(b.X - a.X);
                    a.X = b.X;
                }
                Vector2 ab = b - a;
                float lengthSquared = ab.LengthSquared();
                if (lengthSquared <= 0f) continue;
                float t = MathHelper.Clamp(Vector2.Dot(feet - a, ab) / lengthSquared, 0f, 1f);
                float distance = Vector2.DistanceSquared(feet, a + ab * t);
                if (distance >= best) continue;
                float progress = origin + (along[i + 1] - origin) * t;
                if (progress > limit) continue;
                best = distance;
                bestAlong = progress;
                segment = i;
            }
            off = (float)Math.Sqrt(best);
            return Math.Max(0f, Length - bestAlong);
        }
    }
}
