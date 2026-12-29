using System;
using JueMingR.Platform.Combat;

namespace JueMingR.Features.Combat
{
    // Simulate the choice already written by AI. A new motor roll on the
    // authority is a hard boundary. A receiving client keeps the synchronized
    // choice until another message, never a locally invented random sample.
    internal static class NpcFlyingCritterMotion
    {
        internal static bool Known(int style,int type)
        {
            switch(style)
            {
                case 64:return type==355 || type==358 || type==654 || type==677;
                case 65:return type==356 || type==444 || type==653 || type==661;
                case 112:return type>=583 && type<=585;
                case 114:return type>=595 && type<=601;
                case 115:return type==604 || type==605 || type==669;
                default:return false;
            }
        }

        internal static bool Step(ref NpcMotionState n,PredictionEnvironment e,IPredictionTerrain terrain,int elapsed,out PredictionStop stop)
        {
            stop=PredictionStop.MissingDependency;
            if(terrain==null || n.Style!=115 && (n.Style!=64 || n.EffectiveType==677) && e.FlightNeighbors==null)return false;
            stop=PredictionStop.None;
            if(n.Style==112)return Fairy(ref n,e,terrain,elapsed,out stop);
            if(n.Style==114)return Dragonfly(ref n,e,terrain,elapsed,out stop);
            if(!e.Multiplayer && --n.L0<=0){stop=PredictionStop.RandomDecision;return false;}
            if(n.Style==115)return Ladybug(ref n,e,terrain,out stop);
            if(n.A3<=0){stop=PredictionStop.MissingDependency;return false;}
            n.Scale=n.A3;
            if(n.EffectiveType==661)
            {
                if(n.Target!=e.PlayerIndex || n.Target<0 || n.Target>=255 || n.TrackingKind>=2)
                {stop=PredictionStop.MissingDependency;return false;}
                bool leaving=!e.Remix && !e.FlightTargetHallow;
                bool fade=leaving || Distance(n.Bounds.CenterX-e.PlayerX,n.Bounds.CenterY-e.PlayerY)>=300;
                n.A2=Math.Max(0,Math.Min(leaving?60:50,n.A2+(fade?1:-1)));
                if(n.A2>=60){stop=PredictionStop.Despawn;return false;}
                n.Health.DontTakeDamage=n.A2>=(leaving?30:25);
                n.CanReceive=!n.Health.DontTakeDamage && !n.Friendly && !n.Health.Immortal;
            }
            // Shimmerfly avoids before smoothing, butterflies afterwards.
            // Firefly light-emission clocks do not change either motor.
            if(n.EffectiveType==677 && !Shimmer(ref n,e,elapsed,out stop))return false;
            int inertia=n.Style==64?80:60;
            n.Vx=(n.Vx*(inertia-1)+n.A0)/inertia;
            n.Vy=(n.Vy*(inertia-1)+n.A1)/inertia;
            if(!Clearance(ref n,e,terrain,out stop))return false;
            if(n.Style==65 && !Avoid(ref n,e,elapsed,false,out stop))return false;
            if(n.CollideX)
            {
                n.A0=n.Vx<0?Math.Abs(n.A0):-Math.Abs(n.A0);
                n.Vx*=-.2f;
            }
            if(n.Vx!=0)n.Direction=n.Vx>0?1:-1;
            return true;
        }

        private static bool Shimmer(ref NpcMotionState n,PredictionEnvironment e,int elapsed,out PredictionStop stop)
        {
            stop=PredictionStop.None;
            int x=(int)n.Bounds.CenterX/16,y=(int)n.Bounds.CenterY/16;
            bool edge=x<40 || x>e.WorldWidth-40 || y<40 || y>e.WorldHeight-40;
            if(x<40)n.A0=Math.Min(3,n.A0+.5f);else if(x>e.WorldWidth-40)n.A0=Math.Max(-3,n.A0-.5f);
            if(y<40){n.A1+=.5f;if(n.A1>3)n.Vy=3;}else if(y>e.WorldHeight-40)n.A1=Math.Max(-3,n.A1-.5f);
            if(!edge)return Avoid(ref n,e,elapsed,true,out stop);
            if(n.L1>0)n.L1--;
            return true;
        }

        // The downward scan is per cell. Two occupied rows flip a butterfly's
        // goal twice and damp twice. The upward check instead looks for
        // support within 30 tiles. Only a ladybug counts liquid here.
        private static bool Clearance(ref NpcMotionState n,PredictionEnvironment e,IPredictionTerrain terrain,out PredictionStop stop)
        {
            stop=PredictionStop.None;
            int x=(int)n.Bounds.CenterX/16,y=(int)n.Bounds.CenterY/16;
            bool dragon=n.Style==114;
            int rows=n.Style==65 || dragon?3:4;
            if(n.Vy>0 || dragon)for(int j=y;j<y+rows;j++)
            {
                if(n.Style==64 && (x<2 || x>=e.WorldWidth-2 || j<2 || j>=e.WorldHeight-2))continue;
                if(!terrain.Tile(x,j,out var tile,out stop))return false;
                if(!tile.Solid && tile.Liquid==0)continue;
                if(n.Vy>0)n.Vy*=.9f;
                if(dragon)n.Vy-=.2f;else Flip(ref n);
            }
            if(n.Vy>=0)return true;
            for(int j=y;j<y+30;j++)
            {
                if(n.Style==64 && (x<2 || x>=e.WorldWidth-2 || j<2 || j>=e.WorldHeight-2))continue;
                if(!terrain.Tile(x,j,out var tile,out stop))return false;
                if(tile.Solid || n.Style==115 && tile.Liquid>0)return true;
            }
            if(!dragon)Flip(ref n);
            n.Vy*=.9f;
            return true;
        }

        private static void Flip(ref NpcMotionState n)
        {if(n.Style==115)n.A0=-n.A0;else n.A1=-n.A1;}

        private static bool Ladybug(ref NpcMotionState n,PredictionEnvironment e,IPredictionTerrain terrain,out PredictionStop stop)
        {
            stop=PredictionStop.None;
            if(n.A1<=0){stop=PredictionStop.MissingDependency;return false;}
            n.Scale=n.A1;
            if(n.A2==0)
            {
                n.Vx+=((float)Math.Cos(n.A0)+e.WindTarget*.8f-n.Vx)*.0125f;
                n.Vy+=((float)Math.Sin(n.A0)-n.Vy)*.0125f;
                if(!Clearance(ref n,e,terrain,out stop))return false;
                if(n.CollideX){n.A0=-n.A0+(float)Math.PI;n.Vx*=-.2f;}
            }
            else if(n.Vy!=0)
            {
                if(n.Vy>0)
                {
                    int x=(int)n.Bounds.CenterX/16+n.Direction,y=(int)n.Bounds.CenterY/16;
                    for(int j=y;j<y+4;j++)
                    {
                        if(!terrain.Tile(x,j,out var tile,out stop))return false;
                        // Native picks a fresh takeoff angle on this branch,
                        // even on a client. Do not continue a walking arc.
                        if(tile.Liquid>0){stop=PredictionStop.RandomDecision;return false;}
                    }
                }
                n.Vx*=.98f;n.Vy+=(2-n.Vy)*.005f;
            }
            else
            {
                n.Vx+=(n.Direction-n.Vx)*.05f;n.Vy+=.2f;
                if(n.CollideX)n.Vx*=-.2f;
            }
            n.Direction=n.Vx>0?1:-1;
            return true;
        }

        private static bool Dragonfly(ref NpcMotionState n,PredictionEnvironment e,IPredictionTerrain terrain,int elapsed,out PredictionStop stop)
        {
            stop=PredictionStop.RandomDecision;
            if(!e.Multiplayer && n.L0==0)return false;
            if(n.A0==0)
            {
                // Each tick samples 60 + Next(60), so no launch is possible
                // until the clock reaches 60. Do not consume that RNG.
                if(!e.Multiplayer && ++n.A1>=60)return false;
                n.Vx*=.94f;n.Vy*=.94f;
            }
            else if(n.A0==1)
            {
                int duration=Distance(n.Bounds.CenterX-n.A2,n.Bounds.CenterY-n.A3)>112?200:4;
                if(++n.A1>=duration)n.A0=n.A1=0;
                if(!Clearance(ref n,e,terrain,out stop))return false;
            }
            else{stop=PredictionStop.PhaseBoundary;return false;}
            if(n.Vx!=0)n.Direction=n.Vx>0?1:-1;
            if(n.Wet)n.Vy=-3;
            return Avoid(ref n,e,elapsed,true,out stop);
        }

        private static float Distance(float x,float y){return (float)Math.Sqrt(x*x+y*y);}
        private static bool Flee(float x,float y,MotionRect body,float radius,ref float sx,ref float sy,ref int count)
        {
            float dx=x-Math.Max((int)body.X,Math.Min((int)body.X+body.Width,x));
            float dy=y-Math.Max((int)body.Y,Math.Min((int)body.Y+body.Height,y));
            if(dx*dx+dy*dy>radius*radius)return true;
            dx=x-body.CenterX;dy=y-body.CenterY;
            float length=Distance(dx,dy);if(!(length>0))return false;
            float inverse=1/length;sx+=dx*inverse;sy+=dy*inverse;count++;
            return true;
        }

        // Lower slots have already moved when this pulse executes. A nearby
        // moving neighbor beyond the observed short prefix needs resampling.
        private static bool Neighbor(ref NpcMotionState n,PredictionEnvironment e,int index,int elapsed,out MotionRect body)
        {
            var peer=e.FlightNeighbors[index];body=peer.Area;
            int age=elapsed-(peer.Id.Slot>n.Identity.Slot?1:0);
            body.X+=peer.Vx*age;body.Y+=peer.Vy*age;
            if(age<=12 || peer.Vx==0 && peer.Vy==0)return true;
            return Math.Abs(n.Bounds.CenterX-body.CenterX)>body.Width/2+160 || Math.Abs(n.Bounds.CenterY-body.CenterY)>body.Height/2+160;
        }

        private static bool Avoid(ref NpcMotionState n,PredictionEnvironment e,int elapsed,bool players,out PredictionStop stop)
        {
            stop=PredictionStop.None;
            if(n.L1>0){n.L1--;return true;}
            n.L1=n.EffectiveType==661?10:15;
            float x=n.Bounds.CenterX,y=n.Bounds.CenterY,sx=0,sy=0;int count=0;
            stop=PredictionStop.MissingDependency;
            for(int i=0;i<e.FlightNeighbors.Count;i++)
            {
                if(!Neighbor(ref n,e,i,elapsed,out var area) || !Flee(x,y,area,100,ref sx,ref sy,ref count))return false;
            }
            if(players)
            {
                if(e.Players==null || !e.Players.SearchCaptured)return false;
                for(int i=0;i<e.Players.Count;i++)
                {
                    var area=e.Players.SearchAreaAt(i);
                    if(e.PlayerTimelineActive && e.Players.SlotAt(i)==e.PlayerIndex)
                        area=new MotionRect(e.PlayerX-e.PlayerWidth/2,e.PlayerY-e.PlayerHeight/2,e.PlayerWidth,e.PlayerHeight);
                    if(!Flee(x,y,area,150,ref sx,ref sy,ref count))return false;
                }
            }
            stop=PredictionStop.None;
            if(count==0)
            {
                // A random cattail search only changes the anchor. During
                // rest it cannot change movement before the next launch.
                if(!e.Multiplayer && n.Style==114 && n.A0==1 && Distance(x-n.A2,y-n.A3)<16)
                {stop=PredictionStop.RandomDecision;return false;}
                return true;
            }
            float reciprocal=1f/count;
            sx*=reciprocal*2;sy*=reciprocal*2;
            n.Vx+=sx;n.Vy+=sy;
            int cap=n.EffectiveType==677?8:16;float speed=Distance(n.Vx,n.Vy);
            if(speed>cap){n.Vx=n.Vx/speed*cap;n.Vy=n.Vy/speed*cap;}
            if(n.Style==114){n.A0=1;n.A1=-10;n.A2=x+sx*10;n.A3=y+sy*10;}
            if(n.EffectiveType==677)n.L0=10;
            return true;
        }

        // Only phases 0 (hover) and 1 (flee) are receivers. Treasure search,
        // guidance, circling and departure set dontTakeDamage in the original.
        private static bool Fairy(ref NpcMotionState n,PredictionEnvironment e,IPredictionTerrain terrain,int elapsed,out PredictionStop stop)
        {
            stop=PredictionStop.None;
            if(n.A2!=0 && n.A2!=1){stop=PredictionStop.PhaseBoundary;return false;}
            n.NoTileCollide=false;n.Health.LavaImmune=false;
            if(n.A2==0)
            {
                if(n.L0==0){stop=PredictionStop.RandomDecision;return false;}
                if(n.A0==0 && n.A1==0){n.A0=n.Bounds.CenterX;n.A1=n.Bounds.CenterY;}
                float dx=n.A0-n.Bounds.CenterX,dy=n.A1-n.Bounds.CenterY;
                if(Distance(dx,dy)>20)
                {
                    n.Vx+=dx>0?.04f:-.04f;n.Vy+=dy>0?.04f:-.04f;
                    if(Math.Abs(n.Vy)>2)n.Vy*=.95f;
                }
                NpcTargeting.Face(ref n,ref e);
                if(!e.PlayerDead && Distance(e.PlayerX-n.Bounds.CenterX,e.PlayerY-n.Bounds.CenterY)<250)
                {
                    n.A2=1;n.A3=0;n.Direction=e.PlayerX>n.Bounds.CenterX?-1:1;
                    if(n.Vx*n.Direction<0)n.Vx=n.Direction*2;
                }
            }
            else
            {
                if(n.CollideX){n.Direction*=-1;n.Vx=n.Direction*2;}
                if(n.CollideY)n.Vy=n.OldVy>0?1:-1;
                if(Math.Sign(n.Vx)!=n.Direction || Math.Abs(n.Vx)<4.5f)
                {
                    n.Vx+=n.Direction*.04f;
                    if(n.Vx*n.Direction<0)n.Vx+=n.Direction*(Math.Abs(n.Vx)>4.5f?.4f:.2f);
                    else if(Math.Abs(n.Vx)>4.5f)n.Vx=n.Direction*4.5f;
                }
                int left=(int)(n.X+(int)n.Width/2)/16-(n.Direction<0?20:0);
                int bottom=(int)(n.Y+n.Height)/16,depth=8;
                for(int x=left;x<=left+20 && depth>=5;x++)
                for(int j=0;j<depth;j++)
                {
                    if(!terrain.Tile(x,bottom+j,out var tile,out stop))return false;
                    if(tile.Solid || tile.Liquid>0){depth=j;break;}
                }
                n.Vy+=depth==8?.05f:-.2f;
                if(depth<5)n.Vy-=.3f;
                n.Vy=Math.Max(-5,Math.Min(3,n.Vy));
            }
            n.Health.DontTakeDamage=false;n.CanReceive=!n.Friendly && !n.Health.Immortal;
            for(int i=0;i<e.FlightNeighbors.Count;i++)
            {
                if(!Neighbor(ref n,e,i,elapsed,out var area)){stop=PredictionStop.MissingDependency;return false;}
                if(Math.Abs(n.X-area.X)+Math.Abs(n.Y-area.Y)<n.Width*1.5f)n.Vy+=n.Y<area.Y?-.05f:.05f;
            }
            n.Direction=n.Vx>=0?1:-1;n.SpriteDirection=-n.Direction;
            return true;
        }
    }
}
