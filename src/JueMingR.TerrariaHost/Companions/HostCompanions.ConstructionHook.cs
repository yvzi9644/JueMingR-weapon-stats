using System;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // This is a navigation hint only. The hand still needs the actual
        // projectile identity, target and arrival surface on every strike.
        internal static Point? ConstructionHookTarget(Player body)
        {
            var actor=CompanionHooks.ConstructionHost?.Owned(body);
            return actor?.TaskWork?.Current?.State is BlueprintWork state &&
                state.Order?.Perch?.Travel!=null && state.Order.Perch.Travel==actor.TaskTravel &&
                !state.Order.Perch.Edge.HasValue && state.Work?.Removal?.Region!=null ? actor.TaskTravel.HookFace ?? state.Work.Point : (Point?)null;
        }

        internal enum HookWork { None, Settling, Bound }

        // Called only for a delivered shot owned by the current movement.
        // The same work object may retain a real binding after its trip ends.
        // An unsettled pull can wait here but cannot yet start an item use.
        internal static HookWork ReceiveConstructionHook(Player body, CompanionMobilityState native,
            CompanionHookReceipt receipt)
        {
            var actor = CompanionHooks.ConstructionHost?.Owned(body);
            if (!(actor?.TaskWork?.Current?.State is BlueprintWork state) ||
                state.Order?.Site.Red == null || actor.TaskWork.Paused || actor.DrainingActions ||
                native != actor.Mobility || !receipt.Matches(body, native) ||
                !native.OwnsAttachedHooks(body, out _) || body.grapCount != 1 || body.gravDir != 1 ||
                body.mount.Active || body.CCed || body.stoned || body.wet || body.pulley || body.noItems)
                return HookWork.None;
            var work = state.Work;
            if (work?.Removal?.Region == null || work.Operation != "mine" && work.Operation!="remove_wall" ||
                work.Removal.Worker != body ||
                work.Removal.Bounds.Width != 1 || work.Removal.Bounds.Height != 1 ||
                !state.Order.Site.Current || !ConstructionPermitted(work)) return HookWork.None;
            if (work.Anchor != null) return CanWorkFromHook(actor, work) ? HookWork.Bound : HookWork.None;
            var trip = state.Order.Perch;
            if (receipt.Bound || trip?.Travel == null || trip.Travel != actor.TaskTravel ||
                trip.Edge.HasValue || native.Hook.type != trip.Hook ||
                (trip.Travel.HookFace ?? work.Point)!=native.Hook.Center.ToTileCoordinates() ||
                Math.Abs(body.Center.Y - native.Hook.Center.Y) > body.height + 8) return HookWork.None;
            if (body.velocity.LengthSquared() > .01f || Math.Abs(body.velocity.X) > .01f) return HookWork.Settling;
            if (!CompanionHooks.ConstructionHost.ActorTileReachReady(body) || !body.IsInTileInteractionRange(work.Point.X,work.Point.Y,
                    CompanionHooks.ConstructionHost.ActorTileReach(body),ConstructionReach(body,work.Selected,work.Operation)) ||
                !CanLandAfterRemoval(body, work.Removal.Bounds, (int)(body.Bottom.Y / 16), null))
                return HookWork.None;
            var binding = receipt.Bind(body, native);
            if (binding == null) return HookWork.None;
            work.AnchorTile=native.Hook.Center.ToTileCoordinates();
            work.Anchor = native.Hook;
            work.AnchorKey = native.HookKey;
            work.AnchorBinding = binding;
            return HookWork.Bound;
        }

        // A finished hand can hand back the same suspension before
        // the next page grant. Preserve it while an upper piece still
        // needs it. Only the last, separately selected pick may propose
        // the anchor itself. Selection confers no native-use authority.
        private void ContinueFromContact(TaskExecution step,BlueprintWork state,WorldUse prior)
        {
            var order=state.Order;
            var region=order.Site.Red;
            var actor=step.Actor;
            var body=actor.Body;
            var face=prior.AnchorTile;
            if (region==null || region!=prior.Removal.Region || !ActorTileReachReady(body)) return;
            // Reach is checked with the next tool, which can reach farther than the last.
            bool opening=order.Span<region.Spans.Count && region.Spans[order.Span].Y<face.Y-6;
            for (int y=face.Y-6;y<=face.Y;y++)
            for (int lane=0;lane<(y==face.Y && !opening ? 1 : 3);lane++)
            {
                // Clear the shoulders beside a hanging head before
                // cutting the anchor. Otherwise the next jump can hit
                // the last pixel of a tile in the same row.
                int x=face.X+AlternatingOffset(opening && y==face.Y ? (lane+1)%3 : lane);
                if (opening && (x*16>=body.Hitbox.Right || (x+1)*16<=body.Hitbox.Left)) continue;
                if (!region.Contains(x,y)) continue;
                if (!order.Inspect()) return;
                bool support=y==face.Y && x==face.X;
                // Keep a tall ascent's opening to the actual body lanes.
                // A background swing cannot open a jump or a hook line.
                ushort exclude=support ? unchecked((ushort)~HostBlueprint.TaskTileBody) : (ushort)0;
                if (!state.Owner.PlanCrewDemolition(region,x,y,exclude,out var piece,body,out _,
                    support ? prior.AnchorBinding : null) ||
                    piece.Bounds.Width!=1 || piece.Bounds.Height!=1 ||
                    piece.Operation!="mine" && (opening || piece.Operation!="remove_wall")) continue;
                int slot=RemovalSlot(actor,state.Owner,piece,out bool reachable);
                if (slot<0 || !reachable) continue;
                var next=RemovalWork(step,state,piece,slot);
                if (!ConstructionPermitted(next) || ConstructionOccupied(actor,next,state.Owner)) continue;
                InheritContact(next,prior);
                state.MaterialType=next.Selected.type;
                state.Work=next;
                return;
            }
        }

        private static void InheritContact(WorldUse work,WorldUse prior)
        {
            work.Anchor=prior.Anchor;
            work.AnchorTile=prior.AnchorTile;
            work.AnchorKey=prior.AnchorKey;
            work.AnchorBinding=prior.AnchorBinding;
        }

        // Called again at the native hand boundary. Player.Update can clear
        // grappling[] before ItemCheck; the actor's live projectile lease
        // survives that scratch reset. A later shot cannot inherit the hand.
        private static bool CanWorkFromHook(Actor actor,WorldUse work)
        {
            var body=actor.Body;
            var native=actor.Mobility;
            return work.AnchorBinding != null && work.AnchorBinding.Current(body, native) &&
                (actor.TaskWork?.Current?.State as BlueprintWork)?.Work == work &&
                work.Anchor!=null && work.Anchor==native.Hook && work.AnchorKey==native.HookKey &&
                native.Hook.Center.ToTileCoordinates()==work.AnchorTile &&
                (body.grapCount==0 || body.grapCount==1 && native.OwnsAttachedHooks(body,out _) &&
                    Main.projectile[body.grappling[0]]==work.Anchor) &&
                body.active && !body.dead && !body.stoned && !body.mount.Active &&
                !body.CCed && !body.noItems && !body.wet && !body.pulley &&
                body.gravDir==1 && body.velocity.LengthSquared()<=.01f &&
                !CompanionZoneMotion.AtFeet(body,body.Bottom) &&
                CanLandAfterRemoval(body,work.Removal.Bounds,(int)(body.Bottom.Y/16),null);
        }
    }
}
