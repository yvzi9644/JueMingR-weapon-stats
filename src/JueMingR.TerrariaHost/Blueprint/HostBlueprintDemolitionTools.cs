using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.TerrariaHost.Tools;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        private DemolitionTarget preparedRemoval, activeRemoval;
        private int removalSlot, blueIndex, blueCell;
        private bool preferBlueRemoval, preferPlacement;
        private ulong nextRemovalSearch;
        private TaskProjectionRead removalRead;
        private BlueprintProjectionPlacement removalOwner;
        private BlueprintProjectionView removalView;
        private BlueprintProjectionBounds removalCore;
        private BlueprintProjectionWindow removalPage;
        private int removalX, removalY;
        private readonly Dictionary<BlueprintProjectionPlacement,(BlueprintProjectionView View,BlueprintProjectionBounds Core,BlueprintProjectionWindow Page)>
            removalPages=new Dictionary<BlueprintProjectionPlacement,(BlueprintProjectionView,BlueprintProjectionBounds,BlueprintProjectionWindow)>();
        private long removalRevision;

        internal bool PlayerWorkingOn(BlueprintProjectionBounds bounds) =>
            activeRemoval != null && MatchIntersects(activeRemoval.Bounds,bounds) ||
            activeBuild != null && MatchIntersects(activeBuild.Target.Bounds,bounds) ||
            HasSession && player.controlUseItem && bounds.Contains(Player.tileTargetX,Player.tileTargetY);

        private void ClearDemolitionSession()
        {
            ClearRedWatches(); ReleaseRemovalPage();
            activeRemoval=preparedRemoval=null;
            refusedRemoval=default;
            demolitionTiles=demolitionSections=demolitionSource=null;
            nextRemovalSearch=0; blueIndex=0; preferBlueRemoval=preferPlacement=false;
        }

        private bool RetainRemoval(Player p) => p != null && ReferenceEquals(p,player) && !p.noBuilding &&
            ControlsEnabled && !WorldActionsBlocked && !State.Active && !HasActiveCaptureWork && !ProjectionEditing &&
            pendingProjection == null && !deletePending && buildTools != null && !buildTools.ManualLeft &&
            buildTools.CanRetainUse(p,false) && !WorldGen.isGeneratingOrLoadingWorld;

        private bool CanRemoveAutomatically(Player p) => RetainRemoval(p) && buildTools.Input.CanRunAutomaticActions;

        private static bool ToolReaches(Player p, Item tool, DemolitionTarget target) =>
            p.IsInTileInteractionRange(target.X,target.Y,TileReachCheckSettings.Simple,
                Math.Min(target.PlayerJointBoost??int.MaxValue,RemovalBoost(p,tool)));

        private void AdvanceDemolition(ulong tick)
        {
            VerifyRedRegions(tick);
            bool red=AutoDemolishEnabled && RedSceneReady && RedRegions.Count!=0;
            bool blue=AutoBuildEnabled && RemoveConflictsEnabled && projectionScene.Count!=0;
            if (!blue || removalRevision!=projectionSceneRevision)
            {
                if (removalOwner!=null || removalPages.Count!=0) ReleaseRemovalPage();
                removalRevision=projectionSceneRevision;
            }
            var p=buildTools?.Player;
            if ((!red && !blue) || !RetainRemoval(p)) { preparedRemoval=null; return; }
            // A non-advancing outer update is not a cancellation. It may
            // retain a proposal but cannot search, consume it or press use.
            if (!buildTools.Input.CanRunAutomaticActions || buildTools.Use.Active) return;
            DiscoverRemoval(p,red,blue);
        }

        private void DiscoverRemoval(Player p,bool red,bool blue)
        {
            // Selection and the outer update can both visit this opportunity.
            // Use the world's clock, not the number of outer Update calls.
            ulong tick=buildTools.Tick;
            if (tick<nextRemovalSearch) return;
            if (preparedRemoval!=null && RemovalEnabled(preparedRemoval) && DemolitionCurrent(preparedRemoval) &&
                DemolitionTool(preparedRemoval,p,p.inventory[removalSlot]) && ToolReaches(p,p.inventory[removalSlot],preparedRemoval) &&
                buildTools.Candidate(p,removalSlot)) return;
            preparedRemoval=null;
            nextRemovalSearch=tick+1;
            if (!RemovalInventory(p,-1,out var reach)) return;
            if (preferBlueRemoval && blue) FindBlueRemoval(p,reach);
            if (preparedRemoval==null && red) FindRedRemoval(p,reach);
            if (preparedRemoval==null && !preferBlueRemoval && blue) FindBlueRemoval(p,reach);
            if (preparedRemoval==null && removalOwner==null) nextRemovalSearch=tick+3;
        }

        private void ReleaseRemovalPage(bool clear=true)
        {
            if (clear) removalPages.Clear();
            ReleaseTaskProjectionRead(removalRead);
            removalRead=null; removalOwner=null; removalView=null; removalPage=null; blueCell=0;
        }

        // The same immutable window transport as companion work. Even before
        // material inventory is published a true obstruction can be removed.
        // Four bounded immutable cores avoid reopening the library every
        // three ticks when a second placement exists. Neither world results
        // nor eligibility survive a pass.
        private void FindBlueRemoval(Player p, BlueprintProjectionBounds reach,int held=-1)
        {
            if (MaterialCatalog==null) return;
            if (removalOwner!=null && (!projectionScene.Contains(removalOwner) || !ReferenceEquals(removalOwner.View,removalView) ||
                removalOwner.OriginX!=removalX || removalOwner.OriginY!=removalY ||
                !MatchIntersects(reach,new BlueprintProjectionBounds(removalX+removalCore.Left,removalY+removalCore.Top,removalCore.Width,removalCore.Height))))
                ReleaseRemovalPage();

            if (removalOwner==null)
            {
                for (int n=0;n<Math.Min(projectionScene.Count,8);n++)
                {
                    if (blueIndex>=projectionScene.Count) blueIndex=0;
                    var owner=projectionScene[blueIndex++];
                    if (!owner.Positioned || !owner.Opened || owner.View==null || !TaskProjectionVersionCompatible(owner)) continue;
                    int left=Math.Max(0,reach.Left-owner.OriginX), top=Math.Max(0,reach.Top-owner.OriginY);
                    int right=Math.Min(owner.View.Width,reach.Right-owner.OriginX), bottom=Math.Min(owner.View.Height,reach.Bottom-owner.OriginY);
                    if (left>=right || top>=bottom) continue;
                    var core=new BlueprintProjectionBounds(left,top,right-left,bottom-top);
                    if (removalPages.TryGetValue(owner,out var retained) && ReferenceEquals(retained.View,owner.View) &&
                        retained.Core.Equals(core)) removalPage=retained.Page;
                    else
                    {
                        removalRead=BeginTaskProjectionRead(owner,owner.View.SourceBounds(core.Expand(18)));
                        if (removalRead==null) continue;
                    }
                    removalOwner=owner; removalView=owner.View; removalCore=core;
                    removalX=owner.OriginX; removalY=owner.OriginY;
                    break;
                }
            }
            if (removalOwner==null) return;
            if (removalRead!=null)
            {
                PollTaskProjectionRead(removalRead);
                if (removalRead.Error!=null) { ReleaseRemovalPage(); return; }
                if (removalRead.Window==null) return;
                if (!removalView.TryApplyWorkCore(removalRead.Window,removalCore,out removalPage,out _))
                { ReleaseRemovalPage(); return; }
                ReleaseTaskProjectionRead(removalRead); removalRead=null;
                if (removalPage.EstimatedBytes<=BuildSourceByteLimit/BuildSourcePartLimit &&
                    (removalPages.Count<BuildSourcePartLimit || removalPages.ContainsKey(removalOwner)))
                    removalPages[removalOwner]=(removalView,removalCore,removalPage);
            }
            removalPoints.Clear();
            for (int i=0;i<removalPage.Cells.Count;i++)
            {
                var cell=removalPage.Cells[i];
                if (!removalCore.Contains(cell.X,cell.Y) || !reach.Contains(cell.X+removalX,cell.Y+removalY)) continue;
                CollectRemovalPoint(cell.X+removalX,cell.Y+removalY,i,(ushort)(BlueprintConstructionTargets.Layers(cell)&3));
            }
            // Budget the full material / object comparisons. Only a completed
            // rejection pass moves the page; preparation is not a hit.
            SelectRemoval(p,held,ref blueCell,24);
            if (preparedRemoval!=null) { blueCell=0; return; }
            if (blueCell>=removalPoints.Count) ReleaseRemovalPage(false);
        }

        private bool RemovalEnabled(DemolitionTarget target) =>
            target.Region!=null ? AutoDemolishEnabled : AutoBuildEnabled && RemoveConflictsEnabled;

        private ToolIntent ChooseConstruction(Player p)
        {
            if (preferPlacement && preparedBuild!=null)
            {
                var normal=ChooseAutomaticBuild(p);
                if (normal!=null) { preferPlacement=false; return normal; }
            }
            // A confirmed red-only scene needs neither an async template
            // nor a material read. Use the first real selection opportunity,
            // after normal tool arbitration and before vanilla ItemCheck.
            if (preparedRemoval==null && AutoDemolishEnabled && RedSceneReady && RedRegions.Count!=0 &&
                !(AutoBuildEnabled && RemoveConflictsEnabled && projectionScene.Count!=0) && CanRemoveAutomatically(p))
                DiscoverRemoval(p,true,false);
            var next=preparedRemoval;
            if (next==null || !CanRemoveAutomatically(p) || !buildTools.Candidate(p,removalSlot)) return ChooseAutomaticBuild(p);
            int slot=removalSlot; var tool=p.inventory[slot];
            bool Current() => RemovalEnabled(next) && CanRemoveAutomatically(p) && ReferenceEquals(p.inventory[slot],tool) &&
                DemolitionCurrent(next) && DemolitionTool(next,p,tool) && ToolReaches(p,tool,next);
            preparedRemoval=null;
            if (!Current()) return ChooseAutomaticBuild(p);
            var intent=new ToolIntent { Kind=ToolKind.Build, Demolition=true, Slot=slot, MaximumConsumption=0, PreciseTarget=true };
            Guid attempt=default;
            TaskBuildPrediction prediction=null;
            bool submitted=false, struck=false, advance=false, damaged=false;
            int priorDamage=0, remaining=Math.Max(tool.useAnimation,tool.useTime)*6+1;
            ulong lookupTick=buildTools.Tick;
            (Vector2, Vector2, Rectangle, float, int, int, int) Cursor() =>
                (Main.MouseWorld,p.position,p.Hitbox,p.gravDir,Player.tileRangeX,Player.tileRangeY,RemovalBoost(p,tool));
            var cursor=Cursor();
            void Aim()
            {
                intent.Target=new Vector2(next.X*16+8,next.Y*16+8);
                attempt=Main.netMode==1 ? Guid.NewGuid() : Guid.Empty;
                prediction=BindDemolitionPrediction(next,attempt);
                if (advance) remaining=Math.Max(tool.useAnimation,tool.useTime)*6+1;
                damaged=advance=false;
            }

            // Selection and sync see the real cursor; ItemCheck already
            // sees our borrowed aim. Sample at most once per world step,
            // before borrowing. Movement can put the proposed point out of
            // reach after lookup. Yield only that check, never hit the old
            // coordinate or retire the whole swing during its cooldown.
            ToolReadiness Refresh()
            {
                if (remaining<=0 || !CanRemoveAutomatically(p) || !RemovalEnabled(next) ||
                    !ReferenceEquals(tool,p.inventory[slot])) return ToolReadiness.Invalid;
                if (tool.shoot>0 || tool.channel) return advance ? ToolReadiness.Invalid : ToolReadiness.Ready;
                if (buildTools.Use.InNativeUse)
                    return advance || !ToolReaches(p,tool,next) ? ToolReadiness.Pending : ToolReadiness.Ready;
                ulong now=buildTools.Tick;
                if (lookupTick==now) return ToolReadiness.Ready;
                lookupTick=now;
                var sample=Cursor();
                // A changing aim can redirect an unstruck proposal, but
                // never scatter real damage among several surviving tiles.
                if (!advance && (damaged || cursor==sample) && Current()) return ToolReadiness.Ready;
                cursor=sample;
                if (!RemovalInventory(p,slot,out var reach)) return ToolReadiness.Invalid;
                if (next.Region!=null) FindRedRemoval(p,reach,slot);
                else FindBlueRemoval(p,reach,slot);
                if (preparedRemoval==null) return ToolReadiness.Invalid;
                activeRemoval=next=preparedRemoval; preparedRemoval=null;
                Aim();
                return ToolReadiness.Ready;
            }
            int Damage()
            {
                int key=p.hitTile.TryFinding(next.X,next.Y,next.Layer==TaskWallBody ? 2 : 1);
                return key<0 ? 0 : p.hitTile.data[key].damage;
            }
            bool Consume(ToolBuildConsumer consumer,Item material,bool wall,bool animation)
            {
                if (!submitted) return false;
                if (consumer==ToolBuildConsumer.Mining && (next.Layer&3)!=0)
                {
                    struck=true; priorDamage=Damage();
                    return true;
                }
                return consumer==ToolBuildConsumer.Cut && next.Layer==TaskTileBody ||
                    consumer==ToolBuildConsumer.HittingWall && next.Layer==TaskWallBody ||
                    consumer==ToolBuildConsumer.Wiring && next.Operation=="cut_wire";
            }
            void Refuse()
            {
                refusedRemoval=(next.X,next.Y,next.Layer);
                buildTools.Use.Cancel();
            }
            void EndCheck()
            {
                if (prediction?.Before!=null) EndTaskBuildNative(prediction);
                if (!submitted) { Refuse(); return; }
                if (!DemolitionCurrent(next))
                {
                    refusedRemoval=default;
                    advance=true;
                    return;
                }
                // Consumer callbacks, not outer updates, distinguish a real
                // missed strike from an ordinary cooldown. Weak blows renew
                // the deadline only on observable damage in vanilla's cache.
                if (struck)
                {
                    if (Damage()<=priorDamage) { Refuse(); return; }
                    damaged=true;
                    remaining=Math.Max(tool.useAnimation,tool.useTime)*6+1;
                }
                else if (--remaining<=0) Refuse();
            }
            Aim();
            intent.Valid=Current;
            intent.Readiness=Refresh;
            intent.TargetRejected=_=>Refuse();
            intent.Admitted=()=> { activeRemoval=next; preferPlacement=true; preferBlueRemoval=next.Region!=null; };
            intent.ResolvedTarget=(x,y)=>x==next.X && y==next.Y;
            intent.NativeBeginning=()=> { struck=false; submitted=prediction==null || BeginTaskBuildNative(prediction,attempt); };
            intent.NativeConsumer=Consume;
            intent.NativeChecked=EndCheck;
            intent.Completed=(started,unknown)=> { if (prediction?.Before!=null) EndTaskBuildNative(prediction); activeRemoval=null; };
            return intent;
        }
    }
}
