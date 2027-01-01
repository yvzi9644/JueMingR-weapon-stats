using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // ItemCheck_UseMiningTools reads the tile even when it will reject
        // the range. Keep a real loaded tile beyond both the active native
        // Simple limits and this actor's own reach, including tool boost.
        private bool TryToolSwingAim(Player body, Item item, Vector2 target, out Vector2 aim)
        {
            var center = body.Center.ToTileCoordinates();
            TileReachCheckSettings.Simple.GetTileRegion(body,out int left,out int top,out int right,out int bottom,item.tileBoost);
            ActorTileReach(body).GetTileRegion(body,out int x0,out int y0,out int x1,out int y1,item.tileBoost);
            var front = target.X < body.Center.X ? Math.Min(left,x0)-1 : Math.Max(right,x1)+1;
            int x = center.X + Math.Sign(front-center.X);
            if (CompanionNativeContact.CollisionTile(front,center.Y)) aim = new Point(front,center.Y).ToWorldCoordinates();
            else if (CompanionNativeContact.CollisionTile(x,Math.Min(top,y0)-1)) aim = new Point(x,Math.Min(top,y0)-1).ToWorldCoordinates();
            else if (CompanionNativeContact.CollisionTile(x,Math.Max(bottom,y1)+1)) aim = new Point(x,Math.Max(bottom,y1)+1).ToWorldCoordinates();
            else { aim = body.Center; return false; }
            return true;
        }

        // Use the same contact prediction and known projectile parent as
        // fishing. Evasion can move us out of the projected hit before the
        // old hand has released. Keep that exact nearby attacker briefly,
        // without renewing the window on mere visibility.
        private static void ObserveConstructionThreat(Actor actor,ConstructionOrder order)
        {
            var threats = order.Threats;
            actor.Behavior.RefreshFishingThreats(actor.Body,threats);
            if (threats.Danger)
            {
                order.LastThreat = Main.GameUpdateCount;
                order.Attacker = threats.Count > 0 ? threats[0] : null;
                order.AttackerGeneration = order.Attacker?.generation ?? 0;
            }
            else if (order.LastThreat.HasValue && Main.GameUpdateCount - order.LastThreat.Value < 36 &&
                order.Attacker?.active == true && order.Attacker.generation == order.AttackerGeneration &&
                DistanceToReceiveBox(actor.Body,order.Attacker) <= 96)
                threats.Add(order.Attacker);
        }

        // PumpConstruction still checks authority and site identity first.
        // Keep the cursor and travel anchor. Pause only planning clocks,
        // never the native hand's send / debit / confirmation deadlines.
        private bool HoldConstructionForDefense(TaskExecution step, BlueprintWork state)
        {
            var order = state.Order;
            if (!order.LastThreat.HasValue) return false;
            var actor = step.Actor;
            if (Main.GameUpdateCount - order.LastThreat.Value >= 36 &&
                (!actor.Combat.StartedAttack || FreeHand(actor.Body) && !actor.Body.channel))
            {
                order.LastThreat = null;
                order.Attacker = null;
                // Defence may change the selected slot or the world.
                // Re-read them before keeping an unissued trip. Giving a
                // still valid approach a fresh deadline on every return
                // from danger can starve the remainder of the same order.
                if (state.Work is WorldUse work && work.Hand==null &&
                    (work.Removal?.Region==null || work.Arrival==null || work.Anchor!=null || work.Scaffold ||
                     actor.TaskWorldHand!=null || !(actor.TaskTravel is TaskTravel trip) || trip.LocalHold ||
                     trip.Attempt!=step || trip.Control!=step.Job.Id || actor.TaskControlId!=step.Job.Id ||
                     !ConstructionSiteCurrent(state,work) || !CompanionNativeContact.Loaded(work.Point.X,work.Point.Y) ||
                     !WorldTargetCurrent(work.Before,new TileFact(Main.tile[work.Point.X,work.Point.Y]),work.Operation) ||
                     !ConstructionSourceCurrent(actor,work,state.MaterialType,state.Owner)))
                    state.Work=null;
                if (order.Exit?.Returning != true && !order.MovingAside.HasValue && state.Work == null)
                    SetTaskTravel(actor,null);
                return false;
            }
            PausePlanning(state,actor.TaskTravel);
            return true;
        }

        private static void PausePlanning(BlueprintWork state,TaskTravel travel)
        {
            var order=state.Order;
            order.Journey.Pause(travel);
            // A walk along the edge or back to a platform can have no
            // hand yet. It spends the perch start, not a WorldUse clock.
            if (state.Work==null && travel!=null && order.Perch?.Travel==travel)
                order.Perch.Started++;
            order.MovingAside++;
            order.Waiting++;
            order.Verifying++;
            order.SupportNotice++;
            order.LandingSince++;
            if (order.Exit?.Returning==true && !order.Exit.Recovering)
            {
                order.Exit.Started++;
                order.Exit.AlternateStarted++;
            }
            if (order.Scaffold is ScaffoldPlan plan && state.Work?.Hand==null && !plan.Using)
                plan.Started++;
            if (state.Work!=null && state.Work.Hand==null)
            {
                state.Work.Started++;
                state.Work.AdvancedAt++;
            }
        }
    }
}
