using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.TerrariaHost.Companions;
using ConstructionGap = JueMingR.TerrariaHost.Companions.HostCompanions.ConstructionGap;
using JueMingR.TerrariaHost.Tools;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // A companion's native ItemCheck temporarily selects its own body.
        // Only the bound owner's scope can stand in for Main.LocalPlayer here.
        internal bool TaskSessionCurrent => HasSession || ready && !failed && runtime.IsSessionActive &&
            generation == runtime.Generation && !Main.gameMenu && ReferenceEquals(world, Main.ActiveWorldFileData) &&
            ReferenceEquals(connection, Netplay.Connection) && HostCompanions.IsConstructionOwner(player);

        internal sealed class DemolitionTarget
        {
            internal int X, Y, OriginX, OriginY;
            internal int? PlayerJointBoost;
            internal ushort Layer;
            internal BlueprintProjectionBounds Bounds;
            internal RedRegion Region;
            // Only the worker's red order or an exact temporary receipt can release its support.
            // Carry that identity to the final native/authority recheck.
            internal Player Worker;
            internal Func<bool> TemporaryOwned;
            internal BlueprintProjectionPlacement Placement;
            internal BlueprintProjectionView View;
            internal CaptureCell Cell;
            internal CaptureObject? Object;
            internal TaskBuildValue Before;
            internal long Policy;
            internal string Operation => Layer == TaskTileBody ? "mine" : Layer == TaskWallBody ? "remove_wall" : "cut_wire";
        }

        private BlueprintWorldMatchSource demolitionSource;
        private object demolitionTiles, demolitionSections;
        private BlueprintWorldMatchSource DemolitionSource
        {
            get
            {
                if (demolitionSource == null || !ReferenceEquals(demolitionTiles,Main.tile) || !ReferenceEquals(demolitionSections,Main.sectionManager))
                {
                    demolitionTiles = Main.tile; demolitionSections = Main.sectionManager;
                    demolitionSource = new BlueprintWorldMatchSource(() => TaskSessionCurrent);
                }
                return demolitionSource;
            }
        }

        private static bool TerrainKnown(int x, int y) => Main.tile != null && x >= 0 && y >= 0 &&
            x < Main.maxTilesX && y < Main.maxTilesY && (Main.netMode != 1 || Main.sectionManager?.TileLoaded(x,y) == true) &&
            Main.tile[x,y] != null && !CompanionPendingSteps.Contains(x,y);

        internal static ushort DemolitionLayers(Tile t) => (ushort)((t.active() ? 1 : 0) | (t.wall != 0 ? 2 : 0) |
            (t.actuator() ? 8 : 0) | (t.wire() ? 16 : 0) | (t.wire2() ? 32 : 0) | (t.wire3() ? 64 : 0) | (t.wire4() ? 128 : 0));

        // Vanilla wire cutters choose a fixed first layer. Skipping an
        // unconfirmed actuator cannot give us permission to cut a wire.
        private static ushort CutterLayer(ushort layers) => (ushort)((layers & 8) != 0 ? 8 : (layers & 128) != 0 ? 128 :
            (layers & 64) != 0 ? 64 : (layers & 32) != 0 ? 32 : layers & 16);

        internal bool TryRedDemolition(RedRegion region, int x, int y, ushort excludedLayers, out DemolitionTarget target) =>
            TryCrewDemolition(region,x,y,excludedLayers,out target,null);

        internal bool TryCrewDemolition(RedRegion region, int x, int y, ushort excludedLayers, out DemolitionTarget target,Player worker) =>
            PlanCrewDemolition(region,x,y,excludedLayers,out target,worker,out _);

        // Report why a foreground removal was denied to the outer pass.
        // The native hand and speculative candidates still need permission
        // on every attempt, even if an earlier check admitted the target.
        internal bool PlanCrewDemolition(RedRegion region,int x,int y,ushort excludedLayers,
            out DemolitionTarget target,Player worker,out ConstructionGap reason,
            CompanionHookReceipt.Binding contact=null)
        {
            reason = ConstructionGap.None;
            target = null;
            if (!IsRedCurrent(region) || !region.Contains(x,y) || !TerrainKnown(x,y) || BlueProtects(x,y)) return false;
            var layers = DemolitionLayers(Main.tile[x,y]);
            ushort allowed = (ushort)((layers & 3 | CutterLayer(layers)) & ~excludedLayers);
            if (!TryDemolitionLayer(x,y,allowed,true,out target,out reason,worker,contact:contact)) return false;
            target.Region = region;
            target.Worker = worker;
            return true;
        }

        // A companion can outlive the work region while withdrawing. Its
        // own placement receipt and current exit state are the authority
        // for this one support only, including at the final native recheck.
        internal bool TryTemporaryRemoval(int x,int y,Func<bool> stillOwned,out DemolitionTarget target, Player worker=null)
        {
            target=null;
            if (!TaskSessionCurrent || !TerrainKnown(x,y) || BlueProtects(x,y) || stillOwned?.Invoke()!=true ||
                !TryDemolitionLayer(x,y,TaskTileBody,false,out var step,out _,worker,temporaryRemoval:stillOwned) ||
                step.Bounds.Width!=1 || step.Bounds.Height!=1) return false;
            step.TemporaryOwned=stillOwned;
            step.Worker=worker;
            target=step;
            return true;
        }

        private static CaptureObject? DemolitionObject(CaptureCell cell, IReadOnlyList<CaptureObject> objects)
        {
            if (cell.ObjectId > 0 && objects != null)
                for (int i = 0; i < objects.Count; i++) if (objects[i].Id == cell.ObjectId) return objects[i];
            return null;
        }

        internal bool TaskSameBody(BlueprintProjectionPlacement placement, CaptureCell cell, IReadOnlyList<CaptureObject> objects, ushort layer)
        {
            if (!TaskSessionCurrent || !projectionScene.Contains(placement) || !DemolitionSource.TryRead(placement.OriginX+cell.X,placement.OriginY+cell.Y,out var sample)) return false;
            var obj = DemolitionObject(cell,objects);
            return BodyDifference(placement,cell,obj,sample,layer) == BlueprintBodyState.Same;
        }

        // A final visual conflict is not necessarily an obstruction. Consult
        // the same material/placement policy before drawing or selecting a tool.
        private BlueprintBodyState BodyDifference(BlueprintProjectionPlacement owner, CaptureCell cell, CaptureObject? obj,
            BlueprintWorldMatchSample sample, ushort layer)
        {
            if (layer == TaskWallBody)
                return BlueprintMaterialSteps.SameBody(cell,sample,MaterialCatalog,true,substitutionPolicy);
            if (!sample.Available || sample.ObjectUnknown || cell.UnreliableObject) return BlueprintBodyState.Unknown;
            if ((sample.Cell.Layers & CaptureLayer.Tile) == 0) return BlueprintBodyState.Missing;
            if (cell.ObjectId <= 0)
                return BlueprintMaterialSteps.SameBody(cell,sample,MaterialCatalog,false,substitutionPolicy);
            if (!obj.HasValue || !DemolitionSource.TryDescribeTarget(obj.Value,cell,owner.OriginX,owner.OriginY,out var expected))
                return BlueprintBodyState.Unknown;
            if (SameSubstitutionBody(expected,sample.Object)) return BlueprintBodyState.Same;
            // The saved open wing is not required when the matching door
            // is now closed or faces the other way. Never treat a block in
            // that old column as either the door to paint or one to remove.
            // Its wall remains a separate coordinate-owned operation.
            if (expected.Family == BlueprintWorldObjectFamily.Door && sample.Cell.X != expected.AnchorX &&
                (!DemolitionSource.TryRead(expected.AnchorX,expected.AnchorY,out var hinge) || hinge.ObjectUnknown ||
                 (PendingTaskBuildLayers(expected.AnchorX,expected.AnchorY) & TaskTileBody) != 0 ||
                 SameSubstitutionBody(expected,hinge.Object))) return BlueprintBodyState.Unknown;
            return BlueprintBodyState.Conflict;
        }

        private static bool MossSubstrate(CaptureCell target,ushort actual) =>
            actual == Terraria.ID.TileID.Stone && (target.Layers & CaptureLayer.Tile) != 0 &&
            target.ObjectId == 0 && !target.UnreliableObject &&
            target.TileType < Main.tileMoss.Length && Main.tileMoss[target.TileType];

        private ushort ReplacementLayers(BlueprintProjectionPlacement owner, CaptureCell cell, CaptureObject? obj,
            BlueprintWorldMatchSample sample, ushort requested)
        {
            ushort bits = 0;
            if ((requested & TaskWallBody) != 0 && BodyDifference(owner,cell,obj,sample,TaskWallBody) == BlueprintBodyState.Conflict)
                bits |= TaskWallBody;
            if ((requested & TaskTileBody) == 0 || BodyDifference(owner,cell,obj,sample,TaskTileBody) != BlueprintBodyState.Conflict) return bits;
            var actual = sample.Cell;
            // Conversion recipes, owned temporary Hoik bases and stateful
            // furniture are intermediate work even if the next tool is missing.
            // Either builder can observe the other one's stone intermediate.
            // Preserve only the foreground, keeping any wall conflict above.
            if (!actual.Inactive && MossSubstrate(cell,actual.TileType) ||
                BlueprintSubstrateRecipe.TryGet(cell.TileType,out var recipe) && actual.TileType == recipe.BaseTile) return bits;
            if (HoikTarget(cell) && hoikBases.TryGetValue(WiringCoordinate(actual.X,actual.Y),out var basis) &&
                ReferenceEquals(basis.Owner,owner) && basis.OriginX == owner.OriginX && basis.OriginY == owner.OriginY &&
                ReferenceEquals(basis.Tile,Main.tile[actual.X,actual.Y]) && SameHoikForeground(basis.Expected,actual)) return bits;
            if (actual.TileType == cell.TileType)
            {
                if (cell.Payload.EntityItemType > 0 || cell.TileType == BlueprintChristmasTreeMembers.TileType) return bits;
                if (BlueprintStructureSemantics.Special(cell.TileType))
                {
                    // Different rail kinds share a tile ID. A hammer changes
                    // routes, never the consumed item. Only
                    // two identified, distinct bodies can lift this protection.
                    if (cell.TileType != Terraria.ID.TileID.MinecartTrack) return bits;
                    var wanted = MaterialCatalog?.Tile(cell);
                    var existing = MaterialCatalog?.Tile(actual);
                    if (wanted == null || existing == null || wanted.SameConsumption(existing)) return bits;
                }
            }
            return (ushort)(bits | TaskTileBody);
        }

        internal bool TryBlueDemolition(BlueprintProjectionPlacement placement, CaptureCell cell, IReadOnlyList<CaptureObject> objects,
            ushort excludedLayers, out DemolitionTarget target) =>
            TryBlueObstruction(placement,cell,DemolitionObject(cell,objects),excludedLayers,out target);

        private bool TryBlueObstruction(BlueprintProjectionPlacement placement, CaptureCell cell, CaptureObject? obj,
            ushort excludedLayers, out DemolitionTarget target, Player worker=null)
        {
            target = null;
            if (!TaskSessionCurrent || !RemoveConflictsEnabled || !projectionScene.Contains(placement) || !placement.Positioned ||
                placement.Summary == null || !TaskProjectionVersionCompatible(placement) || MaterialCatalog == null) return false;
            int x = placement.OriginX+cell.X, y = placement.OriginY+cell.Y;
            var selection = SelectProjectionTarget(placement,cell,obj);
            cell = selection.Apply(cell);
            ushort requested = (ushort)(BlueprintConstructionTargets.Layers(cell) & 3 & ~selection.UnknownBits & ~excludedLayers);
            if (requested == 0 || !DemolitionSource.TryRead(x,y,out var sample)) return false;
            ushort layers = ReplacementLayers(placement,cell,obj,sample,requested);
            if (!TryDemolitionLayer(x,y,layers,false,out target,out _,worker)) return false;
            target.Worker = worker;
            target.Placement = placement; target.View = placement.View; target.Cell = cell; target.Object = obj;
            target.OriginX = placement.OriginX; target.OriginY = placement.OriginY; target.Policy = substitutionRevision;
            return true;
        }

        private bool TryDemolitionLayer(int x, int y, ushort layers, bool red, out DemolitionTarget target,out ConstructionGap reason,
            Player worker=null, Func<bool> temporaryRemoval=null, CompanionHookReceipt.Binding contact=null)
        {
            reason = ConstructionGap.None;
            target = null;
            if (layers == 0 || !WorldGen.InWorld(x,y,3)) return false;
            // An open native pre-image belongs to the current ItemCheck. It
            // cannot block its own final consumer; retained debts still do.
            if (ReadTaskBuildDebt(x,y,out var debt))
            {
                ushort pending=TaskBuildMatchLayers(debt.Fields);
                if (CanContinuePick(x,y,debt)) pending &= unchecked((ushort)~TaskTileBody);
                if (debt.CutterRemoval!=null) pending |= TaskWires|TaskActuator;
                layers &= (ushort)~pending;
            }
            if (layers == 0) return false;
            var bounds = new BlueprintProjectionBounds(x,y,1,1);
            ushort layer = 0;
            if ((layers & TaskTileBody) != 0 && CanRemoveForeground(x,y,red,out var occupied,out reason,worker,temporaryRemoval,contact))
            { bounds = occupied; layer = TaskTileBody; }
            else if ((layers & TaskWallBody) != 0 && CanRemoveWall(x,y)) layer = TaskWallBody;
            else layer = CutterLayer(layers);
            if (layer == 0) return false;
            target = new DemolitionTarget { X=x,Y=y,Layer=layer,Bounds=bounds,Before=TaskBuildValue.Read(x,y) };
            return true;
        }

        private static bool NeighboursKnown(int x, int y)
        {
            for (int j=y-1;j<=y+1;j++) for (int i=x-1;i<=x+1;i++) if (!TerrainKnown(i,j)) return false;
            return true;
        }

        private static bool CanRemoveWall(int x, int y) => NeighboursKnown(x,y) && Player.CanPlayerSmashWall(x,y) &&
            !HostCompanions.ProtectsScaffoldWall(x,y);

        private bool CanRemoveForeground(int x, int y, bool red, out BlueprintProjectionBounds bounds,out ConstructionGap reason,
            Player worker=null, Func<bool> temporaryRemoval=null, CompanionHookReceipt.Binding contact=null)
        {
            reason = ConstructionGap.None;
            bounds = new BlueprintProjectionBounds(x,y,1,1);
            if (!NeighboursKnown(x,y) || !DemolitionSource.TryRead(x,y,out var sample) || sample.ObjectUnknown) return false;
            var actual = sample.Object;
            if (actual != null)
            {
                bounds = new BlueprintProjectionBounds(actual.WorldX,actual.WorldY,actual.Width,actual.Height);
                for (int j=bounds.Top;j<bounds.Bottom;j++) for (int i=bounds.Left;i<bounds.Right;i++)
                {
                    if ((red && BlueProtects(i,j)) || TaskBuildTargetPending(i,j,TaskTileFields) ||
                        !DemolitionSource.TryRead(i,j,out var member) || member.ObjectUnknown || member.Object == null ||
                        !actual.SameObservedObject(member.Object)) return false;
                }
            }
            var tile = Main.tile[x,y];
            if (!tile.active() || tile.type >= Main.tileContainer.Length) return false;
            if (Main.tileContainer[tile.type] && (tile.type == 21 || tile.type == 467 || tile.type == 88) &&
                (actual == null || Chest.FindChest(bounds.Left,bounds.Top) < 0 || !Chest.CanDestroyChest(bounds.Left,bounds.Top))) return false;
            return !HostCompanions.CheckWorkFooting(bounds,worker,out reason,temporaryRemoval,null,contact) &&
                WorldGen.CanKillTile(x,y) && WorldGen.CheckTileBreakability(x,y)==0 &&
                !Terraria.GameContent.FixExploitManEaters.SpotProtected(x,y);
        }

        internal bool DemolitionCurrent(DemolitionTarget target) => DemolitionCurrent(target,out _);

        internal bool DemolitionCurrent(DemolitionTarget target,out ConstructionGap reason)
        {
            reason=ConstructionGap.None;
            if (target == null || !TaskSessionCurrent) return false;
            DemolitionTarget now;
            var placement = target.Placement;
            ushort other = (ushort)~target.Layer;
            if (target.TemporaryOwned!=null)
            {
                if (!TryTemporaryRemoval(target.X,target.Y,target.TemporaryOwned,out now,target.Worker)) return false;
            }
            else if (placement != null)
            {
                if (placement.OriginX != target.OriginX || placement.OriginY != target.OriginY || target.Policy != substitutionRevision ||
                    !ReferenceEquals(placement.View,target.View) || !TryBlueObstruction(placement,target.Cell,target.Object,other,out now,target.Worker)) return false;
            }
            else if (!PlanCrewDemolition(target.Region,target.X,target.Y,other,out now,target.Worker,out var denied))
            {
                // A moving bystander can deny the operation without changing
                // its original identity. Still return false to every hand.
                if(denied==ConstructionGap.Occupied &&
                    (target.Before.Difference(TaskBuildValue.Read(target.X,target.Y)) & target.Layer)==0 &&
                    DemolitionSource.TryRead(target.X,target.Y,out var sample) && !sample.ObjectUnknown)
                {
                    var o=sample.Object;
                    var bounds=o==null?new BlueprintProjectionBounds(target.X,target.Y,1,1):
                        new BlueprintProjectionBounds(o.WorldX,o.WorldY,o.Width,o.Height);
                    if(target.Bounds.Equals(bounds))reason=denied;
                }
                return false;
            }
            return now.Layer == target.Layer && now.Bounds.Equals(target.Bounds) && (target.Before.Difference(now.Before) & target.Layer) == 0;
        }

        internal bool DemolitionTool(DemolitionTarget target, Player p, Item item) =>
            CheckDemolitionTool(target,p,item,out _);

        internal bool CheckDemolitionTool(DemolitionTarget target, Player p, Item item, out bool blocked)
        {
            blocked=false;
            if (p == null || p.noBuilding || item == null || item.IsAir || item.consumable ||
                target == null || !TerrainKnown(target.X,target.Y)) return false;
            var tile = Main.tile[target.X,target.Y];
            if (target.Layer == TaskWallBody)
            {
                // The mining consumer runs before TryHittingWall. A longer
                // hammer must not start pounding behind a red solid that its
                // pick cannot reach. Blue walls can be independent conflicts
                // behind a correct body; the exact hammer leaf stays vetoed.
                if (item.hammer <= 0) return false;
                blocked=tile.active() && (item.pick!=0 || Main.tileHammer[tile.type] ||
                    item.axe!=0 && Main.tileAxe[tile.type] || target.Region!=null && PoundableBody(tile));
                return !blocked;
            }
            if (target.Layer != TaskTileBody) return item.type == ItemID.WireCutter;
            if (!tile.active()) return false;
            if (Main.tileHammer[tile.type]) return item.hammer > 0 && (tile.type != 26 || item.hammer >= 80 && Main.hardMode);
            if (Main.tileAxe[tile.type]) return item.axe > 0;
            return MiningEligibility.DemolitionDamage(p,item,target.X,target.Y,tile)>0;
        }

        private static bool PoundableBody(Tile tile) => Main.tileSolid[tile.type] || tile.type == 314 ||
            tile.type == 424 || tile.type == 442 || tile.type == 351 || tile.type == 470 || TileID.Sets.IsLivingFire[tile.type];

        // Rank eligible hands using the native damage and item-time paths.
        // These are estimates for a fresh hit buffer only. Actual damage,
        // transforms, animations and the next use remain owned by ItemCheck.
        internal static int DemolitionInterval(Player p, Item tool, DemolitionTarget target) =>
            Math.Max(1, target.Layer == TaskWallBody ? tool.useTime / 2 :
                target.Layer == TaskTileBody && tool.pick > 0 && !tool.channel ? (int)(tool.useTime * p.pickSpeed) : tool.useTime);

        internal static int DemolitionHits(Player p, Item tool, DemolitionTarget target)
        {
            int amount;
            if (target.Layer == TaskWallBody) amount = (int)(tool.hammer * 1.5f);
            else if (target.Layer != TaskTileBody || Main.tileNoFail[target.Before.Type]) return 1;
            else if (Main.tileAxe[target.Before.Type])
            {
                amount = (int)(tool.axe * (target.Before.Type == 80 ? 3 : 1) * 1.2f);
                if (Main.getGoodWorld) amount = (int)(amount * 1.3);
            }
            else if (Main.tileHammer[target.Before.Type]) amount = tool.hammer;
            else amount = MiningEligibility.DemolitionDamage(p,tool,target.X,target.Y,Main.tile[target.X,target.Y]);
            return 1 + 99 / Math.Max(1,amount);
        }
    }
}
