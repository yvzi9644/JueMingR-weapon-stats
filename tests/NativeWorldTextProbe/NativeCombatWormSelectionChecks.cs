using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Frozen receivers make the blocked/open distinction reproducible. The
    // natural birth, movement and split oracle is NpcSegmentedWorm. No attack
    // solution, membership or line-of-sight result is injected here.
    internal static class NativeCombatWormSelectionChecks
    {
        internal static NPC Part(int slot,int type,int x,int y=667)
        {
            var n=Main.npc[slot];n.SetDefaults(type);n.whoAmI=slot;n.active=true;
            n.Center=new Vector2(x,y);n.netOffset=n.velocity=Vector2.Zero;n.life=n.lifeMax=100000;
            n.aiStyle=-1;n.dontTakeDamage=n.immortal=n.friendly=false;n.noGravity=n.noTileCollide=true;
            n.target=Main.myPlayer;n.damage=0;n.realLife=-1;n.knockBackResist=0;
            Array.Clear(n.ai,0,n.ai.Length);Array.Clear(n.immune,0,n.immune.Length);return n;
        }
        internal static void Chain(int slot,int count,int type)
        {
            for(int i=0;i<count;i++)
            {
                var n=Part(slot+i,type+(i==0?0:i==count-1?2:1),i==count-1?490:823+i);
                if(type!=13)n.ai[3]=n.realLife=slot;
                n.ai[0]=i==count-1?0:slot+i+1;n.ai[1]=i==0?0:slot+i-1;
            }
        }
        private static void MovingHand(object context,ObservationOptions aim)
        {
            var combat=Get(context,"Combat");var attack=Get(combat,"Attack");
            var host=Get(context,"CombatObservation");var selection=Get(host,"Selection");
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            var p=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),95,0,0);
            p.position=new Vector2(700,646);p.releaseUseItem=true;p.inventory[54].SetDefaults(97);p.inventory[54].stack=999;
            Main.screenPosition=new Vector2(350,400);Main.GameViewMatrix.Zoom=Vector2.One;
            for(int y=5;y<115;y++)NativeToolsChecks.Tile(47,y,1);
            Chain(2,3,13);var head=Main.npc[2];var moving=Main.npc[4];
            moving.Center=new Vector2(490,695);moving.velocity=new Vector2(0,-3f);
            NativeCombatObservationChecks.Save(host,aim);
            // The actor's AI is held constant. NPC.UpdateNPC still moves the
            // receiving box and the real native projectile must intersect it.
            for(int i=0;i<5;i++)NativeCombatSelectionPreviewChecks.Step(context,head.Center,false,true);
            var atLaunch=moving.Center;int life=moving.life;
            NativeCombatSelectionPreviewChecks.Step(context,head.Center,true);
            var consumed=Get(attack,"consumedInput");
            var shot=Main.projectile.FirstOrDefault(q=>q.active && q.type==ProjectileID.Bullet && q.velocity.X<0);
            Console.WriteLine("WORM moving selected="+((NpcIdentity)Get(selection,"Target")).Slot+" input="+((NpcIdentity)Get(consumed,"Target")).Slot+" kind="+Get(consumed,"Kind")+" origin="+Get(attack,"consumedOrigin")+" target="+atLaunch+" shot="+shot?.velocity+" pos="+shot?.Center);
            Require((bool)Get(attack,"hasConsumedInput") && (uint)Get(attack,"consumedInputStep")==Main.GameUpdateCount &&
                ((NpcIdentity)Get(consumed,"Target")).Slot==4 && ((NpcIdentity)Get(selection,"Target")).Slot==4 &&
                GetOptional(host,"DisplayPath")==null && shot!=null,"Path OFF uses the actual moving tail, never its blocked head");
            float ahead=atLaunch.Y-(shot.Center.Y+(atLaunch.X-shot.Center.X)*shot.velocity.Y/shot.velocity.X);
            for(int i=0;i<30 && shot.active;i++)NativeCombatSelectionPreviewChecks.Step(context,head.Center,false);
            Console.WriteLine("WORM moving lead="+ahead+"px life="+life+" -> "+moving.life+" end="+moving.Center+" velocity="+moving.velocity);
            Require(Get(consumed,"Kind").ToString()=="Enhanced" && ahead>12 && moving.life<life && head.life==head.lifeMax,
                "native enhanced hand leads the moving tail and damages that part with Path OFF");
        }
        private static void SwingHand(object context,ObservationOptions aim,bool incoming)
        {
            var attack=Get(Get(context,"Combat"),"Attack");
            var host=Get(context,"CombatObservation");var selection=Get(host,"Selection");
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            var p=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),ItemID.WoodenSword,0,0);
            p.position=new Vector2(700,646);p.releaseUseItem=true;p.direction=1;
            Main.screenPosition=new Vector2(350,400);Main.GameViewMatrix.Zoom=Vector2.One;
            Chain(2,3,13);var head=Main.npc[2];var tail=Main.npc[4];
            // CPU isolation supplies the ordinary 24px drawing frame. Both
            // item animation and melee damage run through native ItemCheck.
            // The tail enters reach late, from the opposite direction. The
            // head either stays out or reaches the sword during that use.
            Main.npc[3].Center=new Vector2(945,667);
            head.Center=new Vector2(incoming?865:828,667);head.velocity=new Vector2(incoming?-5:0,0);
            tail.Center=new Vector2(535,667);tail.velocity=new Vector2(6,0);
            NativeCombatObservationChecks.Save(host,aim);
            var mouse=new Vector2(930,667);
            for(int i=0;i<5;i++)NativeCombatSelectionPreviewChecks.Step(context,mouse,false,true);
            Require(p.itemAnimation==0 && p.HeldItem.useAnimation>16 && p.direction==1,"actual idle slow sword before the first use");
            // Inspect the actual hand's sample before the completed-world
            // pass can legitimately replace it with a shorter remaining swing.
            NativeToolExecutionChecks.Sample(context,Get(context,"Input"),mouse,true);
            Call(Get(context,"Combat"),"Sample");Call(host,"SampleMouse");
            NativeQuickItemChecks.BeginWorldStep();p.Update(0);
            var input=Get(attack,"consumedInput");int chosen=((NpcIdentity)Get(input,"Target")).Slot;
            var plan=Get(attack,"wormNearest");var future=(NpcTrajectory)Get(plan,"Timeline");
            Console.WriteLine("WORM swing incoming="+incoming+" time="+p.itemAnimation+"/"+p.itemAnimationMax+" samples="+future.Count+" outside="+Get(plan,"SwingOutOfReach")+" slot="+chosen+" selected="+((NpcIdentity)Get(selection,"Target")).Slot+" dir="+p.direction+" head="+head.Center+" tail="+tail.Center);
            Require(p.itemAnimationMax>16 && future.Count==p.itemAnimationMax+1 && (bool)Get(attack,"hasConsumedInput") &&
                (uint)Get(attack,"consumedInputStep")==Main.GameUpdateCount && chosen==(incoming?2:4) &&
                p.direction==(incoming?1:-1) && ((NpcIdentity)Get(selection,"Target")).Slot==chosen,
                "fresh complete swing chooses and faces the reachable section at natural hand start");
            foreach(var part in Main.npc)if(part.active)part.UpdateNPC(part.whoAmI);
            Call(context,"UpdateRuntime");Call(context,"UpdateShell");
            int step=0;
            while(step++<p.itemAnimationMax && head.life==head.lifeMax && tail.life==tail.lifeMax)
                NativeCombatSelectionPreviewChecks.Step(context,mouse,false);
            Console.WriteLine("WORM swing first damage step="+step+" head="+head.life+" tail="+tail.life);
            Require(step>16 && (incoming?head:tail).life<100000 && (incoming?tail:head).life==100000,
                "the vanilla swing damages the selected section");
        }
        internal static void Run(object context)
        {
            var combat=Get(context,"Combat");var attack=Get(combat,"Attack");var host=Get(context,"CombatObservation");
            var selection=Get(host,"Selection");var worms=Get(selection,"Worms");var input=Get(context,"Input");
            var world=Get(host,"World");var marker=Get(world,"Marker");
            var layer=Get(host,"LayerStatus");
            int Selected()=>((NpcIdentity)Get(selection,"Target")).Slot;
            void Save(ObservationOptions options)=>NativeCombatObservationChecks.Save(host,options);
            void Fresh()=>NativeCombatObservationChecks.Fresh(context,host);
            void Rank(int slot)
            {
                for(int i=0;i<(slot==103?220:40);i++)
                {
                    int probes=(int)Get(attack,"WormProbes"),links=(int)Get(worms,"Inspections");
                    Fresh();
                    Require((int)Get(attack,"WormProbes")-probes<=8 && (int)Get(worms,"Inspections")-links<=Main.maxNPCs,
                        "one bounded candidate turn and one chain index per selection");
                    if(Selected()==slot)return;
                }
                var nearest=GetOptional(attack,"wormNearest");var plan=nearest==null?null:GetOptional(nearest,"Solution");
                Console.WriteLine("WORM expected="+slot+" selected="+Selected()+" probes="+Get(attack,"WormProbes")+" links="+Get(worms,"Inspections")+" last="+Get(attack,"WormLastRank")+" cursor="+Get(attack,"wormCursor")+" count="+Get(selection,"CandidateCount")+" actualHead="+((NpcIdentity)Get(attack,"wormHead")).Slot+" nearest="+(plan==null?null:Get(plan,"Reachability"))+" prepared="+(nearest==null?null:Get(nearest,"Prepared")));
                Require(false,"nearest eligible same-chain receiver "+slot);
            }
            try
            {
                Set(host,"LayerStatus",Enum.Parse(layer.GetType(),"Ready"));
                Save(new ObservationOptions());NativeCombatCadenceChecks.Save(combat,new CombatOptions());
                var p=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),input,95,0,0);
                p.position=new Vector2(700,646);p.releaseUseItem=true;p.inventory[54].SetDefaults(97);p.inventory[54].stack=999;
                Main.screenPosition=new Vector2(350,400);Main.GameViewMatrix.Zoom=Vector2.One;
                for(int y=5;y<115;y++)NativeToolsChecks.Tile(47,y,1);
                Chain(2,3,13);Chain(8,3,13);
                Main.npc[8].Center=new Vector2(565,667);Main.npc[9].Center=new Vector2(555,667);
                Main.npc[10].Center=new Vector2(545,667);
                int idle=(int)Get(attack,"WormProbes");Fresh();Require((int)Get(attack,"WormProbes")==idle,"OFF has no worm probes");
                var aim=new ObservationOptions(false,false,false,false,false,25,true,true);
                Save(aim);Rank(4);
                Require(ReferenceEquals(Call(worms,"Head",Main.npc[4]),Main.npc[2]) && ReferenceEquals(Call(worms,"Head",Main.npc[9]),Main.npc[8]),
                    "split Eater chains remain distinct without realLife");
                Call(world,"Prepare");Require(((NpcIdentity)Get(marker,"identity")).Slot==4,"marker uses actual reachable tail with Path OFF");
                Main.npc[3].Center=new Vector2(535,667);Rank(3);
                Require(Selected()!=8,"a nearer competing split head cannot steal nearest-mode aim");
                Save(new ObservationOptions(false,true,true,false,false,25,true,false));Rank(8);
                Save(aim);p.HeldItem.SetDefaults(ItemID.Vilethorn);Fresh();
                Require(Selected()==2,"a wall-piercing weapon does not inherit a blocked bullet");
                p.HeldItem.SetDefaults(95);
                Main.npc[3].ai[1]=8;Fresh();Require(Selected()==2 && Call(worms,"Head",Main.npc[3])==null,"broken backlink cannot promote an unrelated receiver");
                Main.npc[3].ai[1]=2;Main.npc[4].ai[0]=3;Fresh();Require(Selected()==2,"cycle is not a chain");
                Main.npc[4].ai[0]=0;Main.npc[2].dontTakeDamage=true;Fresh();
                Require(Call(worms,"Head",Main.npc[4])==Main.npc[2],"invulnerable head remains a display owner");
                Main.npc[2].dontTakeDamage=false;
                Save(new ObservationOptions(false,false,false,true,false,0,true,true));
                NativeToolExecutionChecks.Sample(context,input,Main.npc[2].Center,false);Call(combat,"Sample");Call(host,"SampleMouse");Fresh();
                Require(Selected()==2 && (int)Get(selection,"CandidateCount")==1,"mouse radius zero cannot reach a different section");
                Save(aim);p.inventory[54].TurnToAir();Fresh();Require(Selected()==2,"unknown shot without ammunition keeps original");
                p.inventory[54].SetDefaults(97);p.inventory[54].stack=999;
                foreach(var n in Main.npc)n.active=false;
                Chain(2,102,134);Rank(103);int cost=(int)Get(worms,"Inspections");
                for(int i=2;i<=103;i++)Require(Call(worms,"Head",Main.npc[i])==Main.npc[2],"long Destroyer membership");
                Require((int)Get(worms,"Inspections")==cost,"102 lookups reuse this sample's validated chain");
                // Real ItemCheck reads the selected body before NPC movement.
                NativeToolExecutionChecks.Sample(context,input,Main.npc[2].Center,true);Call(combat,"Sample");Call(host,"SampleMouse");
                NativeQuickItemChecks.BeginWorldStep();p.Update(0);
                var consumed=Get(attack,"consumedInput");
                Console.WriteLine("WORM hand selected="+Selected()+" input="+((NpcIdentity)Get(consumed,"Target")).Slot+" kind="+Get(consumed,"Kind")+" time="+p.itemTime+" aim="+Get(attack,"BasicPermission"));
                Require((bool)Get(attack,"hasConsumedInput") && ((NpcIdentity)Get(consumed,"Target")).Slot==103 &&
                    Main.projectile.Any(q=>q.active && q.type==ProjectileID.Bullet && q.velocity.X<0),"actual native birth consumes the reachable tail's direction");
                Call(context,"UpdateRuntime");Call(world,"Prepare");
                Require(Selected()==103 && ((NpcIdentity)Get(marker,"identity")).Slot==103,"completed world retains this hand's selected tail");
                Save(new ObservationOptions());foreach(var n in Main.npc)n.active=false;
                Chain(2,3,10);Save(aim);Rank(4);
                Main.npc[3].realLife=9;Fresh();Require(Selected()==2,"ordinary worm owner mismatch is not a link");
                Main.npc[3].realLife=2;Main.npc[3].ai[1]=2;
                Save(new ObservationOptions(false,true,true,false,false,25,true,false));
                foreach(var n in Main.npc)n.active=false;
                var boss=Part(2,125,660);Part(3,3,810);var open=Part(4,3,520);
                var excluded=new bool[Main.maxNPCs];excluded[2]=true;
                NPC extra=null;
                for(int i=0;i<15;i++)
                {
                    Fresh();if(Selected()!=boss.whoAmI)continue;
                    var before=(NpcIdentity)Get(selection,"Target");long pass=(long)Get(attack,"candidateWorldPass");
                    extra=(NPC)Call(attack,"DisplayCandidate",(long)Main.GameUpdateCount,excluded);
                    Require(before.Equals((NpcIdentity)Get(selection,"Target")) && pass==(long)Get(attack,"candidateWorldPass"),"extra ranking cannot replace the main selection or advance its warm pass");
                    if(extra==open)break;
                }
                Require(extra==open,"clear-line display filters boss first and chooses open ordinary receiver");
                MovingHand(context,aim);
                SwingHand(context,aim,false);SwingHand(context,aim,true);
                Console.WriteLine("PASS WORM selection: split, ordinary, Destroyer 102, bounded tail progress, new nearer section, radius zero, unknown ammo, marker, native bullet and read-only extra clear-line. probes="+Get(attack,"WormProbes")+" links="+Get(worms,"Inspections"));
            }
            finally{Set(host,"LayerStatus",layer);Save(new ObservationOptions());NativeCombatCadenceChecks.Save(combat,new CombatOptions());}
        }
    }
}
