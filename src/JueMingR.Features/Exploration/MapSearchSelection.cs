using System;
using System.Collections.Generic;

namespace JueMingR.Features.Exploration
{
    public sealed class TrackedLocation
    {
        public MapSearchTarget Target { get; }
        public float X { get; private set; }
        public float Y { get; private set; }
        public int Distance { get; private set; } = -1;
        public string DistanceText { get; private set; } = "暂不可见";

        internal TrackedLocation(MapSearchTarget target) { Target = target; }

        // A hollow vein may enclose the player. Both the direction and arrival
        // use the nearest real cell, never the box or a rounded display value.
        internal bool Arrived(float playerX, float playerY)
        {
            if (!Target.Visible)
            {
                Distance = -1;
                DistanceText = "暂不可见";
                return false;
            }
            double squared = Target.Nearest(playerX, playerY, out float x, out float y);
            X = x;
            Y = y;
            int distance = (int)Math.Round(Math.Sqrt(squared));
            if (distance != Distance)
            {
                Distance = distance;
                DistanceText = "约" + distance + "格";
            }
            return squared <= 225;
        }
    }

    // Search results and explicit tracks have different lifetimes. A press
    // carries the instance that was actually drawn, not a reusable row index.
    public sealed class MapSearchSelection
    {
        private readonly List<MapSearchTarget> matches = new List<MapSearchTarget>(3);
        private readonly List<TrackedLocation> tracking = new List<TrackedLocation>(3);
        public IReadOnlyList<MapSearchTarget> Matches => matches;
        public IReadOnlyList<TrackedLocation> Tracking => tracking;
        public MapSearchTarget Selected { get; private set; }

        public void Publish(MapSearchTarget[] targets)
        {
            ClearResults();
            matches.AddRange(targets);
            if (matches.Count != 0) Selected = matches[0];
        }

        public void ClearResults() { matches.Clear(); Selected = null; }
        public void Reset() { ClearResults(); tracking.Clear(); }
        public bool Select(MapSearchTarget target)
        {
            if (!matches.Contains(target)) return false;
            Selected = target;
            return true;
        }
        public bool Tracked(MapSearchTarget target)
        {
            foreach (var track in tracking)
                if (track.Target.Same(target)) return true;
            return false;
        }

        public bool Track()
        {
            if (Selected == null || !Selected.Visible) return false;
            if (!Tracked(Selected))
            {
                if (tracking.Count >= 3) return false;
                tracking.Add(new TrackedLocation(Selected));
            }
            ClearResults();
            return true;
        }

        private void RemoveMatch(int index)
        {
            bool wasSelected = matches[index] == Selected;
            matches.RemoveAt(index);
            if (wasSelected) Selected = matches.Count == 0 ? null : matches[0];
        }
        public void Stop(TrackedLocation track)
        {
            if (!tracking.Remove(track)) return;
            // An explicit stop also retires this target in a newer batch.
            for (int i = matches.Count - 1; i >= 0; --i)
                if (track.Target.Same(matches[i])) RemoveMatch(i);
        }

        public void Refresh(float x, float y, bool alive, bool mapOpen, Func<MapSearchTarget, bool> refresh)
        {
            if (mapOpen)
                for (int i = matches.Count - 1; i >= 0; --i)
                    if (matches[i].IsNpc && (!refresh(matches[i]) || !matches[i].Visible)) RemoveMatch(i);
            for (int i = tracking.Count - 1; i >= 0; --i)
            {
                var track = tracking[i];
                if (track.Target.IsNpc && !refresh(track.Target) || alive && track.Arrived(x, y))
                    Stop(track);
            }
        }
    }
}
