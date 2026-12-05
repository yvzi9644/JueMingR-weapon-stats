using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private const string MineAreaArgumentsShape = ",\"oneOf\":[" +
            "{\"required\":[\"amount\"],\"not\":{\"required\":[\"extent\"]}}," +
            "{\"required\":[\"extent\"],\"properties\":{\"mode\":{\"enum\":[\"break\"]}},\"not\":{\"required\":[\"amount\"]}}]";

        private static bool MiningProductMatches(int tileType,int product) =>
            ContentSamples.ItemsByType.TryGetValue(product,out var item) && item.createTile==tileType;

        private sealed class TaskMineArea
        {
            internal TaskExecution Travel;
            internal Point Center;
            internal int Scan, Broken, Obtained;
            internal bool Located, Unknown, MissingTool;
            internal WorldUse Work;
            internal CompanionTaskOutcome Result;
            internal int ScanFound, Expected, EmptySweeps;
            internal uint RecheckAt;
            internal HashSet<Point> Targets;
            internal HashSet<int> FallingSlush;
            internal HashSet<Point> ReleasedSlush;
            internal Dictionary<int, GuestSlushFall> GuestSlush;
            internal bool FeetOnly;
            internal int Radius;

            internal bool Contains(Point point)
            {
                int x = point.X - Center.X, y = point.Y - Center.Y;
                return FeetOnly ? Math.Abs(x) <= 2 && y >= 0 && y < 4 : x * x + y * y <= Radius * Radius;
            }
        }

        private sealed class GuestSlushFall
        {
            internal Point Source;
            internal Point? Placed;
            internal Point? Leveled;
            internal uint PlacedAt;
            internal bool Competing;
        }

        private void RegisterMiningTaskOperation() => RegisterTravelTaskOperation("mine_area",
            "到当前世界的已记矿点或明确的近处位置，重新观察同种前景并依次原版采矿。collect 要求实际入包；break 只计真实破格。" +
            "amount 与 extent 二选一。范围内全挖填 extent=all、mode=break，脚下使用发话时站位；" +
            "effect_evidence、scope_evidence、material_evidence 引用玩家当前原话中的动作、范围和方块。",
            RunMineArea,CancelWorldUse,
            new TaskField("destination","string",true,1,20,"here","companion","selected","memory","reference","marker"),
            new TaskField("reference","string",false,1,120),new TaskField("tile_type","integer",true,0,TileID.Count-1),
            new TaskField("amount","integer",false,1,64),new TaskField("extent","string",false,3,3,"all"),
            new TaskField("mode","string",true,1,10,"break","collect"),
            new TaskField("product_type","integer",false,1,ItemID.Count-1),
            new TaskField("item_type","integer",false,1,ItemID.Count-1),new TaskField("radius","integer",false,1,12),
            new TaskField("effect_evidence","string",false,1,180),new TaskField("scope_evidence","string",false,1,120),
            new TaskField("material_evidence","string",false,1,120));

        private CompanionTaskOutcome RunMineArea(TaskExecution execution)
        {
            var actor=execution.Actor;
            int quota=execution.Number("amount"), tileType=execution.Number("tile_type"), radius=execution.Number("radius",8);
            bool collect=execution.Text("mode")=="collect";
            bool all=execution.Text("extent")=="all";
            bool fixedScope = !collect || execution.Anchor.CountedCollections?.Contains(
                ChatAuthority.CountedCollectionScope(tileType, execution.Arguments)) == true;
            bool feetOnly=all ? !execution.Arguments.ContainsKey("radius") :
                fixedScope && ChatAuthority.CountedMiningFootprint(execution.Arguments);
            if (all ? quota != 0 || collect || !execution.Anchor.WorkPoint.HasValue : quota == 0)
                return TaskOutcome("failed","需要明确选择挖掘数量，或确认一个局部范围内的同类方块全挖。");
            int product=execution.Number("product_type");
            if (collect && !MiningProductMatches(tileType,product)) return TaskOutcome("failed","需要与目标矿种匹配的原版产物类型。");
            if (!(execution.State is TaskMineArea work))
            {
                var bound=execution.Anchor;
                if (bound.WorkPoint is Point pointAtSend && bound.WorkOreType >= 0)
                {
                    // A live survey pins the exact native tile independently
                    // of the document queue. It cannot substitute another tile.
                    bool current = bound.WorkReference == null ?
                        tileType == bound.WorkOreType && SiteOreAt(pointAtSend) == tileType :
                        SharedWorldMemory?.SavedOreTargetCurrent(bound.WorkReference, pointAtSend, tileType) == true;
                    if (!current) return TaskOutcome("failed", bound.WorkReference == null ? "发话时确认的矿点已变化，这次没有开挖。" :
                        "发话时确认的已保存矿点已变化，请重新确认。");
                }
                execution.State=work=new TaskMineArea();
                if (all)
                {
                    work.Targets = new HashSet<Point>();
                    work.FeetOnly = feetOnly;
                    work.Radius = radius;
                    if (tileType == TileID.Slush)
                    {
                        work.ReleasedSlush = new HashSet<Point>();
                        work.FallingSlush = new HashSet<int>();
                        work.GuestSlush = new Dictionary<int, GuestSlushFall>();
                    }
                }
                if (execution.Text("destination")=="companion")
                {
                    work.Center=bound.WorkPoint ?? CompanionNativeContact.Feet(actor.Body).ToTileCoordinates();
                    work.Located=true;
                }
                else if (all && bound.WorkPoint is Point fixedPoint)
                {
                    work.Center=fixedPoint;
                    work.Located=true;
                }
                else work.Travel=new TaskExecution(null)
                {
                    Actor=actor,Job=execution.Job,Anchor=execution.Anchor,Arguments=execution.Arguments,StartedAt=execution.StartedAt
                };
            }
            if (!work.Located)
            {
                var journey=TravelTask(work.Travel,execution);
                if (journey.State!="succeeded") return journey;
                var location=(ArrivalSearch)work.Travel.State;
                // Normal travel still supplies a reachable stand. For a
                // counted break it must not move the authorized search area.
                work.Center=fixedScope && execution.Anchor.WorkPoint is Point authorized ?
                    authorized : new Point(location.X,location.Y);
                work.Located=true;
            }
            if (work.Result!=null)
            {
                var result=work.Result;
                work.Work=null; work.Result=null;
                if (result.State!="succeeded") return MineProgress(work,result.State=="unconfirmed" ? "unconfirmed" :
                    work.Broken>0 ? "partial" : "failed",result.Detail,collect);
            }
            if (!all && (work.Broken>=quota || collect && work.Obtained>=quota))
                return MineProgress(work,!collect || work.Obtained>=quota ? "succeeded" : "partial","本次原版采矿已结算。",collect);
            if (work.Work!=null) return AdvanceMineHand(execution,work,collect?product:0);
            if (all) return RunWholeMineArea(execution, work, tileType, radius, feetOnly);
            int span=feetOnly ? 5 : radius*2+1;
            int cells=feetOnly ? span*4 : span*span;
            int limit=Math.Min(cells,work.Scan+32);
            for (;work.Scan<limit;work.Scan++)
            {
                int dx=AlternatingOffset(work.Scan%span),dy=feetOnly ? work.Scan/span : AlternatingOffset(work.Scan/span);
                if (!feetOnly && dx*dx+dy*dy>radius*radius) continue;
                var point=new Point(work.Center.X+dx,work.Center.Y+dy);
                if (!WorldGen.InWorld(point.X,point.Y,5)) continue;
                if (!CompanionNativeContact.Loaded(point.X,point.Y)) { work.Unknown=true; continue; }
                var fact=new TileFact(Main.tile[point.X,point.Y]);
                if (!fact.Active || fact.Type!=tileType) continue;
                if (WorldToolSlot(actor,"mine",execution.Number("item_type"),fact,point)<0) { work.MissingTool=true; continue; }
                work.Scan++;
                work.Work=new WorldUse { Point=point,Before=fact,Operation="mine" };
                return AdvanceMineHand(execution,work,collect?product:0);
            }
            if (work.Scan<cells) return MineProgress(work,"running","正在重新观察矿点周围的实地。",collect);
            return MineProgress(work,work.Broken==0 ? "failed" : "partial",work.Unknown ? "还有未同步地形。" :
                work.MissingTool ? "剩余目标没有可用的原版镐或钻头。" : "已知范围内没有更多同类前景。",collect);
        }

        private CompanionTaskOutcome RunWholeMineArea(TaskExecution execution, TaskMineArea work, int type, int radius, bool feetOnly)
        {
            if (unchecked((int)(Main.GameUpdateCount - work.RecheckAt)) < 0)
                return MineProgress(work, "waiting", "正在核对原版落块和剩余图格。", false);
            int width = feetOnly ? 5 : radius * 2 + 1;
            int cells = feetOnly ? width * 4 : width * width;
            int bottom = feetOnly ? 0 : -radius;
            int centerX = feetOnly ? 2 : radius;
            int limit = Math.Min(cells, work.Scan + 32);
            bool measuring = work.EmptySweeps == 0;
            for (; work.Scan < limit; work.Scan++)
            {
                // Top-down mining minimizes releasing another permitted
                // block before its tool action. Both scans stay in the original scope.
                int dx = work.Scan % width - centerX;
                int dy = work.Scan / width + bottom;
                if (!feetOnly && dx * dx + dy * dy > radius * radius) continue;
                var point = new Point(work.Center.X + dx, work.Center.Y + dy);
                if (!WorldGen.InWorld(point.X, point.Y, 5)) continue;
                if (!CompanionNativeContact.Loaded(point.X, point.Y)) { work.Unknown = true; continue; }
                var tile = new TileFact(Main.tile[point.X, point.Y]);
                if (!tile.Active || tile.Type != type)
                {
                    if (!measuring) work.Targets.Remove(point);
                    continue;
                }
                work.ScanFound++;
                if (measuring) { work.Targets.Add(point); continue; }
                if (!work.Targets.Contains(point) || work.Broken >= work.Expected) continue;
                if (WorldToolSlot(execution.Actor, "mine", execution.Number("item_type"), tile, point) < 0)
                { work.MissingTool = true; continue; }
                work.Scan++;
                work.Work = new WorldUse { Point = point, Before = tile, Operation = "mine" };
                return AdvanceMineHand(execution, work, 0);
            }
            if (work.Scan < cells) return MineProgress(work, "running", "正在分批核对发话时指定的范围。", false);
            if (measuring)
            {
                if (work.Unknown) return MineProgress(work, "failed", "范围内有尚未同步的地形，无法确认全部目标。", false);
                if (feetOnly && work.Targets.Count > 1 && !OneFootprint(work.Targets))
                    return MineProgress(work, "failed", "发话时脚下有几堆分开的相同方块，请指定要挖的一片，或明确给出区域半径。", false);
                work.Expected = work.ScanFound;
            }
            else if (!work.Unknown && work.ScanFound == 0 && work.Broken == work.Expected)
                return MineProgress(work, "succeeded", "已复核原区域，授权范围内没有剩余同类方块。", false);
            else if (work.MissingTool || work.EmptySweeps >= 8)
            {
                string reason = work.Unknown ? "范围内仍有未同步的地形。" : work.MissingTool ?
                    "队友缺少能挖剩余方块的镐或钻头。" : "部分方块可能已经掉出授权范围或发生变化，无法确认全清。";
                return MineProgress(work, work.Broken == 0 ? "failed" : "partial", reason, false);
            }
            bool inFlight = work.FallingSlush?.Count > 0 || work.GuestSlush?.Count > 0;
            work.EmptySweeps++;
            work.Scan = work.ScanFound = 0;
            work.Unknown = work.MissingTool = false;
            work.RecheckAt = Main.GameUpdateCount + (inFlight ? 12u : 8u);
            return MineProgress(work, "running", "正在核对原版破格与尚未落定的方块。", false);
        }

        private static bool OneFootprint(HashSet<Point> cells)
        {
            var queue = new Queue<Point>();
            var remaining = new HashSet<Point>(cells);
            var first = remaining.First();
            remaining.Remove(first);
            queue.Enqueue(first);
            while (queue.Count != 0 && remaining.Count != 0)
            {
                var point = queue.Dequeue();
                foreach (var offset in new[] { new Point(-1, 0), new Point(1, 0), new Point(0, -1), new Point(0, 1) })
                {
                    var next = new Point(point.X + offset.X, point.Y + offset.Y);
                    if (remaining.Remove(next)) queue.Enqueue(next);
                }
            }
            return remaining.Count == 0;
        }

        internal void ObserveMineSlushBirth(Projectile projectile, EntitySource_TileBreak source)
        {
            // A native tile-break source supplies the exact departure cell.
            // Multiplayer projectile packets have no such local source.
            foreach (var actor in actors.Values)
            {
                if (!(actor.TaskWork?.Current?.State is TaskMineArea work) ||
                    work.FallingSlush == null || !work.Targets.Remove(source.TileCoords)) continue;
                work.FallingSlush.Add((int)projectile.key);
                if (work.Work?.Point == source.TileCoords) work.ReleasedSlush.Add(source.TileCoords);
            }
        }

        internal bool HasMineSlushInFlight(int key)
        {
            foreach (var actor in actors.Values)
                if (actor.TaskWork?.Current?.State is TaskMineArea work && work.FallingSlush?.Contains(key) == true) return true;
            return false;
        }

        internal void ObserveMineSlushLanding(int key, Point? placed)
        {
            foreach (var actor in actors.Values)
            {
                if (!(actor.TaskWork?.Current?.State is TaskMineArea work) || work.FallingSlush?.Remove(key) != true) continue;
                if (placed is Point point && work.Contains(point)) work.Targets.Add(point);
            }
        }

        internal void ObserveGuestMineSlushBirth(Projectile shot)
        {
            // NewProjectile sends the first server 27 before WorldGen
            // adjusts the shot to (centerY+2, velocityY=.5). Only the
            // actual birth can tie this key to a still-present source tile.
            var cell = shot.Center.ToTileCoordinates();
            bool nativeBirth = Math.Abs(shot.Center.X - (cell.X * 16 + 8)) < 1f &&
                Math.Abs(shot.Center.Y - (cell.Y * 16 + 8)) < 1f &&
                shot.velocity.X == 0f && shot.velocity.Y == 2.5f;
            foreach (var actor in actors.Values)
            {
                if (!(actor.TaskWork?.Current?.State is TaskMineArea work) || work.GuestSlush == null) continue;
                bool competing = false;
                foreach (var pending in work.GuestSlush.Values)
                {
                    if (pending.Source.X != cell.X) continue;
                    pending.Competing = true;
                    competing = true;
                }
                if (!nativeBirth || competing || !work.Targets.Contains(cell) ||
                    !CompanionNativeContact.Loaded(cell.X, cell.Y) || !Main.tile[cell.X, cell.Y].active() ||
                    Main.tile[cell.X, cell.Y].type != TileID.Slush ||
                    Main.projectile.Any(other => other?.active == true && (int)other.key != (int)shot.key &&
                        other.type == ProjectileID.SlushBall && other.Center.ToTileCoordinates().X == cell.X)) continue;
                work.GuestSlush[(int)shot.key] = new GuestSlushFall { Source = cell };
                if (work.Work?.Point == cell) work.ReleasedSlush.Add(cell);
            }
        }

        internal void ObserveGuestMineSlushPlacement(Point point)
        {
            if (!CompanionNativeContact.Loaded(point.X, point.Y) || !Main.tile[point.X, point.Y].active() ||
                Main.tile[point.X, point.Y].type != TileID.Slush) return;
            foreach (var actor in actors.Values)
            {
                if (!(actor.TaskWork?.Current?.State is TaskMineArea work) || work.GuestSlush == null || !work.Contains(point)) continue;
                foreach (var pending in work.GuestSlush.Values)
                {
                    var source = pending.Source;
                    if (pending.Competing || source.X != point.X || source.Y >= point.Y ||
                        !CompanionNativeContact.Loaded(source.X, source.Y) ||
                        Main.tile[source.X, source.Y].active() && Main.tile[source.X, source.Y].type == TileID.Slush) continue;
                    if (pending.Placed.HasValue) { pending.Competing = true; continue; }
                    pending.Placed = point;
                    pending.PlacedAt = Main.GameUpdateCount;
                }
            }
        }

        internal void ObserveGuestMineSlushLeveled(Point point)
        {
            if (!CompanionNativeContact.Loaded(point.X, point.Y) || Main.tile[point.X, point.Y].halfBrick()) return;
            foreach (var actor in actors.Values)
            {
                if (!(actor.TaskWork?.Current?.State is TaskMineArea work) || work.GuestSlush == null) continue;
                foreach (var pending in work.GuestSlush.Values)
                    if (!pending.Competing && pending.Source.X == point.X && pending.Source.Y < point.Y)
                        pending.Leveled = point;
            }
        }

        internal void ObserveGuestMineSlushEnd(Projectile shot, Vector2 serverPosition)
        {
            bool finite = !Single.IsNaN(serverPosition.X) && !Single.IsNaN(serverPosition.Y) &&
                !Single.IsInfinity(serverPosition.X) && !Single.IsInfinity(serverPosition.Y);
            foreach (var actor in actors.Values)
            {
                if (!(actor.TaskWork?.Current?.State is TaskMineArea work) || work.GuestSlush == null ||
                    !work.GuestSlush.TryGetValue((int)shot.key, out var pending)) continue;
                work.GuestSlush.Remove((int)shot.key);
                if (!finite || pending.Competing || !(pending.Placed is Point placed) || Main.GameUpdateCount - pending.PlacedAt > 2) continue;
                var impact = new Point((int)(serverPosition.X + shot.width / 2) / 16, (int)(serverPosition.Y + shot.height / 2) / 16);
                // Same primary stream: the original server sends the exact
                // tile placement immediately before retirement of this key.
                // Missing/ambiguous packets leave the original work unconfirmed.
                if (impact.X != placed.X || (impact.Y != placed.Y &&
                    (impact.Y != placed.Y + 1 || impact != pending.Leveled))) continue;
                work.Targets.Remove(pending.Source);
                work.Targets.Add(placed);
            }
        }

        private CompanionTaskOutcome AdvanceMineHand(TaskExecution execution,TaskMineArea work,int product)
        {
            var outcome=AdvanceWorldUse(execution,work.Work,execution.Number("item_type"),product);
            var hand=work.Work.Hand;
            if (work.Targets != null && hand == null && outcome.State == "failed" &&
                CompanionNativeContact.Loaded(work.Work.Point.X, work.Work.Point.Y))
            {
                var tile = Main.tile[work.Work.Point.X, work.Work.Point.Y];
                if (!tile.active() || tile.type != work.Work.Before.Type)
                {
                    work.Targets.Remove(work.Work.Point);
                    work.ReleasedSlush?.Remove(work.Work.Point);
                    work.Work = null;
                    return MineProgress(work, "running", "有目标离开了原图格，正在核查落点。", false);
                }
            }
            if (hand!=null && hand.Completed==null)
                hand.Completed=actual=>
                {
                    bool fell = work.ReleasedSlush?.Remove(hand.Point) == true;
                    if (!fell && hand.EffectConfirmed)
                    {
                        work.Broken++;
                        work.Targets?.Remove(hand.Point);
                    }
                    if (product > 0 && actual.State == "succeeded") work.Obtained += actual.Completed;
                    if (ReferenceEquals(execution.Job.Current, execution))
                    {
                        work.Result = fell ? TaskOutcome("succeeded", "目标移至落块位置。") : actual;
                        execution.Settle(MineProgress(work, "running", actual.Detail, product > 0));
                    }
                    else execution.Settle(MineProgress(work, actual.State, "收到原来这次作业的结果。", product > 0));
                };
            return MineProgress(work,outcome.State,outcome.Detail,product>0);
        }

        private static CompanionTaskOutcome MineProgress(TaskMineArea work,string state,string detail,bool collect) =>
            TaskOutcome(state,"已挖 " + work.Broken + " 格" + (collect ? "，实收 " + work.Obtained + " 件" : "") + "。" + detail,
                collect ? work.Obtained : work.Broken,(collect ? work.Obtained : work.Broken).ToString(CultureInfo.InvariantCulture));
    }
}
