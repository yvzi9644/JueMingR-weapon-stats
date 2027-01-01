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
        private bool TryPriceScaffold(TaskExecution step,BlueprintWork state,int savings)
        {
            var actor=step.Actor;
            var body=actor.Body;
            var order=state.Order;
            if (order.Exit?.Landed==true || state.Work?.Hand!=null || actor.TaskTravel!=null ||
                actor.TaskWorldHand!=null || state.HasUnconfirmedWork || body.mount.Active || body.gravDir!=1 ||
                body.wet || body.noBuilding || !HasTaskSearchGrant(actor) ||
                !CompanionNativeContact.ObservedSupport(body)) return false;
            var plan=ScaffoldGap(step,state);
            if (plan==null || !BeginScaffold(step,state,plan,savings)) return false;
            order.Scaffold=plan;
            state.Work=null;
            return true;
        }

        // Only a real ItemCheck placement may create ownership. On guests
        // the packet is captured BEFORE TrySend, even if transport fails.
        internal static void CaptureScaffold(Actor actor,byte[] packet)
        {
            var hand=actor.TaskWorldHand;
            if (hand?.Submitted!=true || hand.Cancelled || hand.NativeAt!=Main.GameUpdateCount ||
                !(hand.Execution.State is BlueprintWork state) || state.Work?.Scaffold!=true ||
                hand!=state.Work.Hand || hand.Execution!=actor.TaskWork?.Current ||
                packet!=null && (!BlueprintWorldSend(hand,packet) || !ScaffoldPacketPoint(hand,packet))) return;
            var plan=state.Order.Scaffold;
            if (plan.State!=ScaffoldPhase.Place) return;
            var cell=plan.Cells[plan.Index];
            if (hand.Point!=cell.StepCell) return;
            var tile=Main.tile[hand.Point.X,hand.Point.Y];
            if (packet!=null) CompanionPendingSteps.Predict(hand.Point);
            if (!tile.nactive()) return;
            plan.Seen[cell.StepCell]=cell;
            cell.Placement=hand;
            CaptureStep(cell,state.Owner,tile,hand.CreatedTile,packet);
            if (!cell.Invalid) plan.Placed++;
        }

        private static bool ScaffoldPacketPoint(TaskWorldHand hand,byte[] packet)
        {
            int offset=packet[2]==MessageID.TileManipulation ? 4 : 3;
            return BitConverter.ToInt16(packet,offset)==hand.Point.X && BitConverter.ToInt16(packet,offset+2)==hand.Point.Y;
        }

        private static void RecordScaffoldDebit(Actor actor,TaskWorldHand hand)
        {
            if (hand.NativeAt!=Main.GameUpdateCount || hand.Cancelled || !(hand.Execution.State is BlueprintWork state) ||
                state.Work?.Scaffold!=true || state.Work.Hand!=hand || state.Order.Scaffold.State!=ScaffoldPhase.Place) return;
            var plan=state.Order.Scaffold;
            var cell=plan.Cells[plan.Index];
            var slot=actor.Body.inventory[hand.Slot];
            cell.Debit=hand.Stack==1 ? slot.IsAir && hand.Source.IsAir :
                slot==hand.Source && slot.type==hand.Type && slot.stack==hand.Stack-1;
        }

        private bool ScaffoldReady(Actor actor,BlueprintWork state,ScaffoldPlan plan,ScaffoldCell cell,Item item)
        {
            var p=cell.StepCell;
            var body=actor.Body;
            return OrderOf(actor)==state.Order && plan.State==ScaffoldPhase.Place && plan.Cells[plan.Index]==cell &&
                plan.Reserve?.Current!=false && ScaffoldDemandCurrent(actor,state,plan) &&
                !body.mount.Active && !body.wet && body.gravDir==1 && !body.noBuilding &&
                item.type==cell.Type && StepPriority(item)>0 && ScaffoldSlot(actor,plan,cell)>=0 &&
                RecoveryPick(actor)>=0 && ScaffoldSpace(state,plan,cell,false) &&
                !CheckReservedFooting(new BlueprintProjectionBounds(p.X,p.Y,1,1),body,out _,placingStep:body) &&
                state.Owner.CompanionAttachment(p.X,p.Y,item,false) && Collision.EmptyTile(p.X,p.Y);
        }

        private static bool ScaffoldPressCurrent(TaskWorldHand hand)
        {
            if (!(hand.Execution.State is BlueprintWork state) || state.Work==null) return true;
            if (!state.Work.Scaffold && hand.Removal?.TemporaryOwned==null) return true;
            var actor=hand.Execution.Actor;
            var host=CompanionHooks.ConstructionHost;
            if (host==null || state.Work.Hand!=hand || !host.WorldHandCurrent(actor,hand)) return false;
            if (!state.Work.Scaffold) return true;
            if (Player.tileTargetX!=hand.Point.X || Player.tileTargetY!=hand.Point.Y ||
                actor.Body.autoPaint || actor.Body.autoActuator) return false;
            var plan=state.Order.Scaffold;
            if (!host.ScaffoldPassage(actor.Body,plan)) return false;
            plan.Current.Attempted=true;
            return true;
        }

        // A trip is a request to the existing navigator. No waypoint, item
        // request or planned height is an actual landing or rope attachment.
        private bool AtScaffold(Actor actor,ScaffoldPlan plan,int index) =>
            AtScaffold(actor,plan,index<0 ? null : plan.Cells[index],plan.Base);

        private bool AtScaffold(Actor actor,ScaffoldPlan plan,ScaffoldCell cell,Vector2 ground)
        {
            var body=actor.Body;
            var goal=cell?.Stand ?? ground;
            var rope=cell?.Type==ItemID.Rope;
            // UseRope brakes within 18 px. Aim through the next link on
            // descent and verify the actual head has crossed it before use.
            if (rope && plan.State==ScaffoldPhase.Return) goal.Y+=22;
            if (body.pulley && cell==null && Math.Abs(body.Bottom.X-goal.X)<=8)
                goal.X+=Math.Sign(plan.Cells[0].Stand.X-plan.Cells[0].StepCell.X*16-8)*20;
            if (Math.Abs(body.Bottom.X-goal.X)<=15 && Math.Abs(body.Bottom.Y-goal.Y)<=(rope ? 17 : .5f) &&
                (rope ? body.pulley && (int)body.Center.X/16==cell.StepCell.X :
                    !body.pulley && CompanionNativeContact.ObservedSupport(body) && Math.Abs(body.velocity.X)<.2f))
                return true;
            if (actor.TaskTravel==null || actor.TaskTravel.Feet!=goal || actor.TaskTravel.LocalHold)
                SetTaskTravel(actor,new TaskTravel { Feet=goal,Name="施工脚手架" });
            return false;
        }

        private void RaiseScaffold(TaskExecution step,BlueprintWork state,ScaffoldPlan plan)
        {
            var actor=step.Actor;
            var body=actor.Body;
            if (TravelFailed(actor,state.Order,plan.Started,180) || !ScaffoldDemandCurrent(actor,state,plan) ||
                plan.Index>0 && !SameTemporaryStep(plan.Cells[plan.Index-1]))
            { AbortScaffold(actor,state,plan); return; }
            if (plan.Index==plan.Cells.Length)
            {
                if (plan.Exit)
                {
                    var bank=plan.Bank.Value;
                    if (body.Bottom.Y>bank.Y+.5f || !CompanionNativeContact.ObservedSupport(body) ||
                        Math.Abs(body.Bottom.X-bank.X)>15)
                    {
                        if (actor.TaskTravel?.Feet!=bank)
                            SetTaskTravel(actor,new TaskTravel { Feet=bank,Name="工地出口" });
                        return;
                    }
                    plan.Used++;
                    plan.Exit=false;
                    ReturnScaffold(actor,plan);
                    return;
                }
                if (!AtScaffold(actor,plan,plan.Index-1)) return;
                if (plan.Returning) { plan.Used++; plan.EndSearch(state.Owner); ReturnScaffold(actor,plan); }
                else ResumeAfterScaffold(actor,state,plan,true);
                return;
            }
            var cell=plan.Current;
            var p=cell.StepCell;
            plan.Seen[p]=cell;
            int slot=ScaffoldSlot(actor,plan,cell);
            if (slot<0 || plan.Reserve?.Current==false) { AbortScaffold(actor,state,plan); return; }
            var item=body.inventory[slot];
            // A level extension can start above several paid lifts.
            // The previous contact, not its ordinal, distinguishes it.
            bool lift=cell.Tower && cell.Approach.Y!=p.Y*16 && cell.Type!=ItemID.Rope;
            if (lift && actor.TaskTravel?.LiftWindow==true)
            {
                if (body.Bottom.Y>p.Y*16 || body.velocity.Y>=0) return;
            }
            else
            {
                if (plan.Index==0 || cell.Type!=ItemID.Rope || !body.IsInTileInteractionRange(p.X,p.Y,ActorTileReach(body),item.tileBoost+body.blockRange))
                {
                    if (!AtScaffold(actor,plan,plan.Index-1)) return;
                }
                if (!FreeHand(body)) return;
                if (!ScaffoldPassage(body,plan)) { AbortScaffold(actor,state,plan); return; }
                if (lift)
                {
                    if (Math.Abs(body.velocity.X)>.01f) return;
                    // The worker has reached actual support and stopped.
                    // A long approach must not exhaust the follow-up jump
                    // before takeoff. Repeated lifts on this cell share it.
                    if (!cell.LiftStarted)
                    {
                        cell.LiftStarted=true;
                        plan.Started=Main.GameUpdateCount;
                    }
                    SetTaskTravel(actor,new TaskTravel { Feet=new Vector2(body.Bottom.X,p.Y*16-8),
                        Name="施工脚手架",LiftWindow=true });
                    return;
                }
            }
            // A finished approach may still reserve the old edge under
            // the worker's toes. Release the trip before asking for the
            // next cell, while retaining all other players' reservations.
            if (cell.Bridge && !lift) SetTaskTravel(actor,null);
            if (!FreeHand(body) || !ScaffoldReady(actor,state,plan,cell,item) ||
                !body.IsInTileInteractionRange(p.X,p.Y,ActorTileReach(body),item.tileBoost+body.blockRange)) return;
            var work=state.Work=new WorldUse { Point=p,Operation="place_tile",Before=new TileFact(Main.tile[p.X,p.Y]),
                Placement=new Rectangle(p.X,p.Y,1,1),Scaffold=true,ObjectReady=()=>ScaffoldReady(actor,state,plan,cell,item) };
            PinConstructionSource(work,actor,slot);
            SetTaskTravel(actor,null);
            AdvanceWorldUse(step,work,item.type,0);
            BindBlueprintHand(step,state);
            if (work.Hand==null) state.Work=null;
        }

        private void AbortScaffold(Actor actor,BlueprintWork state,ScaffoldPlan plan)
        {
            plan.Reject(state,actor);
            plan.Exit=false;
            plan.EndSearch(state.Owner);
            ReturnScaffold(actor,plan);
        }

        private bool ScaffoldOwned(Actor actor,BlueprintWork state,ScaffoldPlan plan,ScaffoldCell cell)
        {
            var p=cell.StepCell;
            if (OrderOf(actor)!=state.Order || plan.State!=ScaffoldPhase.Return || plan.Debt!=cell ||
                !SameTemporaryStep(cell) || !ScaffoldSpace(state,plan,cell,true)) return false;
            var bounds=new BlueprintProjectionBounds(p.X,p.Y,1,1);
            var area=new Rectangle(p.X*16,p.Y*16,16,16);
            // A worker can stand on a lower link with the torso inside
            // an upper platform. Mining that pass-through tile is legal.
            // EmptyTile also checks NPCs, so keep that protection when
            // excluding exactly this worker from the body overlap.
            bool crossing=cell.Type==ItemID.WoodPlatform && actor.Body.Hitbox.Intersects(area);
            if (crossing)
            {
                for (int i=0;i<Main.maxNPCs;i++)
                    if (Main.npc[i].active && Main.npc[i].Hitbox.Intersects(area)) return false;
            }
            else if (!Collision.EmptyTile(p.X,p.Y,ignoreTiles:true)) return false;
            foreach (var other in Main.player)
            {
                if (other==null || !other.active || other.dead) continue;
                if (other!=actor.Body && UnderFoot(bounds,other,CompanionNativeContact.Feet(other)) ||
                    (!crossing || other!=actor.Body) && other.Hitbox.Intersects(area) ||
                    other!=actor.Body && other.pulley && (int)other.Center.X/16==p.X) return false;
            }
            if (!actor.Body.pulley) return CompanionNativeContact.ObservedSupport(actor.Body);
            int head=(int)(actor.Body.position.Y-8)/16;
            if (cell.Type!=ItemID.Rope || head<=p.Y || (int)actor.Body.Center.X/16!=p.X) return false;
            return plan.Seen.TryGetValue(new Point(p.X,head),out var grip) && SameTemporaryStep(grip);
        }

        // A descent may erase the last way back into the authorized
        // area. Pay down a spent upper section while passing it or via
        // one short detour, without interrupting a formal hand. A reserved
        // second lift still services its original column after the work.
        private bool TryRecoverOnPass(TaskExecution step,BlueprintWork state)
        {
            var actor=step.Actor;
            var body=actor.Body;
            var order=state.Order;
            var plan=order.Scaffold;
            var red=order.Site.Red;
            if (state.Work!=null || actor.TaskTravel!=null || actor.TaskWorldHand!=null ||
                red==null || actor.Mobility.LiveHook(body) || state.HasUnconfirmedWork || plan.Open.Count==0 ||
                plan.RecoveryStock>0 || order.Span>=red.Spans.Count) return false;
            if (plan.Columns.Count==0 || !ActorTileReachReady(body) ||
                !CompanionNativeContact.ObservedSupport(body) || !FreeHand(body) ||
                !HasTaskSearchGrant(actor) || !order.Inspect()) return false;
            int pick=RecoveryPick(actor);
            if (pick<0) return false;
            var range=ActorTileReach(body);
            int boost=body.inventory[pick].tileBoost;
            range.GetRanges(out int rx,out int ry);
            var feet=body.Bottom.ToTileCoordinates();
            int sweep=red.Spans[order.Span].Y;
            ScaffoldCell cell=null,detour=null;
            for(int x=feet.X-rx-boost-1;x<=feet.X+rx+boost+1;x++)
            {
                if (!plan.Columns.TryGetValue(x,out var column)) continue;
                var next=column.Min;
                var p=next.StepCell;
                // Leave a landing within upward hand range of the
                // unfinished layer. An adjacent descending column may
                // already be on its last reachable visit.
                int reserve=next.Tower && next.Type==ItemID.WoodPlatform ? Math.Max(0,ry+boost-1) : 0;
                bool last=column.Count==plan.Open.Count;
                if (p.Y>sweep+reserve)
                {
                    if (reserve==0 || !last) continue;
                    // Finish a short tail when its real base still gives
                    // the current work band a normal jump-and-tool window.
                    // Each step must independently pass the live fall test.
                    int floor=column.Max.StepCell.Y+1;
                    int lift=ry+boost+(body.height+15)/16+(int)(CompanionRouteGrid.JumpRise(actor.Mobility.Observed)/16);
                    if (floor-sweep>lift || !plan.Read(x,floor) || !ScaffoldAnchor(Main.tile[x,floor]) ||
                        plan.Seen.ContainsKey(new Point(x,floor))) continue;
                }
                if (next.BlockedAt==feet || !SameTemporaryStep(next)) continue;
                if (body.IsInTileInteractionRange(x,p.Y,range,boost))
                {
                    if (cell==null || p.Y<cell.StepCell.Y) cell=next;
                }
                else if (next.Tower && !next.ReturnOffered &&
                    body.Bottom.Y+(last ? reserve*16 : 0)>=next.Stand.Y &&
                    body.Bottom.Y-next.Stand.Y<=(ry+boost)*16+CompanionRouteGrid.JumpRise(actor.Mobility.Observed))
                    detour=next;
            }
            if (cell==null)
            {
                // Before descending out of reach, a spent upper landing
                // can be one ordinary jump beyond the tool. Offer that
                // short detour once, never a second construction chain.
                if (detour==null) return false;
                cell=detour;
                cell.ReturnOffered=true;
                plan.Started=Main.GameUpdateCount;
                plan.State=ScaffoldPhase.Return;
                plan.OnPass=true;
                plan.Debt=cell;
                SetTaskTravel(actor,new TaskTravel { Feet=cell.Stand,Name="施工脚手架" });
                return true;
            }
            plan.Debt=cell;
            plan.State=ScaffoldPhase.Return;
            plan.OnPass=true;
            if (RequestScaffoldRemoval(step,state,plan,cell)) return true;
            cell.BlockedAt=feet;
            plan.OnPass=false;
            plan.Debt=null;
            plan.Removing=null;
            plan.State=ScaffoldPhase.Work;
            return false;
        }

        private void RecoverScaffold(TaskExecution step,BlueprintWork state,ScaffoldPlan plan)
        {
            var actor=step.Actor;
            var body=actor.Body;
            if (plan.Open.Count==0)
            {
                plan.Home=!body.pulley && CompanionNativeContact.ObservedSupport(body) &&
                    !plan.Seen.ContainsKey(body.Bottom.ToTileCoordinates());
                if (plan.Home || TravelFailed(actor,state.Order,plan.Started,240)) ResumeAfterScaffold(actor,state,plan,false);
                else AtScaffold(actor,plan,-1);
                return;
            }
            var cell=plan.Debt=plan.Debt ?? plan.Open.Min;
            var p=cell.StepCell;
            if (!SameTemporaryStep(cell) || TravelFailed(actor,state.Order,plan.Started,plan.OnPass ? 120u : 240u))
            {
                if (plan.OnPass)
                {
                    plan.OnPass=false;
                    plan.Removing=null;
                    plan.Debt=null;
                    plan.State=ScaffoldPhase.Work;
                    SetTaskTravel(actor,null);
                    return;
                }
                if (!SameTemporaryStep(cell)) cell.Invalid=true;
                else if (cell.Tower && !cell.Bridge) plan.MissedColumns.Add(p.X);
                plan.Removing=null;
                SetTaskTravel(actor,null);
                plan.Retire(cell);
                plan.Debt=null;
                plan.Started=Main.GameUpdateCount;
                return;
            }
            if (!FreeHand(body)) return;
            int pick=RecoveryPick(actor);
            if (pick<0)
            {
                if (plan.OnPass) { plan.OnPass=false; plan.Debt=null; plan.State=ScaffoldPhase.Work; }
                else { plan.Open.Clear(); plan.Columns.Clear(); }
                return;
            }
            bool reach=body.IsInTileInteractionRange(p.X,p.Y,ActorTileReach(body),body.inventory[pick].tileBoost);
            // A timed-out route to this column does not buy a new
            // wait for each adjacent link. Retain the full receipt in
            // Seen. A reachable lower link or actual removal reopens it.
            if (!plan.OnPass && cell.Tower && !cell.Bridge && !reach && plan.MissedColumns.Contains(p.X))
            {
                plan.Retire(cell);
                plan.Debt=null;
                plan.Started=Main.GameUpdateCount;
                return;
            }
            // A vertical solid column cannot be reclimbed from its base.
            // Resolve its highest unpaid link first. A new connection has
            // to serve that confirmed link and descend on its own lower
            // links. Do not transfer the same debt to another column.
            if (!reach && !plan.OnPass && cell.Tower && !cell.Auxiliary && body.Bottom.Y>(p.Y+1)*16 &&
                CompanionNativeContact.ObservedSupport(body) && Math.Abs(body.velocity.X)<.01f &&
                !body.mount.Active && !body.wet && state.Order.Site.Current &&
                !plan.Assisted.Contains(p.X) && ActorTileReachReady(body))
            {
                ActorTileReach(body).GetRanges(out int rx,out int ry);
                int lift=ry+body.inventory[pick].tileBoost+(body.height+15)/16;
                if (body.Bottom.Y>(p.Y+lift)*16 && cell.Type!=ItemID.WoodPlatform &&
                    cell.Type!=ItemID.Rope && !CompanionMotionProbe.TransitLift(body,actor.Mobility,body.Bottom.Y-p.Y*16) &&
                    !CompanionMotionProbe.TransitMount(body,actor.Mobility.Observed,body.Bottom.Y-p.Y*16).Valid &&
                    actor.Mobility.Observed.HookRange<(body.Bottom.Y-p.Y*16))
                {
                    plan.Assisted.Add(p.X);
                    plan.Target=p;
                    plan.ReachX=rx+body.inventory[pick].tileBoost;
                    plan.ReachY=lift;
                    plan.Removing=null;
                    if (BeginScaffold(step,state,plan,0)) return;
                }
            }
            if (cell.Bridge && cell.Approach.Y==p.Y*16)
            {
                var stand=cell.Approach;
                if (Math.Abs(stand.X-body.Bottom.X)>12 || body.Bottom.Y!=stand.Y || Math.Abs(body.velocity.X)>.1f)
                {
                    if (actor.TaskTravel==null || actor.TaskTravel.Feet!=stand)
                        SetTaskTravel(actor,new TaskTravel { Feet=stand,Name="施工脚手架" });
                    return;
                }
            }
            else if (!cell.Tower || cell.Type==ItemID.Rope)
            {
                var stand=cell.Previous;
                if (cell.Type==ItemID.Rope)
                {
                    ActorTileReach(body).GetRanges(out _,out int ry);
                    if (cell.Ground.Y/16-p.Y<=ry+body.inventory[pick].tileBoost+(body.height+15)/16) stand=null;
                }
                if (!AtScaffold(actor,plan,stand,cell.Ground)) return;
            }
            else if (!reach)
            {
                if (actor.TaskTravel==null || actor.TaskTravel.Feet!=cell.Stand)
                    SetTaskTravel(actor,new TaskTravel { Feet=cell.Stand,Name="施工脚手架" });
                return;
            }
            // At the very edge a subpixel contact can hide the lower
            // link from the integer fall test. A trailing toe can also
            // overhang the next shaft. Step inward on the actual platform
            // before checking the descent, keeping the same deadline.
            if (cell.Tower && cell.Type==ItemID.WoodPlatform && body.Bottom.Y==p.Y*16 &&
                CompanionNativeContact.ObservedSupport(body))
            {
                if (actor.TaskTravel is TaskTravel shift && shift.FootingShift!=0 && body.velocity.X!=0) return;
                float overlap=Math.Min(body.position.X+body.width-p.X*16,(p.X+1)*16-body.position.X);
                // On a level bridge the previous plank is our actual
                // landing. A toe on the next plank is no reason to move
                // onto it and start another trip before lifting it.
                bool onDeck=cell.Bridge && cell.Approach.Y==p.Y*16 && cell.Previous!=null &&
                    SameTemporaryStep(cell.Previous);
                if (!onDeck && overlap>0 && overlap<Math.Max(1,body.width-16) && body.velocity==Vector2.Zero)
                {
                    int side=Math.Sign(p.X*16+8-body.Bottom.X);
                    if (ShiftClear(body,side*3))
                    {
                        SetTaskTravel(actor,new TaskTravel { Feet=body.Bottom+new Vector2(side*3,0),
                            Name="施工脚手架",LocalHold=true,FootingShift=side });
                        return;
                    }
                }
            }
            // A completed return trip must release its destination before
            // we can ask to remove the very step we just reached. Keep
            // travelling while still falling through hand range.
            if (!body.pulley && !CompanionNativeContact.ObservedSupport(body)) return;
            SetTaskTravel(actor,null);
            RequestScaffoldRemoval(step,state,plan,cell);
        }

        private bool RequestScaffoldRemoval(TaskExecution step,BlueprintWork state,ScaffoldPlan plan,ScaffoldCell cell)
        {
            var actor=step.Actor;
            var p=cell.StepCell;
            if (plan.Removing==null) plan.Removing=()=>ScaffoldOwned(actor,state,plan,cell);
            if (!state.Owner.TryTemporaryRemoval(p.X,p.Y,plan.Removing,out var target,actor.Body) ||
                RemovalSlot(actor,state.Owner,target,out bool reachable)<0 || !reachable ||
                !ActorTileReachReady(actor.Body)) return false;
            // A temporary pick cannot advance the red work cursor or
            // clear its accumulated neighbouring-work search.
            var order=state.Order;
            var layer=order.Layer;
            var cursor=order.LocalCursor;
            PlanRemoval(step,state,target);
            order.Layer=layer;
            order.LocalCursor=cursor;
            if (state.Work?.Hand!=null) return true;
            state.Work=null;
            return false;
        }
    }
}
