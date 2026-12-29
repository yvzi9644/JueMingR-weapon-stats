using System;
using JueMingR.Features.Recovery;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeRecoveryServiceChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeRecoveryNurseChecks
    {
        internal static void Run(object context,object host,object input,Player p,NPC npc)
        {
            var service=Get(host,"Nurse");
            ulong tick=802;
            void Step()
            {
                Call(Get(context,"nativeNpcs"),"BeginTick");
                NativeRecoveryChecks.Frame(host,input,++tick);
            }
            void Expect(bool treat,string reason)
            {
                long before=Total(p),calls=(long)Get(service,"NativeCalls");
                int hp=p.statLife;
                Step();
                Require(p.talkNPC<0 && (long)Get(service,"NativeCalls")==calls+(treat?1:0) &&
                    (treat?p.statLife==500 && Total(p)<before:p.statLife==hp && Total(p)==before),
                    reason+" tick="+tick+" hp="+p.statLife+" talk="+p.talkNPC+" spent="+(before-Total(p)));
            }

            var home=p.position;var near=npc.position;
            int facing=p.direction,nurseFacing=npc.direction;
            bool mount=p.releaseMount;
            // HoverOverNPCs intersects the offset body, with an exclusive right edge.
            // Leave again on the very next step so polling cannot eventually catch up.
            p.statLife=400;
            npc.position.X=TileReachCheckSettings.Simple.GetWorldRegion(p).Right;
            Expect(false,"touching the outer edge is outside");
            npc.netOffset.X=-1;
            Expect(true,"stationary player, nurse enters by one pixel of network interpolation");
            npc.netOffset=Vector2.Zero;p.statLife=400;
            Expect(false,"a fresh injury cannot reuse a departed nurse");
            p.position.X+=16;
            Expect(true,"moving player crosses into range of stationary nurse");
            p.position=home;npc.position=near;
            npc.active=false;p.statLife=400;
            Expect(false,"inactive slot cannot heal");
            npc.active=true;
            foreach(int a in new[]{-1,1})foreach(int b in new[]{-1,1})
            {
                p.direction=a;npc.direction=b;p.releaseMount=a==1;p.statLife=400;
                Expect(true,"new injury in range facing "+a+"/"+b);
                Require(p.releaseMount==(a==1),"closing automatic nurse dialog preserves mount release");
            }
            p.direction=facing;npc.direction=nurseFacing;p.releaseMount=mount;
            p.AddBuff(BuffID.Poisoned,60);
            Expect(false,"full life with exactly 60 ticks of poison has no billable need");
            p.AddBuff(BuffID.Poisoned,61);
            Expect(true,"full life with 61 ticks of poison");
            Require(p.FindBuffIndex(BuffID.Poisoned)<0,"native nurse removes poison");

            var potions=(RecoverySettings)Get(host,"Potions");
            NativeRecoveryChecks.Save(potions,new RecoveryOptions(1));
            var medicine=p.inventory[3]=new Item(ItemID.HealingPotion){stack=3};
            p.potionDelay=0;
            foreach(int effect in new[]{BuffID.Cursed,BuffID.Frozen})
            {
                // This probe runs the service stage only. Supply both the actual
                // buff and the flags Player.UpdateBuffs would publish for it.
                p.statLife=400;p.AddBuff(effect,600);
                p.cursed=p.noItems=effect==BuffID.Cursed;p.frozen=effect==BuffID.Frozen;
                p.stinky=true;Expect(false,"stinky still blocks conversation");p.stinky=false;
                Expect(true,"nurse can cure effect "+effect);
                Require(p.FindBuffIndex(effect)<0 && medicine.stack==3 && p.potionDelay==0,
                    "nurse permission cannot enable QuickHeal under curse or crowd control");
                p.cursed=p.noItems=p.frozen=false;
            }
            p.statLife=400;long funds=Total(p);Step();
            Require(p.statLife==500 && medicine.stack==2 && p.potionDelay>0 && Total(p)==funds,
                "when independently legal, the potion still goes first and prevents a needless payment");
            NativeRecoveryChecks.Save(potions,new RecoveryOptions());
            p.potionDelay=0;
            CheckChange(p,service,Step);
            Console.WriteLine("PASS G07 nurse consecutive steps: reach, facing, new injuries, effects, priority and real change refusal.");
        }

        private static void CheckChange(Player p,object service,Action step)
        {
            // BuyItem needs a free main slot to break silver for a sub-silver
            // charge. Use real coins and a full pack, without faking its return.
            for(int a=0;a<4;a++)foreach(var item in NativeCoinChecks.Bank(p,a).item)item.TurnToAir();
            for(int i=0;i<50;i++)p.inventory[i]=new Item(ItemID.Wood);
            for(int i=50;i<54;i++)p.inventory[i]=NativeCoinChecks.Coin(ItemID.SilverCoin,1);
            p.statLife=480;
            step();
            int price=(int)Get(service,"expectedCost");
            Require(price>0 && price<100 && p.talkNPC==0 && p.statLife==480 && Total(p)==400 &&
                (int)Get(service,"payCalls")==1,"native change refusal retains dialog and all funds");
            long calls=(long)Get(service,"NativeCalls");
            p.SetTalkNPC(-1);Main.npcChatText="";
            step();
            Require((long)Get(service,"NativeCalls")==calls && p.talkNPC<0 && Total(p)==400,
                "closing after refusal cannot loop unchanged payment");
            p.inventory[49].TurnToAir();
            step();
            Require(p.statLife==500 && Total(p)==400-price && p.talkNPC<0 && (long)Get(service,"NativeCalls")==calls+1,
                "making change possible immediately retires the refusal for this nurse");
            foreach(var item in p.inventory)item.TurnToAir();
        }
    }
}
