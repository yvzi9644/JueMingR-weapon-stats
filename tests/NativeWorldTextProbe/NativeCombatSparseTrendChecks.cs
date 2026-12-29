using System;
using System.IO;
using System.Reflection;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCombatSparseTrendChecks
    {
        private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        private static Vector2 Center(NpcTrajectory path,int step)=>new Vector2(path[step].Bounds.CenterX,path[step].Bounds.CenterY);

        internal static void Run(object context,string output)
        {
            typeof(NativeCombatProductionPredictionChecks).GetMethod("Initialize",Flags).Invoke(null,null);
            NativeCombatLiveContextChecks.FlightWorld();Main.Map=new Terraria.Map.WorldMap(400,240);
            Main.screenWidth=960;Main.screenHeight=640;Main.screenPosition=new Vector2(2720,2000);
            var p=Main.LocalPlayer;p.position=new Vector2(3140,2400-p.height);p.velocity=Vector2.Zero;
            p.ResetFallDamage();p.inventory[p.selectedItem].TurnToAir();
            var host=Get(context,"CombatObservation");var layer=Get(host,"LayerStatus");
            try
            {
                Set(host,"LayerStatus",Enum.Parse(layer.GetType(),"Ready"));
                Controlled(host);
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true,clearLine:false));
                using(var log=new StreamWriter(Path.Combine(output,"sparse-native.csv")))
                {
                    log.WriteLine("type,frame,tick,friendly,selected,quality,steps,vx,vy,error5,linear5,error12,linear12");
                    foreach(int type in new[]{363,603})NativeFlight(context,host,type,log);
                }
            }
            finally
            {
                NativeCombatObservationChecks.Save(host,new ObservationOptions());
                Set(host,"LayerStatus",layer);NPC.ClearAll();Projectile.ClearAll();
            }
        }
        private static void Controlled(object host)
        {
            var terrain=(IPredictionTerrain)Get(Get(host,"Prediction"),"Terrain");
            var owner=new RollingNpcPrediction{DisplayOnly=true};
            var a=new NpcMotionState{Identity=new NpcIdentity(1,new object(),2,1,363,363),Style=68,A0=1,X=3150,Y=2090,
                Width=22,Height=20,Life=5,LifeMax=5,Vx=3,NoGravity=true,NoTileCollide=true,Active=true,CanReceive=true,TimeLeft=750,
                Target=0,Direction=1,DirectionY=1,Health=new NpcHealthState{RealLife=-1}};
            var env=new PredictionEnvironment{PlayerX=3150,PlayerY=2360,PlayerWidth=20,PlayerHeight=40,WorldWidth=400,WorldHeight=240,WorldSurface=100};
            NpcTrajectory Sample(NpcMotionState state,long tick,int steps=24,long epoch=1,bool before=false)=>
                owner.Prepare(new[]{state},1,0,tick,steps,epoch,env,default(PredictionPlayerMotion),terrain,firstPlayerStepCompleted:before);
            var b=a;b.X+=16.5f;b.Vx=3.5f;
            var other=a;other.Identity=new NpcIdentity(1,new object(),3,1,363,363);other.Vx=-4;
            Require(Sample(a,100).Quality==PredictionQuality.LimitedObservation,"first observation lacks history");
            Sample(other,101);
            var path=Sample(b,105,6);
            Require(path.Quality==PredictionQuality.ObservedTrend && Math.Abs(path[1].Vx-3.6f)<.001f,"five real steps give +0.1, not +0.5 or a clamped +0.2");
            var full=Sample(b,105);Require(full[15].Vx>full[13].Vx,"bounded acceleration beyond twelve steps");
            for(int i=0;i<path.Count;i++)Require(full[i].Bounds.Equals(path[i].Bounds),"same-step growth does not integrate history twice");
            Require(ReferenceEquals(full,Sample(b,105)),"identical observation reuses publication");
            Sample(other,105);
            owner=new RollingNpcPrediction();Sample(a,100);
            var action=Sample(b,105,6,1,true);
            Require(action[1].Vx==path[1].Vx && action.SampleTick==105,"a second phase does not advance the interval");
            var turn=a;
            for(int i=1;i<=5;i++)
            {
                turn.Vx=3*(float)Math.Cos(i*.02);turn.Vy=3*(float)Math.Sin(i*.02);
                turn.X+=turn.Vx;turn.Y+=turn.Vy;
            }
            owner.Clear();Sample(a,100);var arc=Sample(turn,105);
            Require(Math.Abs(Math.Atan2(arc[1].Vy,arc[1].Vx)-.12)<.001 && arc[20].Vy>arc[13].Vy,"angular velocity is normalized by elapsed updates");
            void Reject(NpcMotionState next,string reason,long tick=105,long epoch=1)
            {owner.Clear();Sample(a,100);Require(Sample(next,tick,24,epoch).Quality==PredictionQuality.LimitedObservation,reason);}
            var invalid=b;invalid.Identity=new NpcIdentity(1,new object(),2,2,363,363);Reject(invalid,"slot reuse");
            invalid=b;invalid.X+=20;Reject(invalid,"step-sized teleport");
            invalid=b;invalid.Vx+=5;Reject(invalid,"impulse");
            invalid=b;invalid.CollideX=true;Reject(invalid,"collision");
            invalid=b;invalid.JustHit=true;Reject(invalid,"damage reaction");
            invalid=b;invalid.A0=2;Reject(invalid,"phase");
            invalid=b;invalid.NetOffsetX=1;Reject(invalid,"network interpolation");
            Reject(b,"epoch",105,2);Reject(b,"missing interval",115);
            owner.Clear();Sample(a,100);owner.ForgetTrend(2);
            Require(Sample(b,105).Quality==PredictionQuality.LimitedObservation,"network correction");
            owner=new RollingNpcPrediction{DisplayOnly=true};Sample(a,100);owner.Clear();
            Require(Sample(b,105).Quality==PredictionQuality.LimitedObservation,"OFF clears per-slot samples");
            Console.WriteLine("PASS sparse elapsed-turn and acceleration, interleaved owners, reentry, short hand, corrections and retirement");
        }

        private static void NativeFlight(object context,object host,int type,StreamWriter log)
        {
            NPC.ClearAll();Projectile.ClearAll();Main.dayTime=true;Main.rand=new Terraria.Utilities.UnifiedRandom(32791);
            var n=Main.npc[2]=new NPC();n.SetDefaults(type);n.whoAmI=2;n.active=true;n.target=0;
            n.Center=new Vector2(2930,2120);n.velocity=Vector2.Zero;
            var selection=Get(host,"Selection");var paths=new NpcTrajectory[201];var positions=new Vector2[201];
            int selected=0,first=-1,observed=0,changed=0,extra=0;double actual=0,linear=0,total12=0,straight12=0;
            var predictor=Activator.CreateInstance(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.NpcDisplayPredictor",true),true);
            var eligible=new bool[positions.Length];var marked=new bool[positions.Length];
            for(int i=0;i<positions.Length;i++)
            {
                NativeQuickItemChecks.BeginWorldStep();Main.EverLastingTicker++;
                NPC.UpdateProtectedSpawnSlots();NPC.ClearFoundActiveNPCs();NPC.UpdateFoundActiveNPCs();n.UpdateNPC(2);
                Require(n.active && n.type==type,"natural flight stays in the measured family");
                positions[i]=n.Center;Call(Get(context,"nativeNpcs"),"BeginTick");Call(host,"Update",(ulong)Main.GameUpdateCount);
                bool chosen=(bool)Get(selection,"HasTarget") && ReferenceEquals(((NpcIdentity)Get(selection,"Target")).Token,n);
                Require(!chosen || !n.friendly,"natural temporary protection remains authoritative");
                eligible[i]=!n.friendly;marked[i]=chosen;
                if(chosen)
                {
                    selected++;if(first<0)first=i;
                    if(i%5==0)
                    {
                        // Independent ordinary display reader. Never write this
                        // publication or a demand into the actual hand owner.
                        var id=(NpcIdentity)Get(selection,"Target");
                        var forecast=Call(predictor,"Predict",id,(long)Main.GameUpdateCount,48);
                        if(forecast!=null && ((NpcTrajectory)Get(forecast,"Path")).Quality==PredictionQuality.ObservedTrend)extra++;
                    }
                }
                var path=GetOptional(host,"DisplayPath") as NpcTrajectory;
                if(path!=null && path.SampleTick==Main.GameUpdateCount && path.Identity.Token==n)paths[i]=path;
                if(i<12)continue;
                var frozen=paths[i-12];if(frozen==null || frozen.Count<=12)continue;
                var velocity=new Vector2(frozen[0].Vx,frozen[0].Vy);
                float Error(int k,bool straight)=>Vector2.Distance(positions[i-12+k],straight?positions[i-12]+velocity*k:Center(frozen,k));
                log.WriteLine(string.Join(",",type,i-12,frozen.SampleTick,!eligible[i-12],marked[i-12],frozen.Quality,frozen.Count-1,velocity.X,velocity.Y,Error(5,false),Error(5,true),Error(12,false),Error(12,true)));
                if(frozen.Quality!=PredictionQuality.ObservedTrend)continue;
                observed++;total12+=Error(12,false);straight12+=Error(12,true);
                if(Vector2.Distance(Center(frozen,12),positions[i-12]+velocity*12)>.1f)
                {changed++;actual+=Error(5,false);linear+=Error(5,true);}
            }
            Console.WriteLine("SPARSE natural type="+type+" first="+first+" selected="+selected+" observed="+observed+" extra="+extra+" changed="+changed+" five-step errors="+actual+" straight="+linear+" twelve-step="+total12+" straight="+straight12);
            Require(first>=0 && selected>0 && observed>0 && changed>0 && extra>0,"real changing flight acquires actual sparse history in both owners");
            Require(actual<linear && total12<straight12,"measured motion beats the frozen straight baseline at five and twelve steps");
        }
    }
}
