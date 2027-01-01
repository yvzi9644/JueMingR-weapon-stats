using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private enum ScaffoldPhase { Gap, Survey, Place, Work, Return, Done }

        private sealed class ScaffoldCell : TemporaryStep
        {
            internal int Type;
            internal Vector2 Stand;
            internal bool Debit, Echo, Removed, Attempted;
            internal TaskWorldHand Placement;
            internal bool Tower, Bridge, Auxiliary, ReturnOffered, LiftStarted;
            internal int Ordinal;
            internal Point? BlockedAt;
            internal Vector2 Approach,Ground;
            internal ScaffoldCell Previous;
        }

        private sealed class ScaffoldPlan
        {
            internal ScaffoldPhase State;
            internal bool Using => State==ScaffoldPhase.Work;
            internal Point Target;
            internal TileFact Before;
            internal string Operation;
            internal WorldUse Formal;
            internal int FormalType;
            internal int ReachX, ReachY;
            internal int Placed, Confirmed, Removed, Index, Used;
            internal int ReviewedRemovals;
            internal readonly long[] Demand=new long[ScaffoldTypes.Length];
            internal BlueprintWork Survey;
            internal uint? WaitingForPage;
            internal HostBlueprint.ScaffoldReserve Reserve;
            internal Vector2 Base;
            internal int LaneSide, Budget, StartMoves;
            internal int RecoveryStock,RecoveryType,DirtEnd;
            internal bool Exit, Returning, StartedFromPass, OnPass;
            internal Vector2? Bank;
            internal readonly HashSet<int> Assisted=new HashSet<int>();
            internal readonly HashSet<Point> Foundations=new HashSet<Point>();
            internal Point? Failed;
            internal int FailedAtY, FailedAtMove, FailedTool, FailedMode;
            internal (int Platform,int Rope,int Dirt,int Stone) StartStock,FailedStock;
            internal void Reject(BlueprintWork state,Actor actor)
            {
                Failed=Target;
                FailedTool=FormalType;
                FailedMode=actor.Behavior.Navigator.ConstructionMode.Mode;
                // Picking back up our own steps is not a new supply.
                FailedStock=StartStock;
                FailedAtY=(int)(Base.Y/16);
                FailedAtMove=state.Moves;
            }
            internal ScaffoldCell Debt;
            internal IEnumerator<bool> Search;
            // One ledger per order, irrespective of the number of approaches.
            // Index and Cells refer only to the current flight. A replacement
            // search cannot overwrite a paid cell or an unresolved native call.
            internal readonly Dictionary<Point,ScaffoldCell> Seen=new Dictionary<Point,ScaffoldCell>();
            internal readonly SortedSet<ScaffoldCell> Open=new SortedSet<ScaffoldCell>(
                Comparer<ScaffoldCell>.Create((a,b)=>a.StepCell.Y!=b.StepCell.Y ?
                    a.StepCell.Y.CompareTo(b.StepCell.Y) : a.Bridge!=b.Bridge ? a.Bridge ? -1 : 1 :
                    a.Bridge ? b.Ordinal.CompareTo(a.Ordinal) : a.Ordinal.CompareTo(b.Ordinal)));
            // A distant column must not hide the uppermost reachable
            // piece of a different one. Index only supports eligible for
            // collection during the normal descending scan.
            internal readonly Dictionary<int,SortedSet<ScaffoldCell>> Columns=
                new Dictionary<int,SortedSet<ScaffoldCell>>();
            internal readonly HashSet<int> MissedColumns=new HashSet<int>();

            internal void Confirm(ScaffoldCell cell)
            {
                cell.Ordinal=++Confirmed;
                Open.Add(cell);
                Foundations.Add(cell.Ground.ToTileCoordinates());
                if (cell.Bridge || cell.Type==ItemID.Rope) return;
                int x=cell.StepCell.X;
                if (!Columns.TryGetValue(x,out var column))
                    Columns[x]=column=new SortedSet<ScaffoldCell>(Open.Comparer);
                column.Add(cell);
            }

            internal void Retire(ScaffoldCell cell)
            {
                Open.Remove(cell);
                int x=cell.StepCell.X;
                if (Columns.TryGetValue(x,out var column) && column.Remove(cell) && column.Count==0)
                    Columns.Remove(x);
                if (Open.Count==0) Foundations.Clear();
            }

            // Independent platform towers are each their own descent.
            // Once on one, take its next lower link before crossing a
            // shaft again. A solid with a return aid still needs the
            // shared height order, as do bridges and suspended ropes.
            internal ScaffoldCell ContinueDescent(ScaffoldCell removed)
            {
                if (!removed.Removed || OnPass || RecoveryStock!=0 || Columns.Count<2 ||
                    !IndependentTower(removed) || !IndependentTower(Open.Min)) return null;
                var next=removed.Previous;
                return next!=null && IndependentTower(next) &&
                    Columns.TryGetValue(removed.StepCell.X,out var column) && column.Min==next ? next : null;
            }

            private static bool IndependentTower(ScaffoldCell cell) =>
                cell.Tower && cell.Type==ItemID.WoodPlatform && !cell.Bridge && !cell.Auxiliary;

            internal ScaffoldCell Current => State==ScaffoldPhase.Return ? Debt :
                Cells!=null && Index>=0 && Index<Cells.Length ? Cells[Index] : null;
            internal ScaffoldCell[] Cells;
            internal Func<bool> Removing;
            internal uint Started;
            internal bool Home;
#if DEBUG
            internal int Reads,PeakReads;
            private uint frame;
            private int reads;
#endif
            internal bool Read(int x,int y)
            {
#if DEBUG
                if (frame!=Main.GameUpdateCount) { frame=Main.GameUpdateCount; reads=0; }
                Reads++;
                PeakReads=Math.Max(PeakReads,++reads);
#endif
                return CompanionNativeContact.Loaded(x,y);
            }

            internal bool Protects(BlueprintProjectionBounds bounds,Func<bool> removal)
            {
                for(int y=bounds.Top;y<bounds.Bottom;y++)
                for(int x=bounds.Left;x<bounds.Right;x++)
                {
                    var point=new Point(x,y);
                    if (removal!=null && ReferenceEquals(removal,Removing) && Debt?.StepCell==point) continue;
                    if (Foundations.Contains(point)) return true;
                    if (!Seen.TryGetValue(point,out var cell)) continue;
                    // A cleared step releases only the original exposed
                    // wall. Keep the foreground reservation on replacement,
                    // an uncertain hand or a live construction support.
                    if (!cell.Removed && (cell.Attempted || State==ScaffoldPhase.Place && Current==cell) ||
                        cell.Backdrop==0 || !CompanionNativeContact.Loaded(x,y)) return true;
                    var tile=Main.tile[x,y];
                    if (tile.wall!=cell.Backdrop || HostBlueprint.DemolitionLayers(tile)!=HostBlueprint.TaskWallBody)
                        return true;
                }
                return State==ScaffoldPhase.Place && bounds.Contains((int)(Base.X/16),(int)(Base.Y/16));
            }

            internal void ObserveEdit(TaskWorldHand hand,byte[] packet,int start,int length)
            {
                int offset=packet[start]==MessageID.TileManipulation && length>=9 ? 2 :
                    packet[start]==MessageID.PlaceObject && length>=12 ? 1 : 0;
                if (offset==0) return;
                var point=new Point(BitConverter.ToInt16(packet,start+offset),BitConverter.ToInt16(packet,start+offset+2));
                if (!Seen.TryGetValue(point,out var cell) || cell.Prediction==null || cell.Invalid || cell.Removed) return;
                bool first=!cell.Echo && hand!=null && hand==cell.Placement && hand.SentToWorld &&
                    !hand.Cancelled && length+2==cell.Prediction.Length;
                cell.ObserveEdit(packet,start,length,first);
                if (!first || cell.Invalid) return;
                int i=0;
                while (i<length && cell.Prediction[i+2]==packet[start+i]) i++;
                if (i==length) { cell.Echo=true; hand.TileEcho=true; }
            }

            internal void EndSearch(HostBlueprint owner)
            {
                Search?.Dispose();
                Search=null;
                owner.ReleaseTaskProjectionRead(Survey?.Read);
                Survey=null;
                WaitingForPage=null;
                Reserve?.Dispose();
                Reserve=null;
                Array.Clear(Demand,0,Demand.Length);
            }

            internal void Release(HostBlueprint owner)
            {
                EndSearch(owner);
                foreach(var cell in Seen.Values) { cell.Watch?.Dispose(); cell.Watch=null; }
                Removing=null;
            }
        }

        // Only the automatic hammer queries this. Manual edits remain
        // vanilla and invalidate the step through its normal receipt.
        internal static bool ProtectsScaffoldWall(int x,int y)
        {
            var host=CompanionHooks.ConstructionHost;
            var tile=Main.tile[x,y];
            if (host==null || !tile.active()) return false;
            var point=new Point(x,y);
            foreach (var actor in host.actors.Values)
                if (OrderOf(actor)?.Scaffold is ScaffoldPlan plan &&
                    plan.Seen.TryGetValue(point,out var cell) && !cell.Removed && !cell.Invalid &&
                    cell.Backdrop!=0 && cell.Backdrop==tile.wall && ReferenceEquals(cell.Step,tile) &&
                    cell.Placed.Type==tile.type && cell.Watch?.Current==true) return true;
            return false;
        }

        private void RememberScaffoldGap(TaskExecution step,BlueprintWork state)
        {
            if (state.Order.Scaffold?.Open.Count>0) return;
            var plan=ScaffoldGap(step,state);
            if (plan==null) return;
            plan.State=ScaffoldPhase.Gap;
            state.Order.Scaffold=plan;
        }

        private ScaffoldPlan ScaffoldGap(TaskExecution step,BlueprintWork state)
        {
            var work=state.Work;
            var plan=state.Order.Scaffold;
            var body=step.Actor.Body;
            if (work?.Selected==null || work.Removal?.TemporaryOwned!=null ||
                plan!=null && (plan.State!=ScaffoldPhase.Gap && plan.State!=ScaffoldPhase.Work && plan.State!=ScaffoldPhase.Done ||
                    plan.Failed==work.Point && plan.FailedAtMove==state.Moves &&
                    plan.FailedAtY==(int)(body.Bottom.Y/16) && plan.FailedTool==work.Selected.type &&
                    plan.FailedMode==step.Actor.Behavior.Navigator.ConstructionMode.Mode &&
                    !AddedScaffoldStock(plan.FailedStock,ScaffoldStock(step.Actor))) ||
                work.Selected.IsAir || work.Hand!=null || !ActorTileReachReady(body)) return null;
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            int boost=ConstructionReach(body,work.Selected,work.Operation);
            int above=ry+boost+(body.height+15)/16;
            if (body.Bottom.Y/16-work.Point.Y<=above ||
                plan?.State==ScaffoldPhase.Gap && plan.Target.Y<work.Point.Y && ScaffoldTargetCurrent(state,plan)) return null;
            if(plan==null) plan=new ScaffoldPlan();
            plan.Target=work.Point;
            plan.Operation=work.Operation;
            plan.Before=work.Before;
            plan.ReachX=rx+boost;
            plan.ReachY=above;
            plan.Formal=work;
            plan.FormalType=work.Selected.type;
            return plan;
        }

        private bool TryStartScaffold(TaskExecution step,BlueprintWork state)
        {
            var plan=state.Order.Scaffold;
            if (plan?.State!=ScaffoldPhase.Gap || !BeginScaffold(step,state,plan,0)) return false;
            plan.StartedFromPass=true;
            return true;
        }

        private bool BeginScaffold(TaskExecution step,BlueprintWork state,ScaffoldPlan plan,int savings)
        {
            var body=step.Actor.Body;
            if (step.Actor.TaskWorldHand!=null || !ScaffoldDemandCurrent(step.Actor,state,plan) ||
                body.gravDir!=1 || body.mount.Active || body.wet || body.noBuilding ||
                !CompanionNativeContact.ObservedSupport(body) || !ActorTileReachReady(body) ||
                !HasScaffoldStock(step.Actor,plan) || RecoveryPick(step.Actor)<0) return false;
            plan.Budget=savings>0 ? savings : int.MaxValue;
            plan.Base=body.Bottom;
            plan.StartMoves=state.Moves;
            plan.StartStock=ScaffoldStock(step.Actor);
            plan.Started=Main.GameUpdateCount;
            plan.StartedFromPass=false;
            plan.State=ScaffoldPhase.Survey;
            if (state.View!=null)
            {
                Array.Clear(plan.Demand,0,plan.Demand.Length);
                plan.Reserve=new HostBlueprint.ScaffoldReserve(state.Owner,state.Order.Site);
                plan.Survey=new BlueprintWork { Owner=state.Owner,Projection=state.Projection,View=state.View };
            }
            HoldTaskHandPosition(step);
            return true;
        }

        private static bool ScaffoldTargetCurrent(BlueprintWork state,ScaffoldPlan plan)
        {
            var point=plan.Target;
            return state.Order.Site.Current && !state.Order.Site.Completed &&
                CompanionNativeContact.Loaded(point.X,point.Y) && state.Owner.PendingTaskBuildLayers(point.X,point.Y)==0 &&
                !CompanionZones.Current.Has(point.X,point.Y,ZoneKind.Build) &&
                (state.Order.Site.Red==null || !state.Owner.BlueProtects(point.X,point.Y)) &&
                WorldTargetCurrent(plan.Before,new TileFact(Main.tile[point.X,point.Y]),plan.Operation);
        }

        // A surviving tile is not enough. Surveying, defense or even our
        // last placement may have changed the source or effective reach.
        // Never spend a second unit on an unusable workstation. The same
        // formal stack may shrink by confirmed surplus; its remaining
        // demand is protected separately by ScaffoldSlot.
        private bool ScaffoldDemandCurrent(Actor actor,BlueprintWork state,ScaffoldPlan plan)
        {
            var work=plan.Formal;
            var body=actor.Body;
            if (plan.Returning || plan.Exit)
                return state.Order.Site.Current && !state.Order.Site.Completed && RecoveryPick(actor)>=0 &&
                    (plan.Exit || SameTemporaryStep(plan.Debt));
            if (!ScaffoldTargetCurrent(state,plan) || !ActorTileReachReady(body) ||
                !ConstructionPermitted(work) || ConstructionOccupied(actor,work,state.Owner) ||
                !ConstructionSourceCurrent(actor,work,plan.FormalType,state.Owner,out _,checkingDemand:true) ||
                (work.WandSupply.Found ? WandMaterialSlot(actor,work.Selected)<0 :
                    WorldAuxiliarySlot(actor,work.Operation,work.ExpectedPaint,work.ExpectedCoating,out _)==-2))
                return false;
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            int boost=ConstructionReach(body,work.Selected,work.Operation);
            return rx+boost>=plan.ReachX && ry+boost+(body.height+15)/16>=plan.ReachY;
        }

        // A departure lift must be retrievable from the actual bank. Do not
        // reopen a retired selection or strand the worker at the bottom of
        // the very lift which was meant to get them out.
        private bool TryExitScaffold(TaskExecution step,BlueprintWork state,Vector2 landing)
        {
            var actor=step.Actor;
            var body=actor.Body;
            var order=state.Order;
            var plan=order.Scaffold;
            if (!order.Site.Current || order.Site.Red==null || order.Site.Completed ||
                plan?.Bank==landing || plan?.Open.Count>0 || actor.TaskWorldHand!=null ||
                !ActorTileReachReady(body) || !CompanionNativeContact.ObservedSupport(body) ||
                body.Bottom.Y<=landing.Y || body.gravDir!=1 || body.mount.Active || body.wet ||
                body.noBuilding || CompanionZoneMotion.AtFeet(body,landing)) return false;
            int pick=RecoveryPick(actor);
            if (pick<0) return false;
            int jump=(int)(CompanionRouteGrid.JumpRise(actor.Mobility.Observed)/16);
            int rise=(int)Math.Ceiling((body.Bottom.Y-landing.Y)/16);
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            int boost=body.inventory[pick].tileBoost;
            if (jump<2 || rise<=jump || rise>ry+boost ||
                CompanionMotionProbe.TransitLift(body,actor.Mobility,rise*16) ||
                CompanionMotionProbe.TransitMount(body,actor.Mobility.Observed,rise*16).Valid) return false;
            plan=plan ?? new ScaffoldPlan();
            plan.Bank=landing;
            plan.Exit=true;
            plan.Target=landing.ToTileCoordinates();
            plan.ReachY=jump-1;
            plan.ReachX=rx+boost;
            if (!BeginScaffold(step,state,plan,0)) { plan.Exit=false; return false; }
            order.Scaffold=plan;
            return true;
        }

        private bool TryEndScaffold(TaskExecution step,BlueprintWork state)
        {
            var plan=state.Order.Scaffold;
            if (plan?.Using!=true) return false;
            // Another player may have completed the site as our regular
            // hand was being staged. Never treat that receipt as a pick
            // on the last temporary cell.
            if (state.Work?.Hand!=null)
            {
                if (state.Work.Hand.Submitted)
                {
                    if (Main.GameUpdateCount-state.Work.Hand.StagedAt>600)
                        EndTask(step.Actor,step.Job,"partial","未能确认本次用物，已停止施工。");
                    return true;
                }
                CancelWorldUse(step);
            }
            state.Work=null;
            // Back on the original ground a failed handoff is still
            // the same route, even if another column is available.
            if (plan.StartMoves==state.Moves && ScaffoldTargetCurrent(state,plan)) plan.Reject(state,step.Actor);
            ReturnScaffold(step.Actor,plan);
            return true;
        }

        private void ReturnScaffold(Actor actor, ScaffoldPlan plan)
        {
            plan.State=ScaffoldPhase.Return;
            plan.Returning=true;
            plan.Removing=null;
            plan.Debt=null;
            plan.Started=Main.GameUpdateCount;
            SetTaskTravel(actor,null);
        }

        private void ResumeAfterScaffold(Actor actor,BlueprintWork state,ScaffoldPlan plan,bool use)
        {
            var order=state.Order;
            if (use) plan.Used++;
            plan.State=use ? ScaffoldPhase.Work : ScaffoldPhase.Done;
            plan.EndSearch(state.Owner);
            plan.Returning=false;
            plan.Exit=false;
            if (!use)
            {
                plan.RecoveryStock=plan.RecoveryType=0;
                plan.Foundations.Clear();
                // Ordinary terrain can only verify empty after the last
                // support is gone. Do not restart a pass between lifts.
                // A failed approach cannot use the lifetime receipt for
                // a previous flight to keep restarting the whole order.
                if (plan.Removed!=plan.ReviewedRemovals)
                {
                    plan.ReviewedRemovals=plan.Removed;
                    order.Changed=true;
                    order.Verifying=null;
                }
            }
            else if (plan.StartedFromPass)
            {
                order.Verifying=null;
                order.Span=order.Column=order.Layer=order.Excluded=0;
                state.Cells=null;
                state.Index=state.PageX=0;
                state.PageY=state.View==null ? 0 : (state.View.Height-1)/64*64;
            }
            SetTaskTravel(actor,null);
        }

        private bool PumpScaffold(TaskExecution step,BlueprintWork state)
        {
            var plan=state.Order.Scaffold;
            if (plan==null || plan.State==ScaffoldPhase.Gap || plan.State==ScaffoldPhase.Done) return false;
            var actor=step.Actor;
            if (plan.Using) return false;
            if (plan.State==ScaffoldPhase.Survey)
            {
                if (!HasTaskSearchGrant(actor)) return true;
                if (!ScaffoldDemandCurrent(actor,state,plan) ||
                    plan.Reserve?.Current==false || !SurveyScaffold(step,state,plan))
                {
                    plan.EndSearch(state.Owner);
                    plan.Reject(state,actor);
                    plan.Exit=false;
                    plan.State=plan.Returning ? ScaffoldPhase.Return :
                        plan.Open.Count!=0 ? ScaffoldPhase.Work : ScaffoldPhase.Done;
                    SetTaskTravel(actor,null);
                }
                return true;
            }
            if (state.Work?.Hand!=null)
            {
                if (state.Result==null && !state.PendingHandReleased)
                {
                    if (Main.GameUpdateCount-state.Work.Hand.StagedAt>600)
                        EndTask(actor,step.Job,"partial","无法确认脚手架操作，已停止施工。");
                    return true;
                }
                if (state.PendingHandReleased && state.Owner.PendingTaskBuildLayers(state.Work.Point.X,state.Work.Point.Y)!=0 &&
                    Main.GameUpdateCount-state.Work.Hand.StagedAt<=600) return true;
                SettleScaffold(actor,state,plan);
                return true;
            }
            if (actor.TaskWorldHand!=null || actor.TaskTravel?.Temporary==true) return true;
            if (plan.State==ScaffoldPhase.Place) RaiseScaffold(step,state,plan);
            else RecoverScaffold(step,state,plan);
            return true;
        }

        private void SettleScaffold(Actor actor,BlueprintWork state,ScaffoldPlan plan)
        {
            var work=state.Work;
            var cell=plan.Current;
            bool success=state.Result?.State=="succeeded";
            bool released=state.PendingHandReleased;
            state.Work=null;
            state.Result=null;
            state.PendingHandReleased=false;
            plan.Removing=null;
            plan.Started=Main.GameUpdateCount;
            SetTaskTravel(actor,null);
            if (plan.State==ScaffoldPhase.Place)
            {
                cell.Confirmed=success && cell.Debit && (Main.netMode!=1 || cell.Echo) && cell.Placement==work.Hand;
                cell.Placement=null;
                if (!SameTemporaryStep(cell)) { cell.Invalid=true; AbortScaffold(actor,state,plan); return; }
                plan.Index++;
                plan.Confirm(cell);
            }
            else
            {
                var p=cell.StepCell;
                cell.Removed=(success || released) && state.Owner.PendingTaskBuildLayers(p.X,p.Y)==0 &&
                    CompanionNativeContact.Loaded(p.X,p.Y) && !Main.tile[p.X,p.Y].active();
                if (cell.Removed)
                {
                    plan.Removed++;
                    cell.Watch?.Dispose();
                    cell.Watch=null;
                }
                if (cell.Removed) plan.MissedColumns.Clear();
                if (!plan.OnPass || cell.Removed || !SameTemporaryStep(cell)) plan.Retire(cell);
                else cell.BlockedAt=actor.Body.Bottom.ToTileCoordinates();
                plan.Debt=plan.ContinueDescent(cell);
                if (plan.OnPass)
                {
                    plan.OnPass=false;
                    plan.State=ScaffoldPhase.Work;
                    state.Order.Changed|=cell.Removed;
                }
            }
        }

        private string ScaffoldResult(ScaffoldPlan plan,ref string result,Player body=null)
        {
            if (plan==null) return "";
            var held=new List<string>();
            var unknown=new List<string>();
            foreach (var cell in plan.Seen.Values)
            {
                if (!cell.Attempted || cell.Removed) continue;
                string at="("+cell.StepCell.X+","+cell.StepCell.Y+")";
                (SameTemporaryStep(cell) ? held : unknown).Add(at);
            }
            if (held.Count+unknown.Count==0 && plan.Removed==0) return "";
            // A later, ordinary exit can reach real ground after the
            // scaffolding hand finished mid-fall. Recheck at release,
            // before any following or recall can move this worker.
            if (!plan.Home && held.Count+unknown.Count==0 && body!=null && body.active &&
                !body.dead && !body.pulley && CompanionNativeContact.ObservedSupport(body) &&
                CompanionNativeContact.Supported(body,body.position)) plan.Home=true;
            if (result=="succeeded" && (held.Count+unknown.Count!=0 || !plan.Home)) result="partial";
            return (plan.Home ? "已从脚手架撤回。" : "未确认从脚手架撤回。") +
                (held.Count!=0 ? "脚手架剩 "+held.Count+" 格，"+string.Join("、",held)+"。" : "") +
                (unknown.Count!=0 ? "归属或结果未确认 "+unknown.Count+" 格，"+string.Join("、",unknown)+"。" : "") +
                (plan.Removed!=0 ? "已拆除 "+plan.Removed+" 格脚手架。" : "");
        }
    }
}
