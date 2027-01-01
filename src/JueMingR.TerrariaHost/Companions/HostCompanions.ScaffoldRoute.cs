using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // A clear jump may still end in a closed pocket. Check the same
        // hand and exit conditions used at arrival before spending stock.
        private bool CanLaunchFrom(Actor actor,BlueprintWork state,ScaffoldPlan plan,Vector2 from,float receiver)
        {
            var hand=new Vector2(from.X,receiver);
            return CompanionMotionProbe.ClearTransfer(from,hand,actor.Body.width,actor.Body.height) &&
                ConstructionStance(actor,state,plan.Formal,hand,true);
        }

        // Stock is a ceiling. When an upward link is forbidden, keep
        // the highest usable deck, including its actual stance and cost.
        private bool BetterLaunch(Actor actor,BlueprintWork state,ScaffoldPlan plan,ScaffoldCell deck,ScaffoldCell best)
        {
            var from=deck.Stand;
            return (best==null || from.Y<best.Stand.Y) && ScaffoldJump(actor,plan,from.Y,out float target) &&
                CanLaunchFrom(actor,state,plan,from,target);
        }

        // After direct approaches fail, connect supported decks inside
        // the same work strip. Every edge costs one real block. A worker
        // must stand still on each deck, so the shortest chain to that
        // contact leaves the most stock for the next step. The iterator
        // belongs to SurveyScaffold and yields for each geometry check.
        private IEnumerable<bool> ConnectingSteps(Actor actor,BlueprintWork state,ScaffoldPlan plan,
            int floor,int rise,int radius,int type,int primary,int available)
        {
            var body=actor.Body;
            var reached=new HashSet<Point>();
            var fronts=new Queue<(ScaffoldCell Link,int Used)>();
            bool solid=type==ItemID.DirtBlock;
            void Offer(Point p,ScaffoldCell previous,int used)
            {
                if (Math.Abs(p.X-plan.Target.X)>radius || reached.Contains(p) ||
                    !state.Owner.ScaffoldSiteAllowed(state.Order.Site,p.X,p.Y,false)) return;
                var stand=new Vector2(p.X*16+8,p.Y*16);
                var ground=previous?.Ground ?? new Vector2(stand.X,floor*16);
                if (previous==null && (!plan.Read(p.X,floor) || !ScaffoldFloor(plan,p.X,floor) ||
                    !CompanionNativeContact.Supported(body,CompanionNativeContact.TopLeft(body,ground)) ||
                    CompanionZoneMotion.AtFeet(body,ground))) return;
                var link=new ScaffoldCell { Ground=ground,Previous=previous,StepCell=p,
                    Type=used<=primary ? type : ItemID.StoneBlock,Tower=true,
                    Bridge=previous!=null && previous.StepCell.Y==p.Y,
                    Approach=previous?.Stand ?? ground,Stand=stand };
                if (!CanPlanStep(body,state,plan,link,0,false)) return;
                reached.Add(p);
                fronts.Enqueue((link,used));
            }

            for(int i=0;i<=2*radius;i++)
            {
                yield return false;
                Offer(new Point(plan.Target.X+AlternatingOffset(i),floor-1),null,1);
            }
            ScaffoldCell tip=null;
            int count=0;
            while (fronts.Count>0)
            {
                // Depleted paths still cost a takeoff / headroom probe.
                yield return false;
                var (link,used)=fronts.Dequeue();
                var p=link.StepCell;
                if (floor-p.Y>=rise)
                {
                    tip=link;
                    count=used;
                    break;
                }
                // Ascending and level links can be retired in reverse
                // height / placement order without cutting a way home.
                var up=new Point(p.X,p.Y-1);
                if (used<available)
                    for(int i=0;i<3;i++)
                    {
                        yield return false;
                        Offer(i==0 ? up : new Point(p.X+(i==1 ? -1 : 1),p.Y),link,used+1);
                    }
                if (!reached.Contains(up) && BetterLaunch(actor,state,plan,link,tip))
                {
                    tip=link;
                    count=used;
                }
            }
            if (tip==null) yield break;
            var cells=new ScaffoldCell[count];
            bool supportsCrossing=false;
            for(int i=count-1;i>=0;i--)
            {
                yield return false;
                // The whole approach below a crossing belongs to
                // its retreat. Keep it out of the independent
                // column index until the worker walks back.
                supportsCrossing|=tip.Bridge;
                tip.Bridge=supportsCrossing;
                cells[i]=tip;
                tip=tip.Previous;
            }
            AdoptScaffold(plan,cells,solid ? Math.Min(primary,count) : 0,0);
            yield return true;
        }
    }
}
