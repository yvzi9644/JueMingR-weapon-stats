using System;
using System.Collections;
using System.Linq;
using JueMingR.Features.Processing;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Achievements;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionServiceChecks
    {
        internal static void Run(object context)
        {
            var host = Get(context,"Companions");
            var shell = Get(context,"Shell");
            var window = Get(shell,"CompanionUi");
            var id = ((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Last().Id;
            var human = Main.LocalPlayer;
            var ai = (Player)Call(host,"GetBody",id);
            var actor = Call(host,"Owned",ai);
            var gesture = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture");
            var inventory = ai.inventory.ToArray();
            var wallet = human.inventory.ToArray();
            var oldShop = Main.instance.shop;
            var previous = Main.npc[22];
            var book = Main.BestiaryDB;
            var tracker = Main.BestiaryTracker;
            var playerPos = human.position;
            var position = ai.position;
            var oldReforge = Main.reforgeItem;
            int page = Main.npcShop, talk = human.talkNPC, split = Main.stackSplit;
            bool open = Main.playerInventory, forge = Main.InReforgeMenu;
            bool click = Main.mouseLeft, release = Main.mouseLeftRelease;
            bool pending = (bool)Get(actor,"TileReachPending");
            long Copper(Player p) => Utils.CoinsCount(p.inventory,54,55,56,57,58);
            void Hold() => Require((bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,
                14,Enum.Parse(gesture,"Left")),"AI sale/forge source admitted "+Get(host,"Feedback"));
            void Press(int area)
            {
                Main.mouseLeft = Main.mouseLeftRelease = true;
                if (area == 15) ItemSlot.Handle(Main.instance.shop[1].item,15,39);
                else ItemSlot.Handle(ref Main.reforgeItem,5);
                Main.mouseLeft = false;
            }
            bool Roll() => (bool)Call(host,"RollHeldForge",Get(host,"ForgeItem"),false);
            try
            {
                if (NPCInteractions.All.Count == 0) NPCInteractions.Initialize();
                Main.BestiaryTracker = new BestiaryUnlocksTracker();
                Main.BestiaryDB = new BestiaryDatabase();
                Main.instance.shop = new Chest[100];
                var stock = Main.instance.shop[1] = Chest.CreateShop();
                for (int i=0;i<40;i++) stock.item[i]=new Item();
                stock.item[0]=new Item(ItemID.Torch);
                for (int i=0;i<58;i++) { human.inventory[i]=new Item(); ai.inventory[i]=new Item(); }
                var merchant = Main.npc[22] = new NPC();
                merchant.SetDefaults(NPCID.Merchant);
                merchant.whoAmI=22;
                merchant.active=merchant.homeless=true;
                human.position = new Vector2(60*16,58*16);
                merchant.Center=human.Center;
                Set(human,"talkNPC",22);
                Set(actor,"TileReachPending",false);
                Main.playerInventory=true;
                Main.InReforgeMenu=false;
                Main.SetNPCShopIndex(1);
                var oldHelper=Main.shopSellbackHelper;
                ai.position=human.position+new Vector2(450,0);
                var sword=ai.inventory[14]=new Item(ItemID.CopperBroadsword);
                Require(sword.Prefix(PrefixID.Legendary),"native sellable sword has a known prefix");
                Hold();
                Press(15);
                Require(ai.inventory[14]==sword && Copper(ai)==0 && (bool)Get(host,"HasItemGesture"),
                    "distant seller cannot use the human's shop");
                ai.position=human.position;
                Press(15);
                Require(Copper(ai)>0 && Copper(human)==0 && ai.inventory[14].IsAir && stock.item[39].IsAir &&
                    Main.shopSellbackHelper==oldHelper,"actual seller alone receives proceeds and private stock: "+Get(host,"Feedback"));
                var offer=((IEnumerable)Call(host,"Buybacks",id)).Cast<object>().Single();
                long revision=(long)Get(host,"BuybackRevision");
                Require((bool)Call(host,"BuyBack",id,offer,revision) && Copper(ai)==0 &&
                    ai.inventory.Count(i=>i.type==sword.type && i.prefix==sword.prefix)==1 &&
                    !(bool)Call(host,"BuyBack",id,offer,revision),"buyback returns the actual prefix once, paid by the seller: "+Get(host,"Feedback"));
                merchant.SetDefaults(NPCID.SkeletonMerchant);
                merchant.whoAmI=22;
                merchant.active=true;
                merchant.Center=human.Center;
                Main.instance.shop[20]=stock;
                Main.SetNPCShopIndex(20);
                ai.inventory[14]=new Item(ItemID.DirtBlock){stack=3};
                Hold();
                Main.mouseLeft=Main.mouseLeftRelease=true;
                ItemSlot.Handle(stock.item,15,39);
                Main.mouseLeft=false;
                Require(ai.inventory[14].IsAir && Copper(ai)==0 && !merchant.townNPC &&
                    ((IEnumerable)Call(host,"Buybacks",id)).Cast<object>().Count()==1,
                    "skeleton merchant keeps the native zero-value sale branch "+Get(host,"Feedback"));
                Main.SetNPCShopIndex(0);
                Main.InReforgeMenu=true;
                merchant.SetDefaults(NPCID.GoblinTinkerer);
                merchant.whoAmI=22;
                merchant.active=merchant.homeless=true;
                merchant.Center=human.Center;
                var source=ai.inventory[14]=new Item(ItemID.TerraBlade);
                Call(window,"ToggleIndependent",new object[]{null});
                Require(!(bool)Get(shell,"GoblinVisible"),"without a bound item companion window has priority");
                ai.inventory[52]=new Item(ItemID.GoldCoin){stack=3};
                Main.reforgeItem=new Item(ItemID.CopperBroadsword);
                Hold();
                Press(5);
                Require(!(bool)Get(host,"ReforgeSlotOccupied") && Main.reforgeItem.type==ItemID.CopperBroadsword,
                    "human forge slot protected");
                Main.reforgeItem=new Item();
                Press(5);
                Require((bool)Get(host,"ReforgeSlotOccupied") && Main.reforgeItem.IsAir,"bound AI projection: "+Get(host,"Feedback"));
                Require((bool)Get(shell,"GoblinVisible") && (bool)Call(shell,"CanUseGoblinAt",new Vector2(70,342)),
                    "projected item keeps the goblin list reachable outside the companion window");
                long cost=(long)Get(host,"ForgePrice");
                Require(cost>30000 && !Roll() && ai.inventory[14]==source && Copper(ai)==30000 && Copper(human)==0,
                    "unaffordable reforge leaves the source and both balances untouched, cost="+cost);
                human.inventory[52]=new Item(ItemID.PlatinumCoin){stack=2};
                Require(Roll() && Copper(ai)==0 && Copper(human)==2030000-cost && Main.reforgeItem.IsAir &&
                    ai.inventory[14].prefix!=0 && (long)Get(host,"forgeOwnerPaid")==cost-30000,
                    "only the exact shortfall is charged: "+Get(host,"Feedback"));
                long next=(long)Get(host,"ForgePrice");
                Require(Roll() && Copper(human)==2030000-cost-next && (long)Get(host,"forgePaid")==cost+next,
                    "a repeat obtains a fresh price and accumulates the two receipts: "+Get(host,"Feedback"));
                var input = Get(context,"Input");
                var processing = Get(context,"Processing");
                var automatic = Get(processing,"Reforge");
                var settings = ((ProcessingSettings[])Get(processing,"Settings"))[2];
                NativeQuickItemChecks.Until(()=>{settings.Poll();return settings.Ready;});
                var saved = settings.Value;
                try
                {
                    NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true));
                    long prior = Copper(human);
                    long fee = (long)Get(host,"ForgePrice");
                    NativeReforgeChecks.Sample(input,false);
                    Call(automatic,"Update");
                    Call(automatic,"Observe",true,120,310,15,fee);
                    NativeReforgeChecks.SampleWorld(input,true);
                    Call(automatic,"Update");
                    Call(automatic,"Update");
                    Require(prior-Copper(human)==fee && (bool)Get(automatic,"owned") && Main.reforgeItem.IsAir,
                        "one physical hold update spends the projected fee only once: "+Get(host,"Feedback"));
                    Call(automatic,"Observe",true,120,310,15,Get(host,"ForgePrice"));
                    NativeReforgeChecks.SampleWorld(input,false);
                    Call(automatic,"Update");
                    Require(prior-Copper(human)==fee && !(bool)Get(automatic,"owned"),"release retires the paid hold");
                }
                finally { NativeProcessingUiChecks.Save(settings,saved); }
                Press(5);
                Require(!(bool)Get(host,"ReforgeSlotOccupied") && ((Item)Get(host,"CursorItem")).prefix==ai.inventory[14].prefix,
                    "projected slot returns the actual rolled result to the same AI cursor");
                ai.inventory[53]=new Item(ItemID.PlatinumCoin){stack=3};
                Press(5);
                long before = Copper(human), self = Copper(ai), quote=(long)Get(host,"ForgePrice");
                Require(Roll() && before==Copper(human) && self-Copper(ai)==quote,"a solvent AI pays without using the owner");
                Console.WriteLine("PASS companion service slots: merchant, skeleton, AI buyback, manual and held reforge, split payments and release");
            }
            finally
            {
                Call(window,"Close");
                Call(host,"CancelItemGesture");
                Call(host,"MaintainServices",true);
                Set(actor,"TileReachPending",pending);
                inventory.CopyTo(ai.inventory,0);
                wallet.CopyTo(human.inventory,0);
                Main.instance.shop=oldShop;
                Main.npc[22]=previous;
                Main.BestiaryDB=book;
                Main.BestiaryTracker=tracker;
                human.position=playerPos;
                ai.position=position;
                Set(human,"talkNPC",talk);
                Main.SetNPCShopIndex(page);
                Main.reforgeItem=oldReforge;
                Main.playerInventory=open;
                Main.InReforgeMenu=forge;
                Main.stackSplit=split;
                Main.mouseLeft=click;
                Main.mouseLeftRelease=release;
            }
        }
    }
}
