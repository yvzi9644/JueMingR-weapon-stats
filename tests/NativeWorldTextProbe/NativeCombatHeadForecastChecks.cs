using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeCombatSegmentedPredictionChecks;

namespace NativeWorldTextProbe
{
    // Neutral probe only. Each trial starts a NEW disposable seeded scene.
    // The detached AI trial is allowed to touch its own RNG, dust and tiles,
    // never the observation/control trial. No live slot swap or restoration.
    internal static class NativeCombatHeadForecastChecks
    {
        private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        private const int Horizon=120;
        private static object producer;
        private static int messages;
        private static void ObserveSend(){messages++;}
        private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        private static object Field(object obj,string name){return obj.GetType().GetField(name,Flags).GetValue(obj);}
        private static object Call(object obj,string method,params object[] args){return obj.GetType().GetMethod(method,Flags).Invoke(obj,args);}
        private static object Predict(NPC n,int steps=Horizon){return Call(producer,"Predict",Identity(n),(long)Main.GameUpdateCount,steps);}
        private static bool Current(object forecast){return forecast!=null && (bool)Call(forecast,"Current",(long)Main.GameUpdateCount);}
        private static NpcTrajectory PathOf(object forecast){return (NpcTrajectory)Field(forecast,"Path");}
        private static Vector2 Center(NpcTrajectory path,int i){return new Vector2(path[i].Bounds.CenterX,path[i].Bounds.CenterY);}
        private static string F(double n){return n.ToString("F6",CultureInfo.InvariantCulture);}

        internal static void Run(Assembly host,string output)
        {
            Program.RequireOriginalGame(typeof(Main).Assembly);
            typeof(NativeCombatProductionPredictionChecks).GetMethod("Initialize",Flags).Invoke(null,null);
            var sink=new Harmony("JueMingR.Tests.HeadForecast");
            sink.Patch(typeof(NetMessage).GetMethod("SendData",Flags),prefix:new HarmonyMethod(typeof(NativeCombatHeadForecastChecks).GetMethod(nameof(ObserveSend),Flags)));
            try
            {
                // This is a measured rejection, not a replacement MVID.
                bool rejected=false;
                try{Activator.CreateInstance(host.GetType("JueMingR.TerrariaHost.Combat.Prediction.PredictionSandbox",true),true);}
                catch(TargetInvocationException error)when(error.InnerException is InvalidOperationException && error.InnerException.Message=="Native version mismatch."){rejected=true;}
                Check(rejected,"Historical sandbox must refuse the current module.");
                Console.WriteLine("PASS historical sandbox rejected current module "+typeof(Main).Assembly.ManifestModule.ModuleVersionId);
                producer=Activator.CreateInstance(host.GetType("JueMingR.TerrariaHost.Combat.NpcDisplayPredictor",true),true);
                using(var csv=new StreamWriter(Path.Combine(output,"head-forecast.csv")))
                {
                    csv.WriteLine("head,scene,method,input_sha256,steps,visible_steps,elapsed_ms,step,error_px,visible,turn_x,turn_y,emerge,enter,capture_ms,restore_ms,ai_ms,terrain_bytes,rng_changed");
                    foreach(int head in new[]{134,13})
                    foreach(string scene in new[]{"burrow","emerge","reverse","stop"})
                        Compare(host,head,scene,csv);
                }
                Recovery(host);
                Workload(host,output);
                OtherHeads(host);
                Eyes();Near();
            }
            finally{sink.UnpatchAll(sink.Id);}
        }

        private static NPC Start(Assembly host,int type,string scene)
        {
            int[] chain=Birth(host,type);var head=Main.npc[chain[0]];
            var p=Main.LocalPlayer;
            p.immune=true;p.immuneTime=10000;p.ZoneCorrupt=true;p.position=new Vector2(920,998);
            p.velocity=scene=="stop"?new Vector2(5,0):Vector2.Zero;
            // A controlled pose on an original born chain; then one genuine
            // full step before capture. Only the oracle sees the future stop.
            head.target=0;head.alpha=0;head.dontTakeDamage=false;
            head.Center=scene=="reverse"?new Vector2(920,760):scene=="emerge"?new Vector2(630,1120):new Vector2(690,1350);
            head.velocity=scene=="reverse"?new Vector2(3,-5):scene=="emerge"?new Vector2(4,-8):new Vector2(-3,-1);
            Advance();
            Check(head.active && head.target==0 && head.noGravity && head.noTileCollide,"Unexpected native head setup "+type);
            return head;
        }

        private sealed class Future
        {
            internal readonly Vector2[] Points=new Vector2[Horizon+1];
            internal int Steps,Visible;
            internal double Milliseconds;
            internal double Capture,Restore,Kernel;
            internal int Bytes;
            internal bool ChangesRandom;
            internal Future(NpcTrajectory path,int visible,double ms)
            {
                Steps=path.Count-1;Visible=visible;Milliseconds=ms;
                for(int i=0;i<=Steps;i++)Points[i]=Center(path,i);
            }
            internal Future(){}
            internal void Report(StreamWriter csv,NPC n,string scene,string method,string hash,Future oracle)
            {
                int turnX=-1,turnY=-1,emerge=-1,enter=-1;
                for(int i=2;i<=Steps;i++)
                {
                    var v=Points[i]-Points[i-1];var old=Points[i-1]-Points[i-2];
                    if(turnX<0 && v.X*old.X<=0 && v.X!=old.X)turnX=i;
                    if(turnY<0 && v.Y*old.Y<=0 && v.Y!=old.Y)turnY=i;
                    float surface=65*16-n.height*.5f;
                    if(emerge<0 && Points[i].Y<=surface && Points[i-1].Y>surface)emerge=i;
                    if(enter<0 && Points[i].Y>surface && Points[i-1].Y<=surface)enter=i;
                }
                foreach(int step in new[]{8,30,60,120})
                    csv.WriteLine(string.Join(",",n.type,scene,method,hash,Steps,Visible,F(Milliseconds),step,
                        step<=Steps?F(Vector2.Distance(Points[step],oracle.Points[step])):"NA",step<=Visible,turnX,turnY,emerge,enter,
                        F(Capture),F(Restore),F(Kernel),Bytes,ChangesRandom));
            }
        }

        private static void Compare(Assembly host,int type,string scene,StreamWriter csv)
        {
            var n=Start(host,type,scene);
            string input=Fingerprint();int before=messages;
            var old=Activator.CreateInstance(host.GetType("JueMingR.TerrariaHost.Combat.Prediction.SegmentedNpcPrediction",true),true);
            var watch=Stopwatch.StartNew();
            var linear=(NpcTrajectory)Call(old,"Prepare",Identity(n),(long)Main.GameUpdateCount,Horizon);
            var trend=new Future(linear,0,watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            var curve=Call(producer,"Curve",Identity(n),(long)Main.GameUpdateCount,Horizon);
            Check(Current(curve),"Curve unavailable: "+scene+" "+type);
            var model=new Future(PathOf(curve),0,watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            var forecast=Predict(n);
            Check(Current(forecast),"Production path stale at capture");
            var chosen=new Future(PathOf(forecast),(int)Field(forecast,"VisibleSteps"),watch.Elapsed.TotalMilliseconds);
            Check(input==Fingerprint() && before==messages,"Observation changed a live scene, RNG or network.");
            Check(chosen.Steps==Horizon && chosen.Visible>=60 && model.Steps==Horizon,"Incomplete head horizon.");
            var native=new Future{Steps=Horizon};
            // Exercise the existing terrain wire and verification with every
            // cell in this tiny world, without knowing where the head will go.
            // Excludes process launch / IPC. Head and player are regenerated
            // from the same seed, checked separately, not transported here.
            watch.Restart();
            byte[] terrain=Capture(host);
            native.Capture=watch.Elapsed.TotalMilliseconds;native.Bytes=terrain.Length;
            var oracle=new Future{Steps=Horizon};
            oracle.Points[0]=n.Center;watch.Restart();
            for(int i=1;i<=Horizon;i++)
            {
                if(scene=="stop" && i==9)Main.LocalPlayer.velocity=Vector2.Zero;
                Main.LocalPlayer.position+=Main.LocalPlayer.velocity;
                Advance();Check(n.active,"Reference head retired.");
                oracle.Points[i]=n.Center;
            }
            oracle.Milliseconds=watch.Elapsed.TotalMilliseconds;
            // A second seeded world, never the reference's slots. Head only:
            // native AI and exactly one position settlement for these two
            // noGravity/noTileCollide families. No full-chain replay per step.
            var separate=Start(host,type,scene);
            watch.Restart();
            Restore(host,terrain);
            native.Restore=watch.Elapsed.TotalMilliseconds;
            Check(input==Fingerprint(),"Input mismatch before isolated AI "+type+"/"+scene);
            string initialRandom=RandomState();
            watch.Restart();
            var shadow=(NPC)separate.Clone();
            shadow.ai=(float[])separate.ai.Clone();shadow.localAI=(float[])separate.localAI.Clone();
            native.Points[0]=shadow.Center;var player=Main.LocalPlayer;var anchor=player.position;
            for(int i=1;i<=Horizon;i++)
            {
                player.position=anchor+player.velocity*Math.Min(i,60);
                shadow.oldVelocity=shadow.velocity;shadow.oldPosition=shadow.position;
                shadow.AI();shadow.position+=shadow.velocity;
                Check(shadow.active && shadow.type==type,"Detached native step retired.");
                native.Points[i]=shadow.Center;
            }
            native.Kernel=watch.Elapsed.TotalMilliseconds;
            native.Milliseconds=native.Capture+native.Restore+native.Kernel;
            native.ChangesRandom=initialRandom!=RandomState();
            string after=Fingerprint();
            Console.WriteLine("HEAD "+type+"/"+scene+" detachedWorldChanged="+(after!=input)+" detachedRngChanged="+native.ChangesRandom+
                " detachedMs="+F(native.Milliseconds)+" ticks="+chosen.Steps+" visible="+chosen.Visible+" selectedMs="+F(chosen.Milliseconds));
            oracle.Report(csv,n,scene,"native-update",input,oracle);
            trend.Report(csv,n,scene,"prior-trend",input,oracle);
            native.Report(csv,n,scene,"detached-native-ai",input,oracle);
            model.Report(csv,n,scene,"head-model",input,oracle);
            chosen.Report(csv,n,scene,"production",input,oracle);csv.Flush();
            for(int i=0;i<=Horizon;i++)
            {
                Check(chosen.Points[i]==model.Points[i],"Unexpected production selection.");
                Check(Vector2.Distance(native.Points[i],oracle.Points[i])<.1f || scene=="stop","Incorrect detached settlement at "+i);
            }
            Check(Vector2.Distance(chosen.Points[8],oracle.Points[8])<1,"First eight steps diverged.");
            if(scene!="stop")Check(Vector2.Distance(chosen.Points[60],oracle.Points[60])<Vector2.Distance(trend.Points[60],oracle.Points[60]),"Curve did not improve 60-tick reference.");
            if(type==13 && scene=="burrow")Check(native.ChangesRandom,"Eater head native effect must consume the disposable RNG.");
        }

        private static byte[] Capture(Assembly host)
        {
            var type=host.GetType("JueMingR.TerrariaHost.Combat.Prediction.NativeTerrainSnapshot",true);
            var snapshot=type.GetMethod("Capture",Flags).Invoke(null,new object[]{1L,0,0,Main.maxTilesX-1,Main.maxTilesY-1});
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                Call(snapshot,"Write",writer,false);writer.Flush();
                Check((bool)Call(snapshot,"IsCurrent",1L),"Terrain changed during capture.");
                return stream.ToArray();
            }
        }
        private static void Restore(Assembly host,byte[] terrain)
        {
            var store=Activator.CreateInstance(host.GetType("JueMingR.TerrariaHost.Combat.Prediction.NativeTerrainStore",true),true);
            using(var reader=new BinaryReader(new MemoryStream(terrain,false)))
                Call(store,"Read",reader,Main.maxTilesX,Main.maxTilesY);
        }

        private static string RandomState()
        {return Field(Main.rand,"inext")+"|"+string.Join(",",(int[])Field(Main.rand,"SeedArray"));}

        private static string Fingerprint()
        {
            using(var data=new MemoryStream())
            using(var w=new BinaryWriter(data))
            using(var hash=SHA256.Create())
            {
                w.Write(Main.GameUpdateCount);w.Write(Main.dayTime);w.Write(Main.GameMode);w.Write(Main.getGoodWorld);
                w.Write(Main.netMode);w.Write(NPC.mechQueen);w.Write(Main.worldSurface);w.Write(Main.rockLayer);
                foreach(var n in Main.npc)
                {
                    w.Write(n.active);if(!n.active)continue;
                    w.Write(n.whoAmI);w.Write(n.type);w.Write(n.life);w.Write(n.target);w.Write(n.realLife);
                    w.Write(n.position.X);w.Write(n.position.Y);w.Write(n.velocity.X);w.Write(n.velocity.Y);
                    w.Write(n.width);w.Write(n.height);w.Write(n.alpha);w.Write(n.netUpdate);w.Write(n.wet);w.Write(n.direction);
                    foreach(float a in n.ai)w.Write(a);foreach(float a in n.localAI)w.Write(a);
                }
                foreach(var p in Main.player)
                {
                    w.Write(p.active);if(!p.active)continue;
                    w.Write(p.position.X);w.Write(p.position.Y);w.Write(p.velocity.X);w.Write(p.velocity.Y);
                    w.Write(p.dead);w.Write(p.ghost);w.Write(p.statLife);w.Write(p.ZoneCorrupt);w.Write(p.ZoneCrimson);
                }
                foreach(var tile in Main.tile){w.Write(tile.active());w.Write(tile.type);w.Write(tile.liquid);w.Write(tile.frameY);}
                w.Write((uint)Field(Main.rand,"inext"));foreach(int seed in (int[])Field(Main.rand,"SeedArray"))w.Write(seed);
                w.Flush();return BitConverter.ToString(hash.ComputeHash(data.ToArray())).Replace("-","");
            }
        }

        private static void Recovery(Assembly host)
        {
            var n=Start(host,134,"emerge");var valid=Predict(n);Check(Current(valid),"Missing recovery baseline.");
            n.dontTakeDamage=true;
            var protectedHead=Predict(n);
            Check(Current(protectedHead) && !PathOf(protectedHead)[0].CanReceive,"Protected head is display-only.");
            var p=Main.LocalPlayer;p.controlLeft=!p.controlLeft;
            Check(!Current(protectedHead),"Player reversal must retire curve.");
            valid=Predict(n);Check(Current(valid),"Fresh reversal sample.");
            int x=(int)n.Center.X/16,y=(int)n.Center.Y/16;
            for(int i=x-4;i<=x+4;i++)for(int j=y-4;j<=y+4;j++)Main.tile[i,j]=null;
            Check(!Current(valid),"Missing terrain must retire old lease.");
            var limited=Predict(n);
            Check(Current(limited) && PathOf(limited).Quality==PredictionQuality.LimitedObservation &&
                PathOf(limited).Count<=13,"Missing terrain only permits a short inertial trend.");
            n=Start(host,134,"emerge");
            Check(Current(Predict(n)) && !Current(limited),"Recovery/replacement failed.");
            var interrupted=false;
            using(new CombatPredictionWork(.000001).Enter(Main.GameUpdateCount))
            {
                try{Predict(n);}catch(TargetInvocationException e)when(e.InnerException is CombatPredictionBudgetExceededException){interrupted=true;}
            }
            Check(interrupted && Current(Predict(n)),"Interrupted prediction must recover.");
            Console.WriteLine("PASS protected head, changed controls, unknown terrain, retired identity, interrupted budget, recovery");
        }

        private static void Workload(Assembly host,string output)
        {
            var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Flags);
            var bytes=method==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
            using(var csv=new StreamWriter(Path.Combine(output,"head-work.csv")))
            {
                csv.WriteLine("tick,steps,visible,terrain_cells,elapsed_ms,allocated_bytes");
                var n=Start(host,134,"burrow");
                for(int tick=0;tick<120;tick++)
                {
                    var watch=Stopwatch.StartNew();long start=bytes?.Invoke()??0;
                    var publication=Predict(n);bool current=Current(publication);
                    long allocated=bytes==null?-1:bytes()-start;double ms=watch.Elapsed.TotalMilliseconds;
                    Check(current,"Expected a current heading at "+tick);
                    int steps=PathOf(publication).Count-1;
                    var cells=Field(publication,"Terrain");int count=(int)cells.GetType().GetProperty("Count",Flags).GetValue(cells);
                    Check(steps>0 && steps<=Horizon && count<=4096,"Exceeded finite display bounds.");
                    csv.WriteLine(string.Join(",",tick,steps,Field(publication,"VisibleSteps"),count,F(ms),allocated));
                    Advance();
                }
            }
            Check(Field(producer,"ordinary")==null,"Head displays must not construct an ordinary body solver.");
            Console.WriteLine("PASS 120 head-only measurements with complete current publications; no body solver.");
        }

        private static void OtherHeads(Assembly host)
        {
            foreach(int family in new[]{7,10,39,87,95,98,117,454,510,513,621})
            {
                var chain=Birth(host,family);
                var head=Main.npc[chain[0]];head.target=0;
                var path=Predict(head,32);
                Check(Current(path) && PathOf(path).Count==33,"Head prefix "+family);
                Check(Predict(Main.npc[chain[1]],32)==null,"Body must not publish as a head "+family);
            }
            NativeCombatWorkerChecks.Scene(false);NPC.ClearAll();
            for(int i=1;i<=2;i++)
            {
                var n=Main.npc[i];n.SetDefaults(412);n.whoAmI=i;n.active=true;n.target=0;
                n.Center=new Vector2(660+i*100,610);n.velocity=new Vector2(5,-3);n.dontTakeDamage=true;
            }
            var flight=Predict(Main.npc[1],32);
            Check(Current(flight) && PathOf(flight).Count==33,"Protected Solar head with live peer.");
            Main.npc[2].active=false;
            Check(!Current(flight) && Current(Predict(Main.npc[1])),"Solar peer must invalidate only its old census.");
            Console.WriteLine("PASS remaining eleven original family prefixes and protected Solar peer census.");
        }

        private static void Eyes()
        {
            NativeCombatWorkerChecks.Scene(false);NPC.ClearAll();
            for(int i=1;i<=2;i++)
            {
                var n=Main.npc[i];n.SetDefaults(124+i);n.whoAmI=i;n.active=true;n.target=0;
                n.Center=new Vector2(410+i*220,550);n.velocity=new Vector2(4,-2);
            }
            var left=Main.npc[1];var right=Main.npc[2];
            Check(Current(Call(producer,"Near",Identity(left),(long)Main.GameUpdateCount)),"Fast twin prefix.");
            var first=Predict(left);var second=Predict(right);
            Check(Current(first) && Current(second),"Twins must keep independent immutable leases.");
            Check(PathOf(first).Count>=33 && PathOf(second).Count>=33,"Twins must provide a useful prefix.");
            int retained=0;
            for(int i=1;i<=4;i++)
            {
                Advance();
                if(Current(first) && Current(second))retained++;
            }
            Check(retained>0,"Twins did not reuse any native update.");
            first=Predict(left);second=Predict(right);
            left.ai[2]=599;
            Check(!Current(first) && Current(second),"An in-place charge timer correction must retire only the affected twin.");
            first=Predict(left);
            left.ai[1]=1;
            Check(!Current(first) && Current(second),"Changed twin attack subphase retires only one forecast.");
            Check(Field(producer,"ordinary")==null,"Independent twins do not need a full ordinary solver.");
            left.ai[0]=1;left.ai[1]=31;left.ai[2]=0;
            var transform=Predict(left);Advance();
            Check(Current(transform),"Transformation clock should not evict an otherwise exact future.");
            Console.WriteLine("PASS twin native retained frames="+retained+"/4 and independent action change.");
        }

        private static void Near()
        {
            NativeCombatWorkerChecks.Scene(false);var n=Main.npc[0];
            n.noTileCollide=false;n.position=new Vector2(480,480);n.velocity=new Vector2(6,0);
            var prior=Call(producer,"Near",Identity(n),(long)Main.GameUpdateCount);
            Check(Current(prior) && PathOf(prior).Count==13,"Open near prefix.");
            int wall=(int)Math.Ceiling((n.position.X+n.width)/16)+1;
            var tile=Main.tile[wall,30];tile.type=1;tile.active(true);
            Check(!Current(prior),"Terrain change invalidates only its lease.");
            var cut=Call(producer,"Near",Identity(n),(long)Main.GameUpdateCount);
            Check(Current(cut) && PathOf(cut).Count<13,"Wall truncates ordinary trend.");
            var last=PathOf(cut)[PathOf(cut).Count-1].Bounds;
            Check(last.X+last.Width<=wall*16,"A short fallback cannot pass through the wall.");
            Console.WriteLine("PASS ordinary near sweep and terrain retirement.");
        }
    }
}
