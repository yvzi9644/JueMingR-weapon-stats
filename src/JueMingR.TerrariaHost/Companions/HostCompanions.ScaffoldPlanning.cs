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
        private static readonly int[] ScaffoldTypes={ ItemID.WoodPlatform,ItemID.Rope,ItemID.DirtBlock,ItemID.StoneBlock };

        private sealed partial class ConstructionOrder
        {
            internal uint? ScaffoldStockAt;
            internal (int Platform,int Rope,int Dirt,int Stone) AvailableSteps;
        }

        // Failure memory samples usable inventory once per active order
        // and update. This hint never authorizes a debit. Each real hand
        // still checks current slots, formal demand and the return reserve.
        private static (int Platform,int Rope,int Dirt,int Stone) ScaffoldStock(Actor actor)
        {
            var order=OrderOf(actor);
            var host=CompanionHooks.ConstructionHost;
            if (order==null || host==null) return default;
            if (order.ScaffoldStockAt==Main.GameUpdateCount) return order.AvailableSteps;
            var body=actor.Body;
            var stock=(Platform:0,Rope:0,Dirt:0,Stone:0);
            for (int i=0;i<CompanionBehavior.MainInventorySlots;i++)
            {
                var item=body.inventory[i];
                if (StepPriority(item)==0 ||
                    !host.SupplyAdmitted(actor,body.inventory,0,i,ownsSelected:body.selectedItem==i)) continue;
                switch(item.type)
                {
                    case ItemID.WoodPlatform: stock.Platform+=item.stack; break;
                    case ItemID.Rope: stock.Rope+=item.stack; break;
                    case ItemID.DirtBlock: stock.Dirt+=item.stack; break;
                    case ItemID.StoneBlock: stock.Stone+=item.stack; break;
                }
            }
            order.ScaffoldStockAt=Main.GameUpdateCount;
            return order.AvailableSteps=stock;
        }

        private static bool AddedScaffoldStock((int Platform,int Rope,int Dirt,int Stone) before,
            (int Platform,int Rope,int Dirt,int Stone) after) =>
            after.Platform>before.Platform || after.Rope>before.Rope || after.Dirt>before.Dirt || after.Stone>before.Stone;

        // Dirt and stone share a solid stepping surface. Reserve the
        // projection's demand per item before combining the free units.
        // A platform or rope cannot be substituted for a solid in flight.
        private (int Slot,int Count) ScaffoldSupply(Actor actor,ScaffoldPlan plan,int type)
        {
            var body=actor.Body;
            long spare=-plan.Demand[Array.IndexOf(ScaffoldTypes,type)];
            int slot=-1;
            for (int i=0;i<CompanionBehavior.MainInventorySlots;i++)
            {
                var item=body.inventory[i];
                if (item?.type!=type || StepPriority(item)==0 ||
                    !SupplyAdmitted(actor,body.inventory,0,i,ownsSelected:body.selectedItem==i)) continue;
                if (slot<0) slot=i;
                spare+=item.stack;
            }
            return (slot,(int)Math.Max(0,spare));
        }

        // The dirt entry represents the solid family for budgeting.
        // Its reserve may use either solid, but each planned hand keeps
        // the actual item type and cannot spend another hand's units.
        private int AvailableSteps(Actor actor,ScaffoldPlan plan,int type)
        {
            int count=ScaffoldSupply(actor,plan,type).Count;
            if (type==ItemID.DirtBlock) count+=ScaffoldSupply(actor,plan,ItemID.StoneBlock).Count;
            if (!plan.Returning && type==plan.RecoveryType) count-=plan.RecoveryStock;
            return count;
        }

        private int ScaffoldSlot(Actor actor,ScaffoldPlan plan,ScaffoldCell cell)
        {
            int type=cell.Type;
            int left=plan.Cells.Length-plan.Index;
            bool solid=type==ItemID.DirtBlock || type==ItemID.StoneBlock;
            int kind=solid ? ItemID.DirtBlock : type;
            int reserve=!plan.Returning && plan.RecoveryType==kind ? plan.RecoveryStock : 0;
            var stock=ScaffoldSupply(actor,plan,type);
            if (!solid) return stock.Count>=left+reserve ? stock.Slot : -1;
            int soil=Math.Max(0,plan.DirtEnd-plan.Index);
            int required=type==ItemID.DirtBlock ? soil : left-soil;
            if (required<=0 || stock.Count<required) return -1;
            if (required==left && stock.Count>=left+reserve) return stock.Slot;
            int other=ScaffoldSupply(actor,plan,type==ItemID.DirtBlock ? ItemID.StoneBlock : ItemID.DirtBlock).Count;
            return other>=left-required && stock.Count+other>=left+reserve ? stock.Slot : -1;
        }

        private bool HasScaffoldStock(Actor actor,ScaffoldPlan plan)
        {
            foreach (int type in ScaffoldTypes)
                if (type!=ItemID.StoneBlock && AvailableSteps(actor,plan,type)>0) return true;
            return false;
        }

        private int RecoveryPick(Actor actor)
        {
            int best=-1;
            var body=actor.Body;
            for (int i=0;i<CompanionBehavior.MainInventorySlots;i++)
            {
                var item=body.inventory[i];
                if (item==null || item.IsAir || item.pick<=0 || item.consumable || item.channel || item.shoot>0 ||
                    !SupplyAdmitted(actor,body.inventory,0,i,ownsSelected:i==body.selectedItem)) continue;
                if (best<0 || item.tileBoost>body.inventory[best].tileBoost ||
                    item.tileBoost==body.inventory[best].tileBoost && item.useTime<body.inventory[best].useTime) best=i;
            }
            return best;
        }

        // Borrow the ordinary page reader, never the human's inventory or UI totals.
        private bool SurveyScaffold(TaskExecution step,BlueprintWork state,ScaffoldPlan plan)
        {
            var survey=plan.Survey;
            if (survey!=null)
            {
                if (survey.Cells==null)
                {
                    var result=ReadBlueprintPage(survey);
                    // Match the normal work page timeout. A real read
                    // buys a fresh wait for the next page, regardless
                    // of the projection size or time spent counting it.
                    if (result!=null)
                    {
                        if (!plan.WaitingForPage.HasValue) plan.WaitingForPage=Main.GameUpdateCount;
                        return result.State=="waiting" && Main.GameUpdateCount-plan.WaitingForPage.Value<600;
                    }
                    plan.WaitingForPage=null;
                }
                for (int n=0;n<64 && survey.Index<survey.Cells.Length;n++)
                {
                    var cell=survey.Cells[survey.Index++];
                    if (!plan.Reserve.Count(state.Order.Site,cell,survey.Objects,ScaffoldTypes,plan.Demand)) return false;
                }
                if (survey.Index<survey.Cells.Length) return true;
                survey.Cells=null;
                survey.Index=0;
                if ((survey.PageX+=64)>=state.View.Width) { survey.PageX=0; survey.PageY+=64; }
                if (survey.PageY<state.View.Height) return true;
                plan.Survey=null;
            }
            if (plan.Search==null)
            {
                if (Math.Abs(step.Actor.Body.velocity.X)>.01f) return Main.GameUpdateCount-plan.Started<90;
                plan.Search=ScaffoldOptions(step.Actor,state,plan).GetEnumerator();
            }
            // A yielded candidate is work, never a new settlement. Resume
            // exactly here on the next grant, including long open shafts.
            for(int i=0;i<16 && state.Order.Inspect();i++)
            {
                if (!plan.Search.MoveNext()) return false;
                if (plan.State==ScaffoldPhase.Place)
                {
                    plan.Search.Dispose();
                    plan.Search=null;
                    break;
                }
            }
            return true;
        }

        // Price an intermediate takeoff using the same observed gear as
        // ordinary access. It authorizes no input. At the actual landing
        // the regular work approach must prove the climb or ask again.
        private static int ScaffoldHandoff(Actor actor,ScaffoldPlan plan,int rise)
        {
            if (plan.Exit || plan.Returning || rise<=1) return 0;
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            int jump=(int)(CompanionRouteGrid.JumpRise(motion)/16);
            int savings=plan.Operation=="mine" && motion.HookRange>0 ?
                (int)(motion.HookRange/16)-plan.ReachY-1 : 0;
            if (motion.WingAbilities || motion.ExtraJumps>0 || motion.RocketAvailable ||
                motion.MountChoices?.Length>0)
            {
                // Air-work offers use the nearest edge of the hand window.
                // Leave room to brake before the first tool swing.
                int lo=jump,hi=Math.Min(rise,32);
                while(lo<hi)
                {
                    int mid=(lo+hi+1)/2;
                    if (CompanionMotionProbe.TransitLift(body,actor.Mobility,mid*16) ||
                        CompanionMotionProbe.TransitMount(body,motion,mid*16).Valid) lo=mid;
                    else hi=mid-1;
                }
                if (lo>jump) savings=Math.Max(savings,lo-3);
            }
            return savings>0 && savings<rise ? savings : 0;
        }

        // Price the last jump from a proposed deck against the same
        // leading pixel TryAirWork can offer. A shorter lift must not
        // silently borrow the full jump on top of another gear offer.
        private static bool ScaffoldJump(Actor actor,ScaffoldPlan plan,float deck,out float receiver)
        {
            var body=actor.Body;
            var motion=actor.Mobility.Observed;
            receiver=0;
            if (plan.Exit || plan.Returning || plan.Formal==null || plan.Budget!=int.MaxValue ||
                !motion.Ready || motion.Controlled || motion.Wet || motion.Pulley ||
                motion.GrappleAttached || motion.GrappleInFlight || motion.Gravity<=0 ||
                actor.Mobility.AwaitingEquipmentObservation) return false;
            int reach=plan.ReachY-(body.height+15)/16;
            receiver=CanWorkAtEdge(plan.Formal) ?
                ConstructionHandEdge(body,plan.Target.Y,reach) :
                (plan.Target.Y+Math.Max(1,plan.ReachY-2))*16;
            // Height changes gravity. Use the navigator's takeoff model
            // with a copy of the observed abilities, never the live actor.
            motion.Gravity*=CompanionMotionForecast.Altitude(deck-body.height)/
                CompanionMotionForecast.Altitude(body.position.Y);
            return deck>receiver && deck-receiver<=CompanionRouteGrid.JumpRise(motion);
        }

        // Survey from the receiving work face, not from a radius around the
        // worker. A route to the launch point is still an ordinary journey.
        private IEnumerable<bool> ScaffoldOptions(Actor actor,BlueprintWork state,ScaffoldPlan plan)
        {
            var body=actor.Body;
            int pick=RecoveryPick(actor);
            if (pick<0 || !CompanionNativeContact.ObservedSupport(body) || body.gravDir!=1 || body.mount.Active ||
                body.velocity!=Vector2.Zero || (int)body.Bottom.Y%16!=0) yield break;
            var origin=body.Bottom;
            // The parallel lift was budgeted from the original bank. A
            // higher contact can be a single occupied step. Survey the
            // reserved floor and let normal travel prove the approach.
            if (plan.Returning && plan.RecoveryStock>0 && plan.Debt!=null && plan.Debt.Ground.Y>origin.Y)
                origin.Y=plan.Debt.Ground.Y;
            int floor=(int)origin.Y/16,column=(int)origin.X/16;
            int rise=floor-plan.Target.Y-plan.ReachY;
            if (rise<1) yield break;
            int transfer=ScaffoldHandoff(actor,plan,rise);
            rise-=transfer;
            var tool=body.inventory[pick];
            ActorTileReach(body).GetRanges(out int rx,out int ry);
            int radius=Math.Max(1,plan.ReachX-1);
            int recoveryReach=ry+tool.tileBoost+(body.height+15)/16;
            int solidStock=AvailableSteps(actor,plan,ItemID.DirtBlock);
            int recover=Math.Min(rise,solidStock)-recoveryReach;
            // A solid pillar cannot be climbed from the lower work face.
            // Reserve a parallel return before commissioning it. Count no
            // future pickups. Several pillars can share the same approach.
            var red=state.Order.Site.Red;
            bool lower=false;
            if (recover>0 && !plan.Returning && !plan.Exit && red!=null &&
                (solidStock>=rise || ScaffoldJump(actor,plan,(floor-solidStock)*16,out _)))
                for (int y=floor-1;y>=floor-recover && !lower;y--)
                {
                    yield return false;
                    for (int i=-1;i<=1 && !lower;i++)
                    {
                        int x=plan.Target.X+i;
                        if (red.Contains(x,y) && plan.Read(x,y))
                            lower=Main.tile[x,y].nactive() && !plan.Seen.ContainsKey(new Point(x,y));
                    }
                }
            var cells=new List<ScaffoldCell>();
            bool platformBlocked=false,solidBlocked=false;
            (ScaffoldCell[] Cells,int Dirt,int Side) launchable=default;
            // Sparse steps can use a real face. In open air the last
            // confirmed link itself supplies the next attachment.
            for(int mode=0;mode<3;mode++)
            foreach (int type in ScaffoldTypes)
            {
                if (type==ItemID.StoneBlock) continue;
                bool tower=mode!=0,rope=type==ItemID.Rope;
                bool solid=type==ItemID.DirtBlock;
                // Keep full straight offers first, then a proven launch
                // from a truncated one before paying for a detour.
                if (mode==2 && launchable.Cells!=null)
                {
                    AdoptScaffold(plan,launchable.Cells,launchable.Dirt,launchable.Side);
                    yield return true;
                    yield break;
                }
                if (mode==2 && (rope || !(solid ? solidBlocked : platformBlocked))) continue;
                int spacing=tower || rope ? 1 : 4;
                int full=rope ? rise+(tower ? 3 : 2) : (rise+spacing-1)/spacing;
                if (full<=0 || plan.Exit && (!tower || rope)) continue;
                var primary=ScaffoldSupply(actor,plan,type);
                var extra=solid ? ScaffoldSupply(actor,plan,ItemID.StoneBlock) : default;
                int available=primary.Count+extra.Count;
                if (!plan.Returning && type==plan.RecoveryType) available-=plan.RecoveryStock;
                if (available<=0) continue;
                int Cost(int slot,int hits)
                {
                    if (slot<0) return 0;
                    var item=body.inventory[slot];
                    int reach=Math.Min(ry+tool.tileBoost,ry+item.tileBoost+body.blockRange)+(body.height+15)/16;
                    if (reach<(rope ? 6 : spacing)) return 0;
                    return item.useAnimation+Math.Max(1,(int)(hits*tool.useTime*body.pickSpeed))+(rope ? 10 : 54);
                }
                int firstPrice=Cost(primary.Slot,1);
                int stonePrice=solid ? Cost(extra.Slot,(100+tool.pick-1)/tool.pick) : 0;
                int firstCount=firstPrice>0 ? primary.Count : 0;
                available=Math.Min(available,firstCount+(stonePrice>0 ? extra.Count : 0));
                // Price the two lifts together. Each lower launch also
                // shortens the climb back to the last unpaid support.
                // Stop as soon as the actual hand is beyond a normal jump.
                bool parallelReturn=tower && solid && lower;
                int count=Math.Min(available,full);
                float receiver=0;
                while (count>0)
                {
                    if (count<full && (!tower || rope ||
                        !ScaffoldJump(actor,plan,(floor-count)*16,out receiver)))
                    {
                        count=0;
                        break;
                    }
                    if (!parallelReturn || ReserveRecovery(actor,plan,type,count,count-recoveryReach,false)) break;
                    yield return false;
                    count--;
                }
                if (count<=0 || (long)Math.Min(firstCount,count)*firstPrice+
                    (long)Math.Max(0,count-firstCount)*stonePrice>=plan.Budget) continue;
                bool jumping=count<full;
                int preferred=jumping || transfer>0 ? plan.Target.X : Math.Max(plan.Target.X-radius,Math.Min(column,plan.Target.X+radius));
                if (mode==2)
                {
                    foreach (bool found in ConnectingSteps(actor,state,plan,floor,rise,radius,type,firstCount,available))
                    {
                        yield return found;
                        if (found) yield break;
                    }
                    continue;
                }
                int sideToTarget=Math.Sign(plan.Target.X-column);
                // Leave one body width on the approach side for a jumper
                // to descend onto the lower work face after the swing.
                if (jumping && parallelReturn)
                    preferred-=Math.Min(radius,(body.width+15)/16)*sideToTarget;
                // Leave room for a rider's wider head and the ceiling
                // at the work face. The navigator still tests mount fit.
                else if (transfer>0 && actor.Mobility.Observed.MountChoices?.Length>0 &&
                    !actor.Mobility.Observed.WingAbilities && actor.Mobility.Observed.HookRange<=0)
                    preferred+=Math.Min(2,radius)*(sideToTarget==0 ? 1 : -sideToTarget);
                for(int d=0;d<=radius*4;d++)
                {
                    int x=preferred+AlternatingOffset(d)*(sideToTarget==0 ? 1 : sideToTarget);
                    if(Math.Abs(x-plan.Target.X)>radius || plan.Returning && Math.Abs(x-plan.Target.X)<2) continue;
                    yield return false;
                    int low=floor-(tower ? 1 : 4);
                    if (!state.Owner.ScaffoldSiteAllowed(state.Order.Site,x,low,false) ||
                        !plan.Read(x,low) || Main.tile[x,low].active()) continue;
                    // The native body is wider than a tile. A centered
                    // jump occupies three columns. A lean toward either
                    // shoulder can fit a real two-column shaft.
                    for(int stance=0;stance<(tower && !rope ? 3 : 2);stance++)
                    {
                        int side=stance==0 ? -1 : 1;
                        int lean=tower && !rope && stance>0 ? (stance==1 ? -6 : 6) : 0;
                        int offset=tower || !solid ? 0 : side*3;
                        if (!tower && (!plan.Read(x-side,low) || !ScaffoldAnchor(Main.tile[x-side,low]))) continue;
                        int launchX=x;
                        if (tower && (!plan.Read(x,floor) || !ScaffoldFloor(plan,x,floor) &&
                            (solid || !Main.tile[x,floor].nactive() || Main.tile[x,floor].type!=TileID.Grass && Main.tile[x,floor].type!=TileID.JungleGrass)))
                        {
                            // Trace the missing floor back to the actual bank.
                            // The first raised support must itself be inside
                            // the site. Every extension attaches sideways.
                            if (rope || lean!=0 || column==x || plan.Returning || plan.Exit) continue;
                            int towardWorker=Math.Sign(column-x);
                            while (launchX!=column && count+Math.Abs(launchX-x)<available)
                            {
                                launchX+=towardWorker;
                                yield return false;
                                if (!state.Owner.ScaffoldSiteAllowed(state.Order.Site,launchX,low,false) ||
                                    !plan.Read(launchX,floor)) break;
                                if (ScaffoldFloor(plan,launchX,floor)) break;
                            }
                            if (!plan.Read(launchX,floor) || !ScaffoldFloor(plan,launchX,floor)) continue;
                        }
                        int crossing=Math.Abs(x-launchX);
                        if (count+crossing>available) continue;
                        int split=Math.Min(firstCount,count+crossing);
                        long price=(long)split*firstPrice+(long)(count+crossing-split)*stonePrice;
                        int end=x+((count-1)&1)*offset;
                        if (Math.Abs(end-plan.Target.X)>plan.ReachX || Math.Abs(offset)>rx+tool.tileBoost) continue;
                        var launch=tower ? new Vector2((launchX+.5f+(rope ? 2*side : 0))*16+lean,origin.Y) :
                            Math.Abs(column-x)<=rx ? origin : new Vector2((x+.5f+side)*16,origin.Y);
                        if (price+10*Math.Abs((int)(launch.X-origin.X)/16)>=plan.Budget ||
                            !CompanionNativeContact.Supported(body,CompanionNativeContact.TopLeft(body,launch)) ||
                            CompanionZoneMotion.AtFeet(body,launch)) continue;
                        cells.Clear();
                        for(int i=0;i<count+crossing;i++)
                        {
                            yield return false;
                            var p=i<crossing ?
                                new Point(launchX+i*Math.Sign(x-launchX),low) :
                                new Point(x+(i&1)*offset,low-(i-crossing)*spacing);
                            int toward=(i&1)==0 || offset==0 ? side : -side;
                            if (!tower && (!rope || i==0) &&
                                (!plan.Read(p.X-toward,p.Y) || !ScaffoldAnchor(Main.tile[p.X-toward,p.Y]))) break;
                            var cell=new ScaffoldCell { Ground=launch,Previous=i==0 ? null : cells[i-1],StepCell=p,
                                Type=i<split ? type : ItemID.StoneBlock,Tower=tower,Auxiliary=plan.Returning,Bridge=i<=crossing && crossing>0,
                                Approach=i==0 ? launch : cells[i-1].Stand,
                                Stand=new Vector2(p.X*16+8+(tower ? lean : toward*5),(p.Y+(rope ? 3 : 0))*16) };
                            if (!CanPlanStep(body,state,plan,cell,toward,offset!=0)) break;
                            cells.Add(cell);
                        }
                        if (cells.Count!=count+crossing)
                        {
                            // A truncated column is a possible departure
                            // for a side step. Try the cheaper straight
                            // alternatives before searching for a turn.
                            if (tower && !rope && !lower && cells.Count>0 && !plan.Exit && !plan.Returning &&
                                plan.Budget==int.MaxValue && plan.Open.Count==0)
                            {
                                var last=cells[cells.Count-1];
                                var prior=launchable.Cells;
                                if (BetterLaunch(actor,state,plan,last,prior?[prior.Length-1]))
                                    launchable=(cells.ToArray(),solid ? Math.Min(split,cells.Count) : 0,side);
                                if (solid) solidBlocked=true;
                                else platformBlocked=true;
                            }
                            continue;
                        }
                        if (jumping)
                        {
                            var deck=cells[cells.Count-1].Stand;
                            if (!CanLaunchFrom(actor,state,plan,deck,receiver)) continue;
                        }
                        if (parallelReturn)
                        {
                            bool parallel=false;
                            int returnHeight=count-recoveryReach;
                            for(int i=3;i<=2*(rx+tool.tileBoost-1) && !parallel;i++)
                            {
                                yield return false;
                                int neighbour=x+AlternatingOffset(i);
                                parallel=plan.Read(neighbour,floor) && ScaffoldFloor(plan,neighbour,floor);
                                // A sparse selection can exclude one link
                                // between two legal endpoints. Reject it
                                // before spending on the first pillar.
                                for(int y=low;parallel && y>=floor-returnHeight;y--)
                                {
                                    yield return false;
                                    parallel=plan.Read(neighbour,y) &&
                                        state.Owner.ScaffoldSiteAllowed(state.Order.Site,neighbour,y,false);
                                }
                            }
                            if (!parallel || !ReserveRecovery(actor,plan,type,count+crossing,returnHeight,true)) continue;
                        }
                        AdoptScaffold(plan,cells.ToArray(),solid ? split : 0,side);
                        yield return true;
                        yield break;
                    }
                }
            }
        }

        private bool CanPlanStep(Player body,BlueprintWork state,ScaffoldPlan plan,ScaffoldCell cell,int side,bool alternate)
        {
            var p=cell.StepCell;
            if (!plan.Read(p.X,p.Y)) return false;
            cell.Backdrop=Main.tile[p.X,p.Y].wall;
            return ScaffoldSpace(state,plan,cell,false) && ScaffoldClearance(body,plan,cell,side,alternate) &&
                LaunchSpace(body,p,cell.Tower);
        }

        private static void AdoptScaffold(ScaffoldPlan plan,ScaffoldCell[] cells,int dirtEnd,int side)
        {
            plan.DirtEnd=dirtEnd;
            plan.Cells=cells;
            plan.Base=cells[0].Ground;
            plan.LaneSide=side;
            plan.Index=0;
            plan.State=ScaffoldPhase.Place;
            plan.Started=Main.GameUpdateCount;
        }

        private bool ReserveRecovery(Actor actor,ScaffoldPlan plan,int type,int spend,int height,bool commit)
        {
            if (plan.RecoveryStock>=height+(plan.RecoveryType==ItemID.Rope ? 3 : 0)) return true;
            foreach (int candidate in ScaffoldTypes)
            {
                if (candidate==ItemID.StoneBlock) continue;
                int units=height+(candidate==ItemID.Rope ? 3 : 0);
                int extra=units-(candidate==plan.RecoveryType ? plan.RecoveryStock : 0);
                if (AvailableSteps(actor,plan,candidate)<extra+(type==candidate ? spend : 0)) continue;
                if (commit)
                {
                    plan.RecoveryType=candidate;
                    plan.RecoveryStock=units;
                }
                return true;
            }
            return false;
        }

        // The worker can vacate a proposed cell by jumping. A coincident
        // owner after automatic recall is not a movable part of that plan.
        private static bool LaunchSpace(Player body,Point p,bool tower)
        {
            if (Collision.EmptyTile(p.X,p.Y)) return true;
            var area=new Rectangle(p.X*16,p.Y*16,16,16);
            if (!tower || !body.Hitbox.Intersects(area)) return false;
            foreach(var other in Main.player)
                if (other!=null && other!=body && other.active && !other.dead && other.Hitbox.Intersects(area))
                    return false;
            return true;
        }

        // Recheck only this jump and the headroom needed to receive it.
        // The previous platform is real support, not empty swept space.
        private bool ScaffoldClearance(Player body,ScaffoldPlan plan,ScaffoldCell cell,int side,bool alternate)
        {
            int x=cell.StepCell.X,y=cell.StepCell.Y;
            if (cell.Tower)
            {
                int left=(int)(cell.Stand.X-body.width*.5f)/16;
                int right=(int)(cell.Stand.X+body.width*.5f-1)/16;
                for(int i=left;i<=right;i++)
                for(int j=y-4;j<=(cell.Bridge && cell.Approach.Y==y*16 ? y-1 : y);j++)
                    if (!plan.Read(i,j) || CompanionZones.Current.Has(i,j,ZoneKind.Move) ||
                        Main.tile[i,j].liquid!=0 || Main.tile[i,j].nactive() && Main.tileSolid[Main.tile[i,j].type] &&
                        !Main.tileSolidTop[Main.tile[i,j].type]) return false;
                return true;
            }
            for(int j=y-3;j<=y+(cell.Type==ItemID.Rope ? 0 : 3);j++)
            for(int i=0;i<(alternate ? 4 : 3);i++)
            {
                int cx=x+side*i;
                if (!plan.Read(cx,j) || CompanionZones.Current.Has(cx,j,ZoneKind.Move)) return false;
                var tile=Main.tile[cx,j];
                if (tile.liquid!=0 || tile.active() &&
                    (!plan.Seen.TryGetValue(new Point(cx,j),out var prior) || !SameTemporaryStep(prior))) return false;
            }
            return true;
        }

        private bool ScaffoldPassage(Player body,ScaffoldPlan plan)
        {
            var cell=plan.Current;
            int side=plan.LaneSide;
            bool alternate=!cell.Tower && cell.Type!=ItemID.WoodPlatform && cell.Type!=ItemID.Rope;
            if (alternate && (plan.Index&1)!=0) side=-side;
            if (CompanionZoneMotion.AtFeet(body,cell.Approach) ||
                !ScaffoldClearance(body,plan,cell,side,alternate)) return false;
            // Several rope links may be placed in hand range before the
            // next grip. Recheck that short passage before paying for it.
            if (cell.Type==ItemID.Rope)
                for(int i=plan.Index+1;i<Math.Min(plan.Cells.Length,plan.Index+5);i++)
                    if (!ScaffoldClearance(body,plan,plan.Cells[i],side,false)) return false;
            return true;
        }

        private bool ScaffoldFloor(ScaffoldPlan plan,int x,int y) =>
            ScaffoldAnchor(Main.tile[x,y]) ||
            plan.Seen.TryGetValue(new Point(x,y),out var support) && SameTemporaryStep(support) && support.Type!=ItemID.Rope;

        private static bool ScaffoldAnchor(Tile t) => t.nactive() && !t.halfBrick() && t.slope()==0 &&
            (t.type==TileID.Dirt || t.type==TileID.Stone || t.type==TileID.SnowBlock ||
             t.type==TileID.ClayBlock || t.type==TileID.Mud || t.type==TileID.WoodBlock ||
             t.type==TileID.IceBlock || t.type==TileID.GrayBrick || t.type==TileID.LivingWood || t.type==TileID.LivingMahogany ||
             t.type==TileID.LivingMahoganyLeaves || t.type==TileID.LeafBlock || TileID.Sets.Ore[t.type]);

        // Native framing may flatten slopes, turn enclosed grass into dirt,
        // drop furniture or start sand falling. Revalidate the same small
        // envelope on placement AND every hit, including an inherited swing.
        private bool ScaffoldSpace(BlueprintWork state,ScaffoldPlan plan,ScaffoldCell cell,bool returning)
        {
            var point=cell.StepCell;
            bool rope=cell.Type==ItemID.Rope;
            int x=point.X,y=point.Y;
            var zones=CompanionZones.Current;
            if (!zones.Ready || zones.ForbidBuild || !WorldGen.InWorld(x,y,5) ||
                !state.Owner.ScaffoldSiteAllowed(state.Order.Site,x,y,returning,plan.Removing) ||
                zones.Has(x,y,ZoneKind.Build|ZoneKind.Move) || rope && zones.Has(x,y,ZoneKind.Interact)) return false;
            foreach (var other in actors.Values)
            {
                var order=OrderOf(other);
                if (order==null || order==state.Order) continue;
                var site=order.Site;
                if (site.Blue!=null && x>=site.X-4 && x<site.X+site.View.Width+4 &&
                    y>=site.Y && y<site.Y+site.View.Height) return false;
            }
            for (int i=x-1;i<=x+1;i++)
            for (int j=y-1;j<=y+1;j++)
            {
                if (!plan.Read(i,j) || state.Owner.ScaffoldPending(i,j,plan.Removing)) return false;
                var t=Main.tile[i,j];
                if (t.liquid!=0 || t.checkingLiquid() || t.actuator() || t.inActive() ||
                    t.wire() || t.wire2() || t.wire3() || t.wire4() || t.halfBrick() || t.slope()!=0) return false;
                if (i==x && j==y)
                {
                    if (!returning && plan.Seen.TryGetValue(point,out var reserved) && reserved!=plan.Current || t.active()!=returning ||
                        t.wall!=cell.Backdrop || t.wall!=0 && state.Order.Site.Red==null || t.color()!=0 || t.wallColor()!=0 ||
                        t.fullbrightBlock() || t.invisibleBlock() || t.fullbrightWall() || t.invisibleWall()) return false;
                }
                else if (t.active() && !ScaffoldAnchor(t))
                {
                    // Platforms and rope do not seal the free face of
                    // grass. Never box it in with a full solid block.
                    if ((rope || cell.Type==ItemID.WoodPlatform) &&
                        (t.type==TileID.Grass || t.type==TileID.JungleGrass)) continue;
                    if (!plan.Seen.TryGetValue(new Point(i,j),out var prior) || !SameTemporaryStep(prior)) return false;
                }
            }
            return true;
        }
    }
}
