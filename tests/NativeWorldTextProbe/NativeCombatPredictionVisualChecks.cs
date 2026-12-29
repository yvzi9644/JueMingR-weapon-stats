using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCombatPredictionVisualChecks
    {
        // Control the observations, never the forecast or the pixels. These
        // are renderer/scheduler checks, not accuracy or in-game FPS claims.
        internal static void Run(object context,ProbeGraphics graphics,string output)
        {
            NativeCombatAimChecks.Initialize();
            var host=Get(context,"CombatObservation");var layer=Get(host,"World");var routes=Get(host,"Routes");
            var selection=Get(host,"Selection");var input=Get(context,"Input");
            var player=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),input,1229,0,0);
            player.position=new Vector2(780,620);player.velocity=Vector2.Zero;player.gravDir=1;
            player.itemAnimation=player.itemTime=0;player.inventory[player.selectedItem].TurnToAir();
            Main.screenWidth=960;Main.screenHeight=640;Main.UIScale=1;
            Main.GameViewMatrix.Zoom=Vector2.One;Main.screenPosition=new Vector2(300,240);
            graphics.LoadTexture("LockOnCursor","Images/UI/LockOn_Cursor");
            Main.dayTime=false;Main.hideUI=Main.mapFullscreen=false;Main.netMode=0;
            Set(host,"LayerStatus",Enum.Parse(Get(host,"LayerStatus").GetType(),"Ready"));
            foreach(var row in Main.npc)row.active=false;
            var rows=new List<string>{"scene,frame,slot,selected,requested,published,projected,slotProjected,age,remaining,updateUs,drawUs,updateBytes,drawBytes,strokes,nearAttempts,farAttempts"};
            var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",BindingFlags.Public|BindingFlags.Static);
            var alloc=method==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
            var clock=Stopwatch.StartNew();
            NPC Spawn(int slot,int type,int x,int y,float vx,float vy)
            {
                var n=Main.npc[slot];n.SetDefaults(type);n.whoAmI=slot;n.active=true;n.target=0;
                n.Center=new Vector2(x,y);n.velocity=new Vector2(vx,vy);
                return n;
            }
            void Draw(){Call(layer,"Draw");}
            void Frame(){NativeCombatObservationChecks.Fresh(context,host);Call(layer,"Prepare");graphics.Render(Draw,Main.GameViewMatrix.ZoomMatrix);}
            void Pressure(bool extra)
            {
                var eye=Spawn(2,2,720,510,4,0);
                // Demon Eye establishes free flight during AI, not SetDefaults.
                // Start the controlled constant-speed sequence after that step.
                eye.UpdateNPC(2);eye.velocity=new Vector2(4,0);
                Require(eye.noGravity && !eye.collideX && !eye.collideY,"a free mover has no pending collision");
                if(extra)Spawn(4,125,1000,455,-4,-3);
                var cache=(NpcPredictionCache)Get(Get(host,"Prediction"),"Cache");
                var work=(CombatPredictionWork)Get(host,"PredictionWork");
                var pixels=new Color[960*640];
                NpcTrajectory Check(bool fresh,bool expected)
                {
                    if(fresh)
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(Get(context,"nativeNpcs"),"BeginTick");
                        using(work.Enter(Main.GameUpdateCount))
                            while(CombatPredictionWork.TryContinue())System.Threading.Thread.SpinWait(64);
                    }
                    Call(host,"Update",(ulong)Main.GameUpdateCount);Call(layer,"Prepare");
                    graphics.Render(Draw,Main.GameViewMatrix.ZoomMatrix);
                    bool projected=((bool[])Get(layer,"ProjectedSlots"))[2];
                    Require(projected==expected && work.Exceeded,"live direction under pressure extra="+extra+" fresh="+fresh+" expected="+expected+
                        " tick="+Main.GameUpdateCount+" requested="+Get(routes,"Requested")+" published="+Get(routes,"Count"));
                    if(!expected)return null;
                    var entry=Enumerable.Range(0,(int)Get(routes,"Count")).Select(i=>Call(routes,"Read",i))
                        .Single(r=>((NpcTrajectory)Get(r,"Path")).Identity.Slot==2);
                    var path=(NpcTrajectory)Get(entry,"Path");
                    Require((bool)Get(entry,"Tangent") && path.BudgetPaused && path.SampleTick==Main.GameUpdateCount &&
                        path[0].Bounds.X==eye.position.X && path[0].Bounds.Y==eye.position.Y &&
                        !ReferenceEquals(cache.Read(0),path) && !ReferenceEquals(cache.Read(1),path) &&
                        !ReferenceEquals(cache.Read(NativeCombatObservationChecks.IndependentReader),path),
                        "only the current display gets the freshly anchored vector");
                    graphics.ReadRenderedPixels(pixels);
                    var at=eye.Center-Main.screenPosition;
                    Require(Enumerable.Range(1,24).Any(dx=>pixels[(int)at.Y*960+(int)at.X+dx].A>0),"real ink ahead of the moving eye");
                    return path;
                }
                cache.Demand(NativeCombatObservationChecks.IndependentReader,1,60);
                int near=(int)Get(routes,"NearAttempts"),far=(int)Get(routes,"FarAttempts");
                for(int i=0;i<3;i++)
                {
                    eye.position+=eye.velocity;
                    var path=Check(true,true);
                    Require(ReferenceEquals(path,Check(false,true)),"same-update reentry reuses one immutable presentation");
                }
                eye.velocity=-eye.velocity;Check(false,false);
                eye.position.X+=160;Check(true,false);
                eye.life=0;eye.active=false;Check(false,false);
                Require(near==(int)Get(routes,"NearAttempts") && far==(int)Get(routes,"FarAttempts"),"no extra simulation on exhausted or duplicate entries");
                cache.Release(NativeCombatObservationChecks.IndependentReader);
                if(extra)Main.npc[4].active=false;
                Frame();
                Console.WriteLine("PASS pressure extra="+extra+" three consecutive exhausted updates, same-update reuse, reversal, teleport and retirement");
            }
            void Window(string name,int[] slots,int frames=24,bool hits=false,bool native=false,Action<int> hand=null)
            {
                int all=0;var best=new int[slots.Length];var blanks=new int[slots.Length];var worst=new int[slots.Length];
                int first=-1;double firstMs=-1;double nativeMs=0;clock.Restart();
                for(int frame=0;frame<frames;frame++)
                {
                    if(native)
                    {
                        long simulation=Stopwatch.GetTimestamp();bool dedicated=Main.dedServ;
                        try{Main.dedServ=true;foreach(int slot in slots)Main.npc[slot].UpdateNPC(slot);}
                        finally{Main.dedServ=dedicated;}
                        nativeMs+=(Stopwatch.GetTimestamp()-simulation)*1000d/Stopwatch.Frequency;
                    }
                    if(hits){var hit=Main.npc[slots[0]];hit.life--;hit.velocity.X=-hit.velocity.X;}
                    long bytes=alloc?.Invoke()??0;long start=Stopwatch.GetTimestamp();
                    if(hand==null)NativeCombatObservationChecks.Fresh(context,host);else hand(frame);
                    long end=Stopwatch.GetTimestamp();long after=alloc?.Invoke()??0;
                    Call(layer,"Prepare");graphics.Render(Draw,Main.GameViewMatrix.ZoomMatrix);
                    long drawn=Stopwatch.GetTimestamp();long last=alloc?.Invoke()??0;
                    int count=(int)Get(routes,"Count"),projected=(int)Get(layer,"ProjectedRoutes"),requested=(int)Get(routes,"Requested");
                    Require(requested==slots.Length && count<=requested && projected<=count,
                        name+" expected "+slots.Length+" requested="+requested+" published="+count+" projected="+projected);
                    var visible=new int[slots.Length];var sent=(bool[])Get(layer,"ProjectedSlots");
                    for(int j=0;j<count;j++)
                    {
                        var entry=Call(routes,"Read",j);var path=(NpcTrajectory)Get(entry,"Path");
                        int at=Array.IndexOf(slots,path.Identity.Slot);
                        Require(at>=0 && visible[at]==0 && ReferenceEquals(path.Identity.Token,Main.npc[slots[at]]),name+" unique current target "+path.Identity.Slot);
                        int age=(int)(Main.GameUpdateCount-path.SampleTick);
                        visible[at]=(int)Get(entry,"Last")-age;
                        Require(age>=0 && visible[at]>0 && visible[at]<=120,name+" bounded remaining future");
                        best[at]=Math.Max(best[at],visible[at]);
                    }
                    if(projected==slots.Length && count>0)
                    {
                        if(first<0){first=frame;firstMs=clock.Elapsed.TotalMilliseconds-nativeMs;}
                        all++;
                    }
                    if(hand!=null && (frame==0 || frame==36))
                    {
                        var shotPixels=new Color[960*640];graphics.ReadRenderedPixels(shotPixels);
                        int active=shotPixels.Count(p=>p.A>0);
                        Console.WriteLine("HELD DISPLAY frame="+frame+" projected="+projected+" ink="+active+" remaining="+string.Join("/",visible));
                        graphics.Image(Path.Combine(output,name+"-"+frame+".png"),Draw,Main.GameViewMatrix.ZoomMatrix);
                        Require(projected==slots.Length && active>0,"both native shots need all continuing movement directions on screen at "+frame);
                    }
                    var target=(NpcIdentity)Get(selection,"Target");
                    for(int i=0;i<slots.Length;i++)
                    {
                        if(!sent[slots[i]])worst[i]=Math.Max(worst[i],++blanks[i]);else blanks[i]=0;
                        int age=-1;
                        for(int j=0;j<count;j++)
                        {
                            var path=(NpcTrajectory)Get(Call(routes,"Read",j),"Path");
                            if(path.Identity.Slot==slots[i])age=(int)(Main.GameUpdateCount-path.SampleTick);
                        }
                        rows.Add(string.Join(",",name,frame,slots[i],target.Slot,requested,count,projected,sent[slots[i]],age,visible[i],
                            (end-start)*1000000/Stopwatch.Frequency,(drawn-end)*1000000/Stopwatch.Frequency,
                            alloc==null?-1:after-bytes,alloc==null?-1:last-after,Get(layer,"StrokeCount"),Get(routes,"NearAttempts"),Get(routes,"FarAttempts")));
                    }
                }
                Console.WriteLine("ROUTES "+name+" frames="+frames+" simultaneous="+all+" firstFrame="+first+" firstMs="+firstMs+" longestMissing="+string.Join("/",worst)+" bestFuture="+string.Join("/",best));
                Require(all>0 && best.All(x=>x>0),name+" every expected line reaches actual Draw");
                if(name=="ordinary" || name=="ordinary-native")
                    Require(all==frames,name+" no blank frames from initial SetDefaults velocity through native flight");
                for(int i=0;i<12 && (int)Get(layer,"ProjectedRoutes")!=slots.Length;i++)Frame();
                Require((int)Get(layer,"ProjectedRoutes")==slots.Length,name+" simultaneous screenshot");
                var pixels=new Color[960*640];graphics.ReadRenderedPixels(pixels);
                Require(pixels.Any(p=>p.A>0),name+" final render target has visible pixels");
                graphics.Image(Path.Combine(output,name+".png"),Draw,Main.GameViewMatrix.ZoomMatrix);
                graphics.Image(Path.Combine(output,name+"-light.png"),()=>{graphics.GraphicsDevice.Clear(new Color(196,218,235));Draw();},Main.GameViewMatrix.ZoomMatrix);
            }
            try
            {
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true));
                var ordinary=Spawn(2,2,490,510,4,-1);
                var second=Spawn(3,2,380,520,2,-1);
                Window("ordinary",new[]{2});
                second.active=false;
                Window("ordinary-native",new[]{2},40,native:true);
                ordinary.Center=new Vector2(490,510);ordinary.velocity=new Vector2(4,-1);second.active=true;
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true,marker:true));
                var left=Spawn(4,125,655,495,5,-4);
                var right=Spawn(5,126,980,460,-4,-3);
                Window("twins-extra",new[]{4,5,2});
                Require(((NpcIdentity)Get(selection,"Target")).Slot==4 && (bool)Get(Get(layer,"Marker"),"Visible"),
                    "boss keeps the single selected atlas marker beside the three routes");
                Window("twins-native",new[]{2,4,5},48,native:true);
                left.Center=new Vector2(655,495);right.Center=new Vector2(980,460);
                ordinary.Center=player.Center;
                Window("ordinary-selected",new[]{4,5,2});
                Require(((NpcIdentity)Get(selection,"Target")).Slot==2,"extra display does not steal ordinary main selection");
                ordinary.active=second.active=false;
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true,mouseCenter:true,radius:0));
                NativeToolExecutionChecks.Sample(context,input,new Vector2(50,50),false);Call(host,"SampleMouse");
                Window("twins-empty-circle",new[]{4,5});
                Require(!(bool)Get(selection,"HasTarget"),"local bars do not grant attack permission outside mouse range");
                Main.npc[5]=new NPC();Spawn(5,126,980,460,-4,-3);graphics.Render(Draw,Main.GameViewMatrix.ZoomMatrix);
                Require((int)Get(layer,"ProjectedRoutes")==1,"slot reuse drops only the changed line at Draw");
                right.active=Main.npc[5].active=false;
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true));
                Window("last-eye",new[]{4},8);
                Require(!(bool)Get(routes,"Shared"),"the surviving Twin retains its attack clock validation");
                left.ai[2]++;
                Call(host,"Update",(ulong)Main.GameUpdateCount);Call(layer,"Prepare");graphics.Render(Draw,Main.GameViewMatrix.ZoomMatrix);
                Require((int)Get(layer,"ProjectedRoutes")==0,"unexpected attack clock change retires the last Twin in the same update");
                left.active=false;
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true));
                player.ZoneCorrupt=true;
                var a=Spawn(6,13,470,645,8,-6);var b=Spawn(7,13,1110,660,-8,-6);var c=Spawn(8,13,800,365,2,6);
                a.dontTakeDamage=true;
                Window("split",new[]{6,7,8});
                left.active=right.active=ordinary.active=true;Main.npc[5]=right;
                left.Center=new Vector2(640,430);right.Center=new Vector2(1070,410);
                ordinary.Center=new Vector2(970,570);
                player.inventory[player.selectedItem].SetDefaults(95);
                player.inventory[54].SetDefaults(97);player.inventory[54].stack=999;
                player.releaseUseItem=true;
                NativeCombatObservationChecks.Save(host,new ObservationOptions(false,true,false,false,false,25,true,true));
                Window("twins-split-aim",new[]{2,4,5,6,7,8},36);
                // A real ItemCheck and completed-world draw share this native
                // tick. Even an exhausted optional slice cannot steal the shot.
                // Native achievements run outside this isolated world.
                const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
                var suppress=new Harmony("JueMingR.Tests.PathAchievements");
                try
                {
                    foreach(string name in new[]{"HandleSpecialEvent","HandleMining","HandleRunning"})
                        suppress.Patch(typeof(Terraria.GameContent.Achievements.AchievementsHelper).GetMethod(name,flags),
                            prefix:new HarmonyMethod(typeof(NativeCombatCadenceChecks).GetMethod("SkipAchievement",flags)));
                    var attack=Get(Get(context,"Combat"),"Attack");var work=(CombatPredictionWork)Get(host,"PredictionWork");
                    // Keep the real player on solid ground during this window.
                    // NPCs retain the same repeated correction stress as above.
                    for(int x=44;x<=54;x++)NativeToolsChecks.Tile(x,42,1);
                    int initial=player.inventory[54].stack,shots=0;
                    void Held(int frame)
                    {
                        // A held input and a second press after the vanilla
                        // cooldown. Record every birth, including its draw gap.
                        bool pressed=frame<30 || frame>=36;
                        int before=Main.projectile.Count(q=>q.active && q.type==Terraria.ID.ProjectileID.Bullet && q.owner==Main.myPlayer);
                        NativeToolExecutionChecks.Sample(context,input,ordinary.Center,pressed);
                        Call(Get(context,"Combat"),"Sample");Call(host,"SampleMouse");
                        NativeQuickItemChecks.BeginWorldStep();
                        player.Update(0);
                        Call(context,"UpdateRuntime");
                        int after=Main.projectile.Count(q=>q.active && q.type==Terraria.ID.ProjectileID.Bullet && q.owner==Main.myPlayer);
                        if(frame==0 || after>before)
                        {
                            shots+=after-before;
                            Console.WriteLine("ROUTES HELD frame="+frame+" actualBullet="+(after-before)+" hasConsumedInput="+Get(attack,"hasConsumedInput")+" requested="+Get(routes,"Requested")+" published="+Get(routes,"Count")+" budgetMs="+work.UsedMilliseconds+" exceeded="+work.Exceeded);
                            Require(after>before && (bool)Get(attack,"hasConsumedInput") && (uint)Get(attack,"consumedInputStep")==Main.GameUpdateCount,
                                "actual bullet still launches with simultaneous multi-route demand");
                        }
                    }
                    Window("held",new[]{2,4,5,6,7,8},50,hand:Held);
                    Require(shots>=2 && player.inventory[54].stack<initial,"multiple real births consume ammunition under display pressure");
                }
                finally{suppress.UnpatchAll(suppress.Id);}
                foreach(var row in Main.npc)row.active=false;
                a=Spawn(6,13,470,645,8,-6);b=Spawn(7,13,1110,660,-8,-6);c=Spawn(8,13,800,365,2,6);
                NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true));
                Main.GameViewMatrix.Zoom=new Vector2(1.2f);player.gravDir=-1;
                Window("inverted",new[]{6,7,8},12);
                Main.GameViewMatrix.Zoom=Vector2.One;player.gravDir=1;
                Window("hits",new[]{6,7,8},24,true);
                b.active=false;Window("survivors",new[]{6,8},8);
                c.active=false;a.active=false;
                Frame();Require((int)Get(routes,"Count")==0 && (int)Get(layer,"StrokeCount")==0,"no remaining target clears every route");
                Pressure(false);Pressure(true);
                NativeCombatObservationChecks.Save(host,new ObservationOptions());
                int collects=(int)Get(routes,"Collections"),near=(int)Get(routes,"NearAttempts"),far=(int)Get(routes,"FarAttempts");
                a.active=true;
                for(int i=0;i<12;i++)Frame();
                Require((int)Get(routes,"Collections")==collects && (int)Get(routes,"NearAttempts")==near &&
                    (int)Get(routes,"FarAttempts")==far && (int)Get(layer,"StrokeCount")==0,"off stops roster, simulation and drawing");
                Console.WriteLine("PASS ROUTES actual production list, lease, projection, XNA pixels and OFF work; controlled independent samples; no gameplay or FPS claim");
            }
            finally
            {
                File.WriteAllLines(Path.Combine(output,"routes.csv"),rows);
                NativeCombatObservationChecks.Save(host,new ObservationOptions());
            }
        }
    }
}
