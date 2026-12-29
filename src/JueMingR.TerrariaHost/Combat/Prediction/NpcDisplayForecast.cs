using System;
using System.Collections.Generic;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Combat
{
    // A publication belongs to one completed-world sample. It never owns a
    // prediction engine or an attack demand. Its private dependencies survive
    // the shared producer advancing another head during the very same update.
    internal sealed class NpcDisplayForecast
    {
        internal readonly NpcTrajectory Path;
        internal readonly PredictionTerrain.CellLease Terrain;
        internal readonly int VisibleSteps;
        internal readonly float Confidence;
        private readonly int life,target,style;
        private readonly FlightCondition flight;
        internal const int MaximumAge=12;
        private readonly Vector3[] twinClock;
        private Vector3 lastState;
        private readonly bool day,queen;
        private readonly HeadDependencies head;
        private long checkedTick=-1;
        private Vector2 playerPosition,playerVelocity;

        internal NpcDisplayForecast(NPC n,NpcTrajectory path,PredictionTerrain.CellLease terrain,int visible,float confidence,HeadDependencies dependencies=null,Vector3[] clocks=null,
            IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> census=null)
        {
            Path=path;Terrain=terrain;VisibleSteps=Math.Min(CombatDisplayRoute.LastStep(path),visible);
            Confidence=Math.Min(CombatDisplayRoute.Strength(path),confidence);
            life=n.life;target=n.target;style=n.aiStyle;head=dependencies;flight=FlightCondition.Capture(n,path,census);
            lastState=new Vector3(n.ai[1],n.ai[2],n.ai[3]);twinClock=clocks;
            day=Main.dayTime;queen=HeadDependencies.QueenActive();
        }

        internal bool DependsOn(int slot){return flight.DependsOn(slot,Path);}
        internal FlightCondition Flight=>flight;
        internal bool WindCurrent=>flight.WindCurrent;
        internal bool Current(long tick)
        {
            long age=tick-Path.SampleTick;
            if(age<0 || age>=VisibleSteps || age>MaximumAge || !CombatSelection.Valid(Path.Identity,Path.Identity.Session))return false;
            var n=Main.npc[Path.Identity.Slot];var point=Path[(int)age];
            bool twin=style==30 || style==31;
            // Charge thresholds and phase clocks can change before velocity.
            // Compare the actual modeled values, including transformation
            // clocks. Other readers cannot infer a new timer from the pose.
            var state=new Vector3(n.ai[1],n.ai[2],n.ai[3]);
            if(twinClock!=null ? state!=twinClock[(int)age] :
                (age==0 || checkedTick==tick || twin || n.boss || style==6 || style==37) && state!=lastState)return false;
            if(n.life<=0 || n.life!=life || n.target!=target || n.aiStyle!=style || n.ai[0]!=point.Phase || !flight.Current(n,age) ||
                twin && (day!=Main.dayTime || queen!=HeadDependencies.QueenActive()) ||
                n.wet!=point.Wet || n.noTileCollide!=point.NoTileCollide || n.width!=point.Bounds.Width || n.height!=point.Bounds.Height ||
                !(Vector2.DistanceSquared(n.position,new Vector2(point.Bounds.X,point.Bounds.Y))<=4f) ||
                !(Vector2.DistanceSquared(n.velocity,new Vector2(point.Vx,point.Vy))<=.01f))return false;
            bool repeated=checkedTick==tick;
            if(head!=null && !head.Current((int)age))return false;
            PredictionPlayerMotion player;
            if(!HostCombatObservation.TryDisplayPlayer(Path,out player))return false;
            if(Path.PlayerCondition.Kind!=PredictionPlayerConditionKind.None && Path.PlayerCondition.Alive)
            {
                var start=Path.PlayerCondition.Sample;
                var position=new Vector2(player.X,player.Y);var velocity=new Vector2(player.Vx,player.Vy);
                // A Wall hit or Tongue transition changes the Leech target's
                // motion premise before its next visible position correction.
                if(n.type==117 && (player.WallLife!=start.WallLife || player.WallGross!=start.WallGross || player.WallTongued!=start.WallTongued))return false;
                if(!HostCombatObservation.DisplayInputCurrent(start,player) ||
                    repeated && (position!=playerPosition || velocity!=playerVelocity) ||
                    !repeated && (Vector2.DistanceSquared(position,new Vector2(start.X+start.Vx*age,start.Y+start.Vy*age))>24*24 ||
                        Vector2.DistanceSquared(velocity,new Vector2(start.Vx,start.Vy))>9f))return false;
                playerPosition=position;playerVelocity=velocity;
            }
            if(!Terrain.DisplayCurrent(repeated))return false;
            lastState=state;checkedTick=tick;return true;
        }
    }

    // These values select a flight mode or an anchor. Do not pin ai[1]
    // for dragonflies, or local animation clocks for any of these actors.
    internal struct FlightCondition
    {
        private int style;
        private float a,b,deadline,avoidAfter,wind;
        private IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> neighbors;
        internal static bool Modeled(NPC npc)
        {
            int style=npc.aiStyle;
            return style==64 || style==65 || style==112 || style==114 || style==115 ||
                style==116 && (npc.type==612 || npc.type==613);
        }
        internal static FlightCondition Capture(NPC npc,NpcTrajectory path,
            IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> census)
        {
            if(!Modeled(npc))return default(FlightCondition);
            if(npc.aiStyle==116)return new FlightCondition{style=116,a=npc.ai[1]};
            bool pulse=npc.aiStyle==65 || npc.aiStyle==114 || npc.type==677;
            bool peers=pulse || npc.aiStyle==112;
            return new FlightCondition{style=npc.aiStyle,day=Main.dayTime,hallow=Hallow(npc),
                a=Mode(npc),b=ScaleOrAnchor(npc),wind=Main.windSpeedTarget,
                deadline=Deadline(npc),avoidAfter=pulse?Math.Max(0,npc.localAI[1]):float.MaxValue,
                neighbors=peers?census??NpcPredictionSource.ReadFlightCensus(npc,path.Identity.Session):null};
        }
        // The eight-step pressure vector was checked against the current
        // roster. No old neighbor contributed to its motion. A new packet
        // can still bring one into range or change the applied wind.
        internal static FlightCondition Direction(NPC npc)
        {
            return new FlightCondition{style=npc.aiStyle,wind=Main.windSpeedTarget,
                neighbors=npc.aiStyle==65?Array.Empty<(NpcIdentity,MotionRect,float,float)>():null};
        }
        private bool day,hallow;
        private static bool Hallow(NPC npc)
        {return npc.type==661 && npc.target>=0 && npc.target<Main.maxPlayers && Main.player[npc.target]?.ZoneHallow==true;}
        private static float Mode(NPC npc)
        {return npc.ai[npc.aiStyle==64 || npc.aiStyle==65?1:2];}
        private static float ScaleOrAnchor(NPC npc)
        {return npc.aiStyle==115?npc.ai[1]:npc.aiStyle==112?0:npc.ai[3];}
        private static float Deadline(NPC npc)
        {return Main.netMode!=1 && (npc.aiStyle==64 || npc.aiStyle==65 || npc.aiStyle==115)?npc.localAI[0]:0;}

        // Consult both the frozen cohort and the post-packet qualification.
        // A departing, replaced or newly hostile peer may have changed the
        // next avoidance impulse. Unrelated route owners keep their leases.
        internal bool DependsOn(int slot,NpcTrajectory path)
        {
            if(neighbors==null || slot<0 || slot>=Main.maxNPCs)return false;
            var peer=Main.npc[slot];
            if(NpcPredictionSource.IsFlightNeighbor(style,peer) &&
                Intersects(path,new MotionRect(peer.position.X,peer.position.Y,peer.width,peer.height),peer.velocity.X,peer.velocity.Y))return true;
            for(int i=0;i<neighbors.Count;i++)
            {
                var old=neighbors[i];
                if(old.Id.Slot==slot)return Intersects(path,old.Area,old.Vx,old.Vy);
            }
            return false;
        }
        private bool Intersects(NpcTrajectory path,MotionRect rect,float vx,float vy)
        {
            // Fairies use a different repulsion rule. For pulse avoidance the
            // entire old AND corrected sweeps must miss even the 160px moving-
            // peer uncertainty region, not just today's 100px flee radius.
            if(style==112)return true;
            float endX=rect.X+vx*path.Count,endY=rect.Y+vy*path.Count;
            float left=Math.Min(rect.X,endX)-162,right=Math.Max(rect.X,endX)+rect.Width+162;
            float top=Math.Min(rect.Y,endY)-162,bottom=Math.Max(rect.Y,endY)+rect.Height+162;
            for(int i=0;i<path.Count;i++)
            {
                var b=path[i].Bounds;
                if(!(b.CenterX<left || b.CenterX>right || b.CenterY<top || b.CenterY>bottom))return true;
            }
            return false;
        }
        internal bool ClearForCoast(NPC npc,int span)
        {
            if(npc.aiStyle==115 || npc.aiStyle==64 && npc.type!=677 || npc.localAI[1]>=span)return true;
            // Shimmerflies can also flee from nearby players. Never extend
            // through a player check without a matching player census.
            if(npc.type==677 || neighbors==null)return false;
            foreach(var peer in neighbors)
            {
                var area=peer.Area;
                if(Math.Abs(area.CenterX-npc.Center.X)<=area.Width/2+160+4*span+(span+NpcDisplayForecast.MaximumAge)*Math.Abs(peer.Vx) &&
                    Math.Abs(area.CenterY-npc.Center.Y)<=area.Height/2+160+4*span+(span+NpcDisplayForecast.MaximumAge)*Math.Abs(peer.Vy))return false;
            }
            return true;
        }
        // A ladybug approaches a horizontal speed containing 0.8 * wind.
        // Bound the accumulated effect of small wind drift to two pixels
        // even if that speed delta applied for the entire horizon.
        internal bool WindCurrent=>style!=115 || a!=0 ||
            Math.Abs(Main.windSpeedTarget-wind)*.8f*NpcPredictionCache.Horizon<=2;
        internal bool Current(NPC npc,long age)
        {
            if(style==0)return !Modeled(npc);
            // Water striders use a native idle counter, including on a
            // client. A reset or skipped count changes the next roll even
            // while the body remains at the exact same water surface.
            if(style==116)return npc.aiStyle==116 && npc.ai[1]==a+((int)npc.ai[0]==0?age:0);
            return style==npc.aiStyle && day==Main.dayTime && hallow==Hallow(npc) && a==Mode(npc) &&
                b==ScaleOrAnchor(npc) && Deadline(npc)>=deadline-age && age<=avoidAfter && WindCurrent;
        }
    }

    // A head can depend on an active but unselectable peer (Solar), a Wall
    // health tier (leech), or the multiplayer proximity census. Store only
    // these observations, never a copy of all the moving segments.
    internal sealed class HeadDependencies
    {
        internal struct Neighbor
        {
            internal NpcIdentity Identity;
            internal Vector2 Position,Velocity;
            internal int Life,LifeMax;
        }
        internal readonly PredictionPlayers Players;
        internal readonly bool AnyCorrupt;
        internal readonly Neighbor[] Neighbors;
        private readonly int target,type;
        private readonly bool day,expert,good,sky,corrupt,crimson,desert,sandstorm;
        private readonly NpcIdentity child;

        internal HeadDependencies(NPC n,Player player,PredictionPlayers players,bool anyCorrupt,Neighbor[] neighbors,long session)
        {
            target=n.target;type=n.type;Players=players;AnyCorrupt=anyCorrupt;Neighbors=neighbors;
            day=Main.dayTime;expert=Main.expertMode;good=Main.getGoodWorld;sky=WorldGen.Skyblock.lowTiles;
            corrupt=player.ZoneCorrupt;crimson=player.ZoneCrimson;desert=player.ZoneUndergroundDesert;sandstorm=player.ZoneSandstorm;
            if(n.ai[0]>0 && n.ai[0]<Main.maxNPCs && Main.npc[(int)n.ai[0]]?.active==true)
                child=CombatSelection.Identity(Main.npc[(int)n.ai[0]],session);
        }

        // NPC.IsMechQueenUp repairs a stale global slot even on a read.
        internal static bool QueenActive()
        {
            int slot=NPC.mechQueen;
            return slot>=0 && slot<Main.maxNPCs && Main.npc[slot]?.active==true && Main.npc[slot].type==127;
        }

        internal bool Current(int age)
        {
            var player=Main.player[target];
            if(player==null || player.ZoneCorrupt!=corrupt || player.ZoneCrimson!=crimson ||
                player.ZoneUndergroundDesert!=desert || player.ZoneSandstorm!=sandstorm || Main.dayTime!=day ||
                Main.expertMode!=expert || Main.getGoodWorld!=good || WorldGen.Skyblock.lowTiles!=sky ||
                type==134 && QueenActive() || child.Token!=null && !CombatSelection.Valid(child,child.Session))return false;
            int seen=0;bool anyCorrupt=false;
            for(int i=0;i<Main.maxPlayers;i++)
            {
                var p=Main.player[i];if(p==null || !p.active)continue;
                if(seen>=Players.Count || Players.SlotAt(seen)!=i)return false;
                var area=Players[seen++];
                if(i!=target && Vector2.DistanceSquared(p.position,new Vector2(area.X,area.Y))>32*32)return false;
                anyCorrupt|=!p.dead && !p.ghost && (p.ZoneCorrupt || p.ZoneCrimson);
            }
            if(seen!=Players.Count || anyCorrupt!=AnyCorrupt)return false;
            if(type==117 && Main.wofNPCIndex!=(Neighbors.Length==0?-1:Neighbors[0].Identity.Slot))return false;
            if(type==412)
            {
                int peers=0;
                for(int i=0;i<Main.maxNPCs;i++)if(Main.npc[i]!=null && Main.npc[i].active && Main.npc[i].type==412)peers++;
                if(peers!=Neighbors.Length+1)return false;
            }
            foreach(var peer in Neighbors)
            {
                if(!CombatSelection.Valid(peer.Identity,peer.Identity.Session))return false;
                var npc=Main.npc[peer.Identity.Slot];
                if(type==117 ? npc.life!=peer.Life || npc.lifeMax!=peer.LifeMax :
                    Vector2.DistanceSquared(npc.position,peer.Position+age*peer.Velocity)>16*16 ||
                    Vector2.DistanceSquared(npc.velocity,peer.Velocity)>4)return false;
            }
            return true;
        }
    }
}
