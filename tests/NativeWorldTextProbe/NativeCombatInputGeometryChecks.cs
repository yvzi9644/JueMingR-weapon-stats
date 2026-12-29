using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Bounded R2/R3 oracles. The old predicate/merge are isolated test patches;
    // preparation, native hand consumption, birth and Replay remain production.
    internal static class NativeCombatInputGeometryChecks
    {
        const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        static object attack;static Player watched;static bool legacyDirection,legacyOrder,displace;
        static int births,enhanced,basic,prepared,turned,replays,readyBirths;static uint readyTick;static Vector2 physical;
        static readonly List<string> facts=new List<string>();
        static void StrictDirection(object __instance,ref bool __result)
        {if(legacyDirection)__result&=(int)Get(__instance,"preparedDirection")==Main.LocalPlayer.direction;}
        static void BeforeFacing(Player __0)
        {
            if(!ReferenceEquals(__0,watched))return;
            var solution=Get(attack,"currentSolution");
            if(!(bool)Get(solution,"HasPoint") || Get(solution,"Reachability").ToString()!="Reachable")return;
            prepared++;readyTick=Main.GameUpdateCount;var point=(Vector2)Get(solution,"Point");
            facts.Add("prepared direction="+watched.direction+" point="+point+" target="+Main.npc[2].Center+" independent="+Get(solution,"DirectionIndependent"));
        }
        static void AfterFacing(Player __0)
        {
            if(!ReferenceEquals(__0,watched))return;
            if(watched.direction==-1)turned++;
            if(displace && prepared>0)watched.position.X+=16;
        }
        static void Born(int __result)
        {
            if(watched==null || __result<0 || __result>=Main.maxProjectiles)return;
            var p=Main.projectile[__result];if(p.owner!=watched.whoAmI)return;births++;
            string kind=(bool)Get(attack,"hasConsumedInput") && (uint)Get(attack,"consumedInputStep")==Main.GameUpdateCount?Get(Get(attack,"consumedInput"),"Kind").ToString():"Unbound";
            if(kind=="Enhanced")Require(Get(Get(attack,"consumedInput"),"PointSemantics").ToString()=="Direction","ordinary native birth consumes the adapter's direction meaning through final input");
            if(rapidTarget!=null && p.type==285)
            {
                int index=kind=="Enhanced"?0:kind=="Basic"?1:2;
                shots[index]++;shotOwners[p]=index;
            }
            if(readyTick==Main.GameUpdateCount){readyBirths++;if(kind=="Enhanced")enhanced++;if(kind=="Basic")basic++;}
            facts.Add("birth type="+p.type+" kind="+kind+" direction="+watched.direction+" origin="+p.Center+" velocity="+p.velocity);
        }
        static Vector2[] fixedRays;
        static int interruptReplay,interruptStep,steps;
        static void Replay()
        {
            replays++;
            if(replays==interruptReplay)throw new CombatPredictionBudgetExceededException();
        }
        static void AmmoStep()
        {
            if((fixedRays!=null || trackSteps) && ++steps==interruptStep)throw new CombatPredictionBudgetExceededException();
        }
        static bool trackSteps;
        sealed class Row {internal Vector2 Direction;internal bool Center;internal float Speed;}
        // Exact pre-fix merge: finite original speed classes, real Launch gate,
        // dot threshold and stable first occurrence. New provenance is observed
        // only to identify which actual direction the old consumer selected.
        static List<Row> OldRows(Vector2 origin,AttackMotion motion,NpcTrajectory timeline,int age,bool deduplicate=true)
        {
            var rows=new List<Row>();float speed=motion.Speed;
            do
            {
                var branch=motion.WithSpeed(speed);
                if(AttackMotionCandidates.Supports(branch))foreach(var c in AttackMotionCandidates.Generate(timeline,age,origin.X,origin.Y,branch))
                {
                    var d=new Vector2(c.X,c.Y);float x=d.X*motion.Speed,y=d.Y*motion.Speed;motion.Launch(ref x,ref y);
                    if(Math.Abs((float)Math.Sqrt(x*x+y*y)-speed)>.002f)continue;
                    if(!deduplicate || !rows.Any(p=>Vector2.Dot(p.Direction,d)>.99999f))rows.Add(new Row{Direction=d,Center=c.IsCenter,Speed=speed});
                }
                if(!motion.ComponentBirthLimit || speed<16)break;speed*=.97f;
            }while(true);
            return rows;
        }
        static bool OldGenerate(Vector2 __0,AttackMotion __1,NpcTrajectory __2,int __3,ref Vector2[] __result)
        {
            if(fixedRays!=null){__result=fixedRays;return false;}
            if(!legacyOrder)return true;
            __result=OldRows(__0,__1,__2,__3).Select(r=>r.Direction).ToArray();return false;
        }
        static void OldFirst(ref float __result){if(legacyOrder)__result=float.MaxValue;}
        internal static void Run(object context)
        {
            attack=Get(Get(context,"Combat"),"Attack");var assembly=attack.GetType().Assembly;var audit=new Harmony("JueMingR.Tests.InputGeometry20261024");
            foreach(string name in new[]{"HandleSpecialEvent","HandleRunning","HandleMining"})audit.Patch(typeof(Terraria.GameContent.Achievements.AchievementsHelper).GetMethod(name,F),prefix:new HarmonyMethod(typeof(NativeCombatCadenceChecks),"SkipAchievement"));
            audit.Patch(attack.GetType().GetMethod("BalancedInputCurrent",F),postfix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(StrictDirection)));
            audit.Patch(assembly.GetType("JueMingR.TerrariaHost.Combat.CombatFacing",true).GetMethod("Apply",F),prefix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(BeforeFacing)),postfix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(AfterFacing)));
            audit.Patch(typeof(Projectile).GetMethods(F).Single(m=>m.Name=="NewProjectile" && m.GetParameters().Length==13),postfix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(Born)));
            audit.Patch(assembly.GetType("JueMingR.TerrariaHost.Combat.HostMotionAttackInputs",true).GetMethod("Generate",F),prefix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(OldGenerate)));
            audit.Patch(assembly.GetType("JueMingR.TerrariaHost.Combat.HostRepresentativeAttack",true).GetMethod("Replay",F),prefix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(Replay)));
            audit.Patch(assembly.GetType("JueMingR.TerrariaHost.Combat.HostRepresentativeAttack",true).GetMethod("LateralClearance",F),postfix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(OldFirst)));
            audit.Patch(assembly.GetType("JueMingR.TerrariaHost.Combat.HostAmmoSteeringAttack",true).GetMethod("Step",F),prefix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(AmmoStep)));
            audit.Patch(typeof(Projectile).GetMethod("Damage",F),prefix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(HealthBefore)),postfix:new HarmonyMethod(typeof(NativeCombatInputGeometryChecks),nameof(HealthAfter)));
            try
            {
                var failures=new List<string>();
                void Check(string name,Action action)
                {try{action();}catch(Exception error){failures.Add(name+": "+error.GetBaseException().Message);Console.WriteLine("INPUT-GEOMETRY FAIL "+name+" "+error);}}
                Check("R3",()=>CrossSpeed(context));
                Check("launch classes",NativeCombatBallisticMotionChecks.VerifyLaunchClasses);
                Check("SHOT17",()=>GrazingShot(context));
                // The existing integration prefix had already unlocked this
                // independent display. Give the narrow fixture the same legal
                // warm path; a cold first-click Basic is not an R2 counterexample.

                Check("R2 old",()=>FacingScene(context,true,true,ItemID.SniperRifle,ItemID.MoonlordBullet));
                Check("R2 current",()=>FacingScene(context,false,true,ItemID.SniperRifle,ItemID.MoonlordBullet));
                Check("R2 facing-off",()=>FacingScene(context,false,false,ItemID.SniperRifle,ItemID.MoonlordBullet));
                Check("R2 ordinary",()=>FacingScene(context,false,true,ItemID.FlintlockPistol,ItemID.MusketBall));
                Check("R2 high-velocity",()=>FacingScene(context,false,true,ItemID.FlintlockPistol,ItemID.HighVelocityBullet));
                Check("R2 displacement",()=>FacingScene(context,false,true,ItemID.SniperRifle,ItemID.MoonlordBullet,true));
                Check("R2 sensitive",()=>FacingScene(context,false,true,3859,ItemID.WoodenArrow,false,true));
                Check("R2 off",()=>AimOff(context));
                Check("R2 quantization",()=>BirthBoundaries(context));
                Check("rapid fire",()=>RapidFire(context));
                Require(failures.Count==0,string.Join(" | ",failures));
                Console.WriteLine("PASS CombatInputGeometryCpu actual hand/facing and bounded multi-speed birth/Replay consumers");
            }
            finally
            {
                watched=null;legacyDirection=legacyOrder=displace=false;audit.UnpatchAll(audit.Id);
                NativeCombatObservationChecks.Save(Get(context,"CombatObservation"),new ObservationOptions());NativeCombatCadenceChecks.Save(Get(context,"Combat"),new CombatOptions());
            }
        }
        static void FacingScene(object context,bool old,bool facing,int weapon,int ammo,bool move=false,bool sensitive=false)
        {
            var combat=Get(context,"Combat");var observation=Get(context,"CombatObservation");
            NativeCombatObservationChecks.Save(observation,new ObservationOptions());NativeCombatCadenceChecks.Save(combat,new CombatOptions());
            watched=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),weapon,0,0);
            foreach(var armor in watched.armor)armor.TurnToAir();watched.ResetEffects();watched.position=new Vector2(900,646);watched.velocity=Vector2.Zero;watched.direction=1;watched.releaseUseItem=true;
            watched.inventory[54].SetDefaults(ammo);watched.inventory[54].stack=999;
            foreach(var n in Main.npc)n.active=false;foreach(var p in Main.projectile)p.active=false;
            var target=Main.npc[2];target.SetDefaults(NPCID.Zombie);target.whoAmI=2;target.active=true;target.width=target.height=34;target.Center=watched.Center+new Vector2(-450,-70);target.velocity=new Vector2(-1,-.15f);target.aiStyle=-1;target.noGravity=target.noTileCollide=true;target.target=watched.whoAmI;target.life=target.lifeMax=100000;target.knockBackResist=0;
            Main.screenPosition=new Vector2(480.25f,400.75f);Main.GameViewMatrix.Zoom=Vector2.One;Main.windPhysics=false;Main.rand=new Terraria.Utilities.UnifiedRandom(7193);
            physical=watched.Center+new Vector2(240,-100);legacyDirection=old;displace=false;readyTick=uint.MaxValue;births=enhanced=basic=prepared=turned=readyBirths=0;facts.Clear();
            NativeCombatCadenceChecks.Save(combat,new CombatOptions(facing?32:0));
            NativeCombatObservationChecks.Save(observation,new ObservationOptions(false,true,false,false,false,50,true,true));
            for(int i=0;i<32;i++)NativeCombatBalancedAimChecks.StepAt(context,physical,i>=20);
            // A cold first click may legally choose Basic while its finite
            // preparation warms. Finish/release that ORIGINAL hand, then test
            // the next natural press; no timer or Source result is supplied.
            int released=0;do{NativeCombatBalancedAimChecks.StepAt(context,physical,false);released++;}while((watched.itemAnimation>0 || watched.itemTime>0 || watched.reuseDelay>0) && released<120);
            Require(watched.itemAnimation==0 && watched.itemTime==0 && watched.reuseDelay==0,"native warm hand must really finish before the measured fresh press");
            watched.ChangeDir(1);displace=move;births=enhanced=basic=prepared=turned=readyBirths=0;readyTick=uint.MaxValue;facts.Clear();
            for(int i=0;i<4;i++)NativeCombatBalancedAimChecks.StepAt(context,physical,true);
            foreach(var fact in facts)Console.WriteLine("R2 "+fact);
            Console.WriteLine("R2 HAND old="+old+" facing="+facing+" moved="+move+" weapon="+weapon+" ammo="+ammo+" prepared="+prepared+" turned="+turned+" births="+births+" enhanced="+enhanced+" basic="+basic);
            Require(prepared>0 && readyBirths>0,"R2 requires an actually prepared reachable point and that same epoch's original natural hand birth");
            if(facing)Require(turned>0,"R2 must actually execute the installed Facing owner toward the left target");
            Require(old || move || sensitive?basic>0:enhanced>0,"pure direction change retains legal enhanced input; original predicate, sensitive birth and real displacement retain Basic fallback");
            watched=null;legacyDirection=displace=false;
        }
        static void AimOff(object context)
        {
            NativeCombatObservationChecks.Save(Get(context,"CombatObservation"),new ObservationOptions());NativeCombatCadenceChecks.Save(Get(context,"Combat"),new CombatOptions());
            watched=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),ItemID.SniperRifle,0,0);watched.inventory[54].SetDefaults(ItemID.MoonlordBullet);watched.inventory[54].stack=999;watched.releaseUseItem=true;
            births=enhanced=basic=prepared=replays=0;physical=watched.Center+new Vector2(240,-100);
            for(int i=0;i<4;i++)NativeCombatBalancedAimChecks.StepAt(context,physical,i>=2);
            Require(births>0 && enhanced==0 && basic==0 && prepared==0 && replays==0,"Aim/Facing off keep original hand input and do no enhanced preparation");
            Console.WriteLine("R2 OFF births="+births+" enhanced="+enhanced+" basic="+basic+" prepared="+prepared);watched=null;
        }
        static NpcTrajectory Path(NpcIdentity identity,Vector2 center,int width,int height)
        {
            var points=Enumerable.Range(0,121).Select(t=>new NpcTrajectoryPoint(t,new NpcMotionState{Identity=identity,X=center.X-width*.5f,Y=center.Y-height*.5f,Width=width,Height=height,Active=true,CanReceive=true})).ToArray();
            return new NpcTrajectory(identity,(long)Main.GameUpdateCount-1,1,PredictionAssumption.None,PredictionStop.None,points,points.Length);
        }
        // Count real damage by the original projectile's input receipt, even
        // if contact takes place several frames after the next preparation.
        static NPC rapidTarget;
        static readonly Dictionary<Projectile,int> shotOwners=new Dictionary<Projectile,int>();
        static readonly int[] shots=new int[3],hits=new int[3];
        static void HealthBefore(out int __state){__state=rapidTarget?.life??0;}
        static void HealthAfter(Projectile __instance,int __state)
        {
            if(rapidTarget==null || rapidTarget.life>=__state || !shotOwners.TryGetValue(__instance,out int index))return;
            hits[index]++;shotOwners.Remove(__instance);
        }
        static void RapidFire(object context)
        {
            var host=Get(context,"CombatObservation");
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            watched=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),1553,0,0);
            watched.inventory[54].SetDefaults(1350);watched.inventory[54].stack=999;watched.releaseUseItem=true;
            Main.rand=new Terraria.Utilities.UnifiedRandom(7193);Main.GameViewMatrix.Zoom=Vector2.One;Main.windPhysics=false;
            var friendly=Main.npc[3];friendly.SetDefaults(611);friendly.whoAmI=3;friendly.active=true;
            friendly.Center=watched.Center+new Vector2(-48,-30);friendly.aiStyle=-1;friendly.noGravity=true;
            rapidTarget=Main.npc[2];rapidTarget.SetDefaults(689);rapidTarget.whoAmI=2;rapidTarget.active=true;
            rapidTarget.Center=watched.Center+new Vector2(90,-73);rapidTarget.aiStyle=-1;rapidTarget.noGravity=true;
            rapidTarget.life=rapidTarget.lifeMax=100000;rapidTarget.knockBackResist=0;
            try
            {
                Require(friendly.friendly && !rapidTarget.friendly && Main.dayTime,"611 friendly and daylight 689 hostile, no night transformation");
                NativeCombatObservationChecks.Save(host,new ObservationOptions(false,true,false,false,false,50,true,true));
                var cursor=watched.Center+new Vector2(-160,0);
                replays=0;
                for(int i=0;i<70;i++)NativeCombatBalancedAimChecks.StepAt(context,cursor,i>=20 && i<60);
                Console.WriteLine("SHOT17 rapid daylight target="+rapidTarget.type+" shots E/B/unbound="+string.Join("/",shots)+" damage E/B/unbound="+string.Join("/",hits)+" replays="+replays);
                Require(rapidTarget.type==689 && friendly.type==611 && shots[0]>0 && hits[0]>0 && replays>0,
                    "real hand and native projectile damage reach the diagonal hostile receiver");
            }
            finally{watched=null;rapidTarget=null;shotOwners.Clear();}
        }
        static void GrazingShot(object context)
        {
            var player=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),1553,0,0);
            player.inventory[54].SetDefaults(1350);player.inventory[54].stack=999;
            var originalTiles=Main.tile;int width=Main.maxTilesX,height=Main.maxTilesY;
            var terrain=Get(attack,"terrain");var host=attack.GetType().Assembly;
            var origin=new Vector2(1760,2379);var centre=new Vector2(1735,2159);
            var oldPoint=new Vector2(66.46948f,-7476.555f);
            var receiver=new Rectangle(1726,2142,18,34);
            var motion=new AttackMotion(16.6f,0,0,3,5,5,600,componentBirthLimit:true,maxFallSpeed:16);
            try
            {
                Main.tile=new Tile[192,192];Main.maxTilesX=Main.maxTilesY=192;
                for(int x=0;x<192;x++)for(int y=0;y<192;y++)Main.tile[x,y]=new Tile();
                Main.screenPosition=new Vector2(1280,2059);Main.windPhysics=false;Call(terrain,"Reset");
                var path=Path(new NpcIdentity(1,new object(),2,1,689,689),centre,18,34);
                var clock=NativeCombatAimChecks.PhaseClock(attack,path,"BeforeNpc");
                var birth=host.GetType("JueMingR.TerrariaHost.Combat.HostAttackModels",true).GetMethod("NativeLaunchVelocity",F);
                var prepare=host.GetType("JueMingR.TerrariaHost.Combat.HostRepresentativeAttack",true).GetMethod("PrepareMotion",F);
                Func<Vector2,Projectile> launch=aim=>
                {
                    var p=new Projectile();p.SetDefaults(285);p.active=true;p.owner=player.whoAmI;p.Center=origin;p.damage=40;
                    p.velocity=(Vector2)birth.Invoke(null,new object[]{player,origin,aim,16.6f,player.direction});
                    motion.Launch(ref p.velocity.X,ref p.velocity.Y);return p;
                };
                fixedRays=new[]{(oldPoint-origin)/10000,(centre-origin).SafeNormalize(Vector2.UnitX)};
                Vector2 Select(bool old,bool interrupt)
                {
                    replays=steps=0;interruptReplay=interrupt?2:0;legacyOrder=old;
                    var value=prepare.Invoke(null,new object[]{player,path,origin,clock,terrain,motion,launch,0});
                    var point=(Vector2)Get(value,"Point");
                    Console.WriteLine("SHOT17 legacy="+old+" interrupted="+interrupt+" rays=2 replays="+replays+" steps="+steps+" point="+point+" velocity="+launch(point).velocity+" receive="+Get(value,"ReceiveTick"));
                    Require(Get(value,"Reachability").ToString()=="Reachable" && replays==(old?1:2) && steps<=30,"complete reachable prefix retained within two candidate replays");
                    return point;
                }
                var prior=Select(true,false);var chosen=Select(false,false);
                Require(Select(false,true)==prior && Vector2.Distance(prior,oldPoint)<.02f &&
                    Vector2.Distance((chosen-origin).SafeNormalize(Vector2.UnitX),fixedRays[1])<.00001f,"graze improves unless comparison was interrupted");
                // The only open direction still counts if the budget expires
                // inside the very first optional subupdate, before comparison.
                fixedRays=new[]{fixedRays[0]};interruptReplay=0;interruptStep=14;replays=steps=0;
                var stopped=prepare.Invoke(null,new object[]{player,path,origin,clock,terrain,motion,launch,0});
                Require(steps==14 && replays==1 && Get(stopped,"Reachability").ToString()=="Reachable" &&
                    (Vector2)Get(stopped,"Point")==prior && (int)Get(stopped,"ReceiveTick")==5,
                    "optional terrain interruption preserves the only proven graze and its first tick");
                interruptStep=0;fixedRays=null;
                // The recording supplies only the initial velocity. The fixed
                // receive frame and spread variants are constructed controls.
                int First(Vector2 velocity,out int overlap)
                {
                    var position=origin-new Vector2(2.5f);overlap=0;
                    for(int step=1;step<=15;step++)
                    {
                        position+=velocity;if(step<13)continue;
                        var box=new Rectangle((int)position.X,(int)position.Y,5,5);
                        if(step==13)overlap=Math.Min(box.Right-receiver.Left,receiver.Right-box.Left);
                        if(box.Intersects(receiver))return step;
                    }
                    return -1;
                }
                Require(First(new Vector2(-2.750492f,-15.89378f),out int edge)==-1 && edge==0,"recorded velocity touches then misses on steps 13-15");
                foreach(float drift in new[]{0f,-.02f,-.025f,-.03f})
                foreach(var point in new[]{prior,centre,chosen})
                {
                    var screen=point-Main.screenPosition;
                    var delta=Main.screenPosition+new Vector2((int)screen.X,(int)screen.Y)-origin;
                    var velocity=delta*(16.6f/delta.Length())+new Vector2(drift);
                    var npc=Main.npc[2];npc.SetDefaults(689);npc.whoAmI=2;npc.active=true;npc.Hitbox=receiver;npc.life=npc.lifeMax=100000;
                    int slot=Projectile.NewProjectile(player.GetProjectileSource_Item(player.HeldItem),origin,velocity,285,40,0,player.whoAmI);
                    var actual=Main.projectile[slot];var initial=actual.velocity;
                    int first=First(initial,out int overlap);
                    for(int i=0;i<5 && actual.active;i++){NativeQuickItemChecks.BeginWorldStep();actual.Update(slot);}
                    bool damaged=npc.life<100000;actual.active=false;npc.active=false;
                    Console.WriteLine("SHOT17 constructed spread="+drift+" point="+point+" velocity="+initial+" overlapX13="+overlap+" first="+first+" nativeDamage="+damaged);
                    Require(damaged==(first>0) && (point==prior?(drift==0?overlap==1:drift!=-.025f || first<0):damaged && overlap>4),"independent integer trajectory agrees with native Damage");
                }
                // Real Generate + quantized launch, without a supplied ray list.
                // The controls are integer cursor deltas chosen by first-box
                // scoring in the same scenes. Only the target position changes.
                foreach(var n in Main.npc)n.active=false;foreach(var q in Main.projectile)q.active=false;
                void Diagonal(Vector2 target,Vector2 middle,Vector2 edgeInput,int entry,float spread)
                {
                    var timeline=Path(new NpcIdentity(1,new object(),2,1,689,689),target,18,34);
                    var phase=NativeCombatAimChecks.PhaseClock(attack,timeline,"BeforeNpc");
                    replays=steps=0;trackSteps=true;
                    var value=prepare.Invoke(null,new object[]{player,timeline,origin,phase,terrain,motion,launch,0});
                    trackSteps=false;
                    var screen=(Vector2)Get(value,"Point")-Main.screenPosition;
                    var selected=Main.screenPosition+new Vector2((int)screen.X,(int)screen.Y)-origin;
                    Console.WriteLine("SHOT17 diagonal target="+target+" selected="+selected+" receive="+Get(value,"ReceiveTick")+" replays="+replays+" steps="+steps);
                    Require(Get(value,"Reachability").ToString()=="Reachable" && (int)Get(value,"ReceiveTick")==1+(entry-1)/3 &&
                        selected==middle && replays==1 && steps==entry+1,
                        "diagonal entry followed by a deep overlap retains the quantized centre and stops immediately");
                    foreach(float drift in new[]{0f,spread})
                    foreach(var delta in new[]{selected,edgeInput})
                    {
                        var velocity=delta*(16.6f/delta.Length())+new Vector2(drift);
                        var npc=Main.npc[2];npc.SetDefaults(689);npc.whoAmI=2;npc.active=true;npc.Center=target;npc.life=npc.lifeMax=100000;
                        Require(npc.width==18 && npc.height==34,"native daylight receiver matches the predicted dimensions");
                        int slot=Projectile.NewProjectile(player.GetProjectileSource_Item(player.HeldItem),origin,velocity,285,40,0,player.whoAmI);
                        var actual=Main.projectile[slot];
                        for(int i=0;i<5 && actual.active;i++){NativeQuickItemChecks.BeginWorldStep();actual.Update(slot);}
                        bool damaged=npc.life<100000;actual.active=false;npc.active=false;
                        Console.WriteLine("SHOT17 diagonal target="+target+" delta="+delta+" drift="+drift+" nativeDamage="+damaged);
                        Require(damaged==(drift==0 || delta==selected),"both inputs hit without spread, only the through shot survives this perturbation");
                    }
                }
                Diagonal(new Vector2(1647,2547),new Vector2(-5581,8297),new Vector2(-6197,7848),11,-.025f);
                Diagonal(new Vector2(1811,2315),new Vector2(6232,-7820),new Vector2(7415,-6709),4,.2f);
            }
            finally
            {
                Main.tile=originalTiles;Main.maxTilesX=width;Main.maxTilesY=height;
                interruptReplay=interruptStep=0;fixedRays=null;trackSteps=legacyOrder=false;Call(terrain,"Reset");
            }
        }
        static void BirthBoundaries(object context)
        {
            var host=attack.GetType().Assembly;var player=Main.LocalPlayer;
            var birth=host.GetType("JueMingR.TerrariaHost.Combat.HostThornAttack",true).GetMethods(F).Single(m=>m.Name=="BirthVelocity" && m.GetParameters().Length==5);
            // A floating nonzero aim can quantize to the exact muzzle. The
            // dependence is measured AFTER that same original quantization.
            Main.screenPosition=Vector2.Zero;player.gravDir=1;var origin=new Vector2(100,100);var args=new object[]{player,origin,origin+new Vector2(.3f,.4f),18f,null};birth.Invoke(null,args);
            Require((bool)args[4],"quantized-zero fallback remains direction-sensitive");args[2]=origin+new Vector2(1.3f,.4f);birth.Invoke(null,args);Require(!(bool)args[4],"nonzero native cursor delta is direction-independent");
            var solutionType=host.GetType("JueMingR.TerrariaHost.Combat.HostAttackSolution",true);Require(!(bool)Get(Activator.CreateInstance(solutionType),"DirectionIndependent"),"unknown/default/custom solution keeps strict direction qualification");
            Console.WriteLine("R2 BOUNDARY quantized-zero=strict nonzero=independent unknown-default=strict");
        }
        static void CrossSpeed(object context)
        {
            var player=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),ItemID.SniperRifle,0,0);player.position=new Vector2(700,350);player.inventory[54].SetDefaults(ItemID.MoonlordBullet);player.inventory[54].stack=999;
            foreach(var n in Main.npc)n.active=false;foreach(var p in Main.projectile)p.active=false;
            for(int x=3;x<Main.maxTilesX-3;x++)for(int y=3;y<Main.maxTilesY-3;y++)Main.tile[x,y].ClearEverything();
            var host=attack.GetType().Assembly;var terrain=Get(attack,"terrain");Call(terrain,"Reset");
            var origin=(Vector2)host.GetType("JueMingR.TerrariaHost.Combat.HostAttackModels",true).GetMethod("LaunchOrigin",F,null,new[]{typeof(Player),typeof(Item)},null).Invoke(null,new object[]{player,player.HeldItem});
            var motion=new AttackMotion(18,0,0,6,4,4,600,AttackConfidence.Representative,componentBirthLimit:true,maxFallSpeed:16);
            var identity=new NpcIdentity(1,new object(),2,1,1,1);bool found=false;int searches=0;
            foreach(float distance in new[]{220f,350f,500f,700f})foreach(float degrees in new[]{16.7f,20f,25f,30f})
            {
                searches++;var center=origin+MathHelper.ToRadians(degrees).ToRotationVector2()*distance;var path=Path(identity,center,150,100);var rows=OldRows(origin,motion,path,-1);
                if(rows.Count==0 || rows[0].Center || !rows.Any(r=>r.Center))continue;
                // Invoke the real representative consumer with a deterministic
                // ordinary birth. Its production Replay still decides contact.
                var clock=NativeCombatAimChecks.PhaseClock(attack,path,"BeforeNpc");
                Func<Vector2,Projectile> birth=aim=>
                {
                    var p=new Projectile();p.SetDefaults(638);p.active=true;p.owner=player.whoAmI;p.Center=origin;
                    p.velocity=(Vector2)host.GetType("JueMingR.TerrariaHost.Combat.HostThornAttack",true).GetMethod("BirthVelocity",F,null,new[]{typeof(Player),typeof(Vector2),typeof(Vector2),typeof(float)},null).Invoke(null,new object[]{player,origin,aim,18f});
                    while(p.velocity.X>=16 || p.velocity.X<=-16 || p.velocity.Y>=16 || p.velocity.Y< -16)p.velocity*=.97f;return p;
                };
                var prepare=host.GetType("JueMingR.TerrariaHost.Combat.HostRepresentativeAttack",true).GetMethod("PrepareMotion",F);
                legacyOrder=true;replays=0;var old=prepare.Invoke(null,new object[]{player,path,origin,clock,terrain,motion,birth,0});int oldReplays=replays;
                legacyOrder=false;replays=0;var current=prepare.Invoke(null,new object[]{player,path,origin,clock,terrain,motion,birth,0});int newReplays=replays;
                if(Get(old,"Reachability").ToString()!="Reachable" || Get(current,"Reachability").ToString()!="Reachable")continue;
                var oldDirection=((Vector2)Get(old,"Point")-origin).SafeNormalize(Vector2.UnitX);var newDirection=((Vector2)Get(current,"Point")-origin).SafeNormalize(Vector2.UnitX);
                var oldRow=rows.OrderBy(r=>Vector2.DistanceSquared(r.Direction,oldDirection)).First();var newRow=rows.OrderBy(r=>Vector2.DistanceSquared(r.Direction,newDirection)).First();
                if(oldRow.Center || !newRow.Center || oldRow.Speed<=newRow.Speed)continue;
                var born=birth((Vector2)Get(current,"Point"));
                Console.WriteLine("R3 FROZEN distance="+distance+" degrees="+degrees+" raw=18 box=150x100 candidates="+rows.Count+" oldCenter="+oldRow.Center+" oldSpeed="+oldRow.Speed+" newCenter="+newRow.Center+" newSpeed="+newRow.Speed+" oldReplays="+oldReplays+" newReplays="+newReplays+" oldPoint="+Get(old,"Point")+" newPoint="+Get(current,"Point")+" actualBirth="+born.velocity+" reach="+Get(current,"Reachability"));
                Require(Vector2.DistanceSquared(oldDirection,newDirection)>.000001f && Math.Abs(born.velocity.Length()-newRow.Speed)<.002f,"R3 final consumer selects a different real centre vector at its legal native birth speed");
                found=true;
                // Block the common centre ray with one actual tile. The same
                // producer/consumer must retain its legal rectangle-edge lane.
                int tx=(int)(origin.X+newDirection.X*distance*.5f)/16,ty=(int)(origin.Y+newDirection.Y*distance*.5f)/16;
                NativeToolsChecks.Tile(tx,ty,1);Call(terrain,"Reset");replays=0;
                var side=prepare.Invoke(null,new object[]{player,path,origin,clock,terrain,motion,birth,0});
                var sideDirection=((Vector2)Get(side,"Point")-origin).SafeNormalize(Vector2.UnitX);var sideRow=rows.OrderBy(r=>Vector2.DistanceSquared(r.Direction,sideDirection)).First();
                Console.WriteLine("R3 SIDE tile="+tx+","+ty+" centre="+sideRow.Center+" reach="+Get(side,"Reachability")+" replays="+replays+" point="+Get(side,"Point"));
                Require(Get(side,"Reachability").ToString()=="Reachable" && !sideRow.Center,"blocked centre preserves an actual reachable edge side lane");
                Main.tile[tx,ty].ClearEverything();Call(terrain,"Reset");
                var generate=host.GetType("JueMingR.TerrariaHost.Combat.HostMotionAttackInputs",true).GetMethod("Generate",F);
                var single=motion.WithSpeed(15);var expected=OldRows(origin,single,path,-1).Select(r=>r.Direction).ToArray();var actual=(Vector2[])generate.Invoke(null,new object[]{origin,single,path,-1});
                Require(expected.SequenceEqual(actual),"single speed preserves the actual prior candidate vectors/order");
                NearCoincidence(generate,origin,motion,identity);
                Console.WriteLine("R3 bounded-search-cases="+searches+" maximum=16 single-count="+actual.Length);
                return;
            }
            Require(found,"bounded 4x4 geometry search must witness old reachable edge/new reachable slower centre through actual PrepareMotion/Replay");
            Console.WriteLine("R3 bounded-search-cases="+searches+" maximum=16");
        }
        static void NearCoincidence(MethodInfo generate,Vector2 origin,AttackMotion motion,NpcIdentity identity)
        {
            motion=motion.WithUpdates(1,1);
            // Two finite receive windows straddle the real X=16 birth gate.
            // At substep12 the first rectangle's expanded top edge proposes
            // 27.3 degrees at speed18. At substep48 its 1px successor has a
            // 27.2-degree centre at speed18*.97. They share the old dot bucket,
            // but have distinct actual native launch classes and vectors.
            var edgeDirection=MathHelper.ToRadians(27.3f).ToRotationVector2();var centerDirection=MathHelper.ToRadians(27.2f).ToRotationVector2();
            var first=origin+edgeDirection*(18*12);var later=origin+centerDirection*(18*.97f*48);
            var points=Enumerable.Range(0,121).Select(t=>new NpcTrajectoryPoint(t,new NpcMotionState{Identity=identity,X=0,Y=0,Width=1,Height=1,Active=true,CanReceive=false})).ToArray();
            points[11]=new NpcTrajectoryPoint(11,new NpcMotionState{Identity=identity,X=first.X-75,Y=first.Y+.95f,Width=150,Height=100,Active=true,CanReceive=true});
            points[47]=new NpcTrajectoryPoint(47,new NpcMotionState{Identity=identity,X=later.X-.5f,Y=later.Y-.5f,Width=1,Height=1,Active=true,CanReceive=true});
            var path=new NpcTrajectory(identity,(long)Main.GameUpdateCount-1,1,PredictionAssumption.None,PredictionStop.None,points,points.Length);
            var all=OldRows(origin,motion,path,-1,false);var old=OldRows(origin,motion,path,-1);
            foreach(var row in all)Console.WriteLine("R3 NEAR ROW center="+row.Center+" speed="+row.Speed+" direction="+row.Direction);
            var edge=old.FirstOrDefault(r=>!r.Center && Vector2.Dot(r.Direction,edgeDirection)>.9999999f);
            var center=all.FirstOrDefault(r=>r.Center && Vector2.Dot(r.Direction,centerDirection)>.9999999f && Math.Abs(r.Speed-17.46f)<.002f);
            Require(edge!=null && center!=null && Vector2.Dot(edge.Direction,center.Direction)>.99999f,"both actual inverse-region proposals cross the intended birth/dedup boundary");
            var actual=(Vector2[])generate.Invoke(null,new object[]{origin,motion,path,-1});
            Require(actual.Any(d=>Vector2.DistanceSquared(d,center.Direction)<.000000000001f) && !actual.Any(d=>d==edge.Direction),"promoted near-coincident row must retain the true centre vector and replace the old edge");
            Console.WriteLine("R3 NEAR windows=2 oldEdge="+edge.Direction+" trueCenter="+center.Direction+" dot="+Vector2.Dot(edge.Direction,center.Direction)+" oldCount="+old.Count+" newCount="+actual.Length);
        }
    }
}
