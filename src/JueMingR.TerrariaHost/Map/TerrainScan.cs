using System;
using System.Diagnostics;
using JueMingR.Features.Landmarks;
using JueMingR.TerrariaHost.World;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed partial class TerrainScan
    {
        private readonly WorldTileSource source;
        private readonly TerrainRecognition recognition;
        private readonly int width, height;
        private readonly bool partial;
        private int x, y;

        internal TerrainScan(int width, int height, bool partial = false)
        {
            source = WorldTileSource.Capture();
            this.width = width;
            this.height = height;
            this.partial = partial;
            recognition = new TerrainRecognition(height);
        }

        // Game thread only. Check the native section owner once per vertical
        // section slice. Allocated default tiles are not network evidence.
        internal LandmarkBox[] Step(int budget)
        {
            if (budget <= 0 || !source.Current || Main.maxTilesX != width || Main.maxTilesY != height ||
                (Main.netMode == 1 && !partial)) throw new InvalidOperationException();
            long start = Stopwatch.GetTimestamp();
            var tiles = Main.tile;
            do
            {
                int stop = Math.Min(height, Math.Min(y + budget, (y / Main.sectionHeight + 1) * Main.sectionHeight));
                budget -= stop - y;
                if (partial && !WorldTileKnowledge.CellKnown(x, y)) y = stop;
                for (; y < stop; y++)
                {
                    var tile = tiles[x, y];
                    if (tile == null) continue;
                    TerrainEvidence value = Inspect(tile);
                    if (value != TerrainEvidence.None) recognition.Observe(x, y, value);
                }
                if (y == height)
                {
                    y = 0;
                    if (++x == width) return recognition.Finish();
                }
            }
            while (budget > 0 && Stopwatch.GetTimestamp() - start < Stopwatch.Frequency / 1000);
            return null;
        }

        private static TerrainEvidence Inspect(Tile tile)
        {
            return tile == null ? TerrainEvidence.None : Classify(tile.active() ? tile.type : -1,
                tile.frameX, tile.frameY, tile.liquid == 0 ? -1 : tile.liquidType());
        }

        // Shared by the live adapter and the detached file reader. TileID and
        // LiquidID values here are compile-time constants, never live lookups.
        private static TerrainEvidence Classify(int type, int frameX, int frameY, int liquid)
        {
            if (liquid == LiquidID.Shimmer) return TerrainEvidence.Shimmer;
            switch (type)
            {
                case TileID.Cloud:
                case TileID.RainCloud:
                case TileID.SnowCloud: return TerrainEvidence.Cloud;
                case TileID.Sunplate: return TerrainEvidence.Sunplate;
                case TileID.Containers:
                    // Only top-left frames. IslandHouse uses skyware (13) or a
                    // locked gold chest (2). A plain gold chest alone is ambiguous.
                    if (frameY == 0 && (frameX == 13 * 36 || frameX == 2 * 36))
                        return TerrainEvidence.SkyChest;
                    break;
            }
            return liquid == LiquidID.Water ? TerrainEvidence.Water : TerrainEvidence.None;
        }

        // A cache hit verifies local evidence, not the absence of new builds
        // elsewhere. Bound samples independently of untrusted cached box sizes.
        internal static bool ValidateLive(LandmarkBox[] terrain)
        {
            if (Main.netMode != 0 || Main.tile == null || terrain == null || terrain.Length == 0 || terrain.Length > 128)
                return false;
            foreach (var box in terrain)
            {
                if (box == null || box.Left < 0 || box.Top < 0 || box.Right >= Main.maxTilesX || box.Bottom >= Main.maxTilesY ||
                    box.Left > box.Right || box.Top > box.Bottom) return false;
                int center = (box.Left + box.Right) / 2;
                if (box.Kind == LandmarkKind.Island)
                {
                    if (Inspect(Main.tile[box.Left, box.Top]) != TerrainEvidence.SkyChest &&
                        (Inspect(Main.tile[center, box.Top]) != TerrainEvidence.Sunplate ||
                         Inspect(Main.tile[center, box.Bottom]) != TerrainEvidence.Sunplate)) return false;
                }
                else
                {
                    var expected = box.Kind == LandmarkKind.Shimmer ? TerrainEvidence.Shimmer : TerrainEvidence.Water;
                    if (box.Kind != LandmarkKind.Shimmer && box.Kind != LandmarkKind.Lake) return false;
                    if (Inspect(Main.tile[center, box.Top]) != expected ||
                        Inspect(Main.tile[center, (box.Top + box.Bottom) / 2]) != expected) return false;
                }
                if (box.Kind != LandmarkKind.Shimmer && !CloudBelow(center, box.Bottom)) return false;
            }
            return true;
        }

        // Local host without a pre-launch snapshot only. Once any section
        // touching a recorded target has arrived, the live scan owns that
        // target. Never paint a drained pond back over synchronized evidence.
        internal static LandmarkBox[] WithUnseenHistory(LandmarkBox[] current, LandmarkBox[] prior)
        {
            if (prior == null || prior.Length == 0) return current;
            var result = new System.Collections.Generic.List<LandmarkBox>(current);
            foreach (var box in prior)
            {
                if (result.Count >= 128) break;
                bool known = false;
                if (Main.sectionManager != null)
                    for (int x = Netplay.GetSectionX(box.Left); !known && x <= Netplay.GetSectionX(box.Right); x++)
                        for (int y = Netplay.GetSectionY(box.Top); y <= Netplay.GetSectionY(box.Bottom); y++)
                            if (Main.sectionManager.SectionLoaded(x, y)) { known = true; break; }
                if (!known) result.Add(box);
            }
            return result.Count == current.Length ? current : result.ToArray();
        }

        private static bool CloudBelow(int center, int bottom)
        {
            for (int y = bottom; y < Math.Min(Main.maxTilesY, bottom + 48); y++)
                if (Inspect(Main.tile[center, y]) == TerrainEvidence.Cloud) return true;
            return false;
        }
    }
}
