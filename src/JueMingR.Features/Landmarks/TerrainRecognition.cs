using System;
using System.Collections.Generic;

namespace JueMingR.Features.Landmarks
{
    public enum TerrainEvidence : byte { None, Shimmer, Cloud, Sunplate, SkyChest, Water }

    // One scan owns this frontier. Both input adapters visit columns left to right
    // and cells top to bottom. Missing cells (including unknown sections) are gaps.
    // Keep only the last label at each height, never a second copy of the world.
    public sealed class TerrainRecognition
    {
        private sealed class Region
        {
            internal readonly TerrainEvidence Kind;
            internal int Left, Top, Right, Bottom, Count, CloudFloor;
            internal Region Parent;

            internal Region(int x, int y, TerrainEvidence kind)
            {
                Kind = kind;
                Left = Right = x;
                Top = Bottom = y;
            }

            internal Region Root()
            {
                Region root = this;
                while (root.Parent != null) root = root.Parent;
                if (root != this) Parent = root;
                return root;
            }

            internal void Include(int x, int y)
            {
                Right = x;
                Top = Math.Min(Top, y);
                Bottom = Math.Max(Bottom, y);
                Count++;
            }

            internal Region Join(Region other)
            {
                if (other == this) return this;
                if (other.Count > Count) return other.Join(this);
                other.Parent = this;
                Left = Math.Min(Left, other.Left);
                Right = Math.Max(Right, other.Right);
                Top = Math.Min(Top, other.Top);
                Bottom = Math.Max(Bottom, other.Bottom);
                Count += other.Count;
                CloudFloor += other.CloudFloor;
                return this;
            }
        }

        private readonly int[] column;
        private readonly Region[] row;
        private readonly List<Region> active = new List<Region>();
        private readonly List<Region> clouds = new List<Region>();
        private readonly List<Region> clues = new List<Region>();
        private Region shimmer;
        private int currentX = -1;

        public TerrainRecognition(int height)
        {
            column = new int[height];
            row = new Region[height];
        }

        public void Observe(int x, int y, TerrainEvidence kind)
        {
            if (x != currentX) Retire(x);
            Region label = null;
            if (row[y] != null && column[y] == x - 1 && row[y].Kind == kind)
                label = row[y].Root();
            if (y > 0 && column[y - 1] == x && row[y - 1] != null)
            {
                var above = row[y - 1].Root();
                if (above.Kind == kind) label = label == null ? above : label.Join(above);
                // No-surface/error worlds can place cloud lakes underground.
                // Require physical cloud support instead of a depth cutoff.
                else if (kind == TerrainEvidence.Cloud && above.Kind == TerrainEvidence.Water)
                    above.CloudFloor++;
            }
            if (label == null)
            {
                label = new Region(x, y, kind);
                active.Add(label);
            }
            label.Include(x, y);
            row[y] = label;
            column[y] = x;
        }

        // No future cell can touch a component that ended before x-1. Compact
        // in place so fragmented water cannot make each column quadratic.
        private void Retire(int x)
        {
            currentX = x;
            int kept = 0;
            for (int i = 0; i < active.Count; i++)
            {
                Region area = active[i];
                if (area.Parent != null) continue;
                if (area.Right >= x - 1) active[kept++] = area;
                else Consider(area);
            }
            active.RemoveRange(kept, active.Count - kept);
        }

        private void Consider(Region area)
        {
            int width = area.Right - area.Left + 1, height = area.Bottom - area.Top + 1;
            // Evidence thresholds reject stray drops, decorative cloud tufts
            // and shallow puddles. A player-built replica is indistinguishable.
            switch (area.Kind)
            {
                case TerrainEvidence.Shimmer:
                    if (area.Count >= 100 && width >= 15 && height >= 4 &&
                        (shimmer == null || shimmer.Count < area.Count)) shimmer = area;
                    break;
                case TerrainEvidence.Cloud:
                    if (area.Count >= 200 && width >= 32) clouds.Add(area);
                    break;
                case TerrainEvidence.Sunplate:
                    if (area.Count >= 20 && width >= 12 && height >= 5) clues.Add(area);
                    break;
                case TerrainEvidence.SkyChest:
                    clues.Add(area);
                    break;
                case TerrainEvidence.Water:
                    if (area.Count >= 100 && width >= 20 && height >= 4 && area.CloudFloor >= 5) clues.Add(area);
                    break;
            }
            // Refuse pathological inputs instead of silently truncating a cache.
            if (clouds.Count > 256 || clues.Count > 1024) throw new InvalidOperationException();
        }

        public LandmarkBox[] Finish()
        {
            Retire(int.MaxValue);
            var boxes = new List<LandmarkBox>();
            if (shimmer != null) boxes.Add(Box(shimmer, LandmarkKind.Shimmer));
            foreach (var cloud in clouds)
            {
                Region chest = null, house = null, lake = null;
                foreach (var candidate in clues)
                {
                    int center = (candidate.Left + candidate.Right) / 2;
                    if (center < cloud.Left || center > cloud.Right) continue;
                    if (candidate.Kind == TerrainEvidence.Water)
                    {
                        if (candidate.Bottom >= cloud.Top - 1 && candidate.Bottom <= cloud.Bottom &&
                            (lake == null || lake.Count < candidate.Count)) lake = candidate;
                    }
                    else if (candidate.Bottom >= cloud.Top - 24 && candidate.Bottom <= cloud.Top + 14)
                    {
                        if (candidate.Kind == TerrainEvidence.SkyChest) chest = candidate;
                        else if (house == null || house.Count < candidate.Count) house = candidate;
                    }
                }
                // A looted house survives loss of its chest. Neither an isolated
                // chest nor an ordinary pond establishes a floating landmark.
                if (house != null) boxes.Add(Box(house, LandmarkKind.Island));
                else if (chest != null)
                    boxes.Add(new LandmarkBox(LandmarkKind.Island, chest.Left, chest.Top, chest.Left + 1, chest.Top + 1));
                else if (lake != null) boxes.Add(Box(lake, LandmarkKind.Lake));
            }
            if (boxes.Count > 128) throw new InvalidOperationException();
            return boxes.ToArray();
        }

        private static LandmarkBox Box(Region area, LandmarkKind kind)
        {
            return new LandmarkBox(kind, area.Left, area.Top, area.Right, area.Bottom);
        }
    }
}
