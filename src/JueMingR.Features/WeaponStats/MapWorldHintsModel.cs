using System;

namespace JueMingR.Features.WeaponStats
{
    public enum ExploredResourceKind : byte
    {
        PlanteraBulb = 0,
        LifeFruit = 1,
        BiomeChest = 2,
        EnchantedSword = 3,
        ShimmerPool = 4
    }

    public sealed class ExploredResourcePin
    {
        public ExploredResourceKind Kind;
        public int TileX;
        public int TileY;
        public string Label;
        public string Detail;
    }

    public struct AetherBandRect
    {
        public int LeftTile;
        public int RightTile;
        public int TopTile;
        public int BottomTile;
        public bool IsJungleSideConfirmed;
        public string Label;
    }

    // Pure geometry calculator for Terraria 1.4.4-1.4.6.2 Aether (Shimmer) theoretical bands
    // using only world dimensions and already-explored Jungle tile votes (never leaks fog-of-war).
    public static class AetherBandCalculator
    {
        public static AetherBandRect[] ComputeBands(
            int maxTilesX,
            int maxTilesY,
            double worldSurface,
            double rockLayer,
            int exploredJungleLeftVotes,
            int exploredJungleRightVotes)
        {
            if (maxTilesX < 400 || maxTilesY < 300)
            {
                return new AetherBandRect[0];
            }

            int top = Math.Max((int)worldSurface + 15, (int)rockLayer - 40);
            int bottom = Math.Min(maxTilesY - 220, (int)(rockLayer + (maxTilesY - 200 - rockLayer) * 0.62));
            if (bottom <= top + 20)
            {
                bottom = Math.Min(maxTilesY - 40, top + 60);
            }

            int leftX1 = Math.Max(40, (int)(maxTilesX * 0.045));
            int leftX2 = Math.Max(leftX1 + 20, (int)(maxTilesX * 0.21));
            int rightX1 = Math.Min(maxTilesX - 60, (int)(maxTilesX * 0.79));
            int rightX2 = Math.Min(maxTilesX - 40, Math.Max(rightX1 + 20, (int)(maxTilesX * 0.955)));

            bool leftConfirmed = exploredJungleLeftVotes >= 40 && exploredJungleLeftVotes > exploredJungleRightVotes * 2;
            bool rightConfirmed = exploredJungleRightVotes >= 40 && exploredJungleRightVotes > exploredJungleLeftVotes * 2;

            if (leftConfirmed)
            {
                return new[]
                {
                    new AetherBandRect
                    {
                        LeftTile = leftX1,
                        RightTile = leftX2,
                        TopTile = top,
                        BottomTile = bottom,
                        IsJungleSideConfirmed = true,
                        Label = "微光理论带 (已确认丛林侧)"
                    }
                };
            }

            if (rightConfirmed)
            {
                return new[]
                {
                    new AetherBandRect
                    {
                        LeftTile = rightX1,
                        RightTile = rightX2,
                        TopTile = top,
                        BottomTile = bottom,
                        IsJungleSideConfirmed = true,
                        Label = "微光理论带 (已确认丛林侧)"
                    }
                };
            }

            return new[]
            {
                new AetherBandRect
                {
                    LeftTile = leftX1,
                    RightTile = leftX2,
                    TopTile = top,
                    BottomTile = bottom,
                    IsJungleSideConfirmed = false,
                    Label = "微光候选带 (探索丛林后锁定单侧)"
                },
                new AetherBandRect
                {
                    LeftTile = rightX1,
                    RightTile = rightX2,
                    TopTile = top,
                    BottomTile = bottom,
                    IsJungleSideConfirmed = false,
                    Label = "微光候选带 (探索丛林后锁定单侧)"
                }
            };
        }
    }
}
