using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static Rectangle ApproachBounds(Player body,Point first,int left,int right,int row)
        {
            int side=1+(body.width+31)/32,above=1+(body.height+15)/16;
            int x=Math.Min(first.X,left);
            return new Rectangle(x-side,Math.Min(first.Y,row)-above,
                Math.Max(first.X,right)-x+2*side+1,Math.Abs(first.Y-row)+above+2);
        }

        // A failed *approach* belongs to this order, body and receiver.
        // Cutting another layer need not reopen this passage. Recheck the
        // actual takeoff, landing and first roof before reusing the result.
        private readonly struct BlockedApproach
        {
            internal readonly Vector2 To;
            internal readonly bool Returned;
            internal Vector2 Launch => from;
            private readonly Vector2 from;
            private readonly float left,right;
            private readonly bool hanging;
            private readonly int width,height,boost,hook;
            private readonly (int Mode,CompanionMountChoice[] Mounts) mode;
            private readonly Point barrier;
            private readonly int startTile,endTile,obstacle,revision;
            private readonly Rectangle corridor;
            private readonly CompanionZoneMap zones;
            private readonly bool flight,rocket,carpet,dash;
            private readonly int doorRevision;
            private readonly (int Platform,int Rope,int Dirt,int Stone)? supply;

            private static int Surface(Point p)
            {
                if (!CompanionNativeContact.Loaded(p.X,p.Y)) return -1;
                var t=Main.tile[p.X,p.Y];
                return !t.nactive() ? 0 : (1+t.type)*16+t.slope()+(t.halfBrick() ? 8 : 0);
            }

            // Failure to enter a level floor can be shared by nearby
            // stands on that very floor. Stop at the first step, edge,
            // liquid, mechanism or unknown column. This is an admission
            // filter for offers, not a route or a claim that the area
            // is unreachable. A released but incomplete search may
            // share this short deferral only without any forward motion.
            private static byte WalkColumn(ConstructionOrder order,int x,int y,int rows,byte support)
            {
                byte surface=0;
                for (int i=0;i<=rows;i++)
                {
                    if (!order.Inspect() || CompanionZones.Current.Has(x,y-i,ZoneKind.Move)) return 0;
                    byte kind=CompanionRouteGrid.Classify(x,y-i);
                    if (i==0)
                    {
                        if (kind!=support && support!=CompanionRouteGrid.Platform) return 0;
                        surface=kind;
                    }
                    if (kind!=CompanionRouteGrid.Air && (i!=0 || kind!=support)) return 0;
                    var t=Main.tile[x,y-i];
                    if (t.liquid>0 || t.actuator() || t.slope()!=0 || t.halfBrick() ||
                        (kind==CompanionRouteGrid.Air ? t.active() : kind==CompanionRouteGrid.Platform ?
                            t.type!=Terraria.ID.TileID.Platforms : Main.tileFrameImportant[t.type] || Main.tileSand[t.type])) return 0;
                }
                return surface;
            }

            internal BlockedApproach(Actor actor,WorldUse work,TaskTravel trip,ConstructionOrder order,Vector2 departure)
            {
                var body=actor.Body;
                To=trip?.Feet ?? new Vector2(work.Point.X*16+8,work.Point.Y*16);
                from=departure;
                Returned=Vector2.DistanceSquared(body.Bottom,departure)<=body.width*body.width;
                width=body.width;
                height=body.height;
                hanging=trip?.HookFace.HasValue==true;
                // Only a refusal of the entire high hand depends on
                // construction supply. Adding material can open a new
                // approach without changing the old path to a stand.
                supply=trip==null ? ScaffoldStock(actor) : ((int,int,int,int)?)null;
                mode=actor.Behavior.Navigator.ConstructionMode;
                boost=ConstructionReach(body,work.Selected,work.Operation);
                var mobility=actor.Mobility;
                ref var state=ref mobility.Observed;
                hook=state.HookType;
                flight=state.WingTime>0 || state.MountFlightTime>0;
                rocket=state.RocketAvailable;
                carpet=state.CarpetAvailable;
                dash=state.DashReady;
                doorRevision=mobility.DoorRevision;
                zones=CompanionZones.Current;
                revision=CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainStamp ?? 0;
                // The world owner's bounded history covers intermediate
                // doors and hook sweeps, even far above the launch point.
                // A missing or delayed publication cannot make this permanent.
                Point first=from.ToTileCoordinates(),last=To.ToTileCoordinates();
                int above=1+(height+15)/16;
                endTile=Surface(last);
                byte floor=endTile==(1+Terraria.ID.TileID.Platforms)*16 ? CompanionRouteGrid.Platform : CompanionRouteGrid.Solid;
                left=right=To.X;
                // On a vertical air pass the horizontal destination is
                // generated from the current body pixel. Returning to
                // that very launch must not buy another copy of the pass.
                if (Returned && trip?.AirWork==true && work.Removal?.Region!=null && To.X==from.X &&
                    To.Y<from.Y-height && order.Scaffold?.Using!=true && !flight && !body.mount.Active)
                {
                    left=To.X-width*.5f;
                    right=To.X+width*.5f;
                }
                int a=last.X,b=last.X;
                if (trip!=null && (order.Journey.Rejected || order.Journey.Unmoved && body.velocity.LengthSquared()<.01f) &&
                    !hanging && !trip.AirWork && !body.mount.Active && body.gravDir==1 && To.Y%16==0 &&
                    Math.Abs(To.Y-from.Y)>=height && WalkColumn(order,last.X,last.Y,above-1,floor)==floor)
                {
                    // Alternate from the centre so even a small page
                    // allowance covers both shoulders before widening.
                    byte lower=floor,upper=floor;
                    for (int i=0;i<5 && (lower==floor || upper==floor);i++)
                    {
                        if (lower==floor && (lower=WalkColumn(order,a-1,last.Y,above-1,floor))==floor) a--;
                        if (upper==floor && (upper=WalkColumn(order,b+1,last.Y,above-1,floor))==floor) b++;
                    }
                    // A platform edge can put one shoulder into open
                    // space. Include it only on a continuous surface
                    // with the whole adjacent column checked above.
                    float lo=a*16+width*.5f,hi=(b+1)*16-width*.5f;
                    if (floor==CompanionRouteGrid.Platform && width<=32 && a!=b)
                    {
                        if (lower==CompanionRouteGrid.Air) lo=Math.Min(lo,a*16+8);
                        if (upper==CompanionRouteGrid.Air) hi=Math.Max(hi,b*16+8);
                    }
                    if (To.X>=lo && To.X<=hi) { left=lo; right=hi; }
                }
                corridor=ApproachBounds(body,first,a,b,last.Y);
                // A search which never gained a departure has proved
                // only the entrance unusable. Broad tile invalidations
                // around distant work must not reopen it. Cover the
                // nearest takeoff and both shoulders of an ordinary jump.
                // The actual receiver is still compared independently.
                if (order.Journey.Unmoved && first.Y>last.Y+above &&
                    Vector2.DistanceSquared(body.Bottom,from)<=width*width &&
                    !body.mount.Active && body.gravDir==1 && !flight)
                {
                    int span=Math.Max(above,(int)Math.Ceiling(CompanionRouteGrid.JumpRise(state)/16));
                    corridor=new Rectangle(first.X-span,first.Y-span-above,span*2+1,span+above+2);
                }
                startTile=Surface(from.ToTileCoordinates());
                int x=(int)(from.X/16),y=(int)((from.Y-height)/16);
                // The closest ceiling is a common cause of a failed ascent.
                // Never infer that another entrance or another lip is shut.
                for (int i=0;i<StationSampleRadius && y>To.Y/16 && y>5;i++,y--)
                    if (CompanionRouteGrid.Classify(x,y)==CompanionRouteGrid.Solid) break;
                barrier=new Point(x,y);
                obstacle=Surface(barrier);
            }

            internal bool SameEndpoints(BlockedApproach other) =>
                from.ToTileCoordinates()==other.from.ToTileCoordinates() && To.ToTileCoordinates()==other.To.ToTileCoordinates();

            internal bool Matches(Actor actor,WorldUse work,Vector2 feet,bool hang)
            {
                if (hang!=hanging || feet.Y!=To.Y || (feet.X<left || feet.X>right) &&
                    (hang || Math.Abs(feet.X-To.X)>1 || feet.ToTileCoordinates()!=To.ToTileCoordinates())) return false;
                var body=actor.Body;
                // A return to the same part of the floor after a failed
                // ascent can finish a few tiles to one side. Share this
                // receiver only when both launches are below the allowed
                // works and the new one has gained no altitude.
                var region=work.Removal?.Region;
                if (region!=null &&
                    from.Y>region.Bounds.BottomExclusive*16 && body.Bottom.Y>=from.Y-1 &&
                    Math.Abs(body.Bottom.X-from.X)<=StationSampleRadius*16 && from.Y-To.Y>body.height &&
                    CompanionNativeContact.ObservedSupport(body))
                    return Current(actor,work.Selected,work.Operation,from);
                return Current(actor,work.Selected,work.Operation);
            }

            // The native contact at rest on a slope tracks the horizontal
            // edge of the player. Require both poses to lie on the very
            // same inclined tile. No sharing across a step or in flight.
            private bool OnSameRamp(Player body,Vector2 at)
            {
                if (body.gravDir!=1 || body.mount.Active || body.velocity.Y!=0 ||
                    (int)(at.Y/16)!=(int)(from.Y/16)) return false;
                var delta=at-from;
                int dir=Math.Sign(delta.X*delta.Y);
                if (dir==0 || Math.Abs(delta.X-dir*delta.Y)>1) return false;
                float edge=from.X-dir*width*.5f;
                int x=(int)(edge/16), y=(int)(from.Y/16);
                if ((int)((edge+delta.X)/16)!=x || !CompanionNativeContact.Loaded(x,y)) return false;
                var tile=Main.tile[x,y];
                return tile.nactive() && Main.tileSolid[tile.type] && !Main.tileSolidTop[tile.type] &&
                    tile.slope()==(dir>0 ? 1 : 2) &&
                    Math.Abs((from.Y-y*16)-(dir>0 ? edge-x*16 : (x+1)*16-edge))<=1;
            }

            internal bool Current(Actor actor,Item tool,string operation,Vector2? launch=null)
            {
                var body=actor.Body;
                var origin=launch ?? body.Bottom;
                if (width!=body.width || height!=body.height ||
                    supply.HasValue && AddedScaffoldStock(supply.Value,ScaffoldStock(actor)) ||
                    Math.Abs(from.X-origin.X)>width || Math.Abs(from.Y-origin.Y)>1 && !OnSameRamp(body,origin) ||
                    hook!=actor.Mobility.Observed.HookType || !mode.Equals(actor.Behavior.Navigator.ConstructionMode) ||
                    boost!=ConstructionReach(body,tool,operation)) return false;
                ref var state=ref actor.Mobility.Observed;
                if (!state.Ready || state.Wet || state.Pulley || state.Controlled ||
                    flight!=(state.WingTime>0 || state.MountFlightTime>0) ||
                    rocket!=state.RocketAvailable || carpet!=state.CarpetAvailable || dash!=state.DashReady ||
                    doorRevision!=actor.Mobility.DoorRevision || zones!=CompanionZones.Current ||
                    startTile<0 || endTile<0 || obstacle<0 ||
                    CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainChanged(corridor,revision)==true)
                    return false;
                return startTile==Surface(from.ToTileCoordinates()) && endTile==Surface(To.ToTileCoordinates()) &&
                    obstacle==Surface(barrier);
            }
        }

        // A known first edge still needs a safe local action. Consult
        // the order only after the selector has tried this actual body.
        // A new walk, direction, jump, or equipment action remains free.
        internal static bool RepeatedDeparture(TaskTravel trip,CompanionRoutePath route,CompanionStepSelector.Program proposed)
        {
            if (trip.LocalHold || trip.Temporary || trip.AirWork || trip.Arrived ||
                !(trip.Attempt?.State is BlueprintWork task) || task.Order==null || task.Work?.Arrival==null) return false;
            // Waiting on a graph must not spend a known head strike.
            // Its actual reply can still send the body somewhere else.
            if (route==null)
                return task.Order.Journey.SameRoof(trip,task.Work,proposed.Direction);
            if (!(trip.Departure is Vector2 launch) || task.Work.Removal?.Region==null ||
                task.Work.Anchor!=null || task.Work.RemovalProgress!=0 || task.Work.Scaffold) return false;
            var actor=trip.Attempt.Actor;
            var body=actor.Body;
            if (body.Bottom!=launch || body.velocity!=Vector2.Zero || body.gravDir!=1 ||
                body.mount.Active || actor.Mobility.LiveHook(body)) return false;
            return task.Order.Journey.SpentDeparture(trip,task,route,proposed);
        }

        // One progress watermark per travel request. Reissuing an identical
        // destination cannot claim another request's action or progress.
        // The navigator owns passage failures and completed manoeuvres.
        private struct ConstructionTravel
        {
            private TaskTravel current;
            private long sequence;
            private uint advanced;
            private bool reviewed, away, lifted;
            private Vector2? lowStart;
            private BlockedApproach? lowRoof;
            private int lowSide, roofRevision;

            // The failure belongs to a delivered jump and its support.
            // A new target above the same low roof can use a different
            // direction, another step or any valid route from the planner.
            internal bool SameRoof(TaskTravel trip,WorldUse work,int direction)
            {
                if (direction==0 || direction!=lowSide || !lowRoof.HasValue || work.Scaffold ||
                    trip.HookFace.HasValue || !ConstructionPlacement(work)) return false;
                var actor=trip.Attempt.Actor;
                var body=actor.Body;
                var at=body.Bottom;
                var roof=lowRoof.Value;
                if (at.Y!=roof.Launch.Y || Math.Abs(at.X-roof.Launch.X)>body.width*.5f ||
                    Math.Sign(trip.Feet.X-at.X)!=direction || body.gravDir!=1 || body.mount.Active ||
                    actor.Mobility.LiveHook(body) || at.Y<=(work.Point.Y+work.Arrival.VerticalRadius)*16) return false;
                if (roof.Current(actor,work.Selected,work.Operation)) return true;
                lowRoof=null;
                return false;
            }

            private bool ReturnedToStep(Actor actor,WorldUse work,bool supported,CompanionNavigationProgress result)
            {
                var nav=actor.Behavior.Navigator;
                var body=actor.Body;
                var at=body.Bottom;
                if (work?.Arrival==null || work.Scaffold || !ConstructionPlacement(work) || current.AirWork ||
                    current.Arrived || current.HookFace.HasValue || nav.RequiresReceiver || nav.ReservedHook!=null ||
                    body.gravDir!=1 || body.mount.Active || body.wet || actor.Mobility.LiveHook(body) ||
                    at.Y<=(work.Point.Y+work.Arrival.VerticalRadius)*16 ||
                    result.QueryStatus==NavigationQueryStatus.ReadyPrefix)
                { lowStart=null; return false; }
                int side=Math.Sign(current.Feet.X-at.X);
                if (!supported)
                {
                    if (!lifted && side!=0)
                    {
                        lowStart=nav.WorkJumpStart(side);
                        roofRevision=CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainStamp ?? 0;
                    }
                    if (at.Y<lowStart?.Y-CompanionTravelGeometry.RouteProgressEpsilon) lowStart=null;
                    return false;
                }
                var origin=lowStart;
                lowStart=null;
                if (result.QueryStatus!=NavigationQueryStatus.NoRouteInKnownGraph ||
                    result.Waiting!=CompanionNavigationWait.None || nav.ActionCommitted) return false;
                if (SameRoof(current,work,side)) return true;
                // A head strike which drops us onto the neighbouring
                // step counts only on contact, in unchanged terrain.
                if (lifted && origin is Vector2 start && at.Y>=start.Y && at.Y-start.Y<=16 &&
                    Math.Abs(start.X-at.X)<=body.width && current.Attempt?.State is BlueprintWork state &&
                    CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainStamp==roofRevision)
                {
                    lowSide=side;
                    lowRoof=new BlockedApproach(actor,work,current,state.Order,start);
                }
                // NoProgressFrames counts grounded observations. A loop
                // through several airborne legs can return to the last
                // credited step many times before that count expires.
                return lifted && Main.GameUpdateCount-advanced>=CompanionTravelGeometry.RouteAbandonFrames &&
                    nav.BackAtProgressStep(at);
            }

            private Vector2? launch;
            private bool rose;
            private int terrain,mode;

            // A trip can start in the air or climb onto a new step.
            // Observe a full up-and-back motion at the actual obstruction.
            // Crossing a column, entering hand range, changing support or
            // handing control away invalidates the observation.
            private bool ReturnedToLaunch(Actor actor,WorldUse work,bool supported)
            {
                var body=actor.Body;
                var at=body.Bottom;
                if (work?.Arrival==null || work.Scaffold || work.Anchor!=null || work.RemovalProgress!=0 ||
                    current.AirWork || current.Arrived || current.HookFace.HasValue || body.gravDir!=1 ||
                    body.mount.Active || actor.Mobility.LiveHook(body) ||
                    at.Y<=(work.Point.Y+work.Arrival.VerticalRadius)*16)
                { launch=null; return false; }
                int capability=actor.Behavior.Navigator.ConstructionMode.Mode;
                if (launch is Vector2 start && at.X==start.X && at.Y<=start.Y && mode==capability)
                {
                    rose|=at.Y<start.Y-body.width;
                    if (!supported) return false;
                    if (at==start && rose)
                    {
                        // Another worker may be building elsewhere during
                        // the jump. Check only the passage, only on return.
                        var end=current.Feet.ToTileCoordinates();
                        var bounds=ApproachBounds(body,start.ToTileCoordinates(),end.X,end.X,end.Y);
                        if (CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainChanged(bounds,terrain)!=true)
                            return true;
                    }
                }
                launch=supported ? at : (Vector2?)null;
                terrain=CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainStamp ?? 0;
                mode=capability;
                rose=false;
                return false;
            }
            private Vector2? apex;
            private int riseSide,riseMoves,riseDamage;
            private Point? raisedFor;
            private bool missedShot;
            private bool climbing,descended;
            private (Vector2 feet,int mount,Vector2? peak)? takeoff;
            private bool groundedLift;
            internal bool RepeatedLift { get; private set; }

            // A wing or mount can be flying continuously while the hand
            // never comes any closer. Require a complete drop and another
            // ascent at the very same column, with no higher contact.
            // A crossing, a new stroke or a hook receives its own attempt.
            private bool RepeatLift(Actor actor,WorldUse work,Point? anchor=null,bool supported=false)
            {
                var body=actor.Body;
                var at=body.Bottom;
                if (work?.Removal?.Region==null || work.Arrival==null || work.Scaffold ||
                    work.Anchor!=null || current.AirWork || current.Arrived ||
                    body.gravDir!=1 || actor.Mobility.LiveHook(body) ||
                    !(current.Attempt?.State is BlueprintWork task))
                { apex=null; return false; }
                if (current.HookFace is Point face)
                {
                    // A named perch is not yet a shot. Only a completed,
                    // limited search and an actual retreat can retire it.
                    // A booked hook, intermediate support or usable route
                    // still belongs to navigation.
                    apex=null;
                    var nav=actor.Behavior.Navigator;
                    return supported && !nav.ActionCommitted && !body.mount.Active &&
                        !actor.Mobility.Observed.WingAbilities && face==work.Point &&
                        nav.QueryStatus==NavigationQueryStatus.NeedsMoreRegion &&
                        task.Order.ReturnedFromFace(actor,work,task.Moves);
                }
                if (!actor.Mobility.Observed.WingAbilities && !body.mount.Active)
                { apex=null; return false; }
                int side=Math.Sign(current.Feet.X-at.X);
                // Each verified cut may need another lift. Damage left
                // from a previous stroke cannot renew a failed arc.
                if (!apex.HasValue || Math.Abs(at.X-apex.Value.X)>1 || task.Moves!=riseMoves ||
                    riseDamage!=work.RemovalProgress || riseSide!=side || raisedFor!=anchor)
                {
                    raisedFor=anchor;
                    riseSide=side;
                    riseMoves=task.Moves;
                    riseDamage=work.RemovalProgress;
                    apex=at;
                    climbing=descended=false;
                    takeoff=null;
                }
                // A low roof can stop a mounted lift within one body height.
                // Require a fresh observed landing on the very same feet and
                // an identical second crest before giving up that approach.
                if (!body.mount.Active || anchor.HasValue || takeoff?.mount!=body.mount.Type) takeoff=null;
                if (supported && body.mount.Active && !anchor.HasValue && !climbing)
                {
                    if (takeoff?.feet!=at) takeoff=(at,body.mount.Type,(Vector2?)null);
                    groundedLift=true;
                }
                if (at.Y<apex.Value.Y-1)
                {
                    apex=at;
                    descended=false;
                }
                if (at.Y>apex.Value.Y+body.height) descended=true;
                if (body.velocity.Y<0) { climbing=true; return false; }
                if (!climbing) return false;
                climbing=false;
                bool repeated=descended && Math.Abs(at.Y-apex.Value.Y)<=1;
                if (groundedLift && takeoff.HasValue && at.Y<takeoff.Value.feet.Y-1)
                {
                    var arc=takeoff.Value;
                    repeated|=arc.peak==at;
                    takeoff=(arc.feet,arc.mount,(Vector2?)at);
                }
                groundedLift=false;
                descended=false;
                apex=at;
                return repeated && (Math.Abs(work.Point.X*16+8-at.X)>work.Arrival.HorizontalRadius*16 ||
                    at.Y>(work.Point.Y+work.Arrival.VerticalRadius)*16);
            }

            private bool sampled;
            private int? firstInput;
            private (BlockedApproach path,int input,int moves)? returnedStart;

            // A destination beyond the second bend can differ without
            // offering a different way out. Save only those first edges
            // and the actual ground proposal, never the path or prediction.
            private TaskTravel prefixTrip;
            private readonly struct Departure
            {
                private readonly (Vector2,Vector2,Vector2,CompanionRouteMove,CompanionRouteMove) route;
                private readonly (CompanionStepSelector.Kind,int,int,int) action;

                internal Departure(CompanionRoutePath path,CompanionStepSelector.Program proposed)
                {
                    route=(path.Points[0],path.Points[1],path.Points[2],path.Moves[0],path.Moves[1]);
                    action=(proposed.Kind,proposed.Direction,proposed.JumpHold,proposed.ReleasePrefix);
                }

                internal bool Same(Departure other) => route.Equals(other.route) && action.Equals(other.action);
            }

            private Departure prefix;
            private (BlockedApproach path,int moves,Departure edge)? failedPrefix;
            private bool declined;

            internal bool SpentDeparture(TaskTravel trip,BlueprintWork task,CompanionRoutePath route,
                CompanionStepSelector.Program proposed)
            {
                if (trip==prefixTrip) return false;
                prefixTrip=trip;
                declined=false;
                prefix=new Departure(route,proposed);
                if (!failedPrefix.HasValue) return false;
                var seen=failedPrefix.Value;
                var launch=trip.Departure.Value;
                declined=seen.moves==task.Moves && seen.path.Launch==launch && prefix.Same(seen.edge) &&
                    Math.Sign(seen.path.To.X-launch.X)==Math.Sign(trip.Feet.X-launch.X) &&
                    seen.path.Current(trip.Attempt.Actor,task.Work.Selected,task.Work.Operation,launch);
                return declined;
            }

            // The receiver can change while the local walk out of a
            // pocket, or the refusal to move at all, stays identical.
            // Keep only the last realised failure on this order.
            internal void RememberStart(TaskTravel trip,BlockedApproach path)
            {
                // Remember only a released trip which never moved its
                // progress mark and ended at precisely the same launch.
                if (trip==prefixTrip && !declined && current==trip && Unmoved && path.Returned &&
                    trip.Attempt.Actor.Body.Bottom==path.Launch && trip.Attempt.State is BlueprintWork prior)
                    failedPrefix=(path,prior.Moves,prefix);
                if (current==trip && Released && path.Returned && firstInput.HasValue &&
                    (away || firstInput.Value==0 && Unmoved) && trip.Attempt?.State is BlueprintWork task)
                    returnedStart=(path,firstInput.Value,task.Moves);
            }

            private bool ReplayingStart(Actor actor,WorldUse work)
            {
                if (sampled || work?.Arrival==null || !(current.Departure is Vector2 origin)) return false;
                sampled=true;
                var body=actor.Body;
                if (current.AirWork || work.Scaffold || current.Arrived || work.Anchor!=null ||
                    work.RemovalProgress!=0 || body.gravDir!=1 || body.mount.Active ||
                    actor.Mobility.LiveHook(body) ||
                    Vector2.DistanceSquared(body.Bottom,origin)>body.width*body.width) return false;
                bool high=current.Feet.Y<origin.Y-body.height;
                if (!high && !ConstructionPlacement(work)) return false;
                firstInput=actor.Behavior.Navigator.UnroutedStart(high);
                if (!firstInput.HasValue || !returnedStart.HasValue ||
                    !(current.Attempt?.State is BlueprintWork task)) return false;
                var previous=returnedStart.Value;
                // Use the real support columns under both feet. Sliding
                // on them is not a new launch. Crossing an edge is.
                var before=previous.path.Launch;
                float half=body.width*.5f;
                bool matched=previous.moves==task.Moves && previous.input==firstInput &&
                    (int)((origin.X-half)/16)==(int)((before.X-half)/16) &&
                    Math.Ceiling((origin.X+half)/16)==Math.Ceiling((before.X+half)/16) &&
                    Math.Sign(previous.path.To.X-before.X)==Math.Sign(current.Feet.X-origin.X) &&
                    previous.path.Current(actor,work.Selected,work.Operation,origin);
                // A declined offer is not a newly observed return. Keep
                // the original corridor and the terrain it depended on.
                if (matched) firstInput=null;
                return matched;
            }

            internal bool ReviewHand { get; private set; }
            internal bool Released { get; private set; }
            internal bool Rejected { get; private set; }
            internal bool Unmoved => Released && sequence==0;
            // The owner's planning clock can pause while defence or
            // an explicit command controls the actor. A later offer is
            // timed from its own start, never from this paused journey.
            internal void Pause(TaskTravel trip)
            {
                if (current!=null && current==trip) { advanced++; launch=null; }
            }

            internal bool Observe(Actor actor,uint start,uint allowance,WorldUse work=null,bool supported=false)
            {
                var trip=actor.TaskTravel;
                var nav=actor.Behavior.Navigator;
                uint now=Main.GameUpdateCount;
                if (current!=trip)
                {
                    // A confirmed repeat can be compared with the next
                    // actual arc. RepeatLift still requires a fresh launch
                    // on the same support, direction, mount and work state.
                    if (!RepeatedLift) takeoff=null;
                    current=trip; advanced=start; sequence=0; lifted=reviewed=away=sampled=false; lowStart=null;
                    firstInput=null; missedShot=false; launch=null;
                }
                ReviewHand=Released=Rejected=RepeatedLift=false;
                if (trip==null || trip.LocalHold) return now-start>=allowance;
                if (trip.Temporary) { lifted=false; lowStart=launch=null; return false; }
                // Reserving the same hook during a failed lift is not a
                // shot. Wait for the receiver's own retirement and yield
                // the failed approach only while the hand is still free.
                if (nav.ReservedHook is Point hook && nav.RequiresReceiver)
                    missedShot=RepeatLift(actor,work,hook);
                else if (missedShot && !nav.RequiresReceiver && nav.ReservedHook==null &&
                    !trip.Arrived && !actor.Mobility.LiveHook(actor.Body) && work?.Anchor==null &&
                    work?.RemovalProgress==riseDamage && nav.NoProgressFrames>=CompanionTravelGeometry.RouteAbandonFrames)
                {
                    RepeatedLift=Released=true;
                    return true;
                }
                if (nav.ReadWorkTravel(trip,out var result))
                {
                    // The same trip may return after the navigator has
                    // accepted a pause position. Only a real advance on
                    // this trip can count. Compare its original serial
                    // so neither a reset nor a replay renews the clock.
                    long serial=result.ProgressOrigin+result.ProgressSequence;
                    if (result.ProgressSequence>0 && serial>sequence)
                    {
                        sequence=serial;
                        launch=null;
                        reviewed=false;
                        advanced=now;
                        if (work!=null) work.AdvancedAt=now;
                    }
                    bool retraced=ReturnedToStep(actor,work,supported,result);
                    lifted=!supported && result.Waiting==CompanionNavigationWait.NativeAction && !nav.RequiresReceiver;
                    bool landedBack=false;
                    if (nav.RequiresReceiver || nav.ReservedHook!=null ||
                        result.Waiting==CompanionNavigationWait.WorldData ||
                        result.Waiting==CompanionNavigationWait.TemporaryControl)
                        launch=null;
                    else landedBack=ReturnedToLaunch(actor,work,supported);
                    if (!nav.RequiresReceiver && nav.ReservedHook==null &&
                        (result.Waiting==CompanionNavigationWait.None ||
                         result.Waiting==CompanionNavigationWait.NativeAction) && RepeatLift(actor,work,supported:supported))
                    {
                        RepeatedLift=Released=true;
                        return true;
                    }
                    if (result.Waiting!=CompanionNavigationWait.None || nav.RequiresReceiver) return false;
                    if (trip==prefixTrip && declined && sequence==0 && !nav.ActionCommitted ||
                        ReplayingStart(actor,work))
                    {
                        Released=true;
                        return true;
                    }
                    if (trip.Arrived) return now-advanced>=allowance;
                    // As with a limited build approach, release a spent
                    // survey at the same obstruction. There is neither
                    // a route prefix nor a running search or an action
                    // to preserve. This is NOT evidence of a sealed wall.
                    bool returned=retraced || landedBack && now-advanced>=CompanionTravelGeometry.RouteAbandonFrames &&
                        result.QueryStatus==NavigationQueryStatus.NeedsMoreRegion;
                    // An airborne dispatch could not check a departure.
                    // Recheck it once on real support, without dropping
                    // a running search, an action or a usable route.
                    if (!sampled && !trip.Departure.HasValue && sequence==0 && supported &&
                        launch.HasValue && !nav.ActionCommitted && (result.QueryStatus==NavigationQueryStatus.Idle ||
                        result.QueryStatus==NavigationQueryStatus.NeedsMoreRegion) &&
                        trip.Attempt?.State is BlueprintWork task)
                    {
                        sampled=true;
                        returned|=task.Order?.RepeatsApproach(actor,work,trip.Feet)==true;
                    }
                    if (work!=null && trip.Departure is Vector2 startFeet)
                    {
                        var body=actor.Body;
                        float distance=Vector2.DistanceSquared(body.Bottom,startFeet);
                        away|=distance>body.width*body.width;
                        returned|=away && distance<=16*16 && now-advanced>=CompanionTravelGeometry.RouteAbandonFrames &&
                            (result.QueryStatus==NavigationQueryStatus.ReadyPrefix ||
                             result.QueryStatus==NavigationQueryStatus.NeedsMoreRegion) &&
                            CompanionNativeContact.ObservedSupport(body);
                    }
                    if (work!=null && work.RemovalProgress==0 && !trip.AirWork &&
                        !nav.ActionCommitted && nav.ReservedHook==null &&
                        (returned || (work.Removal?.Region!=null || ConstructionPlacement(work) &&
                            !work.Scaffold && work.Arrival!=null && actor.Body.Bottom.Y>(work.Arrival.Y+work.Arrival.VerticalRadius)*16) &&
                            nav.FixedStandSearchLimited(trip.Feet)))
                    {
                        if (landedBack) work.Arrival.Launch=launch;
                        Released=true;
                        return true;
                    }
                    // On reaching a new obstruction, consider work now
                    // in reach before waiting on a longer detour. This
                    // does not consume or reject the current approach.
                    if (!reviewed && work?.Removal?.Region!=null && work.RemovalProgress==0 &&
                        sequence>0 && !nav.ActionCommitted && nav.ReservedHook==null &&
                        actor.Body.velocity.LengthSquared()<.01f &&
                        (result.QueryStatus==NavigationQueryStatus.NeedsMoreRegion ||
                         result.Scope==CompanionNavigationFailureScope.Route) &&
                        CompanionNativeContact.ObservedSupport(actor.Body))
                        ReviewHand=reviewed=true;
                    if (result.Scope==CompanionNavigationFailureScope.Standpoint)
                    {
                        Released=true;
                        Rejected=result.QueryStatus!=NavigationQueryStatus.NeedsMoreRegion;
                        return true;
                    }
                }
                else { lifted=false; lowStart=launch=null; }
                return !nav.ActionCommitted && now-(work?.AdvancedAt ?? advanced)>=allowance;
            }
        }

        private static bool TravelFailed(Actor actor,ConstructionOrder order,uint start,uint allowance) =>
            Main.GameUpdateCount-start>=3600 || order.Journey.Observe(actor,start,allowance);

        // Ordinary stands and elevated approaches share one handoff. A
        // waypoint may receive a worker, a hook may receive the hand, or
        // actual reach may render the whole arrival unnecessary. A rejected
        // stand releases only this offer, not the layer or the scan cursor.
        private bool AdvanceConstructionTravel(TaskExecution step,BlueprintWork state)
        {
            var actor=step.Actor;
            var order=state.Order;
            var trip=actor.TaskTravel;
            var work=state.Work;
            var perch=order.Perch;
            if (perch?.Travel!=null && perch.Travel!=trip) order.Perch=perch=null;
            if (trip==null && work?.CheckLocalRemoval==true)
                return RecheckLocalRemoval(step,state);
            if (trip==null || trip.LocalHold) return false;
            bool ledge=perch?.Travel!=null;
            bool climbing=ledge && !perch.Edge.HasValue;
            if (!ledge && work?.Arrival==null) return false;
            uint start=work?.Started ?? perch?.Started ?? Main.GameUpdateCount;
            bool expired=Main.GameUpdateCount-start>=3600;
            var body=actor.Body;
            var nav=actor.Behavior.Navigator;
            bool supported=!trip.Temporary && CompanionNativeContact.ObservedSupport(body);
            bool failed=order.Journey.Observe(actor,start,300,work,supported);
            bool landed=ledge && !trip.HookFace.HasValue && supported &&
                (trip.Arrived || Vector2.DistanceSquared(body.Bottom,trip.Feet)<=12*12) &&
                Math.Abs(body.velocity.X)<=(climbing ? .01f : 1f);
            bool changed=climbing && actor.Mobility.Observed.Ready && perch.Hook!=actor.Mobility.Observed.HookType;
            if (climbing && !expired && !changed && !trip.Temporary && work?.Selected?.type==state.MaterialType &&
                (work.Anchor!=null && CanWorkFromHook(actor,work) ||
                !supported && UseAscent(step,state,perch) ||
                supported && !landed && !nav.RequiresReceiver && nav.ReservedHook==null &&
                !actor.Mobility.LiveHook(body) && ActorTileReachReady(body) &&
                !UnderFoot(work.Removal.Bounds,body,body.Bottom) &&
                body.IsInTileInteractionRange(work.Point.X,work.Point.Y,ActorTileReach(body),
                    ConstructionReach(body,work.Selected,work.Operation))))
            {
                // AdvanceWorldUse is still the sole admission path. In
                // particular no early cut can bypass support protection.
                order.Perch=null;
                SetTaskTravel(actor,null);
                return false;
            }
            if (!expired && (trip.Temporary || nav.RequiresReceiver)) return ledge;
            if (landed || changed)
            {
                if (climbing && landed && work!=null && !perch.Intermediate)
                {
                    int side=order.RedDirection(work.Point.Y);
                    int skipped=(work.Point.X-(int)(trip.Feet.X/16))*side;
                    if (skipped>0 && skipped<=order.Column)
                    {
                        order.Column-=skipped;
                        order.Excluded=order.Layer=0;
                    }
                }
                if (climbing || perch.Sign==0) order.Perch=null;
                else perch.Travel=null;
                SetTaskTravel(actor,null);
                state.Work=null;
                return true;
            }
            if (!failed && !expired)
            {
                if (order.Journey.ReviewHand && order.Excluded==0 && !actor.Mobility.LiveHook(body))
                {
                    if (RecheckLocalRemoval(step,state)) order.LocalCursor=0;
                    if (work!=state.Work)
                    {
                        order.Perch=null;
                        SetTaskTravel(actor,null);
                        return false;
                    }
                }
                if (!ledge && order.Frontier!=null) RotateLimitedStand(actor,order,work);
                return ledge;
            }
            if (ledge && !climbing)
            {
                // Keep the run boundary while the ordinary scan offers
                // the reachable part behind us. Do not republish this run.
                perch.Travel=null;
                SetTaskTravel(actor,null);
                return true;
            }
            if (expired || order.Journey.RepeatedLift)
            {
                order.Perch=null;
                SkipConstructionWork(step,state,ConstructionGap.Route);
                return true;
            }
            // A timed-out departure is evidence about this approach too.
            // Only a positive refusal merits a whole boundary survey.
            order.Stall(actor,work);
            if (order.Journey.Rejected)
            {
                var site=order.Site;
                if (order.Boundary==null)
                    order.Boundary=new WorkBoundary(new Rectangle(site.X,site.Y,
                        site.View?.Width ?? site.Red.Bounds.RightExclusive-site.X,
                        site.View?.Height ?? site.Red.Bounds.BottomExclusive-site.Y));
                order.Boundary.Begin(actor,trip.HookFace.HasValue
                    ? trip.Feet+new Vector2(0,16+body.height) : trip.Feet);
            }
            order.Perch=null;
            var area=work.Arrival;
            if (!trip.HookFace.HasValue) area.Offered.Add(trip.Feet);
            area.ReturnedStands++;
            if (order.Journey.Rejected) area.RejectedRoute=true;
            else area.UnprovenRoute=true;
            SetTaskTravel(actor,null);
            // A bounded route search can release a stand without
            // disproving it. It is still time to reconsider the actual
            // hand, particularly after walking up to the near wall.
            if (work.Removal?.Region==null || !order.Journey.Released || order.Excluded!=0)
                return order.Boundary?.Pending==true;
            work.CheckLocalRemoval=true;
            return order.Boundary?.Pending==true || RecheckLocalRemoval(step,state);
        }

        // The hand volume at a blocked passage can be far from the one
        // searched at dispatch. Use the same bounded red scan from here
        // before asking for another route. Never spend an out-of-selection
        // tile to open a way. A new hand must pass ordinary admission.
        private bool RecheckLocalRemoval(TaskExecution step,BlueprintWork state)
        {
            var actor=step.Actor;
            var work=state.Work;
            var body=actor.Body;
            if (actor.TaskWorldHand==null && work.Anchor==null && work.RemovalProgress==0 &&
                CompanionNativeContact.ObservedSupport(body) && ActorTileReachReady(body) &&
                ReferenceEquals(body.inventory[work.Chosen],work.Selected) &&
                !body.IsInTileInteractionRange(work.Point.X,work.Point.Y,ActorTileReach(body),
                    ConstructionReach(body,work.Selected,work.Operation)))
            {
                if (LocalRemoval(actor,state,work.Removal.Layer,work.Chosen,null,out var nearby,out bool pending))
                {
                    int slot=RemovalSlot(actor,state.Owner,nearby,out bool here);
                    if (slot>=0 && here)
                    {
                        state.Work=RemovalWork(step,state,nearby,slot);
                        state.MaterialType=state.Work.Selected.type;
                    }
                }
                else if (pending) return true;
                else if (work.CheckLocalRemoval && state.Order.Journey.Unmoved &&
                    body.velocity.LengthSquared()<.01f && !actor.Mobility.LiveHook(body))
                    CheckAdjacentReach(step,state,work);
            }
            state.Order.LocalCursor=0;
            work.CheckLocalRemoval=false;
            return false;
        }

        // A supported step can put one more column in hand range. Try
        // the requested cell itself before seeking a distant stand. If
        // that stand failed, the original local scan can also use this
        // step to reach a different target without widening the job.
        private bool CheckAdjacentReach(TaskExecution step,BlueprintWork state,WorldUse work,ArrivalSearch requested=null)
        {
            var actor=step.Actor;
            var body=actor.Body;
            if (body.mount.Active || body.gravDir!=1 || work.Removal.Region==null ||
                work.Operation!="mine" && work.Operation!="remove_wall") return false;
            int dir=Math.Sign(work.Point.X*16+8-body.Bottom.X);
            int boost=ConstructionReach(body,work.Selected,work.Operation);
            var reach=ActorTileReach(body);
            reach.GetTileRegion(body,out int left,out int top,out int right,out _,boost);
            int x=dir>0 ? right+1 : left-1;
            if (dir==0 || x<work.Removal.Region.Bounds.Left || x>=work.Removal.Region.Bounds.RightExclusive) return false;
            if (requested!=null)
            {
                if (work.Point.X!=x || work.Point.Y<top || work.Point.Y*16>=body.Bottom.Y ||
                    !work.Removal.Region.Contains(x,work.Point.Y) || !CompanionNativeContact.ObservedSupport(body)) return false;
            }
            else if (dir*(work.Point.X-x)<=0) return false;
            reach.GetRanges(out int rx,out _);
            float edge=dir>0 ? (right+1-rx-boost)*16+1 : (left+rx+boost)*16-1;
            // On a slope a full tile can leave the support. Put the
            // leading edge two pixels into reach and test the real drop.
            float dx=requested!=null ? edge-dir*(body.width*.5f-1)-body.Bottom.X : dir*16;
            var contact=CompanionNativeContact.PlatformContact.Geometry(true);
            if (dir*dx<=0 || dir*dx>16 ||
                !CompanionNativeContact.TryMove(body,body.position,new Vector2(dx,0),contact,false,out var across) ||
                !CompanionNativeContact.TryMove(body,across.Position,new Vector2(0,18),contact,false,out var down) ||
                !down.Ground || Math.Abs(down.Position.Y-body.position.Y)>16 ||
                CompanionZoneMotion.Enters(body,body.position,across.Position) ||
                CompanionZoneMotion.Enters(body,across.Position,down.Position)) return false;
            var stand=body.Bottom+down.Position-body.position;
            if (Math.Abs(edge-stand.X)>=body.width*.5f) return false;
            if (requested!=null)
            {
                // Ordinary level stands keep their existing ordering.
                if (stand.Y<=body.Bottom.Y || CompanionMobilityGeometry.TouchesLava(down.Position,body.width,body.height) ||
                    CompanionMobilityGeometry.TouchesShimmer(down.Position,body.width,body.height) ||
                    CompanionFallSafety.TouchHazard(body,down.Position) ||
                    !ConstructionStance(actor,state,work,stand,true) || !requested.Offered.Add(stand)) return false;
                return Offer(requested);
            }
            if (dir*(stand.X-body.Bottom.X)<4 || state.Order.RepeatsApproach(actor,work,stand)) return false;
            int floor=(int)(Math.Min(body.Bottom.Y,stand.Y)/16);
            for (int y=top;y<floor;y++)
            {
                if (!state.Order.Inspect()) return false;
                if (!work.Removal.Region.Contains(x,y) || !CompanionNativeContact.Loaded(x,y) ||
                    !state.Owner.TryCrewDemolition(work.Removal.Region,x,y,unchecked((ushort)~work.Removal.Layer),
                        out var candidate,body) || candidate.Operation!=work.Operation ||
                    candidate.Bounds.Width!=1 || candidate.Bounds.Height!=1 ||
                    !state.Owner.DemolitionTool(candidate,body,work.Selected)) continue;
                var next=RemovalWork(step,state,candidate,work.Chosen);
                if (!ConstructionPermitted(next) || ConstructionOccupied(actor,next,state.Owner) ||
                    !ConstructionStance(actor,state,next,stand,true)) continue;
                next.Arrival=ConstructionApproach(actor,state,next);
                next.Arrival.Offered.Add(stand);
                state.Work=next;
                return Offer(next.Arrival);
            }
            return false;

            // Prevent the usual eight-pixel tolerance accepting a stop
            // short of the column. Actual use still requires native reach.
            bool Offer(ArrivalSearch area)
            {
                area.StandAnchor=new NavigationStandAnchor(new Vector2(edge,stand.Y),body.gravDir,true,sameColumn:true);
                SetTaskTravel(actor,new TaskTravel { Feet=stand,Name="作业地点",Destination=area });
                return true;
            }
        }

        private void RotateLimitedStand(Actor actor,ConstructionOrder order,WorldUse work)
        {
            var travel=actor.TaskTravel;
            var area=work.Arrival;
            var body=actor.Body;
            if (travel.AirWork || travel.Arrived || area.Descent.HasValue || area.Takeoff.HasValue ||
                area.Rotated || !actor.Behavior.Navigator.FixedStandSearchLimited(travel.Feet) ||
                !actor.Behavior.Navigator.ReadWorkTravel(travel,out var progress) ||
                progress.Waiting!=CompanionNavigationWait.None) return;
            int side=travel.Feet.X<(area.X+.5f)*16 ? 1 : -1;
            // A change of side spends this offer too. Share it only
            // with no progress and still on the initial patch of floor.
            if (progress.ProgressSequence==0 && travel.Departure is Vector2 start &&
                body.Bottom.Y==start.Y && Math.Abs(body.Bottom.X-start.X)<=body.width &&
                actor.Behavior.Navigator.ReservedHook==null &&
                !actor.Mobility.LiveHook(body) && CompanionNativeContact.ObservedSupport(body))
                order.Stall(actor,work);
            area.Rotated=true;
            int reach=Math.Max(1,area.VerticalRadius-(body.height+15)/16);
            area.PreferredFooting=new Point(area.X+side*Math.Max(1,area.HorizontalRadius-2),
                area.Y+Math.Sign(body.Bottom.Y-area.Y*16)*(reach-1));
            area.PreferredChecked=false;
            area.UnprovenRoute=true;
            SetTaskTravel(actor,null);
        }

        // When the hand is just above a lower target, try the worker's
        // current platform lane before walking onto a short stair backed
        // by a solid post. This is a preferred ordinary stand, not a Down
        // command. The navigator still owns the drop and its actual landing.
        private void PreferPlatformDescent(Actor actor,BlueprintWork state,WorldUse work,ArrivalSearch area)
        {
            var body=actor.Body;
            var from=body.Bottom;
            int center=(int)(from.X/16), floor=(int)Math.Round(from.Y/16);
            if (body.gravDir!=1 || body.mount.Active || Math.Abs(body.velocity.Y)>.01f ||
                Math.Abs(center-area.X)>=area.HorizontalRadius || area.Y-floor>area.VerticalRadius ||
                !CompanionNativeContact.ObservedSupport(body) || !CompanionTerrain.TryDropThrough(body,out _)) return;
            int last=Math.Min(area.Y+area.VerticalRadius,floor+12);
            for (int y=floor+1;y<=last;y++)
            {
                if (!WorldGen.InWorld(center,y,5) || !CompanionNativeContact.Loaded(center,y)) return;
                var candidate=new Point(center,y);
                if (!ProbeFooting(body,actor.Mobility.Observed,area,candidate,0,out var feet,out var missing))
                {
                    if (missing.HasValue) return;
                    continue;
                }
                if (feet.Y>from.Y && CompanionMotionProbe.ClearTransfer(from,feet,body.width,body.height) &&
                    ConstructionStance(actor,state,work,feet,true))
                    area.PreferredFooting=candidate;
                return;
            }
        }

        // The underside of an overhang can be just beyond standing reach
        // even on its nearest floor. Offer a real launch only after the
        // ordinary stand survey ran out. The projected high hand must still
        // leave the worker an exit; landing and use recheck native state.
        private bool TrySuspendedTakeoff(Actor actor, BlueprintWork state, WorldUse work, ArrivalSearch area)
        {
            var body=actor.Body;
            if (state.Order.Frontier==null || state.Order.Frontier.Below(work.Point) ||
                work.Operation!="place_tile" || body.gravDir!=1) return false;
            int floor=state.Y+state.View.Height;
            int level=area.Y+Math.Max(1,area.VerticalRadius-2);
            if (level>=floor || !CompanionMotionProbe.TransitLift(body,actor.Mobility,(floor-level)*16)) return false;
            int side=area.X<state.X+state.View.Width/2 ? -1 : 1;
            for (int k=0;k<6;k++)
            {
                int offset=k<2 ? 3 : k<4 ? area.HorizontalRadius-1 : 2;
                int x=area.X+side*(k%2==0 ? offset : -offset);
                if (!WorldGen.InWorld(x,floor,5) ||
                    !ProbeFooting(body,actor.Mobility.Observed,area,new Point(x,floor),0,out var launch,out _) ||
                    CompanionZoneMotion.AtFeet(body,launch) || area.Offered.Contains(launch) ||
                    state.Order.RepeatsApproach(actor,work,launch)) continue;
                var high=new Vector2(launch.X,level*16);
                if (!CompanionMotionProbe.ClearTransfer(launch,high,body.width,body.height) ||
                    !ConstructionStance(actor,state,work,high,true)) continue;
                SetTaskTravel(actor,new TaskTravel { Feet=launch,Name="作业地点" });
                return true;
            }
            return false;
        }

        // World-use expiry and terrain deadlines remain in force. A
        // suspended controller or pending search cannot reject a stance.
        private static bool ConstructionTravelPending(string reason) =>
            reason == "temporary_control" || reason == "waiting_for_world" || reason == "search_budget";
    }
}
