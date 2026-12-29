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
    internal static class NativeWaterStriderChecks
    {
        private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        internal static void Run(object context,string output)
        {
            Program.RequireOriginalGame(typeof(Main).Assembly);
            typeof(NativeCombatProductionPredictionChecks).GetMethod("Initialize",Flags).Invoke(null,null);
            Main.Map=new Terraria.Map.WorldMap(400,240);
            Main.screenWidth=960;Main.screenHeight=640;Main.screenPosition=new Vector2(2720,2000);
            var p=Main.LocalPlayer;p.position=new Vector2(3000,2240-p.height);p.velocity=Vector2.Zero;
            p.ResetFallDamage();p.inventory[p.selectedItem].TurnToAir();
            var host=Get(context,"CombatObservation");var layer=Get(host,"LayerStatus");
            try
            {
                Set(host,"LayerStatus",Enum.Parse(layer.GetType(),"Ready"));
                using(var log=new StreamWriter(Path.Combine(output,"water-strider.csv")))
                {
                    log.WriteLine("type,scene,update,friendly,selected,x,y,vx,vy,wet,clock,published,projected,remaining,stop");
                    foreach(int type in new[]{612,613})
                    {
                        foreach(string scene in new[]{"pool","shore","land"})Trace(context,host,type,scene,log);
                        Boundaries(host,type);
                    }
                }
            }
            finally
            {
                NativeCombatObservationChecks.Save(host,new ObservationOptions());
                Set(host,"LayerStatus",layer);NPC.ClearAll();Projectile.ClearAll();
            }
        }

        private static void World(string scene)
        {
            NativeCombatLiveContextChecks.FlightWorld();
            for(int x=0;x<400;x++)for(int y=140;y<150;y++)
            {
                var tile=Main.tile[x,y];
                if(x>=194 && (scene=="pool" || scene=="shore" && x<200))tile.liquid=255;
                else {tile.active(true);tile.type=1;}
            }
        }

        private static NPC Spawn(int type,Vector2 center)
        {
            var n=Main.npc[2]=new NPC();n.SetDefaults(type);n.whoAmI=2;n.active=true;n.target=0;
            n.Center=center;n.velocity=Vector2.Zero;
            return n;
        }

        private static void Advance(NPC n)
        {
            NativeQuickItemChecks.BeginWorldStep();Main.EverLastingTicker++;
            NPC.UpdateProtectedSpawnSlots();NPC.ClearFoundActiveNPCs();NPC.UpdateFoundActiveNPCs();n.UpdateNPC(2);
        }

        private static void Trace(object context,object host,int type,string scene,StreamWriter log)
        {
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            NPC.ClearAll();Projectile.ClearAll();World(scene);
            Main.dayTime=true;Main.rand=new Terraria.Utilities.UnifiedRandom(scene=="shore"?4213:32791);
            var n=Spawn(type,new Vector2(scene=="shore"?3206:3230,2235));
            NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true,clearLine:false));
            var selection=Get(host,"Selection");var routes=Get(host,"Routes");var world=Get(host,"World");
            var paths=new NpcTrajectory[300];var positions=new Vector2[paths.Length];var ages=new int[paths.Length];
            int published=0,selected=0,protectedFrames=0,waiting=0,still=0,sliding=0,jumping=0,compared=0;
            for(int i=0;i<paths.Length;i++)
            {
                Advance(n);positions[i]=n.Center;
                Require(n.active && n.type==type && n.aiStyle==116,"native family");
                Call(Get(context,"nativeNpcs"),"BeginTick");Call(host,"Update",(ulong)Main.GameUpdateCount);
                bool chosen=(bool)Get(selection,"HasTarget") && ReferenceEquals(((NpcIdentity)Get(selection,"Target")).Token,n);
                if(chosen)selected++;
                if(n.friendly){protectedFrames++;Require(!chosen,"native catchable protection");}
                var path=GetOptional(host,"DisplayPath") as NpcTrajectory;
                int count=(int)Get(routes,"Count");
                Require(count==(path==null?0:1),"one publication or none");
                // Exercise actual CPU stroke generation with a unit camera.
                // The snapshot comes from the live reader, never a test path.
                Call(world,"Clear");Set(world,"zoom",Matrix.Identity);Set(world,"inverse",Matrix.Identity);
                Set(world,"preparedRevision",Get(routes,"Revision"));Set(world,"preparedPath",path);Call(world,"ProjectPresentation");
                int projected=(int)Get(world,"ProjectedRoutes"),remaining=0;
                if(path!=null)
                {
                    Require(chosen && path.Identity.Token==n && path.Quality==PredictionQuality.StructuredApproximation,"physical model");
                    int age=(int)((long)Main.GameUpdateCount-path.SampleTick);
                    int end=(int)Get(Call(routes,"Read",0),"Last");
                    Require(projected==1 && end==((int[])Get(world,"ProjectedEnd"))[2] && end==path.Count-1 && end>age,"published projection");
                    remaining=end-age;paths[i]=path;ages[i]=age;published++;
                    if(scene=="pool")
                    {
                        Require(n.wet && n.ai[1]+remaining<120,"do not forecast through a possible water impulse");
                        if(n.velocity.X==0)
                        {
                            Require((int)Get(world,"StrokeCount")==2,"stationary water position has no falling ribbon");
                            still++;
                        }
                        else if(Math.Abs(n.velocity.X)>.5f)sliding++;
                    }
                    if(!n.wet && Math.Abs(n.velocity.Y)>.01f)jumping++;
                }
                else
                {
                    Require(projected==0,"no stale strokes at uncertain decisions");
                    if(chosen && n.ai[1]>=(n.wet?119:59))waiting++;
                }
                log.WriteLine(string.Join(",",type,scene,i+1,n.friendly,chosen,n.Center.X,n.Center.Y,n.velocity.X,n.velocity.Y,n.wet,n.ai[1],count,projected,remaining,path?.Stop));
            }
            for(int i=0;i<paths.Length;i++)
            {
                var path=paths[i];if(path==null)continue;
                for(int k=1;k+ages[i]<path.Count && i+k<paths.Length;k++)
                {
                    var b=path[ages[i]+k].Bounds;
                    Require(Vector2.Distance(new Vector2(b.CenterX,b.CenterY),positions[i+k])<.02f,"AI116 native "+type+" "+scene+" update "+(i+1)+"+"+k);
                    compared++;
                }
            }
            Require(protectedFrames==90 && selected==paths.Length-protectedFrames && waiting>0 && compared>0,"native eligibility, uncertainty and comparison");
            if(scene=="pool")Require(still>0 && sliding>0,"both resting and skimming water");
            if(scene=="land")Require(jumping>0,"dry jump survives the random clock");
            if(scene=="shore")Require(positions[90].X>=3200 && n.Center.X<3200 && n.wet,"native land to water");
            Console.WriteLine("AI116 type="+type+" scene="+scene+" selected="+selected+" published="+published+" missing="+(selected-published)+" compared="+compared+" stationary="+still+" sliding="+sliding+" jumping="+jumping);
        }

        private static void Boundaries(object host,int type)
        {
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            World("pool");
            var source=Get(host,"Prediction");var terrain=(IPredictionTerrain)Get(source,"Terrain");
            var env=new PredictionEnvironment{WorldWidth=400,WorldHeight=240,WorldSurface=140,GravityWorldSurface=140,
                PlayerIndex=0,PlayerX=Main.LocalPlayer.Center.X,PlayerY=Main.LocalPlayer.Center.Y,PlayerWidth=20,PlayerHeight=42};
            NpcMotionState Read(NPC actor)=>(NpcMotionState)source.GetType().GetMethod("Read",Flags).Invoke(null,new object[]{actor,(long)Get(host,"Session")});
            var n=Spawn(type,new Vector2(3224,2237));n.wet=true;n.ai[1]=119;
            var state=Read(n);terrain.Reset();
            Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out var stop) && stop==PredictionStop.RandomDecision,"water impulse threshold");
            n.ai[1]=0;state=Read(n);
            Require(!NpcMotion.Step(ref state,null,0,env,null,1,true,out stop) && stop==PredictionStop.MissingDependency,"missing terrain");
            var saved=Main.tile[201,137];
            try
            {
                Main.tile[201,137]=null;terrain.Reset();state=Read(n);
                Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out stop) && stop==PredictionStop.TerrainUnavailable,"unknown water column");
            }
            finally{Main.tile[201,137]=saved;terrain.Reset();}
            void Match(NPC actor,int steps)
            {
                terrain.Reset();var s=Read(actor);
                for(int i=0;i<steps;i++)
                {
                    Require(NpcMotion.Step(ref s,null,0,env,terrain,i+1,true,out var reason),"AI116 edge "+reason);
                    Advance(actor);
                    Require(Vector2.Distance(actor.position,new Vector2(s.X,s.Y))<.02f && actor.wet==s.Wet && actor.ai[1]==s.A1,"native shoreline "+i);
                }
            }
            // Partial liquid and an already observed upward motion. A dry
            // jump clears the bank without inferring a new random launch.
            Main.tile[201,140].liquid=97;n.Center=new Vector2(3224,2248);Match(n,5);
            World("shore");n=Spawn(type,new Vector2(3194,2231));n.velocity=new Vector2(4,-1);n.wet=true;
            Match(n,5);Require(n.Center.X>=3200 && !n.wet,"leave the shoreline");
            n=Spawn(type,new Vector2(3224,2235));n.ai[1]=59;state=Read(n);terrain.Reset();
            Require(!NpcMotion.Step(ref state,null,0,env,terrain,1,true,out stop) && stop==PredictionStop.RandomDecision,"dry jump threshold");
        }
    }
}
