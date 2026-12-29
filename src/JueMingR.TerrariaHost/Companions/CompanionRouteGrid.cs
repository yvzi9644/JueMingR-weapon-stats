using System;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // 长期路线层的地形快照：主线程按格抄一份有界区域，后台线程只读这份副本。
    //
    // 为什么不让后台线程直接读 Main.tile：原版格子会被拆建、世界更新和多人补节区改写，
    // 换世界时整个数组还会被换掉。后台线程直接读原数组，既可能读到改了一半的格子，
    // 也可能读到已经作废的数组；抄成副本后两边不再共享任何可变状态。
    //
    // 地形按格，身体按实际像素宽高。路径检查可放下整具身体的区间，精细碰撞仍由近处预演核对。
    //
    // 只允许在游戏线程调用 Capture；Cells 之后只读。
    internal sealed class CompanionRouteGrid
    {
        internal const byte Air = 1, Solid = 2, Platform = 4, Unknown = 8, Door = 16;
        private const byte Restricted = 32;
        internal bool RestrictedGoal;
        // 区域上限：96 格宽 × 64 格高 = 6144 格，一次请求最多抄这么多。
        internal const int MaxWidth = 96, MaxHeight = 64;
        private const int MarginX = 16, MarginY = 10;
        internal int BodyWidth, BodyHeight;
        internal int BodyRows => (BodyHeight + 15) / 16;
        private const int MaxReach = 6;

        internal int OwnerKey;
        internal int JobId, Left, Top, Width, Height;
        internal byte[] Cells;
        internal int TerrainHash;
        internal int StartX, StartY, GoalX, GoalY;
        private float startCenter, minCenter, maxCenter;
        internal int WorldWidth, WorldHeight;
        private bool inverted;
        // Internal rows always increase along gravity. Tile rows and the
        // contact planes between them differ by one when reflected.
        internal Point WorldCell(Point cell) =>
            inverted ? new Point(cell.X, WorldHeight - 1 - cell.Y) : cell;
        internal bool Inverted => inverted;
        internal struct Entrance
        {
            internal Point Cell;
            internal long Sequence;
        }
        internal System.Collections.Generic.List<Entrance> Entrances;
        internal Vector2 RequestGoal;
        internal uint CapturedAt;
        // 身体能力（与地形同一时刻抄下来）：能跳多高、能横跨多远、能落多深。
        internal int MaxRiseRows, ReachColumns, MaxDropRows;
        internal bool CanDropThrough, AllowWingExit;
        internal int HookRows, WingRows, TriedSides;
        internal bool CanHover;
        internal Vector2? BlockedLaunch;
        internal const int West = 1, East = 2, Above = 4;
        internal bool CanExtendAbove => !inverted && Top > 0 && (TriedSides & Above) == 0 &&
            Top + Height > Math.Max(StartY, GoalY) + MarginY + 1;

        internal static CompanionRouteGrid Capture(Player body, CompanionMobilitySnapshot state, Vector2 feet, Vector2 goal, uint now, bool walkDoors) =>
            CaptureWindow(body, state, feet, goal, now, walkDoors, 0);

        internal static CompanionRouteGrid CaptureWindow(Player body, CompanionMobilitySnapshot state, Vector2 feet, Vector2 goal,
            uint now, bool walkDoors, int side)
        {
            int startX = (int)Math.Floor(feet.X / 16f);
            bool inverted = body.gravDir < 0;
            int startY = (int)Math.Floor(((inverted ? Main.maxTilesY * 16f - feet.Y : feet.Y) + .05f) / 16f);
            int goalX = (int)Math.Floor(goal.X / 16f);
            int goalY = (int)Math.Round((inverted ? Main.maxTilesY * 16f - goal.Y : goal.Y) / 16f);

            // 区域：起点到目标的跨度放得下时，以跨度中点为中心铺满上限（96×64）。
            // 绕路常常要往回走，只包住起点和目标的那一小块会把真正的路切掉
            // （实测要绕到起点左侧 25 格的下层，小区域直接判成无路）。
            // 跨度本身超过上限时保住起点、朝目标方向截断：目标太远时给的是"朝目标走"的一段。
            int spanLeft = Math.Min(startX, goalX), spanRight = Math.Max(startX, goalX);
            int spanTop = Math.Min(startY, goalY), spanBottom = Math.Max(startY, goalY);
            int left, right, top, bottom;
            if (spanRight - spanLeft + 1 <= MaxWidth)
            {
                left = (spanLeft + spanRight) / 2 - MaxWidth / 2;
                // Retry only a frontier reached in the preceding snapshot.
                // Keep both endpoints and stance clearance in the same search.
                if (side == East) left = Math.Max(left, spanLeft - 2);
                if (side == West) left = Math.Min(left, spanRight + 3 - MaxWidth);
                right = left + MaxWidth - 1;
            }
            else if (goalX >= startX) { left = startX - MarginX; right = left + MaxWidth - 1; }
            else { right = startX + MarginX; left = right - MaxWidth + 1; }
            if (spanBottom - spanTop + 1 <= MaxHeight)
            {
                top = (spanTop + spanBottom) / 2 - MaxHeight / 2;
                // A reached shaft was clipped before its next landing.
                // Retain both endpoints and the usual lower margin without
                // growing this capture or any worker search limit.
                if (side == Above) top = Math.Min(top, spanBottom + MarginY + 1 - MaxHeight);
                bottom = top + MaxHeight - 1;
            }
            else if (goalY >= startY) { top = startY - MarginY; bottom = top + MaxHeight - 1; }
            else { bottom = startY + MarginY; top = bottom - MaxHeight + 1; }
            // 贴边时整体平移进世界范围，不缩小区域。
            if (left < 0) { right -= left; left = 0; }
            if (top < 0) { bottom -= top; top = 0; }
            if (right > Main.maxTilesX - 1) { left -= right - (Main.maxTilesX - 1); right = Main.maxTilesX - 1; }
            if (bottom > Main.maxTilesY - 1) { top -= bottom - (Main.maxTilesY - 1); bottom = Main.maxTilesY - 1; }
            if (left < 0) left = 0;
            if (top < 0) top = 0;

            var grid = new CompanionRouteGrid
            {
                Left = left,
                Top = top,
                Width = Math.Max(1, right - left + 1),
                Height = Math.Max(1, bottom - top + 1),
                BodyWidth = body.width,
                BodyHeight = body.height,
                startCenter = feet.X,
                // Player.BordersMovement clamps the left edge, including
                // the whole body width on the right side of the world.
                minCenter = Main.leftWorld + 640f + body.width * .5f,
                maxCenter = Main.rightWorld - 640f - body.width * .5f,
                StartX = startX,
                StartY = startY,
                GoalX = goalX,
                GoalY = goalY,
                WorldWidth = Main.maxTilesX,
                WorldHeight = Main.maxTilesY,
                inverted = inverted,
                RequestGoal = goal,
                RestrictedGoal = CompanionZoneMotion.AtFeet(body, goal),
                CapturedAt = now,
            };
            grid.Cells = new byte[grid.Width * grid.Height];
            grid.Fill(walkDoors);
            grid.CaptureCapabilities(body, state);
            return grid;
        }

        // 主线程逐格分类。斜砖、半砖一律按实心算；家具、植物这类非实心装饰按空算，
        // 到底挡不挡由现选层按真实碰撞推演。
        private void Fill(bool walkDoors)
        {
            var zones = CompanionZones.Current;
            int worldTop = inverted ? WorldHeight - Top - Height : Top;
            bool restrict = (zones.Kinds & ZoneKind.Move) != 0 &&
                zones.Intersects(Left, worldTop, Left + Width - 1, worldTop + Height - 1, ZoneKind.Move);
            int hash = (BodyWidth * 31 + BodyHeight) * 4 + (walkDoors ? 1 : 0) + (inverted ? 2 : 0);
            for (int y = 0; y < Height; y++)
            {
                int worldY = inverted ? WorldHeight - 1 - Top - y : Top + y;
                for (int x = 0; x < Width; x++)
                {
                    byte kind = MovementCell(Left + x, worldY, inverted);
                    // A complete, unlocked door may connect two floor spans.
                    // Only the worker sees that possibility. Actual collision
                    // stays solid until the actor observes the open structure.
                    if (walkDoors && kind == Solid)
                    {
                        ushort type = Main.tile[Left + x, worldY].type;
                        if ((type == Terraria.ID.TileID.ClosedDoor || type == Terraria.ID.TileID.TallGateClosed) &&
                            CompanionDoor.TryRead(new Point(Left + x, worldY), out var door) && BodyHeight <= door.Aperture.Height &&
                            (door.SwingClear(1) || door.SwingClear(-1))) kind = Door;
                    }
                    // A restricted air cell cannot support a foot. Preserve
                    // real floors/platforms and block body clearance separately.
                    if (restrict && zones.Has(Left + x, worldY, ZoneKind.Move)) kind |= Restricted;
                    Cells[y * Width + x] = kind;
                    hash = hash * 31 + kind;
                }
            }
            TerrainHash = hash;
        }

        // Use the same gravity projection at capture and when checking the lip
        // against the live world. Only one-way platforms pass an inverted body.
        internal static byte MovementCell(int x, int y, bool inverted)
        {
            byte kind = Classify(x, y);
            return inverted && kind == Platform ? Air : kind;
        }

        // 游戏线程按原版格子分类；导航器判断"整只脚是否都踩在平台上"也用这一份。
        internal static byte Classify(int x, int y)
        {
            if (Main.tile == null || x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) return Unknown;
            // 客机未加载的节区按未知处理：路线不把身体带进没核对过的地形。
            if (!WorldTileKnowledge.CellKnown(x, y) || CompanionPendingSteps.Contains(x, y)) return Unknown;
            Tile tile = Main.tile[x, y];
            if (tile == null) return Unknown;
            if (!tile.active() || tile.inActive()) return Air;
            ushort type = tile.type;
            // TileCollision accepts solid tiles plus the top frame of
            // solidTop furniture. Table legs are empty, but real platforms
            // also carry tileSolid and remain platforms in other styles.
            bool solid = type < Main.tileSolid.Length && Main.tileSolid[type];
            if (type < Main.tileSolidTop.Length && Main.tileSolidTop[type] && (solid || tile.frameY == 0)) return Platform;
            return solid ? Solid : Air;
        }

        // Use both phases of the same full jump as the selector. Ignoring
        // ascent after release disconnects otherwise reachable return platforms.
        // Use the measured full height for a vertical platform jump. Offset
        // jumps keep their takeoff margin in the worker.
        internal static float JumpRise(CompanionMobilitySnapshot state) => JumpRise(state, out _, out _);

        private static float JumpRise(CompanionMobilitySnapshot state, out int ascent, out float gravity)
        {
            gravity = Math.Max(0.02f, Math.Abs(state.Gravity));
            float speed = Math.Max(0f, state.JumpSpeed - gravity);
            int hold = state.JumpHeight + 1;
            int coast = (int)(speed / gravity);
            ascent = hold + coast;
            return ascent * speed - gravity * coast * (coast + 1) * .5f;
        }

        private void CaptureCapabilities(Player body, CompanionMobilitySnapshot state)
        {
            float rise = JumpRise(state, out int ascent, out float gravity);
            MaxRiseRows = Math.Max(1, (int)(rise / 16f) - 1);
            VerticalRows = Math.Max(MaxRiseRows, (int)(rise / 16f));
            int fallFrames = (int)Math.Ceiling(Math.Sqrt(2f * rise / gravity));
            int reach = (int)(Math.Max(0.5f, state.Speed) * (ascent + fallFrames) / 16f) - 1;
            ReachColumns = Math.Min(MaxReach, Math.Max(1, reach));
            MaxDropRows = CompanionFallSafety.MaxSafeDropRows(body);
            // 平台下穿由现选层按真实几何判定；粗路线只在脚下确实是平台时提出这种走法。
            CanDropThrough = !inverted;
        }

        internal int VerticalRows;

        // Prefer a centred pull when the deck is wide enough. In a
        // two-tile opening the centre of either block clips a lip, but
        // the actor can rise between them and release before contact.
        internal bool PlatformLane(int x, int target, int from)
        {
            if (!Fit(x, target - BodyRows, from - 1, false, int.MaxValue, out float center, out _)) return false;
            int side = Math.Sign(center - (x * 16 + 8));
            if (side == 0 || Cell(x + side, target) != Platform) return true;
            return !Fit(x + side, target - BodyRows, from - 1, false, int.MaxValue, out float adjacent, out _) ||
                adjacent != (x + side) * 16 + 8;
        }

        internal byte Cell(int x, int y)
        {
            int cx = x - Left, cy = y - Top;
            // 区域外一律按未知：路线不会把身体带出已经核对过的范围。
            if (cx < 0 || cy < 0 || cx >= Width || cy >= Height) return Unknown;
            return Cells[cy * Width + cx];
        }

        // Only an in-snapshot hole on a required footing or at a reachable
        // frontier can ask the host for data. Snapshot boundaries are local
        // search limits and must never be submitted as network dependencies.
        internal Point? MissingStand(int x, int y)
        {
            if (Cell(x, y) == Unknown && Inside(x, y)) return new Point(x, y);
            return Fit(x, y - BodyRows, y - 1, true, int.MaxValue, out _, out var missing) ? null : missing;
        }

        internal bool Support(int x, int y) => (Cell(x, y) & (Solid | Platform)) != 0;
        internal bool Standable(int x, int y)
        {
            if (!Support(x, y)) return false;
            // The actor opens only at a supported threshold and requires
            // room for its whole body to stand just clear on the other side.
            // No door edge leads straight into a pit or under a low lintel.
            if (Cell(x, y - 1) == Door)
            {
                int span = (BodyWidth + 15) / 16;
                for (int side = -1; side <= 1; side += 2)
                {
                    if (!Support(x + side, y)) return false;
                    Point? missing = null;
                    for (int offset = 1; offset <= span; offset++)
                        if (!ClearColumn(x + side * offset, y - BodyRows, y - 1, false, int.MaxValue, ref missing)) return false;
                }
            }
            return Fit(x, y - BodyRows, y - 1, true, int.MaxValue, out _, out _);
        }

        // A column names a range of possible foot centres, not a 16px-wide
        // body and not three mandatory columns. Intersect the clear span for
        // the entire sweep. A 20px body can shift 2px away from a wall, but
        // cannot change sides halfway down a one-tile shaft.
        private bool Fit(int x, int top, int bottom, bool walking, int fallingFrom,
            out float center, out Point? missing, bool centerOpening = false)
        {
            float left = x * 16, right = left + 16, half = BodyWidth * .5f;
            center = left + 8;
            missing = null;
            if (right <= minCenter || left > maxCenter) return false;
            if (!ClearColumn(x, top, bottom, walking, fallingFrom, ref missing)) return false;
            if (BodyWidth <= 16)
            {
                center = MathHelper.Clamp(center, minCenter, maxCenter);
                return true;
            }
            for (int col = x - 1; (col + 1) * 16 > left - half; col--)
                if (!ClearColumn(col, top, bottom, walking, fallingFrom, ref missing))
                {
                    left = (col + 1) * 16 + half;
                    break;
                }
            for (int col = x + 1; col * 16 < right + half; col++)
                if (!ClearColumn(col, top, bottom, walking, fallingFrom, ref missing))
                {
                    right = col * 16 - half;
                    break;
                }
            left = Math.Max(left, minCenter);
            right = Math.Min(right, maxCenter);
            if (left > right) return false;
            // 穿平台或走下边缘都要整只脚离开实体。瞄准刚好贴边的位置，
            // 步行预演即使只停偏不足一像素也会被托住。用本列共同可行区间
            // 的中点给两边留余量。宽阔平台仍取格心，不放宽任何碰撞条件。
            center = centerOpening ? (left + right) * .5f : MathHelper.Clamp(center, left, right);
            return true;
        }

        private bool ClearColumn(int x, int top, int bottom, bool walking, int fallingFrom, ref Point? missing)
        {
            for (int y = top; y <= bottom; y++)
            {
                byte cell = Cell(x, y);
                if (cell == Unknown && Inside(x, y)) missing = new Point(x, y);
                if ((cell & Restricted) != 0 || cell == Solid || cell == Unknown || cell == Door && !walking ||
                    cell == Platform && y >= fallingFrom) return false;
            }
            return true;
        }

        // A closed door is a possible walking edge only. Neither a jump
        // across the room nor a vertical fall can spend an unopened door.
        internal bool Corridor(int x0, int x1, int top, int bottom, bool walking = false)
        {
            if (!Fit(x0, top, bottom, walking, int.MaxValue, out _, out _)) return false;
            if (x0 == x1) return true;
            if (!Fit(x1, top, bottom, walking, int.MaxValue, out _, out _)) return false;
            Point? missing = null;
            for (int x = Math.Min(x0, x1) + 1; x < Math.Max(x0, x1); x++)
                if (!ClearColumn(x, top, bottom, walking, int.MaxValue, ref missing)) return false;
            return true;
        }

        // Only a real Down through a platform ignores that first row.
        // A plain edge drop must clear even a neighbouring platform lip.
        internal bool CanDescend(int x, int from, int landing, bool throughPlatform) =>
            Fit(x, from - BodyRows, landing - 1, false, throughPlatform ? from + 1 : from, out _, out _);

        // Give scoring and presentation the same usable centre as the
        // worker. An edge drop uses the landing column from the very lip.
        internal Vector2 FootPoint(int x, int y, int from, int to, bool walking, int fallingFrom, bool lifting = false)
        {
            Fit(x, from - BodyRows, to - 1, walking, fallingFrom, out float center, out _, centerOpening: fallingFrom != int.MaxValue);
            if (lifting && center != x * 16 + 8)
                center = x * 16 + 8 + Math.Sign(center - (x * 16 + 8)) * 8;
            return new Vector2(center, (inverted ? WorldHeight - y : y) * 16);
        }

        // 从 y 行往下第一个能托住身体的行；没有返回 -1。
        internal int FirstSupportBelow(int x, int y)
        {
            for (int row = y; row <= Top + Height - 1; row++)
            {
                if (Cell(x, row) == Unknown) break;
                if (Support(x, row)) return row;
            }
            return -1;
        }

        internal bool Inside(int x, int y) => x >= Left && y >= Top && x < Left + Width && y < Top + Height;

        internal bool InWorld(int x, int y) => x >= 0 && y >= 0 && x < WorldWidth && y < WorldHeight;

        // 起点：身体多半正站在格子上；空中时取脚下第一个能站的位置。
        internal bool TryStart(out Point start)
        {
            if (Standable(StartX, StartY)) { start = new Point(StartX, StartY); return true; }
            // At an edge the centre may already be over the hole while a
            // foot is supported. Do not move the search origin to a distant
            // floor underneath a slit the actual body cannot enter.
            int left = (int)Math.Floor((startCenter - BodyWidth * .5f) / 16f);
            int right = (int)Math.Floor((startCenter + BodyWidth * .5f - .01f) / 16f);
            for (int x = left; x <= right; x++)
                if (Standable(x, StartY)) { start = new Point(x, StartY); return true; }
            if (Cell(StartX, StartY) == Air)
            {
                int landing = FirstSupportBelow(StartX, StartY + 1);
                if (landing > 0 && landing - StartY <= MaxDropRows && Standable(StartX, landing) &&
                    CanDescend(StartX, StartY, landing, false))
                {
                    start = new Point(StartX, landing);
                    return true;
                }
            }
            start = default;
            return false;
        }

        // 目标：主人脚下的格子，旁边两格内有能站的位置就算。
        internal bool TryGoal(out Point goal)
        {
            goal = default;
            if (!Inside(GoalX, GoalY)) return false;
            int best = int.MaxValue;
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x = GoalX + dx, y = GoalY + dy;
                    if (!Standable(x, y)) continue;
                    int distance = dx * dx + dy * dy;
                    if (distance >= best) continue;
                    best = distance;
                    goal = new Point(x, y);
                }
            return best != int.MaxValue;
        }
    }
}
