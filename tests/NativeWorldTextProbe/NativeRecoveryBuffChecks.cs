using System;
using System.Reflection;
using JueMingR.Features.Recovery;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeRecoveryBuffChecks
    {
        internal static void Run(object context)
        {
            typeof(Main).GetMethod("Initialize_TileAndNPCData1",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            Require(Main.debuff[BuffID.Poisoned] && Main.meleeBuff[BuffID.WeaponImbuePoison],"real native buff classification initialized");
            object host=Get(context,"Recovery"),input=Get(context,"Input");var s=(RecoverySettings)Get(host,"Buffs");
            NativeQuickItemChecks.Until(()=>{s.Poll();return s.Loaded;});
            var p=Main.LocalPlayer;Array.Clear(p.buffType,0,p.buffType.Length);Array.Clear(p.buffTime,0,p.buffTime.Length);
            foreach(var item in p.inventory)item.TurnToAir();p.statManaMax2=p.statMana=200;p.controlUseItem=p.channel=false;p.itemAnimation=p.itemTime=0;Main.mouseLeft=false;
            p.inventory[2].SetDefaults(ItemID.IronskinPotion);p.inventory[2].stack=3;p.inventory[3].SetDefaults(ItemID.RegenerationPotion);p.inventory[3].stack=3;
            NativeRecoveryChecks.Save(s,new RecoveryOptions(buffs:true,allowedBuffs:new int[]{ItemID.IronskinPotion,ItemID.RegenerationPotion}));
            NativeRecoveryChecks.Frame(host,input,10);NativeRecoveryChecks.Frame(host,input,11);
            Require((p.FindBuffIndex(BuffID.Ironskin)>=0) && (p.FindBuffIndex(BuffID.Regeneration)>=0) && p.inventory[2].stack==2 && p.inventory[3].stack==2,"two missing allowed buffs both finish through real QuickBuff");
            for(ulong t=12;t<40;t++)NativeRecoveryChecks.Frame(host,input,t);
            Require(p.inventory[2].stack==2 && p.inventory[3].stack==2,"existing buffs neither refresh nor duplicate consumption");
            p.ClearBuff(BuffID.Ironskin);p.ClearBuff(BuffID.Regeneration);p.buffImmune[BuffID.Ironskin]=true;
            for(ulong t=40;t<70;t++)NativeRecoveryChecks.Frame(host,input,t);
            Require(!(p.FindBuffIndex(BuffID.Ironskin)>=0) && (p.FindBuffIndex(BuffID.Regeneration)>=0) && p.inventory[2].stack==2,"immune A cannot consume or starve missing B");
            p.buffImmune[BuffID.Ironskin]=false;
            NativeRecoveryChecks.Save(s,new RecoveryOptions(followAdd:true,followRemove:true));
            p.ClearBuff(BuffID.Ironskin);p.inventory[0].SetDefaults(ItemID.IronskinPotion);p.inventory[0].stack=1;
            p.selectedItemState.Select(0);p.selectedItemState.Update();p.itemAnimation=p.itemTime=0;p.releaseUseItem=true;
            NativeQuickItemChecks.Sample(input,new Microsoft.Xna.Framework.Input.Keys[0]);
            Terraria.GameInput.PlayerInput.Triggers.Current.MouseLeft=true;Main.mouseLeft=true;
            for(int frame=0;frame<40 && p.inventory[0].type!=0;frame++)NativeQuickItemChecks.NativeFrame(p);
            Require(p.FindBuffIndex(BuffID.Ironskin)>=0 && p.inventory[0].IsAir,"native manual last potion really applied and consumed");
            Call(host,"Poll");NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return !s.Busy;});
            Require(s.Value.BuffAllowed(ItemID.IronskinPotion),"follow learns original type of last consumed manual potion while automatic buff is off");
            p.ClearBuff(BuffID.Ironskin);Call(host,"Poll");Require(s.Value.BuffAllowed(ItemID.IronskinPotion),"natural/generic removal does not unlearn");
            p.AddBuff(BuffID.Regeneration,3600);Call(host,"Poll");Require(!s.Value.BuffAllowed(ItemID.RegenerationPotion),"unrelated AddBuff is not manual learning");
            NativeRecoveryChecks.Save(s,new RecoveryOptions());
            VoidBag(host,input,s,p);
            TemporaryCooldown(host,input,s,p);
            NativeRecoveryPetChecks.Run(context);
            Console.WriteLine("PASS G07 buffs: real multi-target completion, existing effects, immune provider and independent progress.");
        }
        private static void VoidBag(object host,object input,RecoverySettings settings,Player player)
        {
            foreach(var item in player.inventory)item.TurnToAir();
            foreach(var item in player.bank4.item)item.TurnToAir();
            Array.Clear(player.buffType,0,player.buffType.Length);
            Array.Clear(player.buffTime,0,player.buffTime.Length);
            player.inventory[20].SetDefaults(ItemID.VoidLens);
            player.bank4.item[7].SetDefaults(ItemID.IronskinPotion);
            player.bank4.item[7].stack=2;
            Require(player.useVoidBag(),"the native open void bag makes its real bank4 buff source accessible");
            NativeRecoveryChecks.Save(settings,new RecoveryOptions(buffs:true,allowedBuffs:new[]{(int)ItemID.IronskinPotion}));
            NativeRecoveryChecks.Frame(host,input,180);
            Require(player.FindBuffIndex(BuffID.Ironskin)>=0 && player.bank4.item[7].stack==1,
                "player automatic buff uses and debits the exact item from the accessible native void bag");

            player.ClearBuff(BuffID.Ironskin);
            player.inventory[20].SetDefaults(ItemID.ClosedVoidBag);
            player.bank4.item[7].stack=2;
            Require(!player.useVoidBag(),"the native closed void bag makes bank4 unavailable to automatic buffs");
            NativeRecoveryChecks.Save(settings,new RecoveryOptions(buffs:true,allowedBuffs:new[]{(int)ItemID.IronskinPotion}));
            NativeRecoveryChecks.Frame(host,input,210);
            Require(player.FindBuffIndex(BuffID.Ironskin)<0 && player.bank4.item[7].stack==2,
                "inaccessible void stock is neither consumed nor applied to the player");
            NativeRecoveryChecks.Save(settings,new RecoveryOptions());
        }
        private static void TemporaryCooldown(object host,object input,RecoverySettings s,Player p)
        {
            foreach(var item in p.inventory)item.TurnToAir();Array.Clear(p.buffType,0,p.buffType.Length);Array.Clear(p.buffTime,0,p.buffTime.Length);
            p.controlUseItem=p.channel=false;p.itemAnimation=p.itemTime=0;Main.mouseLeft=false;
            var honey=p.inventory[2];honey.SetDefaults(ItemID.BottledHoney);honey.stack=3;p.potionDelay=60;
            Require(honey.potion && honey.buffType==BuffID.Honey,"real honey has potion cooldown and a buff");
            NativeRecoveryChecks.Save(s,new RecoveryOptions(buffs:true,allowedBuffs:new[]{honey.type}));
            object use=Get(host,"BuffUse");long calls=(long)Get(use,"NativeCalls");
            for(ulong tick=300;tick<900;tick++)NativeRecoveryChecks.Frame(host,input,tick);
            Require((long)Get(use,"NativeCalls")==calls && honey.stack==3 && p.FindBuffIndex(BuffID.Honey)<0,"temporary potion cooldown has no repeated native buff attempts");
            p.potionDelay=0;NativeRecoveryChecks.Frame(host,input,930);
            Require(ReferenceEquals(honey,p.inventory[2]) && honey.stack==2 && p.FindBuffIndex(BuffID.Honey)>=0,"same unchanged honey is admitted after its real cooldown clears");
            NativeRecoveryChecks.Save(s,new RecoveryOptions());
        }
    }
}
