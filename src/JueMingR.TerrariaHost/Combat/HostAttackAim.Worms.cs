using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class HostAttackAim
    {
        // Scratch is per role, never per segment. A cursor offers the next
        // untested part a turn. Neither a cursor nor a past hit is a permit.
        private PreviewPlan wormNearest,wormAlternative,wormProbe,displayRank;
        private int displayCursor;
        private NpcIdentity displayHint;
        private NpcIdentity wormHead,wormFirst,wormHit;
        private int wormVersion,wormCursor;
        private Item wormWeapon;
        private NpcIdentity wormHint;
        private long wormTick=-1;
        private bool stripHorizontal,hasStrip;
        private float stripFrom,stripTo,stripLow,stripHigh;
        private bool wormBefore;
        private ObservationOptions wormOptions;
#if DEBUG
        internal int WormLastRank {get;private set;}
        internal int WormProbes {get;private set;}
        internal int DisplayProbes {get;private set;}
#endif
        private void ClearWormSelection()
        {
            wormNearest?.Clear();wormAlternative?.Clear();wormProbe?.Clear();displayRank?.Clear();displayCursor=0;displayHint=default(NpcIdentity);
            wormWeapon=null;wormHead=wormFirst=wormHit=wormHint=default(NpcIdentity);wormOptions=null;wormTick=-1;wormCursor=0;
        }
        private bool WormReceiverCurrent()
        {
            var selection=observation.Selection;
            if(!selection.Target.Equals(wormHit) || !selection.ClearLine || !selection.Locked && observation.Options.ClearLine)return true;
            // The completed-world marker grants no capability to a new hand.
            // Native entry has already re-ranked at BeforeNpc. Check live
            // links, weapon and both paths again before the actual cursor read.
            return wormBefore && wormTick==Main.GameUpdateCount && wormOptions==observation.Options &&
                CombatSelection.Valid(wormFirst,observation.Session) && selection.Worms.StillLinked(wormHead) &&
                CombatSelection.Receives(Main.npc[wormFirst.Slot],wormOptions.Dummy) &&
                wormNearest.PlayerMotion.SameSample(NpcPredictionSource.ReadPlayer(combat.Player)) && wormNearest.EnvironmentState.Current &&
                ReceiverUnmoved(wormNearest) && ReceiverUnmoved(wormAlternative) &&
                wormNearest.WeaponCurrent(combat.Player) && (wormNearest.Ammo==null || wormNearest.Ammo.MembersMatch(combat.Player,combat.Player.HeldItem)) &&
                wormNearest.Terrain.Unchanged && wormAlternative.Terrain.Unchanged;
        }
        private static bool ReceiverUnmoved(PreviewPlan plan)
        {
            var n=Main.npc[plan.Timeline.Identity.Slot];
            var body=plan.Timeline[0].Bounds;
            return body.X==n.position.X && body.Y==n.position.Y && body.Width==n.width && body.Height==n.height &&
                plan.ReceiverOffset==n.netOffset && plan.ReceiverVelocity==n.velocity;
        }
        private void RestoreWormSelection(long tick)
        {
            if(!wormBefore || wormTick!=tick || wormOptions!=observation.Options || wormHit.Token==null ||
                !wormNearest.WeaponCurrent(combat.Player))return;
            var selection=observation.Selection;
            if(!selection.Target.Equals(wormFirst) || !CombatSelection.Valid(wormHead,observation.Session))return;
            var head=Main.npc[wormHead.Slot];
            if(selection.Worms.Version(head)!=wormVersion)return;
            for(int i=1;i<selection.CandidateCount;i++)
            {
                var n=selection.Candidate(i);
                if(wormHit.Equals(CombatSelection.Identity(n,observation.Session)) && selection.Worms.Head(n)==head)
                {selection.Choose(n,observation.Session,true);return;}
            }
        }
        private void ResolveWormSelection(long tick,bool before,HostAttackPhase phase)
        {
            var selection=observation.Selection;
            if(!before && wormBefore && wormTick==tick && selection.Target.Equals(wormHit))return;
            var first=selection.Candidate(0);
            if(WormChains.Family(first.type)==0)return;
            var head=selection.Worms.Head(first);
            if(head==null)return;
            int limit=selection.CandidateCount,firstOther=1;
            while(firstOther<limit && selection.Worms.Head(selection.Candidate(firstOther))!=head)firstOther++;
            if(firstOther==limit)return;
            var item=combat.Player.HeldItem;
            bool pureHand=HostSwingAttack.Handles(item) && item.shoot<=0 && !HasOwnMeleeHitFamily(item) && item.type!=121;
            if(!pureHand && (!HostAttackWindow.Ordinary(item) || HostSkyAttack.Handles(item.type) || HostNativeArrowBirthAttack.Weapon(item.type) ||
                HostDirectionalControl.Weapon(combat.Player,item) || HostSwingAttack.Mixed(item) || !SupportedShot(AttackAmmoSnapshot.Capture(combat.Player,item))))return;
            var id=CombatSelection.Identity(first,observation.Session);
            int version=selection.Worms.Version(head);
            var hint=wormHint;
            if(!id.Equals(wormFirst) || wormVersion!=version || wormOptions!=observation.Options ||
                !ReferenceEquals(wormWeapon,item))
            {wormCursor=firstOther;wormWeapon=item;hint=wormHint=default(NpcIdentity);}
            wormFirst=id;wormHit=default(NpcIdentity);wormHead=CombatSelection.Identity(head,observation.Session);
            wormOptions=observation.Options;wormVersion=version;wormBefore=before;wormTick=Main.GameUpdateCount;
            using(CombatPredictionWork.Limit(3))
            {
                if(!CombatPredictionWork.TryContinue())return;
                if(wormNearest==null)wormNearest=new PreviewPlan();
                if(wormAlternative==null)wormAlternative=new PreviewPlan();
                if(wormProbe==null)wormProbe=new PreviewPlan();
                // A miss in the generic 16-step candidate prefix cannot rule
                // out a late melee pose. Pay for exactly this held animation
                // (or its remaining poses) only during a same-chain query.
                int swingDepth=0;
                if(pureHand)
                {
                    var p=combat.Player;
                    int delay=HostAttackWindow.PreviewDelay(p,item);
                    if(delay<0)return;
                    int frames=p.itemAnimation>0?p.itemAnimation:HostMeleeAttack.AnimationDuration(p,item);
                    if(frames<=0 || frames>NpcPredictionCache.Horizon-delay)return;
                    swingDepth=delay+frames;
                }
                if(!RankPlan(first,tick,before,phase,wormNearest,swingDepth) || PlanPositive(wormNearest))return;
                hasStrip=false;
                if(pureHand?!wormNearest.SwingOutOfReach:!WallExcludesShot(wormNearest))return;
                // A past hit only reserves a fresh probe. Always revisit the
                // nearest competitor, then rotate the untested prefix ahead
                // of that opening. An earlier positive replaces the fallback.
                int best=limit,probes=0;
                if(wormCursor<firstOther || wormCursor>=limit)wormCursor=firstOther;
                int start=wormCursor,prior=-1;
                if(hint.Token!=null)
                    for(int i=firstOther;i<limit;i++)
                        if(CombatSelection.Identity(selection.Candidate(i),observation.Session).Equals(hint)){prior=i;break;}
                // Schedule the first exposed section before spending the
                // remainder on neighbours still behind the same wall. This
                // cheap hint neither grants a hit nor excludes moving parts.
                int exposed=-1;
                if(hasStrip)
                    for(int i=firstOther;i<limit;i++)
                    {
                        var part=selection.Candidate(i);
                        if(selection.Worms.Head(part)==head && !BehindStrip(part)){exposed=i;break;}
                    }
                bool nearestFirst=prior>=0 || (tick&1)==0;
                for(int step=-3;step<limit-firstOther && probes<8 && CombatPredictionWork.TryContinue();step++)
                {
                    int index=step==-3?exposed:step==-2?prior:step==-1?(nearestFirst?firstOther:-1):firstOther+(start-firstOther+step)%(limit-firstOther);
                    if(index<firstOther || index>=best || step>-3 && index==exposed || step>-2 && index==prior || step>=0 && nearestFirst && index==firstOther)continue;
                    if(step>=0)wormCursor=index+1;
                    var n=selection.Candidate(index);
                    if(selection.Worms.Head(n)!=head)continue;
                    probes++;
#if DEBUG
                    WormProbes++;WormLastRank=index;
#endif
                    if(!RankPlan(n,tick,before,phase,wormProbe,swingDepth) || !PlanPositive(wormProbe))continue;
                    best=index;
                    var swap=wormAlternative;wormAlternative=wormProbe;wormProbe=swap;
                    if(best==firstOther)break;
                }
                if(best==limit)return;
                var selected=selection.Candidate(best);
                wormHit=wormHint=CombatSelection.Identity(selected,observation.Session);
                selection.Choose(selected,observation.Session,true);
                if(before)
                {
                    SetActionDemand(Math.Max(ActionPreferred(wormHit),wormAlternative.Timeline.Count-1));
                    if(wormAlternative.MotionTerrain!=null)candidateHandPlan=wormAlternative;
                }
            }
        }

        internal NPC DisplayCandidate(long tick,bool[] excluded)
        {
            var selection=observation.Selection;
            if(selection.HasTarget && (excluded==null || !excluded[selection.Target.Slot]))return Main.npc[selection.Target.Slot];
            if(excluded==null)return null;
            int count=selection.DisplayCount,first=-1,last=-1,prior=-1;
            for(int i=0;i<count;i++)
            {
                var n=selection.DisplayCandidate(i);
                if(excluded[n.whoAmI])continue;
                if(first<0)first=i;
                last=i;
                if(displayHint.Token!=null && displayHint.Equals(CombatSelection.Identity(n,observation.Session)))prior=i;
            }
            if(first<0)return null;
            if(first==last || !OriginalAttackPredictionAllowed || !observation.Options.ClearLine ||
                !AttackObservationDemand || HostPlacementAttack.Handles(combat.Player.HeldItem))return selection.DisplayCandidate(first);
            if(displayRank==null)displayRank=new PreviewPlan();
            int best=count,start=displayCursor>=first && displayCursor<=last?displayCursor:first,probes=0;
            for(int step=-2;step<=last-first && probes<8 && CombatPredictionWork.TryContinue();step++)
            {
                int i=step==-2?first:step==-1?prior:first+(start-first+step)%(last-first+1);
                if(i<first || i>=best || step>=-1 && i==first || step>=0 && i==prior)continue;
                var n=selection.DisplayCandidate(i);
                if(excluded[n.whoAmI])continue;
                if(step>=0)displayCursor=i+1;
                probes++;
#if DEBUG
                DisplayProbes++;
#endif
                var current=candidatePlans[n.whoAmI*2];
                bool reuse=current!=null && current.PreparedTick==Main.GameUpdateCount && current.Phase==HostAttackPhase.CompletedWorld &&
                    current.Timeline!=null && current.Timeline.SampleTick==tick && current.Timeline.Identity.Equals(CombatSelection.Identity(n,observation.Session)) &&
                    current.WeaponCurrent(combat.Player) && current.Terrain.Unchanged;
                if(reuse?PlanPositive(current):RankPlan(n,tick,false,HostAttackPhase.CompletedWorld,displayRank) && PlanPositive(displayRank))
                {best=i;if(best==first)break;}
            }
            if(best==count)return selection.DisplayCandidate(first);
            displayHint=CombatSelection.Identity(selection.DisplayCandidate(best),observation.Session);
            return selection.DisplayCandidate(best);
        }
        // Do not call EvaluateCandidate for display-only ranking. Its ticket
        // accounting, hand donation and hint consumption belong to main aim.
        private bool RankPlan(NPC n,long tick,bool before,HostAttackPhase phase,PreviewPlan plan,int swingDepth=0)
        {
            var identity=CombatSelection.Identity(n,observation.Session);
            if(!observation.PredictionAvailableFor(identity))return false;
            var context=FaultContextFor(identity);
            if(plan.Faults.Blocks(context))return false;
            try
            {
                plan.Clear();
                int depth=swingDepth>0?swingDepth:CandidatePreferred(identity);
                var path=observation.Prediction.TryCandidate(identity,tick,before,depth);
                if(path==null || path.Count<2 || path.BudgetPaused || path.CaptureTick!=tick || !path.Identity.Equals(identity))return false;
                PreparePlan(plan,path,phase);
                if(before)
                {
                    plan.ReceiverOffset=n.netOffset;plan.ReceiverVelocity=n.velocity;
                    // Freeze the positive while its motion owner still has the
                    // matching cells. Actual hand reuse also checks the whole
                    // prefix, player, ammunition and native launch window.
                    if(PlanPositive(plan) && CandidateHandPrepared(plan))
                    {
                        plan.MotionSource=observation.Prediction.CandidateTerrainOwner(path);
                        plan.MotionTerrain=plan.MotionSource?.Terrain.FreezeCells();
                    }
                }
                return plan.Timeline==path && (plan.Prepared || plan.Controlled);
            }
            catch(CombatPredictionBudgetExceededException){plan.Clear();return false;}
            catch(Exception error){PropagateFatal(error);plan.Clear();plan.Faults.Record(context);return false;}
        }

        // A sampled Blocked ray is not enough. For a straight, tile-stopping
        // bullet, a full solid cross-section must separate every legal muzzle
        // from the entire predicted receiver swept box (including projectile
        // radius). Ricochets, steering, special births and unknowns opt out.
        private static bool SupportedShot(AttackAmmoSnapshot ammo)
        {
            if(ammo==null)return false;
            switch(ammo.Projectile)
            {
                case ProjectileID.Bullet:case ProjectileID.BulletHighVelocity:case ProjectileID.SilverBullet:
                case ProjectileID.CursedBullet:case ProjectileID.IchorBullet:case ProjectileID.VenomBullet:
                case ProjectileID.PartyBullet:case ProjectileID.GoldenBullet:case ProjectileID.JestersArrow:
                case ProjectileID.GreenLaser:case ProjectileID.FrostBeam:
                case ProjectileID.WoodenArrowFriendly:case ProjectileID.FireArrow:case ProjectileID.UnholyArrow:
                case ProjectileID.CursedArrow:case ProjectileID.IchorArrow:case ProjectileID.VenomArrow:return true;
                default:return false;
            }
        }
        private bool WallExcludesShot(PreviewPlan plan)
        {
            if(!plan.Balanced || plan.Ammo==null || plan.Solution.Reachability!=HostAttackReachability.Blocked ||
                !plan.Solution.HasPoint || plan.Timeline.Stop!=PredictionStop.None)return false;
            int type=plan.Ammo.Projectile;
            if(!SupportedShot(plan.Ammo))return false;
            Projectile shot;
            if(!ContentSamples.ProjectilesByType.TryGetValue(type,out shot) || !shot.tileCollide)return false;
            var box=plan.Timeline[0].ProjectileReceiveBounds;
            float left=box.X,right=box.X+box.Width,top=box.Y,bottom=box.Y+box.Height;
            for(int i=1;i<plan.Timeline.Count;i++)
            {
                box=plan.Timeline[i].ProjectileReceiveBounds;
                left=Math.Min(left,box.X);right=Math.Max(right,box.X+box.Width);
                top=Math.Min(top,box.Y);bottom=Math.Max(bottom,box.Y+box.Height);
            }
            float x=shot.width*.5f+2,y=shot.height*.5f+2;
            var origin=plan.LaunchOrigin;
            AttackMotion motion;
            if(!HostRepresentativeAttack.TryMotion(plan.Ammo,out motion))return false;
            if(motion.Gravity!=0)
            {
                // An arc can fly over a column. Only a fully buried swept
                // receiver, separate from the muzzle, rules out every arc.
                if(origin.X>=left-x-16 && origin.X<=right+x+16 && origin.Y>=top-y-16 && origin.Y<=bottom+y+16)return false;
                for(int row=(int)Math.Floor((top-y)/16);row<=(int)Math.Floor((bottom+y)/16);row++)
                for(int col=(int)Math.Floor((left-x)/16);col<=(int)Math.Floor((right+x)/16);col++)
                {
                    PredictionTile cell;PredictionStop stop;
                    if(!plan.Terrain.Tile(col,row,out cell,out stop) || !cell.Solid || cell.SolidTop || cell.Platform || cell.Half || cell.Slope!=0)return false;
                }
                return true;
            }
            return WallStrip(plan.Terrain,origin.X,origin.Y,left-x,right+x,top-y,bottom+y,false) ||
                WallStrip(plan.Terrain,origin.Y,origin.X,top-y,bottom+y,left-x,right+x,true);
        }
        private bool BehindStrip(NPC n)
        {
            var box=CombatSelection.ReceiveBounds(n);
            float near=stripHorizontal?box.Top:box.Left,far=stripHorizontal?box.Bottom:box.Right;
            float a=stripHorizontal?box.Left:box.Top,b=stripHorizontal?box.Right:box.Bottom;
            return (stripFrom<stripTo?near>=stripTo:far<=stripTo) && a>=stripLow && b<=stripHigh;
        }
        private bool WallStrip(PredictionTerrain terrain,float origin,float lateral,float min,float max,float low,float high,bool horizontal)
        {
            // Include the alternate facing's muzzle and enough room for tile
            // collision before overlap. A gap, slope, platform, actuated or
            // missing cell can never serve as a complete barrier.
            float from,to;
            if(origin+16<min){from=origin+16;to=min;}
            else if(max<origin-16){from=max;to=origin-16;}
            else return false;
            int start=(int)Math.Ceiling(from/16),end=(int)Math.Floor(to/16)-1;
            int a=(int)Math.Floor(Math.Min(lateral-16,low)/16),b=(int)Math.Floor(Math.Max(lateral+16,high)/16);
            for(int i=start;i<=end;i++)
            {
                bool solid=true;
                for(int j=a;j<=b;j++)
                {
                    PredictionTile cell;PredictionStop stop;
                    if(!terrain.Tile(horizontal?j:i,horizontal?i:j,out cell,out stop))return false;
                    if(!cell.Solid || cell.SolidTop || cell.Platform || cell.Half || cell.Slope!=0){solid=false;break;}
                }
                if(solid)
                {
                    hasStrip=true;stripHorizontal=horizontal;stripFrom=origin;
                    stripTo=origin<min?(i+1)*16:i*16;stripLow=a*16;stripHigh=(b+1)*16;
                    return true;
                }
            }
            return false;
        }
    }
}
