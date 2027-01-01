using System;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // For the same layer, compare frames to enter native range and
        // finish the cut. A high pick rating alone cannot buy a longer
        // handle. A jump estimate is never a travel or damage receipt.
        private int RemovalTravelEstimate(Actor actor,HostBlueprint.DemolitionTarget target,
            int boost,int interval,int hits,out int repeat)
        {
            repeat=0;
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            if (!motion.Ready || actor.Mobility.AwaitingEquipmentObservation || body.gravDir!=1) return 0;
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            float gap=Math.Abs(body.Center.X-target.X*16-8)-(rx+boost)*16-7-body.width*.5f;
            int walk=(int)Math.Ceiling(Math.Max(0,gap)/Math.Max(.5f,motion.Speed));
            float rise=body.Bottom.Y-ConstructionHandEdge(body,target.Y,ry+boost);
            if (rise<=0) return walk;
            int climb=(int)Math.Ceiling(rise/Math.Max(.5f,motion.JumpSpeed));
            if (body.mount.Active || motion.WingAbilities || motion.ExtraJumps!=0 || motion.RocketAvailable ||
                motion.Wet || motion.Pulley || motion.GrappleAttached || motion.GrappleInFlight)
                return walk+climb;

            float apex=CompanionRouteGrid.JumpRise(motion);
            float gravity=Math.Max(.02f,Math.Abs(motion.Gravity));
            int flight=motion.JumpHeight+1+(int)(motion.JumpSpeed/gravity)+
                (int)Math.Ceiling(Math.Sqrt(2*apex/gravity));
            // If a single jump cannot bring this tool into range, allow
            // for an extra approach. A real perch or hook may still work.
            if (rise>apex) return walk+climb+flight;
            if (hits>1)
            {
                int window=(int)(2*Math.Sqrt(2*(apex-rise)/gravity));
                int strikes=1+window/interval;
                int returns=(hits-1)/strikes;
                repeat=returns*Math.Max(0,flight-strikes*interval);
            }
            return walk+climb+repeat;
        }

        // GetTileRegion floors the leading edge of the actual body.
        // Stay two pixels inside that edge when pricing a moving hand,
        // whether it places a tile or strikes an existing one.
        private static float ConstructionHandEdge(Player body,int row,int reach) =>
            (row+reach+1)*16+body.height-2;

        // A partial sweep cannot rule out a direct shot. Preserve the
        // original offer if this page has no more inspection allowance.
        private static bool DirectHookBlocked(Actor actor,ConstructionOrder order,Vector2 point)
        {
            var motion=actor.Mobility.Observed;
            var body=actor.Body;
            if (motion.HookRange<=0 || !CompanionMobilityGeometry.HookAnchorAt(body,body.Center,point,
                motion.HookType,motion.HookRange,false)) return true;
            float distance=Vector2.Distance(body.Center,point);
            for (float d=0;d<distance;d+=6f)
            {
                if (!order.Inspect()) return false;
                if (!CompanionMobilityGeometry.HookSweepStep(body,body.Center,point,motion.HookType,distance,d))
                    return true;
            }
            return false;
        }

        // Offer a reusable support only for repeated airborne cuts on
        // known terrain. Occupied, predicted, and already-damaged targets
        // retain their original owner and deadline. The survey must beat
        // the saved return flights INCLUDING its own retrieval.
        private bool CanStageRemoval(TaskExecution step,BlueprintWork state,WorldUse work,int repeat)
        {
            var actor=step.Actor;
            var body=actor.Body;
            var order=state.Order;
            var target=work.Removal;
            if (order.Site.Red==null || target.Region==null ||
                order.Excluded!=0 || target.Operation!="mine" || target.Bounds.Width!=1 ||
                target.Bounds.Height!=1 || state.HasUnconfirmedWork || actor.TaskTravel!=null ||
                body.velocity.Y!=0 ||
                !ConstructionPermitted(work) || ConstructionOccupied(actor,work,state.Owner) ||
                body.hitTile.TryFinding(target.X,target.Y,1)>=0) return false;
            // Owning a hook is not a free workstation. Defer spending
            // only for a real, exposed anchor along this direct approach.
            // The navigator still owns the launch and the actual binding.
            if (!DirectHookBlocked(actor,order,new Vector2(target.X*16+8,target.Y*16+8))) return false;
            // Count only neighbouring single cells of the same material
            // that can share this cut. The forecast uses the order's red
            // scan allowance. The actual hand still rechecks every cell.
            int count=1;
            for (int i=1;i<=4;i++)
            {
                int x=target.X+((i&1)==0 ? i/2 : -(i+1)/2), y=target.Y;
                if (!order.Inspect()) return false;
                if (!target.Region.Contains(x,y) || !CompanionNativeContact.Loaded(x,y) ||
                    Main.tile[x,y].type!=target.Before.Type ||
                    !state.Owner.TryCrewDemolition(target.Region,x,y,(ushort)~target.Layer,out var next,body) ||
                    next.Bounds.Width!=1 || next.Bounds.Height!=1 ||
                    !state.Owner.DemolitionTool(next,body,work.Selected)) continue;
                var candidate=RemovalWork(step,state,next,work.Chosen);
                if (!ConstructionPermitted(candidate) || ConstructionOccupied(actor,candidate,state.Owner)) continue;
                count++;
            }
            return TryPriceScaffold(step,state,repeat*count);
        }
    }
}
