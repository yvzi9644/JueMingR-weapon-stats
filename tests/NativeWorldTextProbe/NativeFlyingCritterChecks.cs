using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Freeze real publications before advancing the original actor. The
    // production game-thread budget may shorten the path. A separate caller
    // with the exact same inputs also measures the model's complete prefix.
    internal static class NativeFlyingCritterChecks
    {
        private const BindingFlags Flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        private const int LastCapture=170,Horizon=120;
        private static readonly int[] Types={356,444,653,661,355,358,654,677,595,596,597,598,599,600,601,604,605,669,583,584,585,2,48};
        private static string F(float value){return value.ToString("R",CultureInfo.InvariantCulture);}
        private static Vector2 Center(NpcTrajectory path,int step)
        {var box=path[step].Bounds;return new Vector2(box.CenterX,box.CenterY);}

        internal static void Run(object context,string output)
        {
            Program.RequireOriginalGame(typeof(Main).Assembly);
            typeof(NativeCombatProductionPredictionChecks).GetMethod("Initialize",Flags).Invoke(null,null);
            NativeCombatLiveContextChecks.FlightWorld();Main.Map=new Terraria.Map.WorldMap(400,240);
            Main.screenWidth=960;Main.screenHeight=640;Main.screenPosition=new Vector2(2720,2000);
            var p=Main.LocalPlayer;p.position=new Vector2(3140,2400-p.height);p.velocity=Vector2.Zero;
            p.ResetFallDamage();p.inventory[p.selectedItem].TurnToAir();p.ZoneHallow=true;
            var host=Get(context,"CombatObservation");
            Set(host,"LayerStatus",Enum.Parse(Get(host,"LayerStatus").GetType(),"Ready"));
            var sink=new Harmony("JueMingR.Tests.FlyingCritterAchievements");
            // Keep Fairy AI intact. Only the absent native account's
            // achievement delivery is suppressed in this disposable scene.
            sink.Patch(typeof(Terraria.GameContent.Achievements.AchievementsHelper).GetMethod("HandleSpecialEvent",Flags),
                prefix:new HarmonyMethod(typeof(NativeCombatProductionPredictionChecks).GetMethod("Skip",Flags)));
            try
            {
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true,clearLine:false));
                using(var csv=new StreamWriter(Path.Combine(output,"flying-critters.csv")))
                {
                    csv.WriteLine("type,scene,samples,published,sharedLongest,extraLongest,compared,maxPixels,randomCuts");
                    foreach(int type in Types)
                    {
                        int measured=Scene(context,host,type,0,csv,output)+Scene(context,host,type,1,csv,output);
                        Require(measured>0,"Real single-target route required for "+type);
                    }
                    Scene(context,host,356,16,csv,output);
                }
                Boundaries(host);
                Console.WriteLine("PASS 21 flying critters and two controls, original updates, turns, liquid, unknown terrain, client rolls and avoidance");
            }
            finally{sink.UnpatchAll(sink.Id);NativeCombatObservationChecks.Save(host,new ObservationOptions());}
        }

        private static int Scene(object context,object host,int type,int scene,StreamWriter csv,string output)
        {
            NPC.ClearAll();Projectile.ClearAll();Main.dayTime=type==356 || type==444 || type>=595 && type<=605 || type==669;
            Main.rand=new UnifiedRandom(1870+scene);
            var n=Main.npc[2]=new NPC();n.SetDefaults(type);n.whoAmI=2;n.active=true;n.target=0;
            n.Center=new Vector2(3310,scene==0?2220:scene==16?2250:2364);n.velocity=Vector2.Zero;
            var predictor=Activator.CreateInstance(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.NpcDisplayPredictor",true),true);
            var sel=Get(host,"Selection");var routes=Get(host,"Routes");
            var actual=new Vector2[LastCapture+Horizon+1];
            var frozen=new List<(int Frame,NpcTrajectory Path,int Last)>();
            int samples=0,published=0,shared=0,extra=0,random=0;
            NpcTrajectory turn=null;
            for(int frame=0;frame<actual.Length;frame++)
            {
                NativeQuickItemChecks.BeginWorldStep();Main.EverLastingTicker++;NPC.UpdateProtectedSpawnSlots();
                NPC.ClearFoundActiveNPCs();NPC.UpdateFoundActiveNPCs();n.UpdateNPC(2);
                Require(n.active,"Original reference retired early "+type+" at "+frame);
                actual[frame]=n.Center;
                if(frame>LastCapture)continue;
                Call(Get(context,"nativeNpcs"),"BeginTick");Call(host,"Update",(ulong)Main.GameUpdateCount);
                if(!(bool)Get(sel,"HasTarget"))continue;
                var id=(NpcIdentity)Get(sel,"Target");
                Require(ReferenceEquals(id.Token,n),"Actual receiver identity");samples++;
                var path=GetOptional(host,"DisplayPath") as NpcTrajectory;
                if(path!=null && path.SampleTick==Main.GameUpdateCount)
                {
                    Require(path.Identity.Equals(id) && (int)Get(routes,"Count")==1,"Selected actor must own the current publication");
                    var route=Call(routes,"Read",0);int last=(int)Get(route,"Last");
                    var visiblePath=(NpcTrajectory)Get(route,"Path");
                    Require(last>0 && last<=Horizon && path.Quality==PredictionQuality.StructuredApproximation,"Only a modeled publication qualifies");
                    // A visual coast has no predicted random goal. Keep the
                    // full original-model comparison and additionally verify
                    // the exact splice plus damping in the rendered values.
                    if((bool)Get(route,"Tangent"))
                    {
                        int join=(int)Get(route,"TangentFrom");
                        Require(ReferenceEquals(path,Get(route,"Source")) && !ReferenceEquals(path,visiblePath) &&
                            path.Stop==PredictionStop.RandomDecision && join==path.Count-1 && last>join && last-join<=24 &&
                            visiblePath.Quality==PredictionQuality.LimitedObservation,"only the visual continuation crosses a motor choice");
                        for(int j=0;j<=join;j++)Require(Center(path,j)==Center(visiblePath,j),"unchanged modeled prefix");
                        float inertia=n.aiStyle==65?59f/60:79f/80;
                        for(int j=join+1;j<=last;j++)
                        {
                            var before=visiblePath[j-1];var after=visiblePath[j];
                            // Compare stored single-precision components on
                            // x86, not unrounded arithmetic register values.
                            var expected=n.aiStyle==115 && n.ai[2]==1?
                                new Vector2(before.Vx+(n.direction-before.Vx)*.05f,0):
                                new Vector2(before.Vx*inertia,before.Vy*inertia);
                            var next=new Vector2(before.Bounds.X+expected.X,before.Bounds.Y+expected.Y);
                            Require(new Vector2(after.Vx,after.Vy)==expected && new Vector2(after.Bounds.X,after.Bounds.Y)==next,
                                "only current grounded or inertial movement survives the random boundary "+type+" at "+frame+"+"+j);
                        }
                    }
                    else Require(ReferenceEquals(path,visiblePath),"ordinary display retains the selected model");
                    frozen.Add((frame,path,path.Count-1));published++;shared=Math.Max(shared,last);
                }
                if(frame%5!=0)continue;
                var f=Call(predictor,"Predict",id,(long)Main.GameUpdateCount,Horizon);
                if(f==null)continue;
                path=(NpcTrajectory)Get(f,"Path");int visible=(int)Get(f,"VisibleSteps");
                Require(path.Identity.Equals(id) && path.SampleTick==Main.GameUpdateCount && path.Quality==PredictionQuality.StructuredApproximation &&
                    visible>0 && (bool)Call(f,"Current",(long)Main.GameUpdateCount),"Independent display must use the same actor and sample.");
                extra=Math.Max(extra,visible);frozen.Add((frame,path,visible));
                if(path.Stop==PredictionStop.RandomDecision)random++;
                if(scene==16 && frame==125)
                {
                    Require(n.localAI[0]==204 && Vector2.Distance(n.Center,new Vector2(3328.50024f,2287.12622f))<.002f && visible==120,"Exact butterfly regression input and 120-step future");
                    turn=path;
                }
            }
            float maximum=0;int compared=0;
            foreach(var sample in frozen)
                for(int i=0;i<=sample.Last;i++)
                {
                    float error=Vector2.Distance(Center(sample.Path,i),actual[sample.Frame+i]);
                    if(!(error<=.08f))Require(false,"Flying critter "+type+" scene="+scene+" frame="+sample.Frame+" step="+i+" error="+F(error));
                    maximum=Math.Max(maximum,error);compared++;
                }
            Require(samples>0 && extra>=8 && compared>0,"Real flight coverage type="+type+" scene="+scene);
            if(scene==16)
            {
                Require(turn!=null && Vector2.Distance(actual[245],actual[125]+120*(actual[126]-actual[125]))>60 &&
                    actual[245].Y<actual[240].Y,"A linear substitute cannot match the observed near-ground turn");
                using(var graph=new StreamWriter(Path.Combine(output,"butterfly-turn.csv")))
                {
                    graph.WriteLine("step,nativeX,nativeY,predictedX,predictedY");
                    for(int i=0;i<=Horizon;i++)
                    {
                        var observed=actual[125+i];var model=Center(turn,i);
                        graph.WriteLine(string.Join(",",i,F(observed.X),F(observed.Y),F(model.X),F(model.Y)));
                    }
                }
            }
            csv.WriteLine(string.Join(",",type,scene,samples,published,shared,extra,compared,F(maximum),random));csv.Flush();
            return published;
        }

        private static void Boundaries(object host)
        {
            var terrain=(IPredictionTerrain)Get(Get(host,"Prediction"),"Terrain");
            var n=Main.npc[2];
            var state=Sample(host,n);
            var env=new PredictionEnvironment{WorldWidth=400,WorldHeight=240,WorldSurface=140,GravityWorldSurface=140,
                PlayerIndex=0,PlayerX=Main.LocalPlayer.Center.X,PlayerY=Main.LocalPlayer.Center.Y,PlayerWidth=20,PlayerHeight=42};
            state.L0=1;terrain.Reset();
            Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out var stop) && stop==PredictionStop.MissingDependency,"An absent enemy census is not an empty one.");
            env.FlightNeighbors=Array.Empty<(NpcIdentity,MotionRect,float,float)>();
            Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out stop) && stop==PredictionStop.RandomDecision,"No imaginary turn at an authority roll.");
            LiquidsAndClient(host,terrain,env);
            Avoidance(host);
        }

        private static NPC Actor(int type,Vector2 center)
        {
            var n=Main.npc[2]=new NPC();n.SetDefaults(type);n.whoAmI=2;n.active=true;n.target=0;
            n.Center=center;n.localAI[0]=90;n.localAI[1]=12;n.ai[3]=1;n.ai[1]=1;
            n.velocity=new Vector2(.5f,-1);n.ai[0]=-.75f;
            if(type==356){n.ai[1]=-1;n.ai[2]=1;}
            return n;
        }

        private static NpcMotionState Sample(object host,NPC n)
        {
            return (NpcMotionState)Get(host,"Prediction").GetType().GetMethod("Read",Flags)
                .Invoke(null,new object[]{n,(long)Get(host,"Session")});
        }

        private static void LiquidsAndClient(object host,IPredictionTerrain terrain,PredictionEnvironment env)
        {
            // No solid floor within the upward scan. A single water tile
            // supports ladybugs, but the exact same tile cannot support AI65.
            const int x=206,y=115;
            var center=new Vector2(x*16+8,y*16+8);
            for(int j=y;j<y+30;j++)
                Require(Main.tile[x,j]!=null && !Main.tile[x,j].active() && Main.tile[x,j].liquid==0,"Open column");
            var saved=Main.tile[x,y+8];int mode=Main.netMode;
            try
            {
                Main.tile[x,y+8]=new Tile{liquid=180};
                env.WindTarget=Main.windSpeedTarget;
                foreach(int type in new[]{604,605,669,356})
                {
                    var n=Actor(type,center);var s=Sample(host,n);terrain.Reset();
                    Require(NpcMotion.Step(ref s,null,0,env,terrain,1,true,out var reason),"Water surface forecast "+type+" "+reason);
                    n.AI();
                    Require(n.ai[0]==s.A0 && n.ai[1]==s.A1 && Math.Abs(s.Vy-n.velocity.Y)<.0001f &&
                        (type==356?n.ai[1]==1:n.ai[0]==-.75f),"Upward scan must match the original "+type);
                }
                Main.tile[x,y+8]=null;terrain.Reset();
                var flyer=Actor(604,center);var state=Sample(host,flyer);
                Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out var stop) && stop==PredictionStop.TerrainUnavailable,
                    "An unknown tile cannot stand in for empty sky or water.");
                Main.tile[x,y+8]=saved;terrain.Reset();

                // Compare the synchronized motor with the original client
                // branch. A zero authority countdown does not roll locally.
                flyer=Actor(356,center);flyer.localAI[0]=0;state=Sample(host,flyer);env.Multiplayer=true;
                Require(NpcMotion.Step(ref state,null,0,env,terrain,1,true,out stop),"Synchronized choice stays usable "+stop);
                Main.netMode=1;flyer.AI();Main.netMode=mode;
                Require(state.A1==flyer.ai[1] && state.L0==flyer.localAI[0] && Math.Abs(state.Vy-flyer.velocity.Y)<.0001f,
                    "No client reroll on the authority clock");
                flyer=Actor(604,center);flyer.ai[2]=1;flyer.direction=1;flyer.velocity.Y=1;
                var adjacent=Main.tile[x+1,y+2];
                try
                {
                    Main.tile[x+1,y+2]=new Tile{liquid=180};terrain.Reset();state=Sample(host,flyer);
                    Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out stop) && stop==PredictionStop.RandomDecision,
                        "Even clients have a random takeoff when a walking ladybug sees water.");
                    Main.netMode=1;flyer.AI();Main.netMode=mode;
                    Require(flyer.ai[2]==0 && flyer.velocity.Y==-1,"Native client actually launched");
                }
                finally{Main.tile[x+1,y+2]=adjacent;}
            }
            finally{Main.netMode=mode;Main.tile[x,y+8]=saved;terrain.Reset();}
        }

        private static void Avoidance(object host)
        {
            var p=Main.LocalPlayer;var center=p.Center+new Vector2(132,0);
            var n=Actor(677,center);n.localAI[1]=0;
            var enemy=Main.npc[3]=new NPC();enemy.SetDefaults(2);enemy.whoAmI=3;enemy.active=true;
            enemy.Center=center+new Vector2(0,-75);enemy.velocity=Vector2.Zero;
            try
            {
                var predictor=Activator.CreateInstance(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.NpcDisplayPredictor",true),true);
                var id=Sample(host,n).Identity;long tick=Main.GameUpdateCount;
                var f=Call(predictor,"Predict",id,tick,8);
                Require(f!=null,"Known player and enemy census");
                var first=(NpcTrajectory)Get(f,"Path");var owner=Get(predictor,"ordinary");
                var prior=Get(owner,"flightCensus");
                Require(Call(predictor,"Predict",id,tick,24)!=null && ReferenceEquals(prior,Get(owner,"flightCensus")),
                    "Unchanged nonempty census must survive a near and tail pair.");
                enemy.Center=center+new Vector2(0,75);
                var changed=Call(predictor,"Predict",id,tick,8);
                Require(changed!=null && !ReferenceEquals(prior,Get(owner,"flightCensus")),"Moved enemy must change the input");
                var second=(NpcTrajectory)Get(changed,"Path");
                n.AI();
                Require(first[1].Vy-second[1].Vy>1.9f && second[1].Vx>1 && Math.Abs(second[1].Vx-n.velocity.X)<.0001f &&
                    Math.Abs(second[1].Vy-n.velocity.Y)<.0001f,"Player within 150 and enemy within 100 exert separate forces");
                Call(predictor,"ObserveNpcQueryUpdate",3,false);
                Require(((NpcPredictionCache)Get(owner,"Cache")).Read(0)==null,"An enemy sync must revoke the publication.");
            }
            finally{enemy.active=false;}
        }
    }
}
