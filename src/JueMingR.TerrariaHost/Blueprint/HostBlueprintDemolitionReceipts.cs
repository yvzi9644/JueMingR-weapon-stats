using System;
using JueMingR.Features.Blueprint;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // Only a local delta gets an obligation. It outlives the hand but
        // never holds the work order, template, actor inventory or red map.
        private sealed class RemovalEvidence
        {
            internal readonly ushort Layer, BeforeType, BeforeWall;
            internal readonly int Actor;
            internal readonly bool Single;
            internal readonly object Socket;
            internal WeakReference<WorldItem> Birth;
            internal int Slot, Type;
            internal RemovalEvidence(DemolitionTarget target, Player p)
            {
                Layer=target.Layer; BeforeType=target.Before.Type; BeforeWall=target.Before.Wall;
                Actor=p.whoAmI; Single=target.Bounds.Width==1 && target.Bounds.Height==1;
                Socket=Netplay.Connection?.Socket;
            }
            internal bool Product(Item item)
            {
                if (!Single || item==null || item.IsAir) return false;
                if (Layer==TaskActuator) return item.type==ItemID.Actuator;
                if ((Layer&TaskWires)!=0) return item.type==ItemID.Wire;
                if (Layer==TaskWallBody) return item.createWall==BeforeWall;
                return BeforeType!=UInt16.MaxValue && item.createTile==BeforeType;
            }
        }

        // WorldGen.KillTile(fail:true) can strip grass or moss without
        // yielding a drop. This is still occupied and unconfirmed, but
        // another real pick may work the exact surviving substrate. A
        // changed object, hand policy or corrected image is assessed anew.
        private static bool CanContinuePick(int x,int y,TaskBuildDebt debt)
        {
            var proof=debt.TileRemoval;
            if (proof==null || proof.Layer!=TaskTileBody || !proof.Single ||
                !ReferenceEquals(proof.Socket,Netplay.Connection?.Socket)) return false;
            ushort from=proof.BeforeType, to=debt.Expected.Type;
            if (from>=Main.tileMoss.Length || to==UInt16.MaxValue ||
                (debt.Expected.Difference(TaskBuildValue.Read(x,y))&TaskTileFields)!=0) return false;
            return PickTransform(from,to);
        }

        // The scoped hand supplies its actual mining hit on this native
        // tail. A multiplayer transition additionally needs that hand's
        // own changed field, never a later read of someone else's tile.
        internal bool IsPickTransform(DemolitionTarget target,Player actor)
        {
            if (target?.Layer!=TaskTileBody || actor==null || !actor.active ||
                !ReferenceEquals(Main.player[actor.whoAmI],actor) || !TerrainKnown(target.X,target.Y)) return false;
            var tile=Main.tile[target.X,target.Y];
            if (!tile.active() || !PickTransform(target.Before.Type,tile.type)) return false;
            return Main.netMode!=1 || ReadTaskBuildDebt(target.X,target.Y,out var debt) &&
                debt.TileRemoval?.Actor==actor.whoAmI && debt.TileRemoval.BeforeType==target.Before.Type &&
                CanContinuePick(target.X,target.Y,debt);
        }

        private static bool PickTransform(ushort from,ushort to)
        {
            if (from>=Main.tileMoss.Length) return false;
            switch (from)
            {
                case 2: case 23: case 109: case 199: case 477: case 492: return to==TileID.Dirt;
                case 633: return to==TileID.Ash;
                case 60: case 661: case 662: case 70: return to==TileID.Mud;
                default: return Main.tileMoss[from] && to==TileID.Stone ||
                    TileID.Sets.tileMossBrick[from] && to==TileID.GrayBrick;
            }
        }

        private static ushort RemovalFields(ushort layer) => layer==TaskTileBody ? TaskTileFields :
            layer==TaskWallBody ? TaskWallFields : layer;

        // A complete native image can disprove a removal as well as
        // confirm it. This never releases a rejected placement/debit.
        private static void ResolveRemovalImage(ref RemovalEvidence proof,ushort fields,ushort difference,bool occupied,ref ushort proven)
        {
            if (proof==null) return;
            if (!occupied || (difference&proof.Layer)!=0) proven|=(ushort)(fields&RemovalFields(proof.Layer));
            if ((proven&proof.Layer)!=0) proof=null;
        }

        internal TaskBuildPrediction BindDemolitionPrediction(DemolitionTarget target, Guid attempt, Player actor=null)
        {
            if (Main.netMode!=1) return null;
            return new TaskBuildPrediction { Owner=this,Removal=target,Body=actor??player,Attempt=attempt,
                Placement=target.Placement,Identity=target.Placement?.Identity,View=target.View,
                Target=target.Bounds,Bounds=target.Bounds,PlacementFields=target.Layer };
        }

        // The server forwards most 17 edits unchanged even if it refused
        // them. Only subtype 20 explicitly recomputes success from the tile.
        internal void ReceiveDemolitionEcho(byte operation, int x, int y, int fail)
        {
            if (operation!=20 || fail!=0 || !HasSession || !ReadTaskBuildDebt(x,y,out var debt) ||
                debt.TileRemoval==null || (debt.TileRemoval.BeforeType!=470 && debt.TileRemoval.BeforeType!=475)) return;
            ConfirmRemoval(x,y,debt,debt.TileRemoval);
        }

        // Vanilla 1.4.6.2 assigns drops from a server-side tile operation
        // to the originating player. A new 21 at the exact cell centre plus
        // a subsequent 22 for that same object and actor is independent of
        // the initiating client's predicted edit. An update to an existing
        // item, an unreserved drop, or a different actor is not a receipt.
        internal void ObserveDemolitionDrop(int index, bool born)
        {
            if (!HasTaskBuildPredictions || !HasSession || (uint)index >= (uint)Main.maxItems) return;
            var item=Main.item[index];
            if (item==null || item.IsAir) return;
            var center=item.Center;
            int x=(int)(center.X/16),y=(int)(center.Y/16);
            if (center.X!=x*16+8 || center.Y!=y*16+8 || !ReadTaskBuildDebt(x,y,out var debt)) return;
            bool tile=debt.TileRemoval?.Product(item.inner)==true, wall=debt.WallRemoval?.Product(item.inner)==true;
            bool cutter=debt.CutterRemoval?.Product(item.inner)==true;
            if ((tile?1:0)+(wall?1:0)+(cutter?1:0)!=1) return;
            var proof=tile ? debt.TileRemoval : wall ? debt.WallRemoval : debt.CutterRemoval;
            if (!ReferenceEquals(proof.Socket,Netplay.Connection?.Socket)) return;
            if (born)
            {
                proof.Slot=index; proof.Type=item.type; proof.Birth=new WeakReference<WorldItem>(item);
                return;
            }
            if (proof.Birth==null || proof.Slot!=index || proof.Type!=item.type ||
                !proof.Birth.TryGetTarget(out var first) || !ReferenceEquals(first,item)) return;
            proof.Birth=null;
            if (item.playerIndexTheItemIsReservedFor==proof.Actor) ConfirmRemoval(x,y,debt,proof);
        }

        private void ConfirmRemoval(int x,int y,TaskBuildDebt debt,RemovalEvidence proof)
        {
            if (proof==null || !TerrainKnown(x,y) || !ReferenceEquals(proof.Socket,Netplay.Connection?.Socket) ||
                (DemolitionLayers(Main.tile[x,y]) & proof.Layer)!=0) return;
            int region=TaskBuildRegion(x,y), key=TaskBuildCell(x,y);
            var cells=taskBuildDebts[region];
            debt.Fields&=(ushort)~RemovalFields(proof.Layer);
            debt.SetRemoval(proof.Layer,null);
            if (debt.Fields==0) cells.Remove(key); else cells[key]=debt;
            if (cells.Count==0) taskBuildDebts.Remove(region);
            InvalidateTaskBuildProof(new BlueprintProjectionBounds(x,y,1,1),proof.Layer);
        }
    }
}
