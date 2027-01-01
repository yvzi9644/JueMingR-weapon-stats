using System;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // A hand may neither interrupt a hook ascent nor cut the runway
        // ahead of the next stroke. Travel belongs to the existing navigator.
        // The edge survives arrival only to bound this run's inherited swing.
        private sealed class ConstructionApproachTrip
        {
            internal TaskTravel Travel;
            internal uint Started;
            internal Point? Edge;
            internal bool Intermediate { get; set; }
            internal int Sign, Hook;
        }

        // A ledge that cannot be mined from below can itself be the way up.
        // The normal footing filter quite correctly rejects it as a mining
        // stance. Request arrival only, then replan the hand from real feet.
        private bool TryPerchWork(Actor actor,BlueprintWork state,WorldUse work,ArrivalSearch area,
            bool onlySupport=false,bool supportChecked=false)
        {
            var body=actor.Body;
            var mobility=actor.Mobility.Observed;
            int y=area.Y;
            float rise=body.Bottom.Y-y*16;
            if (state.Order.Site.Red==null || state.Order.Exit?.Landed==true ||
                work.Operation!="mine" && work.Operation!="remove_wall" ||
                body.gravDir!=1 || body.mount.Active || !mobility.Ready || mobility.HookRange<=0 ||
                mobility.Wet || mobility.Pulley || mobility.GrappleAttached || mobility.GrappleInFlight ||
                rise<=CompanionRouteGrid.JumpRise(mobility) ||
                !CompanionNativeContact.ObservedSupport(body)) return false;
            // Preserve a low exposed contact while the higher work is
            // still in reach from it. A wall hand has no mining authority
            // over that support, even with a combination tool.
            if (!supportChecked && rise>CompanionRouteGrid.JumpRise(mobility)+area.VerticalRadius*16 &&
                TryWorkFromSupport(actor,state,work,area)) return true;
            if (onlySupport || work.Operation!="mine") return false;
            // When the upper lip itself is a free deck, the normal
            // perch can deliver the worker above it. Reserve a vertical
            // hanging cut for an obstructed shaft while climbing.
            if (CompanionRouteGrid.Classify(area.X,y)==CompanionRouteGrid.Solid && !CanStepAlong(body,area.X,y) &&
                rise>CompanionRouteGrid.JumpRise(mobility)+area.VerticalRadius*16 &&
                Math.Abs(body.Center.X-area.X*16-8)<=body.width &&
                CompanionMobilityGeometry.HookAnchorAt(body,body.Center,work.Point.ToWorldCoordinates(),
                    mobility.HookType,mobility.HookRange,false) &&
                !state.Order.RepeatsApproach(actor,work,new Vector2(area.X*16+8,y*16),true) &&
                OfferPerch(actor,state,new Vector2(area.X*16+8,y*16),work.Point)) return true;
            // Beyond a grounded shot, keep the actual exposed target as
            // a receiver for the navigator's launch-and-hook offer. Only
            // a confirmed attachment can turn that trip into a mining hand.
            bool launch=rise>mobility.HookRange+body.height;
            // A one-hit tool can use an ordinary work stance as soon
            // as we enter its range. Do not turn that arrival into a
            // longer ascent to the exact hook tip merely because the
            // tip would also be in range after taking off.
            if (launch && mobility.WingAbilities &&
                HostBlueprint.DemolitionHits(body,work.Selected,work.Removal)==1)
            {
                ActorTileReach(body).GetRanges(out _,out int handY);
                float workRise=body.Bottom.Y-ConstructionHandEdge(body,y,
                    handY+ConstructionReach(body,work.Selected,work.Operation));
                if (CompanionMotionProbe.TransitLift(body,actor.Mobility,workRise)) return false;
            }
            if (launch && !CompanionMotionProbe.CanReachLaunch(body,actor.Mobility,new Vector2(area.X*16+8,y*16+8)))
                return false;
            bool Open(int x,int side) => CompanionRouteGrid.Classify(x+side,y)==CompanionRouteGrid.Air &&
                CompanionRouteGrid.Classify(x+2*side,y)==CompanionRouteGrid.Air;
            Vector2? perch=null;
            // Under a two-thick lip, the exposed hook point can be one
            // row below a genuine landing on the top. Keep those distinct.
            if (state.Order.Inspect() && CompanionRouteGrid.Classify(area.X,y-1)==CompanionRouteGrid.Solid &&
                CompanionRouteGrid.Classify(area.X,y+1)==CompanionRouteGrid.Air &&
                TryFooting(body,mobility,area,new Point(area.X,y-1),out var upper,out _) &&
                !CompanionZoneMotion.AtFeet(body,upper)) perch=upper;
            for (int i=0;i<=2*area.HorizontalRadius;i++)
            {
                int x=area.X+((i&1)==0 ? i/2 : -(i+1)/2);
                if (!state.Order.Inspect()) break;
                if (!WorldGen.InWorld(x,y,5)) continue;
                bool platform=x==work.Point.X && CompanionRouteGrid.Classify(x,y)==CompanionRouteGrid.Platform &&
                    Main.tile[x,y].type==TileID.Platforms;
                if (!platform && CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Solid ||
                    x!=work.Point.X && !Open(x,-1) && !Open(x,1) ||
                    !TryFooting(body,mobility,area,new Point(x,y),out var feet,out _) ||
                    CompanionZoneMotion.AtFeet(body,feet)) continue;
                // A permanent bank within reach is better than a step
                // we would have to break underneath ourselves.
                if (!state.Order.Site.Red.Contains(x,y) && ConstructionStance(actor,state,work,feet,true))
                { perch=feet; break; }
                if (launch && !mobility.WingAbilities && x==work.Point.X &&
                    work.Removal?.Bounds.Width==1 && work.Removal.Bounds.Height==1 &&
                    CompanionRouteGrid.Classify(x,y+1)==CompanionRouteGrid.Air)
                { perch=feet; break; }
                if (!perch.HasValue) perch=feet;
            }
            // A blocked landing above the work face need not disqualify
            // a real hanging tool use below it. This goal reserves the
            // contact itself. Only a bound projectile can receive it.
            if (perch.HasValue && state.Order.RepeatsApproach(actor,work,perch.Value)) perch=null;
            Point? face=null;
            if (!perch.HasValue)
            {
                var top=new Vector2(area.X*16+8,y*16);
                var aim=top+new Vector2(0,8);
                if (work.Removal?.Bounds.Width!=1 || work.Removal.Bounds.Height!=1 ||
                    work.Point!=new Point(area.X,y) || CompanionZoneMotion.AtFeet(body,top) ||
                    state.Order.RepeatsApproach(actor,work,top,true) ||
                    !launch && !CompanionMobilityGeometry.HookAnchorAt(body,body.Center,aim,
                        mobility.HookType,mobility.HookRange,false)) return false;
                face=work.Point;
                perch=top;
            }
            return OfferPerch(actor,state,perch.Value,face);
        }

        // Only a candidate for the existing navigation/hand arbitration.
        // Consider up to three columns and one tool depth. The navigator
        // still checks the shot, body sweep, launch and actual attachment.
        private bool TryWorkFromSupport(Actor actor,BlueprintWork state,WorldUse work,ArrivalSearch area)
        {
            var region=work.Removal?.Region;
            if (region==null || work.Removal.Bounds.Width!=1 || work.Removal.Bounds.Height!=1) return false;
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            ActorTileReach(body).GetRanges(out _,out int ry);
            int depth=Math.Min(6,ry+ConstructionReach(body,work.Selected,work.Operation)-1);
            // The first exposed face may be several layers below a
            // perfectly legal mining target. Preserve that face while the
            // same hand can still work above it.
            for (int i=0;i<3;i++)
            {
                int x=area.X+AlternatingOffset(i);
                for (int d=depth;d>=(work.Operation=="mine" ? 1 : -1);d--)
                {
                    int y=area.Y+d;
                    if (!region.Contains(x,y)) continue;
                    if (!state.Order.Inspect()) return false;
                    if (CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Solid ||
                        CompanionRouteGrid.Classify(x,y+1)!=CompanionRouteGrid.Air ||
                        CompanionRouteGrid.Classify(x,y+2)!=CompanionRouteGrid.Air ||
                        CompanionRouteGrid.Classify(x,y+3)!=CompanionRouteGrid.Air ||
                        CompanionZones.Current.Has(x,y,ZoneKind.Build) || state.Owner.BlueProtects(x,y) ||
                        state.Owner.PendingTaskBuildLayers(x,y)!=0) continue;
                    var top=new Vector2(x*16+8,y*16);
                    var aim=top+new Vector2(0,8);
                    var pose=top+new Vector2(0,16+body.height);
                    // A two-cell diagonal can admit a hook directly
                    // above the body but not at the tile's exact centre.
                    // Check a real in-column position first. Navigation
                    // still owns the shot, pull and all clearance tests.
                    if (Math.Abs(body.Bottom.X-pose.X)<8 &&
                        !CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body,pose),body.width,body.height))
                        pose.X=body.Bottom.X;
                    if (!ConstructionStance(actor,state,work,pose,true) ||
                        !CompanionMobilityGeometry.HookAnchorAt(body,body.Center,aim,motion.HookType,motion.HookRange,false) ||
                        !CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body,pose),body.width,body.height) ||
                        state.Order.RepeatsApproach(actor,work,top,true)) continue;
                    return OfferPerch(actor,state,top,new Point(x,y));
                }
            }
            return false;
        }

        private bool OfferPerch(Actor actor,BlueprintWork state,Vector2 feet,Point? face)
        {
            // Only a hanging offer needs this return. Standing on a
            // solid deck is a separate option. At most one shaft per
            // offer (support or target) uses the normal drop horizon.
            if (face is Point anchor && !CanSettleUnderHook(actor.Body,anchor,state.Work.Removal.Bounds)) return false;
            SetTaskTravel(actor,new TaskTravel { Feet=feet,HookFace=face,Name="作业地点" });
            state.Order.Perch=new ConstructionApproachTrip
                { Travel=actor.TaskTravel,Started=Main.GameUpdateCount,Hook=actor.Mobility.Observed.HookType };
            return true;
        }

        // The platform classification also includes the tops of tables.
        // Only a real flat platform can extend an ordinary walk-and-cut run.
        private static bool RunSupport(int x,int y)
        {
            var kind=CompanionRouteGrid.Classify(x,y);
            if (kind!=CompanionRouteGrid.Solid && kind!=CompanionRouteGrid.Platform) return false;
            var tile=Main.tile[x,y];
            return (kind==CompanionRouteGrid.Solid || tile.type==TileID.Platforms) &&
                !tile.halfBrick() && tile.slope()==0 && !Main.tileSand[tile.type];
        }

        // A shaped lip may be the first block we cut from the next stand.
        // It need not be a flat destination itself. Only keep it when the
        // adjacent tile offers a real place to step before giving up height.
        private static bool CanStepAlong(Player body,int x,int y)
        {
            if (!RunSupport(x,y)) return false;
            var feet=new Vector2(x*16+8,y*16);
            return !CompanionZoneMotion.AtFeet(body,feet) &&
                CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body,feet),body.width,body.height);
        }

        private static bool RunEdge(int x,int y) =>
            CompanionRouteGrid.Classify(x,y)==CompanionRouteGrid.Solid || RunSupport(x,y);

        private static bool StopsAtNextSupport(Player body,ConstructionOrder order,int x,int y) =>
            order.Perch?.Edge is Point edge && y==edge.Y && Math.Abs(body.Bottom.Y-y*16)<=1 &&
            (x-(int)(body.Bottom.X/16))*order.Perch.Sign>=0;

        // The first real pick can be on the far end of a long, high
        // course. From outside, check one hand's width of the nearer end
        // before sending the worker across the site. Empty margins are not
        // work. The normal cursor must still admit the tool and the stroke.
        private bool NearerRemovalEdge(Actor actor,BlueprintWork state,
            HostBlueprint.DemolitionTarget target,Item tool)
        {
            var order=state.Order;
            var body=actor.Body;
            if (target.Operation!="mine" || order.Excluded!=0 || !ActorTileReachReady(body)) return false;
            var span=target.Region.Spans[order.Span];
            int sign=order.RedDirection(span.Y);
            if (sign>0 ? body.Hitbox.Left<span.RightExclusive*16 : body.Hitbox.Right>span.Left*16) return false;
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            int boost=ConstructionReach(body,tool,target.Operation);
            float rise=body.Bottom.Y-ConstructionHandEdge(body,span.Y,ry+boost);
            if (rise<=0) return false;
            // Only an ascent into hand range justifies reversing the whole
            // order. A hook anchor alone may still require a second tower.
            // The approach to each actual job keeps its ordinary hook options.
            var motion=actor.Mobility.Observed;
            bool lift=(CompanionMotionProbe.TransitLift(body,actor.Mobility,rise) ||
                CompanionMotionProbe.TransitMount(body,motion,rise).Valid) &&
                CompanionMotionProbe.ClearTransfer(body.Bottom,body.Bottom-new Vector2(0,rise),body.width,body.height);
            if (!lift) return false;
            int edge=sign>0 ? span.RightExclusive-1 : span.Left;
            int reach=rx+boost;
            for (int n=0;n<reach;n++)
            {
                int x=edge-sign*n;
                if ((x-target.X)*sign<=2*reach || !order.Inspect()) break;
                if (CompanionZones.Current.Has(x,span.Y,ZoneKind.Build) ||
                    !state.Owner.TryCrewDemolition(target.Region,x,span.Y,0,out var near,body)) continue;
                return near.Operation=="mine" && state.Owner.DemolitionTool(near,body,tool);
            }
            return false;
        }

        // Start from the scan edge, even if we are already standing in
        // the middle of this span. Walk one hand range along intact floor
        // before cutting behind us. Never move off the end or assume a drop
        // is safe. The last support still goes through CanDropFromWork.
        private bool AdvanceAlongSupport(Actor actor,BlueprintWork state,Point edge,int boost)
        {
            var order=state.Order;
            var body=actor.Body;
            if (order.Exit?.Landed==true || order.Excluded!=0 ||
                body.gravDir!=1 || body.mount.Active || Math.Abs(body.Bottom.Y-edge.Y*16)>1 ||
                !CompanionNativeContact.ObservedSupport(body) ||
                !RunEdge(edge.X,edge.Y)) return false;
            var red=order.Site.Red;
            int side=order.RedDirection(edge.Y);
            // The first cell can be the only tile under an overhanging
            // foot. Its neighbour proves there is a real, tool-admitted
            // stroke to make. Revisit the protected lip from the new stand.
            bool revisit=order.Column>0 && order.DeferredFooting is Point old &&
                old.Y==edge.Y && old.X==edge.X-side &&
                body.Hitbox.Left<(old.X+1)*16 && body.Hitbox.Right>old.X*16 &&
                RunEdge(old.X,old.Y);
            if (revisit) edge.X-=side;
            if (order.Perch?.Edge==edge) return false;
            int here=(int)(body.Bottom.X/16);
            int ahead=(here-edge.X)*side;
            if (ahead < -1) return false;
            ActorTileReach(body).GetRanges(out int reach,out _);
            // Leave the rear edge in the active pick's horizontal reach.
            // A longer handle does not extend our verified walking route.
            reach=Math.Max(1,reach+Math.Min(0,boost));
            if (!order.HasRoom(Math.Max(reach,ahead))) return false;
            int steps=0,connected=0;
            for (int d=1;d<=Math.Max(reach,ahead);d++)
            {
                int x=edge.X+d*side;
                if (!order.Inspect() || !red.Contains(x,edge.Y) || !CanStepAlong(body,x,edge.Y)) break;
                if (d<=reach) steps=d;
                connected=d;
            }
            // A disconnected floor at the same height is not this run.
            if (ahead>connected) return false;
            var goal=new Vector2((edge.X+steps*side)*16+8,edge.Y*16);
            // A stopped pick must not immediately request the same walk
            // across a hazard that interrupted its previous stroke.
            float advance=(goal.X-body.Bottom.X)*side;
            if (steps==0 || advance>=12 && !DryWalkingLane(body,CompanionNativeContact.TopLeft(body,goal)))
            { order.Perch=null; return false; }
            order.Perch=new ConstructionApproachTrip { Edge=edge,Sign=side,Started=Main.GameUpdateCount };
            if (Math.Abs(advance)<12) return false;
            if (revisit) order.Column--;
            SetTaskTravel(actor,new TaskTravel { Feet=goal,Name="作业地点" });
            order.Perch.Travel=actor.TaskTravel;
            return true;
        }

        // Return to a still selected platform once, during work. Use an
        // ordinary approach trip, not final withdrawal. Reaching it grants
        // no permission to cut it or to fall through the next floor.
        private bool RevisitWorkLedge(Actor actor,BlueprintWork state,Point lip)
        {
            var order=state.Order;
            var body=actor.Body;
            var exit=order.Exit;
            if (exit==null || exit.Offered || exit.Landed || exit.Landing.Y!=lip.Y*16 ||
                order.VisitedLip==exit.Landing.ToTileCoordinates() || order.Scaffold?.Using==true ||
                !order.Site.Red.Contains(lip.X,lip.Y) || state.HasUnconfirmedWork ||
                actor.TaskTravel!=null || !CanRevisitLedge(actor,exit) ||
                !order.Inspect() || CompanionRouteGrid.Classify(lip.X,lip.Y)!=CompanionRouteGrid.Platform ||
                CompanionZoneMotion.AtFeet(body,exit.Landing)) return false;
            order.VisitedLip=exit.Landing.ToTileCoordinates();
            SetTaskTravel(actor,new TaskTravel { Feet=exit.Landing,Name="作业地点" });
            order.Perch=new ConstructionApproachTrip { Travel=actor.TaskTravel, Started=Main.GameUpdateCount, Edge=lip };
            return true;
        }

        // A braked vertical ascent can pay for a real blow even
        // without reaching the perch. Ordinary repeatable picks must
        // show native damage to earn a second attempt. A short window
        // still requires a safe drop back down the same column.
        // Never withdraw a promised receiver or a live hook. This only
        // hands the original work back to AdvanceWorldUse, which rechecks
        // the site, permissions, occupancy, inventory and native range.
        private bool UseAscent(TaskExecution step,BlueprintWork state,ConstructionApproachTrip trip)
        {
            var actor=step.Actor;
            var work=state.Work;
            var body=actor.Body;
            if (trip.Travel.Temporary || body.mount.Active || body.gravDir!=1 || body.velocity.Y>=0 ||
                Math.Abs(body.velocity.X)>.01f || Math.Abs(trip.Travel.Feet.X-body.Bottom.X)>=body.width*.5f ||
                body.CCed || body.stoned || body.noItems || body.wet || body.pulley ||
                actor.Mobility.AwaitingEquipmentObservation || actor.Behavior.Navigator.RequiresReceiver ||
                actor.Mobility.LiveHook(body) || actor.Behavior.Navigator.ReservedHook!=null ||
                work?.Operation!="mine" || work.Hand!=null || work.Anchor!=null ||
                work.Removal?.Bounds.Width!=1 || work.Removal.Bounds.Height!=1 ||
                work.Removal.Bounds.Bottom*16>body.position.Y || !ActorTileReachReady(body) ||
                !ReferenceEquals(work.Inventory,body.inventory) ||
                !ReferenceEquals(work.Selected,body.inventory[work.Chosen])) return false;
            var range=ActorTileReach(body);
            int boost=ConstructionReach(body,work.Selected,work.Operation);
            if (body.IsInTileInteractionRange(work.Point.X,work.Point.Y,range,boost))
                return (HostBlueprint.DemolitionHits(body,work.Selected,work.Removal)==1 ||
                    work.Removal.Region!=null && !work.Selected.channel && work.Selected.shoot<=0) &&
                    CanLandAfterRemoval(body,work.Removal.Bounds,(int)(body.Bottom.Y/16),null);

            // The next body-width of ceiling can stop this very
            // ascent before the requested hand reaches the top layer.
            // Offer only an authorised, in-range face of this same red
            // selection. Never turn nearby terrain into a free passage.
            var region=work.Removal.Region;
            if (region==null || state.Order.Excluded!=0 || work.RemovalProgress!=0 ||
                work.Selected.channel || work.Selected.shoot>0 || actor.TaskWorldHand!=null) return false;
            int y=(int)(body.position.Y/16)-1;
            int x=(int)(body.Center.X/16);
            if (y<=work.Point.Y || !region.Contains(x,y) || !state.Order.Inspect() ||
                CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Solid ||
                !body.IsInTileInteractionRange(x,y,range,boost) ||
                !state.Owner.TryCrewDemolition(region,x,y,(ushort)~work.Removal.Layer,out var face,body) ||
                face.Operation!="mine" || face.Bounds.Width!=1 || face.Bounds.Height!=1 ||
                !state.Owner.DemolitionTool(face,body,work.Selected) ||
                !CanLandAfterRemoval(body,face.Bounds,(int)(body.Bottom.Y/16),null)) return false;
            var next=RemovalWork(step,state,face,work.Chosen);
            if (!ConstructionPermitted(next) || ConstructionOccupied(actor,next,state.Owner)) return false;
            state.Work=next;
            return true;
        }

    }
}
