using System;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeCombatWormSelectionChecks;

namespace NativeWorldTextProbe
{
    // CombatIntegrationCpu, JMR_COMBAT_INTEGRATION_ONLY=aim-lock.
    // Freeze only encounter geometry. Selection, effective shortcuts, NPC
    // reset hooks, reachability and actual ItemCheck all run in the host.
    internal static class NativeCombatAimLockChecks
    {
        private const string Id="combat.aim-lock";
        internal static void Run(object context)
        {
            var host=Get(context,"CombatObservation");
            var selection=Get(host,"Selection");
            var combat=Get(context,"Combat");
            var attack=Get(combat,"Attack");
            var input=Get(context,"Input");
            var bindings=(HotkeyBindings)Get(Get(Get(context,"Shell"),"hotkeys"),"Bindings");
            var settings=(ObservationSettings)Get(host,"Settings");
            var feedback=Get(context,"ShortFeedback");
            var layer=Get(host,"LayerStatus");
            var aim=new ObservationOptions(false,false,false,true,false,0,false,true,true);
            bool Locked()=>(bool)Get(selection,"Locked");
            int Selected()=>(bool)Get(selection,"HasTarget")?((NpcIdentity)Get(selection,"Target")).Slot:-1;
            void Save(ObservationOptions options)=>NativeCombatObservationChecks.Save(host,options);
            void Fresh()=>NativeCombatObservationChecks.Fresh(context,host);
            void Mouse(Vector2 mouse)
            {
                NativeToolExecutionChecks.Sample(context,input,mouse,false);
                Call(combat,"Sample");Call(host,"SampleMouse");Fresh();
            }
            void Key(Vector2 mouse,bool down)
            {
                long command=settings.AcceptedCommandId;
                NativeToolsUiChecks.UiFrame(context,mouse-Main.screenPosition,false,down?new[]{Keys.F11}:new Keys[0]);
                Require(settings.AcceptedCommandId==command,"lock shortcut never edits the preference");
            }
            void Press(Vector2 mouse){Key(mouse,true);Key(mouse,false);}
            void Bind(HotkeyChord value)
            {
                Require(bindings.TrySet(Id,value,null,out long command,out string reason),"isolated binding accepted: "+reason);
                NativeQuickItemChecks.Until(()=>{bindings.Poll();return !bindings.Busy;});
                Require(bindings.CompletionSucceeded && bindings.CompletionId==command,"persistent lock binding committed");
            }
            try
            {
                Set(host,"LayerStatus",Enum.Parse(layer.GetType(),"Ready"));
                Save(new ObservationOptions());
                NativeCombatCadenceChecks.Save(combat,new CombatOptions());
                var player=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),input,95,0,0);
                player.position=new Vector2(700,646);player.releaseUseItem=true;
                player.inventory[54].SetDefaults(97);player.inventory[54].stack=999;
                Main.screenPosition=new Vector2(350,400);Main.GameViewMatrix.Zoom=Vector2.One;
                Require(bindings.Get(Id)==null && !settings.Value.AimLock,"default disabled and unbound");
                Require(HotkeyChord.TryParse("F11",out var chord,out _),"lock test key parses");
                Bind(chord);
                var a=Part(2,3,980);var b=Part(3,3,560);
                var empty=new Vector2(660,480);
                Save(aim.Toggle(7));Mouse(a.Center);Press(a.Center);
                Require(Selected()==2 && !Locked() && !(bool)Get(selection,"WatchingReset"),"disabled lock ignores a valid aim");
                Save(aim.Toggle(6).Toggle(1).Toggle(5));Mouse(a.Center);Press(a.Center);
                Require(Selected()==2 && !Locked(),"path and marker alone cannot lock");
                Save(aim);Mouse(empty);Press(a.Center);
                Require(!Locked() && !NativeShortFeedbackChecks.Has(feedback,"瞄准目标已锁定"),"no current receiver gives no lock or confirmation");
                Mouse(a.Center);
                Require(Selected()==2 && !Locked(),"new target does not complete an earlier miss");

                // The physical pointer is already over B at dispatch. A was
                // selected with both presentation switches off.
                Key(b.Center,true);Key(b.Center,true);Key(b.Center,false);Mouse(b.Center);
                Require(Locked() && Selected()==2 && NativeShortFeedbackChecks.Has(feedback,"瞄准目标已锁定"),
                    "one real rising edge pins A across a held key and zero radius over B");
                Save(aim.Toggle(3));Fresh();
                Require(Locked() && Selected()==2,"closer player-centered receiver does not win");
                Save(aim.Toggle(2));Mouse(b.Center);
                Require(Selected()==2 && (int)Get(selection,"CandidateCount")==1,"clear-line input cannot rank B ahead of A");
                NativeCombatSelectionPreviewChecks.Step(context,b.Center,true);
                Require((bool)Get(attack,"hasConsumedInput") && (uint)Get(attack,"consumedInputStep")==Main.GameUpdateCount &&
                    ((NpcIdentity)Get(Get(attack,"consumedInput"),"Target")).Slot==2 &&
                    Main.projectile.Any(q=>q.active && q.type==ProjectileID.Bullet && q.velocity.X>0),
                    "native first shot against the mouse direction consumes the lock");
                for(int i=0;i<35 && a.life==a.lifeMax;i++)NativeCombatSelectionPreviewChecks.Step(context,b.Center,false);
                Require(a.life<a.lifeMax && b.life==b.lifeMax && Locked(),"actual locked shot hits A and release keeps lock");
                Press(b.Center);Mouse(b.Center);
                Require(!Locked() && Selected()==3 && NativeShortFeedbackChecks.Has(feedback,"瞄准目标已解除锁定"),
                    "next edge releases and current mouse policy takes effect");
                Mouse(empty);Press(empty);
                Require(!Locked(),"last actual hit cannot substitute for an absent selection");
                Console.WriteLine("PASS lock real chord, held edge, exact feedback, policy/radius override, native hit and release");

                Save(aim);Mouse(a.Center);Press(a.Center);
                Require(Locked(),"reacquire before lifecycle checks");
                var identity=(NpcIdentity)Get(selection,"Target");
                a=Part(2,3,980);
                Require(ReferenceEquals(a,identity.Token) && identity.Generation==a.generation,"same object and generation reset fixture");
                Mouse(b.Center);Require(!Locked() && Selected()==3,"same-slot in-place reset retires the lock with path off");
                Mouse(a.Center);Part(2,3,980);Press(b.Center);
                Require(!Locked(),"reset between selection and key cannot bind the successor");
                Mouse(a.Center);Press(a.Center);Require(Locked(),"lock before slot reuse");
                typeof(NPC).GetMethod("NewNPCInstanceInSlot",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{2,(byte)9});
                a=Part(2,3,980);Mouse(b.Center);
                Require(!Locked() && Selected()==3,"replacement object cannot inherit a lock");
                Mouse(a.Center);Press(a.Center);Require(Locked(),"lock before target death");
                a.life=0;Mouse(b.Center);Require(!Locked() && Selected()==3,"death releases before slot disappears");
                foreach(string cause in new[]{"lock-off","aim-off","player-death","session"})
                {
                    Save(aim);Mouse(b.Center);Press(b.Center);Require(Locked(),"lock before "+cause);
                    if(cause=="lock-off")Save(aim.Toggle(7));
                    if(cause=="aim-off")Save(aim.Toggle(6));
                    if(cause=="player-death"){player.dead=true;Fresh();player.dead=false;}
                    if(cause=="session"){Call(host,"OnSessionEnded");Call(host,"OnSessionStarted");}
                    Require(!Locked(),"lock retired on "+cause);
                }
                Console.WriteLine("PASS lock identity resets before/after key, death, both switches, actor and session");

                var left=Part(4,125,900,600);Part(5,126,1020,600);
                Save(aim.Toggle(1));Mouse(left.Center);Press(left.Center);Mouse(b.Center);
                var routes=Get(host,"Routes");
                bool Draws(int slot)=>Enumerable.Range(0,(int)Get(routes,"Count")).Any(i=>
                    ((NpcTrajectory)Get(Call(routes,"Read",i),"Path")).Identity.Slot==slot);
                for(int i=0;i<24 && !(Draws(3) && Draws(4) && Draws(5));i++)Fresh();
                Require(Selected()==4 && Locked() && Draws(3) && Draws(4) && Draws(5),"boss lock preserves both twins and a separate regular route");
                left.dontTakeDamage=true;Fresh();
                Require(Locked() && Selected()==-1,"invulnerable boss keeps lock without a substitute");
                left.dontTakeDamage=false;Fresh();
                Require(Locked() && Selected()==4,"boss automatically resumes after immunity");
                Console.WriteLine("PASS lock immunity pause and resume, simultaneous two boss routes plus ordinary");

                Save(new ObservationOptions());
                Save(aim);
                foreach(int type in new[]{397,396,398,517,422,507,493})
                {
                    foreach(var n in Main.npc)n.active=false;
                    var other=Part(3,3,560);
                    var target=Part(2,type,980);
                    if(type==396 || type==397){Part(16,398,950,850).dontTakeDamage=true;target.ai[3]=16;}
                    Mouse(target.Center);Press(target.Center);Mouse(other.Center);
                    Require(Locked() && Selected()==2,"lock before native death phase "+type);
                    // Closing an eye or teleporting the core can also disable
                    // damage. The core's -2 has a different meaning from a hand's.
                    target.dontTakeDamage=true;if(type==398)target.ai[0]=-2;
                    Fresh();Require(Locked() && Selected()==-1,"temporary protection "+type);
                    target.dontTakeDamage=false;target.ai[0]=0;
                    Fresh();Require(Locked() && Selected()==2,"temporary protection ends "+type);
                    byte generation=target.generation;
                    target.life=0;target.checkDead();
                    Require(target.active && target.life==target.lifeMax && target.dontTakeDamage &&
                        ReferenceEquals(Main.npc[2],target) && target.generation==generation,
                        "native death animation retains the live instance "+type);
                    Fresh();Require(!Locked() && Selected()==3,"native defeat releases and reacquires on the next sample "+type);
                    // A client can already know the phase before the next AI
                    // update derives immunity from the received state.
                    target.dontTakeDamage=false;Mouse(target.Center);Press(target.Center);
                    Require(!Locked() && Selected()==-1,"terminal phase cannot be reacquired "+type);
                }
                Console.WriteLine("PASS lock native checkDead: both eyes, core and four pillars retire, temporary protection resumes");

                foreach(int type in new[]{46,356})
                {
                    foreach(var n in Main.npc)n.active=false;
                    foreach(var q in Main.projectile)q.active=false;
                    var other=Part(3,3,560);
                    var critter=Main.npc[2];critter.SetDefaults(type);critter.whoAmI=2;critter.active=true;
                    critter.Center=new Vector2(980,667);critter.target=Main.myPlayer;
                    // Age through vanilla's 90-update spawn immunity. A fresh
                    // friendly critter would be rejected even without a guide.
                    for(int i=0;i<91;i++){NativeQuickItemChecks.BeginWorldStep();Main.EverLastingTicker++;critter.UpdateNPC(2);}
                    critter.Center=new Vector2(980,667);
                    player.itemAnimation=player.itemTime=0;player.releaseUseItem=true;
                    player.inventory[1].TurnToAir();
                    NativeCombatSelectionPreviewChecks.Step(context,other.Center,false);
                    Save(aim);Mouse(critter.Center);Press(critter.Center);
                    Require(!Locked() && Selected()==-1,"default excludes a critter even without the guide "+type);
                    Save(aim.Toggle(8));Mouse(critter.Center);Press(critter.Center);
                    Require(Locked() && Selected()==2,"opt-in enables locking "+type);
                    Save(aim);Mouse(other.Center);
                    Require(!Locked() && Selected()==3,"opt-out releases existing critter and selects another receiver "+type);
                    Save(aim.Toggle(2));Mouse(critter.Center);
                    Require(Selected()==-1,"clear line must also exclude protected critters "+type);
                    Save(aim.Toggle(8));Mouse(critter.Center);Press(critter.Center);Mouse(other.Center);
                    Require(!player.dontHurtCritters && player.CanNPCBeHitByPlayerOrPlayerProjectile(critter) &&
                        Locked() && Selected()==2,"unprotected critter lock "+type);
                    player.inventory[1].SetDefaults(4767);
                    NativeCombatSelectionPreviewChecks.Step(context,other.Center,true);
                    var shot=Main.projectile.FirstOrDefault(q=>q.active && q.type==ProjectileID.Bullet);
                    Require(player.dontHurtCritters && !critter.friendly && !critter.dontTakeDamage &&
                        shot!=null && !player.CanNPCBeHitByPlayerOrPlayerProjectile(critter,shot) &&
                        player.CanNPCBeHitByPlayerOrPlayerProjectile(other,shot),"guide applies to the actual outgoing bullet "+type);
                    Require(!Locked() && Selected()==3 && shot.velocity.X<0 && (bool)Get(attack,"hasConsumedInput") &&
                        (uint)Get(attack,"consumedInputStep")==Main.GameUpdateCount &&
                        ((NpcIdentity)Get(Get(attack,"consumedInput"),"Target")).Slot==3,"guide activation retires the lock before real input "+type);
                    Mouse(critter.Center);Press(critter.Center);
                    Require(!Locked() && Selected()==-1,"protected critter cannot be acquired "+type);
                    Save(aim);Mouse(critter.Center);Press(critter.Center);
                    Require(!Locked() && Selected()==-1,"guide and default filter together "+type);
                    Save(aim.Toggle(6).Toggle(1));Mouse(critter.Center);
                    Require(Selected()==2 && !Locked(),"path-only selection remains independent of the guide "+type);
                }
                var hostile=Part(2,539,980);hostile.aiStyle=3;
                Save(aim);Mouse(hostile.Center);Press(hostile.Center);
                Require(player.dontHurtCritters && hostile.IsCritterThatIsHostileToPlayers() &&
                    player.CanNPCBeHitByPlayerOrPlayerProjectile(hostile) && Locked() && Selected()==2,
                    "the native hostile critter exception remains lockable");
                player.inventory[1].TurnToAir();
                NativeCombatSelectionPreviewChecks.Step(context,empty,false);
                Console.WriteLine("PASS lock guide activation, actual shot, unprotected and path-only critters, hostile exception");

                Save(new ObservationOptions());
                foreach(var n in Main.npc)n.active=false;
                for(int y=5;y<115;y++)NativeToolsChecks.Tile(47,y,1);
                Chain(2,3,13);Chain(8,3,13);
                Main.npc[8].Center=new Vector2(620,600);
                Main.npc[10].Center=new Vector2(580,600);
                Save(aim);Mouse(Main.npc[4].Center);
                Require(!Locked() && Selected()==4,"the actual pre-dispatch selection is the first Eater's tail");
                Press(Main.npc[4].Center);
                // The same frame can already promote a nearer part. Verify
                // ownership here, then prove which part wins after the move.
                Require(Locked() && ((NpcIdentity)Get(selection,"locked")).Slot==2,
                    "lock from a tail resolves to its original Eater head");
                Main.npc[4].Center=new Vector2(845,667);
                Main.npc[3].Center=new Vector2(535,667);
                Mouse(Main.npc[8].Center);
                for(int i=0;i<40 && Selected()!=3;i++)Fresh();
                Console.WriteLine("LOCK worm actual="+Selected()+" receivers="+Get(selection,"CandidateCount")+" probes="+Get(attack,"WormProbes"));
                Require(Locked() && Selected()==3 && (bool)Get(selection,"ClearLine") && (int)Get(selection,"CandidateCount")==3,
                    "blocked nearest head permits another reachable segment, never the closer second worm");
                Main.npc[2].active=false;Fresh();
                Require(!Locked() && Selected()==8,"vanished head releases to the current mouse policy");
                foreach(var n in Main.npc)n.active=false;
                Chain(2,102,134);Main.npc[103].Center=new Vector2(510,667);
                Mouse(Main.npc[103].Center);Press(Main.npc[103].Center);
                var links=Get(selection,"Worms");
                int prior=(int)Get(links,"Inspections"),probes=(int)Get(attack,"WormProbes");
                for(int i=0;i<8;i++)Fresh();
                Require(Locked() && (int)Get(selection,"CandidateCount")==102 &&
                    (int)Get(links,"Inspections")-prior<=8*Main.maxNPCs && (int)Get(attack,"WormProbes")-probes<=8*8,
                    "long lock retains a single chain index and bounded alternative probes per update");
                Save(aim.Toggle(6));Fresh();
                Require(!(bool)Get(selection,"WatchingReset") && !(bool)Get(host,"Enabled"),"saved preference alone adds no observation demand");
                Console.WriteLine("PASS lock from tail, reachable same-worm replacement, other chain excluded, owner gone, off");
            }
            finally
            {
                if(bindings.Get(Id)!=null)Bind(null);
                Set(host,"LayerStatus",layer);Save(new ObservationOptions());
            }
        }
    }
}
