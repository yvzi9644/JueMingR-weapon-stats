using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Combat
{
    // One game-thread producer, irrespective of the number of displayed NPCs.
    // The expensive rolling source is lazy and shared across non-worm entries.
    // No display result is installed in the selection/attack cache.
    internal sealed class NpcDisplayPredictor
    {
        private NpcPredictionSource ordinary;
        private readonly PredictionTerrain terrain=new PredictionTerrain();
        private readonly NpcTrajectoryPoint[] points=new NpcTrajectoryPoint[NpcPredictionCache.Horizon+1];
        private readonly MotionRect[] areas=new MotionRect[Main.maxPlayers];
        private readonly int[] slots=new int[Main.maxPlayers];
        private NpcMotionState[] context=Array.Empty<NpcMotionState>();
        private long version;

        internal void ObserveNpcQueryUpdate(int slot,bool discontinuity)
        {ordinary?.ObserveNpcQueryUpdate(slot,discontinuity);}
        internal void ObservePlayerRelocation(Player player)
        {ordinary?.ObservePlayerRelocation(player);}

        internal void Clear()
        {
            ordinary?.Clear();
            terrain.Reset();Array.Clear(context,0,context.Length);
        }

        internal NpcDisplayForecast Near(NpcIdentity identity,long tick)
        {return Produce(identity,tick,32,true);}

        internal NpcDisplayForecast Predict(NpcIdentity identity,long tick,int horizon)
        {return Produce(identity,tick,horizon,false);}

        private NpcDisplayForecast Produce(NpcIdentity identity,long tick,int horizon,bool near)
        {
            if(horizon<=0 || tick<0 || !CombatSelection.Valid(identity,identity.Session))return null;
            horizon=Math.Min(horizon,NpcPredictionCache.Horizon);
            var n=Main.npc[identity.Slot];
            if(n.life<=0 || !Finite(n.position) || !Finite(n.velocity) || n.velocity.LengthSquared()>256*256)return null;
            CombatPredictionWork.Check();
            if(WormChains.Family(n.type)!=0)
            {
                if(!WormChains.IsHead(n.type))return null;
                return Curve(identity,tick,horizon) ?? Trend(n,identity,tick,horizon);
            }
            if((n.type==125 || n.type==126) && !HeadDependencies.QueenActive() && !Main.dayTime)
            {
                var twin=Curve(identity,tick,horizon);
                if(twin!=null)return twin;
            }
            // A blind velocity extrapolation would draw through the very
            // random choice or terrain boundary that stopped the model.
            // Use the modeled prefix and leave unknown steps unpainted.
            bool flight=FlightCondition.Modeled(n);
            if(near && !flight)return Trend(n,identity,tick,horizon);
            if(ordinary==null)ordinary=NpcPredictionSource.ForDisplay();
            ordinary.Cache.Demand(0,1,horizon);
            try{ordinary.PreparePrefix(identity,tick,horizon,NpcPredictionCache.Horizon);}
            catch{ordinary.Clear();throw;}
            var path=ordinary.Cache.Read(0);
            if(path==null || !path.Identity.Equals(identity) || path.SampleTick!=tick)return flight?null:Trend(n,identity,tick,horizon);
            return new NpcDisplayForecast(n,path,ordinary.Terrain.FreezeCells(),horizon,CombatDisplayRoute.Strength(path),census:ordinary.FlightCensus);
        }

        private static bool Finite(Vector2 v)
        {return !float.IsNaN(v.X) && !float.IsNaN(v.Y) && !float.IsInfinity(v.X) && !float.IsInfinity(v.Y);}

        private static NpcMotionState Sample(NPC n,NpcIdentity identity)
        {
            return new NpcMotionState{Identity=identity,Style=n.aiStyle,Active=n.active,Life=n.life,LifeMax=n.lifeMax,
                X=n.position.X,Y=n.position.Y,Vx=n.velocity.X,Vy=n.velocity.Y,Width=n.width,Height=n.height,Direction=n.direction,
                A0=n.ai[0],A1=n.ai[1],A2=n.ai[2],A3=n.ai[3],ParentSlot=-1,Target=n.target,NoGravity=n.noGravity,NoTileCollide=n.noTileCollide,Wet=n.wet,
                MotorRotationCaptured=n.type==126,MotorRotation=n.rotation,
                CanReceive=CombatSelection.Receives(n,true),NetOffsetX=n.netOffset.X,NetOffsetY=n.netOffset.Y};
        }

        // For ordinary colliding actors admit only the unobstructed portion
        // of the swept body. No implied turn, bounce or landing. Free-moving
        // actors may have a short inertial arrow even with unknown terrain.
        private NpcDisplayForecast Trend(NPC n,NpcIdentity identity,long tick,int horizon)
        {
            if(n.velocity==Vector2.Zero)return null;
            terrain.Reset();var state=Sample(n,identity);
            int steps=Math.Min(horizon,12);
            for(int i=0;i<=steps;i++)
            {
                if(i>0 && !n.noTileCollide && !ClearStep(ref state)){steps=i-1;break;}
                state.X=n.position.X+i*n.velocity.X;state.Y=n.position.Y+i*n.velocity.Y;
                points[i]=new NpcTrajectoryPoint(i,state);
            }
            if(steps==0)return null;
            var path=new NpcTrajectory(identity,tick,++version,Assumptions(),PredictionStop.UnsupportedMechanism,
                points,steps+1,PredictionStrategy.SegmentedTrend,quality:PredictionQuality.LimitedObservation);
            return new NpcDisplayForecast(n,path,terrain.FreezeCells(),steps,.28f);
        }

        private bool ClearStep(ref NpcMotionState state)
        {
            int left=(int)Math.Floor((state.X+Math.Min(0,state.Vx))/16);
            int right=(int)Math.Ceiling((state.X+state.Width+Math.Max(0,state.Vx))/16);
            int top=(int)Math.Floor((state.Y+Math.Min(0,state.Vy))/16);
            int bottom=(int)Math.Ceiling((state.Y+state.Height+Math.Max(0,state.Vy))/16);
            for(int x=left;x<right;x++)for(int y=top;y<bottom;y++)
            {
                PredictionTile cell;PredictionStop stop;
                if(!terrain.Tile(x,y,out cell,out stop) || cell.Solid || cell.SolidTop && cell.SurfacePlatform || cell.Liquid>0)return false;
            }
            return true;
        }

        private static PredictionAssumption Assumptions()
        {
            return PredictionAssumption.NoNewHits|PredictionAssumption.ApproximateMechanism|PredictionAssumption.CurrentConnection|
                (Main.netMode==1?PredictionAssumption.NetworkObservation:PredictionAssumption.None);
        }

        private NpcDisplayForecast Curve(NpcIdentity identity,long tick,int horizon)
        {
            var n=Main.npc[identity.Slot];
            var p=n.target>=0 && n.target<Main.maxPlayers?Main.player[n.target]:null;
            if(p==null || !p.active || p.dead || p.ghost || !Finite(p.position) || !Finite(p.velocity) ||
                n.type==134 && HeadDependencies.QueenActive())return null;
            terrain.Reset();
            var state=Sample(n,identity);
            var player=NpcPredictionSource.ReadPlayer(p);
            bool twin=n.type==125 || n.type==126;
            var clocks=twin?new Vector3[NpcDisplayForecast.MaximumAge+1]:null;
            if(twin)clocks[0]=new Vector3(state.A1,state.A2,state.A3);
            var facts=twin?null:CaptureContext(n,p,identity.Session,ref state);
            var environment=new PredictionEnvironment{PlayerIndex=n.target,PlayerWidth=p.width,PlayerHeight=p.height,
                WorldWidth=Main.maxTilesX,WorldHeight=Main.maxTilesY,WorldSurface=(float)Main.worldSurface,RockLayer=(float)Main.rockLayer,
                GravityWorldSurface=Main.worldSurface,GravityRockLayer=Main.rockLayer,Expert=Main.expertMode,GoodWorld=Main.getGoodWorld,
                Day=Main.dayTime,Remix=Main.remixWorld,Multiplayer=Main.netMode==1,SkyblockLowTiles=WorldGen.Skyblock.lowTiles,
                Players=facts?.Players,AnyLivingCorrupt=facts!=null && facts.AnyCorrupt,Corrupt=p.ZoneCorrupt,Crimson=p.ZoneCrimson};
            state.PlayerSandstorm=p.ZoneSandstorm;state.PlayerUndergroundDesert=p.ZoneUndergroundDesert;
            points[0]=new NpcTrajectoryPoint(0,state);
            int steps=0;var stop=PredictionStop.None;
            bool peerMotion=n.type==412 && facts.Neighbors.Length!=0;
            if(peerMotion)horizon=Math.Min(horizon,36);
            while(steps<horizon && CombatPredictionWork.TryContinue())
            {
                int next=steps+1;
                // The observed player moves before each future NPC action.
                // Cap extrapolation: never read a later stop, jump or turn.
                environment.PlayerX=p.Center.X+player.Vx*Math.Min(next,60);
                environment.PlayerY=p.Center.Y+player.Vy*Math.Min(next,15);
                if(peerMotion)for(int i=0;i<facts.Neighbors.Length;i++)
                {
                    ref var other=ref context[i];
                    var peer=facts.Neighbors[i];
                    var position=peer.Position+peer.Velocity*(other.Identity.Slot<n.whoAmI?next:steps);
                    other.X=position.X;other.Y=position.Y;
                }
                if(twin)
                {
                    if(!NpcMotion.StepDisplayTwin(ref state,environment,terrain,out stop))break;
                    if(next<clocks.Length)clocks[next]=new Vector3(state.A1,state.A2,state.A3);
                }
                else if(!NpcMotion.StepDisplayHead(ref state,environment,terrain,context,facts.Neighbors.Length,out stop))break;
                if(!Finite(new Vector2(state.X,state.Y)) || !Finite(new Vector2(state.Vx,state.Vy))){stop=PredictionStop.InvalidState;break;}
                points[next]=new NpcTrajectoryPoint(next,state);steps=next;
            }
            if(steps==0)return null;
            var assumptions=Assumptions()|PredictionAssumption.LocalTerrain|PredictionAssumption.FixedTarget|PredictionAssumption.CurrentPlayerObservation;
            var path=new NpcTrajectory(identity,tick,++version,assumptions,stop,points,steps+1,PredictionStrategy.RollingConditional,
                quality:PredictionQuality.StructuredApproximation,budgetPaused:steps<horizon && stop==PredictionStop.None,
                playerCondition:new PredictionPlayerCondition(PredictionPlayerConditionKind.CurrentObservation,player));
            bool moving=p.velocity.LengthSquared()>1f;
            return new NpcDisplayForecast(n,path,terrain.FreezeCells(),moving?72:horizon,peerMotion?.5f:moving?.68f:.88f,facts,clocks);
        }

        private HeadDependencies CaptureContext(NPC n,Player player,long session,ref NpcMotionState state)
        {
            bool anyCorrupt=false;int players=0;
            for(int i=0;i<Main.maxPlayers;i++)
            {
                var p=Main.player[i];if(p==null || !p.active)continue;
                anyCorrupt|=!p.dead && !p.ghost && (p.ZoneCorrupt || p.ZoneCrimson);
                areas[players]=new MotionRect(p.position.X,p.position.Y,p.width,p.height);slots[players++]=i;
            }
            int count=0;
            if(n.type==117 || n.type==412)
            {
                state.WallBossCaptured=n.type==117;
                for(int i=0;i<Main.maxNPCs;i++)
                {
                    var other=Main.npc[i];
                    if(other==null || !other.active || i==n.whoAmI ||
                        (n.type==412?other.type!=412:i!=Main.wofNPCIndex || other.type!=113))continue;
                    if(context.Length<=count)Array.Resize(ref context,Math.Min(Main.maxNPCs,Math.Max(1,count*2)));
                    var key=CombatSelection.Identity(other,session);
                    context[count++]=Sample(other,key);
                    if(n.type==117){state.WallBossValid=true;state.WallBossIdentity=key;}
                }
            }
            var neighbors=count==0?Array.Empty<HeadDependencies.Neighbor>():new HeadDependencies.Neighbor[count];
            for(int i=0;i<count;i++)
            {
                ref var other=ref context[i];
                neighbors[i]=new HeadDependencies.Neighbor{Identity=other.Identity,Life=other.Life,LifeMax=other.LifeMax,
                    Position=new Vector2(other.X,other.Y),Velocity=new Vector2(other.Vx,other.Vy)};
            }
            return new HeadDependencies(n,player,new PredictionPlayers(areas,players,slots),anyCorrupt,neighbors,session);
        }
    }
}
