using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Taking a stroke during an approach can release the trip before
        // horizontal momentum has dissipated. Only the order knows the
        // edge of this work face. Navigation decides if braking is safe.
        internal static bool NearWorkEdge(TaskTravel travel,Player body,out float edge,out bool placement,out bool building)
        {
            edge=0;
            // A confirmed stroke drops its travel before the next order
            // page. The body can still be coasting below the last row.
            var actor=travel==null ? CompanionHooks.ConstructionHost?.Owned(body) : travel.Attempt?.Actor;
            var state=(travel==null ? actor?.TaskWork?.Current : travel.Attempt)?.State as BlueprintWork;
            // A submitted placement can still be animating after its
            // work item releases. The new deck is a real landing.
            var hand=actor?.TaskWorldHand;
            placement=travel==null && hand?.Operation=="place_tile" && hand.Submitted;
            // A local hold can begin before placement. Only an existing
            // surface, verified by navigation, can receive that stroke.
            building=travel?.LocalHold==true && state?.View!=null && state.Work?.Scaffold!=true &&
                hand?.Operation=="place_tile" && !hand.Cancelled && hand.Execution==travel.Attempt;
            if (travel!=null && (!travel.LocalHold || travel.Temporary) || state?.Order?.Site.Red==null ||
                state.Order.Exit?.Returning==true || state.Work?.Anchor!=null || state.Work?.Scaffold==true)
                return false;
            var bounds=state.Order.Site.Red.Bounds;
            int side=Math.Sign(body.velocity.X);
            edge=(side<0 ? bounds.Left : bounds.RightExclusive)*16;
            float margin=side*(edge-body.Bottom.X);
            return margin>=0 && margin<StationSampleRadius*16;
        }

        private sealed partial class ConstructionOrder
        {
            // A refusal of one particular stand must not condemn a
            // whole side of the site. Share only two exhausted *hands*
            // on a high face, from the same takeoff and with the same
            // reach. A lower, directly usable hook or flight is a new
            // opportunity. Ordinary low work remains in the same pass.
            private Dictionary<(Point Origin,int Side), (BlockedApproach First,BlockedApproach? Second)> climbs;
            private Dictionary<Point,(BlockedApproach First,BlockedApproach? Second)> faces;
            private BlockedApproach? lastReturn, priorReturn;
            private int returnAtMove;
            private float returnVelocityX;

            // A red order can try several hands along a high course.
            // Reuse only an actual retreat to the identical contact at
            // the same speed. A closer or lower hand gets its own try.
            internal bool ReturnedFromFace(Actor actor,WorldUse work,int moves)
            {
                if (Site.Red==null || !(lastReturn is BlockedApproach path) || returnAtMove!=moves ||
                    work.RemovalProgress!=0 || work.Removal.TemporaryOwned!=null) return false;
                var body=actor.Body;
                return body.Bottom==path.Launch && body.velocity.X==returnVelocityX &&
                    work.Point.Y*16==path.To.Y && (work.Point.X*16+8-path.To.X)*returnVelocityX<=0 &&
                    Math.Abs(path.To.X-body.Bottom.X)>work.Arrival.HorizontalRadius*16 &&
                    path.Current(actor,work.Selected,work.Operation) &&
                    DirectHookBlocked(actor,this,work.Point.ToWorldCoordinates());
            }
            internal Point? Opening;
            internal int SiteBottom => Site.Red?.Bounds.BottomExclusive ?? Site.Y+Site.View.Height;

            private Point Face(Point tile,Vector2 from,int reach,float jump)
            {
                // Below the selection, another higher row does not
                // grant a new foundation. Keep the low band in jump
                // reach separate. In the site a new row may open an
                // entirely different shaft and is surveyed normally.
                int level=from.Y>(SiteBottom+1)*16 ?
                    (tile.Y+reach)*16+jump<from.Y ? -2 : -1 : tile.Y/StationSampleRadius;
                return new Point(tile.X/(2*StationSampleRadius),level);
            }

            // Two different departures ending beneath the same high
            // receiver cannot be renewed merely by sliding along its
            // base. The ordinary hand and a direct lift still go first.
            // Do not share a rejection with a newly gained higher floor.
            internal bool ExhaustedFace(Actor actor,WorldUse work) => ExhaustedFace(actor,work,out _);

            internal bool ExhaustedFace(Actor actor,WorldUse work,out bool spentLaunch)
            {
                spentLaunch=false;
                if (faces==null || !TracksAscent(work) || work.RemovalProgress>0) return false;
                if (priorReturn.HasValue && SameApproach(actor,work)) return true;
                if (!faces.TryGetValue(Face(work.Point,actor.Body.Bottom,work.Arrival.VerticalRadius,
                        CompanionRouteGrid.JumpRise(actor.Mobility.Observed)),out var pair) ||
                    !(pair.Second is BlockedApproach next)) return false;
                var body=actor.Body;
                var at=body.Bottom;
                if (body.mount.Active || body.gravDir!=1 || !CompanionNativeContact.ObservedSupport(body) ||
                    at.Y<Math.Min(pair.First.Launch.Y,next.Launch.Y)-16 ||
                    at.Y<=(work.Arrival.Y+work.Arrival.VerticalRadius)*16) return false;
                // Fractional movement along one sloping tile changes Y
                // with X. It does not open a second launch through the
                // same roof. Require two actual starts on this footing.
                spentLaunch=at.Y%16!=0 && (at.Y!=pair.First.Launch.Y || at.Y!=next.Launch.Y) &&
                    at.ToTileCoordinates()==pair.First.Launch.ToTileCoordinates() &&
                    at.ToTileCoordinates()==next.Launch.ToTileCoordinates();
                // A distant receiver beyond horizontal reach cannot
                // become actionable by repeating the same vertical jump.
                // Preserve a new launch, or a landing gained higher up.
                if (Scaffold?.Using!=true && next.Returned &&
                    Vector2.DistanceSquared(at,next.Launch)<=body.width*body.width &&
                    (Math.Abs(work.Point.X*16+8-at.X)>work.Arrival.HorizontalRadius*16 ||
                     pair.First.Returned && Vector2.DistanceSquared(at,pair.First.Launch)<=body.width*body.width))
                    spentLaunch=true;
                return pair.First.Current(actor,work.Selected,work.Operation,pair.First.Launch) &&
                    next.Current(actor,work.Selected,work.Operation,next.Launch);
            }

            // A single step and neighbouring hands can straddle both
            // bucket boundaries. Share only two actual refusals at this
            // entrance, before any work succeeds. A lower hand, a new
            // floor or a different way out still gets its own survey.
            private bool SameApproach(Actor actor,WorldUse work)
            {
                var body=actor.Body;
                var at=body.Bottom;
                var first=priorReturn.Value;
                var last=lastReturn.Value;
                if (first.To==last.To || at.Y!=first.Launch.Y && at.Y!=last.Launch.Y ||
                    at.Y<=(work.Point.Y+work.Arrival.VerticalRadius)*16 || work.Anchor!=null ||
                    body.mount.Active || body.gravDir!=1 || Scaffold?.Using==true ||
                    !(actor.TaskWork?.Current?.State is BlueprintWork active) || returnAtMove!=active.Moves)
                    return false;
                bool Near(BlockedApproach previous)
                {
                    int x=work.Point.X*16+8, y=work.Point.Y*16;
                    return Math.Abs(at.X-previous.Launch.X)<=body.width && Math.Abs(at.Y-previous.Launch.Y)<=16 &&
                        Math.Abs(x-previous.To.X)<=16 && y<=previous.To.Y &&
                        previous.To.Y-y<=work.Arrival.VerticalRadius*16 &&
                        Math.Sign(x-at.X)==Math.Sign(previous.To.X-previous.Launch.X) &&
                        previous.Current(actor,work.Selected,work.Operation,previous.Launch);
                }
                return Near(first) && Near(last) && CompanionNativeContact.ObservedSupport(body);
            }

            private static int SideOf(Point start,int x) =>
                Math.Abs(start.X-x)<=StationSampleRadius ? 0 : Math.Sign(x-start.X);

            private bool TracksAscent(WorldUse work) =>
                work!=null && !work.Scaffold && work.Removal?.TemporaryOwned==null &&
                (work.Removal?.Region!=null && (work.Operation=="mine" || work.Operation=="remove_wall") ||
                Site.Blue!=null && ConstructionPlacement(work) && !work.Placement.HasValue);

            internal void RejectAscent(Actor actor,WorldUse work)
            {
                if (!TracksAscent(work) || work.RemovalProgress!=0 || work.Anchor!=null ||
                    !(work.Arrival?.Launch is Vector2 start) ||
                    work.Arrival.Y+work.Arrival.VerticalRadius>=start.Y/16) return;
                // Within jump reach, an empty survey may miss a takeoff
                // just inside the next hand's range. Keep actual trips and
                // the existing shared deferral for higher courses.
                if (Site.Blue!=null && work.Arrival.Offered.Count==0 && work.Arrival.ReturnedStands==0 &&
                    !work.Arrival.RejectedRoute && actor.TaskTravel==null &&
                    start.Y<=(work.Arrival.Y+work.Arrival.VerticalRadius)*16+CompanionRouteGrid.JumpRise(actor.Mobility.Observed)) return;
                var origin=start.ToTileCoordinates();
                var key=(origin,SideOf(origin,work.Point.X));
                var next=new BlockedApproach(actor,work,null,this,start);
                var at=actor.Body.Bottom;
                if (Site.Blue!=null && work.Arrival.RejectedRoute && Math.Abs(at.Y-start.Y)<=16 &&
                    Math.Abs(at.X-start.X)<=actor.Body.width && CompanionNativeContact.ObservedSupport(actor.Body) &&
                    actor.TaskWork?.Current?.State is BlueprintWork active)
                {
                    priorReturn=returnAtMove==active.Moves ? lastReturn : null;
                    lastReturn=next;
                    returnAtMove=active.Moves;
                }
                if (Site.Red!=null)
                {
                    // Record the return, not the offer's starting point.
                    // The survey can end on a different shelf. An empty
                    // survey or a stationary landing proves no such turn.
                    if (work.Arrival.ReturnedStands>0 && (next.To.X-at.X)*actor.Body.velocity.X<0 &&
                        at.Y>(work.Point.Y+work.Arrival.VerticalRadius)*16 &&
                        CompanionNativeContact.ObservedSupport(actor.Body) &&
                        actor.TaskWork?.Current?.State is BlueprintWork red)
                    {
                        lastReturn=new BlockedApproach(actor,work,null,this,at);
                        returnAtMove=red.Moves;
                        returnVelocityX=actor.Body.velocity.X;
                    }
                    if (climbs==null) climbs=new Dictionary<(Point,int),(BlockedApproach,BlockedApproach?)>();
                    if (!climbs.TryGetValue(key,out var pair) ||
                        !pair.First.Current(actor,work.Selected,work.Operation,start))
                        climbs[key]=(next,null);
                    else if (pair.First.To==next.To) climbs[key]=(next,pair.Second);
                    else climbs[key]=(pair.First,next);
                }
                if (faces==null) faces=new Dictionary<Point,(BlockedApproach,BlockedApproach?)>();
                var bucket=Face(work.Point,start,work.Arrival.VerticalRadius,CompanionRouteGrid.JumpRise(actor.Mobility.Observed));
                if (!faces.TryGetValue(bucket,out var old) ||
                    !old.First.Current(actor,work.Selected,work.Operation,old.First.Launch)) faces[bucket]=(next,null);
                else if (!old.First.SameEndpoints(next)) faces[bucket]=(old.First,next);
            }

            internal bool RepeatsAscent(Actor actor,Item tool,HostBlueprint.DemolitionTarget target,bool exactOnly=false)
            {
                if (climbs==null || target.Operation!="mine" && target.Operation!="remove_wall") return false;
                var body=actor.Body;
                var at=body.Bottom.ToTileCoordinates();
                if (!climbs.TryGetValue((at,SideOf(at,target.X)),out var pair) ||
                    !pair.First.Current(actor,tool,target.Operation) || body.mount.Active || body.gravDir!=1 ||
                    !CompanionNativeContact.ObservedSupport(body)) return false;
                if ((int)(pair.First.To.X/16)==target.X && pair.First.To.Y==target.Y*16) return true;
                if (!(pair.Second is BlockedApproach other) || !other.Current(actor,tool,target.Operation)) return false;
                if ((int)(other.To.X/16)==target.X && other.To.Y==target.Y*16) return true;
                if (exactOnly) return false;
                var motion=actor.Mobility.Observed;
                float rise=body.Bottom.Y-target.Y*16-body.height;
                int reach=StationSampleRadius+Math.Max(0,ConstructionReach(body,tool,target.Operation));
                // A vertical impulse is an alternative only if its
                // column can put the hand in horizontal range. Otherwise
                // every tile behind the same wall buys another jump.
                if (Math.Abs(at.X-target.X)<=reach &&
                    (rise<=reach*16 || CompanionMotionProbe.TransitLift(body,actor.Mobility,rise-reach*16) ||
                     CompanionMotionProbe.TransitMount(body,motion,rise-reach*16).Valid)) return false;
                // A nominal range through rock is not a new hook shot.
                // A clear, occupied receiver can instead be tried once.
                if (motion.HookRange>0 && rise<=motion.HookRange+CompanionRouteGrid.JumpRise(motion) &&
                    CompanionMobilityGeometry.HookAnchorAt(body,body.Center,
                        new Vector2(target.X*16+8,target.Y*16+8),motion.HookType,motion.HookRange,false) &&
                    CanSettleUnderHook(body,new Point(target.X,target.Y),target.Bounds) &&
                    CompanionMotionProbe.ClearTransfer(body.Bottom,
                        new Vector2(target.X*16+8,target.Y*16+16+body.height),body.width,body.height)) return false;
                return true;
            }
        }

        // The upper cursor remains the owner throughout a passage cut.
        // Return the first obstruction or offer an actual intermediate
        // landing. The normal approach still prices tool, hook and scaffold.
        private bool ApproachUpperFace(TaskExecution step,BlueprintWork state,
            HostBlueprint.DemolitionTarget target,int slot,out HostBlueprint.DemolitionTarget passage)
        {
            passage=null;
            var actor=step.Actor;
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            var order=state.Order;
            if (!motion.Ready || body.gravDir!=1 || body.mount.Active || body.wet || body.pulley ||
                actor.TaskWorldHand!=null || actor.TaskTravel!=null || actor.Mobility.LiveHook(body) ||
                !ActorTileReachReady(body) || !CompanionNativeContact.ObservedSupport(body)) return false;
            var range=ActorTileReach(body);
            range.GetRanges(out int rx,out int ry);
            int boost=ConstructionReach(body,body.inventory[slot],target.Operation);
            float rise=body.Bottom.Y-ConstructionHandEdge(body,target.Y,ry+boost);
            if (rise<=0) return false;
            bool lift=CompanionMotionProbe.TransitLift(body,actor.Mobility,rise) ||
                CompanionMotionProbe.TransitMount(body,motion,rise).Valid;
            if (lift && CompanionMotionProbe.ClearTransfer(body.Bottom,body.Bottom-new Vector2(0,rise),body.width,body.height)) return false;
            int center=(int)(body.Center.X/16);
            int floor=(int)Math.Round(body.Bottom.Y/16);
            int side=target.X<center ? -1 : 1;
            float apex=CompanionRouteGrid.JumpRise(motion);
            int jump=(int)(apex/16);
            if (body.width<=32 && jump>=3 && body.velocity==Vector2.Zero && floor*16==body.Bottom.Y)
            {
                // A low ceiling can itself be the next takeoff. Look only at
                // the worker's column and shoulders, and only if those feet
                // bring this tool within a jump of the upper job. Do not cut
                // the ceiling merely because this page ran out of inspections.
                // Bound this local survey to five columns by the station
                // radius. Longer routes still belong to ordinary travel.
                int highest=Math.Min(jump,StationSampleRadius);
                int lowest=(int)Math.Ceiling((rise-apex)/16);
                if (!lift && lowest>0 && lowest<=highest && Math.Abs(center-target.X)<=rx+boost+2)
                {
                    for (int h=highest;h>=lowest;h--)
                    for (int i=0;i<5;i++)
                    {
                        int x=center+side*AlternatingOffset(i);
                        if (Math.Abs(x-target.X)>rx+boost) continue;
                        if (!order.Inspect()) return true;
                        if (!RunSupport(x,floor-h)) continue;
                        var feet=new Vector2(x*16+8,(floor-h)*16);
                        if (!CompanionMotionProbe.ClearTransfer(feet,feet-new Vector2(0,rise-h*16),body.width,body.height) ||
                            !OpenTakeoff(body,feet)) continue;
                        var work=RemovalWork(step,state,target,slot);
                        if (!order.RepeatsApproach(actor,work,feet)) return ApproachLedge(work,feet);
                    }
                }
                // A lower step can still lead to a longer staircase. Both
                // shoulders may require cutting an actual selected obstacle.
                for (int n=0;n<2;n++,side=-side)
                {
                    int x=center+side*2;
                    int y=floor-2;
                    if (!order.Inspect() || !RunSupport(x,y)) continue;
                    var feet=new Vector2((x+(side>0 ? 1 : 0))*16,y*16);
                    var work=RemovalWork(step,state,target,slot);
                    if (order.RepeatsApproach(actor,work,feet) || CompanionZoneMotion.AtFeet(body,feet)) continue;
                    if (!ClearStep(step,state,feet,out var cut)) continue;
                    if (cut!=null) { passage=cut; return true; }
                    return ApproachLedge(work,feet);
                }
            }

            bool ApproachLedge(WorldUse work,Vector2 feet)
            {
                work.Arrival=ConstructionApproach(actor,state,work);
                work.Started=Main.GameUpdateCount;
                state.Work=work;
                state.MaterialType=work.Selected.type;
                OfferPerch(actor,state,feet,null);
                order.Perch.Intermediate=true;
                return true;
            }

            // Inspect the launch shaft, not the entire site. A long clear
            // run can be covered by scaffold segments or ordinary travel.
            int left=body.Hitbox.Left/16,right=(body.Hitbox.Right-1)/16;
            // A first lift may be vetoed by a plant or a slope at
            // ankle height. Clear just that obstruction as ordinary
            // selected work. Keep the footing and flat ledges intact.
            if (floor*16==body.Bottom.Y && body.velocity==Vector2.Zero &&
                order.Scaffold?.Failed!=null && order.Scaffold.FailedAtY==floor)
            {
                for (int x=left-1;x<=right+1 && order.Inspect();x++)
                {
                    int y=floor-1;
                    if (!CompanionNativeContact.Loaded(x,y)) continue;
                    var tile=Main.tile[x,y];
                    if (!tile.nactive() || tile.slope()==0 && !tile.halfBrick() && !Main.tileCut[tile.type] ||
                        !PassageCut(step,state,x,y,out var ankle)) continue;
                    passage=ankle;
                    return true;
                }
            }
            int top=(int)(body.Top.Y/16)-1;
            // Clearing a foot obstruction can spend the last part of
            // the survey allowance. Recheck the working end of this
            // shaft first, so that a new page cannot replace a local
            // opening with a speculative trip to the far outer cursor.
            if (order.Opening is Point mouth)
            {
                order.Opening=null;
                if (mouth.X>=left && mouth.X<=right && mouth.Y<=top && mouth.Y>target.Y &&
                    order.Inspect() && CompanionRouteGrid.Classify(mouth.X,mouth.Y)==CompanionRouteGrid.Solid &&
                    PassageCut(step,state,mouth.X,mouth.Y,out var prior))
                {
                    passage=prior;
                    order.Opening=mouth;
                    return true;
                }
            }
            for (int y=top;y>target.Y && y>=top-Math.Max(jump,(int)(motion.HookRange/16)+jump);y--)
            for (int x=left;x<=right;x++)
            {
                if (!order.Inspect()) return false;
                if (CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Solid) continue;
                // A nearby plain lip can be crossed without digging.
                if (y<=target.Y+1 && Math.Abs(x-target.X)<=1) return false;
                if (!PassageCut(step,state,x,y,out var face)) return false;
                order.Opening=new Point(x,y);
                passage=face;
                return true;
            }
            return false;
        }

        // A platform permits a vertical jump. A solid ledge needs a side
        // lane wide enough for the worker. Navigation owns actual takeoff,
        // air steering and landing; these checks never grant a mining hand.
        private static bool OpenTakeoff(Player body,Vector2 feet)
        {
            for (int i=0;i<3;i++)
            {
                float x=feet.X+AlternatingOffset(i)*(body.width*.5f+8+1);
                if (CompanionMotionProbe.ClearTransfer(body.Bottom,new Vector2(x,feet.Y),body.width,body.height) &&
                    CompanionMotionProbe.SupportedRunUp(body,x)) return true;
            }
            return false;
        }

        private bool ClearStep(TaskExecution step,BlueprintWork state,Vector2 feet,
            out HostBlueprint.DemolitionTarget cut)
        {
            cut=null;
            var body=step.Actor.Body;
            int left=(int)Math.Min(body.Hitbox.Left,feet.X-body.width*.5f)/16;
            int right=(int)(Math.Max(body.Hitbox.Right,feet.X+body.width*.5f)-1)/16;
            int floor=(int)(feet.Y/16);
            int top=(int)(feet.Y-body.height-16)/16;
            for (int y=floor-1;y>=top;y--)
            for (int x=left;x<=right;x++)
            {
                if (!state.Order.Inspect()) return false;
                byte kind=CompanionRouteGrid.Classify(x,y);
                if (kind==CompanionRouteGrid.Unknown || CompanionZones.Current.Has(x,y,ZoneKind.Move) ||
                    Main.tile[x,y].liquid!=0) return false;
                if (kind!=CompanionRouteGrid.Solid) continue;
                if (!PassageCut(step,state,x,y,out var face)) return false;
                if (cut==null) cut=face;
            }
            return true;
        }

        private static bool NeedsStaging(Actor actor,BlueprintWork state,WorldUse work,ArrivalSearch area)
        {
            var body=actor.Body;
            if (work.Scaffold || work.Removal?.TemporaryOwned!=null || work.RemovalProgress!=0 ||
                state.Order.Exit?.Landed==true || body.gravDir!=1 || body.mount.Active ||
                !CompanionNativeContact.ObservedSupport(body)) return false;
            int floor=(int)Math.Round(body.Bottom.Y/16),rise=floor-area.Y-area.VerticalRadius;
            var motion=actor.Mobility.Observed;
            if (rise<=0 || CompanionMotionProbe.TransitLift(body,actor.Mobility,rise*16) ||
                CompanionMotionProbe.TransitMount(body,motion,rise*16).Valid) return false;
            // A nearby higher landing can serve the same tool without
            // spending inventory. Confirm travel before relying on it.
            int center=(int)(body.Center.X/16),jump=(int)(CompanionRouteGrid.JumpRise(motion)/16);
            for (int y=floor-jump;y<=Math.Min(floor-Math.Max(1,jump-2),floor-rise+jump);y++)
            for (int i=0;i<5;i++)
            {
                int x=center+AlternatingOffset(i);
                if (!state.Order.Inspect()) break;
                if (!RunSupport(x,y)) continue;
                // The centre of a platform against a wall can put
                // two pixels of the body into that wall. Test the
                // launch-side edge too, as the footing search does.
                var edge=new Vector2((x+(x<center ? 1 : 0))*16,y*16);
                if (CanStepAlong(body,x,y) || !CompanionZoneMotion.AtFeet(body,edge) &&
                    CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body,edge),body.width,body.height))
                    return false;
            }
            return true;
        }

        // No implicit permission from an enclosing rectangle, or from
        // owning a movement item. Only a real single-cell foreground task
        // can displace the outer cursor while preparing a passage.
        private bool PassageCut(TaskExecution step,BlueprintWork state,int x,int y,out HostBlueprint.DemolitionTarget face)
        {
            var actor=step.Actor;
            if (!state.Owner.TryCrewDemolition(state.Order.Site.Red,x,y,unchecked((ushort)~HostBlueprint.TaskTileBody),
                    out face,actor.Body) || face.Bounds.Width!=1 || face.Bounds.Height!=1 || face.Operation!="mine") return false;
            int slot=RemovalSlot(actor,state.Owner,face,out _);
            if (slot<0 || state.Order.RepeatsAscent(actor,actor.Body.inventory[slot],face,true)) return false;
            var work=RemovalWork(step,state,face,slot);
            return ConstructionPermitted(work) && !ConstructionOccupied(actor,work,state.Owner);
        }
    }
}
