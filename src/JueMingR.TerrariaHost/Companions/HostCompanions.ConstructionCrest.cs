using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // At exhaustion only, look for the crest of a wall between a
        // grounded builder and an outside owner. These are travel offers:
        // neither a route proof nor a claim on the red exit's temporary step.
        private bool TryCrestExit(TaskExecution step, BlueprintWork state)
        {
            var actor=step.Actor;
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            var order=state.Order;
            if (state.Moves==0 || state.HasUnconfirmedWork || order.Scaffold?.Open.Count>0 ||
                owner==null || owner.dead || !owner.active ||
                body.Center.X<state.X*16 || body.Center.X>=(state.X+state.View.Width)*16 ||
                owner.Right.X>state.X*16 && owner.Left.X<(state.X+state.View.Width)*16 ||
                Math.Abs(owner.Center.X-body.Center.X)<motion.HookRange*.5f ||
                !CompanionMotionProbe.CanClimbPlatform(body,motion) || motion.WingAbilities ||
                !CompanionNativeContact.ObservedSupport(body) || !CompanionNativeContact.ObservedSupport(owner) ||
                !SafeBankContact(body,owner.Bottom)) return false;

            // A final placement can settle on a peer's turn. Never read
            // a wall on that turn. Allow one last rotation after the
            // cooldown, then release even if eligibility never returns.
            uint now=Main.GameUpdateCount, age=now-(order.LandingSince ?? now);
            const int limit=CompanionTravelGeometry.RouteCooldown;
            if (!HasTaskSearchGrant(actor))
            {
                if (!order.LandingSince.HasValue) order.LandingSince=now;
                return age<limit+actors.Count;
            }

            // Without a snapshot, only the first and last rotation need
            // the shared entrance check. A plain floor can finish at once.
            bool full=CompanionRoutePlanner.TryReserveCapture(now);
            if (!full && age>=actors.Count && age<limit) return true;

            int side=Math.Sign(owner.Center.X-body.Center.X);
            int span=Math.Min(32,(int)(motion.HookRange/16)), reads=0;
            bool known=true;
            bool Solid(int x,int y)
            {
                var cell=CompanionRouteGrid.Classify(x,y);
                ++reads;
                if (cell==CompanionRouteGrid.Unknown) known=false;
                return cell==CompanionRouteGrid.Solid;
            }
            Vector2 Feet(int x,int y) => new Vector2(x*16+8,y*16);
            try
            {
                int wall=(int)(body.Center.X/16), row=(int)(body.Top.Y/16)-1;
                int i;
                for (i=0;i<span && !Solid(wall,row);i++) wall+=side;
                if (!known || i==span || (wall*16+8-owner.Center.X)*side>=0) return false;

                // A missing brick smaller than the body is not a passage.
                // Follow the upper edge only while its steps stay connected.
                for (int y=row+1;y*16<body.Bottom.Y;y++)
                    if (!Solid(wall,y)) return false;
                int top=row;
                for (int y=row-1;y>=row-span && (top-y-1)*16<body.height;y--)
                    if (Solid(wall,y) || Solid(wall+side,y)) top=y;
                float jump=CompanionRouteGrid.JumpRise(motion);
                if (!known || (row-top)*16<jump || !Solid(wall,top) || owner.Bottom.Y-top*16<=jump) return false;
                if (!full)
                {
                    if (age>=limit) EndCrestExit(step,state,false);
                    else if (!order.LandingSince.HasValue) order.LandingSince=now;
                    return true;
                }
                int lip=wall, height=top, crown=wall;
                for (i=0;i<span/2;i++)
                {
                    int y=height;
                    while ((y-height)*16<=body.height && !Solid(lip-side,y)) y++;
                    if ((y-height)*16>body.height) break;
                    lip-=side;
                    height=y;
                }
                while (Math.Abs(crown-wall)<span/2 && Solid(crown+side,top)) crown+=side;
                var edge=Feet(lip,height)-Vector2.UnitX*side*Math.Max(0,body.width*.5f-8);
                var ridge=Feet(crown,top);
                var receiver=new Point((int)((owner.Bottom.X-side*body.width*.5f)/16),(int)(owner.Bottom.Y/16));
                if (!known || !Solid(receiver.X,receiver.Y) || !SafeBankContact(body,edge) || !SafeBankContact(body,ridge) ||
                    Math.Abs(ridge.X-owner.Center.X)>motion.HookRange) return false;

                // Stage far enough out to approach shoulder first. Only a
                // forecast from the actual stopped body may launch the jump.
                int floor=(int)(body.Bottom.Y/16);
                float ratio=(body.width+16f)/(body.height+16f);
                int stride=(int)Math.Ceiling((floor-height)*ratio);
                if (stride<=0 || stride>=span) return false;
                // A lower finish can put both floor-based columns beyond
                // the bank. Only after those fail, credit whole rows of
                // jump lift for one nearer takeoff in the same snapshot.
                int lifted=(int)Math.Ceiling((floor-height-(int)(jump/16))*ratio);
                bool nearer=lifted>0 && lifted<stride-1;
                for (int pass=0;pass<=(nearer ? 1 : 0);pass++)
                for (int y=floor;(y-floor)*16<=body.height+jump && y-floor<=span;y++)
                for (int shift=0;shift<=1-pass;shift++)
                {
                    if (reads>=256) return false;
                    int x=lip-side*(pass==0 ? stride-shift : lifted);
                    if (!Solid(x,y) || !SafeBankContact(body,Feet(x,y))) continue;
                    if (!known) return false;
                    var path=new Queue<TaskTravel>();
                    void Offer(Vector2 feet,Point? anchor=null) =>
                        path.Enqueue(new TaskTravel { Feet=feet, BankAnchor=anchor, Name="工地出口" });
                    if (Vector2.DistanceSquared(body.Bottom,Feet(x,y))>64) Offer(Feet(x,y));
                    Offer(edge,new Point(lip,height));
                    if (ridge!=edge) Offer(ridge);
                    Offer(owner.Bottom,receiver);
                    order.Exit=new ConstructionExit { Landing=owner.Bottom, Crest=path, Returning=true, Started=Main.GameUpdateCount };
                    SetTaskTravel(actor,path.Dequeue());
                    return true;
                }
                return false;
            }
            finally
            {
#if DEBUG
                CompanionRoutePlanner.RecordSurvey(reads,full);
#endif
            }
        }

        private void PumpCrestExit(TaskExecution step, BlueprintWork state)
        {
            var actor=step.Actor;
            var order=state.Order;
            var exit=order.Exit;
            var trip=actor.TaskTravel;
            bool landed=trip?.Arrived==true && !trip.Temporary && StableTaskArrival(trip) &&
                CompanionNativeContact.ObservedSupport(actor.Body);
            bool stale=owner==null || !owner.active || owner.dead || Vector2.DistanceSquared(owner.Bottom,exit.Landing)>16*16 ||
                !CompanionNativeContact.ObservedSupport(owner) || landed && !SafeBankContact(actor.Body,exit.Landing);
            if (!landed && (!stale || actor.Behavior.Navigator.ActionCommitted) &&
                !TravelFailed(actor,order,exit.AlternateStarted ?? exit.Started,600) &&
                Main.GameUpdateCount-exit.Started<3600) return;
            if (landed && !stale && exit.Crest.Count>0 && Main.GameUpdateCount-exit.Started<3600)
            {
                exit.AlternateStarted=Main.GameUpdateCount;
                SetTaskTravel(actor,exit.Crest.Dequeue());
                return;
            }
            bool home=landed && !stale && exit.Crest.Count==0 &&
                Vector2.DistanceSquared(actor.Body.Bottom,exit.Landing)<=16*16;
            EndCrestExit(step,state,home);
        }

        private void EndCrestExit(TaskExecution step, BlueprintWork state, bool home)
        {
            bool done=state.Order.Site.Completed;
            string result=done ? "整份蓝图已搭建完成。" : RemainingWork(state.Order,state.HasUnconfirmedWork);
            EndTask(step.Actor,step.Job,done && home ? "succeeded" : "partial",
                home ? result : result+"未能返回工地出口。");
        }
    }
}
