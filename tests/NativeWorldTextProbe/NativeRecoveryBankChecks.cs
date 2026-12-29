using System;
using System.Reflection;
using JueMingR.Platform.Items;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeRecoveryBankChecks
    {
        internal static void Run(object context)
        {
            var host=Get(context,"Recovery");var ownership=(ItemOperationOwnership)Get(Get(host,"Items"),"Ownership");var p=Main.LocalPlayer;
            foreach(var item in p.inventory)item.TurnToAir();for(int a=0;a<4;a++)foreach(var item in NativeCoinChecks.Bank(p,a).item)item.TurnToAir();
            p.bank4.item[0].SetDefaults(ItemID.IronskinPotion);p.bank4.item[0].stack=3;p.bank4.item[2]=NativeCoinChecks.Coin(73,1);
            var mask=new ulong[]{0,0,0,0,7};long session=ownership.Session;
            Require(ownership.TryBeginRecovery(session,mask,808),"synthetic pending bank ranges admitted");
            var refs=(Item[])p.bank4.item.Clone();p.inventory[50]=NativeCoinChecks.Coin(73,1);
            try
            {
                Require(ChestUI.MoveCoins(p.inventory,p.bank4)==0 && p.inventory[50].stack==1 && ReferenceEquals(refs[1],p.bank4.item[1]),"real MoveCoins protects target money and Air normalization");
                Require(!p.BuyItem(100),"ordinary native BuyItem respects protected bank payment range");
                p.chest=-5;p.inventory[10].SetDefaults(ItemID.IronskinPotion);p.inventory[10].stack=2;
                Require(!ChestUI.TryPlacingInChest(p.inventory,10,false,0) && p.bank4.item[0].stack==3,"shift store cannot merge into protected bank stack");
                ChestUI.LootAll();ChestUI.Restock();ChestUI.DepositAll();ChestUI.QuickStack();
                ItemSorting.SortInventory(p.bank4,false,false);
                Require(p.bank4.item[0].stack==3 && ReferenceEquals(refs[0],p.bank4.item[0]) && p.bank4.item[2].stack==1,"real bulk bank buttons and sort preserve protected range");
                var incoming=new Item();incoming.SetDefaults(ItemID.IronskinPotion);
                var method=typeof(Player).GetMethod("GetItem_FillIntoOccupiedSlot_VoidBag",BindingFlags.Instance|BindingFlags.NonPublic);
                Require(!(bool)method.Invoke(p,new object[]{p.bank4.item,incoming,GetItemSettings.LootAllFromBank,incoming,0}) && p.bank4.item[0].stack==3,"void pickup skips protected matching stack");
                p.chest=-2;ChestUI.TryPlacingInChest(p.inventory,10,false,0);Require(p.inventory[10].IsAir && p.bank.item[0].type==ItemID.IronskinPotion,"unrelated personal bank remains usable");
            }
            finally{ownership.EndRecovery(session,mask,808);p.chest=-1;}
            mask=new ulong[]{1UL<<10,0,0,0,0};Require(ownership.TryBeginRecovery(session,mask,809),"pending main medication admitted");
            p.inventory[10].SetDefaults(ItemID.IronskinPotion);p.inventory[10].stack=3;var original=p.inventory[10];p.chest=-3;
            try{ChestUI.DepositAll();Require(ReferenceEquals(p.inventory[10],original) && p.inventory[10].stack==3,"bank deposit cannot move protected main medication source");}
            finally{ownership.EndRecovery(session,mask,809);p.chest=-1;}
            var previous=Main.chest[0];
            Require(ownership.TryBeginStore(session,1UL<<10),"nearby source held");
            try
            {
                Main.chest[0]=null;Chest.CreateWorldChest(0,43,41);p.chest=0;
                var chest=Main.chest[0].item;chest[0]=new Item(ItemID.StoneBlock){stack=30};
                p.inventory[10]=new Item(ItemID.Wood){stack=7};p.inventoryChestStack[10]=true;
                p.inventory[11]=new Item(ItemID.StoneBlock){stack=12};
                ChestUI.QuickStack();
                Require(chest[0].stack==42 && p.inventory[11].IsAir && p.inventory[10].stack==7 &&
                    p.inventoryChestStack[10] && ownership.IsProtected(10),"current chest accepts stone without touching the outstanding wood");
                chest[1]=new Item(ItemID.Wood){stack=20};
                ChestUI.QuickStack();
                Require(chest[1].stack==20 && p.inventory[10].stack==7,"same type may not be forwarded a second time");
                chest[1].stack=chest[1].maxStack;
                ChestUI.QuickStack();
                Require(chest[2].IsAir && p.inventory[10].stack==7,"full matching stack with an empty slot remains a conflict");
                for(int i=2;i<Main.chest[0].maxItems;i++)chest[i]=new Item(ItemID.DirtBlock);
                p.inventory[11]=new Item(ItemID.StoneBlock);
                ChestUI.QuickStack();
                Require(chest[0].stack==43 && p.inventory[10].stack==7,"full chest without wood capacity can still merge stone");
                var oldWallet=p.inventory[50];p.inventory[50]=new Item();
                for(int bank=0;bank<4;bank++)
                {
                    p.chest=-2-bank;
                    var personal=p.GetCurrentContainer().item;
                    var prior=(Item[])personal.Clone();
                    for(int i=0;i<personal.Length;i++)personal[i]=new Item();
                    personal[0]=new Item(ItemID.StoneBlock){stack=30};
                    p.inventory[11]=new Item(ItemID.StoneBlock){stack=12};
                    ChestUI.QuickStack(false);
                    Require(personal[0].stack==42 && p.inventory[11].IsAir && p.inventory[10].stack==7 &&
                        p.inventoryChestStack[10] && ownership.IsProtected(10),"independent personal stack "+p.chest);
                    personal[1]=new Item(ItemID.Wood);personal[1].stack=personal[1].maxStack;
                    ChestUI.QuickStack(false);
                    Require(personal[2].IsAir && p.inventory[10].stack==7,"bank fallback cannot move held wood "+p.chest);
                    for(int i=2;i<personal.Length;i++)personal[i]=new Item(ItemID.DirtBlock);
                    personal[2]=NativeCoinChecks.Coin(72,1);personal[3]=NativeCoinChecks.Coin(72,1);
                    ChestUI.QuickStack(false);
                    Require(personal[2].stack==1 && personal[3].stack==1 && p.inventory[10].stack==7,
                        "coin compaction would free a slot for held wood "+p.chest);
                    personal[3]=NativeCoinChecks.Coin(73,1);
                    p.inventory[11]=new Item(ItemID.StoneBlock);
                    ChestUI.QuickStack(false);
                    Require(personal[0].stack==43 && p.inventory[11].IsAir && p.inventory[10].stack==7 &&
                        NativeCoinChecks.Total(personal,40)==10100,"full bank keeps both denominations, can still stack stone "+p.chest);
                    personal[3]=NativeCoinChecks.Coin(72,1);
                    personal[1]=new Item(ItemID.DirtBlock);
                    p.inventory[11]=new Item(ItemID.StoneBlock);
                    personal[4]=p.inventory[10];
                    ChestUI.QuickStack(false);
                    Require(personal[0].stack==43 && p.inventory[11].stack==1 && p.inventory[10].stack==7,
                        "held wood aliased by the receiver "+p.chest);
                    personal[4]=new Item(ItemID.DirtBlock);
                    ChestUI.QuickStack(false);
                    Require(personal[0].stack==44 && p.inventory[11].IsAir && p.inventory[10].stack==7 &&
                        NativeCoinChecks.Total(personal,40)==200,"independent stone and personal coin compaction "+p.chest);
                    Array.Copy(prior,personal,prior.Length);
                }
                p.inventory[50]=oldWallet;
                p.chest=-2;
                var saved=p.bank.item[0];var second=p.bank4.item[1];
                mask=new ulong[]{0,0,0,0,1};
                Require(ownership.TryBeginRecovery(session,mask,810),"pending void source");
                try
                {
                    p.bank.item[0]=new Item(ItemID.StoneBlock){stack=30};
                    p.bank4.item[1]=new Item(ItemID.StoneBlock){stack=12};
                    ChestUI.QuickStack(true);
                    Require(p.bank.item[0].stack==42 && p.bank4.item[1].IsAir && p.bank4.item[0].stack==3,
                        "independent void source still moves without touching held potion");
                    p.bank.item[0]=saved;
                    ChestUI.QuickStack(true);
                    Require(saved.stack==2 && p.bank4.item[0].stack==3,"held potion would move from void");
                }
                finally {ownership.EndRecovery(session,mask,810);p.bank4.item[1]=second;p.bank.item[0]=saved;}
            }
            finally
            {
                p.chest=-1;Main.chest[0]=previous;p.inventoryChestStack[10]=false;
                ownership.FinishStore(session,new ItemOperationResult(ItemOperationState.Completed));
            }
            Console.WriteLine("PASS G07 ownership: native bank coin/Air, manual payment, shift/bulk/sort, void receiver, main source and independent bank.");
        }
    }
}
