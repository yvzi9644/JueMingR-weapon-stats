using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    internal enum CompanionRouteStatus
    {
        None,
        // 找到一条真正通向目标的路线。
        Reached,
        // 目标在区域内，但区域内确实无路可走。
        Exhausted,
        // 目标在区域内，但搜索撞到了区域边界：区域内的部分走完了，区域外还没看过。
        // 这不等于无路，所以不交路线，也不当作"确实走不通"。
        RegionLimited,
        // 只确认走到中间落脚点，剩下的行程仍待实际验证。
        Partial,
        // 身体脚下没有能站的位置（空中且下方无支撑）。
        NoStart,
        // 目标附近没有能站的位置。
        NoGoal,
    }

    // Edge metadata describes the coarse path. Only the live controller emits keys.
    internal enum CompanionRouteMove
    {
        Walk, Jump, EdgeDrop, PlatformDrop, PlatformRise,
        Recover, Approach, Rise, Receive, Grapple
    }

    internal sealed class CompanionRouteResult
    {
        internal int JobId;
        internal CompanionRouteStatus Status;
        // 要依次走到的落脚格；第一个是起点之后的那一格，最后一个通常就是目标格。
        internal Point[] Nodes;
        internal Vector2[] FootPoints;
        // Moves[i] 是走到 Nodes[i] 的那一步。
        internal CompanionRouteMove[] Moves;
        internal Point Goal;
        internal int StartX, StartY;
        internal Vector2 RequestGoal;
        internal Point? UnknownCell;
        internal int Expanded;
        internal int NextSide;
        internal long EntranceSequence;
    }

    // 长期路线层：在粗格子上找一条通向目标的落脚格序列，在后台线程里算。
    //
    // 分工：主线程抄一份有界快照（CompanionRouteGrid）交过来，这里只读快照、不碰任何原版状态；
    // 算完把结果放进已发布表，主线程按任务编号来取。路线只给方向——按哪几个键、跳多高、
    // 落点具体在哪一格，都由短期现选层按真实身体推演决定。
    //
    // 线程与收尾（性能治理规则第十二节）：
    //   创建：第一次 Submit 时创建一条后台线程（IsBackground），没有请求时阻塞在 Monitor.Wait 上。
    //   FIFO 只保留各导航器当前任务的快照，重置时按编号撤销，不保留 Player 或 Navigator 引用。
    //   已发布结果逐个淘汰。未取回、正在计算、已发布三种状态由同一把锁保护。
    //   主线程不等搜索。队列和发布只在短锁下操作，格子搜索在锁外。
    //   停止：功能关闭时没有 Submit，线程一直睡着；世界切换时旧任务编号不再被取用，
    //         残留结果按上限淘汰；进程退出时后台线程直接结束。
    //
    // 搜索只在一份快照上做，所以它永远只回答"按当时的地形和身体能力能不能走通"；
    // 走不通或走偏由导航器按实际进展判断后重新要路线。
    internal static class CompanionRoutePlanner
    {
        // 节点上限不小于区域格数（96×64），所以"预算用尽"不会先于"区域走完"发生：
        // 拿不到路线就等于区域内确实无路，不会出现"给一条其实不通的路线"。
        private const int MaxNodes = CompanionRouteGrid.MaxWidth * CompanionRouteGrid.MaxHeight;
        // The worker executes one search at a time. Keep its value-only
        // scratch private to that thread, including when isolated checks
        // run their own synchronous searches. Results never alias these arrays.
        [ThreadStatic] private static Scratch scratch;
        private sealed class Scratch
        {
            internal readonly int[] First = new int[MaxNodes], X = new int[MaxNodes],
                Y = new int[MaxNodes], Parent = new int[MaxNodes], Heap = new int[MaxNodes];
            internal readonly float[] Cost = new float[MaxNodes], Value = new float[MaxNodes];
            internal readonly CompanionRouteMove[] Move = new CompanionRouteMove[MaxNodes];
        }
        // One possible request per native player slot, including queued work.
        private const int MaxPublished = 256;
        private static readonly object gate = new object();
        private static readonly List<CompanionRouteResult> published = new List<CompanionRouteResult>();
        private static readonly List<CompanionRouteGrid> pending = new List<CompanionRouteGrid>();
        private static Thread worker;
        private static int computing = -1;
        private static bool cancelled;
        private static int lastSubmitted;
        private static bool captured;
        private static uint captureTick;

        // Main thread only. A successful request enters per-body cooldown. A peer
        // denied this tick retries on its next control frame without spending a replan.
        internal static bool TryReserveCapture(uint tick)
        {
            if (captured && captureTick == tick) return false;
            lock (gate)
            {
                if (pending.Count >= MaxPublished) return false;
            }
            captureTick = tick;
            captured = true;
            return true;
        }

#if DEBUG
        // 断言用：请求数与单次快照最大格数。只在调试构建里存在。
        private static int requests, worstCells;
        private static int capturedCells;
        internal static int CellsThisTick => captureTick == Terraria.Main.GameUpdateCount ? capturedCells : 0;
        // Local crossings share the full capture slot. Keep incremental reads
        // separate, including all bodies, without inventing a worker submission.
        private static uint localTick;
        private static int incrementalCells;
        internal static int RefreshCellsThisTick => localTick == Terraria.Main.GameUpdateCount ? incrementalCells : 0;
        internal static void RecordSurvey(int count, bool full)
        {
            if (full)
            {
                capturedCells = count;
                worstCells = Math.Max(worstCells, count);
                return;
            }
            if (localTick != Terraria.Main.GameUpdateCount) incrementalCells = 0;
            localTick = Terraria.Main.GameUpdateCount;
            incrementalCells += count;
        }
        internal static int Requests => requests;
        internal static int WorstCells => worstCells;
#endif

        // 后台是否还在忙（待办或正在算）：只给测试与诊断看，主线程从不等待它。
        internal static bool Busy
        {
            get { lock (gate) return pending.Count != 0 || computing >= 0; }
        }

        // 主线程：提交一次请求，返回任务编号。快照由调用方在游戏线程抄好。
        internal static int Submit(CompanionRouteGrid grid)
        {
            lock (gate)
            {
                if (worker == null)
                {
                    worker = new Thread(Work) { IsBackground = true, Name = "JueMingR.CompanionRoute" };
                    worker.Start();
                }
                grid.JobId = ++lastSubmitted;
                pending.Add(grid);
#if DEBUG
                capturedCells = grid.Cells.Length;
                requests++;
                if (grid.Cells.Length > worstCells) worstCells = grid.Cells.Length;
#endif
                Monitor.Pulse(gate);
                return grid.JobId;
            }
        }

        // 主线程：取自己的结果。还没有结果返回 false。
        internal static bool TryTake(int jobId, out CompanionRouteResult result)
        {
            result = null;
            if (jobId < 0) return false;
            lock (gate)
            {
                for (int i = 0; i < published.Count; i++)
                {
                    if (published[i].JobId != jobId) continue;
                    result = published[i];
                    published.RemoveAt(i);
                    return true;
                }
                return false;
            }
        }

        // A faster peer may publish between TryTake and this check. Its serial
        // number says nothing about whether this job is still live.
        internal static bool Superseded(int jobId)
        {
            lock (gate)
            {
                if (computing == jobId && !cancelled) return false;
                foreach (var job in pending) if (job.JobId == jobId) return false;
                foreach (var result in published) if (result.JobId == jobId) return false;
                return true;
            }
        }

        internal static void Cancel(int jobId)
        {
            if (jobId < 0) return;
            lock (gate)
            {
                if (computing == jobId) cancelled = true;
                for (int i = pending.Count - 1; i >= 0; i--)
                    if (pending[i].JobId == jobId) pending.RemoveAt(i);
                for (int i = published.Count - 1; i >= 0; i--)
                    if (published[i].JobId == jobId) published.RemoveAt(i);
            }
        }

        private static void Work()
        {
            while (true)
            {
                CompanionRouteGrid job;
                lock (gate)
                {
                    while (pending.Count == 0) Monitor.Wait(gate);
                    job = pending[0];
                    pending.RemoveAt(0);
                    computing = job.JobId;
                    cancelled = false;
                }
                CompanionRouteResult result;
                try
                {
                    result = Search(job);
                }
                catch
                {
                    // 搜索只读快照，出错只影响这一次请求：按"没有结果"交回，导航器退回本能层。
                    result = new CompanionRouteResult { JobId = job.JobId, Status = CompanionRouteStatus.None };
                }
                lock (gate)
                {
                    computing = -1;
                    if (cancelled) continue;
                    if (published.Count >= MaxPublished) published.RemoveAt(0);
                    published.Add(result);
                }
            }
        }

        private static CompanionRouteResult Search(CompanionRouteGrid grid)
        {
            var result = SearchAlongGravity(grid);
            if (!grid.Inverted) return result;
            // The worker's support cells are internal. Consumers and missing
            // section requests use real world tiles.
            result.StartY = grid.WorldCell(new Point(result.StartX, result.StartY)).Y;
            result.Goal = grid.WorldCell(result.Goal);
            if (result.UnknownCell.HasValue) result.UnknownCell = grid.WorldCell(result.UnknownCell.Value);
            if (result.Nodes != null)
                for (int i = 0; i < result.Nodes.Length; i++) result.Nodes[i] = grid.WorldCell(result.Nodes[i]);
            return result;
        }

        // 直落要求脚下有底。若下层工位在井道侧壁，只把已经走通的近沿
        // 交给现选层。这里不签发下落，横移能否接住仍要从实际身体预演。
        // 只读目标前一个身体宽度外的一列，最多 MaxDropRows 行。只查一次
        // 净空，最低已达台也被堵时，更高处经过的同一段同样过不去。
        private static int ShaftLip(CompanionRouteGrid grid, int[] first, Point start, Point goal)
        {
            int toward = Math.Sign(goal.X - start.X);
            int lip = goal.X - toward * ((grid.BodyWidth + 15) / 16 + 1);
            if ((lip - start.X) * toward <= 0) return -1;
            int stop = Math.Max(grid.Top + grid.BodyRows, goal.Y - grid.MaxDropRows);
            for (int top = goal.Y - grid.BodyRows; top >= stop; top--)
            {
                int node = first[(top - grid.Top) * grid.Width + lip - grid.Left];
                if (node <= 0) continue;
                for (int x = lip + toward; x != goal.X; x += toward)
                    if (!grid.CanDescend(x, top, goal.Y, false)) return -1;
                return grid.Corridor(lip + toward, goal.X, goal.Y - grid.BodyRows, goal.Y - 1) ? node : -1;
            }
            return -1;
        }

        private static CompanionRouteResult SearchAlongGravity(CompanionRouteGrid grid)
        {
            var result = new CompanionRouteResult
            {
                JobId = grid.JobId,
                StartX = grid.StartX,
                StartY = grid.StartY,
                RequestGoal = grid.RequestGoal,
            };
            var missingStart = grid.MissingStand(grid.StartX, grid.StartY);
            if (missingStart.HasValue || !grid.TryStart(out Point start))
            {
                result.UnknownCell = missingStart;
                result.Status = CompanionRouteStatus.NoStart;
                return result;
            }
            result.StartX = start.X;
            result.StartY = start.Y;
            // A forbidden target can only offer direction. Use the nearest
            // reachable frontier, never a successful task arrival inside it.
            Point goal = default;
            bool goalInRegion = !grid.RestrictedGoal && grid.TryGoal(out goal);
            var missingGoal = !grid.RestrictedGoal && grid.Inside(grid.GoalX, grid.GoalY) ? grid.MissingStand(grid.GoalX, grid.GoalY) : null;
            bool noGoal = !grid.RestrictedGoal && !goalInRegion && grid.Inside(grid.GoalX, grid.GoalY);
            if (missingGoal.HasValue || noGoal && grid.Entrances == null)
            {
                result.UnknownCell = missingGoal;
                result.Status = CompanionRouteStatus.NoGoal;
                return result;
            }
            if (goalInRegion && goal == start)
            {
                result.Status = CompanionRouteStatus.Reached;
                result.Goal = goal;
                result.Nodes = Array.Empty<Point>();
                result.Moves = Array.Empty<CompanionRouteMove>();
                return result;
            }

            int rows = grid.BodyRows;
            int capacity = grid.Width * grid.Height;
            // Only First is read before insertion. The heap and node count
            // start at zero, and Add overwrites every field before publishing.
            var work = scratch ?? (scratch = new Scratch());
            var first = work.First;
            for (int i = 0; i < capacity; i++) first[i] = -1;
            var nodeX = work.X;
            var nodeY = work.Y;
            var parent = work.Parent;
            var cost = work.Cost;
            var value = work.Value;
            var nodeMove = work.Move;
            var heap = work.Heap;
            int heapCount = 0, count = 0;

            // An observed input failure belongs to that local attempt.
            // A worker edge can be taken by different actions. Only the
            // captured geometry and capabilities can rule out a connection.
            int goalX = grid.GoalX, goalY = grid.GoalY;
            Func<int, int, float> heuristic = (x, y) => Math.Abs(x - goalX) + Math.Abs(y - goalY);

            // 搜索撞到区域边界就不算"无路"：区域外还有没看过的地形。
            bool truncated = false;
            Point? frontier = null;
            float nearest = heuristic(start.X, start.Y);
            bool Outside(int x, int y)
            {
                if (grid.Inside(x, y)) return false;
                if (grid.InWorld(x, y)) truncated = true;
                return true;
            }

            void Add(int from, int x, int y, float step, CompanionRouteMove move)
            {
                if (count >= MaxNodes) return;
                int cell = (y - grid.Top) * grid.Width + (x - grid.Left);
                if (first[cell] >= 0) return;
                nodeX[count] = x;
                nodeY[count] = y;
                parent[count] = from;
                cost[count] = step;
                value[count] = step + heuristic(x, y);
                nodeMove[count] = move;
                first[cell] = count;
                int index = heapCount++;
                while (index > 0)
                {
                    int up = (index - 1) / 2;
                    if (value[heap[up]] <= value[count]) break;
                    heap[index] = heap[up];
                    index = up;
                }
                heap[index] = count;
                count++;
            }

            int Pop()
            {
                int top = heap[0];
                int last = heap[--heapCount];
                int index = 0;
                while (true)
                {
                    int child = index * 2 + 1;
                    if (child >= heapCount) break;
                    if (child + 1 < heapCount && value[heap[child + 1]] < value[heap[child]]) child++;
                    if (value[heap[child]] >= value[last]) break;
                    heap[index] = heap[child];
                    index = child;
                }
                heap[index] = last;
                return top;
            }

            nodeX[0] = start.X;
            nodeY[0] = start.Y;
            nodeMove[0] = CompanionRouteMove.Walk;
            parent[0] = -1;
            cost[0] = 0f;
            value[0] = heuristic(start.X, start.Y);
            first[(start.Y - grid.Top) * grid.Width + (start.X - grid.Left)] = 0;
            heap[heapCount++] = 0;
            count = 1;

            int best = 0;
            int sides = 0;
            int supportedExit = -1;
            float bestValue = value[0];
            bool reached = false;
            while (heapCount > 0)
            {
                int current = Pop();
                int x = nodeX[current], y = nodeY[current];
                if (x <= grid.Left + 1 && grid.Left > 0) sides |= CompanionRouteGrid.West;
                if (x >= grid.Left + grid.Width - 2 && grid.Left + grid.Width < grid.WorldWidth) sides |= CompanionRouteGrid.East;
                if (goalInRegion && x == goal.X && y == goal.Y) { best = current; reached = true; break; }
                if (value[current] - cost[current] < bestValue)
                {
                    bestValue = value[current] - cost[current];
                    best = current;
                }
                float g = cost[current];
                // A genuine full jump clears a six-tile platform by only a
                // few pixels. No horizontal clearance margin is needed when
                // the whole vertical column is open and launch can settle.
                int above = y - grid.VerticalRows;
                if (grid.VerticalRows > grid.MaxRiseRows && grid.Cell(x, above) == CompanionRouteGrid.Platform &&
                    grid.Standable(x, above) && grid.Corridor(x, x, above - rows, y - 1))
                    Add(current, x, above, g + 2 + grid.VerticalRows, CompanionRouteMove.Jump);
                // Stop at the first deck, which also limits the hook ray.
                // The actor rechecks the live source, clearance and mount
                // fit at the entrance. Never assume a future jump refresh.
                // A two-tile slot can have two graph columns for the same
                // launch centre. Skip both, retaining every other entrance.
                int liftRows = Math.Max(grid.HookRows, grid.WingRows);
                if ((grid.CanHover || liftRows > grid.VerticalRows) &&
                    !(grid.BlockedLaunch is Vector2 wet && Math.Abs(wet.X - (x * 16 + 8)) <= 8f &&
                      Math.Abs(wet.Y - y * 16) <= 2f))
                {
                    int limit = grid.CanHover ? grid.Top + rows : Math.Max(grid.Top + rows, y - liftRows);
                    int target = y - 1;
                    for (; target >= limit; target--)
                    {
                        byte cell = grid.Cell(x, target);
                        if (cell == CompanionRouteGrid.Air) continue;
                        if (cell == CompanionRouteGrid.Platform && target < above && grid.Standable(x, target) &&
                            grid.PlatformLane(x, target, y))
                            Add(current, x, target, g + 12 + y - target, CompanionRouteMove.PlatformRise);
                        break;
                    }
                    // Open sky over arbitrary ground is not evidence of a
                    // route. Only a reached rise with an uninterrupted,
                    // body-wide continuation beyond the usable top row can
                    // request another snapshot. Never steer into that gap.
                    if (target < grid.Top + rows && current > 0 && nodeMove[current] == CompanionRouteMove.PlatformRise &&
                        (sides & CompanionRouteGrid.Above) == 0 && grid.CanExtendAbove &&
                        (grid.CanHover || liftRows >= y - target) && grid.Corridor(x, x, grid.Top, y - 1))
                        sides |= CompanionRouteGrid.Above;
                }
                // Keep ordinary complete routes first. On failure, a nearby
                // supported launch point is a partial route, not a receipt
                // for a flight that hasn't happened yet.
                if (grid.AllowWingExit && supportedExit < 0 && goalInRegion && current > 0 &&
                    y - goal.Y > grid.MaxRiseRows && Math.Abs(x - goal.X) <= grid.ReachColumns &&
                    grid.Corridor(x, x, goal.Y - rows, y - 1) &&
                    grid.Corridor(x, goal.X, goal.Y - rows, goal.Y - 1))
                    supportedExit = current;
                for (int direction = -1; direction <= 1; direction += 2)
                {
                    int nx = x + direction;
                    // A reachable edge toward the destination is a candidate
                    // dependency only if the rest of the known graph fails.
                    if (grid.MissingStand(nx, y) is Point missing && heuristic(nx, y) < nearest)
                    {
                        frontier = missing;
                        nearest = heuristic(nx, y);
                    }
                    // 走：相邻列，同层或上下各一格台阶。
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy;
                        if (Outside(nx, ny)) continue;
                        if (!grid.Standable(nx, ny)) continue;
                        int high = Math.Min(y, ny);
                        // 原版 StepUp 在横移前直接抬高，允许跨过背后顶角。
                        // 下阶相反，必须先让整只脚走出高层支撑。低侧这一列
                        // 从高处头顶到低处脚底都得有同一个能放下身体的位置。
                        if (dy > 0)
                        {
                            if (!grid.Corridor(nx, nx, high - rows, ny - 1, walking: true)) continue;
                        }
                        else if (!grid.Corridor(x, nx, high - rows, high - 1, walking: true)) continue;
                        Add(current, nx, ny, g + 1 + Math.Abs(dy), CompanionRouteMove.Walk);
                    }
                    // 跳：同层或向上最多 MaxRiseRows 格，横向最多 ReachColumns 列。
                    // 先在原列起跳，再横向落到目标格上方；平台从下方穿过不挡。
                    // 从起跳列到最高一行要有同一个能容纳全身的水平位置。
                    for (int rise = 0; rise <= grid.MaxRiseRows; rise++)
                    {
                        if (Outside(x, y - rise - rows)) break;
                        if (!grid.Corridor(x, x, y - rise - rows, y - 1)) break;
                        int ny = y - rise;
                        // Through a platform, rise before turning. A single
                        // diagonal would project a walk below the ceiling
                        // onto the upper return corridor without ever rising.
                        if (rise > 1 && grid.Cell(x, ny) == CompanionRouteGrid.Platform)
                        {
                            if (direction < 0 && grid.Standable(x, ny) && grid.PlatformLane(x, ny, y))
                                Add(current, x, ny, g + 2 + rise, CompanionRouteMove.Jump);
                            continue;
                        }
                        for (int reach = 0; reach <= grid.ReachColumns; reach++)
                        {
                            if (reach == 0 && rise == 0) continue;
                            int tx = x + direction * reach;
                            if (Outside(tx, ny)) continue;
                            if (!grid.Standable(tx, ny)) continue;
                            if (!grid.Corridor(x, tx, ny - rows, ny - 1)) continue;
                            Add(current, tx, ny, g + 2 + rise + reach, CompanionRouteMove.Jump);
                        }
                    }
                    // 走出边缘：目标列脚下没有支撑时，沿这一列落到第一个支撑。
                    if (Outside(nx, y)) continue;
                    if (grid.Cell(nx, y) == CompanionRouteGrid.Air)
                    {
                        int landing = grid.FirstSupportBelow(nx, y + 1);
                        // 扫到区域底还没找到支撑：区域下面可能还有地面，不能当无路。
                        if (landing < 0 && grid.Top + grid.Height < grid.WorldHeight) truncated = true;
                        if (landing > 0 && landing - y <= grid.MaxDropRows && grid.Standable(nx, landing) &&
                            grid.CanDescend(nx, y, landing, false))
                            Add(current, nx, landing, g + 2 + (landing - y), CompanionRouteMove.EdgeDrop);
                    }
                }
                // 平台入口只要实际宽度足够即可，贴墙的两格平台也能下穿。
                if (grid.CanDropThrough && grid.Cell(x, y) == CompanionRouteGrid.Platform)
                {
                    int landing = grid.FirstSupportBelow(x, y + 1);
                    if (landing < 0 && grid.Top + grid.Height < grid.WorldHeight) truncated = true;
                    if (landing > 0 && landing - y <= grid.MaxDropRows && grid.Standable(x, landing) &&
                        grid.CanDescend(x, y, landing, true))
                        Add(current, x, landing, g + 2 + (landing - y), CompanionRouteMove.PlatformDrop);
                }
            }

            result.Expanded = count;
            // A missed entrance beyond either end can require travelling
            // away from the goal. Never steer toward a speculative border.
            // Keep the existing horizontal exits first. NextSide names
            // one capture, never the union of several eligible sides.
            if (!reached && supportedExit < 0 && goalInRegion && !frontier.HasValue)
            {
                sides &= ~grid.TriedSides;
                int preferred = goal.X >= start.X ? CompanionRouteGrid.East : CompanionRouteGrid.West;
                int lateral = sides & (CompanionRouteGrid.East | CompanionRouteGrid.West);
                result.NextSide = (lateral & preferred) != 0 ? preferred : lateral != 0 ? lateral : sides & CompanionRouteGrid.Above;
            }
            // Do not replace a successful detour, a useful region prefix or
            // an unloaded section with history. Select only among nodes this
            // body actually reached, never a new search or an owner teleport.
            if (!reached && supportedExit < 0 && (goalInRegion || noGoal || best == 0) && !frontier.HasValue && grid.Entrances != null)
            {
                foreach (var entrance in grid.Entrances)
                {
                    int candidate = first[(entrance.Cell.Y - grid.Top) * grid.Width + entrance.Cell.X - grid.Left];
                    if (candidate <= 0) continue;
                    best = candidate;
                    result.EntranceSequence = entrance.Sequence;
                    break;
                }
            }
            if (!reached && supportedExit < 0 && goalInRegion && !frontier.HasValue &&
                result.EntranceSequence == 0 && result.NextSide == 0 && goal.Y > start.Y &&
                goal.X == grid.GoalX && goal.Y == grid.GoalY)
                supportedExit = ShaftLip(grid, first, start, goal);
            if (!reached && supportedExit >= 0) best = supportedExit;
            if (noGoal && result.EntranceSequence == 0)
            {
                result.Status = CompanionRouteStatus.NoGoal;
                result.UnknownCell = frontier;
                return result;
            }
            result.Goal = goalInRegion ? goal : new Point(nodeX[best], nodeY[best]);
            result.Status = result.EntranceSequence != 0 || !reached && supportedExit >= 0 ? CompanionRouteStatus.Partial :
                reached ? CompanionRouteStatus.Reached
                : goalInRegion ? (truncated ? CompanionRouteStatus.RegionLimited : CompanionRouteStatus.Exhausted)
                : CompanionRouteStatus.Partial;
            if (!reached && supportedExit < 0 && (goalInRegion || best == 0)) result.UnknownCell = frontier;
            if (!reached && best == 0)
            {
                // 连一步进展都没有：不交路线。
                if (!goalInRegion) result.Status = CompanionRouteStatus.RegionLimited;
                result.Nodes = Array.Empty<Point>();
                result.Moves = Array.Empty<CompanionRouteMove>();
                return result;
            }
            var path = new List<Point>();
            var moves = new List<CompanionRouteMove>();
            var feet = new List<Vector2>();
            int next = -1;
            for (int index = best; index >= 0; index = parent[index])
            {
                var at = new Point(nodeX[index], nodeY[index]);
                var move = nodeMove[index];
                bool fall = move == CompanionRouteMove.EdgeDrop || move == CompanionRouteMove.PlatformDrop;
                bool descending = fall || index > 0 && move == CompanionRouteMove.Walk && nodeY[parent[index]] < at.Y;
                int top = descending ? nodeY[parent[index]] : at.Y;
                int fallingFrom = !fall ? int.MaxValue : move == CompanionRouteMove.PlatformDrop ? top + 1 : top;
                bool lifting = move == CompanionRouteMove.PlatformRise;
                var landing = grid.FootPoint(at.X, at.Y, top, lifting ? nodeY[parent[index]] : at.Y,
                    move == CompanionRouteMove.Walk, fallingFrom, lifting);
                var takeoff = landing;
                if (next >= 0 && nodeMove[next] == CompanionRouteMove.PlatformDrop)
                    takeoff.X = feet[feet.Count - 1].X;
                if (next >= 0 && (nodeMove[next] == CompanionRouteMove.Jump || nodeMove[next] == CompanionRouteMove.PlatformRise))
                    takeoff = grid.FootPoint(at.X, at.Y, nodeY[next], at.Y, false, int.MaxValue,
                        nodeMove[next] == CompanionRouteMove.PlatformRise);

                // The next takeoff can use a different offset on the same
                // footing. Keep the fall aligned all the way down and put
                // that small adjustment after landing, never inside the shaft.
                if ((descending || lifting) && landing != takeoff)
                {
                    path.Add(at);
                    moves.Add(CompanionRouteMove.Walk);
                    feet.Add(takeoff);
                }
                if (index > 0)
                {
                    path.Add(at);
                    moves.Add(move);
                }
                feet.Add(descending || lifting ? landing : takeoff);
                next = index;
            }
            path.Reverse();
            moves.Reverse();
            feet.Reverse();
            result.Nodes = path.ToArray();
            result.Moves = moves.ToArray();
            result.FootPoints = feet.ToArray();
            return result;
        }
    }
}
