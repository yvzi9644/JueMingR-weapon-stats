using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.TerrariaHost.Npcs;
using Terraria;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Combat
{
    internal struct CombatDisplayRoute
    {
        internal NpcTrajectory Path;
        internal int Last;
        internal float Confidence;
        internal bool Boss;
        // A derived curve is private to the current presentation. Its source
        // (possibly absent at a decision boundary) owns the normal lease.
        internal NpcTrajectory Source;
        internal int TangentFrom;
        internal bool Tangent;

        // A path may carry a much longer action horizon than the evidence
        // warrants drawing. Limits are absolute indices from the sample,
        // never a fresh allowance counted forward from the current frame.
        internal static int LastStep(NpcTrajectory path)
        {
            int last=path.Count-1;
            if(path.Quality==PredictionQuality.LimitedObservation)return Math.Min(last,12);
            if(path.Quality==PredictionQuality.ObservedTrend)return Math.Min(last,24);
            return last;
        }
        // A paused producer can leave fewer useful pixels than the next
        // refresh interval. Check only a short bounded overlap. A terminal,
        // segment boundary or a stationary actor never asks for more work.
        internal static bool NeedsRefill(NpcTrajectory path,long tick)
        {
            if(path==null || !path.BudgetPaused || path.Stop!=PredictionStop.None || tick<=path.SampleTick)return false;
            int age=(int)(tick-path.SampleTick),end=path.Count-1;
            if(age>=end || end-age>=32)return false;
            var last=path[age].Bounds;float distance=0;
            for(int i=age+1;i<=end;i++)
            {
                var next=path[i];if(next.NewSegment)return false;
                distance+=new Vector2(next.Bounds.X-last.X,next.Bounds.Y-last.Y).Length();
                if(distance>=24)return false;
                last=next.Bounds;
            }
            return distance>0;
        }
        internal static float Strength(NpcTrajectory path)
        {
            if(path.Quality==PredictionQuality.LimitedObservation)return .35f;
            if(path.Quality==PredictionQuality.ObservedTrend)return .55f;
            return (path.Assumptions&(PredictionAssumption.ApproximateMechanism|PredictionAssumption.RandomRepresentative))==0?1f:.72f;
        }
        internal static CombatDisplayRoute Single(NpcTrajectory path,bool boss)
        {
            return new CombatDisplayRoute{Path=path,Last=LastStep(path),Confidence=Strength(path),Boss=boss};
        }
    }

    // Completed-world presentation owns these leases. No result enters the
    // action cache. For an ordinary single target we can directly consume
    // the selected Source, avoiding a second pass over the same motion.
    internal sealed class CombatDisplayRoutes
    {
        private const int Capacity=NpcPredictionCache.Capacity;
        private struct Entry
        {
            internal NpcIdentity Identity;
            internal int Links,Revision;
            internal long NearAttempt,FarAttempt,ValidTick;
            internal NpcDisplayForecast Forecast;
            internal CombatDisplayMotion Motion;
            internal CombatDisplayRoute Tangent;
            internal FlightCondition TangentFlight;
            // A flat pursuit can read a player even with no model lease.
            // That direct dependency must survive until Draw or retirement.
            internal Player WalkPlayer;
        }
        private readonly CombatBossRoster bosses=new CombatBossRoster();
        private readonly Entry[] leases=new Entry[Capacity];
        private readonly int[] slots=new int[Capacity];
        private readonly CombatDisplayRoute[] published=new CombatDisplayRoute[Capacity];
        private NpcDisplayPredictor predictor;
        private readonly NpcTrajectoryPoint[] tangent=new NpcTrajectoryPoint[NpcPredictionCache.Horizon+1];
        private int cursor,requested;
        private long lastRound=-1;
        private bool active;
        internal int Count {get;private set;}
        internal bool Shared {get;private set;}
        internal int Requested {get{return requested;}}
        internal bool Active {get{return active;}}
        // A packet or SetDefaults can arrive after Prepare with the exact
        // same token and generation. Revoke just this publication, keeping
        // the other routes and the selection owner independent.
        internal bool Published(NpcTrajectory path)
        {
            var e=leases[path.Identity.Slot];
            return e.Revision==Revision && (ReferenceEquals(e.Tangent.Path,path) && e.TangentFlight.WindCurrent && (e.Forecast==null || e.Forecast.WindCurrent) ||
                e.ValidTick==Tick && ReferenceEquals(e.Forecast?.Path,path) && e.Forecast.WindCurrent);
        }
        internal void InvalidateNpc(int slot,bool discontinuity)
        {
            if(!active || slot<0 || slot>=Capacity)return;
            leases[slot]=default(Entry);
            for(int i=0;i<requested;i++)
            {
                int owner=slots[i];
                ref var entry=ref leases[owner];
                if(entry.Forecast?.DependsOn(slot)==true ||
                    entry.Tangent.Path!=null && entry.TangentFlight.DependsOn(slot,entry.Tangent.Path))entry=default(Entry);
            }
            predictor?.ObserveNpcQueryUpdate(slot,discontinuity);
        }
        internal void InvalidatePlayer(Player player)
        {
            if(!active)return;
            predictor?.ObservePlayerRelocation(player);
            for(int i=0;i<requested;i++)
            {
                int slot=slots[i];
                var path=leases[slot].Forecast?.Path;
                if(player!=null && ReferenceEquals(leases[slot].WalkPlayer,player) ||
                    path!=null && path.PlayerCondition.Kind!=PredictionPlayerConditionKind.None &&
                    ReferenceEquals(path.PlayerCondition.Sample.PlayerToken,player))leases[slot]=default(Entry);
            }
        }
        internal int Revision {get;private set;}
        internal long Tick {get;private set;}
        internal CombatDisplayRoute Read(int index){return published[index];}
#if DEBUG
        internal int NearAttempts {get;private set;}
        internal int FarAttempts {get;private set;}
        internal int Collections {get;private set;}
#endif
        internal void Clear()
        {
            if(!active)return;
            active=Shared=false;
            bosses.Clear();
            // Resetting terrain alone can retain the previous world tile array.
            predictor=null;
            Array.Clear(leases,0,Capacity);
            Array.Clear(published,0,Count);
            Tick=lastRound=-1;cursor=requested=Count=0;Revision++;
        }
        internal void Collect(NativeNpcObservation npcs,CombatSelection selection,long session)
        {
#if DEBUG
            Collections++;
#endif
            active=true;
            Tick=-1;Revision++;
            Array.Clear(published,0,Count);Count=requested=0;
            bosses.Collect(npcs,selection,session);
        }
        internal bool CanShareSelected(CombatSelection selection)
        {
            if(!selection.HasTarget)return false;
            // The last Twin still needs its own predicted attack clocks.
            int type=Main.npc[selection.Target.Slot].type;
            if(type==125 || type==126 || WormChains.Family(type)!=0)return false;
            return bosses.Count==0 || bosses.Count==1 && !bosses.HasExtra && bosses.Targets[0].whoAmI==selection.Target.Slot;
        }
        private NPC Extra(HostCombatObservation host,long tick,HostAttackAim attack)
        {
            var selection=host.Selection;
            if(selection.HasTarget && (bosses.Count==0 || !bosses.Excluded[selection.Target.Slot]))return Main.npc[selection.Target.Slot];
            if(bosses.Count!=0 && !bosses.HasExtra)return null;
            if(attack!=null && host.Options.ClearLine)
            {
                using(CombatPredictionWork.Optional(2))
                try
                {
                    var ranked=attack.DisplayCandidate(tick,bosses.Excluded);
                    if(ranked!=null)return ranked;
                }
                catch(CombatPredictionBudgetExceededException){ }
            }
            for(int i=0;i<selection.DisplayCount;i++)
            {
                var candidate=selection.DisplayCandidate(i);
                if(!bosses.Excluded[candidate.whoAmI])return candidate;
            }
            return null;
        }
        private void Request(NPC npc,CombatSelection selection,long session,long tick)
        {
            int slot=npc.whoAmI;
            var identity=CombatSelection.Identity(npc,session);
            int links=WormChains.IsHead(npc.type)?selection.Worms.Version(npc):0;
            ref var e=ref leases[slot];
            if(e.Revision!=Revision-1 || !e.Identity.Equals(identity) || e.Links!=links)
                e=new Entry{Identity=identity,Links=links,NearAttempt=-1,FarAttempt=-1,ValidTick=-1};
            e.Revision=Revision;
            slots[requested++]=slot;
            e.Motion.Observe(npc,tick);
            // Reentry (including sync within a GUC) rechecks dependencies.
            // Missing a refresh never grants another tick to stale points.
            e.ValidTick=-1;
            if(e.Forecast==null)return;
            try
            {
                if(e.Forecast.Current(tick))e.ValidTick=tick;
                else e.Forecast=null;
            }
            catch(CombatPredictionBudgetExceededException){ }
            catch(Exception error)
            {
                if(error is OutOfMemoryException || error is AccessViolationException)throw;
                e.Forecast=null;Prediction.AimLightTrace.Fault("route-validation",error,tick);
            }
        }
        private void Advance(int slot,long tick,bool far)
        {
            ref var e=ref leases[slot];
            var prior=e.Forecast;
            int remaining=e.ValidTick==tick?(int)(prior.Path.SampleTick+prior.VisibleSteps-tick):0;
            if(!far)
            {
                if(remaining>0 || e.NearAttempt==tick)return;
                e.NearAttempt=tick;
#if DEBUG
                NearAttempts++;
#endif
            }
            else
            {
                if(e.FarAttempt==tick)return;
                // Refill stable tails before their validity horizon. A stopped
                // short route is not extended every update just because it is short.
                if(remaining>0 && !CombatDisplayRoute.NeedsRefill(prior.Path,tick) && e.FarAttempt>=prior.Path.SampleTick &&
                    tick-prior.Path.SampleTick<HostCombatObservation.DisplayMaximumAge &&
                    (prior.Path.Quality==PredictionQuality.LimitedObservation || prior.Path.Quality==PredictionQuality.ObservedTrend))return;
                if(remaining>12 && !prior.Path.BudgetPaused && tick-prior.Path.SampleTick<HostCombatObservation.DisplayMaximumAge &&
                    (remaining>=60 || e.FarAttempt>prior.Path.SampleTick))return;
                e.FarAttempt=tick;
#if DEBUG
                FarAttempts++;
#endif
            }
            try
            {
                // A long ordinary simulation can consume the whole allowance
                // without publishing. Reach an intermediate, modeled span
                // before competing for the full far tail on the next turn.
                int horizon=remaining<=12?48:NpcPredictionCache.Horizon;
                var next=far?predictor.Predict(e.Identity,tick,horizon):predictor.Near(e.Identity,tick);
                if(next==null || !next.Path.Identity.Equals(e.Identity) || next.Path.SampleTick!=tick ||
                    next.VisibleSteps<=0 || next.VisibleSteps<remaining && (next.Path.BudgetPaused || next.Path.Stop==PredictionStop.None && next.Confidence<prior.Confidence) || !next.Current(tick))return;
                e.Forecast=next;e.ValidTick=tick;
            }
            catch(CombatPredictionBudgetExceededException){ }
            catch(Exception error)
            {
                if(error is OutOfMemoryException || error is AccessViolationException)throw;
                Prediction.AimLightTrace.Fault("route-predict",error,tick);
            }
        }
        // Shared leases may be replaced by a later direct validation in the
        // same update. Never let a derived display hide a changed source.
        internal CombatDisplayRoute CurrentSingle(HostCombatObservation host)
        {
            var source=host.DisplayPath;
            var route=Count==0?default(CombatDisplayRoute):published[0];
            if(route.Tangent && Tick==Main.GameUpdateCount && ReferenceEquals(route.Source,source) &&
                host.Selection.HasTarget && host.Selection.Target.Equals(route.Path.Identity) && Published(route.Path))return route;
            if(source==null)return default(CombatDisplayRoute);
            return ReferenceEquals(route.Path,source)?route:CombatDisplayRoute.Single(source,route.Boss);
        }
        private void Present(ref Entry entry,CombatDisplayRoute route,bool exhausted,FlightCondition flight)
        {
            var id=entry.Identity;
            var npc=Main.npc[id.Slot];
            int steps=entry.Motion.Prepare(npc,ref route,ref flight);
            var previous=entry.Tangent;
            entry.Tangent=default(CombatDisplayRoute);entry.WalkPlayer=null;
            bool repeat=previous.Path?.SampleTick==Tick && ReferenceEquals(previous.Source,route.Path);
            bool pressure=steps==0 && route.Path==null && (exhausted || repeat && previous.Path.BudgetPaused);
            if(pressure)
            {
                steps=entry.Motion.DirectionSteps(npc,bosses);
                flight=FlightCondition.Direction(npc);
            }
            if(steps>0)
            {
                int age=route.Path==null?0:(int)(Tick-route.Path.SampleTick);
                int start=route.Path==null?0:route.Last-age;
                var position=npc.position;var velocity=npc.velocity;
                if(start>0)
                {
                    var end=route.Path[route.Last];
                    position=new Vector2(end.Bounds.X,end.Bounds.Y);
                    velocity=new Vector2(end.Vx,end.Vy);
                }
                var state=new NpcMotionState{Identity=id,Width=npc.width,Height=npc.height,Vx=velocity.X,Vy=velocity.Y,
                    X=position.X,Y=position.Y,A0=npc.ai[0],NoTileCollide=npc.noTileCollide};
                bool walk=npc.aiStyle==3 && !npc.noGravity || npc.aiStyle==115 && npc.ai[2]==1;
                if(walk)
                {
                    steps=entry.Motion.AppendWalk(npc,ref state,tangent,start,steps,out var pursuit);
                    if(steps>0)entry.WalkPlayer=pursuit;
                }
                else
                {
                    // Across an unknown motor roll only the old velocity's
                    // exponential contribution is known. Never add a future
                    // goal, draw through a wall, or sample a native RNG.
                    float damping=pressure?1f:npc.aiStyle==65?59f/60:79f/80;
                    for(int i=1;i<=steps;i++)
                    {
                        state.Vx*=damping;state.Vy*=damping;
                        state.X+=state.Vx;state.Y+=state.Vy;
                        tangent[start+i]=new NpcTrajectoryPoint(start+i,state);
                    }
                    if(!CombatDisplayMotion.Clear(npc,position,new Vector2(state.X,state.Y)-position))steps=0;
                }
                if(steps>0)
                {
                    if(repeat && previous.TangentFrom==start && previous.Last==start+steps &&
                        previous.Path[0].Bounds.X==npc.position.X && previous.Path[0].Bounds.Y==npc.position.Y &&
                        previous.Path[previous.Last].Bounds.X==state.X && previous.Path[previous.Last].Bounds.Y==state.Y)route=previous;
                    else
                    {
                        for(int i=0;i<=start;i++)tangent[i]=route.Path==null?
                            new NpcTrajectoryPoint(0,new NpcMotionState{Identity=id,Width=npc.width,Height=npc.height,
                                Vx=npc.velocity.X,Vy=npc.velocity.Y,X=npc.position.X,Y=npc.position.Y,A0=npc.ai[0],NoTileCollide=npc.noTileCollide}):
                            route.Path[age+i].AtOffset(i);
                        route.Source=route.Path;route.Tangent=true;route.TangentFrom=start;
                        route.Last=start+steps;route.Confidence=pressure?.4f:walk?.6f:.62f;
                        route.Path=new NpcTrajectory(id,Tick,Tick,PredictionAssumption.ApproximateMechanism,
                            pressure || npc.aiStyle==3?PredictionStop.None:PredictionStop.RandomDecision,tangent,route.Last+1,
                            PredictionStrategy.SegmentedTrend,quality:PredictionQuality.LimitedObservation,budgetPaused:pressure);
                    }
                }
            }
            if(route.Tangent){entry.Tangent=route;entry.TangentFlight=flight;}
            entry.Motion.Commit(npc,route);
            if(route.Path!=null)published[Count++]=route;
        }

        internal void Publish(HostCombatObservation host,long tick,HostAttackAim attack)
        {
            var selection=host.Selection;
            bool freshTick=lastRound!=tick;
            Tick=tick;
            Shared=CanShareSelected(selection);
            if(Shared)
            {
                var path=host.DisplayPath;
                requested=1;slots[0]=selection.Target.Slot;
                lastRound=tick;
                ref var entry=ref leases[selection.Target.Slot];
                if(entry.Revision!=Revision-1 || !entry.Identity.Equals(selection.Target) || entry.Forecast!=null)
                    entry=new Entry{Identity=selection.Target,NearAttempt=-1,FarAttempt=-1,ValidTick=-1};
                entry.Revision=Revision;
                entry.Motion.Observe(Main.npc[selection.Target.Slot],tick);
                // The 2 ms producer slice can expire with time still on the
                // 6 ms owner. Inspect that same cumulative slice here, not
                // just the outer clock after Optional has unwound.
                if(!host.TargetPredictionFailed)
                using(CombatPredictionWork.Optional(3))
                {
                    bool exhausted;
                    using(CombatPredictionWork.Optional(2))exhausted=freshTick && !CombatPredictionWork.TryContinue();
                    Present(ref entry,path==null?default(CombatDisplayRoute):CombatDisplayRoute.Single(path,bosses.Count!=0),exhausted,host.DisplayFlight);
                }
                return;
            }
            using(CombatPredictionWork.Optional(3))
            {
                for(int i=0;i<bosses.Count;i++)Request(bosses.Targets[i],selection,host.Session,tick);
                var extra=Extra(host,tick,attack);
                if(extra!=null && WormChains.Family(extra.type)!=0 && !WormChains.IsHead(extra.type))extra=selection.Worms.Head(extra);
                if(extra!=null && !bosses.Excluded[extra.whoAmI])Request(extra,selection,host.Session,tick);
                if(requested==0)return;
                if(predictor==null)predictor=new NpcDisplayPredictor();
                if(freshTick)
                {
                    lastRound=tick;
                    // Two sweeps share the same cumulative owner. A slow tail
                    // cannot take a second turn before every missing prefix.
                    int start=cursor%requested;
                    cursor=(start+1)%requested;
                    for(int pass=0;pass<2;pass++)
                    for(int i=0;i<requested && CombatPredictionWork.TryContinue();i++)
                        Advance(slots[(start+i)%requested],tick,pass!=0);
                }
                for(int i=0;i<requested;i++)
                {
                    ref var entry=ref leases[slots[i]];
                    var f=entry.ValidTick==tick?entry.Forecast:null;
                    var route=new CombatDisplayRoute{Boss=i<bosses.Count};
                    if(f!=null){route.Path=f.Path;route.Last=f.VisibleSteps;route.Confidence=f.Confidence;}
                    Present(ref entry,route,freshTick && !CombatPredictionWork.TryContinue(),f?.Flight??default(FlightCondition));
                }
            }
        }
    }
}
