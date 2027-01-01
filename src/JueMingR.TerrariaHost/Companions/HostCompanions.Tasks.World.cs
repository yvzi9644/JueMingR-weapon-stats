using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal sealed class TaskWorldHand
        {
            internal TaskExecution Execution;
            internal Action<CompanionTaskOutcome> Completed;
            internal Action ContinueBlueprint;
            internal bool BlueprintLocalEffect, NeedsDebit;
            internal Point Point;
            internal string Operation;
            internal Rectangle? Placement;
            internal TileFact Before;
            internal Item Source;
            internal Item Auxiliary;
            internal int Slot, Type, Stack, CreatedTile, CreatedWall, Previous = -1, Pulses, ProductType, ProductBefore, PickedUpProduct;
            internal int AuxiliarySlot = -1, AuxiliaryStack, Facing;
            internal int FirstPaintSlot = -1, Paint, Coating;
            internal int? PlacementCycle;
            internal ArrivalSearch PickupSite;
            internal WorldItem ProductDrop;
            internal TaskTravel PickupTravel;
            internal bool TracksMiningDrop => Operation == "mine" && ProductType > 0;
            internal bool EffectConfirmed, ProductAmbiguous;
            internal ushort? PickSubstrate;
            internal NPC Critter;
            internal int CritterGeneration;
            internal uint CritterDeadline;
            internal bool CritterContact;
            internal Func<bool> ObjectReady, ObjectPlaced;
            internal HostBlueprint.TaskBuildPrediction BlueprintPrediction;
            internal HostBlueprint.DemolitionTarget Removal;
            internal uint StagedAt, NativeAt, RetryAt, NextPickupCheck;
            internal bool Pressed, Submitted, SentToWorld, TileEcho, Cancelled, ContainerGone;
            internal bool InheritedSwing, PlacementReturned;
            internal float PlacementPace;
            internal Point? SwitchReservation;
        }

        internal readonly struct SwitchFrames
        {
            internal readonly Rectangle Footprint;
            private readonly ushort type;
            private readonly short singleFrameX;
            private readonly bool on;

            internal SwitchFrames(Point origin, ushort type, short singleFrameX, bool on)
            {
                int size = type == TileID.Lever ? 2 : 1;
                Footprint = new Rectangle(origin.X, origin.Y, size, size);
                this.type = type;
                this.singleFrameX = singleFrameX;
                this.on = on;
            }

            internal bool Matches(bool toggled)
            {
                bool state = on != toggled;
                for (int x = 0; x < Footprint.Width; x++)
                    for (int y = 0; y < Footprint.Height; y++)
                    {
                        int i = Footprint.X + x, j = Footprint.Y + y;
                        if (!CompanionNativeContact.Loaded(i, j)) return false;
                        var tile = Main.tile[i, j];
                        if (tile == null || !tile.active() || tile.inActive() || tile.type != type ||
                            tile.frameX != (type == TileID.Lever ? x * 18 + (state ? 36 : 0) : singleFrameX) ||
                            tile.frameY != (type == TileID.Lever ? y * 18 : state ? 18 : 0)) return false;
                    }
                return true;
            }
        }

        private readonly HashSet<Point> taskSwitches = new HashSet<Point>();
        private const uint TaskSwitchWaitTicks = 150;

        internal readonly struct TileFact
        {
            internal TileFact(Tile tile)
            {
                Active = tile.active(); Type = tile.type; Wall = tile.wall; Slope = tile.slope();
                Paint = tile.color(); WallPaint = tile.wallColor(); Half = tile.halfBrick(); Liquid = tile.liquid;
                TileCoating = (tile.fullbrightBlock() ? 1 : 0) | (tile.invisibleBlock() ? 2 : 0);
                WallCoating = (tile.fullbrightWall() ? 1 : 0) | (tile.invisibleWall() ? 2 : 0);
                LiquidKind = tile.liquidType();
                Wires = (tile.wire() ? 1 : 0) | (tile.wire2() ? 2 : 0) | (tile.wire3() ? 4 : 0) | (tile.wire4() ? 8 : 0);
                FrameX = tile.frameX; FrameY = tile.frameY; Actuator = tile.actuator(); Inactive = tile.inActive();
            }
            internal bool Active { get; }
            internal ushort Type { get; }
            internal ushort Wall { get; }
            internal byte Slope { get; }
            internal byte Paint { get; }
            internal byte WallPaint { get; }
            internal int TileCoating { get; }
            internal int WallCoating { get; }
            internal byte Liquid { get; }
            internal byte LiquidKind { get; }
            internal bool Half { get; }
            internal int Wires { get; }
            internal short FrameX { get; }
            internal short FrameY { get; }
            internal bool Actuator { get; }
            internal bool Inactive { get; }
        }

        private sealed class WorldUse
        {
            internal bool Scaffold { get; set; }
            internal Point Point;
            internal Rectangle? Placement;
            internal TileFact Before;
            internal string Operation;
            internal Item[] Inventory;
            internal Item Selected;
            internal int Chosen, Quantity;
            // Per work item, not per swing. A prior hit or an expired damage
            // record must not reopen this approach over and over.
            internal int RemovalProgress;
            internal bool CheckLocalRemoval;
            internal HostBlueprint.CompanionMaterial Material;
            internal Recovery.RecoverySource WandSupply;
            internal ArrivalSearch Arrival;
            internal TaskWorldHand Hand;
            internal int ExpectedPaint, ExpectedCoating, Facing;
            internal uint? Started;
            internal uint? AdvancedAt;
            internal Func<bool> ObjectReady, ObjectPlaced;
            internal HostBlueprint.TaskBuildPrediction BlueprintPrediction;
            internal HostBlueprint.DemolitionTarget Removal;
            // Non-null only for a red stroke from this exact live grapple.
            internal Projectile Anchor;
            internal int AnchorKey;
            internal Point AnchorTile;
            internal CompanionHookReceipt.Binding AnchorBinding;
        }

        internal readonly struct TargetTile
        {
            internal TargetTile(Point point, TileFact fact) { Point = point; Fact = fact; }
            internal Point Point { get; }
            internal TileFact Fact { get; }
        }

        private static readonly (string Id,string Label,string Requirements)[] WorldActions =
        {
            ("mine","挖矿、采矿、挖方块","已查看的方块、实际可到达和足够原版镐力的工具。需要掉落物时指定 product_type，入包才算收取。多个同类矿格可用 mine_area。"),
            ("axe","砍树、伐木","已查看的树木格和有斧力的工具。需要木材入包时指定 product_type。"),
            ("hammer","锤半砖、整形、斜坡","已查看、可锤形的方块和有锤力的工具。"),
            ("remove_wall","拆墙、敲墙","已查看、可拆除的墙和有锤力的工具。"),
            ("place_tile","放方块、放家具","已查看的自然落点、队友实际持有的物品及原版支撑、占地和朝向条件。"),
            ("place_wall","放墙、铺墙","已查看的格，队友持有原版墙物品及可连接的落点。"),
            ("paint_tile","刷漆、涂方块","已查看的方块、漆刷及指定颜色的颜料。"),
            ("paint_wall","刷墙、涂墙","已查看的墙、漆滚及指定颜色的颜料。"),
            ("coat_tile","涂层、方块涂层","已查看的方块和原版涂层工具与材料。"),
            ("coat_wall","涂层、墙涂层","已查看的墙和原版涂层工具与材料。"),
            ("scrape_tile","刮漆、刮方块漆","已查看的方块和漆铲。"), ("scrape_wall","刮墙漆","已查看的墙和漆铲。"),
            ("place_wire","布线、接线","已查看的目标、电线与可用布线工具。"),
            ("cut_wire","剪线、拆线路","已查看的线路及可用切线工具。"),
            ("liquid","倒水、舀水、处理液体","已查看的目标格和匹配的实际容器与液体条件。"),
            ("place_actuator","安制动器","已查看的目标、可用制动器及装设工具。"),
            ("actuate","使用制动器","已查看的制动器和原版切换工具。"),
            ("switch","拉开关、拨开关","已查看且实际可操作的原版开关。")
        };

        partial void RegisterWorldTaskOperations()
        {
            RegisterTaskObservation("observe_tiles",
                "Read up to twelve known tiles or liquid cells around the sending position or companion. Returned targets belong to this companion and world.",
                ObserveWorkTiles, new TaskField("around","string",false,1,12,"here","companion"),
                new TaskField("radius","integer",false,1,12), new TaskField("tile_type","integer",false,0,TileID.Count - 1),
                new TaskField("empty","boolean"), new TaskField("liquid","string",false,1,8,"water","lava","honey","shimmer"),
                new TaskField("offset","integer",false,0,625));
            RegisterTaskOperation("world_use",
                "Walk into real reach and use a companion item on an observed tile. Mining can wait for actual actor inventory gain when product_type is set.",
                WorldUseTask, CancelWorldUse, new TaskField("target","string",true,1,64),
                new TaskField("action","string",true,1,24,WorldActions.Select(action=>action.Id).ToArray()),
                new TaskField("item_type","integer",false,1,ItemID.Count - 1),
                new TaskField("product_type","integer",false,1,ItemID.Count - 1),
                new TaskField("paint","integer",false,1,byte.MaxValue), new TaskField("coating","integer",false,1,2));
            RegisterBlueprintTaskOperations();
            RegisterCritterTaskOperation();
            RegisterMiningTaskOperation();
        }

        private CompanionTaskOutcome ObserveWorkTiles(TaskExecution execution)
        {
            var actor = execution.Actor;
            bool here = execution.Text("around") == "here";
            if (here && !execution.Anchor.Valid) return TaskOutcome("rejected", "消息发送时没有有效位置。");
            var center = (here ? execution.Anchor.Feet : CompanionNativeContact.Feet(actor.Body)).ToTileCoordinates();
            int radius = execution.Number("radius", 4), size = radius * 2 + 1, start = execution.Number("offset");
            int type = execution.Number("tile_type", -1), rowCount = 0, unknown = 0, next = -1;
            string liquidFilter = execution.Text("liquid");
            bool empty = execution.Flag("empty",liquidFilter!=null);
            var found = new List<string>();
            var facts = execution.CaptureObservationEvidence ? new List<object>() : null;
            string only = null;
            actor.TaskTiles = actor.TaskTiles ?? new Dictionary<string, TargetTile>(StringComparer.Ordinal);
            for (int index = start; index < size * size; index++)
            {
                int x = center.X + index % size - radius, y = center.Y + index / size - radius;
                if (!WorldGen.InWorld(x,y,3)) continue;
                if (!CompanionNativeContact.Loaded(x,y)) { unknown++; continue; }
                var tile = Main.tile[x,y];
                if (tile.active() == empty || type >= 0 && (!tile.active() || tile.type != type)) continue;
                string liquid = tile.liquid == 0 ? null : tile.shimmer() ? "shimmer" : tile.lava() ? "lava" : tile.honey() ? "honey" : "water";
                if (liquidFilter != null && liquidFilter != liquid) continue;
                if (rowCount == 12) { next = index; break; }
                if (actor.TaskTiles.Count >= 128) actor.TaskTiles.Remove(actor.TaskTiles.Keys.First());
                string reference = Guid.NewGuid().ToString("N");
                var fact = new TileFact(tile);
                actor.TaskTiles.Add(reference,new TargetTile(new Point(x,y),fact));
                facts?.Add(ObservationEvidence(x, y, fact.Active, fact.Type, fact.Wall, fact.Slope, fact.Half,
                    fact.Paint, fact.WallPaint, fact.TileCoating, fact.WallCoating, fact.Liquid, fact.LiquidKind,
                    fact.Wires, fact.FrameX, fact.FrameY, fact.Actuator, fact.Inactive));
                only = reference;
                found.Add("(" + x + "," + y + ") · " + (tile.active() ? "方块 " + tile.type : "空格") +
                    (tile.wall > 0 ? " · 墙 " + tile.wall : "") + (liquid == null ? "" : " · " + LiquidLabel(liquid) + " " + tile.liquid) +
                    " · " + reference);
                rowCount++;
            }
            return TaskOutcome(rowCount == 0 && unknown != 0 ? "waiting" : "succeeded",
                (rowCount == 0 ? "已知范围没有匹配格。" : String.Join("；",found)) +
                "；范围中心 ("+center.X+","+center.Y+")，"+(here?"发送时主人":"当前队友")+"，横竖各 ±"+radius+
                " 格，当前世界刻 "+Main.GameUpdateCount+"，本页 offset="+start+"。"+
                (unknown > 0 ? " 本页 "+unknown+" 格地形尚未收到。" : "") + (next >= 0 ? " 下一页 offset=" + next : ""),
                rowCount, rowCount == 1 && next < 0 ? only : null,
                observationEvidence: facts == null ? null : ObservationEvidence(unknown, next >= 0, facts.ToArray()));
        }

        private static string LiquidLabel(string kind)
        {
            switch(kind)
            {
                case "shimmer": return "微光";
                case "lava": return "熔岩";
                case "honey": return "蜂蜜";
                default: return "水";
            }
        }

        private CompanionTaskOutcome WorldUseTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            if (!(execution.State is WorldUse work))
            {
                if (!TryTaskExecutionTile(execution, execution.Text("target"), out var target))
                    return TaskOutcome("failed","目标引用已失效，请先查询该队友可观察的地形。");
                var anchor=execution.Anchor;
                if (anchor.WorkPoint is Point point && (point!=target.Point || anchor.WorkReference?.StartsWith("marker:",StringComparison.Ordinal)==true &&
                    !MarkerWorkSiteCurrent(anchor.WorkReference,point)))
                    return TaskOutcome("failed","发话时指定的位置已变化，请重新确认。");
                string operation = execution.Text("action");
                if (execution.Number("product_type") > 0 && operation != "mine" && operation != "axe")
                    return TaskOutcome("failed","只有开挖或砍伐可以指定要收取的实际产物。");
                if (execution.Number("paint") > 0 && operation != "paint_tile" && operation != "paint_wall" ||
                    execution.Number("coating") > 0 && operation != "coat_tile" && operation != "coat_wall")
                    return TaskOutcome("failed","指定的颜料或涂层必须与实际工具操作一致。");
                if (actor.Fishing != null) EndFishingActivity(actor);
                work = new WorldUse { Point = target.Point, Before = target.Fact, Operation = operation,
                    ExpectedPaint = execution.Number("paint"), ExpectedCoating = execution.Number("coating") };
                execution.State = work;
            }
            return AdvanceWorldUse(execution, work, execution.Number("item_type"),execution.Number("product_type"));
        }

        private CompanionTaskOutcome AdvanceWorldUse(TaskExecution execution, WorldUse work, int itemType, int productType)
        {
            var actor = execution.Actor;
            int x = work.Point.X, y = work.Point.Y;
            if (!WorldGen.InWorld(x,y,4)) return TaskOutcome("failed","目标超出当前世界操作范围。");
            if (!work.Started.HasValue) work.Started = Main.GameUpdateCount;
            if (Main.GameUpdateCount - work.Started.Value > 3600)
                return TaskOutcome(work.Hand?.Submitted == true ? "unconfirmed" : "failed","在允许的期限内未确认该目标。");
            if (!CompanionNativeContact.Loaded(x,y))
            {
                work.Arrival = work.Arrival ?? new ArrivalSearch { X=x,Y=y,HorizontalRadius=7,VerticalRadius=8 };
                work.Arrival.Awaiting = work.Point;
                RegisterSharedTerrainDependency(actor, work.Point);
                return TaskOutcome("waiting","目标地形尚未收到。");
            }
            if (work.Hand != null) return TaskOutcome("running","正在执行原版世界操作。");
            var current = new TileFact(Main.tile[x,y]);
            if (!WorldTargetCurrent(work.Before,current,work.Operation))
                return TaskOutcome("failed","目标已被改变，本步未使用物品。");
            var tail = actor.TaskWorldHand;
            if (tail != null)
            {
                if (!tail.PlacementReturned || tail.Execution != execution)
                    return TaskOutcome("waiting","队友正在收尾上一件原版用物。");
                if (tail.Cancelled || tail.Operation != work.Operation || work.Placement.HasValue ||
                    tail.Slot != work.Chosen || actor.Body.selectedItem != tail.Slot || !ReferenceEquals(work.Selected,tail.Source))
                    return TaskOutcome("running","等待收回上一种材料。");
            }
            var construction = work.Selected == null ? null : (BlueprintWork)execution.State;
            if (construction != null)
            {
                if (!ConstructionPermitted(work)) return TaskOutcome("blocked","当前行动设置不允许在这里操作。",reason:"zone");
                if (ConstructionOccupied(actor,work,construction.Owner)) return TaskOutcome("blocked","这里有人施工。",reason:"occupied");
                ConstructionGap denied=ConstructionGap.None;
                // A pickup can grow the selected stack en route. Refresh only an
                // unissued, ordinary placement after rechecking the same source
                // and output. A live hand (including a previous swing's tail)
                // and the eventual debit always use the exact pinned quantity.
                var stock = work.Selected;
                if (tail == null && stock.stack > work.Quantity && stock.stack <= stock.maxStack &&
                    !work.Scaffold && work.Material != null && work.Material.Cycle == null &&
                    !work.WandSupply.Found && stock.tileWand <= 0 && stock.consumable &&
                    FitsWorldOperation(stock,work.Operation,current,true) &&
                    ConstructionSourceCurrent(actor,work,itemType,construction.Owner,out _,checkingDemand:true))
                    work.Quantity = stock.stack;
                if (!ConstructionSiteCurrent(construction,work) ||
                    !ConstructionSourceCurrent(actor,work,itemType,construction.Owner,out denied) ||
                    work.WandSupply.Found && (!SourceCurrent(actor,work.WandSupply) || WandMaterialSlot(actor,work.Selected) != work.WandSupply.Slot))
                {
                    // No use or retarget is authorized here. A transiently
                    // occupied support can defer work on the existing trip.
                    // Re-enter every normal check next turn. This branch
                    // cannot create a trip, reset its budget, or bind a hand.
                    bool approach=denied==ConstructionGap.Occupied && tail==null &&
                        work.Removal!=null && work.Removal.Worker==actor.Body && !work.WandSupply.Found &&
                        actor.TaskTravel is TaskTravel currentTrip && currentTrip.Attempt==execution &&
                        currentTrip.Control==execution.Job.Id && actor.TaskControlId==execution.Job.Id &&
                        !currentTrip.Arrived && !currentTrip.LocalHold && !currentTrip.FollowOwner &&
                        currentTrip.WalkingHand==null && construction.Owner.DemolitionTool(work.Removal,actor.Body,work.Selected);
                    if (approach) return TaskTravelProgress(actor, "正在接近原版作业范围。");
                    return TaskOutcome("failed","施工物品或目标已变化。");
                }
                if (construction.Order.Refused != null &&
                    construction.Order.Refused.TryGetValue((work.Point,work.Operation),out var prior) &&
                    prior.Type == itemType && prior.Exhausted)
                    return TaskOutcome("blocked","换过站位仍无法放下。",reason:"placement-refused");
                if (work.Arrival == null || actor.TaskTravel?.Arrived == true)
                {
                    if (work.ObjectReady?.Invoke() == false) return TaskOutcome("blocked","整件物体的原版占位、朝向或支撑条件尚未满足。");
                    var gap = PlacementGap(actor.Body,construction,work);
                    if (gap == ConstructionGap.Occupied) return TaskOutcome("blocked","放置位置被占用。",reason:"body-occupied");
                    if (gap == ConstructionGap.Support) return TaskOutcome("blocked","未找到可用的放置支撑。",reason:"support");
                    if (gap != ConstructionGap.None) return TaskOutcome("blocked","放置条件尚未满足。");
                }
            }
            if (RequiredWorldWorkTrip(execution) is CompanionTaskOutcome trip) return trip;
            // Preserve a productive stand through the edge of hand range.
            // An ordinary jump still has to use its brief airborne window.
            // Claiming a local hold would change the active destination.
            // Honour physical steering before making that request. Actual
            // hanging work first obtains its own native anchor binding.
            if (actor.TaskTravel != null && actor.Behavior.Navigator.RequiresReceiver)
                return TaskTravelProgress(actor, "正在接近原版作业范围。");
            bool travelling = construction != null && actor.TaskTravel is TaskTravel tripToWork &&
                (tripToWork.Temporary || ApproachingBatch(actor,work,tripToWork));
            if (!WorldWorkTravelReady(execution) || !ActorTileReachReady(actor.Body) ||
                travelling || !actor.Body.IsInTileInteractionRange(x,y,ActorTileReach(actor.Body),ConstructionReach(actor.Body,work.Selected,work.Operation)) ||
                construction != null && !ConstructionStance(actor,construction,work,CompanionNativeContact.Feet(actor.Body),false))
            {
                if (tail != null) return TaskOutcome("running","等待收回材料再移动。");
                if (construction != null) return ApproachConstructionWork(actor,construction,work);
                if (work.Arrival == null)
                    work.Arrival = new ArrivalSearch { X = x, Y = y, HorizontalRadius = 7, VerticalRadius = 8 };
                RotateTaskFooting(actor, work.Arrival, actor.TaskTravel?.Arrived == true && ActorTileReachReady(actor.Body));
                if (actor.TaskTravel == null)
                {
                    if (!FindTaskFooting(actor,work.Arrival,out var feet,out bool exhausted))
                        return exhausted ? TaskOutcome("failed", "已知通路无法抵达原版作业范围。", reason: "route_unreachable") :
                            TaskFootingWait(work.Arrival);
                    actor.TaskControlId = execution.Job.Id;
                    SetTaskTravel(actor,new TaskTravel { Feet = feet, Name = "作业地点" });
                }
                return TaskTravelProgress(actor, "正在接近原版作业范围。");
            }
            if (!WorldActionPermitted(work.Point, work.Operation, work.Placement))
                return TaskOutcome("blocked","当前行动设置不允许在这里操作。");
            // A falling hand can enter range several frames before the
            // feet reach their next support. Recompare same-level work
            // here, before binding a multi-hit tool to that support. A
            // new choice must pass ordinary validation on its own turn.
            if (construction?.Order?.Site.Red!=null && work.Removal?.Region!=null &&
                work.Anchor==null && construction.Order.Excluded==0)
            {
                var next=WorkBeforeDrop(execution,construction,work.Removal,work.Chosen,out bool exhausted);
                if (exhausted) return TaskOutcome("running","正在查看附近可拆的部分。",reason:"local-search");
                if (!ReferenceEquals(next,work.Removal))
                {
                    construction.Work=RemovalWork(execution,construction,next,work.Chosen);
                    construction.Work.Started=work.Started;
                    construction.Work.AdvancedAt=work.AdvancedAt;
                    SetTaskTravel(actor,null);
                    return TaskOutcome("running","正在查看附近可拆的部分。",reason:"local-search");
                }
            }
            if (construction == null && work.ObjectReady?.Invoke() == false) return TaskOutcome("blocked","整件物体的原版占位、朝向或支撑条件尚未满足。");
            bool switchClick = work.Operation == "switch";
            if (switchClick && (!current.Active || current.Inactive || current.Type != TileID.Switches && current.Type != TileID.Lever))
                return TaskOutcome("failed","该目标不是当前可点击的开关或拉杆。");
            int slot = work.Selected != null ? work.Chosen : switchClick ? -1 : WorldToolSlot(actor,work.Operation,itemType,current,work.Point);
            if (slot < 0 && !switchClick) return TaskOutcome("failed","队友缺少目标适用且可用的物品。");
            var item = slot < 0 ? null : actor.Body.inventory[slot];
            int auxiliary = work.WandSupply.Found ? work.WandSupply.Slot :
                WorldAuxiliarySlot(actor,work.Operation,work.ExpectedPaint,work.ExpectedCoating,out _);
            if (auxiliary == -2)
            {
                if (construction != null && (work.ExpectedPaint > 0 || work.ExpectedCoating > 0))
                    for (int i=0;i<58;i++)
                    {
                        var stock = actor.Body.inventory[i];
                        if (!stock.IsAir && stock.paint == work.ExpectedPaint && stock.paintCoating == work.ExpectedCoating)
                            return TaskOutcome("waiting","原版会选用的颜料不适用或尚不可用。",reason:"paint-unavailable");
                    }
                return TaskOutcome("waiting","原版会选用的颜料或电线不适用或尚不可用。");
            }
            HoldTaskHandPosition(execution);
            BindWorldHand(execution,work,current,slot,item,auxiliary,productType);
            if (construction?.Order?.Frontier!=null && !work.Placement.HasValue && work.Operation=="place_tile")
                PlanWalkingHand(actor,construction,work);
            if (tail != null)
            {
                work.Hand.Previous = tail.Previous;
                work.Hand.InheritedSwing = true;
            }
            return TaskOutcome("running","已进入作业范围，等待队友握持原版工具。");
        }

        private static void BindWorldHand(TaskExecution execution, WorldUse work, TileFact current, int slot, Item item, int auxiliary, int productType)
        {
            var actor = execution.Actor;
            work.Hand = new TaskWorldHand
            {
                Execution = execution, Point = work.Point, Before = current, Operation = work.Operation, Placement = work.Placement,
                StagedAt = Main.GameUpdateCount, PlacementCycle = work.Material?.Cycle,
                Slot = slot, Source = item, Type = item?.type ?? 0, Stack = item?.stack ?? 0,
                CreatedTile = work.Material?.Cell.TileType ?? item?.createTile ?? 0, CreatedWall = item?.createWall ?? 0,
                AuxiliarySlot = auxiliary, Auxiliary = auxiliary >= 0 ? actor.Body.inventory[auxiliary] : null,
                AuxiliaryStack = auxiliary >= 0 ? actor.Body.inventory[auxiliary].stack : 0,
                Paint = auxiliary >= 0 ? actor.Body.inventory[auxiliary].paint : 0,
                Coating = auxiliary >= 0 ? actor.Body.inventory[auxiliary].paintCoating : 0,
                Facing = work.Facing, ObjectReady = work.ObjectReady, ObjectPlaced = work.ObjectPlaced,
                BlueprintPrediction = work.BlueprintPrediction, Removal = work.Removal, NeedsDebit = item?.consumable==true || auxiliary>=0,
                ProductType = productType, ProductBefore = productType > 0 ? CountTaskInventory(actor,productType) : 0
            };
            if (ContinuousRemoval(work.Hand))
                work.RemovalProgress=Math.Max(work.RemovalProgress,RemovalDamage(actor.Body,work.Hand));
            actor.TaskWorldHand = work.Hand;
        }

        // A crack belongs to this player's native hit buffer and this exact
        // layer. It never certifies a world edit or authorizes another hit.
        private static int RemovalDamage(Player body,TaskWorldHand hand)
        {
            int slot=body.hitTile.TryFinding(hand.Point.X,hand.Point.Y,
                hand.Removal.Layer==HostBlueprint.TaskWallBody ? 2 : 1);
            return slot<0 ? 0 : body.hitTile.data[slot].damage;
        }

        private void HoldTaskHandPosition(TaskExecution execution)
        {
            var actor=execution.Actor;
            // Without a job-owned stance the ordinary standby anchor or
            // Follow can carry a waiting hand away from its native target.
            actor.TaskControlId=execution.Job.Id;
            SetTaskTravel(actor,new TaskTravel { Feet=CompanionNativeContact.Feet(actor.Body),Arrived=true, LocalHold=true, Name="作业位置" });
        }

        // Range is checked after the actual required transport too. A local
        // hold cannot stand in for this job's original two-pylon receipt.
        private bool WorldWorkTravelReady(TaskExecution execution) =>
            execution.State is BlueprintWork work && work.Order != null ||
            !taskOperations[execution.Operation].SeeksTravel || TaskPylonRequirementMet(execution.Actor, execution.Job);

        private CompanionTaskOutcome RequiredWorldWorkTrip(TaskExecution execution)
        {
            var actor = execution.Actor;
            var job = execution.Job;
            if (WorldWorkTravelReady(execution))
            {
                if (execution.NativeWorkTrip && actor.TaskControlId == job.Id) SetTaskTravel(actor, null);
                execution.NativeWorkTrip = false;
                return null;
            }
            if (!(job.DestinationPylon is Point exit)) return null;
            // The required exit is a real intermediate destination even if
            // the original work is already next to the source. Optimizing a
            // single final approach could otherwise hide that round trip.
            if (!execution.NativeWorkTrip || actor.TaskTravel == null)
            {
                actor.TaskControlId = job.Id;
                execution.NativeWorkTrip = true;
                SetTaskTravel(actor, new TaskTravel { Feet = new Vector2(exit.X * 16 + 24, (exit.Y + 4) * 16), Name = "指定晶塔" });
            }
            return TaskTravelProgress(actor, "正在前往作业要求的指定晶塔。");
        }

        private static bool WorldTargetCurrent(TileFact old, TileFact current, string operation)
        {
            if (old.Active != current.Active || old.Active && (old.Type != current.Type ||
                !Main.tileSolid[old.Type] && (old.FrameX != current.FrameX || old.FrameY != current.FrameY))) return false;
            switch (operation)
            {
                case "place_wall":
                case "remove_wall": return old.Wall == current.Wall;
                case "scrape_wall": return old.Wall == current.Wall && old.WallPaint == current.WallPaint &&
                    old.WallCoating == current.WallCoating && old.Paint == current.Paint && old.TileCoating == current.TileCoating;
                case "scrape_tile": return old.Paint == current.Paint && old.TileCoating == current.TileCoating;
                case "paint_wall": return old.Wall == current.Wall && old.WallPaint == current.WallPaint;
                case "paint_tile": return old.Paint == current.Paint;
                case "coat_wall": return old.Wall == current.Wall && old.WallCoating == current.WallCoating;
                case "coat_tile": return old.TileCoating == current.TileCoating;
                case "place_wire":
                case "cut_wire": return old.Wires == current.Wires && old.Actuator == current.Actuator;
                case "liquid": return old.Liquid == current.Liquid && old.LiquidKind == current.LiquidKind;
                case "place_actuator": return old.Actuator == current.Actuator;
                case "actuate": return old.Actuator == current.Actuator && old.Inactive == current.Inactive;
                case "switch": return old.FrameX == current.FrameX && old.FrameY == current.FrameY;
                default: return old.Slope == current.Slope && old.Half == current.Half;
            }
        }

        private int WandMaterialSlot(Actor actor, Item wand)
        {
            var body = actor.Body;
            // ItemCheck consumes the first positive stack, even if protected.
            // Never skip it to promise a later one, or rearrange the inventory.
            for (int i=0;i<58;i++)
            {
                var stock = body.inventory[i];
                if (stock.type != wand.tileWand || stock.stack <= 0) continue;
                // The previous placement can return before its animation.
                // Two wands can share wood: allow the same order to plan
                // against its own lock. AdvanceWorldUse still waits for a
                // tool change and rechecks the first stack before binding.
                var hand = actor.TaskWorldHand;
                bool own = hand?.Operation == "place_tile" && hand.Execution == actor.TaskWork?.Current &&
                    hand.Source == body.HeldItem && hand.Source.tileWand == wand.tileWand &&
                    (hand.Source == wand || hand.PlacementReturned);
                return !stock.favorited && (i < 50 || i >= 54 && stock.FitsAmmoSlot()) &&
                    SupplyAdmitted(actor,body.inventory,0,i,ownsSelected:own) &&
                    (!own || !CompanionProjectileMaterial(body,stock)) ? i : -1;
            }
            return -1;
        }

        // Vanilla chooses the first matching supply, independently of the
        // selected tool slot. A protected earlier stack blocks this attempt.
        private int WorldAuxiliarySlot(Actor actor, string operation, int expectedPaint, int expectedCoating,
            out int firstPaint)
        {
            var body = actor.Body;
            firstPaint = -1;
            int slot = -1;
            if (operation == "place_wire")
            {
                for (int i=0;i<58;i++)
                    if (body.inventory[i]?.type == ItemID.Wire && body.inventory[i].stack > 0) { slot=i; break; }
            }
            else if (operation == "paint_tile" || operation == "paint_wall" || operation == "coat_tile" || operation == "coat_wall")
            {
                var chosen = body.FindPaintOrCoating();
                bool coat = operation == "coat_tile" || operation == "coat_wall";
                bool Matches(Item paint) => coat
                    ? paint.paint == 0 && paint.paintCoating != 0 && (expectedCoating == 0 || paint.paintCoating == expectedCoating)
                    : paint.paintCoating == 0 && paint.paint != 0 && (expectedPaint == 0 || paint.paint == expectedPaint);
                bool Movable(int i) => (i < 50 || i >= 54) && !body.inventory[i].favorited &&
                    SupplyAdmitted(actor,body.inventory,0,i,ownsSelected:i==body.selectedItem);
                if (chosen == null) return -2;
                firstPaint = Array.IndexOf(body.inventory,chosen,0,58);
                if (firstPaint < 0 || !Movable(firstPaint)) return -2;
                if (Matches(chosen)) return firstPaint;
                // Only a local construction order may arrange its own paint.
                // Re-evaluate both slots again at ItemCheck, never bind a
                // displaced priority stack for the duration of the trip.
                if (!(actor.TaskWork?.Current?.State is BlueprintWork blueprint) || blueprint.Order == null) return -2;
                for (int i=0;i<58;i++)
                {
                    var paint = body.inventory[i];
                    if (!paint.IsAir && Matches(paint) && Movable(i) &&
                        (firstPaint < 54 || paint.FitsAmmoSlot()) && (i < 54 || chosen.FitsAmmoSlot())) return i;
                }
                return -2;
            }
            else return -1;
            return slot >= 0 && !body.inventory[slot].favorited &&
                SupplyAdmitted(actor,body.inventory,0,slot,ownsSelected:slot==body.selectedItem) ? slot : -2;
        }

        private static readonly Func<Player,int,int,int,int,Tile,int> NativePickDamage =
            (Func<Player,int,int,int,int,Tile,int>)Delegate.CreateDelegate(typeof(Func<Player,int,int,int,int,Tile,int>),
                typeof(Player).GetMethod("GetPickaxeDamage",BindingFlags.Instance|BindingFlags.NonPublic));

        private int WorldToolSlot(Actor actor, string operation, int requested, TileFact tile, Point point)
        {
            int best = -1, bestDamage = 0;
            for (int slot = 0; slot < CompanionBehavior.MainInventorySlots; slot++)
            {
                Item item = actor.Body.inventory[slot];
                if (item == null || item.IsAir || item.favorited && item.consumable ||
                    requested != 0 && item.type != requested ||
                    !SupplyAdmitted(actor,actor.Body.inventory,0,slot,ownsSelected: slot == actor.Body.selectedItem)) continue;
                if (!FitsWorldOperation(item,operation,tile)) continue;
                if (operation != "mine") return slot;
                if (!WorldGen.CanKillTile(point.X,point.Y)) return -1;
                // Ordinary terrain has no object re-anchoring or hit-buffer
                // writes in the native pick-power calculation.
                int damage = Main.tileFrameImportant[tile.Type] ? item.pick :
                    NativePickDamage(actor.Body,point.X,point.Y,item.pick,-1,Main.tile[point.X,point.Y]);
                if (damage>bestDamage) { best=slot; bestDamage=damage; }
            }
            return best;
        }

        private static bool FitsWorldOperation(Item item, string operation, TileFact tile, bool construction=false)
        {
            switch (operation)
            {
                case "mine": return tile.Active && item.pick > 0 && (!item.channel || IsMiningDrill(item));
                case "axe": return tile.Active && item.axe > 0 && !item.channel;
                case "hammer": return tile.Active && item.hammer > 0 && !item.channel;
                case "remove_wall": return !tile.Active && tile.Wall > 0 && item.hammer > 0 && !item.channel;
                case "place_tile": return item.createTile >= 0 && (!tile.Active ||
                    construction && !tile.Inactive && HostBlueprint.CompanionMaterial.Converts(item,tile.Type));
                case "place_wall": return tile.Wall == 0 && item.createWall > 0;
                case "coat_tile":
                case "paint_tile": return tile.Active && (item.type == ItemID.Paintbrush || item.type == ItemID.SpectrePaintbrush);
                case "coat_wall":
                case "paint_wall": return tile.Wall != 0 && (item.type == ItemID.PaintRoller || item.type == ItemID.SpectrePaintRoller);
                case "scrape_tile": return tile.Active && tile.Type != TileID.LongMoss &&
                    (tile.Paint != 0 || tile.TileCoating != 0) && ItemID.Sets.IsPaintScraper[item.type];
                case "scrape_wall": return (!tile.Active || tile.Type != TileID.LongMoss && tile.Paint == 0 && tile.TileCoating == 0) &&
                    tile.Wall != 0 && (tile.WallPaint != 0 || tile.WallCoating != 0) && ItemID.Sets.IsPaintScraper[item.type];
                case "place_wire": return item.type == ItemID.Wrench || item.type == ItemID.BlueWrench ||
                    item.type == ItemID.GreenWrench || item.type == ItemID.YellowWrench;
                case "cut_wire": return !tile.Actuator && tile.Wires > 0 && item.type == ItemID.WireCutter;
                case "place_actuator": return tile.Active && !tile.Actuator && item.type == ItemID.Actuator;
                case "actuate": return tile.Active && tile.Actuator && item.type == ItemID.ActuationRod;
                case "liquid": return item.type == ItemID.EmptyBucket || item.type == ItemID.WaterBucket ||
                    item.type == ItemID.LavaBucket || item.type == ItemID.HoneyBucket;
                case "extract": return tile.Active && (tile.Type == TileID.Extractinator || tile.Type == TileID.ChlorophyteExtractinator) &&
                    ItemID.Sets.ExtractinatorMode[item.type] >= 0;
                default: return false;
            }
        }

        private static bool IsMiningDrill(Item item) => item.channel && item.pick>0 &&
            (item.shoot==ProjectileID.LaserDrill || ContentSamples.ProjectilesByType.TryGetValue(item.shoot,out var shot) && shot.aiStyle==20);

        private void CancelWorldUse(TaskExecution execution)
        {
            var actor = execution.Actor;
            var hand = actor.TaskWorldHand;
            if (!ReferenceEquals(hand?.Execution,execution)) return;
            hand.Cancelled = true;
            hand.Pressed = false;
            if (!hand.Submitted && !hand.InheritedSwing) ReleaseWorldHand(actor,hand);
        }

        private void ReleaseWorldHand(Actor actor, TaskWorldHand hand)
        {
            if (!ReferenceEquals(actor.TaskWorldHand,hand)) return;
            // A timed-out/recalled hand relinquishes input, not an optimistic
            // world value. The Blueprint owner retains affected layers.
            if (hand.BlueprintPrediction is HostBlueprint.TaskBuildPrediction blueprint)
                blueprint.Owner.EndTaskBuildNative(blueprint);
            if (hand.SwitchReservation is Point origin)
            {
                taskSwitches.Remove(origin);
                hand.SwitchReservation = null;
            }
            actor.TaskWorldHand = null;
            if (hand.Previous < 0 || actor.Body.selectedItem != hand.Slot) return;
            // KillMe retires the hand while the companion is temporarily
            // local. Local Select buffers a change that the remote body's
            // Update will never consume, blocking ItemCheck after respawn.
            int previous = Main.myPlayer;
            if (actor.Body.whoAmI != previous)
            {
                actor.Body.selectedItemState.Select(hand.Previous);
                return;
            }
            if (CompanionHooks.CurrentActor != actor || owner == null || owner.whoAmI == previous) return;
            Main.myPlayer = owner.whoAmI;
            try { actor.Body.selectedItemState.Select(hand.Previous); }
            finally { Main.myPlayer = previous; }
        }

        private void RetireWorldHand(Actor actor)
        {
            var hand = actor.TaskWorldHand;
            if (hand == null) return;
            ReleaseWorldHand(actor,hand);
            if (hand.Submitted && !hand.PlacementReturned)
            {
                var result = hand.Operation == "extract" && ExtractionInputDebited(hand) ?
                    TaskOutcome("succeeded", "已观察到本次原版提炼消耗。", 1) :
                    TaskOutcome("unconfirmed", "队友身体已退出，本次原版用物结果未确认。");
                if (hand.Completed != null) hand.Completed(result);
                else hand.Execution.Settle(result);
            }
        }

        // Death and inventory replacement may remove the slot; only the
        // item instance held for this definite native use can prove a debit.
        private static bool ExtractionInputDebited(TaskWorldHand hand) => hand.Source != null &&
            (hand.Source.stack < hand.Stack || hand.Source.IsAir);

        private bool StageWorldTaskHand(Actor actor, bool canPress)
        {
            var hand = actor.TaskWorldHand;
            if (hand == null) return false;
            hand.Pressed = false;
            if (!canPress || hand.Cancelled || hand.PickSubstrate.HasValue || actor.TaskWork?.Paused == true) return true;
            // Placement is a single use. Mining may need many genuine
            // strikes; a refused placement needs a new decision instead.
            if (hand.Submitted && SingleConstructionPlacement(hand)) return true;
            if (hand.InheritedSwing && SingleConstructionPlacement(hand))
            {
                // ItemCheck decrements itemTime before PlaceThing. Only the
                // actual use frame owns the new aim and network pre-image.
                if (actor.Body.itemTime <= 1 && actor.Body.selectedItem == hand.Slot && WorldHandCurrent(actor,hand))
                    actor.Body.controlUseItem = hand.Pressed = true;
                return true;
            }
            if (ContinuousRemoval(hand) && hand.Previous >= 0)
            {
                // Keep the real held input across itemTime and auto-reuse.
                // Terraria alone grants toolTime hits. Never synthesize
                // releaseUseItem or let an invalidated aim fall through.
                if (!hand.SentToWorld && !hand.EffectConfirmed && hand.Pulses < 24 &&
                    actor.Body.selectedItem == hand.Slot && WorldHandCurrent(actor,hand))
                    actor.Body.controlUseItem = hand.Pressed = true;
                return true;
            }
            if (hand.Operation=="mine" && hand.Submitted && hand.Source!=null && IsMiningDrill(hand.Source) &&
                !hand.SentToWorld && hand.Pulses<24 && actor.Body.channel && actor.Body.selectedItem==hand.Slot && WorldHandCurrent(actor,hand))
            {
                // Hold the ordinary native channel on the same validated tile.
                // Moving, cancellation and actual tile changes release it.
                actor.Body.controlUseItem=hand.Pressed=true;
                return true;
            }
            if (!FreeHand(actor.Body) ||
                !actor.Body.releaseUseItem || unchecked((int)(Main.GameUpdateCount - hand.RetryAt)) < 0) return true;
            if (hand.SentToWorld || hand.CritterContact || hand.Pulses >= 24 || hand.Critter != null &&
                (hand.Pulses >= 8 || unchecked((int)(Main.GameUpdateCount-hand.CritterDeadline)) >= 0)) return true;
            if (!WorldHandCurrent(actor,hand)) return true;
            if (hand.Operation == "switch")
            {
                StageTaskSwitch(actor, hand);
                return true;
            }
            if (hand.Previous < 0) hand.Previous = actor.Body.selectedItem;
            if (hand.Facing != 0 && actor.Body.direction != hand.Facing) actor.Body.ChangeDir(hand.Facing);
            actor.Body.selectedItemState.Select(hand.Slot);
            actor.Body.controlUseItem = true;
            hand.Pressed = true;
            return true;
        }

        private static bool TryReadSwitchFrames(Point point, out SwitchFrames frames)
        {
            frames = default;
            if (!CompanionNativeContact.Loaded(point.X, point.Y)) return false;
            var tile = Main.tile[point.X, point.Y];
            if (tile == null || !tile.active() || tile.inActive()) return false;
            if (tile.type == TileID.Switches && (tile.frameY == 0 || tile.frameY == 18) && tile.frameX >= 0)
                frames = new SwitchFrames(point, tile.type, tile.frameX, tile.frameY == 18);
            else if (tile.type == TileID.Lever && (tile.frameX == 0 || tile.frameX == 18 || tile.frameX == 36 || tile.frameX == 54) &&
                (tile.frameY == 0 || tile.frameY == 18))
                frames = new SwitchFrames(new Point(point.X - tile.frameX / 18 % 2, point.Y - tile.frameY / 18),
                    tile.type, 0, tile.frameX >= 36);
            else return false;
            return frames.Matches(false);
        }

        private bool TaskSwitchHasNoPrediction(SwitchFrames frames)
        {
            // A locally predicted switch body does not become a primary-world
            // premise just because its current sprite is a valid lever frame.
            var blueprint = TaskBlueprint();
            if (blueprint?.HasTaskBuildPredictions != true) return true;
            var area = frames.Footprint;
            for (int x = area.Left; x < area.Right; x++)
                for (int y = area.Top; y < area.Bottom; y++)
                    if (blueprint.TaskBuildTargetPending(x, y, HostBlueprint.TaskTileBody | HostBlueprint.TaskTileShape)) return false;
            return true;
        }

        private void StageTaskSwitch(Actor actor, TaskWorldHand hand)
        {
            if (hand.Submitted) return;
            if (!TryReadSwitchFrames(hand.Point, out var frames) || Main.netMode == 1 && !TaskSwitchHasNoPrediction(frames))
            {
                FinishTaskSwitch(actor, hand, "failed", "开关或拉杆已不是可操作的完整形态。");
                return;
            }
            var aim = new Vector2(hand.Point.X * 16 + 8, hand.Point.Y * 16 + 8);
            if (Main.netMode == 0)
            {
                hand.Submitted = true;
                hand.Execution.MarkSubmitted();
                using (CompanionHooks.Enter(actor, aim)) CompanionHooks.MobilitySwitch(hand.Point);
                FinishTaskSwitch(actor, hand, frames.Matches(true) ? "succeeded" : "unconfirmed", null);
                return;
            }

            var connection = actor.Connection;
            if (Main.netMode != 1 || connection?.Finished != false || Netplay.Connection?.IsConnected() != true)
            {
                FinishTaskSwitch(actor, hand, "failed", "联机连接未就绪，本次未拨动开关。");
                return;
            }
            // A lever's four quadrants share one short submission guard.
            // It prevents overlapping AI clicks, not ordinary player input.
            Point origin = frames.Footprint.Location;
            if (!taskSwitches.Add(origin)) return;
            hand.SwitchReservation = origin;

            bool accepted, uncertain = false;
            using (var scope = CompanionHooks.Enter(actor, aim))
            {
                // Only the primary native 59 applies to the shared world.
                // Its identical relay can mean the server did nothing, so
                // neither 59, a ping nor a local frame is a success receipt.
                try { NetMessage.SendData(MessageID.HitSwitch, number: hand.Point.X, number2: hand.Point.Y); }
                catch (CompanionConnection.SendQueueFullException) when (!connection.IsRelay) { }
                catch (Exception) { uncertain = true; }
                accepted = scope.PacketAccepted;
            }
            if (!accepted && !uncertain)
            {
                FinishTaskSwitch(actor, hand, "failed", "联机连接未接受本次开关操作。");
                return;
            }
            hand.Submitted = true;
            hand.SentToWorld = accepted;
            hand.NativeAt = Main.GameUpdateCount;
            hand.Execution.MarkSubmitted();
        }

        private void AfterTaskSwitch(Actor actor, TaskWorldHand hand)
        {
            if (!hand.Submitted)
            {
                if (!WorldHandCurrent(actor, hand)) FinishTaskSwitch(actor, hand, "failed", "开关或操作范围已变化。");
                return;
            }
            if (Main.netMode != 1 || actor.Connection?.Finished != false || actor.Body.dead ||
                !ReferenceEquals(world, Main.ActiveWorldFileData) || Main.GameUpdateCount - hand.NativeAt >= TaskSwitchWaitTicks)
                FinishTaskSwitch(actor, hand, "unconfirmed", "本次开关结果未获服务器确认，未再次拨动。");
        }

        private void FinishTaskSwitch(Actor actor, TaskWorldHand hand, string state, string detail)
        {
            ReleaseWorldHand(actor, hand);
            bool success = state == "succeeded";
            hand.Execution.Settle(TaskOutcome(state, detail ?? (success ? "已确认开关切换。" :
                hand.Submitted ? "本次开关结果未确认。" : "未能确认操作条件，本次未拨动开关。"), success ? 1 : 0));
        }

        private bool WorldHandCurrent(Actor actor, TaskWorldHand hand) => SupplyActorReady(actor) &&
            !actor.Body.noItems && !actor.Body.CCed && !actor.Body.cursed &&
            (hand.Slot < 0 || ReferenceEquals(actor.Body.inventory[hand.Slot],hand.Source) && hand.Source.type == hand.Type &&
             hand.Source.stack == hand.Stack) &&
            (hand.Critter != null ? TaskCritterCurrent(hand.Critter,hand.CritterGeneration) &&
                Math.Abs(actor.Body.Center.X-hand.Critter.Center.X)<=36f &&
                Math.Abs(actor.Body.Center.Y-hand.Critter.Center.Y)<=32f : WorldTileHandCurrent(actor,hand));

        private bool WorldTileHandCurrent(Actor actor,TaskWorldHand hand) => ActorTileReachReady(actor.Body) &&
            ReferenceEquals(actor.TaskWork?.Current, hand.Execution) && WorldWorkTravelReady(hand.Execution) &&
            CompanionNativeContact.Loaded(hand.Point.X,hand.Point.Y) &&
            WorldActionPermitted(hand.Point, hand.Operation, hand.Placement) &&
            ConstructionHandCurrent(actor,hand) &&
            actor.Body.IsInTileInteractionRange(hand.Point.X,hand.Point.Y,ActorTileReach(actor.Body),
                ConstructionReach(actor.Body,(hand.Execution.State as BlueprintWork)?.Work?.Selected,hand.Operation)) &&
            (hand.AuxiliarySlot < 0 || ReferenceEquals(actor.Body.inventory[hand.AuxiliarySlot],hand.Auxiliary) &&
             hand.Auxiliary.stack == hand.AuxiliaryStack &&
             (hand.Operation == "place_tile" ? WandMaterialSlot(actor,hand.Source) :
                WorldAuxiliarySlot(actor,hand.Operation,hand.Paint,hand.Coating,out hand.FirstPaintSlot)) == hand.AuxiliarySlot) &&
            WorldTargetCurrent(hand.Before,new TileFact(Main.tile[hand.Point.X,hand.Point.Y]),hand.Operation) &&
            hand.ObjectReady?.Invoke() != false;

        internal bool PrepareWorldTaskItem(Actor actor, out Vector2 point)
        {
            point = Vector2.Zero;
            var hand = actor.TaskWorldHand;
            if (hand?.Pressed != true) return false;
            hand.Pressed = false;
            if (!WorldHandCurrent(actor,hand) || actor.Body.selectedItem != hand.Slot)
            {
                actor.Body.controlUseItem = false;
                return false;
            }
            if (hand.Operation == "place_wall" && hand.BlueprintPrediction != null)
                hand.BlueprintPrediction.WallSource = hand.Source;
            if (hand.BlueprintPrediction is HostBlueprint.TaskBuildPrediction blueprint &&
                !blueprint.Owner.BeginTaskBuildNative(blueprint,hand.Execution.AttemptId))
            {
                actor.Body.controlUseItem=false;
                return false;
            }
            point = hand.Critter?.Center ?? new Vector2(hand.Point.X * 16f + 8f,hand.Point.Y * 16f + 8f);
            if (hand.Critter != null) hand.Facing = point.X < actor.Body.Center.X ? -1 : 1;
            if (hand.Facing != 0 && actor.Body.direction != hand.Facing) actor.Body.ChangeDir(hand.Facing);
            hand.NativeAt = Main.GameUpdateCount;
            if (unchecked((int)(Main.GameUpdateCount-hand.RetryAt))>=0)
            {
                hand.RetryAt = Main.GameUpdateCount + 10;
                hand.Pulses++;
            }
            hand.Submitted = true;
            hand.Execution.MarkSubmitted();
            return true;
        }

        private bool TryMiningProjectileAim(Actor actor,Projectile projectile,out Vector2 point)
        {
            point=default;
            var hand=actor.TaskWorldHand;
            if (hand?.Source==null || hand.Operation!="mine" || hand.Cancelled || !hand.Submitted ||
                projectile.type!=ProjectileID.LaserDrill || hand.Source.shoot!=projectile.type ||
                actor.Body.selectedItem!=hand.Slot || !WorldHandCurrent(actor,hand)) return false;
            point=new Vector2(hand.Point.X*16+8,hand.Point.Y*16+8);
            return true;
        }

        internal void ObserveTaskWorldTile(int x,int y)
        {
            foreach (var actor in actors.Values)
            {
                var hand = actor.TaskWorldHand;
                if (hand?.Submitted == true && hand.Operation != "switch" && hand.Point.X == x && hand.Point.Y == y && hand.SentToWorld)
                    if (!(hand.Execution.State is BlueprintWork state) || state.Work?.Scaffold!=true) hand.TileEcho = true;
            }
        }

        internal void ObserveTaskWorldSend(Actor actor, byte[] packet)
        {
            var hand = actor.TaskWorldHand;
            if (hand?.Operation == "switch") return;
            if (hand?.Critter!=null && hand.Submitted && packet.Length>=5 && packet[2]==70 &&
                BitConverter.ToInt16(packet,3)==hand.Critter.whoAmI) { hand.SentToWorld=true; return; }
            if (hand?.Submitted != true || packet.Length < 7 || hand.NativeAt != Main.GameUpdateCount) return;
            int offset;
            switch (packet[2])
            {
                case 17:
                    if (packet.Length >= 10 && (packet[3] == 0 || packet[3] == 2 || packet[3] == 4) &&
                        BitConverter.ToInt16(packet,8) == 1) return; // Native hit feedback, no completed tile edit.
                    offset = 4;
                    break;
                case 34:
                    if (hand.Removal == null || packet.Length < 12) return;
                    offset = 4;
                    break;
                case 48: case 59: case 63: case 64: case 79: offset = 3; break;
                default: return;
            }
            if (packet.Length>=offset+4 && BitConverter.ToInt16(packet,offset) == hand.Point.X &&
                BitConverter.ToInt16(packet,offset+2) == hand.Point.Y &&
                (hand.BlueprintPrediction==null && (!(hand.Execution.State is BlueprintWork state) || state.Work?.Scaffold!=true) ||
                    BlueprintWorldSend(hand,packet))) hand.SentToWorld = true;
        }

        private static bool BlueprintWorldSend(TaskWorldHand hand,byte[] packet)
        {
            int kind=packet[2],edit=kind==17?packet[3]:-1;
            switch(hand.Operation)
            {
                case "mine":
                    return hand.Removal != null && (kind == 34 && packet.Length >= 12 && packet[3] == ChestRemoval(hand.Before.Type) ||
                        packet.Length >= 11 && (edit == 0 || edit == 4 || edit == 20) && BitConverter.ToInt16(packet,8) == 0);
                case "remove_wall": return hand.Removal != null && edit == 2 && packet.Length >= 11 && BitConverter.ToInt16(packet,8) == 0;
                case "cut_wire":
                    if (hand.Removal == null || packet.Length < 11) return false;
                    return edit == (hand.Removal.Layer == 8 ? 9 : hand.Removal.Layer == 16 ? 6 :
                        hand.Removal.Layer == 32 ? 11 : hand.Removal.Layer == 64 ? 13 : 17);
                case "place_tile": return kind==79 && packet.Length>=14 && BitConverter.ToInt16(packet,7)==hand.CreatedTile ||
                    edit==1 && packet.Length>=11 && BitConverter.ToInt16(packet,8)==hand.CreatedTile;
                case "place_wall": return edit==3 && packet.Length>=11 && BitConverter.ToInt16(packet,8)==hand.CreatedWall;
                case "hammer": return hand.Before.Type==TileID.MinecartTrack ? edit==15 : edit==7 || edit==14 || edit==23;
                case "place_wire": return edit==5 || edit==10 || edit==12 || edit==16;
                case "place_actuator": return edit==8;
                case "actuate": return edit==19;
                case "paint_tile": case "coat_tile": case "scrape_tile": return kind==63;
                case "paint_wall": case "coat_wall": case "scrape_wall": return kind==64;
                default: return false;
            }
        }

        // PickTile can leave a different, still active body behind. Record
        // only the native pick's own coordinates and immediate output. A
        // later change under a swinging pick is not evidence of this hit.
        internal static void ObserveConstructionPick(Player player,int x,int y)
        {
            if (!IsConstructionHand(player)) return;
            var hand = CompanionHooks.CurrentActor.TaskWorldHand;
            if (hand.Operation != "mine" || hand.Removal == null || !hand.Submitted || hand.Cancelled ||
                hand.NativeAt != Main.GameUpdateCount || hand.Point.X != x || hand.Point.Y != y) return;
            var tile = Main.tile[x,y];
            if (tile != null && tile.active() && tile.type != hand.Before.Type)
                hand.PickSubstrate = tile.type;
        }

        private void AfterWorldTaskHand(Actor actor)
        {
            var hand = actor.TaskWorldHand;
            if (hand == null) return;
            if (hand.PlacementReturned)
            {
                if (actor.Body.dead || FreeHand(actor.Body)) ReleaseWorldHand(actor,hand);
                return;
            }
            if (hand.Operation == "switch") { AfterTaskSwitch(actor, hand); return; }
            if (hand.Critter != null) { AfterCritterTaskHand(actor,hand); return; }
            var blueprint=hand.BlueprintPrediction;
            bool blueprintNativeTail=blueprint?.Before!=null;
            blueprint?.Owner.EndTaskBuildNative(blueprint);
            bool known = CompanionNativeContact.Loaded(hand.Point.X,hand.Point.Y);
            var actual = known ? new TileFact(Main.tile[hand.Point.X,hand.Point.Y]) : default(TileFact);
            bool changed = known && !WorldTargetCurrent(hand.Before,actual,hand.Operation);
            if (hand.PickSubstrate.HasValue)
            {
                // Check the shared transformation table after the native
                // ledger has recorded this actor. A later server image may
                // settle that ledger before the animation ends.
                if (!known || !actual.Active || actual.Type != hand.PickSubstrate.Value || hand.Cancelled ||
                    actor.Body.dead || actor.TaskWork?.Current != hand.Execution ||
                    hand.NativeAt == Main.GameUpdateCount && !((BlueprintWork)hand.Execution.State).Owner.IsPickTransform(hand.Removal,actor.Body))
                    hand.PickSubstrate = null;
                else
                {
                    if (ContinueRemoval(actor,hand,stripped:true)) return;
                    if (!FreeHand(actor.Body)) return;
                    ReleaseWorldHand(actor,hand);
                    hand.ContinueBlueprint();
                    return;
                }
            }
            var remaining = hand.Slot < 0 ? null : actor.Body.inventory[hand.Slot];
            bool debit = hand.Slot >= 0 && (remaining?.type != hand.Type || remaining.stack < hand.Stack) ||
                hand.Auxiliary != null && (hand.Auxiliary.stack < hand.AuxiliaryStack ||
                !ReferenceEquals(actor.Body.inventory[hand.AuxiliarySlot],hand.Auxiliary));
            bool localEffect = hand.Submitted && changed && WorldEffectMatches(hand,actual) && hand.ObjectPlaced?.Invoke() != false;
            bool construction = hand.Execution?.State is BlueprintWork work && work.Order != null;
            if (construction && hand.NeedsDebit)
            {
                RecordScaffoldDebit(actor,hand);
                // A different item in the same slot cannot stand in for a
                // debit on the actual ingredient held at ItemCheck.
                var ingredient = hand.Auxiliary ?? hand.Source;
                debit = ingredient != null && (ingredient.IsAir || ingredient.stack <
                    (hand.Auxiliary == null ? hand.Stack : hand.AuxiliaryStack));
                // The last unit is decremented on the original object before
                // vanilla replaces its slot with Air. A slot swap alone, or a
                // missing tool, cannot confirm this placement.
                if (hand.Operation == "place_tile" && hand.Auxiliary != null)
                    debit = hand.Auxiliary.stack == hand.AuxiliaryStack - 1 &&
                        hand.Auxiliary.type == hand.Source.tileWand && actor.Body.inventory[hand.Slot] == hand.Source &&
                        hand.Source.type == hand.Type && hand.Source.stack == hand.Stack;
            }
            if(blueprint!=null)
            {
                // Latch the real local effect before a later server image
                // can replace it. Its only authority is to return the hand
                // and continue the Blueprint cursor, never to sign success.
                if(blueprintNativeTail)hand.BlueprintLocalEffect=hand.SentToWorld && localEffect && (!hand.NeedsDebit || debit);
                if (hand.BlueprintLocalEffect && ContinueRemoval(actor,hand,stripped:false)) return;
                bool deferPlacement=!hand.Submitted && blueprint.Owner.TaskBuildPlacementPending(blueprint);
                if((hand.BlueprintLocalEffect || deferPlacement) && !hand.Cancelled && hand.ContinueBlueprint!=null && FreeHand(actor.Body) && !actor.Body.dead)
                {
                    ReleaseWorldHand(actor,hand);
                    hand.ContinueBlueprint();
                    return;
                }
            }
            int obtained = hand.TracksMiningDrop ? hand.PickedUpProduct : hand.ProductType == 0 ? 0 :
                Math.Max(0,CountTaskInventory(actor,hand.ProductType) - hand.ProductBefore);
            CompanionTaskOutcome outcome = null;
            // The decoded image and shared Match settle a guest Blueprint
            // separately. Never combine a 17/79 echo with a later local read.
            bool actualEffect = localEffect && (blueprint == null && (Main.netMode != 1 || hand.TileEcho) ||
                blueprint != null && hand.ContainerGone);
            if (construction)
            {
                // Single-player effects happen in this native use. While
                // waiting out animation, a later player's change is not ours.
                actualEffect = hand.EffectConfirmed || actualEffect && (!hand.NeedsDebit || debit) &&
                    (Main.netMode == 1 || hand.NativeAt == Main.GameUpdateCount);
            }
            hand.EffectConfirmed |= actualEffect;
            if (actualEffect && ContinueRemoval(actor,hand,stripped:false)) return;
            // Return the result to the ordinary planner during cooldown.
            // Only selection survives until a legal same-stack hand takes
            // over, or vanilla finishes the animation. A guest's accepted
            // prediction advances the cursor only, never confirms success.
            if ((actualEffect || hand.BlueprintLocalEffect) && SingleConstructionPlacement(hand) &&
                !hand.Placement.HasValue && !hand.Cancelled && !actor.Body.dead && hand.Previous >= 0 &&
                actor.TaskWork?.Current == hand.Execution && !actor.TaskWork.Paused &&
                !hand.Source.IsAir && hand.Source.type == hand.Type && hand.Source.autoReuse)
            {
                hand.PlacementReturned = true;
                if (hand.BlueprintLocalEffect) hand.ContinueBlueprint();
                else hand.Completed(TaskOutcome("succeeded","已观察到目标世界格变化。",1));
                return;
            }
            // No native result to settle. The old aim and selection survive
            // the animation tail, then give way without skipping this layer.
            // Real sends, debits and local effects keep their receipt path.
            if (construction && !hand.Cancelled && !actor.Body.dead && !actualEffect && !hand.SentToWorld &&
                (!hand.Submitted || !debit) && !hand.BlueprintLocalEffect && actor.TaskWork?.Current == hand.Execution &&
                OrderOf(actor)?.LastThreat != null)
            {
                if (FreeHand(actor.Body) && !actor.Body.channel)
                {
                    ReleaseWorldHand(actor,hand);
                    var interrupted = (BlueprintWork)hand.Execution.State;
                    interrupted.Work = null;
                    if (interrupted.Order.Exit?.Recovering == true)
                    {
                        interrupted.Order.Exit.Recovering = false;
                        SetTaskTravel(actor,new TaskTravel { Feet=interrupted.Order.Exit.Landing, Name="工地出口" });
                    }
                }
                return;
            }
            if (actualEffect && hand.ProductType > 0 && obtained == 0 && !hand.Cancelled &&
                actor.TaskWork?.Paused != true && actor.TaskTravel?.Temporary != true)
                ApproachTaskProduct(actor,hand);
            if (hand.Submitted && hand.Operation == "extract" && ExtractionInputDebited(hand) && (hand.ProductType == 0 || obtained > 0))
                outcome = TaskOutcome("succeeded","已观察到本次原版提炼消耗。",hand.ProductType == 0 ? 1 : obtained);
            else if (actualEffect && (hand.ProductType == 0 || obtained > 0))
                outcome = TaskOutcome("succeeded", hand.ProductType == 0 ? "已观察到目标世界格变化。" :
                    "已从实际作业取得物品 " + obtained + " 件。", hand.ProductType == 0 ? 1 : obtained,
                    obtained > 0 ? obtained.ToString(CultureInfo.InvariantCulture) : null);
            else if (hand.Submitted && SingleConstructionPlacement(hand) && !changed && !debit && !hand.SentToWorld &&
                !hand.Cancelled && FreeHand(actor.Body))
                outcome = TaskOutcome("failed","这次放置没有生效。",reason:"placement-refused");
            // A jump may deliver only part of a cut or carry an inherited
            // swing out of range. Return the released hand to construction
            // for a progress check only with no debit, edit or pending send.
            else if (construction && (hand.Operation=="hammer" && hand.Submitted ||
                (hand.InheritedSwing || hand.Submitted) && ContinuousRemoval(hand)) && known && !changed &&
                !debit && !hand.SentToWorld && !hand.TileEcho && !hand.BlueprintLocalEffect &&
                !hand.Cancelled && FreeHand(actor.Body) && !actor.Body.channel &&
                !actor.Body.IsInTileInteractionRange(hand.Point.X,hand.Point.Y,ActorTileReach(actor.Body),
                    ConstructionReach(actor.Body,hand.Source,hand.Operation)))
                outcome=TaskOutcome("failed","已离开作业范围。",reason:"missed-swing");
            else if (hand.Submitted && (changed || debit || hand.SentToWorld) && Main.GameUpdateCount - hand.NativeAt >= 150)
                outcome = TaskOutcome("unconfirmed","原版已提交或有可见变化，未能确认完整结果。");
            else if (!hand.Submitted && !WorldHandCurrent(actor,hand))
                outcome = TaskOutcome("failed","开始前目标、范围或原物品已变化。");
            else if (ContinuousRemoval(hand) && !hand.SentToWorld && !hand.Cancelled && !WorldHandCurrent(actor,hand))
                outcome = TaskOutcome("failed","当前目标、范围或原工具已变化。");
            else if (actor.Body.dead || hand.Pulses >= 24 || hand.Cancelled && FreeHand(actor.Body) && !changed && !hand.SentToWorld)
                outcome = TaskOutcome(hand.Submitted ? "unconfirmed" : "cancelled","本次世界操作未能确认完成。");
            if (outcome == null || !FreeHand(actor.Body) && !actor.Body.dead) return;
            ReleaseWorldHand(actor,hand);
            if (hand.Completed != null) hand.Completed(outcome);
            else hand.Execution.Settle(outcome);
        }

        internal void ObserveWorldProductBirth(Actor actor, Point point, WorldItem item)
        {
            var hand = actor.TaskWorldHand;
            if (hand?.TracksMiningDrop == true && hand.Submitted && hand.Point == point && hand.ProductDrop == null &&
                item?.active == true && item.type == hand.ProductType) hand.ProductDrop = item;
        }

        internal void ObserveGuestWorldProductBirth(WorldItem item, Actor personalOwner = null)
        {
            if (item?.active != true || item.IsAir) return;
            var point = item.Center.ToTileCoordinates();
            // Vanilla sends the new world item at the exact tile center. A
            // position update or an already present ore is no birth witness.
            if (Math.Abs(item.Center.X - (point.X * 16 + 8)) >= 1f || Math.Abs(item.Center.Y - (point.Y * 16 + 8)) >= 1f) return;
            TaskWorldHand matched = null;
            foreach (var actor in actors.Values)
            {
                var hand = actor.TaskWorldHand;
                if (personalOwner != null && !ReferenceEquals(personalOwner, actor) || hand?.TracksMiningDrop != true ||
                    !hand.SentToWorld || hand.Point != point || hand.ProductType != item.type) continue;
                if (matched != null) matched.ProductAmbiguous = hand.ProductAmbiguous = true;
                else matched = hand;
            }
            if (matched == null || matched.ProductAmbiguous) return;
            if (matched.ProductDrop == null) matched.ProductDrop = item;
            else if (!ReferenceEquals(matched.ProductDrop, item)) matched.ProductAmbiguous = true;
        }

        internal int WorldProductPickupBefore(Player player, WorldItem item)
        {
            var actor = Owned(player);
            if (TryReadExtractionPickup(actor, item, out int before)) return before;
            var hand = actor?.TaskWorldHand;
            if (hand?.TracksMiningDrop != true || hand.ProductAmbiguous || !ReferenceEquals(hand.ProductDrop, item) ||
                item.type != hand.ProductType) return -1;
            return CountTaskInventory(actor, hand.ProductType);
        }

        internal void ObserveWorldProductPickup(Player player, WorldItem item, int before)
        {
            var actor = Owned(player);
            ObserveExtractionPickup(actor, item, before);
            var hand = actor?.TaskWorldHand;
            if (hand?.TracksMiningDrop != true || !ReferenceEquals(hand.ProductDrop, item)) return;
            hand.PickedUpProduct += Math.Max(0, CountTaskInventory(actor, hand.ProductType) - before);
        }

        private void ApproachTaskProduct(Actor actor, TaskWorldHand hand)
        {
            if (hand.Operation != "mine" && hand.Operation != "axe") return;
            // Charge the retry interval only on this body's planning turn.
            // Otherwise the same interval can repeatedly hit another body's turn.
            if (unchecked((int)(Main.GameUpdateCount-hand.NextPickupCheck)) < 0 || !TaskSearchTurn(actor)) return;
            hand.NextPickupCheck = Main.GameUpdateCount + 12;
            if (hand.ProductDrop == null && !hand.TracksMiningDrop) FindTaskProduct(actor, hand);
            var drop = hand.ProductDrop;
            var body = actor.Body;
            var currentTravel = hand.PickupTravel != null && ReferenceEquals(actor.TaskTravel, hand.PickupTravel) ? hand.PickupTravel : null;
            // Keep one original item identity even while its native throw is
            // moving. A replacement slot or another actor's pickup cannot
            // silently turn into a second product or a new movement target.
            if (hand.ProductAmbiguous || !CurrentTaskProduct(actor, hand, drop) || !body.CanPullItem(drop, body.ItemSpace(drop)) ||
                InNativeGrabRange(CompanionNativeContact.Feet(body)))
            {
                if (currentTravel != null && !currentTravel.Arrived) HoldTaskHandPosition(hand.Execution);
                return;
            }
            var point = drop.Center.ToTileCoordinates();
            if (hand.PickupSite == null) hand.PickupSite = new ArrivalSearch { X=point.X, Y=point.Y, HorizontalRadius=3, VerticalRadius=5 };
            else if (hand.PickupSite.X != point.X || hand.PickupSite.Y != point.Y) MoveArrivalCenter(hand.PickupSite, point);
            if (currentTravel != null)
            {
                RotateTaskFooting(actor, hand.PickupSite, currentTravel.Arrived);
                if (actor.TaskTravel != null && InNativeGrabRange(currentTravel.Feet)) return;
                if (ReferenceEquals(actor.TaskTravel, currentTravel)) SetTaskTravel(actor, null);
            }
            if (FindTaskFooting(actor, hand.PickupSite, out var feet, out _) && InNativeGrabRange(feet))
            {
                actor.TaskControlId = hand.Execution.Job.Id;
                hand.PickupTravel = new TaskTravel { Feet=feet, Name="作业掉落" };
                SetTaskTravel(actor,hand.PickupTravel);
            }
            else if (actor.TaskTravel == null) HoldTaskHandPosition(hand.Execution);

            bool InNativeGrabRange(Vector2 possibleFeet)
            {
                var topLeft = CompanionNativeContact.TopLeft(body, possibleFeet);
                var grab = new Rectangle((int)topLeft.X, (int)topLeft.Y, body.width, body.height);
                int range = body.GetItemGrabRange(drop);
                grab.Inflate(range, range);
                return grab.Intersects(drop.Hitbox);
            }
        }

        private static bool CurrentTaskProduct(Actor actor, TaskWorldHand hand, WorldItem item)
        {
            if (item?.active != true || item.type != hand.ProductType || (uint)item.whoAmI >= (uint)Main.maxItems ||
                item.playerIndexTheItemIsReservedFor != actor.Body.whoAmI && item.playerIndexTheItemIsReservedFor != 255) return false;
            return ReferenceEquals(Main.item[item.whoAmI], item) || Main.netMode == 1 &&
                actor.PersonalItems.TryGetValue(item.whoAmI, out var personal) && ReferenceEquals(personal, item);
        }

        private static void FindTaskProduct(Actor actor, TaskWorldHand hand)
        {
            var center = new Vector2(hand.Point.X*16+8,hand.Point.Y*16+8);
            WorldItem drop = null;
            float closest = 56f * 56f;
            void Consider(WorldItem item)
            {
                if (!CurrentTaskProduct(actor, hand, item) || item.timeSinceItemSpawned > 150) return;
                float distance = Vector2.DistanceSquared(item.Center, center);
                if (distance < closest) { drop = item; closest = distance; }
            }
            if (Main.netMode == 1) foreach (var item in actor.PersonalItems.Values) Consider(item);
            foreach (var item in Main.item) Consider(item);
            hand.ProductDrop = drop;
        }

        private static bool WorldEffectMatches(TaskWorldHand hand, TileFact actual)
        {
            switch (hand.Operation)
            {
                case "mine":
                case "axe": return hand.Before.Active && !actual.Active;
                case "hammer": return actual.Active && actual.Type == hand.Before.Type &&
                    (actual.Type == TileID.MinecartTrack ? actual.FrameX != hand.Before.FrameX || actual.FrameY != hand.Before.FrameY :
                        actual.Slope != hand.Before.Slope || actual.Half != hand.Before.Half);
                case "remove_wall": return actual.Wall == 0;
                case "place_tile": return actual.Active && actual.Type == hand.CreatedTile;
                case "place_wall": return actual.Wall == hand.CreatedWall;
                case "paint_tile": return actual.Active && actual.Type == hand.Before.Type && actual.Paint == hand.Paint && actual.Paint != hand.Before.Paint;
                case "paint_wall": return actual.Wall == hand.Before.Wall && actual.WallPaint == hand.Paint && actual.WallPaint != hand.Before.WallPaint;
                case "coat_tile": return actual.Active && actual.Type == hand.Before.Type && (actual.TileCoating & ~hand.Before.TileCoating) == hand.Coating;
                case "coat_wall": return actual.Wall == hand.Before.Wall && (actual.WallCoating & ~hand.Before.WallCoating) == hand.Coating;
                case "scrape_tile": return actual.Active && actual.Type == hand.Before.Type &&
                    (actual.Paint != hand.Before.Paint || actual.TileCoating != hand.Before.TileCoating);
                case "scrape_wall": return actual.Wall == hand.Before.Wall &&
                    (actual.WallPaint != hand.Before.WallPaint || actual.WallCoating != hand.Before.WallCoating);
                case "place_wire": return (actual.Wires & ~hand.Before.Wires) != 0;
                case "cut_wire":
                    if (hand.Removal?.Layer == HostBlueprint.TaskActuator) return hand.Before.Actuator && !actual.Actuator;
                    return ((hand.Before.Wires & ~actual.Wires) & (hand.Removal == null ? 15 : hand.Removal.Layer >> 4)) != 0;
                case "place_actuator": return actual.Actuator;
                case "actuate": return hand.Before.Inactive != actual.Inactive;
                case "switch": return false; // The switch has its own native hand path, not the generic TileEcho receipt.
                default: return actual.Liquid != hand.Before.Liquid || actual.LiquidKind != hand.Before.LiquidKind;
            }
        }
    }
}
