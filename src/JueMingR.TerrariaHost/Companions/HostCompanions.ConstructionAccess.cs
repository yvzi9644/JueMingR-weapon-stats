using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // A failed destination can lie behind the same intact site
        // boundary as many other stands. Before any body can get fully
        // inside, it has to clear the final edge with its full width or
        // height. Check only the one-tile outer rim, never trace a path.
        // Unknown cells, possible transfers and breakable mechanisms
        // cannot certify a sealed side. Tool reach is independent of this.
        private sealed class WorkBoundary
        {
            private const int MaxRim=96;
            private readonly Rectangle inside;
            private int index, free, width, height, stamp;
            private uint at;
            private bool closed;
            internal bool Pending { get; private set; }

            internal WorkBoundary(Rectangle area) { inside=area; }

            private bool Changed(Actor actor)
            {
                var memory=CompanionHooks.ConstructionHost?.SharedWorldMemory;
                var b=inside;
                return width!=actor.Body.width || height!=actor.Body.height ||
                    Main.GameUpdateCount-at>=300 || memory!=null && memory.SiteTerrainStamp!=stamp &&
                    (memory.SiteTerrainChanged(new Rectangle(b.X,b.Y-1,b.Width,1),stamp) ||
                     memory.SiteTerrainChanged(new Rectangle(b.X,b.Bottom,b.Width,1),stamp) ||
                     memory.SiteTerrainChanged(new Rectangle(b.X-1,b.Y,1,b.Height),stamp) ||
                     memory.SiteTerrainChanged(new Rectangle(b.Right,b.Y,1,b.Height),stamp));
            }

            private static bool CanTransfer(Actor actor)
            {
                ref var state=ref actor.Mobility.Observed;
                if (!state.Ready || actor.Body.gravDir!=1 || actor.Body.mount.Active ||
                    state.Track || state.CanUseRod && state.RodSlot>=0 ||
                    CompanionMobilityGeometry.HasActivePortal || Main.PylonSystem?.Pylons?.Count>0) return true;
                if (state.MountChoices!=null)
                    foreach (var mount in state.MountChoices)
                        if (mount.Valid && (mount.Width<actor.Body.width || mount.Height<actor.Body.height)) return true;
                return false;
            }

            private bool Inside(Vector2 feet,int w,int h) =>
                feet.X-w*.5f>=inside.Left*16 && feet.X+w*.5f<=inside.Right*16 &&
                feet.Y-h>=inside.Top*16 && feet.Y<=inside.Bottom*16;

            private bool Crosses(Actor actor,Vector2 feet) =>
                Inside(actor.Body.Bottom,width,height)!=Inside(feet,width,height);

            internal bool Blocks(Actor actor,Vector2 feet) =>
                closed && Crosses(actor,feet) && !CanTransfer(actor) && !Changed(actor);

            internal void Begin(Actor actor,Vector2 feet)
            {
                if (inside.Width<=0 || inside.Height<=0 || inside.Width+inside.Height>MaxRim/2 ||
                    width!=0 && !Changed(actor) || CanTransfer(actor)) return;
                int w=actor.Body.width,h=actor.Body.height;
                if (Inside(actor.Body.Bottom,w,h)==Inside(feet,w,h)) return;
                Start(actor);
            }

            // An expired proof must be re-read before offering a new
            // stand. Expiry alone is not a reason to take a real trip
            // across the same intact obstacle every few seconds.
            internal bool NeedsRead(Actor actor)
            {
                if (closed && Changed(actor))
                {
                    if (CanTransfer(actor)) { closed=false; width=0; }
                    else Start(actor);
                }
                return Pending;
            }

            private void Start(Actor actor)
            {
                width=actor.Body.width;
                height=actor.Body.height;
                index=free=0;
                stamp=CompanionHooks.ConstructionHost?.SharedWorldMemory?.SiteTerrainStamp ?? 0;
                at=Main.GameUpdateCount;
                closed=false;
                Pending=true;
            }

            // Consume a prefix under the normal site grant. Planning a
            // boundary never steals a live arrival, swing or receipt.
            internal void Read(ConstructionOrder order,Actor actor)
            {
                if (Changed(actor) || CanTransfer(actor)) { Pending=false; width=0; return; }
                int w=inside.Width,h=inside.Height;
                for (int n=0;n<(order.Site.Red==null ? 16 : MaxRim);n++)
                {
                    if (!order.Inspect()) return;
                    bool horizontal=index<2*w;
                    int run=horizontal ? index : index-2*w;
                    int span=horizontal ? w : h;
                    int offset=run%span;
                    if (offset==0) free=0;
                    int x=horizontal ? inside.X+offset : run<span ? inside.Left-1 : inside.Right;
                    int y=horizontal ? run<span ? inside.Top-1 : inside.Bottom : inside.Y+offset;
                    byte kind=CompanionRouteGrid.Classify(x,y);
                    if (kind==CompanionRouteGrid.Unknown) { Pending=false; width=0; return; }
                    var t=Main.tile[x,y];
                    // A powered transfer across the rim would need a
                    // wire. Never assume a movable door or an actuator
                    // supplies a permanent solid barrier.
                    if (t.actuator() || t.wire() || t.wire2() || t.wire3() || t.wire4())
                    { Pending=false; return; }
                    bool solid=kind==CompanionRouteGrid.Solid && t.slope()==0 && !t.halfBrick() &&
                        t.type<Main.tileFrameImportant.Length && !Main.tileFrameImportant[t.type];
                    free=solid ? 0 : free+16;
                    if (free>=(horizontal ? width : height)) { Pending=false; return; }
                    if (++index==2*(w+h)) { Pending=false; closed=true; return; }
                }
            }
        }

        // Never trade a usable perch for a survivable fall while the ordinary
        // pass can still make progress. Reuse its cursor and budget. Only a
        // dry pass gets one cleanup attempt on that exact tile. Progress
        // reopens ordinary planning, never blanket permission on the next floor.
        private bool RetryDeferredFooting(Actor actor, BlueprintWork state, long progress)
        {
            var order = state.Order;
            if (order.Site.Red == null) return false;
            var deferred = order.DeferredFooting;
            order.DeferredFooting = null;
            if (order.Changed || order.LastProgress >= 0 && progress > order.LastProgress)
            {
                order.FinishingFooting = null;
                return false;
            }
            if (!deferred.HasValue || order.FinishingFooting.HasValue || state.HasUnconfirmedWork ||
                (order.Gaps & (ConstructionGap.Unknown | ConstructionGap.Busy)) != 0) return false;
            if (order.Exit?.Landed != true && TryLeaveFooting(actor,state)) return true;
            order.FinishingFooting = deferred;
            order.Span = order.Column = order.Layer = order.Excluded = 0;
            order.Gaps = ConstructionGap.None;
            order.Verifying = null;
            return true;
        }

        // The proposed solid must stay entirely on the far side of the
        // reserved lane, including its vertical takeoff. A stand above the
        // whole structure can leave either way without crossing the new tile.
        private bool KeepsBuildExit(Actor actor,BlueprintWork state,WorldUse work,Vector2 feet)
        {
            var body=actor.Body;
            var box = BuildBody(body,feet);
            var target = WorkPixels(work);
            if (box.Intersects(target)) return false;
            if (Main.tileSolidTop[work.Selected.createTile]) return true;
            if (ContactWithPlacement(actor.Body,feet,target)) return false;
            if (box.Bottom <= state.Y*16)
                return OpenBuildLane(actor,box,-1,0,target) || OpenBuildLane(actor,box,1,0,target);
            int left = state.X*16, right = (state.X+state.View.Width)*16;
            // A hand above the head can finish the underside of an eave
            // without first travelling across it. Require an unobstructed
            // horizontal exit below this solid; do not assume we can rise
            // through the tile we are about to place.
            if (target.Bottom<=box.Top)
            {
                bool UnderEave(int side,int span)
                {
                    int distance=Math.Max(0,span);
                    return distance<=16*16 && CompanionMobilityGeometry.TransportSpace(
                        new Vector2(box.X-(side<0 ? distance : 0),box.Y),box.Width+distance,box.Height) &&
                        OpenBuildLane(actor,box,side,distance,target);
                }
                if (UnderEave(-1,box.Right-left) || UnderEave(1,right-box.Left)) return true;
                if (target.Top==state.Y*16 && feet==body.Bottom &&
                    CanExitAbove(actor,box,target)) return true;
            }
            if (target.Left >= box.Right && OpenBuildLane(actor,box,-1,Math.Max(0,box.Right-left),target) ||
                target.Right <= box.Left && OpenBuildLane(actor,box,1,Math.Max(0,right-box.Left),target)) return true;
            int rise=box.Bottom-state.Y*16;
            return target.Top>=box.Bottom && rise<=16*CompanionNavigator.ConstructionRise(actor.Body,actor.Mobility) &&
                CompanionMobilityGeometry.TransportSpace(new Vector2(box.X,box.Y-rise),box.Width,box.Height+rise);
        }

        // A short opening beside an unfinished roof may lead back
        // onto it. Require a real takeoff within two steps down before
        // counting grounded lift. Check the full body under the proposed
        // eave, up the adjacent shaft, then over a pre-existing roof lip.
        // Neither an unsupported run nor the new block pays for the lift.
        private static bool CanExitAbove(Actor actor,Rectangle box,Rectangle target)
        {
            var body=actor.Body;
            if (target.Width!=16 || target.Height!=16 || body.gravDir!=1 || body.mount.Active ||
                body.wet || body.pulley || !actor.Mobility.Observed.Ready ||
                !CompanionNativeContact.ObservedSupport(body) || SealsOpening(target,box)) return false;
            int top=target.Top-box.Height;
            for (int side=-1;side<=1;side+=2)
            {
                int x=target.X/16-side;
                int shaft=side<0 ? target.Left-box.Width : target.Right;
                int distance=Math.Abs(shaft-box.Left);
                if (distance>2*16 || !RunSupport(x,target.Y/16)) continue;
                int floor=(box.Bottom+15)/16;
                int column=(shaft+box.Width/2)/16;
                int row=floor;
                while (row<=floor+2 && !RunSupport(column,row)) row++;
                if (row>floor+2 || row*16-target.Top>12*16 ||
                    !CompanionMotionProbe.TransitLift(body,actor.Mobility,row*16-target.Top+16)) continue;
                int landing=x*16+8-box.Width/2;
                if (CompanionMobilityGeometry.TransportSpace(
                    new Vector2(Math.Min(shaft,box.Left),box.Top),box.Width+distance,box.Height) &&
                    CompanionMobilityGeometry.TransportSpace(new Vector2(shaft,top),box.Width,row*16-top) &&
                    CompanionMobilityGeometry.TransportSpace(new Vector2(Math.Min(shaft,landing),top),
                        box.Width+Math.Abs(shaft-landing),box.Height)) return true;
            }
            return false;
        }

        // Crossing a projection boundary does not prove egress. A low tunnel
        // can stay clear for several body lengths yet end in a solid wall.
        private bool OpenBuildLane(Actor actor,Rectangle box,int side,int toEdge,Rectangle? barrier=null)
        {
            var body = actor.Body;
            int distance = Math.Min(16*16,toEdge+box.Width+box.Height);
            var origin = new Vector2(box.X,box.Y);
            var start = origin + new Vector2(side < 0 ? -distance : 0,0);
            bool closure=barrier.HasValue && SealsOpening(barrier.Value,box);
            if (CompanionMobilityGeometry.TransportSpace(start,box.Width+distance,box.Height))
            {
                if (!ClosedBuildPocket(box,side,barrier,closure)) return true;
                if (!closure) return false;
            }
            if (body.gravDir != 1) return false;
            int rise = Math.Min(12,CompanionNavigator.ConstructionRise(body,actor.Mobility));
            for (int y=1;y<=rise;y++)
            {
                var up = new Vector2(0,16*y);
                if (!CompanionMobilityGeometry.TransportSpace(origin-up,box.Width,16)) break;
                if (!CompanionMobilityGeometry.TransportSpace(start-up,box.Width+distance,box.Height)) continue;
                var raised=box;
                raised.Y-=16*y;
                if (!ClosedBuildPocket(raised,side,barrier,closure)) return true;
                if (!closure) return false;
            }
            return false;
        }

        // Only losing an existing passage calls for the stricter exit
        // check. Filling against a solid back wall does not close a door,
        // even if there is no clearance above or below the new block.
        private static bool SealsOpening(Rectangle barrier,Rectangle body)
        {
            int left=barrier.Left-body.Width, width=barrier.Width+2*body.Width;
            bool Fits(int y) => CompanionMobilityGeometry.TransportSpace(new Vector2(left,y),width,body.Height);
            if (Fits(barrier.Top-body.Height) || Fits(barrier.Bottom)) return false;
            // Probe the current world at each floor crossing the proposed
            // solid, with room to enter and leave on both sides. Keep this
            // local to the object and the worker's actual body.
            for (int feet=barrier.Top+16;feet<barrier.Bottom+body.Height;feet+=16)
                if (Fits(feet-body.Height)) return true;
            return false;
        }

        // Treat the proposed solid as occupied without editing the world.
        // A recess beside the closing tile only counts as a way around it
        // when the whole body can clear that tile, in both dimensions. Test
        // the lane we actually reached, including a raised approach.
        private bool ClosedBuildPocket(Rectangle box,int side,Rectangle? barrier,bool closure)
        {
            int ceiling = box.Top/16-1, floor = (box.Bottom+15)/16;
            int start = (side < 0 ? box.Right-1 : box.Left)/16;
            int opening = (box.Width+15)/16, above=0, below=0;
            int top = Math.Min(box.Top,barrier?.Top ?? box.Top)-box.Height;
            int bottom = Math.Max(box.Bottom,barrier?.Bottom ?? box.Bottom)+box.Height;
            bool Clear(int x,int y)
            {
                if (barrier.HasValue && barrier.Value.Contains(x*16+8,y*16+8)) return false;
                byte tile=CompanionRouteGrid.Classify(x,y);
                return tile!=CompanionRouteGrid.Unknown && tile!=CompanionRouteGrid.Solid &&
                    !CompanionZones.Current.Has(x,y,ZoneKind.Move);
            }
            for (int i=0;i<32;i++)
            {
                int x = start + i*side;
                for (int y=ceiling+1;y<floor;y++) if (!Clear(x,y)) return true;
                if (closure)
                {
                    // Local headroom cannot cross the closed doorway.
                    // Keep tracing this lane to the owner or its end.
                    if (owner!=null && owner.active && !owner.dead && Math.Abs(owner.Bottom.Y-box.Bottom)<16 &&
                        (int)(owner.Center.X/16)==x) return false;
                    continue;
                }
                int up=ceiling, down=floor;
                while ((up+1)*16>top && Clear(x,up)) up--;
                while (down*16<bottom && Clear(x,down)) down++;
                above = (up+1)*16<=top ? above+1 : 0;
                below = down*16>=bottom ? below+1 : 0;
                if (above>=opening || below>=opening) return false;
            }
            // An uninterrupted low passage at the limit is inconclusive.
            // Prefer keeping a currently open passage to a nearby owner.
            // Someone elsewhere or behind a wall cannot decide this lane.
            if (owner==null || !owner.active || owner.dead || Math.Abs(owner.Bottom.Y-box.Bottom)>=16 ||
                Math.Abs(owner.Center.X-box.Center.X)>16*10 || (owner.Center.X-(barrier?.Center.X ?? box.Center.X))*side>=0) return false;
            int left=Math.Min(box.Left,owner.Hitbox.Left), right=Math.Max(box.Right,owner.Hitbox.Right);
            return CompanionMobilityGeometry.TransportSpace(new Vector2(left,box.Y),right-left,box.Height);
        }
    }
}
