using System;

namespace JueMingR.Features.WeaponStats
{
    public enum HoikTileShape : byte
    {
        None = 0,
        // Terraria Tile.slope() == 1: topSlope && rightSlope (bottom+left solid, top-right cut -> ◣)
        SlopeDownRight = 1,
        // Terraria Tile.slope() == 2: topSlope && leftSlope (bottom+right solid, top-left cut -> ◢)
        SlopeDownLeft = 2,
        // Terraria Tile.slope() == 3: bottomSlope && rightSlope (top+left solid, bottom-right cut -> ◤)
        SlopeUpRight = 3,
        // Terraria Tile.slope() == 4: bottomSlope && leftSlope (top+right solid, bottom-left cut -> ◥)
        SlopeUpLeft = 4,
        // Terraria Tile.halfBrick() == true (bottom half solid -> ▄)
        HalfBrick = 5
    }

    public enum HoikDirection : byte
    {
        None = 0,
        Right = 1,
        Left = 2,
        Up = 3,
        Down = 4
    }

    public struct HoikTileAnalysis
    {
        public HoikTileShape Shape;
        public bool IsPlatform;
        public bool IsActuated;
        public HoikDirection PrimaryDirection;
        public HoikDirection SecondaryDirection;
        public string ShapeLabel;
        public string HoikSummary;

        public bool IsValid { get { return Shape != HoikTileShape.None; } }
    }

    // Pure Terraria 1.4.6.2 Hoik geometry classifier (verified against Terraria.Collision.SlopeCollision IL):
    //   slope 1 (◣, top+rightSlope): bottom-left solid -> Horizontal Hoik RIGHT (→), Vertical Hoik UP (↑)
    //   slope 2 (◢, top+leftSlope):  bottom-right solid -> Horizontal Hoik LEFT (←), Vertical Hoik UP (↑)
    //   slope 3 (◤, bot+rightSlope): top-left solid -> Horizontal Hoik RIGHT (→), Vertical Hoik DOWN (↓)
    //   slope 4 (◥, bot+leftSlope):  top-right solid -> Horizontal Hoik LEFT (←), Vertical Hoik DOWN (↓)
    //   halfBrick (▄):               bottom-half solid -> Mounting / step-up entry tile (↑)
    public static class HoikSlopeClassifier
    {
        public static HoikTileShape ResolveShape(byte slope, bool halfBrick)
        {
            if (halfBrick) return HoikTileShape.HalfBrick;
            if (slope >= 1 && slope <= 4) return (HoikTileShape)slope;
            return HoikTileShape.None;
        }

        public static HoikDirection GetHorizontalPush(HoikTileShape shape)
        {
            switch (shape)
            {
                case HoikTileShape.SlopeDownRight:
                case HoikTileShape.SlopeUpRight:
                    return HoikDirection.Right;
                case HoikTileShape.SlopeDownLeft:
                case HoikTileShape.SlopeUpLeft:
                    return HoikDirection.Left;
                default:
                    return HoikDirection.None;
            }
        }

        public static HoikDirection GetVerticalPush(HoikTileShape shape)
        {
            switch (shape)
            {
                case HoikTileShape.SlopeDownRight:
                case HoikTileShape.SlopeDownLeft:
                case HoikTileShape.HalfBrick:
                    return HoikDirection.Up;
                case HoikTileShape.SlopeUpRight:
                case HoikTileShape.SlopeUpLeft:
                    return HoikDirection.Down;
                default:
                    return HoikDirection.None;
            }
        }

        public static bool IsVerticalPartner(HoikTileShape a, HoikTileShape b)
        {
            if (a == HoikTileShape.None || b == HoikTileShape.None ||
                a == HoikTileShape.HalfBrick || b == HoikTileShape.HalfBrick)
            {
                return false;
            }
            return GetVerticalPush(a) == GetVerticalPush(b);
        }

        public static bool IsHorizontalPartner(HoikTileShape a, HoikTileShape b)
        {
            if (a == HoikTileShape.None || b == HoikTileShape.None ||
                a == HoikTileShape.HalfBrick || b == HoikTileShape.HalfBrick)
            {
                return false;
            }
            return GetHorizontalPush(a) == GetHorizontalPush(b);
        }

        public static HoikTileAnalysis Classify(
            byte slope,
            bool halfBrick,
            bool isPlatform,
            bool isActuated,
            bool hasVerticalTrackPartner,
            bool hasHorizontalTrackPartner,
            bool hasRightPushToothOnRight,
            bool hasLeftPushToothOnLeft)
        {
            HoikTileShape shape = ResolveShape(slope, halfBrick);
            if (shape == HoikTileShape.None)
            {
                return default(HoikTileAnalysis);
            }

            if (isPlatform)
            {
                HoikDirection platDir = HoikDirection.None;
                string pLabel;
                string pSummary;
                if (shape == HoikTileShape.HalfBrick)
                {
                    platDir = HoikDirection.Up;
                    pLabel = "半平台";
                    pSummary = "单向穿墙/Hoik 垫脚";
                }
                else if (shape == HoikTileShape.SlopeDownRight)
                {
                    platDir = HoikDirection.Right;
                    pLabel = "阶梯平台(\\)";
                    pSummary = "单向穿墙/右向入口(→)";
                }
                else if (shape == HoikTileShape.SlopeDownLeft)
                {
                    platDir = HoikDirection.Left;
                    pLabel = "阶梯平台(/)";
                    pSummary = "单向穿墙/左向入口(←)";
                }
                else
                {
                    platDir = HoikDirection.Up;
                    pLabel = "锤击平台";
                    pSummary = "单向穿墙/Hoik 入口";
                }

                return new HoikTileAnalysis
                {
                    Shape = shape,
                    IsPlatform = true,
                    IsActuated = isActuated,
                    PrimaryDirection = platDir,
                    SecondaryDirection = HoikDirection.None,
                    ShapeLabel = pLabel,
                    HoikSummary = isActuated ? pSummary + " [已虚化]" : pSummary
                };
            }

            if (shape == HoikTileShape.HalfBrick)
            {
                HoikDirection mountDir = hasRightPushToothOnRight && !hasLeftPushToothOnLeft
                    ? HoikDirection.Right
                    : (hasLeftPushToothOnLeft && !hasRightPushToothOnRight ? HoikDirection.Left : HoikDirection.None);
                string summary = mountDir == HoikDirection.Right
                    ? "Hoik入口垫脚: 上抬(↑) → 接右侧轨道"
                    : (mountDir == HoikDirection.Left
                        ? "Hoik入口垫脚: 上抬(↑) ← 接左侧轨道"
                        : "Hoik入口垫脚 (上抬半格 ↑)");
                return new HoikTileAnalysis
                {
                    Shape = shape,
                    IsPlatform = false,
                    IsActuated = isActuated,
                    PrimaryDirection = HoikDirection.Up,
                    SecondaryDirection = mountDir,
                    ShapeLabel = "半砖",
                    HoikSummary = isActuated ? summary + " [已虚化]" : summary
                };
            }

            HoikDirection horiz = GetHorizontalPush(shape);
            HoikDirection vert = GetVerticalPush(shape);
            bool verticalMode = hasVerticalTrackPartner && !hasHorizontalTrackPartner;
            HoikDirection primary = verticalMode ? vert : horiz;
            HoikDirection secondary = verticalMode ? horiz : vert;

            string shapeLabel;
            switch (shape)
            {
                case HoikTileShape.SlopeDownRight: shapeLabel = "斜坡1(底齿→/↑)"; break;
                case HoikTileShape.SlopeDownLeft: shapeLabel = "斜坡2(底齿←/↑)"; break;
                case HoikTileShape.SlopeUpRight: shapeLabel = "斜坡3(顶齿→/↓)"; break;
                default: shapeLabel = "斜坡4(顶齿←/↓)"; break;
            }

            string hText = horiz == HoikDirection.Right ? "右推(→)" : "左推(←)";
            string vText = vert == HoikDirection.Up ? "上升(↑)" : "下降(↓)";
            string hoikSummary = verticalMode
                ? ("竖向Hoik: " + vText + " · 横向:" + hText)
                : ("Hoik: " + hText + " / " + vText);
            if (isActuated) hoikSummary += " [已虚化]";

            return new HoikTileAnalysis
            {
                Shape = shape,
                IsPlatform = false,
                IsActuated = isActuated,
                PrimaryDirection = primary,
                SecondaryDirection = secondary,
                ShapeLabel = shapeLabel,
                HoikSummary = hoikSummary
            };
        }
    }
}
