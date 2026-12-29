using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Combat
{
    // One record per requested display slot. No samples from speculative
    // prediction, player input, repeated Draw or the before-NPC phase.
    internal struct CombatDisplayMotion
    {
        private long tick;
        private int style,life,target,width,height,direction,consistent;
        private float phase,bugMode;
        private Vector2 position,velocity;
        private bool moving,hadFuture,noTileCollide,noGravity;
        private int flightSpan;
        private long decisionTick,decisionSample;
        private FlightCondition decision;

        internal void Observe(NPC npc,long now)
        {
            bool fresh=life==0;
            bool same=life==npc.life && style==npc.aiStyle && target==npc.target &&
                width==npc.width && height==npc.height && phase==npc.ai[0] && (style!=115 || bugMode==npc.ai[2]) && direction==npc.direction &&
                noTileCollide==npc.noTileCollide && noGravity==npc.noGravity &&
                !npc.justHit && !npc.wet && !npc.collideX;
            if(now==tick && same && position==npc.position && velocity==npc.velocity)return;
            // Only a true next-world observation can corroborate a walk or
            // coast. A remote pose correction never counts as displacement.
            bool step=now==tick+1 && same && Vector2.DistanceSquared(npc.position-position,npc.velocity)<.25f &&
                Vector2.DistanceSquared(velocity,npc.velocity)<.04f && Vector2.Dot(velocity,npc.velocity)>0;
            consistent=step?Math.Min(consistent+1,8):0;
            if(!step){decisionTick=-1;decision=default(FlightCondition);}
            if(now!=tick && flightSpan>0)flightSpan+=2;
            if(!fresh && (now!=tick+1 || npc.justHit || npc.collideX || npc.wet ||
                Vector2.DistanceSquared(npc.position-position,npc.velocity)>4))flightSpan=0;
            moving=fresh || step || now==tick+1 && same && velocity==npc.velocity && position==npc.position && hadFuture;
            tick=now;style=npc.aiStyle;life=npc.life;target=npc.target;phase=npc.ai[0];bugMode=npc.ai[2];
            width=npc.width;height=npc.height;direction=npc.direction;
            noTileCollide=npc.noTileCollide;noGravity=npc.noGravity;
            position=npc.position;velocity=npc.velocity;hadFuture=false;
        }

        private const int WalkSpan=NpcPredictionCache.Horizon-HostCombatObservation.DisplayMaximumAge;
        private bool Walk(NPC npc)
        {
            // AI 115 uses explicit vertical impulses even while walking,
            // so its noGravity flag does not distinguish the two modes.
            return (style==3 && !noGravity || style==115 && bugMode==1) &&
                !npc.justHit && !npc.wet && !npc.collideX && !npc.confused &&
                !noTileCollide && velocity.Y==0 && velocity.X*direction>0;
        }
        private bool Flying(NPC npc)
        {
            return (style==64 || style==65 || style==115 && npc.ai[2]==0) &&
                !npc.justHit && !npc.collideY && !npc.collideX && !npc.wet;
        }

        // Keep some known future in reserve instead of exposing a fixed
        // absolute stop until it is consumed. Leave hard stops intact. As
        // the random boundary approaches, smoothly trade the last part of
        // this reserve for the decaying contribution of observed momentum.
        internal int Prepare(NPC npc,ref CombatDisplayRoute route,ref FlightCondition flight)
        {
            var path=route.Path;
            int age=path==null?0:(int)(tick-path.SampleTick);
            int remaining=route.Last-age;
            if(style==3 && Walk(npc) && consistent>=2 && path!=null)
            {
                int last=age;
                var start=path[age].Bounds;
                for(int i=age+1;i<path.Count && i<=age+WalkSpan;i++)
                {
                    var point=path[i];
                    if(point.NewSegment || point.Wet || point.Phase!=phase || point.NoTileCollide ||
                        point.Vy!=0 || Math.Abs(point.Bounds.Y-start.Y)>.5f ||
                        point.Vx*direction<=0 || Math.Abs(point.Vx-velocity.X)>.45f)break;
                    last=i;
                }
                if(last>route.Last){route.Last=last;route.Confidence=.6f;}
                if(last==age+WalkSpan)route.Last=last;
                // Never bridge an incomplete movement premise, a change in
                // modelled motion or a new stop with a flat extrapolation.
                if(last==path.Count-1 && last==route.Last && last-age>=4 && path.Stop==PredictionStop.None &&
                    path.Strategy!=PredictionStrategy.SegmentedTrend && Math.Abs(velocity.X)<=3 && CombatPredictionWork.TryContinue())
                    return WalkSpan-(last-age);
                return 0;
            }
            bool walkingBug=style==115 && Walk(npc);
            if(!Flying(npc) && !walkingBug)return 0;
            bool roll=Main.netMode!=1 && npc.localAI[0]==remaining+1 &&
                (path!=null?path.Stop==PredictionStop.RandomDecision:tick==decisionTick && decision.Current(npc,tick-decisionSample));
            // A liquid takeoff is a different random stop. Do not bridge
            // a departure, fall or direction change as a grounded motor.
            if(roll && walkingBug && remaining>0)
            {
                var end=path[route.Last];
                if(end.Wet || end.Vy!=0 || end.Vx*direction<=0 || end.Bounds.Y!=position.Y)return 0;
            }
            if(roll && remaining>0){decisionTick=tick+remaining;decisionSample=path.SampleTick;decision=flight;}
            if(roll && path==null)flight=decision;
            if(path==null && !roll)return 0;
            // A moving peer can make a future avoidance pulse undecidable.
            // Ease toward that boundary from inside the validated prefix,
            // never continue across it on the strength of a motor timer.
            // The optional suffix can cross only pulses with known
            // clearance. Otherwise spread the available lead over the
            // countdown rather than parking on its last safe point.
            bool clear=roll && flight.ClearForCoast(npc,remaining+24);
            int span=roll && !clear?
                ((int)npc.localAI[1]<=remaining?Math.Min(remaining,4+remaining*2/3):
                    Math.Min((int)npc.localAI[1],9+remaining/2)):
                path!=null && path.Stop!=PredictionStop.None && !roll?
                Math.Min(remaining,4+remaining*2/3):
                Math.Min(104,Main.netMode==1?104:24+Math.Max(0,(int)npc.localAI[0]-1)*2/3);
            if(flightSpan>0)span=Math.Min(span,flightSpan);
            if(remaining>span){route.Last=age+span;return 0;}
            if(!roll || consistent<2 || velocity.LengthSquared()<.04f || velocity.LengthSquared()>16)return 0;
            return Math.Max(0,span-remaining);
        }

        internal void Commit(NPC npc,CombatDisplayRoute route)
        {
            var path=route.Path;
            hadFuture=path!=null && route.Last>tick-path.SampleTick &&
                (path.Stop==PredictionStop.None || path.Strategy==PredictionStrategy.SegmentedTrend &&
                    path.Stop==PredictionStop.UnsupportedMechanism);
            if((Flying(npc) || style==115 && Walk(npc)) && path!=null && !path.BudgetPaused)
                flightSpan=Math.Max(12,(int)(path.SampleTick+route.Last-tick));
        }

        // Only inspect newly entered columns, not a terrain simulation for
        // every sample. Include the forward tile used by obstacle decisions.
        // Unknown sections, slopes, platforms, wet cells and gaps all end
        // this cheap horizontal continuation before the obstruction.
        private static bool Flat(int x,int top,int floor)
        {
            if(!WorldTileKnowledge.RegionKnown(x,top,x+1,floor+1))return false;
            for(int y=top;y<=floor;y++)
            {
                var tile=Main.tile[x,y];
                if(tile==null || tile.liquid!=0)return false;
                bool active=tile.active() && !tile.inActive();
                if(y==floor)
                    return active && Main.tileSolid[tile.type] && !Main.tileSolidTop[tile.type] &&
                        !tile.halfBrick() && tile.slope()==0 && tile.type!=314;
                if(active && (Main.tileSolid[tile.type] || Main.tileSolidTop[tile.type]))return false;
            }
            return false;
        }

        internal int AppendWalk(NPC npc,ref NpcMotionState state,NpcTrajectoryPoint[] points,int start,int steps,out Player player)
        {
            player=null;
            if(height>96 || width>96 || Math.Abs(state.Vx)>3)return 0;
            var e=new PredictionEnvironment();
            if(style==3)
            {
                if(target<0 || target>=Main.maxPlayers)return 0;
                player=Main.player[target];
                if(player==null || !player.active || player.dead || player.ghost)return 0;
                e.PlayerX=player.Center.X;e.PlayerY=player.Center.Y;e.Expert=Main.expertMode;e.Remix=Main.remixWorld;
            }
            int floor=(int)Math.Round((state.Y+height)/16f),top=(int)Math.Floor(state.Y/16f);
            if(Math.Abs(floor*16-state.Y-height)>.1f)return 0;
            state.Style=style;state.Scale=npc.scale;state.Life=life;state.LifeMax=npc.lifeMax;
            state.Direction=direction;state.SpriteDirection=npc.spriteDirection;
            state.A1=npc.ai[1];state.A2=npc.ai[2];state.A3=npc.ai[3];
            int column=direction>0?(int)(state.X/16):(int)((state.X+width)/16);
            for(int i=1;i<=steps;i++)
            {
                // With no validated model use only a measured velocity
                // vector under pressure, never restart prediction work.
                if(style==115)
                {
                    // Conditional continuation of the current walking mode.
                    // The common ground check below absorbs its vertical
                    // impulse. Never invent a takeoff or a future angle.
                    state.Vx+=(direction-state.Vx)*.05f;
                    state.X+=state.Vx;
                }
                else if(start==0)state.X+=state.Vx;
                else if(!NpcMotion.StepDisplayWalk(ref state,ref e))return i-1;
                if(Math.Abs(state.Vx-velocity.X)>.45f ||
                    player!=null && (e.PlayerX-state.Bounds.CenterX)*direction<width/2f)return i-1;
                int edge=(int)Math.Floor((state.X+(direction>0?width:0))/16)+direction;
                while((edge-column)*direction>=0)
                {
                    if(!Flat(column,top,floor))return i-1;
                    column+=direction;
                }
                points[start+i]=new NpcTrajectoryPoint(start+i,state);
            }
            return steps;
        }

        // Under action pressure show a short velocity vector for a continuing
        // free mover. A first observation or a one-frame correction
        // may repeat the same pose and velocity. Do not reuse the old path.
        internal int DirectionSteps(NPC npc,CombatBossRoster roster)
        {
            if(!moving || !npc.active || npc.life<=0 || npc.collideX || npc.justHit || npc.wet ||
                !(velocity.LengthSquared()>=.01f && velocity.LengthSquared()<=256))return 0;
            if(Walk(npc))return Math.Min(8,(int)(32/velocity.Length()));
            if(Flying(npc))
            {
                int steps=Math.Min(8,(int)(32/velocity.Length()));
                if(npc.type==677 || style==65 && npc.localAI[1]<steps && !roster.ClearForPulse(npc,steps))
                    steps=Math.Min(steps,(int)npc.localAI[1]);
                return steps;
            }
            if(npc.collideY || FlightCondition.Modeled(npc) ||
                !npc.noGravity && !(style==2 && NpcMotion.KnownEye(npc.type)))return 0;
            return Math.Min(8,(int)(32/velocity.Length()));
        }

        // This is the same light presentation guard for both kinds of tangent.
        // One swept box, never a per-step terrain simulation or a world scan.
        internal static bool Clear(NPC npc,Vector2 from,Vector2 delta)
        {
            if(npc.noTileCollide)return true;
            int left=(int)Math.Floor((from.X+Math.Min(0,delta.X))/16);
            int right=(int)Math.Ceiling((from.X+npc.width+Math.Max(0,delta.X))/16);
            int top=(int)Math.Floor((from.Y+Math.Min(0,delta.Y))/16);
            int bottom=(int)Math.Ceiling((from.Y+npc.height+Math.Max(0,delta.Y))/16);
            if((right-left)*(bottom-top)>64 || !WorldTileKnowledge.RegionKnown(left,top,right,bottom))return false;
            for(int x=left;x<right;x++)for(int y=top;y<bottom;y++)
            {
                var tile=Main.tile[x,y];
                if(tile==null || tile.liquid!=0 || tile.active() && !tile.inActive() &&
                    (Main.tileSolid[tile.type] || Main.tileSolidTop[tile.type]))return false;
            }
            return true;
        }
    }
}
