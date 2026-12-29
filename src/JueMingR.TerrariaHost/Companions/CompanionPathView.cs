using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // One game-thread scratch buffer per host. Consume immediately for this
    // actor. It owns no terrain, program, route, actor or graphics resources.
    internal sealed class CompanionPathView
    {
        private const int JoinSegments = 96;
        private const int DisplaySegments = 128;
        private const float JoinDistance = 20f;
        internal readonly Vector2[] Points = new Vector2[256];
        internal int Count, ShortCount, RouteStart, RouteReads;
        internal bool Partial;
        internal string Status, MarkerText;
        internal Vector2? Marker, Stop;

        internal void Clear()
        {
            Count = ShortCount = RouteReads = 0;
            RouteStart = -1;
            Partial = false;
            Status = MarkerText = string.Empty;
            Marker = Stop = null;
        }

        internal void Begin(Player body, in CompanionStepSelector.Program program, int frame)
        {
            // Predicted[frame] is the position already consumed by Player.Update.
            // Replace it with the actual center; never draw a correction backwards.
            var center = body.Center + body.netOffset;
            Points[Count++] = center;
            if (program.Predicted != null && frame < program.Length &&
                Vector2.DistanceSquared(body.position, program.Predicted[frame]) <= 16f * 16f)
            {
                var offset = center - body.position;
                for (int i = frame + 1; i <= program.Length && Count < 121; i++)
                {
                    var point = program.Predicted[i] + offset;
                    float distance = Vector2.DistanceSquared(Points[Count - 1], point);
                    if (distance >= 9f || i == program.Length && distance >= .25f)
                        Points[Count++] = point;
                }
            }
            ShortCount = Count;
        }

        // Route vertices are feet, not top-left positions. Start at the
        // real progress cursor and splice at the closest forward projection
        // of the short landing. Never seek across the whole map to find a join.
        internal void Continue(CompanionRoutePath route, Player body)
        {
            var points = route.Points;
            int start = route.Cursor;
            int end = Math.Min(points.Length - 1, start + JoinSegments);
            var offset = Points[0] - CompanionNativeContact.Feet(body);
            var landing = Points[ShortCount - 1] - offset;
            // A later bend may lie closer across a thin wall. The search
            // cannot skip more route than our actual offset from the cursor
            // plus the available forecast arc and one tile of grid rounding.
            float budget = Vector2.Distance(points[start], Points[0] - offset) + 16f;
            for (int i = 1; i < ShortCount; i++) budget += Vector2.Distance(Points[i - 1], Points[i]);
            float best = JoinDistance * JoinDistance;
            int join = -1;
            bool includeCorner = false;
            for (int i = start; i < end && budget >= 0f && best >= .25f; i++)
            {
                RouteReads++;
                Vector2 a = points[i], corner = Corner(route, i);
                for (int leg = 0; leg < 2; leg++)
                {
                    Vector2 b = leg == 0 ? corner : points[i + 1];
                    Vector2 segment = b - a;
                    float length = segment.LengthSquared();
                    if (length < .01f) continue;
                    float t = MathHelper.Clamp(Vector2.Dot(landing - a, segment) / length, 0f, 1f);
                    float span = (float)Math.Sqrt(length);
                    if (span * t > budget) { budget = -1f; break; }
                    budget -= span;
                    float distance = Vector2.DistanceSquared(landing, a + segment * t);
                    if (distance < best)
                    {
                        join = i;
                        includeCorner = leg == 0 && corner != points[i + 1];
                        best = distance;
                    }
                    if (budget < 0f || best < .25f || b == points[i + 1]) break;
                    a = b;
                }
            }
            // A distant route, a partial forecast in the air and a delayed
            // result do not justify a straight connector through an obstacle.
            if (join < 0) return;
            int last = Math.Min(points.Length - 1, join + DisplaySegments);
            for (int i = join; i < last; i++)
            {
                RouteReads++;
                if ((i > join || includeCorner) && !Append(Corner(route, i) + offset)) return;
                if (!Append(points[i + 1] + offset)) return;
            }
            // Display clipping is not a search result. Only the real end of a
            // partial route can carry a continuation marker.
            if (last == points.Length - 1 && route.Partial)
            {
                Partial = true;
                Marker = points[last] + offset;
                MarkerText = "本段终点";
            }
        }

        // Match the columns actually checked by the worker. Taking a chord
        // between feet here could send a dash through a solid ledge. A plain
        // walk or a vertical drop needs only the original endpoint.
        private static Vector2 Corner(CompanionRoutePath route, int edge)
        {
            var a = route.Points[edge];
            var b = route.Points[edge + 1];
            if (a.X == b.X || a.Y == b.Y || route.Moves == null || edge >= route.Moves.Length) return b;
            switch (route.Moves[edge])
            {
                case CompanionRouteMove.EdgeDrop: return new Vector2(b.X, a.Y);
                case CompanionRouteMove.Jump: return new Vector2(a.X, b.Y);
                default: return b;
            }
        }

        private bool Append(Vector2 point)
        {
            if (Vector2.DistanceSquared(point, Points[Count - 1]) < .25f) return true;
            if (Count >= ShortCount + 2)
            {
                Vector2 a = Points[Count - 1] - Points[Count - 2];
                Vector2 b = point - Points[Count - 1];
                if (a.X * b.Y == a.Y * b.X && Vector2.Dot(a, b) > 0f)
                {
                    Points[Count - 1] = point;
                    return true;
                }
            }
            if (Count - ShortCount >= DisplaySegments) return false;
            Points[Count++] = point;
            RouteStart = ShortCount - 1;
            return true;
        }

        // Clip after the native camera and UI transform. Both endpoints may
        // be off screen while their connecting segment remains visible.
        internal static bool Clip(ref Vector2 from, ref Vector2 to, int width, int height)
        {
            var delta = to - from;
            float length = delta.LengthSquared();
            if (!(length >= .25f) || float.IsInfinity(length) || width <= 0 || height <= 0) return false;
            float low = 0f, high = 1f;
            if (!Edge(-delta.X, from.X, ref low, ref high) || !Edge(delta.X, width - from.X, ref low, ref high) ||
                !Edge(-delta.Y, from.Y, ref low, ref high) || !Edge(delta.Y, height - from.Y, ref low, ref high)) return false;
            to = from + delta * high;
            from += delta * low;
            return Vector2.DistanceSquared(from, to) >= .25f;
        }

        private static bool Edge(float direction, float gap, ref float low, ref float high)
        {
            if (direction == 0f) return gap >= 0f;
            float t = gap / direction;
            if (direction < 0f) low = Math.Max(low, t);
            else high = Math.Min(high, t);
            return low <= high;
        }
    }
}
