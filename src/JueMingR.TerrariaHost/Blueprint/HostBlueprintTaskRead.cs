using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.TerrariaHost.ItemBrowser;
using Terraria;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        internal sealed class TaskProjectionRead
        {
            internal BlueprintProjectionIdentity Identity;
            internal BlueprintProjectionBounds Bounds;
            internal BlueprintProjectionWindow Window;
            internal bool Open, Requested;
            internal string Error;
        }

        private readonly Dictionary<BlueprintProjectionIdentity,TaskProjectionRead> taskProjectionReads =
            new Dictionary<BlueprintProjectionIdentity,TaskProjectionRead>();

        // The raw page contains no catalog qualification. Admission must use
        // the same capture/live version policy as the human build before
        // allocating work; it does not require the full Match to be ready.
        internal bool TaskProjectionVersionCompatible(BlueprintProjectionPlacement placement) =>
            BlueprintPlacementCatalog.CanReadVersion(placement.Summary.TargetVersion, NativeItemCatalog.PlacementTargetVersion);

        internal bool TaskProjectionHasKnownDifference(BlueprintProjectionPlacement placement)
        {
            var match = placement.Match;
            // The existing change observer invalidates these counts as soon
            // as a range changes. Task polling never scans the world again.
            return match != null && match.Current == match.Ranges.Length && match.Unknown == 0 &&
                ReferenceEquals(match.TargetView,placement.View) && match.OriginX == placement.OriginX &&
                match.OriginY == placement.OriginY && ProjectionQualificationCurrent(placement) &&
                placement.Qualification.EffectiveUnknownLayerCount == 0 &&
                match.Targets == placement.Qualification.EffectiveRequiredLayerCount && match.Matches < match.Targets;
        }

        internal TaskProjectionRead BeginTaskProjectionRead(BlueprintProjectionPlacement placement,BlueprintProjectionBounds bounds)
        {
            if (!HasSession || Library == null || !projectionScene.Contains(placement)) return null;
            var asset = placement.Identity;
            var identity = new BlueprintProjectionIdentity(asset.AssetId,asset.ContentRevision,asset.ContentHash,
                generation,++projectionGeneration);
            if (!Library.RequestProjectionOpen(identity)) return null;
            var read = new TaskProjectionRead { Identity = identity, Bounds = bounds };
            taskProjectionReads.Add(identity,read);
            return read;
        }

        internal void PollTaskProjectionRead(TaskProjectionRead read)
        {
            if (HasSession && read.Open && !read.Requested && read.Error == null && read.Window == null)
                read.Requested = Library.RequestProjectionWindow(read.Identity,1,read.Bounds);
        }

        internal void ReleaseTaskProjectionRead(TaskProjectionRead read)
        {
            if (read != null && taskProjectionReads.Remove(read.Identity)) Library?.ReleaseProjection(read.Identity);
        }

        private bool AcceptTaskProjectionRead(BlueprintProjectionReceipt receipt)
        {
            if (!taskProjectionReads.TryGetValue(receipt.Identity,out var read)) return false;
            switch (receipt.Kind)
            {
                case BlueprintProjectionReceiptKind.Opened: read.Open = true; break;
                case BlueprintProjectionReceiptKind.Window: read.Window = receipt.Window; break;
                case BlueprintProjectionReceiptKind.Failed: read.Error = receipt.Error ?? "未能读取蓝图区块。"; break;
            }
            return true;
        }

        // Wire bits keep the Match layout; appearance fields are separate
        // because packet 20 need not actually write either paint value.
        internal const ushort TaskTileBody=1, TaskWallBody=2, TaskTileShape=4, TaskActuator=8, TaskWires=0xf0,
            TaskTilePaint=0x100, TaskWallPaint=0x200, TaskTileCoat=0x400, TaskWallCoat=0x800;
        private const ushort TaskTileFields=TaskTileBody|TaskTileShape|TaskTilePaint|TaskTileCoat;
        private const ushort TaskWallFields=TaskWallBody|TaskWallPaint|TaskWallCoat;

        internal struct TaskBuildValue
        {
            internal ushort Type,Wall;
            internal short FrameX,FrameY;
            internal byte Shape,TilePaint,WallPaint,TileCoat,WallCoat;
            internal ushort Circuit;

            internal static TaskBuildValue Read(int x,int y)
            {
                var tile=Main.tile[x,y];
                var value=new TaskBuildValue{Type=UInt16.MaxValue};
                if(tile==null)return value;
                if(tile.active())
                {
                    value.Type=tile.type;
                    if(tile.type<Main.tileFrameImportant.Length && Main.tileFrameImportant[tile.type])
                    {value.FrameX=tile.frameX;value.FrameY=tile.frameY;}
                    value.Shape=(byte)(tile.slope()|(tile.halfBrick()?8:0)|(tile.inActive()?16:0));
                    value.TilePaint=tile.color();
                    value.TileCoat=(byte)((tile.fullbrightBlock()?1:0)|(tile.invisibleBlock()?2:0));
                }
                value.Wall=tile.wall;
                if(tile.wall!=0)
                {
                    value.WallPaint=tile.wallColor();
                    value.WallCoat=(byte)((tile.fullbrightWall()?1:0)|(tile.invisibleWall()?2:0));
                }
                value.Circuit=(ushort)((tile.actuator()?8:0)|(tile.wire()?16:0)|(tile.wire2()?32:0)|(tile.wire3()?64:0)|(tile.wire4()?128:0));
                return value;
            }

            internal ushort Difference(TaskBuildValue after)
            {
                ushort bits=(ushort)(Circuit^after.Circuit);
                if(Type!=after.Type || FrameX!=after.FrameX || FrameY!=after.FrameY)bits|=TaskTileBody;
                if(Wall!=after.Wall)bits|=TaskWallBody;
                if(Shape!=after.Shape)bits|=TaskTileShape;
                if(TilePaint!=after.TilePaint)bits|=TaskTilePaint;
                if(WallPaint!=after.WallPaint)bits|=TaskWallPaint;
                if(TileCoat!=after.TileCoat)bits|=TaskTileCoat;
                if(WallCoat!=after.WallCoat)bits|=TaskWallCoat;
                return bits;
            }

            internal void Merge(TaskBuildValue after,ushort changed,ushort previous)
            {
                // The first delta captures its Match layer's necessary
                // context. Afterwards update only fields this use really
                // changed; a weak replay cannot rewrite an older expectation.
                ushort update=changed;
                if((changed&TaskTileFields)!=0 && (previous&TaskTileFields)==0)update|=TaskTileFields;
                if((changed&TaskWallFields)!=0 && (previous&TaskWallFields)==0)update|=TaskWallFields;
                if((update&TaskTileBody)!=0){Type=after.Type;FrameX=after.FrameX;FrameY=after.FrameY;}
                if((update&TaskWallBody)!=0)Wall=after.Wall;
                if((update&TaskTileShape)!=0)Shape=after.Shape;
                if((update&TaskTilePaint)!=0)TilePaint=after.TilePaint;
                if((update&TaskWallPaint)!=0)WallPaint=after.WallPaint;
                if((update&TaskTileCoat)!=0)TileCoat=after.TileCoat;
                if((update&TaskWallCoat)!=0)WallCoat=after.WallCoat;
                Circuit=(ushort)((Circuit&~update)|(after.Circuit&update));
            }
        }

        // One exact native call at a time for this hand. Only its changed
        // fields survive; neither the temporary sample nor the actor/view
        // reference is kept by the authority ledger after the native tail.
        internal sealed class TaskBuildPrediction
        {
            internal HostBlueprint Owner;
            internal DemolitionTarget Removal;
            internal Player Body;
            internal Item WallSource;
            internal BlueprintProjectionPlacement Placement;
            internal BlueprintProjectionIdentity Identity;
            internal BlueprintProjectionView View;
            internal Guid Attempt;
            internal long WorldEpoch;
            internal int OriginX, OriginY;
            internal BlueprintProjectionBounds Bounds, Target;
            internal ushort PlacementFields;
            internal TaskBuildValue[] Before;
        }

        private struct TaskBuildDebt
        {
            internal ushort Fields;
            internal TaskBuildValue Expected;
            // Distinct products can arrive in either order at one point.
            // All wire colours drop the same item, so only one cutter
            // operation can wait here at a time.
            internal RemovalEvidence TileRemoval, WallRemoval, CutterRemoval;
            internal void SetRemoval(ushort layer, RemovalEvidence proof)
            {
                if(layer==TaskTileBody)TileRemoval=proof;
                else if(layer==TaskWallBody)WallRemoval=proof;
                else CutterRemoval=proof;
            }
        }

        private readonly List<TaskBuildPrediction> activeTaskBuildCalls = new List<TaskBuildPrediction>();
        // Existing pending-world obligation, bucketed by original section.
        // One entry per genuinely changed coordinate, not per attempt, and
        // no replicated world: untouched cells never get an entry. No global
        // quota makes an unrelated projection wait for someone else's debt.
        private readonly Dictionary<int,Dictionary<int,TaskBuildDebt>> taskBuildDebts = new Dictionary<int,Dictionary<int,TaskBuildDebt>>();
        private Tile[,] taskBuildTiles;
        private object taskBuildWorld;
        private long taskBuildWorldEpoch;
        private bool TaskBuildWorldCurrent => ReferenceEquals(taskBuildTiles,Main.tile) && ReferenceEquals(taskBuildWorld,Main.ActiveWorldFileData);
        internal bool HasTaskBuildPredictions => taskBuildDebts.Count!=0 && TaskBuildWorldCurrent;
        private static int TaskBuildSection(int sx,int sy) => (sx<<16)|sy;
        private static int TaskBuildRegion(int x,int y) => TaskBuildSection(Netplay.GetSectionX(x),Netplay.GetSectionY(y));
        private static int TaskBuildCell(int x,int y) => (x<<16)|y;

        private void RecheckTaskBuildWorld()
        {
            // A menu, role swap or projection removal can keep this very
            // array. Release only on a true native world/array change.
            if(taskBuildTiles==null || TaskBuildWorldCurrent)return;
            activeTaskBuildCalls.Clear();taskBuildDebts.Clear();taskBuildTiles=null;taskBuildWorld=null;taskBuildWorldEpoch++;
        }

        internal TaskBuildPrediction BindTaskBuildPrediction(BlueprintProjectionPlacement placement,BlueprintProjectionView view,
            BlueprintProjectionBounds target,BlueprintProjectionBounds footprint,ushort placementFields,Guid attempt)
        {
            return Main.netMode != 1 ? null : new TaskBuildPrediction { Owner=this,Placement=placement,Identity=placement.Identity,
                View=view,Attempt=attempt,OriginX=placement.OriginX,OriginY=placement.OriginY,Bounds=footprint,Target=target,PlacementFields=placementFields };
        }

        internal bool BeginTaskBuildNative(TaskBuildPrediction proof,Guid attempt)
        {
            var placement=proof.Placement;var bounds=proof.Bounds;
            if (!TaskSessionCurrent || Main.netMode!=1 || proof.Before!=null || proof.Attempt!=attempt ||
                bounds.Left<0 || bounds.Top<0 || bounds.Right>Main.maxTilesX || bounds.Bottom>Main.maxTilesY) return false;
            if (proof.Removal != null)
            {
                if (!DemolitionCurrent(proof.Removal) || proof.Body == null || !proof.Body.active ||
                    !ReferenceEquals(Main.player[proof.Body.whoAmI],proof.Body)) return false;
            }
            else if (proof.Identity.SessionGeneration!=generation || !ReferenceEquals(placement.View,proof.View) ||
                placement.OriginX!=proof.OriginX || placement.OriginY!=proof.OriginY || !projectionScene.Contains(placement)) return false;
            RecheckTaskBuildWorld();
            if(taskBuildTiles==null) { taskBuildTiles=Main.tile;taskBuildWorld=Main.ActiveWorldFileData; }
            // Recheck only the placement's own occupied target/layer: a
            // competing hand may have submitted since this hand was staged.
            // A before-image halo is never a reservation on its neighbours.
            if(TaskBuildPlacementPending(proof))return false;
            proof.Before=new TaskBuildValue[bounds.Width*bounds.Height];
            int at=0;
            for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++)
                proof.Before[at++]=TaskBuildValue.Read(x,y);
            proof.WorldEpoch=taskBuildWorldEpoch;activeTaskBuildCalls.Add(proof);
            return true;
        }

        internal void EndTaskBuildNative(TaskBuildPrediction proof)
        {
            var before=proof.Before;if(before==null)return;
            proof.Before=null;activeTaskBuildCalls.Remove(proof);
            if(proof.WorldEpoch!=taskBuildWorldEpoch || !TaskBuildWorldCurrent)return;
            var bounds=proof.Bounds;ushort affected=0;int at=0;
            RemovalEvidence removal=null;
            for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++)
            {
                var actual=TaskBuildValue.Read(x,y);ushort fields=before[at++].Difference(actual);
                if(fields==0)continue;
                int region=TaskBuildRegion(x,y),key=TaskBuildCell(x,y);
                if(!taskBuildDebts.TryGetValue(region,out var cells))taskBuildDebts.Add(region,cells=new Dictionary<int,TaskBuildDebt>());
                cells.TryGetValue(key,out var debt);
                debt.Expected.Merge(actual,fields,debt.Fields);debt.Fields|=fields;
                // A native furniture break changes more than the clicked
                // member. A contrary server image must free those members too.
                if (proof.Removal != null && (fields & proof.Removal.Layer) != 0)
                    debt.SetRemoval(proof.Removal.Layer,removal ?? (removal = new RemovalEvidence(proof.Removal,proof.Body)));
                cells[key]=debt;
                affected|=TaskBuildMatchLayers(fields);
            }
            InvalidateTaskBuildProof(bounds,affected);
        }

        private bool ReadTaskBuildDebt(int x,int y,out TaskBuildDebt debt)
        {
            if(HasTaskBuildPredictions && taskBuildDebts.TryGetValue(TaskBuildRegion(x,y),out var cells))return cells.TryGetValue(TaskBuildCell(x,y),out debt);
            debt=default;return false;
        }
        internal bool TaskBuildTargetPending(int x,int y,ushort fields,bool followLocalValue=false)
        {
            if(!ReadTaskBuildDebt(x,y,out var debt) || (debt.Fields&fields)==0)return false;
            // A distinct next operation (e.g. a hammer cycle or repaint
            // after scraping) can use its exact last local value, not replay
            // an effect after a server correction has invalidated that value.
            return !followLocalValue || (debt.Expected.Difference(TaskBuildValue.Read(x,y))&fields)!=0;
        }
        internal bool TaskBuildPlacementPending(TaskBuildPrediction proof)
        {
            var target=proof.Removal;
            if (target?.Layer==TaskTileBody && ReadTaskBuildDebt(target.X,target.Y,out var debt) &&
                CanContinuePick(target.X,target.Y,debt)) return false;
            if (proof.PlacementFields==TaskWallBody && target==null &&
                WallFillPending(proof.Target.Left,proof.Target.Top,proof.WallSource)) return true;
            return proof.PlacementFields!=0 && TaskBuildBodyPending(proof.Target,proof.PlacementFields);
        }

        // PlaceThing_Walls_FillEmptySpace tests four cardinal holes after
        // writing the centre. Both hands and the zone check must model that
        // same centre wall. Unknown neighbours cannot prove a hole safe.
        internal static bool MayFillWall(int cx,int cy,int x,int y,int type)
        {
            bool Different(int i,int j) => (i!=cx || j!=cy) && TerrainKnown(i,j) && Main.tile[i,j].wall!=type;
            return !TerrainKnown(x,y) || Main.tile[x,y].wall==0 &&
                !Different(x-1,y) && !Different(x+1,y) && !Different(x,y-1) && !Different(x,y+1);
        }
        internal bool WallFillPending(int cx,int cy,Item source)
        {
            if (source==null || source.stack<=1 || !HasTaskBuildPredictions) return false;
            bool Pending(int x,int y) => TaskBuildTargetPending(x,y,TaskWallFields) &&
                MayFillWall(cx,cy,x,y,source.createWall);
            return Pending(cx-1,cy) || Pending(cx+1,cy) || Pending(cx,cy-1) || Pending(cx,cy+1);
        }
        internal bool TaskBuildBodyPending(BlueprintProjectionBounds bounds,ushort fields=TaskTileBody)
        {
            if(!HasTaskBuildPredictions)return false;
            for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++)
                if(TaskBuildTargetPending(x,y,fields))return true;
            return false;
        }
        internal ushort PendingTaskBuildLayers(int x,int y)
        {
            for(int i=0;i<activeTaskBuildCalls.Count;i++)
                if(activeTaskBuildCalls[i].Bounds.Contains(x,y))return 0xfb;
            return ReadTaskBuildDebt(x,y,out var debt)?TaskBuildMatchLayers(debt.Fields):(ushort)0;
        }
        private static ushort TaskBuildMatchLayers(ushort fields) => (ushort)((fields&(TaskActuator|TaskWires))|
            ((fields&TaskTileFields)!=0?1:0)|((fields&TaskWallFields)!=0?2:0));
        private bool TaskBuildNativeBlocksRetirement(BlueprintProjectionPlacement item)
        {
            if(activeTaskBuildCalls.Count==0 || item.Summary==null)return false;
            var bounds=new BlueprintProjectionBounds(item.OriginX,item.OriginY,item.Summary.Width,item.Summary.Height);
            for(int i=0;i<activeTaskBuildCalls.Count;i++)if(MatchIntersects(bounds,activeTaskBuildCalls[i].Bounds))return true;
            return false;
        }
        private void InvalidateTaskBuildProof(BlueprintProjectionBounds bounds,ushort layers)
        {
            // Identical certified values still wake the existing matcher.
            if(layers!=0)using(projectionChanges.BeginMutation(bounds,layers)) { }
        }

        internal bool TaskBuildImageRelevant(BlueprintProjectionBounds image)
        {
            if(!HasTaskBuildPredictions)return false;
            for(int sy=Netplay.GetSectionY(image.Top);sy<=Netplay.GetSectionY(image.Bottom-1);sy++)
                for(int sx=Netplay.GetSectionX(image.Left);sx<=Netplay.GetSectionX(image.Right-1);sx++)
                    if(taskBuildDebts.ContainsKey(TaskBuildSection(sx,sy)))return true;
            return false;
        }
        internal void ReceiveTaskBuildImage(BlueprintProjectionBounds image,byte[] paintFields,object primarySocket)
        {
            if(!HasSession || !HasTaskBuildPredictions || !ReferenceEquals(Netplay.Connection?.Socket,primarySocket))return;
            for(int sy=Netplay.GetSectionY(image.Top);sy<=Netplay.GetSectionY(image.Bottom-1);sy++)
                for(int sx=Netplay.GetSectionX(image.Left);sx<=Netplay.GetSectionX(image.Right-1);sx++)
                {
                    int region=TaskBuildSection(sx,sy);
                    if(!taskBuildDebts.TryGetValue(region,out var cells))continue;
                    int left=Math.Max(image.Left,sx*Main.sectionWidth),top=Math.Max(image.Top,sy*Main.sectionHeight);
                    int right=Math.Min(image.Right,(sx+1)*Main.sectionWidth),bottom=Math.Min(image.Bottom,(sy+1)*Main.sectionHeight);
                    ushort restored=0;
                    for(int x=left;x<right;x++)for(int y=top;y<bottom;y++)
                    {
                        int key=TaskBuildCell(x,y);if(!cells.TryGetValue(key,out var debt))continue;
                        var actual=TaskBuildValue.Read(x,y);
                        ushort difference=debt.Expected.Difference(actual),proven=(ushort)(debt.Fields&~difference);
                        // Match treats body/shape/appearance (and likewise
                        // wall/appearance) as one layer. Do not let a positive
                        // subset of a contradictory image release that layer.
                        if((difference&TaskTileFields)!=0)proven&=unchecked((ushort)~TaskTileFields);
                        if((difference&TaskWallFields)!=0)proven&=unchecked((ushort)~TaskWallFields);
                        if(paintFields!=null)
                        {
                            byte fields=paintFields[(x-image.Left)*image.Height+y-image.Top];
                            if((fields&4)==0 && (debt.Fields&TaskTilePaint)!=0)proven&=unchecked((ushort)~TaskTileFields);
                            if((fields&8)==0 && (debt.Fields&TaskWallPaint)!=0)proven&=unchecked((ushort)~TaskWallFields);
                        }
                        // Evaluate on THIS decoder return, not on a later
                        // Main.tile value. A rejection keeps the guard: a
                        // following 17/79 replay cannot borrow this image.
                        ResolveRemovalImage(ref debt.TileRemoval,debt.Fields,difference,actual.Type!=UInt16.MaxValue,ref proven);
                        ResolveRemovalImage(ref debt.WallRemoval,debt.Fields,difference,actual.Wall!=0,ref proven);
                        ResolveRemovalImage(ref debt.CutterRemoval,debt.Fields,difference,false,ref proven);
                        if(proven==0)continue;
                        debt.Fields&=(ushort)~proven;restored|=TaskBuildMatchLayers(proven);
                        if(debt.Fields==0)cells.Remove(key);else cells[key]=debt;
                    }
                    if(cells.Count==0)taskBuildDebts.Remove(region);
                    InvalidateTaskBuildProof(new BlueprintProjectionBounds(left,top,right-left,bottom-top),restored);
                }
        }
    }
}
