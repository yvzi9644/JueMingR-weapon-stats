using System;
using JueMingR.Features.Blueprint;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Only a scoped, native construction hand can stand in for the
        // local player. In particular a recall, attack or preview cannot.
        internal static bool IsConstructionOwner(Player player) =>
            ReferenceEquals(Main.ActivePlayerFileData?.Player,player) &&
            CompanionHooks.CurrentActor is Actor actor && ReferenceEquals(actor.Body,Main.LocalPlayer) &&
            (actor.TaskWorldHand?.Execution.State is BlueprintWork state && state.Order != null ||
             actor.Mobility.Action == CompanionMovementActivation.PlaceStep &&
             actor.Mobility.Result == CompanionMobilityResult.Started && actor.Mobility.Started == Main.GameUpdateCount &&
             OrderOf(actor)?.Exit?.Offered == true);

        internal static bool IsConstructionHand(Player player) =>
            CompanionHooks.CurrentActor is Actor actor && ReferenceEquals(actor.Body,player) &&
            actor.TaskWorldHand is TaskWorldHand hand && hand.Execution.State is BlueprintWork state && state.Order != null &&
            hand.Previous >= 0 && player.selectedItem == hand.Slot;

        internal static bool AllowConstructionHit(Player player, int x, int y, string operation)
        {
            if (!IsConstructionHand(player)) return true;
            var hand = CompanionHooks.CurrentActor.TaskWorldHand;
            if (!ConstructionPressCurrent(hand) || hand.Point.X != x || hand.Point.Y != y) return false;
            // ActuallyUseMiningTool is also the first half of wall and
            // shaping attempts. Only the exact leaf may modify its layer.
            if (operation == "cut") return hand.Operation == "mine";
            if (operation == "mine") return hand.Operation == "mine" || hand.Operation == "remove_wall" || hand.Operation == "hammer";
            return hand.Operation == operation;
        }

        private static bool ConstructionPressCurrent(TaskWorldHand hand) =>
            hand.Submitted && !hand.Cancelled && !hand.SentToWorld && hand.NativeAt == Main.GameUpdateCount &&
            ReferenceEquals(hand.Execution.Job.Current,hand.Execution) &&
            !CompanionZones.Current.ForbidBuild && WorldActionPermitted(hand.Point,hand.Operation,hand.Placement) &&
            ScaffoldPressCurrent(hand) &&
            (hand.Operation != "place_wall" || WallFillPermitted(hand.Point,hand.Source) &&
                hand.BlueprintPrediction?.Owner.WallFillPending(hand.Point.X,hand.Point.Y,hand.Source)!=true);

        internal static bool AllowConstructionPlace(Player player) =>
            !IsConstructionHand(player) || ConstructionPressCurrent(CompanionHooks.CurrentActor.TaskWorldHand);

        private static int ConstructionReach(Player player, Item item, string operation) =>
            item == null ? 0 : item.tileBoost +
                (operation == "mine" || operation == "remove_wall" || operation == "hammer" ? 0 : player.blockRange);

        // Only the current approach may offer an in-flight handoff. The
        // rectangle is a planning hint for a body sweep, never permission to
        // use the tool. The real hand rechecks range, stance and ownership.
        internal static Rectangle WorkReach(TaskTravel travel, Player body, bool singleTile = false) =>
            WorkReach(travel, body, out _, singleTile);

        internal static Rectangle WorkReach(TaskTravel travel, Player body, out Rectangle solid, bool singleTile = false)
        {
            solid = default;
            var host = CompanionHooks.ConstructionHost;
            if (travel.LocalHold || travel.Temporary || travel.WalkingHand != null ||
                !(travel.Attempt?.State is BlueprintWork state) || state.Order == null ||
                state.Order.Exit?.Returning == true || !(state.Work is WorldUse work) ||
                work.Scaffold || work.Anchor != null || work.Selected == null ||
                singleTile && (work.Operation != "place_tile" || state.Order.Site.Red != null || work.Arrival == null ||
                    work.Placement.HasValue && (work.Placement.Value.Width != 1 || work.Placement.Value.Height != 1)) ||
                travel.Attempt.Actor?.Body != body || host == null || !host.ActorTileReachReady(body)) return default;
            // Only the placement that would obstruct our remaining jump
            // needs a swept body check. Walls and platforms stay passable.
            int type = work.Selected.createTile;
            if (work.Operation == "place_tile" && (uint)type < Main.tileSolid.Length &&
                Main.tileSolid[type] && !Main.tileSolidTop[type] && !ClingsInPassage(type))
                solid = WorkPixels(work);
            host.ActorTileReach(body).GetRanges(out int x, out int y);
            int boost = ConstructionReach(body, work.Selected, work.Operation);
            var target = new Rectangle(work.Point.X * 16, work.Point.Y * 16, 16, 16);
            target.Inflate((x + boost) * 16, (y + boost) * 16);
            return target;
        }

        private static void PinConstructionSource(WorldUse work, Actor actor, int slot)
        {
            work.Inventory = actor.Body.inventory;
            work.Selected = work.Inventory[slot];
            work.Chosen = slot;
            work.Quantity = work.Selected.stack;
        }

        private bool ConstructionSourceCurrent(Actor actor, WorldUse work, int itemType, HostBlueprint owner) =>
            ConstructionSourceCurrent(actor,work,itemType,owner,out _);

        private bool ConstructionSourceCurrent(Actor actor, WorldUse work, int itemType, HostBlueprint owner,out ConstructionGap reason,
            bool checkingDemand=false)
        {
            reason=ConstructionGap.None;
            var item = work.Selected;
            var body = actor.Body;
            return !body.noBuilding && ReferenceEquals(body.inventory,work.Inventory) &&
                (work.Anchor==null || CanWorkFromHook(actor,work)) &&
                ReferenceEquals(item,body.inventory[work.Chosen]) && item.type == itemType && !item.IsAir &&
                (checkingDemand || item.stack == work.Quantity) && (!item.favorited || !item.consumable) &&
                (work.Operation!="place_wall" || !owner.WallFillPending(work.Point.X,work.Point.Y,item)) &&
                SupplyAdmitted(actor,body.inventory,0,work.Chosen,ownsSelected:body.selectedItem==work.Chosen) &&
                (work.Removal == null ? work.Material?.Current(item) != false :
                    owner.DemolitionCurrent(work.Removal,out reason) && owner.DemolitionTool(work.Removal,body,item));
        }

        private bool ConstructionOccupied(Actor actor, WorldUse work, HostBlueprint source)
        {
            var box = work.Placement ?? new Rectangle(work.Point.X,work.Point.Y,1,1);
            if (source.PlayerWorkingOn(new BlueprintProjectionBounds(box.Left,box.Top,box.Width,box.Height))) return true;
            foreach (var other in actors.Values)
            {
                if (other == actor) continue;
                var target = (other.TaskWork?.Current?.State as BlueprintWork)?.Work;
                var hand = other.TaskWorldHand;
                if (hand != null && box.Intersects(hand.Placement ?? new Rectangle(hand.Point.X,hand.Point.Y,1,1)) ||
                    target != null && box.Intersects(target.Placement ?? new Rectangle(target.Point.X,target.Point.Y,1,1))) return true;
            }
            return false;
        }

        private static bool ConstructionPermitted(WorldUse work) =>
            CompanionZones.Current.Ready && !CompanionZones.Current.ForbidBuild &&
            WorldActionPermitted(work.Point,work.Operation,work.Placement) &&
            (work.Operation != "place_wall" || WallFillPermitted(work.Point,work.Selected)) &&
            (work.Operation != "actuate" || ObjectPermitted(work.Point.X,work.Point.Y,ZoneKind.Build));

        // PlaceThing_Walls_FillEmptySpace runs inside the same ItemCheck.
        // With a stack it can spend another wall on a cardinal hole. Count
        // the requested wall as already present, without touching the tile.
        private static bool WallFillPermitted(Point point, Item source)
        {
            var zones = CompanionZones.Current;
            if (source.stack <= 1 || (zones.Kinds & ZoneKind.Build) == 0) return true;
            bool Safe(int x,int y) => !zones.Has(x,y,ZoneKind.Build) ||
                !HostBlueprint.MayFillWall(point.X,point.Y,x,y,source.createWall);
            return Safe(point.X-1,point.Y) && Safe(point.X+1,point.Y) &&
                Safe(point.X,point.Y-1) && Safe(point.X,point.Y+1);
        }

        private static bool ConstructionSiteCurrent(BlueprintWork state, WorldUse work) => state.Order.Site.Current ||
            work.Removal?.TemporaryOwned != null && state.Order.Site.SessionCurrent && state.Order.Site.Completed &&
            (state.Order.Exit?.Returning == true || state.Order.Scaffold?.State==ScaffoldPhase.Return &&
                ReferenceEquals(work.Removal.TemporaryOwned,state.Order.Scaffold.Removing));

        private static bool SingleConstructionPlacement(TaskWorldHand hand) =>
            (hand.Operation == "place_tile" || hand.Operation == "place_wall") &&
            hand.Execution.State is BlueprintWork state && state.Order != null;

        private bool ConstructionHandCurrent(Actor actor, TaskWorldHand hand)
        {
            if (!(hand.Execution.State is BlueprintWork state) || state.Order == null) return true;
            var work = state.Work;
            return work?.Hand == hand && !hand.Cancelled && ConstructionSiteCurrent(state,work) &&
                actor.Profile.DataEpoch == hand.Execution.Job.Identity.DataEpoch && ConstructionPermitted(work) &&
                !ConstructionOccupied(actor,work,state.Owner) && ConstructionSourceCurrent(actor,work,hand.Type,state.Owner) &&
                PlacementGap(actor.Body,state,work) == ConstructionGap.None &&
                ConstructionStance(actor,state,work,CompanionNativeContact.Feet(actor.Body),false);
        }

        private static int ChestRemoval(ushort type) => type == 21 ? 1 : type == 88 ? 3 : type == 467 ? 5 : -1;

        // The server sends 34 at the normalized top left, even if the
        // original pick hit a lower member. 17/20 also has no local removal.
        // Only the primary decoder changes the shared chest/terrain state.
        internal void ObserveContainerRemoval(int operation, int x, int y)
        {
            foreach (var actor in actors.Values)
            {
                var hand = actor.TaskWorldHand;
                if (hand?.Removal == null || !hand.SentToWorld || hand.Operation != "mine" || hand.Cancelled ||
                    actor.Connection?.Finished != false || !SupplyActorReady(actor) || actor.TaskWork?.Current != hand.Execution) continue;
                var box = hand.Removal.Bounds;
                if (operation == 20)
                {
                    if (hand.Before.Type != 470 && hand.Before.Type != 475 || hand.Point.X != x || hand.Point.Y != y) continue;
                }
                else if (operation != ChestRemoval(hand.Before.Type) || box.Left != x || box.Top != y) continue;
                for (int j=box.Top;j<box.Bottom;j++)
                    for (int i=box.Left;i<box.Right;i++)
                        if (!CompanionNativeContact.Loaded(i,j) || Main.tile[i,j].active()) return;
                hand.ContainerGone = true;
            }
        }
    }
}
