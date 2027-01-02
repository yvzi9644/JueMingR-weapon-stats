using System;
using System.Linq;
using JueMingR.Platform.Items;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeInventoryStackingChecks
    {
        private static Item Wood(int amount) => new Item(ItemID.Wood) { stack=amount };

        // All writes below target the isolated fixture. Use native loops,
        // including the shared open/nearby transfer, not just slot predicates.
        private static void FavoriteTransfers(object context,object storage)
        {
            Player p=Main.LocalPlayer;
            int open=p.chest,mode=Main.netMode;
            var location=p.position;
            bool oldVoid=p.IsVoidVaultEnabled;
            var world=Main.chest;
            var pack=(Item[])p.inventory.Clone();
            var bank=(Item[])p.bank.item.Clone();
            try
            {
                Main.netMode=0;
                Main.chest=new Chest[8000];
                p.chest=7997;p.position=new Microsoft.Xna.Framework.Vector2(48*16,40*16);
                var chest=Main.chest[p.chest]=Chest.CreateOutOfArray(p.chest,48,40,100);
                chest.FillWithEmptyInstances();
                p.IsVoidVaultEnabled=false;
                for(int i=0;i<p.inventory.Length;i++)p.inventory[i]=new Item();
                p.bank.FillWithEmptyInstances();
                NativeChestFavoriteChecks.Enabled(context,true);
                NativeChestFavoriteChecks.Ready(context,chest);
                var slots=chest.item;
                Item fixedWood=slots[0]=Wood(100);
                Item arrows=slots[79]=new Item(ItemID.WoodenArrow){stack=13};
                foreach(int i in new[]{0,1,79})NativeChestFavoriteChecks.Toggle(context,slots,i);
                slots[8]=Wood(3);slots[68]=Wood(4);
                ItemSorting.SortInventory(chest,false,false);
                Require(slots[0]==fixedWood && fixedWood.stack==100 && slots[1].IsAir &&
                    slots[2].type==ItemID.Wood && slots[2].stack==7 && slots[79]==arrows,
                    "sorting consolidates only unmarked sources and skips the marked separator");
                p.inventory[10]=Wood(5);
                p.inventory[54]=new Item(ItemID.WoodenArrow);
                p.inventory[54].stack=p.inventory[54].maxStack;
                ChestUI.Restock();
                Require(p.inventory[10].stack==12 && slots[2].IsAir && fixedWood.stack==100 &&
                    slots[79]==arrows && arrows.stack==13 && p.inventory.Count(i=>i.type==ItemID.WoodenArrow)==1,
                    "restock and ammo swap skip marked stacks");
                slots[3]=Wood(2);
                ChestUI.LootAll();
                Require(p.inventory[10].stack==14 && slots[3].IsAir && slots[0]==fixedWood &&
                    fixedWood.stack==100 && slots[79]==arrows,"loot all skips both marked stacks");
                p.inventory[54]=new Item();
                p.inventory[11]=new Item(ItemID.StoneBlock){stack=5};
                ChestUI.DepositAll();
                Require(fixedWood.stack==114 && slots[1].IsAir && slots[2].type==ItemID.StoneBlock &&
                    slots[2].stack==5 && p.inventory[10].IsAir && p.inventory[11].IsAir,"deposit may append to a marked pile but cannot fill its separator");
                slots[2]=new Item();fixedWood.stack=fixedWood.maxStack-1;
                p.inventory[10]=Wood(3);
                ChestUI.QuickStack();
                Require(p.inventory[10].IsAir && fixedWood.stack==fixedWood.maxStack && slots[1].IsAir &&
                    slots[2].type==ItemID.Wood && slots[2].stack==2,"open stack puts only the remainder in ordinary space");
                p.chest=-1;
                foreach(bool smart in new[]{false,true})
                {
                    slots[2]=new Item();p.inventory[10]=Wood(4);
                    QuickStacking.QuickStackToNearbyChests(p,smart);
                    Require(p.inventory[10].IsAir && slots[0]==fixedWood && slots[1].IsAir &&
                        slots[2].type==ItemID.Wood && slots[2].stack==4,"unopened nearby chest excludes marked free slots, smart="+smart);
                }
                slots[2]=new Item();
                int sibling=new[]{ItemID.RichMahogany,ItemID.BorealWood,ItemID.PalmWood}.First(type=>
                    ItemSorting.GetSortingLayerIndex(type)==ItemSorting.GetSortingLayerIndex(ItemID.Wood));
                p.inventory[10]=new Item(sibling);
                QuickStacking.QuickStackToNearbyChests(p,false);
                Require(p.inventory[10].type==sibling && slots[1].IsAir && slots[2].IsAir,"regular stack has no exact match");
                QuickStacking.QuickStackToNearbyChests(p,true);
                Require(p.inventory[10].IsAir && slots[1].IsAir && slots[2].type==sibling,"category-only smart deposit honors the same excluded blank");
                FavoriteHopper(chest);
                FavoriteBank(context,storage,p);
                p.chest=chest.index;
                NativeChestFavoriteChecks.Enabled(context,false);
                slots[2]=new Item();p.inventory[10]=Wood(2);
                ChestUI.QuickStack();
                // The hopper left a partial stack in slot 3. Vanilla fills
                // that stack before it ever considers an empty position.
                Require(slots[1].IsAir && slots[3].type==ItemID.Wood && slots[3].stack==4 && p.inventory[10].IsAir,
                    "disabled first appends to the existing hopper output");
                slots[3].stack=slots[3].maxStack;p.inventory[10]=Wood(2);
                ChestUI.QuickStack();
                Require(slots[1].type==ItemID.Wood && slots[1].stack==2 && p.inventory[10].IsAir,"disabled uses the native first empty slot");
            }
            finally
            {
                Main.chest=world;p.chest=open;p.position=location;p.IsVoidVaultEnabled=oldVoid;Main.netMode=mode;
                Array.Copy(pack,p.inventory,pack.Length);Array.Copy(bank,p.bank.item,bank.Length);
                NativeChestFavoriteChecks.Enabled(context,false);
            }
            Console.WriteLine("PASS native chest favorites: sort, refill/ammo, loot, deposit, open/nearby/smart stack, single-player hopper, piggy-bank capacity and disabled.");
        }

        private static void FavoriteHopper(Chest chest)
        {
            var slots=chest.item;
            for(int i=2;i<slots.Length;i++)if(i!=79)slots[i]=new Item(ItemID.StoneBlock);
            var move=typeof(Wiring).GetMethod("TryToPutItemInChest",Flags);
            bool Push(WorldItem item)=>(bool)move.Invoke(null,new object[]{item,chest});
            Item fixedWood=slots[0];fixedWood.stack--;
            var pickup=new WorldItem(Wood(3));
            Require(Push(pickup) && fixedWood.stack==fixedWood.maxStack && pickup.stack==2 && pickup.active,
                "hopper commits only the real partial fill");
            ItemSorting.SortInventory(chest,false,false);
            Require(slots[0]==fixedWood && fixedWood.stack==fixedWood.maxStack && slots[1].IsAir,
                "unattended hopper sort leaves marked piles and blanks alone");
            for(int i=2;i<slots.Length;i++)if(i!=79)slots[i]=new Item(ItemID.StoneBlock);
            slots[1]=Wood(0);
            Require(!Push(pickup) && pickup.active && pickup.stack==2 && slots[1].IsAir,"a marked exhausted item is not empty capacity");
            slots[1]=new Item();slots[3]=new Item();
            Require(Push(pickup) && !pickup.active && slots[1].IsAir && slots[3].type==ItemID.Wood &&
                slots[3].stack==2,"hopper consumes only after an ordinary slot opens");
        }

        private static void FavoriteBank(object context,object storage,Player p)
        {
            p.chest=-2;
            NativeChestFavoriteChecks.Ready(context,p.bank);
            var bank=p.bank.item;
            bank[0]=Wood(1);bank[0].stack=bank[0].maxStack;
            for(int i=2;i<bank.Length;i++)bank[i]=new Item(ItemID.StoneBlock);
            NativeChestFavoriteChecks.Toggle(context,bank,0);
            NativeChestFavoriteChecks.Toggle(context,bank,1);
            var capacity=Get(storage,"nativeStack").GetType().GetMethod("HasMatchingCapacity",Flags);
            bool Room()=>(bool)capacity.Invoke(null,new object[]{p.bank,Wood(2)});
            Require(!Room(),"automatic storage cannot count the sole reserved blank");
            bank[0].stack--;
            Require(Room(),"automatic storage can still append one item to a marked stack");
            p.inventory[10]=Wood(2);
            ChestUI.DepositAll();
            Require(bank[0].stack==bank[0].maxStack && bank[1].IsAir && p.inventory[10].stack==1,
                "local deposit conserves the true surplus");
            p.inventory[10]=new Item();
            bank[2]=new Item();bank[8]=new Item(ItemID.SilverCoin);
            NativeChestFavoriteChecks.Toggle(context,bank,8);
            bank[8]=new Item();p.inventory[10]=new Item(ItemID.SilverCoin){stack=4};
            ChestUI.DepositAll();
            Require(bank[1].IsAir && bank[2].IsAir && bank[8].type==ItemID.SilverCoin && bank[8].stack==4 &&
                p.inventory[10].IsAir,"coin fallback in ordinary DepositAll prioritizes the remembered denomination");
            // The only two blanks are protected. One can accept silver,
            // freeing an ordinary coin slot only when new money arrives.
            bank[8]=new Item();bank[2]=new Item(ItemID.SilverCoin);bank[3]=new Item(ItemID.GoldCoin);
            p.inventory[10]=Wood(2);p.inventory[11]=new Item(ItemID.StoneBlock);
            var ownership=(ItemOperationOwnership)Get(Get(Get(context,"Tools"),"Items"),"Ownership");
            long session=ownership.Session;
            Require(ownership.TryBeginStore(session,1UL<<10),"hold a packed source while using an open piggy bank");
            try
            {
                ChestUI.QuickStack();
                Require(p.inventory[10].stack==2 && p.inventory[11].IsAir && bank[4].stack==2 && bank[8].IsAir,
                    "no ordinary gap for held wood, independent stone may still stack");
                p.inventory[50]=new Item(ItemID.SilverCoin);
                ChestUI.QuickStack();
                Require(p.inventory[10].stack==2 && p.inventory[50].stack==1 && bank[2].type==ItemID.SilverCoin && bank[8].IsAir,
                    "a remembered silver refill would free an ordinary slot for held wood");
            }
            finally {ownership.FinishStore(session,new ItemOperationResult(ItemOperationState.Completed));}
            ChestUI.QuickStack();
            Require(p.inventory[10].IsAir && p.inventory[50].IsAir && bank[2].type==ItemID.Wood && bank[2].stack==2 &&
                bank[8].type==ItemID.SilverCoin && bank[8].stack==2,"release enables exactly the predicted transfer");
            foreach(int slot in new[]{0,1,8})NativeChestFavoriteChecks.Toggle(context,bank,slot);
        }
    }
}
