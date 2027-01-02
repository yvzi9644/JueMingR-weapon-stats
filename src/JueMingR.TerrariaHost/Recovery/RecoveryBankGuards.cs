using System;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.CoinDeposit;
using JueMingR.TerrariaHost.ChestFavorites;
using Terraria;
using Terraria.GameContent;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Recovery
{
    // Personal-bank writes that bypass ItemSlot. Only the actual container or
    // packed source intersects ownership; unrelated world chests stay usable.
    internal static class RecoveryBankGuards
    {
        private static HostRecovery host;
        private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        internal static void Install(HostRecovery value,Harmony harmony)
        {
            host=value;
            Type[] fill={typeof(Item[]),typeof(Item),typeof(GetItemSettings),typeof(Item),typeof(int)};
            Patch(harmony,typeof(Player),"GetItem_FillIntoOccupiedSlot_VoidBag",fill,nameof(Fill));
            Patch(harmony,typeof(Player),"GetItem_FillEmptyInventorySlot_VoidBag",fill,nameof(Fill));
            Patch(harmony,typeof(ChestUI),"MoveCoins",new[]{typeof(Item[]),typeof(Item[]),typeof(int)},nameof(Coins));
            Patch(harmony,typeof(ChestUI),"TryPlacingInChest",new[]{typeof(Item[]),typeof(int),typeof(bool),typeof(int)},nameof(Place));
            Patch(harmony,typeof(ChestUI),"LootAll",Type.EmptyTypes,nameof(Current));
            Patch(harmony,typeof(ChestUI),"DepositAll",Type.EmptyTypes,nameof(Deposit));
            Patch(harmony,typeof(ChestUI),"Restock",Type.EmptyTypes,nameof(Restock));
            Patch(harmony,typeof(ChestUI),"QuickStack",new[]{typeof(bool)},nameof(Stack));
            Patch(harmony,typeof(ItemSorting),"SortInventory",new[]{typeof(Chest),typeof(bool),typeof(bool)},nameof(Sort));
            Patch(harmony,typeof(QuickStacking),"QuickStackToNearbyChests",new[]{typeof(Player),typeof(bool)},nameof(Pack));
            Patch(harmony,typeof(QuickStacking),"QuickStackToNearbyBanks",new[]{typeof(Player)},nameof(Banks));
        }
        private static void Patch(Harmony h,Type type,string name,Type[] args,string prefix)
        {var method=type.GetMethod(name,Flags,null,args,null);if(method==null)throw new MissingMethodException(type.FullName,name);h.Patch(method,new HarmonyMethod(typeof(RecoveryBankGuards).GetMethod(prefix,Flags)));}
        private static bool Active {get{return host!=null && host.Player!=null && !host.Items.World.AutomaticOperation && host.Items.Ownership.AnyProtected;}}
        private static int Account(Item[] array)
        {var p=host.Player;for(int a=0;a<5;a++)if(ReferenceEquals(RecoverySource.AccountItems(p,a),array))return a;return -1;}
        private static bool Owned(Item[] array,int slot)
        {if(!Active)return false;int a=Account(array);return a>=0 && host.Items.Ownership.IsProtected(a,slot);}
        private static bool Any(Item[] array)
        {if(!Active || array==null)return false;int a=Account(array);if(a<0)return false;for(int i=0;i<(a==0?58:40);i++)if(host.Items.Ownership.IsProtected(a,i))return true;return false;}
        private static bool Fill(Item[] __0,int __4,ref bool __result)
        {if(!Owned(__0,__4))return true;__result=false;return false;}
        private static bool Coins(Item[] __0,Item[] __1,int __2,ref long __result)
        {
            if(!Active)return true;
            for(int i=0;i<__0.Length;i++)if(Owned(__0,i) && __0[i].IsACoin && !__0[i].favorited){__result=0;return false;}
            for(int i=0;i<__2;i++)if(Owned(__1,i) && (__1[i].IsAir || __1[i].IsACoin)){__result=0;return false;}
            return true;
        }
        private static bool Place(Item[] __0,int __1,bool __2,ref bool __result)
        {
            if(!Active || __2)return true;
            if(Owned(__0,__1)){__result=false;return false;}
            var chest=Main.LocalPlayer.GetCurrentContainer();if(chest==null)return true;Item source=__0[__1];
            for(int i=0;i<chest.maxItems;i++)if(Owned(chest.item,i) && (chest.item[i].IsAir || chest.item[i].stack<chest.item[i].maxStack && Item.CanStack(source,chest.item[i])))
            {__result=false;return false;}return true;
        }
        private static bool Current(){return !Active || !Any(Main.LocalPlayer.GetCurrentContainer()?.item);}
        private static bool Deposit()
        {
            if(!Active)return true;
            if(!Current())return false;
            // After MoveCoins, ordinary DepositAll can still clone leftover
            // currency in pack slots 10..49 into a reserved bank position.
            var array=host.Player.inventory;
            bool reserved=FavoriteSlots.For(Main.LocalPlayer.GetCurrentContainer()).HasMarks;
            for(int i=10;i<50;i++)
                if(Owned(array,i) && !array[i].IsAir && !array[i].favorited && (reserved || !array[i].IsACoin))return false;
            return true;
        }
        private static bool Stack(bool __0)
        {
            if(!Active)return true;
            var p=host.Player;
            if(p.chest>=Main.chest.Length || p.chest< -5 || !Current())return false;
            if(!ReferenceEquals(p,Main.LocalPlayer))return false;
            bool personal=p.chest<=-2;
            var chest=p.GetCurrentContainer();
            if(chest?.item==null || chest.maxItems<=0 || chest.maxItems>chest.item.Length ||
                (personal ? Account(chest.item)!=-p.chest-1 || chest.maxItems!=chest.item.Length :
                    p.chest<0 || !ReferenceEquals(Main.chest[p.chest],chest) || Account(chest.item)>=0))return false;
            var source=__0?p.bank4.item:p.inventory;
            if(ReferenceEquals(source,chest.item))return false;
            int first=__0?0:10, end=__0?p.bank4.maxItems:personal?54:50;
            int count=__0?source.Length:58;
            if(end>count || count>source.Length)return false;

            // Personal QuickStack runs MoveCoins before selecting noncoins.
            // Even a full bank can gain a free cell (e.g. two single silvers)
            // or consume the last one. An earmarked slot cannot accept a
            // noncoin even when the whole currency was spent.
            var layout=FavoriteSlots.For(chest);
            int spaces=0,coins=0;
            long value=0;
            for(int j=0;j<chest.maxItems;j++)
            {
                Item target=chest.item[j];
                if(target==null)return false;
                if(target.IsAir){if(!layout.IsMarked(j))spaces++;}
                else if(personal && CoinRules.TryValue(target.type,target.stack,out long amount))
                {coins++;value+=amount;}
            }
            for(int i=0;i<count;i++)
            {
                Item item=source[i];
                if(item==null)return false;
                bool held=Owned(source,i) || !__0 && p.inventoryChestStack[i];
                if(coins!=0 && !item.favorited && CoinRules.TryValue(item.type,item.stack,out long amount) && amount>0)
                {
                    if(held)return false;
                    value+=amount;
                }
                if(!held)continue;
                for(int k=0;k<count;k++)if(i!=k && ReferenceEquals(item,source[k]))return false;
                for(int j=0;j<chest.maxItems;j++)if(ReferenceEquals(item,chest.item[j]))return false;
            }
            if(coins!=0 && layout.HasMarks)
            {
                // Use the same read-only plan as MoveCoins. If another guard
                // refuses the transaction the existing gaps remain usable.
                if(spaces==0 && layout.Ready)
                {
                    var plan=FavoriteCoinSlots.Prepare(source,chest.item,layout,null);
                    if(plan!=null)
                        for(int j=0;j<chest.maxItems;j++)
                            if(!layout.IsMarked(j) && plan.EmptyAfter(j)){spaces++;break;}
                }
            }
            else if(coins!=0)
            {
                spaces+=coins;
                for(int d=0;d<3;d++,value/=100)if(value%100!=0)spaces--;
                spaces-=(int)((value+Item.CommonMaxStack-1)/Item.CommonMaxStack);
            }
            // A full stack still selects that type for the empty-slot pass.
            for(int i=first;i<end;i++)
            {
                if(!Owned(source,i) && (__0 || !p.inventoryChestStack[i]))continue;
                Item item=source[i];
                if(item.IsAir || item.favorited || item.IsACoin)continue;
                for(int j=0;j<chest.maxItems;j++)
                {
                    Item target=chest.item[j];
                    if(!target.IsAir && item.type==target.type &&
                        (spaces>0 || target.stack!=target.maxStack && Item.CanStack(item,target)))return false;
                }
            }
            return true;
        }
        private static bool Restock()
        {
            if(!Active)return true;if(!Current())return false;
            var chest=host.Player.GetCurrentContainer();if(chest==null)return true;
            for(int i=0;i<58;i++)if(Owned(host.Player.inventory,i))
            {var target=host.Player.inventory[i];if(target.IsAir || target.stack>=target.maxStack)continue;for(int j=0;j<chest.maxItems;j++)if(!chest.item[j].IsAir && Item.CanStack(target,chest.item[j]))return false;}
            return true;
        }
        private static bool Sort(Chest __0){return !Active || __0==null || !Any(__0.item);}
        private static bool Pack(Player __0)
        {
            if(!Active || !ReferenceEquals(__0,host.Player) || !__0.useVoidBag())return true;
            for(int i=0;i<40;i++){Item item=__0.bank4.item[i];if(Owned(__0.bank4.item,i) && !item.IsAir && !item.favorited && !item.IsACoin)return false;}return true;
        }
        private static bool Banks(Player __0)
        {
            if(!Active || !ReferenceEquals(__0,host.Player))return true;
            foreach(var entry in NearbyChests.GetBanksInRangeOf(__0))
            {
                var items=entry.chest.item;
                for(int i=0;i<entry.chest.maxItems;i++)if(Owned(items,i))
                {
                    Item target=items[i];if(target.IsAir || target.IsACoin)return false;
                    for(int s=10;s<50;s++){Item source=__0.inventory[s];if(!source.IsAir && !source.favorited && !source.IsACoin && target.stack<target.maxStack && Item.CanStack(source,target))return false;}
                }
            }
            return true;
        }
    }
}
