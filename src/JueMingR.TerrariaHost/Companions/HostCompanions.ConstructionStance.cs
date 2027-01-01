using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Choose the open edge once per sweep, after recall. A floor near
        // the actor's height beats a nearer wall. This is a direction and a
        // preferred stand, never evidence of arrival or permission to place.
        private void ChooseBuildEdge(Actor actor, BlueprintWork state)
        {
            var order = state.Order;
            var body = actor.Body;
            var feet = CompanionNativeContact.Feet(body);
            int floor = (int)Math.Round(feet.Y/16);
            int first = feet.X < (state.X + state.View.Width*.5f)*16 ? -1 : 1;
            order.Side = first;
            order.Bank = null;
            var search = new ArrivalSearch();
            for (int n=0;n<=16 && !order.Bank.HasValue;n++)
                for (int i=0;i<2;i++)
                {
                    int side = i==0 ? first : -first;
                    int row = floor + ((n&1)==0 ? n/2 : -(n+1)/2);
                    int column = side < 0 ? state.X-2 : state.X+state.View.Width+1;
                    var support = new Point(column,row-(body.gravDir < 0 ? 1 : 0));
                    if (WorldGen.InWorld(column,row,5) &&
                        TryFooting(body,actor.Mobility.Observed,search,support,out var stand,out _) &&
                        !CompanionZoneMotion.AtFeet(body,stand) &&
                        CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body,stand),body.width,body.height) &&
                        OpenBuildLane(actor,BuildBody(body,stand),side,0))
                    {
                        order.Side = side;
                        order.Bank = stand.ToTileCoordinates();
                        break;
                    }
                }

        }

        private static bool ConstructionPlacement(WorldUse work) =>
            work.Operation == "place_tile" || work.Operation == "place_wall";

        private static Rectangle WorkPixels(WorldUse work)
        {
            var box = work.Placement ?? new Rectangle(work.Point.X,work.Point.Y,1,1);
            return new Rectangle(box.X*16,box.Y*16,box.Width*16,box.Height*16);
        }

        // Check attachment before requesting a trip, and recheck the moving
        // entities at the real hand. Our own body is a reason to move, not
        // to wait for another builder or to consume a native attempt.
        private static ConstructionGap PlacementGap(Player body,BlueprintWork state,WorldUse work)
        {
            if (!ConstructionPlacement(work)) return ConstructionGap.None;
            var p = work.Point;
            bool wall=work.Operation=="place_wall";
            if (!work.Placement.HasValue && !state.Owner.CompanionAttachment(p.X,p.Y,work.Selected,wall))
            {
                // A dry single tile or a wall failed its attachment check.
                // Liquids can independently veto a tile, so keep that case
                // with the other placement conditions.
                var raw=Main.tile[p.X,p.Y];
                return wall || raw.liquid==0 && !raw.checkingLiquid() ? ConstructionGap.Support : ConstructionGap.Shape;
            }
            if (work.Operation == "place_tile" && !work.Placement.HasValue &&
                !body.Hitbox.Intersects(WorkPixels(work)) && HostBlueprint.OrdinaryPlacementOccupied(p.X,p.Y,work.Selected,
                    conversion:Main.tile[p.X,p.Y].nactive() && HostBlueprint.CompanionMaterial.Converts(work.Selected,Main.tile[p.X,p.Y].type)))
                return ConstructionGap.Occupied;
            return ConstructionGap.None;
        }

        private static Rectangle BuildBody(Player body,Vector2 feet)
        {
            var top = CompanionNativeContact.TopLeft(body,feet);
            return new Rectangle((int)top.X,(int)top.Y,body.width,body.height);
        }

        // Vanilla also tests solid honey. That block already participates
        // in structural fill and solid-body clearance, unlike a sticky web.
        private static bool ClingsInPassage(int type) => type==Terraria.ID.TileID.Cobweb;

        // Player placement uses an integer Hitbox. Movement tests the
        // fractional position, so even the remaining fraction of a pixel
        // on a new wall can pin the next movement to this spot.
        private static bool ContactWithPlacement(Player body,Vector2 feet,Rectangle target,bool sticky=false)
        {
            var top=CompanionNativeContact.TopLeft(body,feet);
            return top.X<target.Right && top.X+body.width>target.Left &&
                top.Y<target.Bottom+(sticky ? .01 : 0) && top.Y+body.height>target.Top;
        }

        // A fixed stand's tolerance and a tile's interaction rectangle are
        // different. Filter offered feet using the worker's body and reach,
        // then always use the native range check on the actual arrival.
        private bool ConstructionStance(Actor actor,BlueprintWork state,WorldUse work,Vector2 feet,bool candidate)
        {
            var body = actor.Body;
            if (candidate)
            {
                var top = CompanionNativeContact.TopLeft(body,feet);
                ActorTileReach(body).GetRanges(out int rx,out int ry);
                int boost = ConstructionReach(body,work.Selected,work.Operation);
                if (state.Order.RepeatsApproach(actor,work,feet) || CompanionZoneMotion.AtFeet(body,feet) ||
                    work.Point.X < (int)(top.X/16)-rx-boost || work.Point.X >= Math.Ceiling((top.X+body.width)/16)+rx+boost ||
                    work.Point.Y < (int)(top.Y/16)-ry-boost || work.Point.Y >= Math.Ceiling((top.Y+body.height)/16)+ry+boost)
                    return false;
            }
            // Temporary placement has a specific, prechecked approach
            // and no projection to retreat through. The final hand also
            // revalidates its support, permission and recovery corridor.
            if (work.Scaffold) return !candidate && !BuildBody(body,feet).Intersects(WorkPixels(work));
            if (work.Removal != null && work.Operation=="mine") return !UnderFoot(work.Removal.Bounds,body,feet) || !candidate && work.Removal.Worker==body;
            if (!ConstructionPlacement(work)) return true;
            if (state.Order.Refused != null && state.Order.Refused.TryGetValue((work.Point,work.Operation),out var prior) &&
                prior.Type == work.Selected.type && prior.Feet == feet.ToTileCoordinates()) return false;
            if (work.Operation=="place_tile" && ClingsInPassage(work.Selected.createTile))
                return !ContactWithPlacement(body,feet,WorkPixels(work),true);
            return work.Operation != "place_tile" || !Main.tileSolid[work.Selected.createTile] ||
                (candidate || Main.tileSolidTop[work.Selected.createTile] ||
                 !actor.Behavior.Navigator.CrossesPlacement(body,WorkPixels(work))) &&
                KeepsBuildExit(actor,state,work,feet);
        }

        private ArrivalSearch ConstructionApproach(Actor actor,BlueprintWork state,WorldUse work)
        {
            var body = actor.Body;
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            int boost = ConstructionReach(body,work.Selected,work.Operation);
            int radius = Math.Max(1,rx+boost+1);
            var area = new ArrivalSearch { X=work.Point.X,Y=work.Point.Y,HorizontalRadius=radius,Launch=body.Bottom,
                VerticalRadius=Math.Max(1,ry+boost+(body.height+15)/16) };
            var order = state.Order;
            if (order.Site.Blue != null)
            {
                // The last tile of nominal reach can rely on a two-pixel
                // overlap. Inside the site leave one tile for braking drift
                // so the whole column stays in reach as the body settles.
                area.PreferredFooting = order.Bank is Point bank && Math.Abs(bank.X-work.Point.X) <= radius
                    ? bank : new Point(work.Point.X + order.Side*Math.Max(1,radius-1),
                        (int)Math.Round(CompanionNativeContact.Feet(body).Y/16));
                if (order.Frontier.Below(work.Point))
                    area.PreferredFooting=new Point(work.Point.X+order.Frontier.Retreat*Math.Max(2,radius-2),
                        order.Frontier.Level(work.Point,ry+boost));
                else if (work.Point.Y>=body.Bottom.Y/16+ry+boost)
                    PreferPlatformDescent(actor,state,work,area);
            }
            else if (order.Exit != null) area.PreferredFooting = order.Exit.Landing.ToTileCoordinates();
            return area;
        }

        // This runs only after the native hand has released. Return true
        // solely when the current trip still owns this cell and deadline.
        private bool RecoverConstructionHand(Actor actor,BlueprintWork state)
        {
            var order = state.Order;
            var work = state.Work;
            var body = actor.Body;
            var feet = CompanionNativeContact.Feet(body);
            if (state.Result.Reason=="missed-swing" && Main.GameUpdateCount-(work.AdvancedAt ?? work.Started.Value)<300)
            {
                var hand=work.Hand;
                bool retry=work.Operation=="hammer" || hand.InheritedSwing;
                if (hand.Submitted && ContinuousRemoval(hand) && work.Anchor==null)
                {
                    int damage=RemovalDamage(body,hand);
                    if (damage>work.RemovalProgress)
                    {
                        // Reusing the same takeoff is productive only after a
                        // new native hit. Keep the cell, tool, deadline and
                        // world checks. Re-evaluate footing after the fall.
                        work.RemovalProgress=damage;
                        work.AdvancedAt=Main.GameUpdateCount;
                        work.Arrival=null;
                        retry=true;
                    }
                }
                if (retry)
                {
                    work.Hand=null;
                    state.Result=null;
                    SetTaskTravel(actor,null);
                    return true;
                }
            }
            if (state.Result.Reason == "placement-refused")
            {
                var key = (work.Point,work.Operation);
                if (order.Refused == null) order.Refused = new Dictionary<(Point,string),(int,Point,bool)>();
                bool tried = order.Refused.TryGetValue(key,out var old) && old.Type == work.Hand.Type;
                order.Refused[key] = (work.Hand.Type,feet.ToTileCoordinates(),tried);
                if (tried) SkipConstructionLayer(state,ConstructionGap.Refused);
                return false;
            }
            // A new shaping stroke may be staged as the worker falls
            // out of range. Preserve its cell and original deadline.
            // A sent stroke still needs its ordinary native receipt.
            if (work.Operation=="hammer" && !work.Hand.Submitted && !work.Hand.SentToWorld &&
                work.Selected.type==work.Hand.Type && CompanionNativeContact.Loaded(work.Point.X,work.Point.Y) &&
                Main.GameUpdateCount-(work.AdvancedAt ?? work.Started.Value)<300 &&
                !body.IsInTileInteractionRange(work.Point.X,work.Point.Y,ActorTileReach(body),
                    ConstructionReach(body,work.Selected,work.Operation)) &&
                WorldTargetCurrent(work.Before,new TileFact(Main.tile[work.Point.X,work.Point.Y]),work.Operation))
            {
                work.Hand=null;
                state.Result=null;
                SetTaskTravel(actor,null);
                return true;
            }
            if (!work.Hand.Submitted && ConstructionPlacement(work) && work.Selected.type == work.Hand.Type &&
                CompanionNativeContact.Loaded(work.Point.X,work.Point.Y))
            {
                // Braking or knockback can invalidate a stand before use.
                // Sealing the next column may put this one out of reach.
                if (Main.GameUpdateCount-(work.AdvancedAt ?? work.Started.Value) < 300 &&
                    (!body.IsInTileInteractionRange(work.Point.X,work.Point.Y,ActorTileReach(body),
                         ConstructionReach(body,work.Selected,work.Operation)) ||
                     !ConstructionStance(actor,state,work,feet,false)))
                {
                    work.Hand = null;
                    state.Result = null;
                    SetTaskTravel(actor,null);
                    return true;
                }
                var gap = WorldTargetCurrent(work.Before,new TileFact(Main.tile[work.Point.X,work.Point.Y]),work.Operation)
                    ? PlacementGap(body,state,work) : ConstructionGap.None;
                SkipConstructionLayer(state,gap);
            }
            else SkipConstructionLayer(state,RemovalGap(body,work));
            return false;
        }

        // A short contact can pay for a single strike or placement. Other
        // hand types still need the normal working margin.
        private static bool CanWorkAtEdge(WorldUse work) => work.Removal!=null || work.Operation=="place_tile";

        // A placement at maximum reach can seal the only way up to
        // the next course. Keep the usual working margin until pricing
        // a specific launch or using its pad or temporary deck.
        // During a descent use the nearer hand only if the existing
        // drop check finds no reliable landing below the current body.
        // No tiles are removed. A normal step down still needs the
        // full ascent, so the next course can be worked from above.
        // The proposed launch and arrival must agree about the height
        // needed for an upward hand. Native reach and use still decide.
        private float RisingHandLevel(Actor actor,WorldUse work,ArrivalSearch area,float fromY,bool launch)
        {
            var body=actor.Body;
            float level=Math.Min(fromY,(area.Y+Math.Max(1,area.VerticalRadius-2))*16);
            if (body.mount.Active || !CanWorkAtEdge(work)) return level;
            float rise=CompanionRouteGrid.JumpRise(actor.Mobility.Observed);
            if (fromY-level>rise)
            {
                ActorTileReach(body).GetRanges(out _,out int ry);
                float edge=ConstructionHandEdge(body,area.Y,ry+ConstructionReach(body,work.Selected,work.Operation));
                if (level<edge && edge<fromY && fromY-edge<=rise &&
                    (launch || work.Removal!=null || body.velocity.Y>0 && !CompanionNativeContact.ObservedSupport(body) &&
                        !CanLandFrom(body,body.position,default,(int)(body.Bottom.Y/16),null))) return edge;
            }
            // With a short pick the rounded air goal can put the head
            // inside the very block to mine. Stop just beneath it.
            else if (work.Removal!=null && level<(area.Y+1)*16+body.height &&
                CompanionRouteGrid.Classify(area.X,area.Y)==CompanionRouteGrid.Solid)
                return Math.Min(fromY,(area.Y+1)*16+body.height);
            return level;
        }

        // Probe just the current column and the two adjacent work lanes.
        // The approach remains owned by this single work item. Ordinary
        // terrain search is still responsible for detours and long trips.
        private bool TryAirWork(Actor actor,BlueprintWork state,WorldUse work,ArrivalSearch area) =>
            OfferAirWork(actor,state,work,area,false);

        private bool OfferAirWork(Actor actor,BlueprintWork state,WorldUse work,ArrivalSearch area,bool final)
        {
            var body=actor.Body;
            var mobility=actor.Mobility.Observed;
            if (body.gravDir!=1 || !mobility.Ready || mobility.Controlled || mobility.Wet || mobility.Pulley ||
                mobility.GrappleAttached || mobility.GrappleInFlight || actor.Mobility.AwaitingEquipmentObservation) return false;
            var feet=body.Bottom;
            // On foot the next jump starts from a real contact. If the
            // preceding press happened in midair, let ordinary navigation
            // finish the jump onto an available platform first.
            if (!body.mount.Active && !mobility.WingAbilities && !CompanionNativeContact.ObservedSupport(body)) return false;
            if (work.Removal?.Region!=null && !work.Scaffold && work.Anchor==null && work.RemovalProgress==0 &&
                body.velocity==Vector2.Zero && CheckAdjacentReach(actor.TaskWork.Current,state,work,area))
                return true;
            // A last solid can be exactly where the worker is standing.
            // In an open shaft a horizontal search can never free that
            // space. Aim just above it, in reach of a downward use.
            bool clearBody=work.Operation=="place_tile" &&
                (ClingsInPassage(work.Selected.createTile) ? ContactWithPlacement(body,feet,WorkPixels(work),true) :
                Main.tileSolid[work.Selected.createTile] && !Main.tileSolidTop[work.Selected.createTile] &&
                (body.Hitbox.Intersects(WorkPixels(work)) || ContactWithPlacement(body,feet,WorkPixels(work))));
            bool descend=area.Y*16>=feet.Y;
            float targetY=clearBody ? WorkPixels(work).Top-4 : descend ? (area.Y+1)*16 :
                RisingHandLevel(actor,work,area,feet.Y,final || area.Takeoff.HasValue || state.Order.Scaffold?.Using==true);
            if (final && (clearBody || descend || targetY<=(area.Y+Math.Max(1,area.VerticalRadius-2))*16 ||
                    targetY>=feet.Y)) return false;
            float dy=feet.Y-targetY;
            if (dy==0 && !mobility.UnlimitedMountHover || Math.Abs(dy)>32*16 ||
                Math.Abs(area.X-feet.X/16)>(mobility.UnlimitedMountHover ? 96 : 24)) return false;
            int width=body.width,height=body.height;
            bool hover=mobility.UnlimitedMountHover;
            if (descend || dy>CompanionRouteGrid.JumpRise(mobility))
            {
                var mount=CompanionMotionProbe.TransitMount(body,mobility,dy);
                if (mount.Valid)
                {
                    width=mount.Width;
                    height=mount.Height;
                    hover=mount.Hover && mount.FlightTicks==CompanionMountChoice.UnboundedFlight;
                }
                else if (descend && !mobility.UnlimitedMountHover || !CompanionMotionProbe.TransitLift(body,actor.Mobility,dy)) return false;
            }
            // A low ceiling can cut short a second strike. Prefer a lane
            // with room for the estimated gravity drop between first and
            // last hits. This ranks offers only: actual hits belong to
            // ItemCheck and a short but useful pass remains admissible.
            float drift=0;
            if (dy>0 && !hover && work.Removal!=null)
            {
                int hits=HostBlueprint.DemolitionHits(body,work.Selected,work.Removal);
                float wait=(hits-1)*HostBlueprint.DemolitionInterval(body,work.Selected,work.Removal);
                drift=wait*(wait+1)*Math.Abs(mobility.Gravity)*.5f;
                if (!mobility.WingAbilities && !body.mount.Active && mobility.ExtraJumps==0 && !mobility.RocketAvailable)
                    drift=Math.Min(drift,Math.Max(0,CompanionRouteGrid.JumpRise(mobility)-dy));
            }
            Vector2? offer=null;
            int radius=Math.Max(1,area.HorizontalRadius-1);
            int side=state.Order.Side!=0 ? state.Order.Side : feet.X<(area.X+.5f)*16 ? -1 : 1;
            for (int i=0;i<9;i++)
            {
                int offset=i<3 ? Math.Min(3,radius) : i<5 ? radius : i<7 ? Math.Max(1,radius-1) : area.HorizontalRadius;
                float x=i==0 ? feet.X : (area.X+.5f+offset*side*(i%2==1?1:-1))*16;
                float y=(clearBody && i>0 || area.Takeoff.HasValue && !descend &&
                    feet.Y<=(area.Y+area.VerticalRadius-1)*16) ? feet.Y :
                    i>=7 ? Math.Max(targetY,(area.Y+area.VerticalRadius-1)*16) : targetY;
                var point=new Vector2(x,y);
                if (Vector2.DistanceSquared(feet,point)<4 || !ConstructionStance(actor,state,work,point,true) ||
                    !CompanionMotionProbe.ClearTransfer(feet,point,width,height) ||
                    !body.mount.Active && x!=feet.X && !CompanionMotionProbe.SupportedRunUp(body,x)) continue;
                // Only the strip above this already verified sweep is new.
                // Bound it by hand range even for very slow tools.
                int extra=(int)Math.Ceiling(Math.Min(drift,y-area.Y*16));
                if (extra>0 && !CompanionMobilityGeometry.TransportSpace(
                    new Vector2(x-width*.5f,y-height-extra),width,extra))
                {
                    if (!offer.HasValue) offer=point;
                    continue;
                }
                offer=point;
                break;
            }
            if (offer.HasValue)
            {
                if (final && !area.Offered.Add(offer.Value)) return false;
                SetTaskTravel(actor,new TaskTravel { Feet=offer.Value,Name="作业地点",AirWork=true });
                return true;
            }
            if (final) return false;
            // Clearing the last toe can mean stepping off the very tile
            // carrying us. A lower ledge may fit only at the exact edge
            // of the placement. Offer that contact to ordinary navigation
            // without ever treating the drop as supported air travel.
            if (clearBody && !body.mount.Active && body.velocity==Vector2.Zero)
            {
                var box=WorkPixels(work);
                int half=(body.width+1)/2;
                int edge=feet.X<box.Center.X ? box.Left-half : box.Right+half;
                for (int j=1;j*16<=body.height && Math.Abs(edge-feet.X)<=8;j++)
                {
                    var support=new Point(edge/16,(int)(feet.Y/16)+j);
                    if (!ProbeFooting(body,mobility,area,support,edge%16-8,out var dest,out _) ||
                        dest.Y<=feet.Y || !ConstructionStance(actor,state,work,dest,true) || !area.Offered.Add(dest)) continue;
                    SetTaskTravel(actor,new TaskTravel { Feet=dest,Name="作业地点" });
                    return true;
                }
            }
            // A roof can lie between the chosen takeoff and a lower hand.
            // From the roof allow one turn down outside the eaves, even
            // after a trip to the roof. That lower waypoint cannot itself
            // qualify as a roof stop. Both legs still require clearance.
            bool fromRoof=descend && area.Y>=state.Y && area.Takeoff?.Y<=state.Y*16 && feet.Y<=state.Y*16;
            if (mobility.UnlimitedMountHover && (!area.Takeoff.HasValue || fromRoof) && state.View!=null)
            {
                bool over=feet.Y>state.Y*16 && Math.Abs(area.X-feet.X/16)>12;
                if (!over && !descend) return false;
                int bank=feet.X/16<state.X+state.View.Width*.5f ? -1 : 1;
                for (int k=0;k<2;k++,bank=-bank)
                {
                    int edge=bank<0 ? state.X-2 : state.X+state.View.Width+2;
                    float level=over ? state.Y*16-8 : Math.Min(area.Y+area.VerticalRadius-1,state.Y+state.View.Height)*16;
                    var outside=new Vector2(edge*16,level);
                    var across=new Vector2((area.X+.5f+(over?0:bank*radius))*16,level);
                    if (Math.Abs(outside.X-feet.X)>24*16 || Math.Abs(outside.Y-feet.Y)>32*16 ||
                        !CompanionMotionProbe.ClearTransfer(feet,outside,width,height) || !CompanionMotionProbe.ClearTransfer(outside,across,width,height) ||
                        !over && !ConstructionStance(actor,state,work,across,true)) continue;
                    area.Takeoff=outside;
                    SetTaskTravel(actor,new TaskTravel { Feet=outside,Name="作业地点",AirWork=true });
                    return true;
                }
            }
            return false;
        }

        // A distant cell's nearest solid floor may be outside tile reach.
        // Approach that takeoff with normal navigation, then choose an air
        // lane from the observed body. There is only one such detour per trip.
        private bool ApproachTakeoff(Actor actor,BlueprintWork state,ArrivalSearch area)
        {
            var body=actor.Body;
            if (Math.Abs(area.X-body.Bottom.X/16)<=area.HorizontalRadius+2 || body.gravDir!=1) return false;
            // Approach a real takeoff before spending limited flight.
            // Red sites have no Blueprint view or projected floor.
            int side=body.Bottom.X<(area.X+.5f)*16 ? -1 : 1;
            int floor=(int)Math.Round(body.Bottom.Y/16);
            int rise=floor-area.Y-area.VerticalRadius+2;
            if (rise>0 && CompanionNativeContact.ObservedSupport(body) &&
                (CompanionMotionProbe.TransitLift(body,actor.Mobility,rise*16) ||
                 CompanionMotionProbe.TransitMount(body,actor.Mobility.Observed,rise*16).Valid))
                for (int n=0;n<3;n++)
                {
                    int x=area.X+side*(n==0 ? Math.Max(1,area.HorizontalRadius-2) : n==1 ? 0 : -2);
                    if (!WorldGen.InWorld(x,floor,5) ||
                        !ProbeFooting(body,actor.Mobility.Observed,area,new Point(x,floor),0,out var launch,out _) ||
                        CompanionZoneMotion.AtFeet(body,launch) ||
                        state.Order.RepeatsApproach(actor,state.Work,launch) || !area.Offered.Add(launch)) continue;
                    SetTaskTravel(actor,new TaskTravel { Feet=launch,Name="作业地点" });
                    return true;
                }
            if (state.View==null) return false;
            side=area.X<state.X+state.View.Width/2 ? -1 : 1;
            for (int n=0;n<4;n++)
            {
                int x=area.X+(n%2==0 ? 0 : side*3);
                int y=n<2 ? state.Y : state.Y+state.View.Height;
                // Probe without reserving. A projection edge is useful only
                // if the hand can continue from it. TryFooting would consume
                // the pose before the offer, including its first valid use.
                if (!WorldGen.InWorld(x,y,5) ||
                    !ProbeFooting(body,actor.Mobility.Observed,area,new Point(x,y),0,out var feet,out _) ||
                    CompanionZoneMotion.AtFeet(body,feet) || state.Order.RepeatsApproach(actor,state.Work,feet) ||
                    !EdgeAirWork(actor,state,area,feet) || !area.Offered.Add(feet)) continue;
                SetTaskTravel(actor,new TaskTravel { Feet=feet,Name="作业地点" });
                return true;
            }
            return false;
        }

        // A direct standing hand was already considered by the normal
        // survey. Price the remaining rise from the actual contact, not
        // the worker's distant floor. Arrival still replans TryAirWork.
        private bool EdgeAirWork(Actor actor,BlueprintWork state,ArrivalSearch area,Vector2 feet)
        {
            var body=actor.Body;
            var mobility=actor.Mobility.Observed;
            bool down=area.Y*16>=feet.Y;
            float level=down ? (area.Y+1)*16 : RisingHandLevel(actor,state.Work,area,feet.Y,launch:true);
            float rise=feet.Y-level;
            if (Math.Abs(rise)>32*16) return false;
            if (down) return mobility.UnlimitedMountHover || CompanionMotionProbe.TransitMount(body,mobility).Valid;
            if (rise<=0 || !CompanionMotionProbe.TransitLift(body,actor.Mobility,rise) &&
                !CompanionMotionProbe.TransitMount(body,mobility,rise).Valid) return false;
            var high=new Vector2(feet.X,level);
            return CompanionMotionProbe.ClearTransfer(feet,high,body.width,body.height) &&
                ConstructionStance(actor,state,state.Work,high,true);
        }

        // A solid floor can be reached from either side while leaving
        // no way down through it. Try one existing opening and an outside
        // descent only when a direct walk towards the bank is blocked.
        private bool TryUpperOpening(Actor actor,BlueprintWork state,ArrivalSearch area)
        {
            var body=actor.Body;
            var feet=body.Bottom;
            var observed=actor.Mobility.Observed;
            if (area.Takeoff.HasValue || !observed.Ready || observed.Controlled || observed.Wet ||
                body.gravDir!=1 || feet.Y<=state.Y*16 ||
                !(area.PreferredFooting is Point floor) || floor.Y*16<=feet.Y+16 ||
                !state.Order.Frontier.OnLowerFace(floor.Y)) return false;
            var mount=CompanionMotionProbe.TransitMount(body,observed);
            if (!mount.Valid && !observed.UnlimitedMountHover) return false;
            int width=mount.Valid ? mount.Width : body.width, height=mount.Valid ? mount.Height : body.height;
            int at=(int)(feet.X/16);
            int edge=state.Order.Frontier.Retreat<0 ? Math.Max(at-96,state.X-2) :
                Math.Min(at+96,state.X+state.View.Width+2);
            var drop=new Vector2(edge*16,floor.Y*16);
            if (CompanionMotionProbe.ClearTransfer(feet,new Vector2(edge*16,feet.Y),width,height)) return false;
            int top=Math.Max(floor.Y-32,state.Y-1)*16;
            for(int n=0;n<=48;n++)
            {
                int x=at+AlternatingOffset(n);
                if (Math.Abs(x-edge)>96 || CompanionRouteGrid.Classify(x,top/16+1)==CompanionRouteGrid.Solid) continue;
                var exit=new Vector2(x*16+8,top);
                if (!CompanionMotionProbe.ClearTransfer(feet,exit,width,height) ||
                    !CompanionMobilityGeometry.TransportSpace(new Vector2(exit.X-width*.5f-6,top-height),
                        width+12,height+(int)Math.Ceiling(feet.Y-top)) ||
                    !CompanionMotionProbe.ClearTransfer(exit,drop,width,height)) continue;
                area.Takeoff=exit;
                area.Descent=drop;
                SetTaskTravel(actor,new TaskTravel { Feet=exit,Name="作业地点",AirWork=true });
                return true;
            }
            return false;
        }

        // Ground arrival has a position tolerance. A replacement trip can
        // launch a jump while the last few pixels of braking would still
        // carry the worker into range. Predict only a local, supported stop.
        // The hand always rechecks the actual pose on the next observation.
        private bool BrakingIntoReach(Actor actor,BlueprintWork state,WorldUse work)
        {
            var body=actor.Body;
            if (state.Order.Frontier==null || !ConstructionPlacement(work) ||
                body.mount.Active || body.gravDir!=1 || body.wet || body.velocity.Y!=0) return false;
            float drift=CompanionStepSelector.RestDrift(body.velocity.X,body.runSlowdown);
            if (drift==0 || Math.Abs(drift)>body.width ||
                body.IsInTileInteractionRange(work.Point.X,work.Point.Y,ActorTileReach(body),
                    ConstructionReach(body,work.Selected,work.Operation))) return false;
            var feet=body.Bottom+new Vector2(drift,0);
            return ConstructionStance(actor,state,work,feet,true) &&
                CompanionMotionProbe.ClearTransfer(body.Bottom,feet,body.width,body.height) &&
                CompanionMotionProbe.SupportedRunUp(body,feet.X);
        }

        private CompanionTaskOutcome ApproachConstructionWork(Actor actor,BlueprintWork state,WorldUse work)
        {
            var area=work.Arrival ?? (work.Arrival=ConstructionApproach(actor,state,work));
            if (actor.TaskTravel is TaskTravel trip && !trip.Temporary)
            {
                float distance=Vector2.DistanceSquared(actor.Body.Bottom,trip.Feet);
                // Close to a ground destination the transport controller can
                // hold Down under a lip forever, even when its own progress
                // counter is being reset by repeated landing attempts.
                // Use the order's actual approach progress, not that counter.
                bool hover=actor.Body.mount.Active && actor.Mobility.Observed.UnlimitedMountHover;
                if ((trip.AirWork || hover && state.Order.Frontier?.Below(work.Point)!=true) && actor.Body.velocity.LengthSquared()<.01f &&
                    Main.GameUpdateCount-(work.AdvancedAt ?? work.Started ?? Main.GameUpdateCount)>=48)
                {
                    state.Order.Stall(actor,work);
                    area.Offered.Add(trip.Feet);
                    SetTaskTravel(actor,null);
                }
                // TryTransit holds Jump only inside its six-pixel lane.
                // Handing off a running worker at the first near contact
                // can carry it outside that lane before the hand opens.
                // Let the same ground trip brake; never restart its clock.
                else if (area.Takeoff==trip.Feet && (trip.Arrived || (trip.AirWork ? distance<=6*6 :
                    distance<=16*16 && (hover || Math.Abs(CompanionStepSelector.RestDrift(
                        actor.Body.velocity.X,actor.Body.runSlowdown*.5f))<=6))))
                {
                    SetTaskTravel(actor,null);
                    if (area.Descent is Vector2 drop)
                    {
                        if (area.Takeoff!=drop)
                        {
                            area.Takeoff=drop;
                            SetTaskTravel(actor,new TaskTravel { Feet=drop,Name="作业地点",AirWork=true });
                        }
                        else area.Descent=null;
                    }
                    else area.AirChecked=false;
                }
                else if (trip.AirWork && distance<4) SetTaskTravel(actor,null);
            }
            if (actor.TaskTravel?.Arrived==true && !actor.TaskTravel.Temporary && ActorTileReachReady(actor.Body))
            {
                bool braking=!actor.TaskTravel.AirWork && BrakingIntoReach(actor,state,work);
                area.RejectedRoute=true;
                SetTaskTravel(actor,null);
                // Consume the arrival even when yielding to native braking.
                // No retained trip can keep asking for another observation.
                if (braking) return TaskOutcome("running","正在接近原版作业范围。");
            }
            if (actor.TaskTravel==null && !area.AirChecked)
            {
                // Near a landing the contact probe can already see ground
                // while the worker is still falling. After real damage,
                // wait for this landing before consuming the one takeoff
                // search. Ordinary first contacts can still work in flight.
                if (state.Order.Site.Red!=null && work.Operation=="mine" && actor.Body.gravDir==1 &&
                    (work.RemovalProgress>0 || actor.Mobility.Observed.HookRange>0 ||
                     !actor.Mobility.Observed.WingAbilities && HostBlueprint.DemolitionHits(actor.Body,work.Selected,work.Removal)>1 ||
                     actor.Mobility.Observed.WingAbilities && actor.Body.velocity.Y>0) && !actor.Body.mount.Active &&
                    actor.Body.velocity.Y!=0 &&
                    (work.RemovalProgress>0 || !CompanionNativeContact.ObservedSupport(actor.Body)) &&
                    !actor.Mobility.Observed.Wet && !actor.Mobility.Observed.Pulley &&
                    !actor.Mobility.Observed.GrappleAttached && !actor.Mobility.Observed.GrappleInFlight &&
                    Main.GameUpdateCount-(work.RemovalProgress>0 ? work.AdvancedAt ?? work.Started.Value : work.Started.Value)<180)
                    return TaskOutcome("running","正在等待落地。");
                // A rejected high placement with unchanged takeoff and
                // no direct lift needs no fresh page of footing samples.
                // The ordinary hand, lower opening and any new capability
                // must still be admitted. In particular do not discard a
                // flight just because it was unavailable on the last pass.
                float rise=actor.Body.Bottom.Y-(area.Y+area.VerticalRadius)*16;
                if (state.Order.Site.Blue!=null && rise>0 && state.Order.Frontier?.Below(work.Point)!=true &&
                    state.Order.ExhaustedFace(actor,work) &&
                    !CompanionMotionProbe.TransitLift(actor.Body,actor.Mobility,rise) &&
                    !CompanionMotionProbe.TransitMount(actor.Body,actor.Mobility.Observed,rise).Valid)
                    return TaskOutcome("failed","前往作业地点的路线受阻。",reason:"route-stalled");
                // Don't make a thin, budget-truncated sample look like a
                // lone cell. A fresh turn has the full local allowance.
                if (state.Order.Site.Red!=null && !state.Order.HasRoom(StationSampleLimit) ||
                    state.Order.Site.Blue!=null && actor.Body.Bottom.Y>(area.Y+area.VerticalRadius)*16 &&
                    !state.Order.HasRoom(15) ||
                    actor.Body.Bottom.Y>(area.Y+area.VerticalRadius)*16 && !HasTaskSearchGrant(actor))
                    return TaskOutcome("running","正在查看附近的作业位置。");
                area.AirChecked=true;
                if (state.Order.Frontier?.Below(work.Point)==true)
                {
                    if (!TryUpperOpening(actor,state,area) && area.PreferredFooting is Point landing &&
                        state.Order.DescentFailed(actor,work,landing))
                        return TaskOutcome("failed","前往作业地点的路线受阻。",reason:"route-stalled");
                }
                else if (!TryBatchStand(actor,state,work,area) && !TryAirWork(actor,state,work,area))
                {
                    // At the edge of a shot, a nominal launch elsewhere
                    // is still just a proposal. Price a real intermediate
                    // lift here before departing the only cleared shaft.
                    var motion=actor.Mobility.Observed;
                    var body=actor.Body;
                    var shot=work.Point.ToWorldCoordinates();
                    bool direct=motion.HookRange>0 && actor.Body.Bottom.Y-area.Y*16<=motion.HookRange+body.height &&
                        CompanionMobilityGeometry.HookAnchorAt(body,body.Center,shot,motion.HookType,motion.HookRange,false) &&
                        work.Removal!=null && CanSettleUnderHook(body,work.Point,work.Removal.Bounds) &&
                        CompanionMotionProbe.ClearTransfer(body.Bottom,shot+new Vector2(0,8+body.height),body.width,body.height);
                    bool blockedFace=state.Order.ExhaustedFace(actor,work,out bool spentLaunch);
                    bool exhausted=blockedFace &&
                        (body.Bottom.Y>(state.Order.SiteBottom+1)*16 || state.Order.Site.Blue!=null ||
                         state.Order.Scaffold!=null && !HasScaffoldStock(actor,state.Order.Scaffold) ||
                         state.Order.Scaffold?.FailedAtMove==state.Moves &&
                         state.Order.Scaffold.FailedAtY==(int)(body.Bottom.Y/16));
                    // A nominal anchor is not an actual shot. Once two
                    // departures failed under this face, changing only
                    // the contact pixel must not restart that climb.
                    if (exhausted)
                        return TaskOutcome("failed","前往作业地点的路线受阻。",reason:"route-stalled");
                    if (!TryPerchWork(actor,state,work,area,onlySupport:!direct))
                    {
                        if (NeedsStaging(actor,state,work,area) && TryPriceScaffold(actor.TaskWork.Current,state,0))
                            return TaskOutcome("running","正在准备作业位置。",reason:"local-search");
                        // Having tried the actual support, any direct
                        // shot and material, do not buy another remote
                        // approach by changing just the intended hand.
                        if (blockedFace && spentLaunch && !direct)
                            return TaskOutcome("failed","前往作业地点的路线受阻。",reason:"route-stalled");
                        if (!direct) TryPerchWork(actor,state,work,area,supportChecked:true);
                    }
                }
            }
            if (actor.TaskTravel==null)
            {
                // Once the first trip to a high course has actually
                // returned no higher, a second unproved receiver may
                // cost this landing. Keep looking where any ordinary
                // takeoff could still reach the air-work window.
                float missingRise=actor.Body.Bottom.Y-(area.Y+Math.Max(1,area.VerticalRadius-2))*16;
                bool lostLift=state.Order.Site.Blue!=null && area.ReturnedStands>0 && area.UnprovenRoute &&
                    area.Launch is Vector2 origin && actor.Body.Bottom.Y>=origin.Y && missingRise>0 &&
                    !actor.Mobility.LiveHook(actor.Body) &&
                    !CompanionMotionProbe.TransitLift(actor.Body,actor.Mobility,missingRise) &&
                    !CompanionMotionProbe.TransitMount(actor.Body,actor.Mobility.Observed,missingRise).Valid;
                if ((work.Removal?.Region!=null || ConstructionPlacement(work) && !work.Scaffold &&
                    !work.Placement.HasValue && state.Order.Frontier?.Below(work.Point)!=true) && work.RemovalProgress==0 &&
                    (lostLift || area.ReturnedStands>=2 && (area.RejectedRoute || work.Removal?.Region!=null)) &&
                    // Another row of remote stands cannot clear a wall
                    // pinning the worker to the original departure. Only
                    // share an actual refusal, after the local hand check.
                    (actor.Body.Bottom.Y>(area.Y+area.VerticalRadius)*16 ||
                     area.RejectedRoute && work.Removal?.Region!=null && area.Launch is Vector2 launch &&
                     !actor.Body.mount.Active && !actor.Mobility.LiveHook(actor.Body) &&
                     Vector2.DistanceSquared(launch,actor.Body.Bottom)<=actor.Body.height*actor.Body.height) &&
                    CompanionNativeContact.ObservedSupport(actor.Body) &&
                    !actor.Behavior.Navigator.ActionCommitted)
                {
                    if (state.Order.Site.Blue!=null && !area.Takeoff.HasValue && TrySuspendedTakeoff(actor,state,work,area))
                    {
                        area.Takeoff=actor.TaskTravel.Feet;
                        return TaskTravelProgress(actor,"正在接近原版作业范围。");
                    }
                    return TaskOutcome("failed","前往作业地点的路线受阻。",reason:"route-stalled");
                }
                FootingSurvey survey=null;
                // Share empty space, never another hand's reach or refusal.
                // Only accelerate stationary blueprint scans: in motion a
                // later sample may see a different opening. Keep both edge
                // probes on solid supports even when the centre failed.
                if ((work.Removal?.Region!=null || state.Order.Frontier!=null && actor.Body.velocity==Vector2.Zero) &&
                    actor.Body.gravDir==1 && !actor.Body.mount.Active && !actor.Body.wet &&
                    !(actor.Mobility.Observed.MountChoices?.Length>0) && SharedWorldMemory?.Ready==true)
                {
                    survey=state.Order.Floors ?? (state.Order.Floors=new FootingSurvey());
                    survey.Begin(actor.Body,area,SharedWorldMemory.SiteTerrainStamp);
                }
                if (!FindTaskFooting(actor,area,out var feet,out bool exhausted,
                    landing=>ConstructionStance(actor,state,work,landing,true),edgeFootings:state.Order.Frontier!=null,
                    survey:survey,halfSteps:survey!=null && work.Removal?.Region!=null && area.Y*16>=actor.Body.Bottom.Y))
                {
                    if (exhausted && !area.Takeoff.HasValue &&
                        (TrySuspendedTakeoff(actor,state,work,area) || ApproachTakeoff(actor,state,area)))
                    {
                        area.Takeoff=actor.TaskTravel.Feet;
                        return TaskTravelProgress(actor,"正在接近原版作业范围。");
                    }
                    // No regular stand or launch survived this search.
                    // Outside the lower bay try one ordinary jump from
                    // real support. It must gain a new hand height and
                    // consumes that offer even if the trip later fails.
                    if (exhausted && !area.Takeoff.HasValue && !area.RejectedRoute && area.ReturnedStands==0 &&
                        state.Order.Frontier!=null && !state.Order.Frontier.Below(work.Point) &&
                        work.Operation=="place_tile" && CompanionNativeContact.ObservedSupport(actor.Body) &&
                        OfferAirWork(actor,state,work,area,true))
                        return TaskTravelProgress(actor,"正在接近原版作业范围。");
                    return exhausted ? TaskOutcome("failed","已知通路无法抵达原版作业范围。",reason:"stance") :
                        TaskFootingWait(area);
                }
                var body=actor.Body;
                var delta=feet-body.Bottom;
                // Use the same direct hover control for nearby ordinary
                // feet. A target on a floor does not mandate dismounting
                // before the hand can use it.
                // Placement uses the native pixel hitbox. The fractional
                // body can overlap the newly built side by less than one
                // pixel. Start the retreat sweep at that same hitbox.
                var start=body.Bottom;
                if (state.Order.Frontier?.Below(work.Point)==true && delta.X<0)
                    start.X=body.Hitbox.Left+body.width*.5f;
                bool hover=body.mount.Active && actor.Mobility.Observed.UnlimitedMountHover &&
                    delta.LengthSquared()<96*96 && CompanionMotionProbe.ClearTransfer(start,feet,body.width,body.height);
                SetTaskTravel(actor,new TaskTravel { Feet=feet,Name="作业地点",AirWork=hover });
            }
            return TaskTravelProgress(actor,"正在接近原版作业范围。");
        }
    }
}
