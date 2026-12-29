using System;
using JueMingR.Platform.Combat;

namespace JueMingR.Features.Combat
{
    public sealed partial class RollingNpcPrediction
    {
        // Free-flight fallback only. The dedicated display owner alternates
        // actors, so keep one small raw observation per occupied slot. Never
        // use a predicted point (or another actor's velocity) as an observation.
        private struct FlightSample
        {
            internal NpcIdentity Identity;
            internal long Tick,Epoch;
            internal float X,Y,Vx,Vy,A0,Ax,Ay,Turn;
            internal int Width,Height,Style,Target,Direction,Life;
            internal bool NoTileCollide,Observed;
        }
        private FlightSample latestFlight;
        private FlightSample[] displayFlights;

        public void ForgetTrend(int slot)
        {
            if(latestFlight.Identity.Slot==slot)latestFlight=default(FlightSample);
            if(displayFlights!=null && slot>=0 && slot<displayFlights.Length)displayFlights[slot]=default(FlightSample);
        }

        private void ClearFlights()
        {
            latestFlight=default(FlightSample);
            if(displayFlights!=null)Array.Clear(displayFlights,0,displayFlights.Length);
        }

        private bool ObserveFlight(ref NpcMotionState n,long tick,long epoch)
        {
            int slot=n.Identity.Slot;
            if(slot<0 || slot>=NpcPredictionCache.Capacity || n.Identity.Token==null ||
                n.JustHit || n.CollideX || n.CollideY || n.Wet || n.Honey || n.Lava || n.Shimmer ||
                n.NetOffsetX!=0 || n.NetOffsetY!=0)
            {ForgetTrend(slot);return false;}
            if(DisplayOnly && displayFlights==null)displayFlights=new FlightSample[NpcPredictionCache.Capacity];
            var last=DisplayOnly?displayFlights[slot]:latestFlight;
            var sample=new FlightSample{Identity=n.Identity,Tick=tick,Epoch=epoch,X=n.X,Y=n.Y,Vx=n.Vx,Vy=n.Vy,A0=n.A0,
                Width=n.Width,Height=n.Height,Style=n.Style,Target=n.Target,Direction=n.Direction,Life=n.Life,NoTileCollide=n.NoTileCollide};
            long gap=tick-last.Tick;
            // Five updates is a normal display interval. Permit one missed
            // refresh, then start cold. Same-step demand growth can only reuse
            // a measured correction if the physical observation is identical.
            if(gap>=0 && gap<=10 && last.Identity.Equals(n.Identity) && last.Epoch==epoch &&
                last.Style==n.Style && last.Width==n.Width && last.Height==n.Height && last.A0==n.A0 &&
                last.Target==n.Target && last.Direction==n.Direction && last.Life==n.Life && last.NoTileCollide==n.NoTileCollide)
            {
                if(gap==0)
                {
                    if(last.X==n.X && last.Y==n.Y && last.Vx==n.Vx && last.Vy==n.Vy)sample=last;
                }
                else sample.Observed=MeasureFlight(ref sample,last,(int)gap);
            }
            if(DisplayOnly)displayFlights[slot]=sample;else latestFlight=sample;
            n.ObservedTurn=sample.Turn;n.ObservedAccelerationX=sample.Ax;n.ObservedAccelerationY=sample.Ay;
            return sample.Observed;
        }

        private static bool MeasureFlight(ref FlightSample n,FlightSample last,int gap)
        {
            float dx=n.Vx-last.Vx,dy=n.Vy-last.Vy;
            // Native movement uses the new velocity each step. Reject an
            // impulse or displacement inconsistent with that integrated
            // velocity interval. Allow small curvature and float rounding.
            float errorX=n.X-last.X-(last.Vx*gap+dx*(gap+1)*.5f);
            float errorY=n.Y-last.Y-(last.Vy*gap+dy*(gap+1)*.5f);
            float tolerance=.5f+.025f*gap*gap;
            if(errorX*errorX+errorY*errorY>tolerance*tolerance || dx*dx+dy*dy>.09f*gap*gap)return false;
            float dot=last.Vx*n.Vx+last.Vy*n.Vy,cross=last.Vx*n.Vy-last.Vy*n.Vx;
            if(dot<=0)return false;
            float turn=(float)Math.Atan2(cross,dot)/gap;
            if(Math.Abs(turn)>.12f)return false;
            float speed=(float)Math.Sqrt(n.Vx*n.Vx+n.Vy*n.Vy);
            float oldSpeed=(float)Math.Sqrt(last.Vx*last.Vx+last.Vy*last.Vy);
            if(Math.Min(speed,oldSpeed)<.25f)return false;
            // Rotate once and add only tangential acceleration. Using the
            // entire velocity delta as well would double-count the turn.
            float accel=Clamp((speed-oldSpeed)/gap,Math.Min(.2f,speed*.04f))/speed;
            n.Ax=n.Vx*accel;n.Ay=n.Vy*accel;n.Turn=Clamp(turn,.04f);
            return true;
        }
    }
}
