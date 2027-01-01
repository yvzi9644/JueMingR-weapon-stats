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
        private sealed class ConstructionExit : TemporaryStep
        {
            internal Vector2 Landing;
            internal Vector2? OtherBank;
            internal Vector2? ReturnLip;
            internal Point? ReturnStep;
            internal uint Started;
            internal uint? AlternateStarted;
            internal bool Returning, Offered, Recovering, Landed;
            internal bool SideExit;
            internal Queue<TaskTravel> Crest;
        }

        // One identity per actual placement. Exit-only permissions (including
        // the dirt-wall exception) never apply to worksite scaffold cells.
        private class TemporaryStep
        {
            internal bool Invalid;
            internal Point StepCell;
            internal Tile Step;
            internal ushort Backdrop;
            internal TileFact Placed;
            internal HostBlueprint.TemporaryStepWatch Watch;
            internal bool Confirmed;
            internal byte[] Prediction;

            // The primary stream can acknowledge the prediction and then
            // replace it before the next body update. Only one matching edit
            // belongs to this hand. A failed mining hit is not a removal.
            internal void ObserveEdit(byte[] data,int start,int length,bool firstEcho)
            {
                if (Prediction==null || Invalid) return;
                int offset = data[start]==MessageID.TileManipulation && length>=9 ? 2 :
                    data[start]==MessageID.PlaceObject && length>=12 ? 1 : 0;
                if (offset==0 || BitConverter.ToInt16(data,start+offset)!=StepCell.X ||
                    BitConverter.ToInt16(data,start+offset+2)!=StepCell.Y) return;
                int edit = offset==1 ? 1 : data[start+1];
                if (edit==0 || edit==4 || edit==20) { Invalid = BitConverter.ToInt16(data,start+6)==0; return; }
                if (edit!=1 && edit!=21) return;
                if (!firstEcho || Prediction.Length!=length+2) { Invalid=true; return; }
                for (int i=0;i<length;i++)
                    if (data[start+i]!=Prediction[i+2]) { Invalid=true; return; }
            }
        }

        // Only automatic removals call this guard. Manual aiming and all
        // player movement remain independent of a crew's standing places.
        internal static bool ProtectsConstructionFooting(BlueprintProjectionBounds bounds) =>
            ReservedConstructionFooting(bounds,null);

        internal static bool ReservedConstructionFooting(BlueprintProjectionBounds bounds, Player worker) =>
            CheckReservedFooting(bounds,worker,out _);

        internal static bool CheckReservedFooting(BlueprintProjectionBounds bounds,Player worker,out ConstructionGap reason,
            Func<bool> temporaryRemoval=null,Player placingStep=null) =>
            CheckWorkFooting(bounds,worker,out reason,temporaryRemoval,placingStep,null);

        internal static bool CheckWorkFooting(BlueprintProjectionBounds bounds,Player worker,out ConstructionGap reason,
            Func<bool> temporaryRemoval, Player placingStep, CompanionHookReceipt.Binding contact)
        {
            // The native player slots also include idle crew and remote
            // players. Their feet matter even if no one is under an order.
            var host = CompanionHooks.ConstructionHost;
            var miner = host?.Owned(worker);
            var work = (miner?.TaskWork?.Current?.State as BlueprintWork)?.Work;
            // Only this worker's positively identified attached projectile
            // may lose its anchor. A second hook on the same tile still wins.
            var own = work?.Anchor != null && work.Operation=="mine" && work.AnchorTile==work.Point &&
                work.Removal.Bounds.Equals(bounds) && CanWorkFromHook(miner,work)
                ? work.Anchor : null;
            // During selection alone an existing, still bound shot can
            // offer its one tile to a new pick. No other attachment or
            // reservation is exempt. Native use has no such parameter.
            if (contact!=null && miner!=null && bounds.Width==1 && bounds.Height==1 &&
                contact.Current(worker,miner.Mobility) && AnchorIn(bounds,miner.Mobility.Hook.Center) &&
                CanLandAfterRemoval(worker,bounds,(int)(worker.Bottom.Y/16),null))
                own=miner.Mobility.Hook;
            if (SharedFooting(worker,bounds,out reason,own)) return true;
            if (host == null) return false;
            if (host.HeldHookAnchor(bounds,own) is Player holder)
            {
                reason=HookGap(holder,worker);
                return true;
            }
            foreach (var actor in host.actors.Values)
            {
                var body = actor.Body;
                if (body.dead || !body.active) continue;
                // Player.Update clears the scratch list before projectiles
                // rebuild it. The crew's owned hook and real destination
                // survive that gap, including the outbound part of a pull.
                var mobility = actor.Mobility;
                if (mobility.LiveHook(body) && mobility.Hook!=own && mobility.Hook.ai[0]==2 && AnchorIn(bounds,mobility.Hook.Center))
                {
                    reason=HookGap(body,worker);
                    return true;
                }
                var order = OrderOf(actor);
                if (order?.Exit is ConstructionExit bank && bank.ReturnStep is Point step &&
                    !bank.Landed && bounds.Contains(step.X,step.Y) && RunSupport(step.X,step.Y))
                {
                    // The last selected ledge stays until its worker is
                    // safely ashore. A different job cannot spend it either.
                    reason=body==worker ? ConstructionGap.Stance : ConstructionGap.Reserved;
                    return true;
                }
                if (body!=placingStep && order?.Scaffold is ScaffoldPlan plan && plan.Protects(bounds,temporaryRemoval))
                {
                    // The owning crew's ordinary scan must also leave this
                    // cell alone, without a fictitious bystander timeout.
                    reason=body==worker ? ConstructionGap.None : ConstructionGap.Reserved;
                    return true;
                }
                if (actor.Behavior.Navigator.ReservedHook is Point anchor && bounds.Contains(anchor.X,anchor.Y) ||
                    mobility.LiveHook(body) && mobility.Hook!=own && mobility.Hook.ai[0]==0 &&
                        mobility.Action==CompanionMovementActivation.Hook && AnchorIn(bounds,mobility.Target) ||
                    actor.TaskTravel is TaskTravel travel && !travel.LocalHold &&
                        (travel.HookFace is Point face ? bounds.Contains(face.X,face.Y) : UnderFoot(bounds,body,travel.Feet)) ||
                    order?.Exit is ConstructionExit exit &&
                    (exit.Offered && !exit.Recovering && bounds.Contains(exit.StepCell.X,exit.StepCell.Y) ||
                     !exit.Landed && body.Bottom.Y > exit.Landing.Y+1 && UnderFoot(bounds,body,exit.Landing)))
                {
                    reason=body==worker ? ConstructionGap.Stance : ConstructionGap.Reserved;
                    return true;
                }
                if (order==null || body != worker || !UnderFoot(bounds,body,CompanionNativeContact.Feet(body))) continue;
                // A scaffold recovery checks the fall against the current
                // world too. It has no row of formal red work to reserve.
                bool ownStep=temporaryRemoval!=null && ReferenceEquals(order.Scaffold?.Removing,temporaryRemoval);
                if (order.Site.Red == null && !ownStep || bounds.Width != 1 || bounds.Height != 1 ||
                    !CanDropFromWork(body,bounds,ownStep ? null : order))
                {
                    reason=ConstructionGap.OwnLanding;
                    return true;
                }
            }
            return false;
        }

        // A worker may mine its own last foothold over a known survivable
        // landing. Check only the few columns actually under the body, never
        // edit the world to simulate a break. The native fall keeps its damage.
        private static bool CanDropFromWork(Player body,BlueprintProjectionBounds removed,ConstructionOrder order=null)
        {
            if (body.gravDir!=1 || body.stoned || Math.Abs(body.velocity.X)>1f || body.statLife<=0) return false;
            // A live, item-capable hover supports itself even above an
            // unobserved abyss. Owning a mount item never grants this.
            if (body.mount.Active && body.mount.Type!=MountID.Drill && !MountID.Sets.DontHoldItems[body.mount.Type] &&
                CompanionMobilityGeometry.StableHoverNear(body,body.Bottom,followInAir:true)) return true;
            return CanLandAfterRemoval(body,removed,removed.Top,order);
        }

        // The shaft starts at the worker's feet, including when suspended
        // below a hook. A disconnected solitary support has no runway to
        // protect; check its actual landing before abandoning this position.
        private static bool CanLandAfterRemoval(Player body,BlueprintProjectionBounds removed,int start,ConstructionOrder order) =>
            CanLandFrom(body,body.position,removed,start,order);

        // Check the shaft the settled body would actually occupy.
        // Its current launch ledge may end a few pixels to one side.
        // Only the live arrival can confirm the pose and braking.
        private static bool CanSettleUnderHook(Player body,Point face,BlueprintProjectionBounds removed)
        {
            var position=new Vector2(face.X*16+8-body.width*.5f,face.Y*16+16);
            return CanLandFrom(body,position,removed,(int)(position.Y+body.height)/16,null,true);
        }

        private static bool CanLandFrom(Player body,Vector2 position,BlueprintProjectionBounds removed,int start,
            ConstructionOrder order,bool settledHook=false)
        {
            int left=(int)position.X/16, right=((int)position.X+body.width-1)/16;
            for (int y=start;y<=start+CompanionFallSafety.UnboundedDrop;y++)
            {
                bool floor=false,unsafePassage=false;
                for (int x=left;x<=right;x++)
                {
                    var kind=CompanionRouteGrid.Classify(x,y);
                    if (kind==CompanionRouteGrid.Unknown) return false;
                    var tile=Main.tile[x,y];
                    bool hazard=CompanionZones.Current.Has(x,y,ZoneKind.Move) ||
                        tile.liquid!=0 && (tile.shimmer() || tile.lava() && !body.lavaImmune);
                    // Mining removes solidity, never the zone or liquid.
                    // A second support at this same height can still stop
                    // the body before it enters the vacated cell.
                    if (removed.Contains(x,y)) { unsafePassage|=hazard; continue; }
                    if (hazard) return false;
                    if (kind==CompanionRouteGrid.Air) continue;
                    if (tile.halfBrick() || tile.slope()!=0 || Main.tileSand[tile.type]) return false;
                    if (kind==CompanionRouteGrid.Platform && (position.Y+body.height>y*16+.5f ||
                        CompanionNativeContact.PlatformContact.Native(body,body.controlDown,body.stairFall).IgnorePlatforms)) continue;
                    floor=true;
                }
                if (unsafePassage && (!floor || y!=start)) return false;
                if (floor)
                {
                    var landing=new Vector2(position.X,y*16-body.height);
                    if (y>start && CompanionZoneMotion.Enabled && CompanionZoneMotion.Swept(body,position,landing))
                        return false;
                    int fallStart=settledHook ? (int)(position.Y/16) : Math.Min(body.fallStart,(int)(body.position.Y/16));
                    if (CompanionFallSafety.LandingLoss(body,landing,fallStart)>=body.statLife)
                        return false;
                    if (y>removed.Top+1 && order!=null && order.FinishingFooting!=new Point(removed.Left,removed.Top) &&
                        (HasWorkAlong(body,order,removed.Left,removed.Top,-1) ||
                         HasWorkAlong(body,order,removed.Left,removed.Top,1)))
                    {
                        order.DeferredFooting=new Point(removed.Left,removed.Top);
                        return false;
                    }
                    // A moving worker can coast off a one-tile landing.
                    // Wait for braking before authorising a real drop.
                    return settledHook || y<=start+1 || Math.Abs(body.velocity.X)<=.01f;
                }
            }
            return false;
        }

        // A lone neighbour is still in reach during a drop. Preserve height
        // for a real walk-and-cut segment, not an outside bank, a dead end
        // or a pair of supports each waiting for the other to go first.
        private static bool HasWorkAlong(Player body,ConstructionOrder order,int x,int y,int side)
        {
            for (int step=1;step<=2;step++)
            {
                int column=x+step*side;
                if (!order.Site.Red.Contains(column,y) || !CanStepAlong(body,column,y) ||
                    CompanionZones.Current.Has(column,y,ZoneKind.Build) || order.Site.Source.BlueProtects(column,y) ||
                    order.Site.Source.PendingTaskBuildLayers(column,y)!=0) return false;
            }
            return true;
        }

        private static bool UnderFoot(BlueprintProjectionBounds bounds, Player body, Vector2 feet)
        {
            int row = (int)Math.Floor((feet.Y + body.gravDir*.5f)/16f);
            return bounds.Top <= row && row < bounds.Bottom && bounds.Left*16 < feet.X + body.width*.5f &&
                bounds.Right*16 > feet.X - body.width*.5f;
        }

        private static bool AnchorIn(BlueprintProjectionBounds bounds,Vector2 center) =>
            bounds.Contains((int)(center.X/16),(int)(center.Y/16));

        // Player.Update clears grappling[] before a later player's ItemCheck
        // (including a continued swing). Bridge just that gap, using indices
        // already supplied by vanilla, never a scan of the projectile pool.
        private uint hookFrame;
        private List<(int Player,int Index,int Key)> heldHooks;
        internal void RememberAttachedHooks(Player player)
        {
            var source=TaskBlueprint();
            if (source==null) return;
            bool removing=source.AutoDemolishEnabled && source.RedRegions.Count!=0 ||
                source.AutoBuildEnabled && source.RemoveConflictsEnabled && source.ProjectionScene.Count!=0;
            if (!removing)
            {
                foreach (var actor in actors.Values)
                    if (Constructing(actor)) { removing=true; break; }
                if (!removing) return;
            }
            if (heldHooks==null) heldHooks=new List<(int,int,int)>(4);
            if (hookFrame!=Main.GameUpdateCount) { heldHooks.Clear(); hookFrame=Main.GameUpdateCount; }
            for (int i=0;i<player.grapCount && i<player.grappling.Length;i++)
            {
                int index=player.grappling[i];
                if (index>=0 && index<Main.maxProjectiles)
                    heldHooks.Add((player.whoAmI,index,(int)Main.projectile[index].key));
            }
        }

        private Player HeldHookAnchor(BlueprintProjectionBounds bounds,Projectile own)
        {
            if (heldHooks==null || hookFrame!=Main.GameUpdateCount) return null;
            foreach (var entry in heldHooks)
            {
                var hook=Main.projectile[entry.Index];
                var player=Main.player[entry.Player];
                if (hook!=own && player.active && !player.dead && (int)hook.key==entry.Key &&
                    AttachedTo(hook,player,bounds)) return player;
            }
            return null;
        }

        private static ConstructionGap HookGap(Player holder,Player worker) =>
            holder==worker ? ConstructionGap.OwnHook : holder==Main.ActivePlayerFileData?.Player ?
                ConstructionGap.OwnerHook : ConstructionGap.OtherHook;

        private static bool AttachedTo(Projectile hook,Player player,BlueprintProjectionBounds bounds) =>
            hook.active && hook.owner==player.whoAmI && hook.aiStyle==7 && hook.ai[0]==2 && AnchorIn(bounds,hook.Center);

        // Never budget another player's health or drop them onto a lower
        // ledge. A sloped underside (3/4) can still have a flat upper face.
        // Probe only the unselected centre so the block about to go cannot
        // itself satisfy the contact test.
        private static bool NeedsFooting(Player body,BlueprintProjectionBounds bounds)
        {
            var feet = CompanionNativeContact.Feet(body);
            if (!UnderFoot(bounds,body,feet)) return false;
            int x=(int)(feet.X/16), y=(int)((feet.Y+body.gravDir*.5f)/16);
            if (bounds.Contains(x,y) || CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Solid) return true;
            var tile=Main.tile[x,y];
            if (tile.halfBrick() || Main.tileSand[tile.type]) return true;
            if (tile.slope()==0) return false;
            if (body.gravDir!=1 || tile.slope()<3 || body.velocity.Y!=0 || Math.Abs(body.velocity.X)>.01f) return true;
            var probe=new Vector2((int)feet.X,body.position.Y);
            return !CompanionNativeContact.TryMoveShape(body,1,body.height,probe,new Vector2(0,1),
                CompanionNativeContact.PlatformContact.Geometry(false),false,out var step) ||
                !step.Ground || step.Position!=probe;
        }

        private static bool SharedFooting(Player body,BlueprintProjectionBounds bounds,out ConstructionGap reason,Projectile own=null)
        {
            reason=ConstructionGap.None;
            foreach (var other in Main.player)
            {
                if (other == null || !other.active || other.dead) continue;
                // An independent hover releases only the feet. The hook
                // indices and the crew's reserved destinations still apply.
                bool standing=other!=body && NeedsFooting(other,bounds);
                if (other!=body && (standing || ApproachingLanding(other,bounds)) &&
                    (other.controlDown || !CompanionMobilityGeometry.StableHoverNear(other,other.Bottom,followInAir:true)))
                {
                    reason=!standing || Math.Abs(other.velocity.X)>.01f || Math.Abs(other.velocity.Y)>.01f
                        ? ConstructionGap.Occupied : other==Main.ActivePlayerFileData?.Player ?
                            ConstructionGap.OwnerFeet : ConstructionGap.OtherFeet;
                    return true;
                }
                if (other==body && ApproachingLanding(other,bounds) && (
                    bounds.Width!=1 || bounds.Height!=1 || Math.Abs(body.velocity.X)>.01f ||
                    !CanLandAfterRemoval(body,bounds,(int)(body.Bottom.Y/16),null)))
                {
                    reason=ConstructionGap.OwnLanding;
                    return true;
                }
                // Inspect only native attached indices, never the projectile pool.
                for (int i=0;i<other.grapCount && i<other.grappling.Length;i++)
                {
                    int index = other.grappling[i];
                    if (index<0 || index>=Main.maxProjectiles) continue;
                    if (Main.projectile[index]!=own && AttachedTo(Main.projectile[index],other,bounds))
                    {
                        reason=HookGap(other,body);
                        return true;
                    }
                }
            }
            return false;
        }

        // A fast pick can retarget below the feet in the same ItemCheck
        // that removed the upper support or its hook. Re-read the current
        // column, including the zero-speed frame before gravity takes over.
        // Preserve the first floor for others. A worker's own hand can
        // continue only with a fresh proof through the remaining shaft
        // using the original fallStart, never a fresh start on that floor.
        private static bool ApproachingLanding(Player body,BlueprintProjectionBounds bounds)
        {
            float gap=bounds.Top*16-body.Bottom.Y;
            if (body.gravDir!=1 || gap<=.5f || gap>CompanionFallSafety.UnboundedDrop*16 ||
                body.velocity.Y<0 || body.position.X>=bounds.Right*16 ||
                body.position.X+body.width<=bounds.Left*16) return false;
            int left=body.Hitbox.Left/16,right=(body.Hitbox.Right-1)/16;
            for (int y=(int)Math.Ceiling((body.Bottom.Y-.5f)/16);y<bounds.Top;y++)
            for (int x=left;x<=right;x++)
            {
                if (RunSupport(x,y) && (!Main.tileSolidTop[Main.tile[x,y].type] ||
                    !CompanionNativeContact.PlatformContact.Native(body,body.controlDown,body.stairFall).IgnorePlatforms))
                    return false;
            }
            // Only real floors, not walls or the body of a non-solid object.
            for (int x=Math.Max(left,bounds.Left);x<=Math.Min(right,bounds.Right-1);x++)
                if (CompanionRouteGrid.Classify(x,bounds.Top)!=CompanionRouteGrid.Air) return true;
            return false;
        }

        private static bool WaitingToLeaveFooting(Actor actor,TaskTravel travel,uint start)
        {
            if (travel==null || Main.GameUpdateCount-start>=180) return false;
            if (travel.FootingShift!=0)
                return Main.GameUpdateCount-start<30 && (Math.Abs(actor.Body.velocity.X)>.01f ||
                    travel.FootingShift*(travel.Feet.X-actor.Body.Bottom.X)>.1f);
            if (travel.Temporary) return true;
            // A mount request is not proof. Only the active ride can
            // replace this foothold, and the hand checks it again.
            if (travel.BoardForWork)
            {
                var native=actor.Mobility;
                return !actor.Body.mount.Active && Main.GameUpdateCount-start<30 &&
                    !(native.Action==CompanionMovementActivation.QuickMount && native.Started>=start &&
                        native.Result==CompanionMobilityResult.Rejected);
            }
            return !travel.Arrived || !StableTaskArrival(travel);
        }

        // Normal travel accepts a whole body's width on arrival. At an
        // isolated lip use the existing idle hand hold for a few pixels
        // instead. Keep both the current support and all braking room.
        private static bool ShiftClear(Player body,float dx)
        {
            var delta=new Vector2(dx,0);
            // x86 can compare the stored float position with an extended
            // precision sum (even for the first 0.08px step). Allow only
            // coordinate rounding; the native motion must remain unclipped.
            return CompanionNativeContact.TryMove(body,body.position,delta,
                CompanionNativeContact.PlatformContact.Native(body,false,body.stairFall),false,out var slide) &&
                !slide.Wall && slide.Velocity==delta && slide.Position.Y==body.position.Y &&
                Math.Abs(slide.Position.X-(body.position.X+dx))<=.01f &&
                !CompanionZoneMotion.Enters(body,body.position,slide.Position) &&
                CompanionNativeContact.Supported(body,slide.Position);
        }

        internal static int FootingShiftInput(Player body,CompanionMobilityState mobility,TaskTravel trip)
        {
            var actor=trip.Attempt?.Actor;
            var state=mobility.Observed;
            int dir=trip.FootingShift;
            if (actor==null || actor.TaskTravel!=trip || actor.TaskWork?.Current!=trip.Attempt || actor.TaskWork.Paused ||
                actor.TaskWorldHand!=null || trip.Temporary || !state.Ready || mobility.AwaitingEquipmentObservation ||
                state.Controlled || state.Wet || state.Pulley || state.DashActive || body.mount.Active ||
                body.gravDir!=1 || body.Bottom.Y!=trip.Feet.Y || body.velocity.Y!=0 || body.runSlowdown<=0 ||
                !CompanionNativeContact.ObservedSupport(body)) return 0;
            float gap=dir*(trip.Feet.X-body.Bottom.X);
            float speed=dir*body.velocity.X;
            if (gap>5 || speed<0 || gap<=.1f+CompanionStepSelector.RestDrift(speed,body.runSlowdown)) return 0;
            speed+=body.runAcceleration;
            float stop=speed+CompanionStepSelector.RestDrift(speed,body.runSlowdown);
            return stop<=gap+1 && ShiftClear(body,dir*stop) ? dir : 0;
        }

        // Step clear of a selected floor before breaking the approach,
        // or expose a blue replacement after the other work is exhausted.
        // Only use a continuous known floor. Never chase each new support.
        private bool TryLeaveFooting(Actor actor, BlueprintWork state)
        {
            var order = state.Order;
            var red = order.Site.Red;
            var body = actor.Body;
            if (order.TriedSide || red == null && !order.ConflictingSupport.HasValue || body.gravDir != 1 || body.mount.Active ||
                !CompanionNativeContact.ObservedSupport(body)) return false;
            int row = (int)Math.Round(body.Bottom.Y/16f);
            int left = body.Hitbox.Left/16, right = (body.Hitbox.Right-1)/16;
            // Correct blue floor beside the obstructing support remains a
            // valid destination, even halfway across a very wide projection.
            bool Selected(int x) => red != null ? red.Contains(x,row) : x >= left && x <= right;
            int support=-1;
            bool furniture=false;
            for (int x=left;x<=right;x++)
                if (Selected(x) && CompanionNativeContact.Loaded(x,row) && Main.tile[x,row].nactive() &&
                    !CompanionZones.Current.Has(x,row,ZoneKind.Build) &&
                    (red != null ? !order.Site.Source.BlueProtects(x,row) : order.ConflictingSupport.Value == new Point(x,row)))
                {
                    support=x;
                    furniture|=CompanionRouteGrid.Classify(x,row)==CompanionRouteGrid.Platform &&
                        Main.tile[x,row].type!=TileID.Platforms;
                }
            if (support<0) return false;
            bool Start(TaskTravel travel)
            {
                SetTaskTravel(actor,travel);
                order.TriedSide=true;
                order.MovingAside=Main.GameUpdateCount;
                order.Span=order.Column=0;
                if (red == null)
                {
                    order.Side=0;
                    state.PageY=(state.View.Height-1)/64*64;
                }
                order.Gaps=ConstructionGap.None;
                order.Verifying=null;
                return true;
            }
            // A workbench top is a real support, yet it is often just
            // one tile above the surrounding floor. Step down beside it
            // before returning across the site. Never exempt a multi-cell
            // object's footprint or assume the row below is clear.
            if (red!=null && furniture)
            {
                for (int side=1;side>=-1;side-=2)
                {
                    var delta=new Vector2(side*32,0);
                    var contact=CompanionNativeContact.PlatformContact.Geometry(true);
                    if (!CompanionNativeContact.TryMove(body,body.position,delta,contact,false,out var across) ||
                        across.Position!=body.position+delta || CompanionZoneMotion.Enters(body,body.position,across.Position) ||
                        !CompanionNativeContact.TryMove(body,across.Position,new Vector2(0,18),contact,false,out var down) ||
                        !down.Ground || down.Position.Y!=across.Position.Y+16 ||
                        CompanionZoneMotion.Enters(body,across.Position,down.Position)) continue;
                    var stand=body.Bottom+down.Position-body.position;
                    int x=(int)(stand.X/16);
                    if (!red.Contains(x,row+1) && CanStepAlong(body,x,row+1) &&
                        CompanionMobilityGeometry.TransportSpace(down.Position,body.width,body.height))
                        return Start(new TaskTravel { Feet=stand,Name="工地侧面" });
                }
            }
            for (int side=1;side>=-1;side-=2)
            {
                var here = body.position;
                for (int distance=1;distance<=5;distance++)
                {
                    var delta = new Vector2(side*16,0);
                    if (!CompanionNativeContact.TryMove(body,here,delta,CompanionNativeContact.PlatformContact.Geometry(true),false,out var move) ||
                        move.Position != here+delta || CompanionZoneMotion.Enters(body,here,move.Position) ||
                        !CompanionNativeContact.Supported(body,move.Position)) break;
                    here = move.Position;
                    if (distance < 2) continue;
                    bool outside = true;
                    for (int x=left-1;x<=right+1;x++)
                        if (Selected(x+side*distance)) outside = false;
                    if (!outside) continue;
                    return Start(new TaskTravel { Feet=body.Bottom + new Vector2(side*distance*16,0), Name="工地侧面" });
                }
            }
            // No level bank. If a real fall would be unsafe, board once
            // while still supported and restart the normal red scan. Never
            // move off the edge merely because a mount was found in a slot.
            var bounds=new BlueprintProjectionBounds(support,row,1,1);
            if (red==null || CanDropFromWork(body,bounds) || SharedFooting(body,bounds,out _) ||
                CompanionZoneMotion.AtFeet(body,body.Bottom)) return false;
            // Only trim a slight overlap with an outside slope. Keep the
            // selected tile underfoot throughout. This forecast never grants
            // the hand permission: rescan from the real stopped position.
            if (actor.TaskWorldHand==null && body.velocity==Vector2.Zero && body.Bottom.Y==row*16 &&
                (int)(body.Bottom.X/16)==support && RunSupport(support,row) &&
                !HasWorkAlong(body,order,support,row,-1) && !HasWorkAlong(body,order,support,row,1))
            {
                for (int side=-1;side<=1;side+=2)
                {
                    int x=support+side;
                    if (red.Contains(x,row) || CompanionRouteGrid.Classify(x,row)!=CompanionRouteGrid.Solid ||
                        Main.tile[x,row].slope()==0) continue;
                    float dx=support*16+8+side*(8-body.width*.5f-.25f)-body.Bottom.X;
                    if (side*dx>=0 || Math.Abs(dx)>5 || !ShiftClear(body,dx) ||
                        !CanLandFrom(body,body.position+new Vector2(dx,0),bounds,row,null)) continue;
                    return Start(new TaskTravel { Feet=body.Bottom+new Vector2(dx,0),Name="工地侧面",
                        LocalHold=true,FootingShift=-side });
                }
            }
            if (!CompanionMotionProbe.TransitMount(body,actor.Mobility.Observed).Valid) return false;
            return Start(new TaskTravel { Feet=body.Bottom,Name="作业地点",AirWork=true,BoardForWork=true });
        }

        // A stable upper landing remains the exit even when the operator
        // walks away. Do not infer an exit from a falling or airborne body.
        private void ObserveConstructionExit(Actor actor, ConstructionOrder order)
        {
            var body = actor.Body;
            var red=order.Site.Red;
            // A tall cut can have banks at entirely different elevations.
            // A lower outer lip actually visited by this worker can still
            // be an exit. The floor beneath the excavation never is.
            if (order.Exit is ConstructionExit bank && !bank.Offered && !bank.Landed &&
                body.Bottom.Y>bank.Landing.Y+16 && body.Bottom.Y<red.Bounds.BottomExclusive*16 &&
                (body.Hitbox.Right<=red.Bounds.Left*16 || body.Hitbox.Left>=red.Bounds.RightExclusive*16) &&
                body.Bottom.Y%16==0 && body.gravDir==1 && body.velocity.Y==0 &&
                actor.TaskTravel?.Temporary!=true && !body.mount.Active &&
                bank.OtherBank!=body.Bottom && ValidAlternateBank(body,red,body.Bottom))
                bank.OtherBank=body.Bottom;
            // A mined ledge is no longer a return destination. A worker
            // already standing on an outside bank within one step of the
            // lip has also arrived, per BeginConstructionExit below.
            if (order.Exit is ConstructionExit previous && !previous.Offered &&
                SelectedLanding(body,order.Site.Red,previous.Landing) &&
                (LandingGone(body,previous.Landing) || !previous.Landed && OnOutsideBank(body,order.Site.Red,previous.Landing)))
                order.Exit=null;
            if (body.gravDir != 1 || actor.TaskTravel?.Temporary == true || order.Exit?.Landed == true ||
                order.Exit != null && (body.Bottom.Y >= order.Exit.Landing.Y-1 ||
                    Math.Abs(body.velocity.X) > 1.25f || Math.Abs(body.velocity.Y) > 1.25f ||
                    order.Exit.Landing.Y <= order.Site.Red.Bounds.Top*16 && !SelectedLanding(body,order.Site.Red,order.Exit.Landing)) ||
                !CompanionNativeContact.ObservedSupport(body)) return;
            // ObservedSupport can see contact on the *next* native step.
            // Save that contact plane, not a fractional Y still in the air.
            // Otherwise a removed lip can be mistaken for an outside bank.
            if (!CompanionNativeContact.TryMove(body,body.position,new Vector2(0,2),
                CompanionNativeContact.PlatformContact.Native(body,body.controlDown,body.stairFall),false,
                out var contact) || !contact.Ground) return;
            var landing = body.Bottom+(contact.Position-body.position);
            // A workstation on the structure being demolished cannot
            // replace an already observed bank outside the excavation.
            // Keep the original escape even if we climbed several storeys.
            if (order.Exit!=null && SelectedLanding(body,order.Site.Red,landing))
            {
                if (!SelectedLanding(body,order.Site.Red,order.Exit.Landing)) return;
                // Passing over the edge of a stair is sufficient for a
                // native step, but a poor replacement for a known bank.
                // Before replacing the known exit with another selected
                // ledge, require stable contact throughout the footprint.
                // A narrow first support is still recorded when alone.
                int left=(int)Math.Floor((landing.X-body.width*.5f)/16);
                int right=(int)Math.Ceiling((landing.X+body.width*.5f)/16);
                for (int x=left;x<right;x++)
                    if (!RunSupport(x,(int)(landing.Y/16))) return;
            }
            if (order.Exit == null && owner != null && owner.active && !owner.dead && owner.gravDir == 1 &&
                owner.Bottom.Y+16 < landing.Y &&
                Math.Abs(owner.Bottom.X-landing.X)<=10*16 && CompanionNativeContact.ObservedSupport(owner) &&
                !CompanionZoneMotion.AtFeet(body,owner.Bottom) &&
                !CompanionFallSafety.TouchHazard(body,CompanionNativeContact.TopLeft(body,owner.Bottom)) &&
                (owner.Bottom.Y >= landing.Y-12*16 || actor.Behavior.Navigator.DirectBankFlight(body,actor.Mobility,owner.Bottom)))
                landing = owner.Bottom;
            // Starting upstairs inside a building gives us a workstation,
            // not a permanent exit. If the owner is standing just outside
            // at ground level, use that observed bank instead of reserving
            // a piece of the roof after its entire approach has been cut.
            bool sideExit=order.Exit==null && SelectedLanding(body,red,landing) &&
                OwnerAtBank(red) && owner.Bottom.Y==red.Bounds.BottomExclusive*16 &&
                ValidAlternateBank(body,red,owner.Bottom);
            order.Exit = new ConstructionExit { Landing=sideExit ? owner.Bottom : landing, SideExit=sideExit };
            PreferOutsideBank(actor,order);
            KeepReturnStep(actor,order);
        }

        // Only a supported owner still alongside the job can identify an
        // unvisited bank. The worker's own clearance is checked separately.
        private bool OwnerAtBank(RedRegion red) =>
            owner!=null && owner.active && !owner.dead && owner.gravDir==1 && owner.velocity.Y==0 &&
            owner.Bottom.Y>=red.Bounds.Top*16 && owner.Bottom.Y<=red.Bounds.BottomExclusive*16 &&
            (owner.Hitbox.Right<=red.Bounds.Left*16 && owner.Hitbox.Right>=(red.Bounds.Left-3)*16 ||
             owner.Hitbox.Left>=red.Bounds.RightExclusive*16 && owner.Hitbox.Left<=(red.Bounds.RightExclusive+3)*16) &&
            CompanionNativeContact.ObservedSupport(owner);

        // A nearby owner may be in a separate cave. Before trying an
        // unvisited alternative require a body-wide opening from this
        // edge to the owner. Actual travel and arrival remain mandatory.
        private Vector2? OwnerExit(Player worker,RedRegion red,bool stepOff)
        {
            if (!OwnerAtBank(red) || owner.Bottom.Y>=red.Bounds.BottomExclusive*16) return null;
            float x=owner.Bottom.X;
            // Leave the last work surface only for an adjacent landing
            // within one body height. The outside clearance strip starts
            // at the seam so it excludes the very ledge we stand on.
            if (stepOff && (Math.Abs(x-worker.Bottom.X)>3*16 || owner.Bottom.Y<worker.Bottom.Y ||
                owner.Bottom.Y-worker.Bottom.Y>worker.height)) return null;
            float half=stepOff ? worker.width*.5f : 0;
            float edge=x<red.Bounds.Left*16 ? red.Bounds.Left*16-half : red.Bounds.RightExclusive*16+half;
            var start=CompanionNativeContact.TopLeft(worker,new Vector2(Math.Min(x,edge),owner.Bottom.Y));
            int width=worker.width+(int)Math.Ceiling(Math.Abs(edge-x));
            return CompanionMobilityGeometry.TransportSpace(start,width,worker.height) ? owner.Bottom : (Vector2?)null;
        }

        // For a shallow excavation an existing tile can divide the return
        // into two normal jumps. Reserve only a ledge the actual pick can
        // then remove from the bank. Never infer permission to cut it here.
        private void KeepReturnStep(Actor actor,ConstructionOrder order)
        {
            var exit=order.Exit;
            var red=order.Site.Red;
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            if (!motion.Ready || body.mount.Active || !ActorTileReachReady(body) ||
                SelectedLanding(body,red,exit.Landing)) return;
            float bank=exit.Landing.Y/16,depth=red.Bounds.BottomExclusive-bank;
            float jump=CompanionRouteGrid.JumpRise(motion)/16;
            if (depth<=jump || depth>jump*2 || CompanionMotionProbe.TransitLift(body,actor.Mobility,depth*16)) return;
            int y=(int)Math.Round(bank+depth*.5f);
            int x=(int)(exit.Landing.X/16);
            int side=x<=red.Bounds.Left ? 1 : -1;
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            bool Keep(int column,int row,float from)
            {
                if (!red.Contains(column,row) || !order.Inspect() || !RunSupport(column,row) ||
                    !order.Site.Source.TryCrewDemolition(red,column,row,unchecked((ushort)~HostBlueprint.TaskTileBody),
                        out var tile,body) || tile.Bounds.Width!=1 || tile.Bounds.Height!=1 || tile.Operation!="mine") return false;
                int slot=RemovalSlot(actor,order.Site.Source,tile,out _);
                // Vanilla's last reachable row starts from the final
                // occupied body tile, one above an integral foot plane.
                if (slot<0 || row>=Math.Ceiling(from)+ry+body.inventory[slot].tileBoost) return false;
                exit.ReturnStep=new Point(column,row);
                return true;
            }
            if (y-bank<=jump && red.Bounds.BottomExclusive-y<=jump)
                for (int d=1;d<=rx;d++)
                    if (Keep(x+d*side,y,bank)) return;

            // The takeoff can finish with a native step up the face of
            // a solid ledge. Work backwards from the permanent lip: the
            // worker must also be able to mine that ledge from above.
            int edge=side>0 ? red.Bounds.Left-1 : red.Bounds.RightExclusive;
            if (Math.Abs(edge-x)>rx || side*(edge-x)<0 || body.width>=32) return;
            for (int rim=(int)Math.Floor(bank);rim<=bank+jump && rim<red.Bounds.BottomExclusive;rim++)
            {
                if (!order.Inspect()) return;
                if (!RunSupport(edge,rim)) continue;
                int step=Math.Max(rim+1,red.Bounds.BottomExclusive-(int)jump-1);
                var lip=new Vector2(edge*16+8+side*(body.width*.5f-8),rim*16);
                if (step-rim<=jump && red.Bounds.BottomExclusive-rim>jump &&
                    SafeBankContact(body,lip) && Keep(edge+side,step,rim))
                    exit.ReturnLip=lip;
                return;
            }
        }

        // A remembered ledge is terrain, not current body contact. A grapple,
        // a mount or an unloaded section cannot prove that it was excavated.
        private static bool LandingGone(Player body,Vector2 feet) =>
            body.gravDir==1 && CompanionNativeContact.TryMove(body,CompanionNativeContact.TopLeft(body,feet),
                new Vector2(0,2),CompanionNativeContact.PlatformContact.Geometry(true),false,out var contact) &&
                !contact.Ground;

        private static bool OnOutsideBank(Player body,RedRegion red,Vector2 landing) =>
            body.gravDir==1 && body.Bottom.Y<=landing.Y+16 && !SelectedLanding(body,red,body.Bottom) &&
            CompanionNativeContact.ObservedSupport(body);

        private static bool SelectedLanding(Player body, RedRegion red, Vector2 feet)
        {
            int y = (int)Math.Floor((feet.Y+.5f)/16);
            int left = (int)Math.Floor((feet.X-body.width*.5f)/16);
            int end = (int)Math.Ceiling((feet.X+body.width*.5f)/16);
            for (int x=left;x<end;x++) if (red.Contains(x,y)) return true;
            return false;
        }

        private static bool ValidAlternateBank(Player body,RedRegion red,Vector2 feet) =>
            !SelectedLanding(body,red,feet) && SafeBankContact(body,feet);

        private static bool SafeBankContact(Player body,Vector2 feet)
        {
            if (CompanionZoneMotion.AtFeet(body,feet)) return false;
            var position=CompanionNativeContact.TopLeft(body,feet);
            int column=(int)(feet.X/16),y=(int)(feet.Y/16);
            // A stationary bank can be a half block at its true contact
            // plane. It still cannot serve as a flat running surface.
            bool half=feet.Y==y*16+8 && CompanionRouteGrid.Classify(column,y)==CompanionRouteGrid.Solid &&
                Main.tile[column,y].halfBrick() && !Main.tileSand[Main.tile[column,y].type];
            if (!half && !RunSupport(column,y) ||
                !CompanionMobilityGeometry.TransportSpace(position,body.width,body.height)) return false;
            for (int x=(int)position.X/16;x<=(int)(position.X+body.width-1)/16;x++)
            for (int row=(int)position.Y/16;row<=y;row++)
                if (!CompanionNativeContact.Loaded(x,row) || Main.tile[x,row].liquid>0) return false;
            return !CompanionFallSafety.TouchHazard(body,position) && CompanionNativeContact.Supported(body,position);
        }

        // Do not reserve a column in the excavation if the same upper
        // floor has a reachable, permanent lip. Only check at acquisition
        // and on exhaustion, when a previously buried opening may be clear.
        private static bool PreferOutsideBank(Actor actor, ConstructionOrder order)
        {
            var exit = order.Exit;
            var body = actor.Body;
            if (exit == null || exit.Landed || exit.Offered || body.Bottom.Y < exit.Landing.Y ||
                !CompanionNativeContact.ObservedSupport(body)) return false;
            var red = order.Site.Red;
            int y = (int)Math.Floor((exit.Landing.Y+.5f)/16);
            int x = (int)(exit.Landing.X/16);
            if (!SelectedLanding(body,red,exit.Landing)) return false;
            int probes = 0;
            for (int d=1;d<=24;d++)
                for (int side=1;side>=-1;side-=2)
                {
                    int candidate = x + side*d;
                    if (red.Contains(candidate,y) || !CompanionNativeContact.Loaded(candidate,y) ||
                        !Main.tile[candidate,y].nactive()) continue;
                    // Feet over the outer seam still overlap the receiving
                    // tile, without claiming the adjacent selected column.
                    var bank = new Vector2(candidate*16+8+side*8,y*16);
                    if (SelectedLanding(body,red,bank)) continue;
                    if (++probes > 4) return false;
                    if (!actor.Behavior.Navigator.DirectBankFlight(body,actor.Mobility,bank)) continue;
                    exit.Landing = bank;
                    return true;
                }
            return false;
        }

        // Natural completion and partial exhaustion both withdraw before
        // resuming follow. Explicit stop never initiates new construction.
        private bool BeginConstructionExit(TaskExecution step, BlueprintWork state)
        {
            var exit = state.Order.Exit;
            var body = step.Actor.Body;
            if (state.Order.Site.Blue!=null) return TryCrestExit(step,state);
            // A confirmed last break can precede touchdown. Do not let
            // follow steer a survivable checked fall into the next shaft.
            // A mount, renewed support or a bounded interruption ends this
            // wait, and an explicit cancellation never comes through here.
            if (state.Order.Site.Red!=null && body.gravDir==1 && !body.mount.Active &&
                body.velocity.Y>0 && !CompanionNativeContact.ObservedSupport(body))
            {
                if (!state.Order.LandingSince.HasValue) state.Order.LandingSince=Main.GameUpdateCount;
                if (Main.GameUpdateCount-state.Order.LandingSince.Value<180) return true;
            }
            if (exit == null || exit.Landed || body.gravDir != 1 ||
                !exit.Offered && SelectedLanding(body,state.Order.Site.Red,exit.Landing) &&
                LandingGone(body,exit.Landing)) return false;
            // A ground-level bank shares its elevation with the new floor.
            // Landing on that floor inside the site is not a return. Check
            // the nearer end on the same plane before walking back across
            // the entire site; the observed bank remains our fallback.
            if (exit.SideExit && !exit.Offered && body.Bottom.Y==exit.Landing.Y)
            {
                var bounds=state.Order.Site.Red.Bounds;
                bool left=exit.Landing.X<bounds.Left*16;
                // Leave enough room for the navigator's normal stopping
                // tolerance. Keep the observed bank on a narrow shelf.
                float margin=body.width*.5f+CompanionNavigator.TaskArrivedHorizontal;
                var clear=new Vector2(left ? bounds.Left*16-margin : bounds.RightExclusive*16+margin,exit.Landing.Y);
                if ((left ? clear.X<exit.Landing.X : clear.X>exit.Landing.X) &&
                    ValidAlternateBank(body,state.Order.Site.Red,clear)) exit.Landing=clear;
                float other=left ? bounds.RightExclusive*16+24 : bounds.Left*16-24;
                var feet=new Vector2(other,exit.Landing.Y);
                if (Math.Abs(body.Bottom.X-other)<Math.Abs(body.Bottom.X-exit.Landing.X) &&
                    ValidAlternateBank(body,state.Order.Site.Red,feet))
                {
                    exit.OtherBank=exit.Landing;
                    exit.Landing=feet;
                }
            }
            if (!exit.SideExit && OnOutsideBank(body,state.Order.Site.Red,exit.Landing))
            {
                // A shallow cut may finish entirely from the original
                // bank. Its reserved ledge still deserves the same local
                // pass as a ledge we actually used to climb back out.
                if (!exit.ReturnStep.HasValue || exit.Offered || state.Order.Site.Completed ||
                    !state.Order.Site.Current) return false;
                ResumeOnBank(step.Actor,state);
                return true;
            }
            // A full tile of slack can still put a worker inside the
            // site when the owner stands exactly against its boundary.
            float tolerance=exit.SideExit ? CompanionNavigator.TaskArrivedHorizontal : 16;
            if (Vector2.DistanceSquared(body.Bottom,exit.Landing)<=tolerance*tolerance &&
                CompanionNativeContact.ObservedSupport(body)) return false;
            if (state.Work?.Hand != null) CancelWorldUse(step);
            state.Work = null;
            if (!exit.Offered && SelectedLanding(body,state.Order.Site.Red,exit.Landing))
                AlignExitSupport(step.Actor,state.Order,exit);
            // The centre tile is outside this red region. The worker's
            // inner foot may have overlapped the very edge while it was
            // still solid, so check the cleared geometry again now.
            if (!exit.Offered && exit.ReturnLip is Vector2 lip && SafeBankContact(body,lip))
                exit.Landing=lip;
            if (!exit.Offered && (!exit.ReturnStep.HasValue || !CanStepAlong(body,exit.ReturnStep.Value.X,exit.ReturnStep.Value.Y)) &&
                state.Order.Site.Current && TryExitScaffold(step,state,exit.Landing)) return true;
            exit.Returning = true;
            exit.Started = Main.GameUpdateCount;
            SetTaskTravel(step.Actor,new TaskTravel { Feet=exit.Landing, Name="工地出口" });
            return true;
        }

        // A return ledge can shrink to a few pixels of overlap after
        // neighbouring red blocks are taken. Aim over the surviving tile
        // rather than at the old air column. A temporary step retains its
        // exact recovery plan. Never reserve a different shelf or elevation.
        private static void AlignExitSupport(Actor actor,ConstructionOrder order,ConstructionExit exit)
        {
            var body=actor.Body;
            var landing=exit.Landing;
            int y=(int)Math.Round(landing.Y/16), center=(int)(landing.X/16);
            if (body.mount.Active || landing.Y!=y*16 || body.Bottom.Y<=landing.Y ||
                CompanionRouteGrid.Classify(center,y)!=CompanionRouteGrid.Air) return;
            int left=(int)Math.Floor((landing.X-body.width*.5f)/16);
            int right=(int)Math.Ceiling((landing.X+body.width*.5f)/16)-1;
            for (int x=left;x<=right;x++)
            {
                if (x==center || !order.Site.Red.Contains(x,y) || !order.Inspect() ||
                    CompanionRouteGrid.Classify(x,y)!=CompanionRouteGrid.Solid && !RunSupport(x,y)) continue;
                if (!ProbeFooting(body,actor.Mobility.Observed,new ArrivalSearch(),new Point(x,y),0,
                    out var feet,out _) || feet.Y!=landing.Y || CompanionZoneMotion.AtFeet(body,feet)) continue;
                exit.Landing=feet;
                return;
            }
        }

        private bool CanRecoverStep(Actor actor)
        {
            var exit = OrderOf(actor)?.Exit;
            if (exit?.Returning != true || exit.Offered) return false;
            var cell = actor.Mobility.Target.ToTileCoordinates();
            var body = actor.Body;
            ActorTileReach(body).GetRanges(out int rangeX,out int rangeY);
            for (int slot=0;slot<CompanionBehavior.MainInventorySlots;slot++)
            {
                var item = body.inventory[slot];
                if (item == null || item.IsAir || item.pick <= 0 || item.channel || item.shoot > 0 || item.consumable ||
                    !SupplyAdmitted(actor,body.inventory,0,slot,ownsSelected:slot==body.selectedItem)) continue;
                if (Math.Abs(exit.Landing.X-cell.X*16-8) <= (rangeX+item.tileBoost)*16 &&
                    cell.Y*16-exit.Landing.Y < (rangeY+item.tileBoost)*16) return true;
            }
            return false;
        }

        private bool TemporaryStepAllowed(Actor actor, Point cell)
        {
            if (!actor.Behavior.Navigator.ReturningFromSite) return !Constructing(actor);
            var order = OrderOf(actor);
            return order?.Exit?.Returning == true && !order.Exit.Recovering && !order.Recalling &&
                // The existing one-step exit may outlive natural red
                // verification. It still belongs to exactly those cells.
                order.Site.Red!=null && order.Site.Source.ScaffoldSiteAllowed(order.Site,cell.X,cell.Y,true) &&
                (!order.Exit.Offered || order.Exit.StepCell == cell && actor.Mobility.Started == Main.GameUpdateCount);
        }

        // Pin the prediction at its native placement, before sending it.
        // In single player the same join point is the PlaceThing return.
        // A later debit and echo can confirm this identity, never create one.
        internal static void CaptureTemporaryStep(Actor actor,byte[] prediction)
        {
            var state = actor.Mobility;
            var order = OrderOf(actor);
            var exit = order?.Exit;
            if (exit?.Offered!=true || state.Result!=CompanionMobilityResult.Started ||
                state.Started!=Main.GameUpdateCount || exit.StepCell!=state.Target.ToTileCoordinates()) return;
            var cell = exit.StepCell;
            var tile = Main.tile[cell.X,cell.Y];
            CaptureStep(exit,order.Site.Source,tile,state.ConstructionTile,prediction);
        }

        private static void CaptureStep(TemporaryStep exit, HostBlueprint owner, Tile tile, int type, byte[] prediction)
        {
            if (exit.Watch!=null || !owner.TaskSessionCurrent || tile?.nactive()!=true ||
                tile.type!=type) { exit.Invalid=true; return; }
            exit.Watch = new HostBlueprint.TemporaryStepWatch(owner,exit.StepCell.X,exit.StepCell.Y);
            exit.Step = tile;
            exit.Placed = new TileFact(tile);
            exit.Prediction = prediction;
        }

        private void RememberTemporaryStep(Actor actor)
        {
            var exit = OrderOf(actor)?.Exit;
            if (exit?.Offered != true || exit.StepCell != actor.Mobility.Target.ToTileCoordinates()) return;
            // StepPlaced already matched this body's actual debit, target,
            // and the primary-stream receipt when playing online.
            exit.Confirmed = true;
            if (!SameTemporaryStep(exit)) exit.Invalid=true;
        }

        private bool SameTemporaryStep(TemporaryStep exit)
        {
            int x = exit.StepCell.X, y = exit.StepCell.Y;
            var tile = exit.Step;
            return exit.Confirmed && !exit.Invalid && exit.Watch?.Current==true && tile != null &&
                CompanionNativeContact.Loaded(x,y) && ReferenceEquals(Main.tile[x,y],tile) &&
                tile.nactive() && tile.type == exit.Placed.Type && (!Main.tileFrameImportant[tile.type] ||
                    tile.type == TileID.Platforms && tile.frameY == exit.Placed.FrameY ||
                    tile.type == TileID.Rope ||
                    tile.frameX == exit.Placed.FrameX && tile.frameY == exit.Placed.FrameY) &&
                tile.wall == exit.Backdrop && tile.wallColor() == 0 && !tile.invisibleWall() && !tile.fullbrightWall() &&
                tile.liquid == 0 && tile.slope() == 0 && !tile.halfBrick() && tile.color() == 0 &&
                !tile.invisibleBlock() && !tile.fullbrightBlock() && !tile.actuator() && !tile.wire() && !tile.wire2() &&
                !tile.wire3() && !tile.wire4();
        }

        private void ResumeOnBank(Actor actor,BlueprintWork state)
        {
            var order=state.Order;
            var exit=order.Exit;
            // One local pass after landing. Former support is now
            // ordinary red terrain. Never descend again to chase it.
            exit.Returning = exit.Recovering = false;
            exit.Landed = true;
            order.Span = order.Column = order.Layer = order.Excluded = 0;
            order.Changed = false;
            order.Verifying = null;
            state.Work = null;
            state.Result = null;
            state.PendingHandReleased = false;
            SetTaskTravel(actor,null);
        }

        private void PumpConstructionExit(TaskExecution step, BlueprintWork state)
        {
            var actor = step.Actor;
            var order = state.Order;
            var exit = order.Exit;
            var cell = exit.StepCell;
            void Finish(string reason = null)
            {
                bool done = order.Site.Completed;
                if (reason == null && !done)
                {
                    ResumeOnBank(actor,state);
                    return;
                }
                string result = done ? "整片红图已拆除。" : RemainingWork(order,state.HasUnconfirmedWork);
                EndTask(actor,step.Job,done && reason==null ? "succeeded" : "partial",result + reason);
            }
            if (exit.Recovering)
            {
                if (state.Result?.State == "succeeded") { Finish(); return; }
                if (state.PendingHandReleased && state.Owner.PendingTaskBuildLayers(cell.X,cell.Y)==0)
                {
                    Finish(CompanionNativeContact.Loaded(cell.X,cell.Y) && !Main.tile[cell.X,cell.Y].active() ?
                        null : "临时垫脚的拆除结果未确认。");
                    return;
                }
                if (state.Result != null || Main.GameUpdateCount-exit.Started > 600)
                    Finish("临时垫脚的拆除结果未确认。");
                return;
            }
            if (exit.Confirmed && !SameTemporaryStep(exit)) exit.Invalid = true;
            // A failed walk may still enable the legal return step.
            // Only the navigator knows whether that offer is in progress.
            // A return has 600 steps without progress, at most 3600
            // in all. Recovery above starts its own native-use clock.
            var travel=actor.TaskTravel;
            bool landed=travel?.Arrived==true && !travel.Temporary && StableTaskArrival(travel);
            // One alternate per return, within the original deadline.
            // A reserved step or a committed action still owns its goal.
            bool TryAlternate(bool stepOff)
            {
                if (exit.Offered || exit.ReturnStep.HasValue || exit.AlternateStarted.HasValue ||
                    Main.GameUpdateCount-exit.Started>=3600 || actor.Body.gravDir!=1 ||
                    actor.Behavior.Navigator.RequiresReceiver || actor.Behavior.Navigator.ActionCommitted) return false;
                var bank=stepOff ? null : exit.OtherBank;
                if (!((bank ?? OwnerExit(actor.Body,order.Site.Red,stepOff)) is Vector2 alternative) ||
                    alternative==exit.Landing || !ValidAlternateBank(actor.Body,order.Site.Red,alternative)) return false;
                exit.OtherBank=null;
                exit.Landing=alternative;
                exit.AlternateStarted=Main.GameUpdateCount;
                SetTaskTravel(actor,new TaskTravel { Feet=alternative,Name="工地出口" });
                return true;
            }
            if (Main.GameUpdateCount-exit.Started>=3600 ||
                !landed && TravelFailed(actor,order,exit.AlternateStarted ?? exit.Started,600))
            {
                if (!landed && TryAlternate(false)) return;
                Finish(exit.Offered ? "未能站稳撤离，临时垫脚未拆。" : "未能返回工地出口。");
                return;
            }
            if (!landed || actor.Mobility.PreviousSelection >= 0 || !FreeHand(actor.Body)) return;
            if (!exit.Offered)
            {
                // Reaching the last selected block can still leave a pit
                // below. Walk to a nearby permanent bank before the final
                // local pass is allowed to remove that support.
                if (order.Site.Current && !order.Site.Completed &&
                    SelectedLanding(actor.Body,order.Site.Red,exit.Landing) && TryAlternate(true)) return;
                Finish();
                return;
            }
            exit.Recovering = true;
            exit.Started = Main.GameUpdateCount;
            bool Owned()
            {
                if (OrderOf(actor)?.Exit != exit || !exit.Recovering || !SameTemporaryStep(exit) ||
                    actor.Body.Bottom.Y > exit.Landing.Y+1 || !CompanionNativeContact.ObservedSupport(actor.Body)) return false;
                var bounds = new BlueprintProjectionBounds(cell.X,cell.Y,1,1);
                foreach (var body in Main.player)
                    if (body != null && body.active && !body.dead && UnderFoot(bounds,body,CompanionNativeContact.Feet(body)))
                        return false;
                return true;
            }
            if (!state.Owner.TryTemporaryRemoval(cell.X,cell.Y,Owned,out var target) ||
                RemovalSlot(actor,state.Owner,target,out bool reachable)<0 || !reachable ||
                !ActorTileReachReady(actor.Body))
            { Finish("临时垫脚无法安全拆除。"); return; }
            PlanRemoval(step,state,target);
            if (state.Work?.Hand == null) Finish("临时垫脚无法安全拆除。");
        }
    }
}
