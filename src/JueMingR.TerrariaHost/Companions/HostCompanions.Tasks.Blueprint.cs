using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using Projection = JueMingR.TerrariaHost.Blueprint.BlueprintProjectionPlacement;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal Func<HostBlueprint> TaskBlueprint = () => null;

        private sealed class BlueprintWork
        {
            internal ConstructionOrder Order;
            internal Projection Projection;
            internal BlueprintProjectionView View;
            internal int X, Y, Index, Moves, ShapePulses, MaterialType, PageX, PageY;
            internal CaptureCell[] Cells;
            internal IReadOnlyList<CaptureCell> Members;
            internal IReadOnlyList<CaptureObject> Objects;
            internal readonly HashSet<int> MatchedObjects = new HashSet<int>();
            internal WorldUse Work;
            internal Point? Awaiting;
            internal CompanionTaskOutcome Result;
            internal bool PendingHandReleased, HasUnconfirmedWork;
            internal HostBlueprint Owner;
            internal HostBlueprint.TaskProjectionRead Read;
            internal uint? VerifyingSince;
        }

        private void RegisterBlueprintTaskOperations()
        {
            RegisterTaskObservation("observe_blueprints","List confirmed placements and their stable blueprint references in this world.",
                ObserveTaskBlueprints);
            RegisterTaskOperation("build_projection",
                "Build the selected confirmed blueprint projection using this companion's actual supplies and native tile actions.",
                BuildTaskProjection,CancelBlueprintWork,new TaskField("reference","string",true,1,80));
        }

        private static string ProjectionReference(Projection projection) => "blueprint:" + projection.Identity.AssetId.ToString("N") +
            ":" + projection.Identity.ProjectionGeneration;

        private CompanionTaskOutcome ObserveTaskBlueprints(TaskExecution execution)
        {
            var blueprint = TaskBlueprint();
            if (blueprint == null || !blueprint.ControlsEnabled) return TaskOutcome("waiting","当前世界的蓝图资料尚未就绪。");
            var rows = blueprint.ProjectionScene.Where(item => item.Positioned && item.Identity != null).Take(16).ToArray();
            return TaskOutcome("succeeded",rows.Length == 0 ? "当前世界没有已确认摆放的蓝图。" :
                String.Join("；",rows.Select(item => item.Name + " → " + ProjectionReference(item))),rows.Length,
                rows.Length == 1 ? ProjectionReference(rows[0]) : null);
        }

        private CompanionTaskOutcome BuildTaskProjection(TaskExecution execution)
        {
            var actor = execution.Actor;
            var source = TaskBlueprint();
            if (source == null || !source.ControlsEnabled) return TaskOutcome("waiting","当前世界的蓝图资料尚未就绪。");
            if (!(execution.State is BlueprintWork state))
            {
                var projection = source.ProjectionScene.FirstOrDefault(item => item.Positioned &&
                    ProjectionReference(item) == execution.Text("reference"));
                if (projection == null) return TaskOutcome("failed","未找到对应的已确认摆放蓝图。");
                if (!projection.Opened || projection.Summary == null) return TaskOutcome("waiting","当前世界的蓝图资料尚未就绪。");
                // The opened source version and running assembly are fixed for
                // this projection. Reject before requesting a page or staging
                // a hand, not after material has been spent awaiting Match.
                if (!source.TaskProjectionVersionCompatible(projection))
                    return TaskOutcome("failed","无法核对当前蓝图区块的实际形态。",reason:"blueprint-version-mismatch");
                state = new BlueprintWork
                {
                    Projection = projection, View = projection.View, X = projection.OriginX, Y = projection.OriginY,
                    Owner = source, PageY = (projection.View.Height-1)/64*64
                };
                execution.State = state;
            }
            // World completion and this hand's result are different facts.
            // Even a real later completion by another player cannot turn an
            // unconfirmed/failed attempt into the companion's success.
            if (state.Result != null)
            {
                var result = state.Result;
                state.Result = null;
                state.Work = null;
                if (result.State != "succeeded") return TaskOutcome(result.State == "unconfirmed" ? result.State :
                    state.Moves > 0 ? "partial" : result.State,result.Detail,state.Moves,reason:result.Reason);
                state.Moves++;
            }
            if(state.PendingHandReleased)
            {
                state.PendingHandReleased=false;state.Work=null;state.HasUnconfirmedWork=true;
                // Resume the same cell to consider independent layers; the
                // exact pending effect cannot be issued again from this read.
            }
            var current = state.Projection;
            bool currentView = ReferenceEquals(source,state.Owner) && current.OriginX == state.X && current.OriginY == state.Y && ReferenceEquals(current.View,state.View);
            if (currentView && current.CompletedByWorldMatch)
            {
                if (state.Work?.Hand != null)
                    return TaskOutcome("running","已匹配整个蓝图，正在等待本次原版用物收尾。",state.Moves);
                source.ReleaseTaskProjectionRead(state.Read);
                return TaskOutcome("succeeded","原版世界已验证整个蓝图；本队友确认了 " + state.Moves + " 次操作。",state.Moves);
            }
            if (!currentView || !source.ProjectionScene.Contains(current))
                return TaskOutcome(state.Moves > 0 ? "partial" : "failed","蓝图位置或内容已修改，已停止原步骤。",state.Moves);
            if (state.Cells == null)
            {
                if (state.PageY < 0)
                {
                    if (!state.VerifyingSince.HasValue)
                    {
                        state.VerifyingSince = Main.GameUpdateCount;
                        state.Members = null;
                        state.Objects = null;
                    }
                    bool difference = source.TaskProjectionHasKnownDifference(current);
                    if (Main.GameUpdateCount - state.VerifyingSince.Value >= 1800)
                        return TaskOutcome(!difference && state.HasUnconfirmedWork ? "unconfirmed" : state.Moves > 0 ? "partial" : "failed",difference ?
                            "当前世界仍与蓝图有差异。" : "未能在期限内确认整个蓝图。",state.Moves);
                    return TaskOutcome("waiting",difference ? "当前世界仍与蓝图有差异，等待修正。" :
                        "施工步骤已走完，正在核对整个蓝图。",state.Moves);
                }
                var read = ReadBlueprintPage(state);
                if (read != null) return read;
            }
            if (state.Work != null)
            {
                var progress = AdvanceWorldUse(execution,state.Work,state.MaterialType,0);
                BindBlueprintHand(execution,state);
                return progress;
            }
            if (state.Index >= state.Cells.Length)
            {
                state.Cells = null;
                state.Index = 0;
                state.PageX += 64;
                if (state.PageX >= state.View.Width) { state.PageX = 0; state.PageY -= 64; }
                return TaskOutcome("running","已核对一个蓝图区块。",state.Moves);
            }
            var expected = state.Cells[state.Index];
            var point = new Point(state.X+expected.X,state.Y+expected.Y);
            if (!CompanionNativeContact.Loaded(point.X,point.Y))
            {
                state.Awaiting = point;
                RegisterSharedTerrainDependency(actor, point);
                return TaskOutcome("waiting","正在等待蓝图目标地形。",state.Moves);
            }
            state.Awaiting = null;
            var actual = new TileFact(Main.tile[point.X,point.Y]);
            state.HasUnconfirmedWork|=(source.PendingTaskBuildLayers(point.X,point.Y)&BlueprintConstructionTargets.Layers(expected))!=0;
            bool Pending(ushort fields) => source.TaskBuildTargetPending(point.X,point.Y,fields);
            if (state.Work == null)
            {
                if ((expected.Layers & CaptureLayer.Wall) != 0 && actual.Wall != expected.WallType && !Pending(HostBlueprint.TaskWallBody))
                {
                    if (actual.Wall != 0) return TaskOutcome("blocked","目标已有不同墙体，保留其现有状态。",state.Moves);
                    return PrepareBlueprintWork(execution,state,point,actual,"place_wall",
                        item => item.createWall == expected.WallType);
                }
                bool platform = (expected.Layers & CaptureLayer.Tile) != 0 && source.CompanionPlatform(expected,state.Objects);
                if (platform) expected.ObjectId = 0;
                if ((expected.Layers & CaptureLayer.Tile) != 0 && expected.ObjectId > 0 &&
                    !state.MatchedObjects.Contains(expected.ObjectId))
                {
                    var objectWork = PrepareBlueprintObject(execution,state,expected);
                    if (objectWork != null) return objectWork;
                    state.MatchedObjects.Add(expected.ObjectId);
                }
                bool bodyPresent=actual.Active && actual.Type==expected.TileType && (!platform || actual.FrameY==expected.FrameY);
                if ((expected.Layers & CaptureLayer.Tile) != 0 && expected.ObjectId==0 && !bodyPresent && !Pending(HostBlueprint.TaskTileBody))
                {
                    if (actual.Active) return TaskOutcome("blocked","蓝图目标已被其他实心方块占用。",state.Moves);
                    if (expected.UnreliableObject)
                        return TaskOutcome(state.Moves > 0 ? "partial" : "failed","这件物体缺少可核实的原版放置形态。",state.Moves);
                    return PrepareBlueprintWork(execution,state,point,actual,"place_tile",
                        item => item.createTile == expected.TileType && (!platform || 18*item.placeStyle == expected.FrameY));
                }
                if ((expected.Layers & CaptureLayer.Tile) != 0 && expected.ObjectId == 0 && bodyPresent &&
                    (actual.Slope != expected.Slope || actual.Half != expected.HalfBrick) &&
                    !source.TaskBuildTargetPending(point.X,point.Y,HostBlueprint.TaskTileShape,followLocalValue:true))
                {
                    if (state.ShapePulses++ > 8) return TaskOutcome("partial","原版锤形未达到投影要求。",state.Moves);
                    return PrepareBlueprintWork(execution,state,point,actual,"hammer",item => item.hammer > 0);
                }
                if ((expected.Layers & CaptureLayer.Wire) != 0 && (actual.Wires & expected.Wires) != expected.Wires)
                {
                    int need = expected.Wires & ~actual.Wires;
                    need &= ~(source.PendingTaskBuildLayers(point.X,point.Y)>>4);
                    if(need!=0)
                    {
                        int tool = (need & 1) != 0 ? ItemID.Wrench : (need & 2) != 0 ? ItemID.BlueWrench :
                            (need & 4) != 0 ? ItemID.GreenWrench : ItemID.YellowWrench;
                        return PrepareBlueprintWork(execution,state,point,actual,"place_wire",item => item.type == tool);
                    }
                }
                if ((expected.Layers & CaptureLayer.Actuator) != 0 && expected.Actuator && !actual.Actuator && !Pending(HostBlueprint.TaskActuator))
                    return PrepareBlueprintWork(execution,state,point,actual,"place_actuator",item => item.type == ItemID.Actuator);
                if ((expected.Layers & CaptureLayer.Actuator) != 0 && actual.Actuator && expected.Inactive != actual.Inactive && !Pending(HostBlueprint.TaskTileShape))
                    return PrepareBlueprintWork(execution,state,point,actual,"actuate",item => item.type == ItemID.ActuationRod);
                var decoration = BlueprintDecoration(execution,state,point,expected,actual);
                if (decoration != null) return decoration;
                if (expected.Payload.HasValue && !Pending(HostBlueprint.TaskTileBody) && (!new BlueprintWorldMatchSource(ArchiveIdentityCurrent).TryRead(point.X,point.Y,out var sample) ||
                    expected.Payload.Compare(sample.Cell.Payload) != BlueprintWorldMatchState.Match))
                    return TaskOutcome(state.Moves > 0 ? "partial" : "failed","已核对物件本体，此处保存的内容或物件状态仍需处理。",state.Moves);
                if ((expected.Layers & CaptureLayer.Liquid) != 0 &&
                    (expected.LiquidAmount != actual.Liquid || expected.LiquidKind != actual.LiquidKind))
                    return TaskOutcome(state.Moves > 0 ? "partial" : "failed","该处需要精确液量，暂未由蓝图步骤结算。",state.Moves);
                state.Index++;
                state.ShapePulses = 0;
            }
            return TaskOutcome("running","已检查 " + state.Index + "/" + state.Cells.Length + " 格。",state.Moves);
        }

        private CompanionTaskOutcome ReadBlueprintPage(BlueprintWork state)
        {
            var source = state.Owner;
            var current = state.Projection;
            int stride = state.Order == null ? 64 : BuildFrontier.PageWidth(state);
            var display = new BlueprintProjectionBounds(state.PageX,state.PageY,Math.Min(stride,state.View.Width-state.PageX),
                Math.Min(64,state.View.Height-state.PageY));
            if (state.Read == null)
                state.Read = source.BeginTaskProjectionRead(current,state.View.SourceBounds(display.Expand(18)));
            if (state.Read == null) return TaskOutcome("waiting","正在排队读取蓝图区块。",state.Moves);
            source.PollTaskProjectionRead(state.Read);
            if (state.Read.Error != null) return TaskOutcome(state.Moves > 0 ? "partial" : "failed",state.Read.Error,state.Moves);
            var geometry = state.Read.Window;
            if (geometry == null) return TaskOutcome("waiting","正在读取蓝图区块。",state.Moves);
            if (!state.View.TryApplyWorkCore(geometry,display,out var effective,out var reason))
                return reason == "blueprint-mirror-profile-not-ready" ?
                    TaskOutcome("waiting","正在等待原版镜像描述就绪。",state.Moves) :
                    TaskOutcome(state.Moves > 0 ? "partial" : "failed","无法核对当前蓝图区块的实际形态。",state.Moves);
            source.ReleaseTaskProjectionRead(state.Read);
            state.Read = null;
            var cells = effective.Cells.Where(cell=>display.Contains(cell.X,cell.Y));
            // The chat operation retains its sequential cursor. Local dispatch
            // chooses a live target only after this normalized page is ready.
            state.Cells = state.Order == null ? cells.OrderByDescending(cell=>cell.Y).ThenBy(cell=>cell.X).ToArray() : cells.ToArray();
            if (state.Order != null)
            {
                state.Order.Frontier = new BuildFrontier(state);
                state.Index = -1;
            }
            state.Members = effective.Cells;
            state.Objects = effective.Objects;
            state.MatchedObjects.Clear();
            return null;
        }

        private CompanionTaskOutcome BlueprintDecoration(TaskExecution execution, BlueprintWork state,Point point,
            CaptureCell expected,TileFact actual)
        {
            int wallCoat = (expected.FullbrightWall ? 1 : 0) | (expected.InvisibleWall ? 2 : 0);
            int tileCoat = (expected.FullbrightTile ? 1 : 0) | (expected.InvisibleTile ? 2 : 0);
            bool tileMatches=(expected.Layers&CaptureLayer.Tile)!=0 && actual.Active &&
                (state.Order != null || actual.Type==expected.TileType);
            bool wallMatches=(expected.Layers&CaptureLayer.Wall)!=0 && (state.Order != null || actual.Wall==expected.WallType);
            bool Pending(ushort fields) => state.Owner.TaskBuildTargetPending(point.X,point.Y,fields);
            // Scraper always clears the foreground first. Preserve a present
            // foreground when only the wall needs stripping.
            if (wallMatches && (expected.WallPaint == 0 && actual.WallPaint != 0 || (actual.WallCoating & ~wallCoat) != 0) &&
                !Pending(HostBlueprint.TaskWallPaint|HostBlueprint.TaskWallCoat))
            {
                if (actual.Active && (actual.Paint != 0 || actual.TileCoating != 0 || actual.Type == TileID.LongMoss))
                    return TaskOutcome("blocked","原版刮刀会先改变前景，此处墙面需玩家处理。",state.Moves);
                return PrepareBlueprintWork(execution,state,point,actual,"scrape_wall",item=>ItemID.Sets.IsPaintScraper[item.type]);
            }
            if (tileMatches)
            {
                if ((expected.TilePaint == 0 && actual.Paint != 0 || (actual.TileCoating & ~tileCoat) != 0) &&
                    !Pending(HostBlueprint.TaskTilePaint|HostBlueprint.TaskTileCoat))
                {
                    if (actual.Type == TileID.LongMoss) return TaskOutcome("blocked","原版刮刀会移除这片长苔，已保留原状。",state.Moves);
                    return PrepareBlueprintWork(execution,state,point,actual,"scrape_tile",item=>ItemID.Sets.IsPaintScraper[item.type]);
                }
                if (expected.TilePaint != 0 && expected.TilePaint != actual.Paint &&
                    !state.Owner.TaskBuildTargetPending(point.X,point.Y,HostBlueprint.TaskTilePaint,followLocalValue:true))
                    return PrepareBlueprintWork(execution,state,point,actual,"paint_tile",IsBrush,paint:expected.TilePaint);
                if ((tileCoat & ~actual.TileCoating) != 0 &&
                    !state.Owner.TaskBuildTargetPending(point.X,point.Y,HostBlueprint.TaskTileCoat,followLocalValue:true))
                    return PrepareBlueprintWork(execution,state,point,actual,"coat_tile",IsBrush,coating:(tileCoat & ~actual.TileCoating & 1) != 0 ? 1 : 2);
            }
            if (wallMatches)
            {
                if (expected.WallPaint != 0 && expected.WallPaint != actual.WallPaint &&
                    !state.Owner.TaskBuildTargetPending(point.X,point.Y,HostBlueprint.TaskWallPaint,followLocalValue:true))
                    return PrepareBlueprintWork(execution,state,point,actual,"paint_wall",IsRoller,paint:expected.WallPaint);
                if ((wallCoat & ~actual.WallCoating) != 0 &&
                    !state.Owner.TaskBuildTargetPending(point.X,point.Y,HostBlueprint.TaskWallCoat,followLocalValue:true))
                    return PrepareBlueprintWork(execution,state,point,actual,"coat_wall",IsRoller,coating:(wallCoat & ~actual.WallCoating & 1) != 0 ? 1 : 2);
            }
            return null;
        }

        private static bool IsBrush(Item item) => item.type == ItemID.Paintbrush || item.type == ItemID.SpectrePaintbrush;
        private static bool IsRoller(Item item) => item.type == ItemID.PaintRoller || item.type == ItemID.SpectrePaintRoller;

        // A seed cannot be used in empty air. Admit only a real bill
        // for this exact target, preserving both items through travel.
        // Place one base via ItemCheck and read its receipt before the
        // ordinary planner can select a separate conversion use.
        private CompanionTaskOutcome PrepareSeedBase(TaskExecution execution, BlueprintWork state, Point point,
            TileFact current,CaptureCell target,BlueprintSubstrateRecipe recipe)
        {
            var actor=execution.Actor;
            bool SeedReady()
            {
                if (!HostBlueprint.CompanionMaterial.SeedRecipe(state.Owner,target,out var fresh) ||
                    fresh!=recipe) return false;
                int slot=WorldToolSlot(actor,"place_tile",recipe.ConversionItem,current,point);
                if (slot<0) return false;
                var seed=actor.Body.inventory[slot];
                return seed.consumable && seed.createTile==target.TileType && seed.placeStyle==0;
            }
            if (!SeedReady())
                return TaskOutcome("waiting","缺少目标格所需材料或工具，补齐后可以继续。",state.Moves);
            if (WorldToolSlot(actor,"place_tile",recipe.BaseItem,current,point)<0)
                return TaskOutcome("waiting","缺少播种所需的基底方块。",state.Moves,reason:"seed-base");
            return PrepareBlueprintWork(execution,state,point,current,"place_tile",
                item=>item.type==recipe.BaseItem && item.consumable && item.createTile==recipe.BaseTile,
                objectReady:SeedReady);
        }

        private CompanionTaskOutcome PrepareMossBase(TaskExecution execution, BlueprintWork state, Point point,
            TileFact current,CaptureCell target)
        {
            // Place only the real recipe base, and only when the matching
            // final ingredient is available. The next read still needs moss.
            int moss = HostBlueprint.CompanionMaterial.MossItem(state.Owner,target);
            if (moss <= 0 || WorldToolSlot(execution.Actor,"place_tile",moss,current,point)<0)
                return TaskOutcome("waiting","缺少目标格所需材料或工具，补齐后可以继续。",state.Moves);
            if (WorldToolSlot(execution.Actor,"place_tile",ItemID.StoneBlock,current,point)<0)
                return TaskOutcome("waiting","空格种苔藓需要石块。",state.Moves,reason:"moss-stone");
            return PrepareBlueprintWork(execution,state,point,current,"place_tile",item=>item.type==ItemID.StoneBlock);
        }

        private CompanionTaskOutcome PrepareBlueprintWork(TaskExecution execution, BlueprintWork state, Point point,
            TileFact current,string operation,Func<Item,bool> predicate,int paint=0, int facing=0,
            Func<bool> objectReady=null,Func<bool> objectPlaced=null,int coating=0,BlueprintProjectionBounds? objectBounds=null,
            HostBlueprint.CompanionMaterial material=null)
        {
            var actor = execution.Actor;
            int itemType = 0;
            int chosen = -1;
            int wandSlot = -1;
            for (int slot=0;slot<CompanionBehavior.MainInventorySlots;slot++)
            {
                var item = actor.Body.inventory[slot];
                if (item == null || item.IsAir || !FitsWorldOperation(item,operation,current,material!=null) ||
                    item.favorited && item.consumable || !SupplyAdmitted(actor,actor.Body.inventory,0,slot,ownsSelected:slot==actor.Body.selectedItem))
                    continue;
                int supply = -1;
                if (material != null && item.tileWand > 0 && (supply = WandMaterialSlot(actor,item)) < 0) continue;
                bool exact = material == null ? predicate(item) : material.Select(item,false);
                if (!exact && (chosen >= 0 || material?.Select(item,true) != true)) continue;
                chosen = slot;
                wandSlot = supply;
                if (exact) break;
            }
            if (chosen >= 0) itemType = actor.Body.inventory[chosen].type;
            if (itemType == 0) return TaskOutcome("waiting","缺少目标格所需材料或工具，补齐后可以继续。",state.Moves);
            state.MaterialType = itemType;
            var work = state.Work = new WorldUse
            {
                Point = point, Before = current, Operation = operation, ExpectedPaint = paint, ExpectedCoating = coating,
                Facing = facing, ObjectReady = objectReady, ObjectPlaced = objectPlaced
            };
            if (objectBounds.HasValue)
            {
                var box = objectBounds.Value;
                work.Placement = new Rectangle(box.Left, box.Top, box.Width, box.Height);
            }
            if (state.Order != null)
            {
                PinConstructionSource(work,actor,chosen);
                if (wandSlot >= 0) work.WandSupply = SupplySource(actor,actor.Body.inventory,0,wandSlot);
                work.Material = material;
                if (material != null && !objectBounds.HasValue)
                    work.ObjectPlaced = () => material.Applied(point.X,point.Y);
            }
            if(Main.netMode==1)
            {
                var target=objectBounds??new BlueprintProjectionBounds(point.X,point.Y,1,1);
                var bounds=target;
                // .2 placement may fill a cardinal wall hole, reframe a
                // neighbour/trim grass, or auto-paint/actuate new members.
                // Sample only this finite envelope and retain actual deltas.
                if(operation=="place_tile" || operation=="place_wall" || operation=="hammer" || operation=="actuate")bounds=bounds.Expand(1);
                if(operation=="place_tile" && (actor.Body.autoPaint || actor.Body.autoActuator))
                {
                    int left=Math.Min(bounds.Left,point.X-5),top=Math.Min(bounds.Top,point.Y-5);
                    bounds=new BlueprintProjectionBounds(left,top,Math.Max(bounds.Right,point.X+6)-left,Math.Max(bounds.Bottom,point.Y+6)-top);
                }
                ushort placementFields=operation=="place_tile"?HostBlueprint.TaskTileBody:operation=="place_wall"?HostBlueprint.TaskWallBody:(ushort)0;
                work.BlueprintPrediction=state.Owner.BindTaskBuildPrediction(state.Projection,state.View,target,bounds,placementFields,execution.AttemptId);
            }
            var result = AdvanceWorldUse(execution,work,itemType,0);
            BindBlueprintHand(execution,state);
            return result;
        }

        private void BindBlueprintHand(TaskExecution execution, BlueprintWork state)
        {
            var hand = state.Work?.Hand;
            if (hand == null || hand.Completed != null) return;
            hand.ContinueBlueprint = () =>
            {
                if(execution.Job.Active && ReferenceEquals(execution.Job.Current,execution))state.PendingHandReleased=true;
            };
            hand.Completed = outcome =>
            {
                if (execution.Job.Active && ReferenceEquals(execution.Job.Current,execution)) state.Result = outcome;
                else execution.Settle(TaskOutcome(outcome.State,"蓝图停止后的原版操作回执：" + outcome.Detail,
                    state.Moves + (outcome.State == "succeeded" ? 1 : 0)));
            };
        }

        private CompanionTaskOutcome PrepareBlueprintObject(TaskExecution execution,BlueprintWork state,CaptureCell expected)
        {
            var obj = state.Objects.FirstOrDefault(candidate=>candidate.Id==expected.ObjectId);
            if (!obj.Reliable || obj.Width <= 0 || obj.Height <= 0 || obj.Width * obj.Height > 256)
                return TaskOutcome(state.Moves > 0 ? "partial" : "failed","无法确认这件多格物体的原版形态。",state.Moves);
            var material = state.Order == null ? null :
                new HostBlueprint.CompanionMaterial(state.Owner,execution.Actor.Body,expected,obj);
            var match = new BlueprintWorldMatchSource(() => state.Order == null ? ArchiveIdentityCurrent() : state.Owner.TaskSessionCurrent);
            if (!match.TryDescribeTarget(obj,expected,state.X,state.Y,out var target))
                return TaskOutcome("blocked","整件物体的现有原版形态不可确认。",state.Moves);
            int left=state.X+obj.X,top=state.Y+obj.Y;
            var bounds=new BlueprintProjectionBounds(left,top,obj.Width,obj.Height);
            // This is only an execution skip across the object's members.
            // The shared matcher still requires a complete authoritative body.
            if(state.Owner.TaskBuildBodyPending(bounds)) { state.HasUnconfirmedWork=true;return null; }
            var position = new Point(left+obj.OriginX,top+obj.OriginY);
            var members = state.Members.Where(cell=>cell.ObjectId==obj.Id)
                .OrderBy(cell=>cell.Y).ThenBy(cell=>cell.X).ToArray();
            if (members.Length != obj.Width*obj.Height)
                return TaskOutcome("blocked","正在等待完整的物体占位资料。",state.Moves);
            bool Known()
            {
                for (int y=top-2;y<top+obj.Height+2;y++)
                    for (int x=left-2;x<left+obj.Width+2;x++)
                        if (!CompanionNativeContact.Loaded(x,y))
                        {
                            state.Awaiting = new Point(x,y);
                            RegisterSharedTerrainDependency(execution.Actor, state.Awaiting.Value);
                            return false;
                        }
                return true;
            }
            bool Matches()
            {
                var actualTarget = target;
                if (material?.Object is CaptureObject placed &&
                    !match.TryDescribeTarget(placed,material.Cell,state.X,state.Y,out actualTarget)) return false;
                // The template may show a switched-off light, whereas native
                // placement starts it on. Require the exact selected body and
                // one coherent observed phase across *all* members. Comparing
                // the raw observed phase to the template here would cancel
                // the order after a paid placement already accepted by Match.
                var proof = new BlueprintObjectBodyProof(actualTarget);
                for (int i=0;i<members.Length;i++)
                {
                    if (!match.TryRead(members[i].X+state.X,members[i].Y+state.Y,out var sample)) return false;
                    proof.Observe(sample);
                }
                return proof.Complete() == BlueprintBodyState.Same;
            }
            if (!Known()) return TaskOutcome("waiting","正在等待整个物体及原版支撑格的地形。",state.Moves);
            if (Matches()) return null;
            for(int y=top;y<top+obj.Height;y++)
                for(int x=left;x<left+obj.Width;x++)
                    if(Main.tile[x,y].active()) return TaskOutcome("blocked","已存在物件与蓝图形态不同，保留其现有状态。",state.Moves);
            int facing = obj.Direction==1 ? -1 : obj.Direction==2 ? 1 : execution.Actor.Body.direction;
            bool CanPlace()
            {
                var proposed = material?.Object ?? obj;
                if (!Known()) return false;
                // Player uses the legacy torch/plant paths even when capture
                // found a 1x1 metadata object. The metadata CanPlace gate
                // alone rejects e.g. a torch on a flat platform.
                if (material != null && (proposed.Type == TileID.Torches || proposed.Type == TileID.ImmatureHerbs || proposed.Type == TileID.DyePlants))
                    return material.LegacyAttachment(position.X,position.Y);
                if (!BlueprintPlacementQuery.CanPlace(position.X,position.Y,proposed.Type,proposed.Style,facing,out var choice) ||
                    choice.xCoord!=left || choice.yCoord!=top) return false;
                var data=TileObjectData.GetTileData(choice.type,choice.style,choice.alternate);
                return data!=null && data.Width==obj.Width && data.Height==obj.Height &&
                    data.RandomStyleRange<=1 && data.CalculatePlacementStyle(choice.style,choice.alternate,choice.random)==proposed.PlacementStyle &&
                    BlueprintPlacementQuery.PostConditions(choice,position.X,position.Y);
            }
            return PrepareBlueprintWork(execution,state,position,new TileFact(Main.tile[position.X,position.Y]),"place_tile",
                item=>item.createTile==obj.Type && item.placeStyle==obj.Style,facing:facing,objectReady:CanPlace,objectPlaced:Matches,
                objectBounds:bounds,material:material);
        }

        private void CancelBlueprintWork(TaskExecution execution)
        {
            if (execution.State is BlueprintWork state)
            {
                state.Order?.Exit?.Watch?.Dispose();
                state.Order?.Scaffold?.Release(state.Owner);
                state.Owner.ReleaseTaskProjectionRead(state.Read);
            }
            CancelWorldUse(execution);
        }
    }
}
