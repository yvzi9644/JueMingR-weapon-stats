using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Fishing;
using JueMingR.TerrariaHost.Combat;
using Terraria;
using Terraria.ID;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Fishing
{
    // Read-only .8 equipment projection. References represent real containers;
    // a shared favorite can be retained, but is never a physical source.
    internal static class FishingEquipmentPlan
    {
        // Catalog group bits, independent of the physical slot numbers.
        private const int Line=1<<14, TackleBox=1<<15, LavaHook=1<<16;
        internal sealed class Move
        {internal Item[] Source;internal int Slot,Target;internal Item Item;}
        private sealed class Candidate
        {internal Item[] Array;internal int Slot,Source;internal Item Item;internal FishingGear Gear;internal FishingGearCandidate Key {get{return new FishingGearCandidate(Item.type,Source,Slot);}}}
        internal static bool Expanded(Player p) => SocialEquipment.Enabled(p) ||
            SocialEquipment.ArmorEnabled(p) || SocialEquipment.LoadoutsEnabled(p);
        internal static bool SocialSource(Player p,int slot) => slot>=10 && slot<20 &&
            !SocialEquipment.Enabled(p) && (slot>=13 || !SocialEquipment.ArmorEnabled(p));
        internal static bool Role(Player p,Item item,int slot)
        {return item!=null && !item.IsAir && item.type>0 && item.type<ItemID.Count && (!item.expertOnly || Main.expertMode) && p.IsItemSlotUnlockedAndUsable(slot) && (slot%10==0?item.headSlot>=0:slot%10==1?item.bodySlot>=0:slot%10==2?item.legSlot>=0:item.accessory);}
        private static bool NativeSlot(Player p,Item[] armor,Item item,int slot)
        {
            if(item.IsAir)return true;
            int kind=slot%10;bool functional=slot<10;
            if(kind<3)
            {
                if(kind==0?item.headSlot<0:kind==1?item.bodySlot<0:item.legSlot<0)return false;
                return SocialEquipment.CanWearMatchingArmor(ItemID.Sets.DualEquipArmor[item.type],p,item) ||
                    !ItemSlot.HasSameItemInSlot(item,new ArraySegment<Item>(armor,functional?10:0,3));
            }
            return item.accessory && ItemSlot.CanEquipAccessoryInSlot(item,!functional,new ArraySegment<Item>(armor,functional?3:13,7),slot) && !ItemSlot.HasSameItemInSlot(item,new ArraySegment<Item>(armor,functional?13:3,7));
        }
        internal static int Score(Player p,int loadout,bool lava=false)
        {
            int score=0,groups=0;
            bool expanded=Expanded(p),bag=false,lavaBag=false;
            foreach(var entry in SocialEquipment.Enumerate(p,loadout))
            {
                var item=entry.Item;
                if(!FishingEquipmentCatalog.TryGet(item.type,lava,out var gear))continue;
                if(item.type==3721 || item.type==5064)bag=true;
                if(item.type==5064)lavaBag=true;
                // Each real bag and earring adds power directly. Bobbers and
                // the other capability groups have one native aggregate.
                if(expanded && gear.ArmorSlot<0 && gear.Type!=5064 && gear.Type!=3721 && gear.Type!=2374)
                {
                    int effect=1<<gear.Group;
                    if((groups&effect)!=0)continue;
                    groups|=effect;
                }
                score+=gear.ArmorSlot>=0?5:10;
            }
            // The bag already sets the line and tackle-box flags. The lava
            // variant also covers the standalone lavaproof hook.
            if(bag && (groups&Line)!=0)score-=10;
            if(bag && (groups&TackleBox)!=0)score-=10;
            if(lavaBag && (groups&LavaHook)!=0)score-=10;
            return score;
        }
        internal static bool LavaLoadout(Player p,int loadout)
        {
            foreach(var entry in SocialEquipment.Enumerate(p,loadout))
                if(LavaAccessory(entry.Item.type))return true;
            return false;
        }
        private static bool LavaAccessory(int type){return type==5064 || type==4881;}
        internal static int BestLoadout(Player p,bool lava)
        {
            int best=p.CurrentLoadoutIndex;
            bool expanded=Expanded(p);
            int score=expanded?Score(p,best,lava):0;
            for(int i=0;i<p.Loadouts.Length;i++)
            {
                if(expanded && i==p.CurrentLoadoutIndex)continue;
                int value=Score(p,i,lava);
                // Switching changes ability priority. Keep the current set
                // for equal benefit; preserve the original tie rule when off.
                if(value>0 && (value>score || !expanded && value==score)){score=value;best=i;}
            }
            return best;
        }
        internal static bool CanSwap(Player p,Item[] source,int sourceSlot,int target,bool planSplit=false)
        {
            if(source==null || sourceSlot<0 || sourceSlot>=source.Length || target<0 || target>=10 || !p.IsItemSlotUnlockedAndUsable(target) || source[sourceSlot]==null || !source[sourceSlot].IsAir && !Role(p,source[sourceSlot],target))return false;
            // Native armor serialization omits stack. Planning may inspect a
            // stacked source, but a physical exchange requires one real item.
            if(source[sourceSlot].stack>1 && (!planSplit || ReferenceEquals(source,p.armor)))return false;
            var armor=(Item[])p.armor.Clone();Item original=armor[target];armor[target]=source[sourceSlot];
            if(ReferenceEquals(source,p.armor))armor[sourceSlot]=original;
            if(!NativeSlot(p,armor,armor[target],target))return false;
            if(ReferenceEquals(source,p.armor) && (!original.IsAir && !Role(p,original,sourceSlot) || !NativeSlot(p,armor,original,sourceSlot)))return false;
            // Native's first collision helper can match the target itself.
            // Confirm every other effective functional slot after the swap.
            if(target>=3 && !armor[target].IsAir)for(int i=3;i<10;i++)if(i!=target && p.IsItemSlotUnlockedAndUsable(i))
            {var other=SocialEquipment.Effective(p,p.CurrentLoadoutIndex,i,out _,armor);if(other!=null && !other.IsAir && !ItemSlot.CanEquipBothAccessories(armor[target],other,false))return false;}
            return true;
        }
        internal static Move Next(Player p,bool lava,Func<Item[],int,bool> allowed,int manualSlots,bool requireLava=false)
        {
            var all=new List<Candidate>();
            // Source zero is read-only. Only rank zero reserves a physical
            // destination. Other rows supply benefits without consuming one
            // of the current loadout's seven functional accessory positions.
            bool expanded=Expanded(p);
            int activeGroups=0;
            foreach(var entry in SocialEquipment.Enumerate(p))
            {
                var item=entry.Item;
                if(!FishingEquipmentCatalog.TryGet(item.type,lava,out var gear))continue;
                if(expanded)activeGroups|=1<<gear.Group;
                all.Add(new Candidate{Slot=entry.Rank*20+entry.Slot,Source=0,Item=item,Gear=gear});
            }
            if(SocialSource(p,13))Add(p.armor,SocialSource(p,10)?10:13,20,1);
            Add(p.inventory,0,50,2);if(p.useVoidBag())Add(p.bank4.item,0,40,3);
            void Add(Item[] array,int start,int end,int source)
            {
                for(int slot=start;slot<end;slot++)
                {
                    var item=array[slot];FishingGear gear;
                    if(item==null || item.IsAir || !allowed(array,slot) || !FishingEquipmentCatalog.TryGet(item.type,lava,out gear))continue;
                    // A higher catalog rank for another bobber does not grant
                    // another +10. The two bags and earring have distinct groups.
                    if((activeGroups&(1<<gear.Group))!=0)continue;
                    all.Add(new Candidate{Array=array,Slot=slot,Source=source,Item=item,Gear=gear});
                }
            }
            var ordered=all.OrderByDescending(x=>x.Gear.Score).ThenBy(x=>x.Source).ThenBy(x=>x.Slot).ThenBy(x=>x.Item.type).ToList();
            if(requireLava)
            {
                if(expanded && all.Any(x=>x.Source==0 && LavaAccessory(x.Item.type)))return null;
                foreach(var candidate in ordered)
                {
                    if(candidate.Source==0 || !LavaAccessory(candidate.Item.type))continue;
                    var targets=Enumerable.Range(3,7).Where(slot=>(manualSlots&(1<<slot))==0)
                        .OrderBy(slot=>Replacement(p.armor[slot],true)).ThenBy(slot=>GearScore(p.armor[slot],true)).ThenBy(slot=>slot);
                    foreach(int target in targets)
                        if(CanSwap(p,candidate.Array,candidate.Slot,target,true))return ToMove(candidate,target);
                }
                return null;
            }
            for(int target=0;target<3;target++)
            {
                if((manualSlots&(1<<target))!=0)continue;FishingGear current;
                int score=FishingEquipmentCatalog.TryGet(p.GetEffectiveArmor(target).type,lava,out current) && current.ArmorSlot==target?current.Score:0;
                foreach(var candidate in ordered)if(candidate.Source!=0 && candidate.Gear.ArmorSlot==target && candidate.Gear.Score>score && CanSwap(p,candidate.Array,candidate.Slot,target,true))return ToMove(candidate,target);
            }
            int capacity=Enumerable.Range(3,7).Count(p.IsItemSlotUnlockedAndUsable);
            // An inaccessible best candidate must not suppress a compatible
            // alternative from the same effect group. Each rejection removes
            // one finite candidate and recomputes the existing catalog order.
            while(ordered.Count!=0)
            {
                var selected=FishingEquipmentCatalog.Accessories(ordered.Select(x=>x.Key),lava).Where(key=>key.Source!=0 || key.Slot<10).Take(capacity).Select(key=>ordered.First(x=>x.Source==key.Source && x.Slot==key.Slot && x.Item.type==key.Type)).ToArray();
                var wanted=selected.FirstOrDefault(x=>x.Source!=0);if(wanted==null)return null;
                var targets=Enumerable.Range(3,7).Where(slot=>p.IsItemSlotUnlockedAndUsable(slot) && (manualSlots&(1<<slot))==0 && !selected.Any(x=>x.Source==0 && x.Slot==slot)).OrderBy(slot=>Replacement(p.armor[slot],lava)).ThenBy(slot=>GearScore(p.armor[slot],lava)).ThenBy(slot=>slot);
                foreach(int target in targets)if(CanSwap(p,wanted.Array,wanted.Slot,target,true))return ToMove(wanted,target);
                ordered.Remove(wanted);
            }
            return null;
        }
        // A currently unneeded lava hook is still old fishing equipment and is
        // replaced before an empty/nonfishing slot, even in ordinary water.
        private static int GearScore(Item item,bool lava){FishingGear gear;return FishingEquipmentCatalog.TryGet(item.type,true,out gear)?gear.Score:0;}
        private static int Replacement(Item item,bool lava){FishingGear gear;return FishingEquipmentCatalog.TryGet(item.type,true,out gear)?0:item.IsAir?1:2;}
        private static Move ToMove(Candidate item,int target){return new Move{Source=item.Array,Slot=item.Slot,Item=item.Item,Target=target};}
    }
}
