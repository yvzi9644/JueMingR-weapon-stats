using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Births are read before their first Update can change speed, position or
    // lifetime. The fixture never calls the ability, fabricates a channel, moves
    // the fox, registers a source or supplies selection/prediction to the Host.
    internal static class NativeCombatFoxsparksChecks
    {
        private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        private const string Fault="isolated Foxsparks native AI fault";
        private static readonly Vector2 Mouse=new Vector2(518,456);
        private static Witness witness;

        private sealed class Witness
        {
            internal Player Player;
            internal NPC Target;
            internal Projectile Body;
            internal Item Summoner;
            internal object Attack;
            internal int Type,Key,Summons,Steps,BasicAttempts,Selections,X,Y;
            internal float Speed;
            internal Vector2 RawPoint;
            internal bool InjectFault,FaultSawBorrowed,ChatAtNextBody;
            internal readonly List<Flame> Flames=new List<Flame>();
            internal readonly List<Flame> Fireballs=new List<Flame>();
        }
        private struct Flame
        {
            internal int Step;
            internal Vector2 Origin,Velocity,FactoryVelocity,Manual,Target;
            internal float GravDir,PlayerY;
            internal bool Borrowed,Basic;
        }

        internal static void Run(object context)
        {
            var tools=Get(context,"Tools");var combat=Get(context,"Combat");var host=Get(context,"CombatObservation");var attack=Get(combat,"Attack");
            Require((bool)Get(tools,"Available") && (bool)Get(combat,"Available"),"Foxsparks fixture uses installed Tools and Combat");
            var hooks=tools.GetType().Assembly.GetType("JueMingR.TerrariaHost.Tools.ToolHooks",true);
            var setupError=hooks.GetProperty("FoxsparksSetupError",Flags)?.GetValue(null);
            Require(setupError==null,"isolated Foxsparks hand ABI installed: "+setupError);
            var settings=(CombatSettings)Get(combat,"Settings");var savedCombat=settings.Value;var savedObservation=(ObservationOptions)Get(host,"Options");
            bool savedRightRelease=Main.mouseRightRelease;
            var audit=new Harmony("JueMingR.Tests.FoxsparksOriginal");
            try
            {
                var ai=AccessTools.Method(typeof(Projectile),"AI",Type.EmptyTypes);
                audit.Patch(ai,prefix:new HarmonyMethod(typeof(NativeCombatFoxsparksChecks),nameof(BeforeBody)){priority=Priority.First});
                audit.Patch(ai,prefix:new HarmonyMethod(typeof(NativeCombatFoxsparksChecks),nameof(NativeFault)){priority=Priority.Last});
                var factory=typeof(Projectile).GetMethod("NewProjectile",Flags,null,new[]{typeof(IEntitySource),typeof(float),typeof(float),typeof(float),typeof(float),typeof(int),typeof(int),typeof(float),typeof(int),typeof(float),typeof(float),typeof(float),typeof(NewProjectileModifier)},null);
                Require(factory!=null,"observe the actual scalar factory used by AI_026");
                audit.Patch(factory,postfix:new HarmonyMethod(typeof(NativeCombatFoxsparksChecks),nameof(Born)));
                audit.Patch(attack.GetType().GetMethod("TryBasicInputCore",Flags),prefix:new HarmonyMethod(typeof(NativeCombatFoxsparksChecks),nameof(BasicAttempt)));
                audit.Patch(Get(host,"Selection").GetType().GetMethod("Update",Flags),prefix:new HarmonyMethod(typeof(NativeCombatFoxsparksChecks),nameof(SelectionUpdate)));
                foreach(string name in new[]{"HandleSpecialEvent","HandleRunning","HandleMining"})
                    audit.Patch(typeof(Terraria.GameContent.Achievements.AchievementsHelper).GetMethod(name,Flags),prefix:new HarmonyMethod(typeof(NativeCombatCadenceChecks),"SkipAchievement"));

                NativeCombatCadenceChecks.Save(combat,new CombatOptions());
                using(NativeCombatUsageChecks.ObserveDrawSteps())
                {
                    Exercise(context,host,attack,ItemID.PalworldMinionFoxsparks,ProjectileID.PalworldMinionFoxsparks,5f,false);
                    Exercise(context,host,attack,ItemID.PalworldMinionTrustyFoxsparks,ProjectileID.PalworldMinionTrustyFoxsparks,10.5f,true);
                }
            }
            finally
            {
                witness=null;Main.mouseRightRelease=savedRightRelease;Main.ProjectileUpdateLoopIndex=-1;
                audit.UnpatchAll(audit.Id);
                NativeCombatObservationChecks.Save(host,savedObservation);NativeCombatCadenceChecks.Save(combat,savedCombat);
            }
        }

        private static void Exercise(object context,object host,object attack,int itemType,int bodyType,float speed,bool reverse)
        {
            witness=null;
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            var p=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),itemType,0,0);
            const int defaultFloor=43,reverseFloor=48;
            if(reverse)
            {
                // Use the default floor as the inverted room's roof. An
                // overhead tile at row 38 is beyond BordersMovement's 640px
                // margin, where vanilla resets gravDir before projectile AI.
                Require((defaultFloor+1)*16>Main.topWorld+640f,"inverted room roof is inside the original player boundary");
                for(int x=36;x<=55;x++)NativeToolsChecks.Tile(x,reverseFloor,1);
            }
            p.position=new Vector2(700,(reverse?reverseFloor:defaultFloor)*16-p.height);p.ResetEffects();p.ResetFallDamage();p.releaseUseItem=true;
            p.statMana=p.statManaMax=p.statManaMax2=200;p.MinionAttackTargetNPC=-1;
            p.inventory[1].SetDefaults(ItemID.CopperPickaxe);p.inventory[2].SetDefaults(itemType);
            Main.screenPosition=new Vector2(380,350);Main.GameViewMatrix.Zoom=Vector2.One;Main.rand=new Terraria.Utilities.UnifiedRandom(6503);
            var w=witness=new Witness{Player=p,Attack=attack,Type=bodyType,Speed=speed};
            Step(context,false);Step(context,true);
            Require(w.Summons==1 && w.Body!=null && w.Body.active && w.Flames.Count==0 && ReferenceEquals(w.Summoner,p.inventory[0]),
                "first left press creates the real native summoned body, not a held flame: "+itemType);
            Require(w.Body.MaxUpdates==1,"native Foxsparks body has one AI step per fixture world update");
            // The duplicate item is legal inventory and a different reference
            // and slot from the real summon. The native hotbar admits the swap.
            Select(context,p,1);Select(context,p,2);Ready(context,p);
            Require(!ReferenceEquals(w.Summoner,p.HeldItem) && p.HeldItem.type==itemType,"new native hand has a different source item from first summon");

            if(reverse){p.AddBuff(BuffID.Gravitation,600);p.gravDir=-1;}
            w.Target=Receiver(2,new Vector2(908,572));
            var cache=(NpcPredictionCache)Get(Get(host,"Prediction"),"Cache");
            int steps=NativeCombatUsageChecks.ObservedNpcSteps,scans=w.Selections;
            Burst(context,w,9,1,false,false,reverse,"OFF first and repeated 1106");
            Require(w.Selections==scans && NativeCombatUsageChecks.ObservedNpcSteps==steps && cache.Required==0,"OFF hand yields no selection, prediction steps or demand");

            Aim(host,true);
            steps=NativeCombatUsageChecks.ObservedNpcSteps;scans=w.Selections;
            Burst(context,w,8,4,true,true,reverse,"same native hold enabled in flight");
            Require(w.Selections>scans && NativeCombatUsageChecks.ObservedNpcSteps==steps && cache.Required==0,"steady Basic consumes shared selection without starting prediction work");
            if(!reverse)
            {
                FaultAndRecover(context,w);
                Burst(context,w,3,4,true,true,false,"before late chat ownership");
                // Occupy UI after Player.Update but before the next real
                // projectile AI. The channel stays native; only aim is denied.
                w.ChatAtNextBody=true;
                try{Burst(context,w,1,1,false,false,false,"chat owns input on the real firing substep");}
                finally{Main.drawingPlayerChat=false;}
            }

            w.Target.active=false;
            Burst(context,w,4,4,false,true,reverse,"no current receiver returns to the physical ray");
            w.Target.active=true;
            Burst(context,w,4,4,true,true,reverse,"new live selection resumes the same valid hold");

            Aim(host,false);
            steps=NativeCombatUsageChecks.ObservedNpcSteps;scans=w.Selections;
            Burst(context,w,4,4,false,false,reverse,"Aim disabled while native hold continues");
            Require(w.Selections==scans && NativeCombatUsageChecks.ObservedNpcSteps==steps && cache.Required==0,"disabling the hand retires all F06 selection/prediction work");
            int flames=w.Flames.Count,attempts=w.BasicAttempts;
            Ready(context,p);
            Require(w.Flames.Count==flames && w.BasicAttempts==attempts && !p.channel && w.Body.ai[0]<1000,"physical release finishes the original hold without another flame or input attempt");

            Aim(host,true);Step(context,false);
            Burst(context,w,9,1,true,true,reverse,"fresh naturally admitted hold first and later 1106");
            p.selectedItemState.Select(1);
            flames=w.Flames.Count;attempts=w.BasicAttempts;
            // The pending hotbar input closes vanilla channel before its next
            // four-substep opportunity, even though the physical button stays down.
            for(int i=0;i<4;i++)Step(context,true);
            Require(!p.channel && w.Flames.Count==flames && w.BasicAttempts==attempts,"switch-away with left held cannot inherit the old flame or borrow its cursor");
            Select(context,p,0);Ready(context,p);
            Require(w.Summons==1 && w.Body.active && (int)w.Body.key==w.Key,"toggle/switch/release keep the one originally summoned fox");
            if(!reverse)
            {
                ReboundPrimary(context,host,w);
                RightAndFireball(context,w);
            }
            Console.WriteLine("PASS Foxsparks original "+itemType+" body="+bodyType+" speed="+speed+" reverse="+reverse+" flames="+w.Flames.Count+" basic-attempts="+w.BasicAttempts);
        }

        private static void Burst(object context,Witness w,int updates,int first,bool assisted,bool attempt,bool reverse,string stage,Action reboundPress=null)
        {
            int start=w.Steps,born=w.Flames.Count,checks=w.BasicAttempts;
            for(int i=0;i<updates;i++)
            {
                if(reboundPress==null)Step(context,true);else reboundPress();
            }
            int[] expected=Enumerable.Range(1,updates).Where(i=>i>=first && (i-first)%4==0).ToArray();
            var flames=w.Flames.Skip(born).ToArray();
            Require(w.Steps==start+updates && w.Player.channel && w.Summons==1 && (int)w.Body.key==w.Key,"original per-step active body/hand: "+stage);
            Require(flames.Select(f=>f.Step-start).SequenceEqual(expected),"single native 1106 on first and every fourth body AI only: "+stage+" actual="+string.Join(",",flames.Select(f=>f.Step-start)));
            Require(w.BasicAttempts-checks==(attempt?expected.Length:0),"only enabled native firing substeps try Basic; cooldown and OFF do not: "+stage);
            foreach(var f in flames)
            {
                var actual=Vector2.Normalize(f.Velocity);
                var raw=Vector2.Normalize(f.Manual-f.Origin);
                var goal=Vector2.Normalize(f.Target-f.Origin);
                float speed=f.Velocity.Length(),gravity=reverse?-1f:1f;
                Require(Math.Abs(speed-w.Speed)<.001f,"native 1106 initial speed: "+stage+" body="+w.Type+" bodyAI="+(f.Step-start)+
                    " expected="+w.Speed+" actual="+speed.ToString("R")+" factoryVelocity="+f.FactoryVelocity+" bornVelocity="+f.Velocity+" gravDir="+f.GravDir);
                Require(f.GravDir==gravity,"native player gravity at 1106 birth: "+stage+" body="+w.Type+" bodyAI="+(f.Step-start)+
                    " expected="+gravity+" actual="+f.GravDir+" playerY="+f.PlayerY.ToString("R")+" borderY="+(Main.topWorld+640f)+" speed="+speed.ToString("R"));
                Require(Vector2.Dot(actual,assisted?goal:raw)>.998f && (!assisted || Vector2.Dot(actual,raw)<.65f) &&
                    f.Borrowed==assisted && f.Basic==assisted,"actual born direction, viewport/physical cursor and Basic receipt agree: "+stage+" velocity="+f.Velocity+" raw="+raw+" target="+goal);
            }
        }
        private static void FaultAndRecover(object context,Witness w)
        {
            // Finish the three native cooldown substeps. Fault injection runs
            // after the existing ToolHooks prefix and before the real AI body.
            Burst(context,w,3,4,true,true,false,"before native exception");
            int born=w.Flames.Count,checks=w.BasicAttempts;w.InjectFault=true;
            bool propagated=false;
            try{Step(context,true);}catch(InvalidOperationException error) when(error.Message==Fault){propagated=true;}
            finally{Main.ProjectileUpdateLoopIndex=-1;}
            Require(propagated && w.FaultSawBorrowed && w.Flames.Count==born && w.BasicAttempts==checks+1 && Main.mouseX==w.X && Main.mouseY==w.Y,
                "actual AI exception propagates and its borrowed cursor is returned without a synthetic flame");
            Burst(context,w,1,1,true,true,false,"next real AI after exception");
        }
        private static void ReboundPrimary(object context,object host,Witness w)
        {
            var input=Get(context,"Input");var combat=Get(context,"Combat");
            var binding=PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard].KeyStatus["MouseLeft"];
            var saved=binding.ToArray();var key=new[]{Keys.J};
            Action press=()=>
            {
                // Drive the profile's actual keyboard mapping and Player.Update,
                // with both mouse buttons up; never force a trigger or channel.
                NativeCombatCadenceChecks.Step(context,false,false,0,key,Mouse);
                Require(Main.keyState.IsKeyDown(key[0]) && !(bool)Get(input,"RawMouseLeft") && PlayerInput.Triggers.Current.MouseLeft &&
                    (bool)Get(combat,"Left") && w.Player.controlUseItem,"rebound keyboard key reaches native primary-use control without physical Mouse1");
                Require(Main.mouseX==NativeCombatCadenceChecks.ManualMouseX && Main.mouseY==NativeCombatCadenceChecks.ManualMouseY,"rebound primary use returns the physical cursor");
            };
            try
            {
                binding.Clear();binding.Add(key[0].ToString());
                Aim(host,false);
                Burst(context,w,5,1,false,false,false,"rebound primary OFF gives real manual 1106",press);
                Ready(context,w.Player);
                Aim(host,true);Step(context,false);
                Burst(context,w,5,1,true,true,false,"rebound primary ON assists a fresh native hold",press);
                Ready(context,w.Player);
            }
            finally{binding.Clear();binding.AddRange(saved);}
        }
        private static void RightAndFireball(object context,Witness w)
        {
            var nativeTarget=Receiver(3,new Vector2(475,636));
            Step(context,false);Main.mouseRightRelease=true;
            int flames=w.Flames.Count,queries=w.BasicAttempts;
            NativeCombatCadenceChecks.Step(context,false,true,0,point:nativeTarget.Center);
            Require(w.Player.MinionAttackTargetNPC==nativeTarget.whoAmI && !w.Player.channel && w.Flames.Count==flames && w.BasicAttempts==queries &&
                Main.mouseX==NativeCombatCadenceChecks.ManualMouseX && Main.mouseY==NativeCombatCadenceChecks.ManualMouseY,
                "native right press independently designates the mouse-side NPC, never the shared aim receiver or a held flame");
            int balls=w.Fireballs.Count;
            for(int i=0;i<150 && w.Fireballs.Count==balls;i++)Step(context,false);
            Require(w.Fireballs.Count>balls && w.Flames.Count==flames && w.BasicAttempts==queries,"a genuinely autonomous 1097 still fires without an aim lease or a physical left press");
            var ball=w.Fireballs[balls];
            Require(Vector2.Dot(Vector2.Normalize(ball.Velocity),Vector2.Normalize(nativeTarget.Center-ball.Origin))>.9f &&
                ball.Velocity.X<0 && !ball.Borrowed,"autonomous 1097 aims at the original designated NPC, not the right-hand shared aim target or a borrowed mouse");
        }
        private static NPC Receiver(int slot,Vector2 center)
        {
            var n=Main.npc[slot];n.SetDefaults(3);n.whoAmI=slot;n.active=true;n.Center=center;n.velocity=n.netOffset=Vector2.Zero;
            n.aiStyle=-1;n.noGravity=n.noTileCollide=true;n.life=n.lifeMax=100000;n.knockBackResist=0;
            Array.Clear(n.immune,0,n.immune.Length);return n;
        }
        private static void Select(object context,Player player,int slot)
        {
            player.selectedItemState.Select(slot);
            for(int i=0;i<60 && player.selectedItem!=slot;i++)Step(context,false);
            Require(player.selectedItem==slot,"actual buffered hotbar selection reaches slot "+slot);
        }
        private static void Ready(object context,Player p)
        {
            Step(context,false);
            for(int i=0;i<60 && (p.itemAnimation>0 || p.itemTime>0 || p.reuseDelay>0 || witness.Body.ai[0]>=1000f);i++)Step(context,false);
            Require(p.releaseUseItem && !p.channel && p.itemAnimation==0 && p.itemTime==0 && p.reuseDelay==0,"player naturally exits the original use tail");
        }
        private static void Step(object context,bool left){NativeCombatSelectionPreviewChecks.Step(context,Mouse,left);}
        private static void Aim(object host,bool value)
        {
            Call(host,"Set",6,value);var settings=(ObservationSettings)Get(host,"Settings");
            NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return !settings.Busy;});
            Require(settings.CompletionSucceeded && settings.Value.Aim==value,"real Aim preference commits: "+value);
        }

        private static bool IsBody(Witness w,Projectile shot){return w!=null && shot!=null && ReferenceEquals(w.Body,shot) && (int)shot.key==w.Key;}
        private static void BeforeBody(Projectile __instance)
        {
            var w=witness;if(!IsBody(w,__instance))return;
            w.Steps++;w.X=Main.mouseX;w.Y=Main.mouseY;
            w.RawPoint=Main.screenPosition+new Vector2(w.X,w.Player.gravDir==-1f?Main.screenHeight-w.Y:w.Y);
            if(w.ChatAtNextBody){w.ChatAtNextBody=false;Main.drawingPlayerChat=true;}
        }
        private static void NativeFault(Projectile __instance)
        {
            var w=witness;if(!IsBody(w,__instance) || !w.InjectFault)return;
            w.InjectFault=false;w.FaultSawBorrowed=Main.mouseX!=w.X || Main.mouseY!=w.Y;
            throw new InvalidOperationException(Fault);
        }
        private static void BasicAttempt(Projectile __2){var w=witness;if(IsBody(w,__2))w.BasicAttempts++;}
        private static void SelectionUpdate(){if(witness!=null)witness.Selections++;}
        private static void Born(IEntitySource __0,float __3,float __4,int __result)
        {
            var w=witness;if(w==null || __result<0 || __result>=Main.maxProjectiles)return;
            var shot=Main.projectile[__result];if(shot.owner!=w.Player.whoAmI)return;
            if(shot.type==w.Type)
            {
                w.Summoner=(__0 as EntitySource_ItemUse)?.Item;
                w.Summons++;w.Body=shot;w.Key=(int)shot.key;return;
            }
            bool flame=shot.type==ProjectileID.PalworldMinionFoxsparksFlames;
            if(!flame && shot.type!=ProjectileID.PalworldMinionFoxsparksFireball)return;
            var body=(__0 as EntitySource_Parent)?.Entity as Projectile;
            Require(IsBody(w,body),"Foxsparks attack birth identifies the exact already summoned native body");
            var f=new Flame{Step=w.Steps,Origin=body.Center,Velocity=shot.velocity,FactoryVelocity=new Vector2(__3,__4),Manual=w.RawPoint,
                Target=w.Target?.Center??Vector2.Zero,GravDir=w.Player.gravDir,PlayerY=w.Player.position.Y,Borrowed=Main.mouseX!=w.X || Main.mouseY!=w.Y};
            if(flame)
            {
                Require(Vector2.DistanceSquared(shot.Center,w.Player.RotatedRelativePoint(w.Player.MountedCenter))<.01f && shot.damage==body.damage,
                    "real 1106 starts at the native rotated hand and inherits native body damage");
                if((bool)Get(w.Attack,"hasConsumedInput") && (uint)Get(w.Attack,"consumedInputStep")==Main.GameUpdateCount)
                {
                    var receipt=Get(w.Attack,"consumedInput");
                    f.Basic=ReferenceEquals(GetOptional(receipt,"Source"),body) && ReferenceEquals(GetOptional(receipt,"Weapon"),w.Player.HeldItem) &&
                        Get(receipt,"Kind").ToString()=="Basic" && Get(receipt,"Phase").ToString()=="Projectiles" &&
                        ReferenceEquals(((NpcIdentity)Get(receipt,"Target")).Token,w.Target);
                }
                w.Flames.Add(f);
            }
            else w.Fireballs.Add(f);
        }
    }
}
