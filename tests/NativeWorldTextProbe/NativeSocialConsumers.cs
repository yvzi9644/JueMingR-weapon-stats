using System;
using System.Reflection;
using JueMingR.Features.Guidance;
using JueMingR.Features.Movement;
using JueMingR.Platform.Combat;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeSocialEquipmentChecks
    {
        private const BindingFlags ConsumerFlags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        private static void CheckConsumers(object context)
        {
            var p=Main.LocalPlayer;
            var armor=p.armor;var inventory=p.inventory;var misc=p.miscEquips;var stores=p.Loadouts;
            int group=p.CurrentLoadoutIndex,difficulty=Main.GameMode;
            bool extra=p.extraAccessory,cloud=p.canJumpAgain_Cloud;
            // Keep the published human object. Replace only the isolated
            // fixture containers, restoring every original reference on exit.
            try
            {
                var clean=new Player();
                p.armor=clean.armor;p.inventory=clean.inventory;p.miscEquips=clean.miscEquips;
                p.Loadouts=clean.Loadouts;p.CurrentLoadoutIndex=0;Main.GameMode=0;p.extraAccessory=false;
                CheckFishingAndFall(context,p);
                CheckHintsAndMotion(context,p);
            }
            finally
            {
                p.armor=armor;p.inventory=inventory;p.miscEquips=misc;p.Loadouts=stores;
                p.CurrentLoadoutIndex=group;Main.GameMode=difficulty;p.extraAccessory=extra;
                p.ResetEffects();p.UpdateEquips(p.whoAmI);p.canJumpAgain_Cloud=cloud;
            }
        }
        private static void CheckFishingAndFall(object context,Player p)
        {
            var host=context.GetType().Assembly;
            var plan=host.GetType("JueMingR.TerrariaHost.Fishing.FishingEquipmentPlan",true);
            object Plan(string method,params object[] args)=>plan.GetMethod(method,ConsumerFlags).Invoke(null,args);
            var fishing=Get(context,"Fishing");
            object equipment=Activator.CreateInstance(Get(fishing,"Equipment").GetType(),ConsumerFlags,null,new object[]{fishing,null,null},null);
            Set(equipment,"player",p);
            Func<Item[],int,bool> allowed=(a,i)=>(bool)Call(equipment,"Allowed",a,i);
            object Next()=>Plan("Next",p,true,allowed,0,false);
            bool Selects(Item expected)
            {
                object move=Next();
                return move!=null && ReferenceEquals(Get(move,"Item"),expected);
            }
            p.armor[3].SetDefaults(ItemID.FishingBobber);p.armor[4].SetDefaults(ItemID.FishingBobberGlowingRainbow);
            var alternate=p.Loadouts[1].Armor;
            alternate[13].SetDefaults(ItemID.FishingBobber);alternate[10].SetDefaults(ItemID.AnglerHat);
            p.ResetEffects();p.UpdateEquips(p.whoAmI);
            Require(p.fishingSkill==10 && (int)Plan("Score",p,0,false)==10 && (int)Plan("Score",p,1,false)==15 &&
                (int)Plan("BestLoadout",p,false)==1,"Two functional bobbers cannot outrank a social bobber plus an angler hat.");
            p.armor[3].SetDefaults(ItemID.LavaproofTackleBag);p.armor[4].SetDefaults(3721);p.armor[13].SetDefaults(ItemID.AnglerEarring);
            Require((int)Plan("Score",p,0,false)==30,"Both bags and the earring count as three distinct power sources.");
            p.armor[3].TurnToAir();p.armor[4].TurnToAir();p.armor[13].TurnToAir();alternate[10].TurnToAir();alternate[13].TurnToAir();
            Item helmet=p.armor[0],hat=p.armor[10],bag=p.Loadouts[1].Armor[13],shoe=p.armor[14];
            helmet.SetDefaults(ItemID.CopperHelmet);hat.SetDefaults(ItemID.AnglerHat);
            bag.SetDefaults(ItemID.LavaproofTackleBag);bag.favorited=true;
            shoe.SetDefaults(ItemID.LuckyHorseshoe);p.inventory[5].SetDefaults(ItemID.HighTestFishingLine);
            p.armor[18].SetDefaults(ItemID.AnglerEarring);
            p.ResetEffects();p.UpdateEquips(p.whoAmI);
            Require(p.accLavaFishing && p.fishingSkill==15 && (bool)Plan("LavaLoadout",p,0) &&
                (int)Plan("Score",p,0,true)==25 && !allowed(p.armor,10) && Next()==null,
                "Shared social bag supplies lava and line, locked earring excluded. Effective hat and shoe stay worn.");
            p.Loadouts[2].Armor[10].SetDefaults(ItemID.AnglerHat);p.Loadouts[2].Armor[11].SetDefaults(ItemID.AnglerVest);
            p.Loadouts[2].Armor[12].SetDefaults(ItemID.AnglerPants);p.Loadouts[2].Armor[15].SetDefaults(ItemID.AnglerEarring);
            Require((int)Plan("Score",p,2,true)==35 && (int)Plan("BestLoadout",p,true)==2 &&
                ReferenceEquals(helmet,p.armor[0]) && ReferenceEquals(hat,p.armor[10]) && ReferenceEquals(p.GetEffectiveArmor(13),bag),
                "Projected social outfit resolves the shared bag without actually switching or displacing combat armor.");
            p.armor[16].SetDefaults(ItemID.FishingBobber);p.inventory[7].SetDefaults(ItemID.FishingBobberGlowingRainbow);
            p.ResetEffects();p.UpdateEquips(p.whoAmI);
            Require(p.fishingSkill==25 && Next()==null,"A higher-ranked bobber variant cannot add another native bonus.");
            p.inventory[6].SetDefaults(ItemID.AnglerEarring);
            // The inactive earring gives no power, but native placement checks
            // all seven physical vanity slots, including locked slot 18.
            Require(!ItemSlot.CanEquipInArmorSlot(p,p.inventory[6],3) && Next()==null,
                "A locked duplicate still blocks placing the inventory earring.");
            p.armor[18].TurnToAir();
            Require(ItemSlot.CanEquipInArmorSlot(p,p.inventory[6],3) && Selects(p.inventory[6]),
                "Removing the physical duplicate makes the earring eligible alongside the shared bag.");
            p.inventory[6].SetDefaults(3721);
            Require(Selects(p.inventory[6]),"The second bag stacks independently with the shared lava bag.");
            p.inventory[6].TurnToAir();p.inventory[7].TurnToAir();
            var items=Get(context,"items");long epoch=(long)Get(Get(items,"Runtime"),"Generation");
            var fall=host.GetType("JueMingR.TerrariaHost.Movement.SmartFallBorrowOwner",true);
            var caps=host.GetType("JueMingR.TerrariaHost.Movement.SmartFallCapabilities",true);
            var match=Delegate.CreateDelegate(typeof(Func<Item,SmartFallFamily,bool>),caps.GetMethod("Matches",ConsumerFlags));
            object owner=Activator.CreateInstance(fall,ConsumerFlags,null,new object[]{items,(Func<long>)(()=>epoch),match,null},null);
            var candidate=fall.GetMethod("GetCandidate",ConsumerFlags,null,new[]{typeof(Player),typeof(SmartFallFamily),typeof(Func<Item,bool>)},null);
            var ready=(Func<Player,Item,bool>)Delegate.CreateDelegate(typeof(Func<Player,Item,bool>),caps.GetMethod("UnusedForItem",ConsumerFlags));
            Item Find(SmartFallFamily family,Func<Item,bool> filter=null)=>(Item)candidate.Invoke(owner,new object[]{p,family,filter});
            object prep=Call(owner,"GetPreparation",p,epoch,shoe,SmartFallFamily.Horseshoe);
            Require(ReferenceEquals(Find(SmartFallFamily.Horseshoe),shoe) && (bool)Get(prep,"AlreadyInPlace") &&
                (bool)Call(owner,"TryBorrow",p,epoch,shoe,SmartFallFamily.Horseshoe) && !(bool)Get(owner,"HasPending") && ReferenceEquals(p.armor[14],shoe),
                "The fall owner accepts the actual social horseshoe with no swap or return journal.");
            Item bottle=p.Loadouts[1].Armor[15];bottle.SetDefaults(ItemID.CloudinaBottle);bottle.favorited=true;
            p.canJumpAgain_Cloud=false;
            Require(Find(SmartFallFamily.DoubleJump,item=>ready(p,item))==null && !p.canJumpAgain_Cloud,"No additional midair jump.");
            p.canJumpAgain_Cloud=true;
            var shared=Call(owner,"GetPreparation",p,epoch,bottle,SmartFallFamily.DoubleJump);
            Require(ReferenceEquals(Find(SmartFallFamily.DoubleJump,item=>ready(p,item)),bottle) && (bool)Get(shared,"AlreadyInPlace") &&
                ReferenceEquals(Get(shared,"Source"),p.Loadouts[1].Armor) && (int)Get(shared,"SourceSlot")==15,"Shared native jump remains in its own loadout.");
            long fingerprint=(long)Call(equipment,"Fingerprint"),stamp=(long)Call(owner,"BlockerStamp",p);
            Enable(context,false);
            Require(fingerprint!=(long)Call(equipment,"Fingerprint") && stamp!=(long)Call(owner,"BlockerStamp",p) &&
                !(bool)Plan("LavaLoadout",p,0) && allowed(p.armor,10) && Selects(hat),
                "Turning off invalidates both plans and restores the previous real social-borrow candidate.");
            Enable(context,true);
            foreach(var item in p.armor)item.TurnToAir();
            foreach(var loadout in p.Loadouts)foreach(var item in loadout.Armor)item.TurnToAir();
            p.inventory[5].TurnToAir();
        }
        private static void CheckHintsAndMotion(object context,Player p)
        {
            var host=context.GetType().Assembly;
            var reader=Activator.CreateInstance(host.GetType("JueMingR.TerrariaHost.Guidance.EffectiveEquipmentReader",true),true);
            var hints=Activator.CreateInstance(host.GetType("JueMingR.TerrariaHost.F5.CombatWhipTagSlots",true),true);
            var read=host.GetType("JueMingR.TerrariaHost.Combat.NpcPredictionSource",true).GetMethod("ReadPlayer",ConsumerFlags);
            PredictionPlayerMotion Motion(Player player)=>(PredictionPlayerMotion)read.Invoke(null,new object[]{player});
            var bracer=p.Loadouts[1].Armor[13];bracer.SetDefaults(ItemID.SilverBracer);bracer.favorited=true;
            p.armor[14].SetDefaults(ItemID.NeptunesShell);p.armor[15].SetDefaults(ItemID.Flipper);
            p.armor[16].SetDefaults(ItemID.AnglerEarring);p.armor[19].SetDefaults(ItemID.MobiusStrip);
            p.ResetEffects();p.UpdateEquips(p.whoAmI);
            var motion=Motion(p);var hint=(string)Call(hints,"Hint",p);
            Require(p.maxTagEffects==2 && hint!=null && hint.Contains(bracer.Name) && !hint.Contains(p.armor[19].Name),
                "Whip capacity comes from native flags and identifies the shared social source only.");
            Require(motion.MerfolkEquipment && motion.BaseFlipper,"Rolling prediction sees the actual social swim sources.");
            var copy=new Player{active=true,whoAmI=p.whoAmI};copy.armor[14].SetDefaults(ItemID.NeptunesShell);
            Require(!Motion(copy).MerfolkEquipment,"A same-slot copy never inherits the local player's equipment setting.");
            Require((bool)Call(reader,"Read",p) && (int)Get(reader,"Count")==4,"Only the four active social items are observed.");
            var warning=new EquipmentWarning();int[] ids=(int[])Get(reader,"Types");
            warning.Update(true,true,1,new int[0],0,ids,(int)Get(reader,"Count"),0);
            Require(warning.Alpha==1,"Active social angler earring reaches the noncombat warning.");
            warning.Clear();Array.Clear(ids,0,ids.Length);ids[24]=ItemID.AnglerEarring;
            warning.Update(true,true,1,new int[0],0,ids,25,1);
            Require(warning.Alpha==1,"The last effective slot is not truncated at the former fifteen-slot bound.");
            Enable(context,false);
            p.ResetEffects();p.UpdateEquips(p.whoAmI);
            Require((bool)Call(reader,"Read",p) && (int)Get(reader,"Count")==0 && !Motion(p).MerfolkEquipment &&
                p.maxTagEffects==1 && (string)Call(hints,"Hint",p)=="默认 1","Off removes all additional consumer facts.");
            Enable(context,true);
        }
    }
}
