using System;
using JueMingR.TerrariaHost.Blueprint;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static bool ContinuousRemoval(TaskWorldHand hand) =>
            hand.Removal?.Region != null && hand.Source != null && !hand.Source.channel && hand.Source.shoot <= 0 &&
            (hand.Operation == "mine" || hand.Operation == "remove_wall");

        // Scan only this tool's reach. Start at the last proven point and
        // wrap once, so a newly open natural wall edge can run backwards.
        // An unfinished local search never consumes the outer span cursor.
        private bool LocalRemoval(Actor actor, BlueprintWork state, ushort layer, int slot, TaskWorldHand prior,
            out HostBlueprint.DemolitionTarget target,out bool pending)
        {
            target = null;
            pending = false;
            var order = state.Order;
            int cursor = prior == null ? order.LocalCursor : 0;
            if (prior == null) order.LocalCursor = 0;
            var region = order.Site.Red;
            var body = actor.Body;
            var item = body.inventory[slot];
            var range = ActorTileReach(body);
            range.GetTileRegion(body,out int left,out int top,out int right,out int bottom,item.tileBoost);
            left = Math.Max(left,region.Bounds.Left);
            right = Math.Min(right,region.Bounds.RightExclusive-1);
            top = Math.Max(top,region.Bounds.Top);
            bottom = Math.Min(bottom,region.Bounds.BottomExclusive-1);
            // A nearby swing can sever the entire working deck while the
            // outer scan still needs it. Keep the local search above the
            // feet when the tool could service that row here or on a jump.
            // This only orders candidates. A real strike still needs native
            // reach and footing approval. The outer scan owns the deck too.
            if (body.gravDir==1 && order.Span<region.Spans.Count)
            {
                int row=region.Spans[order.Span].Y;
                int floor=(int)Math.Round(body.Bottom.Y/16);
                // A nearby stroke may extend the same work face. A lower
                // floor cannot take over an entire ascent just because it
                // is in reach. Only explicit passage work may do that.
                if (row<top) return false;
                if (row<floor) bottom=Math.Min(bottom,row+(body.height+15)/16);
                if (row<floor)
                {
                    // Before stepping off a selected ledge, finish its
                    // reachable part while still level with the exit.
                    // Include the floor only if the active work band is
                    // already in vertical reach without climbing.
                    // A lower body must still preserve the return landing.
                    bool sweepingLip=layer==HostBlueprint.TaskTileBody &&
                        order.Exit is ConstructionExit exit &&
                        !exit.Offered && !exit.Landed && exit.Landing.Y==body.Bottom.Y &&
                        SelectedLanding(body,region,exit.Landing) && CompanionNativeContact.ObservedSupport(body) &&
                        HasLowerWorkFace(actor,order,floor,top,row);
                    bottom=Math.Min(bottom,sweepingLip ? floor : floor-1);
                }
            }
            if (left > right || top > bottom) return false;
            bool Reverse(int row) => order.RedDirection(row)<0;
            int width = right-left+1, total = width*(bottom-top+1), start = 0;
            if (prior != null)
            {
                var p = prior.Point;
                if (p.X >= left && p.X <= right && p.Y >= top && p.Y <= bottom)
                {
                    // A moving pick may reach the lip after the second tile.
                    // For walls, revisit the leading edge only when moving
                    // toward it on the requested row. A swing extending into
                    // another row must not turn that row into a new approach.
                    start=(p.Y-top)*width;
                    bool reopen=prior.Operation=="mine" ? Math.Abs(body.velocity.X)>=.01f :
                        order.Span<region.Spans.Count && p.Y==region.Spans[order.Span].Y &&
                        order.RedDirection(p.Y)*body.velocity.X<=-.01f;
                    if (!reopen)
                        start+=(Reverse(p.Y) ? right-p.X : p.X-left)+1;
                }
            }
            // A reserved row lives only through this search. The next
            // swing sees the new body position and remaining supports.
            int heldRow=-1;
            for (int i=cursor; i<total; i++)
            {
                if (!order.Inspect())
                {
                    // A live swing may end here. Only the planner can wait
                    // across ticks and must recheck its original target.
                    if (prior == null) { order.LocalCursor = i; pending = true; }
                    return false;
                }
                int index = (start+i)%total;
                int y = top+index/width;
                int x = Reverse(y) ? right-index%width : left+index%width;
                // Preserve the next walkable part of this run, including
                // its lip. Resume the outer cursor after the native swing.
                if (prior!=null && StopsAtNextSupport(body,order,x,y)) return false;
                if (y==heldRow) continue;
                if (!region.Contains(x,y) || !CompanionNativeContact.Loaded(x,y) ||
                    (HostBlueprint.DemolitionLayers(Main.tile[x,y]) & layer) == 0 ||
                    !body.IsInTileInteractionRange(x,y,range,item.tileBoost)) continue;
                if (!state.Owner.PlanCrewDemolition(region,x,y,(ushort)~layer,out var next,body,out var denied))
                {
                    // A reserved platform may be reachable from this
                    // intermediate floor but not from the bottom. Finish
                    // the reachable upper run first. Protect the launch
                    // position until the next planning opportunity.
                    if (prior!=null && denied==ConstructionGap.Stance && layer==HostBlueprint.TaskTileBody &&
                        order.Exit is ConstructionExit exit && exit.Landing.Y==y*16 &&
                        Math.Abs(exit.Landing.X-x*16-8)<body.width*.5f+8 &&
                        order.VisitedLip!=exit.Landing.ToTileCoordinates() &&
                        CompanionRouteGrid.Classify(x,y)==CompanionRouteGrid.Platform &&
                        CanRevisitLedge(actor,exit))
                    {
                        order.ReturnLip=new Microsoft.Xna.Framework.Point(x,y);
                        continue;
                    }
                    if (prior!=null && layer==HostBlueprint.TaskTileBody && denied==ConstructionGap.OwnLanding &&
                        HoldExitRow(body,order,x,y)) heldRow=y;
                    continue;
                }
                if (!state.Owner.DemolitionTool(next,body,item)) continue;
                var candidate = RemovalWork(actor.TaskWork.Current,state,next,slot);
                if (!ConstructionPermitted(candidate) || ConstructionOccupied(actor,candidate,state.Owner)) continue;
                if (prior!=null && order.Excluded==0)
                {
                    next=WorkBeforeDrop(actor.TaskWork.Current,state,next,slot,out bool exhausted);
                    if (exhausted) return false;
                }
                // A replacement target or a multi-tile object can also
                // reach into the held row. Check the final removal footprint.
                if (heldRow>=next.Bounds.Top && heldRow<next.Bounds.Bottom) continue;
                if (prior!=null && order.ReturnLip.HasValue && next.Bounds.Bottom*16>body.Bottom.Y) continue;
                target = next;
                return true;
            }
            return false;
        }

        // A long handle may reach a platform well outside the current
        // jump. Compare the horizontal travel available before descending
        // to its level. Only the normal navigator can commit the route.
        private static bool CanRevisitLedge(Actor actor,ConstructionExit exit)
        {
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            if (!motion.Ready || actor.Mobility.AwaitingEquipmentObservation || body.mount.Active ||
                body.gravDir!=1 || !CompanionNativeContact.ObservedSupport(body)) return false;
            float rise=body.Bottom.Y-exit.Landing.Y, apex=CompanionRouteGrid.JumpRise(motion);
            if (rise<=1 || rise>apex) return false;
            float gravity=Math.Max(.02f,Math.Abs(motion.Gravity));
            float frames=motion.JumpHeight+motion.JumpSpeed/gravity+(float)Math.Sqrt(2*(apex-rise)/gravity);
            return Math.Abs(body.Bottom.X-exit.Landing.X)<=frames*motion.Speed;
        }

        // Do not dismantle the only deck below a higher work band.
        // An intermediate floor can take over only within one real
        // jump, with the upper band in reach from that floor.
        // The actual cut must independently pass CanDropFromWork.
        private static bool HasLowerWorkFace(Actor actor,ConstructionOrder order,int floor,int top,int row)
        {
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            if (!motion.Ready || actor.Mobility.AwaitingEquipmentObservation || body.mount.Active) return false;
            int jump=(int)(CompanionRouteGrid.JumpRise(motion)/16);
            int x=(int)(body.Bottom.X/16);
            for (int down=1;down<=jump && top+down<=row;down++)
            {
                int y=floor+down;
                if (!order.Inspect() || !CompanionNativeContact.Loaded(x,y)) return false;
                if (CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Air) return CanStepAlong(body,x,y);
            }
            return false;
        }

        // A swing can sever the only walk back to a landing on the work
        // face. Save this row for the next approach, but still offer the
        // tool the exposed work above and below while it remains in reach.
        // This scan consumes the same inspection allowance. Exhaustion
        // leaves no budget to select a new strike or prove a route.
        private static bool HoldExitRow(Player body,ConstructionOrder order,int x,int y)
        {
            // This strike was refused because walking along the next
            // supports is still productive. Do not use the same swing
            // to cut that path, even when the saved exit is far below.
            // Return to the normal walk-and-cut approach on the next turn.
            if (order.DeferredFooting is Microsoft.Xna.Framework.Point step && step.X==x && step.Y==y &&
                Math.Abs(body.Bottom.Y-y*16)<=1 && body.gravDir==1 &&
                CompanionNativeContact.ObservedSupport(body)) return true;
            var exit=order.Exit;
            if (exit==null || exit.Landed || exit.Offered || body.gravDir!=1 ||
                Math.Abs(body.Bottom.Y-y*16)>1 || Math.Abs(exit.Landing.Y-y*16)>1 ||
                !CompanionNativeContact.ObservedSupport(body) ||
                !SelectedLanding(body,order.Site.Red,exit.Landing)) return false;
            // Check through the nearest column touched by the saved feet.
            // A one-column overlap (including a partial one) is sufficient.
            float half=body.width*.5f;
            int left=(int)Math.Floor((exit.Landing.X-half)/16);
            int right=(int)Math.Ceiling((exit.Landing.X+half)/16)-1;
            int end=Math.Max(left,Math.Min(right,x));
            int side=Math.Sign(end-x), distance=Math.Abs(end-x);
            for (int i=0;i<=distance;i++)
            {
                if (!order.Inspect()) return true;
                if (!CanStepAlong(body,x+i*side,y)) return false;
            }
            return true;
        }

        // A gap breaks a walking run, not the current tool's reach. Offer
        // detached work on this level before losing the last support. Only
        // real tool-admitted alternatives can displace the original target.
        private HostBlueprint.DemolitionTarget WorkBeforeDrop(TaskExecution step,BlueprintWork state,
            HostBlueprint.DemolitionTarget target,int slot,out bool exhausted)
        {
            exhausted=false;
            var body=step.Actor.Body;
            int y=target.Y;
            if (target.Operation!="mine" || target.Bounds.Width!=1 || target.Bounds.Height!=1 ||
                body.mount.Active || body.gravDir!=1 ||
                !UnderFoot(target.Bounds,body,body.Bottom) && !ApproachingLanding(body,target.Bounds) ||
                RunSupport(target.X-1,y) || RunSupport(target.X+1,y)) return target;
            var range=ActorTileReach(body);
            var item=body.inventory[slot];
            range.GetTileRegion(body,out int left,out _,out int right,out _,item.tileBoost);
            left=Math.Max(left,target.Region.Bounds.Left);
            right=Math.Min(right,target.Region.Bounds.RightExclusive-1);
            // A descending edge can be the only work still reachable
            // from this last step. Include its two diagonal neighbours
            // before cutting away the foothold; never mine the landing.
            bool edge=UnderFoot(target.Bounds,body,body.Bottom) && !RunSupport(target.X,y+1);
            for (int row=y;row<=y+(edge ? 1 : 0);row++)
            for (int x=row==y ? left : target.X-1;x<=(row==y ? right : target.X+1);x++)
            {
                if (!state.Order.Inspect()) { exhausted=true; break; }
                if (x==target.X || !target.Region.Contains(x,row) || !CompanionNativeContact.Loaded(x,row) ||
                    !body.IsInTileInteractionRange(x,row,range,item.tileBoost) ||
                    !state.Owner.TryCrewDemolition(target.Region,x,row,(ushort)~target.Layer,out var next,body) ||
                    row!=y && next.Bounds.Left*16<body.position.X+body.width && next.Bounds.Right*16>body.position.X ||
                    UnderFoot(next.Bounds,body,body.Bottom) || ApproachingLanding(body,next.Bounds) ||
                    !state.Owner.DemolitionTool(next,body,item)) continue;
                var work=RemovalWork(step,state,next,slot);
                if (ConstructionPermitted(work) && !ConstructionOccupied(step.Actor,work,state.Owner)) return next;
            }
            return target;
        }

        // Called after this ItemCheck's pre-image was closed. Transfer only
        // the original selection and the same held tool. Proof, position,
        // retry accounting and authority checks belong to the new cell.
        private bool ContinueRemoval(Actor actor, TaskWorldHand hand, bool stripped)
        {
            if (!ContinuousRemoval(hand) || hand.Cancelled || hand.Previous < 0 ||
                hand.NativeAt != Main.GameUpdateCount || actor.DrainingActions || actor.Body.dead ||
                actor.TaskWork?.Current != hand.Execution || actor.TaskWork.Paused || actor.TaskTravel?.Temporary == true ||
                actor.Body.selectedItem != hand.Slot || !ActorTileReachReady(actor.Body) ||
                !(hand.Execution.State is BlueprintWork state) || state.Work?.Hand != hand || !state.Order.Site.Current ||
                !ReferenceEquals(hand.Source,actor.Body.inventory[hand.Slot]) || hand.Source.type != hand.Type ||
                hand.Source.stack != hand.Stack || !ReferenceEquals(state.Work.Inventory,actor.Body.inventory)) return false;
            HostBlueprint.DemolitionTarget next;
            if (stripped)
            {
                if (!state.Owner.TryCrewDemolition(hand.Removal.Region,hand.Point.X,hand.Point.Y,
                    unchecked((ushort)~HostBlueprint.TaskTileBody),out next,actor.Body)) return false;
            }
            else if (!LocalRemoval(actor,state,hand.Removal.Layer,hand.Slot,hand,out next,out _)) return false;
            var work = RemovalWork(hand.Execution,state,next,hand.Slot);
            if (!ConstructionPermitted(work) || ConstructionOccupied(actor,work,state.Owner) ||
                !ConstructionSourceCurrent(actor,work,hand.Type,state.Owner)) return false;

            // Only a still-attached run of the same operation may carry
            // this receipt. A hand working near a hook cannot gain
            // authority over its anchor by continuing a swing.
            var prior=state.Work;
            // Stripping a surface leaves the same selected cell solid.
            // Preserve a live binding across that exact native transform,
            // never across an unrelated substitution or a second hook.
            bool sameAnchor=stripped && work.Point==prior.Point && prior.AnchorTile==prior.Point &&
                prior.Operation=="mine" && work.Removal.Bounds.Equals(prior.Removal.Bounds);
            if (prior.Anchor!=null && (sameAnchor || prior.Operation=="remove_wall" || prior.AnchorTile!=prior.Point))
            {
                if (work.Operation!=prior.Operation || !sameAnchor && work.Point==prior.AnchorTile && work.Operation=="mine" ||
                    !CanWorkFromHook(actor,prior)) return false;
                InheritContact(work,prior);
            }
            if (Main.netMode == 1) state.HasUnconfirmedWork = true;
            else if (!stripped) state.Moves++;
            if (!stripped) state.Order.Changed = true;
            state.Work = work;
            work.Started = Main.GameUpdateCount;
            BindWorldHand(hand.Execution,work,work.Before,hand.Slot,hand.Source,-1,0);
            work.Hand.Previous = hand.Previous;
            work.Hand.InheritedSwing = true;
            BindBlueprintHand(hand.Execution,state);
            return true;
        }
    }
}
