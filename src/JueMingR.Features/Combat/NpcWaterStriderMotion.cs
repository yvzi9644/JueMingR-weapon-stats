using System;
using JueMingR.Platform.Combat;

namespace JueMingR.Features.Combat
{
    internal static class NpcWaterStriderMotion
    {
        internal static bool Known(int style,int type)
        {return style==116 && (type==612 || type==613);}

        internal static bool Step(ref NpcMotionState n,PredictionEnvironment e,IPredictionTerrain terrain,out PredictionStop stop)
        {
            if(terrain==null || e.WorldWidth<=0 || e.WorldHeight<=0)
            {stop=PredictionStop.MissingDependency;return false;}
            var box=n.Bounds;
            if(!NpcAquaticActionMotion.WaterLineAt((int)(box.CenterX/16),(int)(box.CenterY/16),e,terrain,out var found,out var line,out stop))return false;
            // AI_116 corrects Bottom.Y - 1 before gravity. Keep the shared
            // old-wet gravity and collision steps even while skimming a pool.
            bool surface=false;
            if(found)
            {
                float bottom=n.Y+n.Height-1;
                if(box.CenterY>line)
                {
                    n.Vy=Math.Max(-4,n.Vy-.8f);
                    if(bottom+n.Vy<line)n.Vy=line-bottom;
                }
                else
                {
                    n.Vy=Math.Min(n.Vy,line-bottom);
                    surface=true;
                }
            }
            else if(n.Wet)n.Vy-=.3f;
            if((int)n.A0!=0)return true;
            n.A1++;
            n.Vx*=.9f;
            if(n.Vy==0)n.Vx*=.6f;
            // Every eligible update redraws its threshold. Stop before the
            // earliest possible impulse. An airborne dry jump is ineligible
            // even if its observed clock has already passed that threshold.
            bool water=n.Wet || surface;
            if((water || n.Vy==0) && n.A1>=(water?120:60))
            {stop=PredictionStop.RandomDecision;return false;}
            return true;
        }
    }
}
