using System;
using System.Linq;
using HarmonyLib;
using JueMingR.Features.Items;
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
        private static void CheckInterruptedRoutes(object context, object tools, object input, object items, object world, ItemOperationOwnership ownership)
        {
            CheckLucyTransfer(context,tools,input,items,ownership);
            CheckConfirmedSale(context,tools,input,items,world,ownership);
            CheckInterruptedSplit(context,tools,input,items,world,ownership);
        }

        private static Item clearedSource;
        private static void AfterClear(Item[] __0,int __2)
        {
            if(Main.cursorOverride!=10 || !ReferenceEquals(__0[__2],clearedSource) || !clearedSource.IsAir)return;
            interruptedSale=true;
            throw new InvalidOperationException("injected after actual item removal");
        }

        private static void CheckConfirmedSale(object context,object tools,object input,object items,object world,ItemOperationOwnership ownership)
        {
            var p=NativeToolExecutionChecks.Reset(context,tools,input,ItemID.CopperPickaxe,0,0);
            var patch=new Harmony("JueMingR.Tests.ClearedSale");
            var clear=AccessTools.Method(typeof(ItemSlot),"OverrideLeftClick",new[]{typeof(Item[]),typeof(int),typeof(int)});
            var port=(IItemOperationPort)Get(items,"Operations");
            ItemOperationState Sell()
            {
                Require(((IItemObservationSource)world).TryObserve(out var observation),"real pre-sale inventory");
                return port.Execute(new SellItemRequest(observation.Session,observation.ShopIdentity,observation.Slots[12])).State;
            }
            try
            {
                NativeProcessingFlowChecks.InitializeShop();
                Main.playerInventory=true;p.SetTalkNPC(0);Main.SetNPCShopIndex(1);
                for(int i=0;i<54;i++)p.inventory[i]=new Item(ItemID.StoneBlock);
                Item before=p.inventory[12]=new Item(ItemID.IronBar){stack=3};
                int Sold()=>Main.instance.shop[1].item.Take(39).Where(i=>i!=null && i.buyOnce && i.type==ItemID.IronBar).Sum(i=>i.stack);
                Require(Sell()==ItemOperationState.Rejected && !ReferenceEquals(p.inventory[12],before) &&
                    p.inventory[12].stack==3 && Sold()==0 && NativeReforgeChecks.Total(p)==0 && !ownership.SaleBlocked,
                    "native rollback rejection releases sale lease without credit or veto");
                p.inventory[52]=new Item();p.inventory[53]=new Item();
                clearedSource=p.inventory[12];interruptedSale=false;
                p.GetItemExpectedPrice(clearedSource,out long sell,out _);
                patch.Patch(clear,postfix:new HarmonyMethod(typeof(NativeInventoryStackingChecks),nameof(AfterClear)));
                var result=Sell();
                Require(result==ItemOperationState.Completed && interruptedSale && p.inventory[12].IsAir &&
                    NativeReforgeChecks.Total(p)==3*(sell/5) && Sold()==3 && !ownership.SaleBlocked,
                    $"after clear exception preserves exact verified credit and actual buyback result={result} fault={interruptedSale} air={p.inventory[12].IsAir} money={NativeReforgeChecks.Total(p)} sell={sell} stock={Sold()}");
                p.inventory[12]=new Item(ItemID.IronBar);
                Require(Sell()==ItemOperationState.Completed && Sold()==4 && NativeReforgeChecks.Total(p)==4*(sell/5),
                    "independent new goods still sell after completion");
            }
            finally
            {
                patch.Unpatch(clear,HarmonyPatchType.All,patch.Id);clearedSource=null;
                Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);
            }
            Console.WriteLine("PASS real refusal, exception after source removal, independent normal sale");
        }

        private static void InterruptPopup(LucyAxeMessage.MessageSource __0)
        {
            if(__0!=LucyAxeMessage.MessageSource.Storage)return;
            interruptedSale=true;
            throw new InvalidOperationException("isolated Lucy popup failure");
        }

        private static void CheckLucyTransfer(object context,object tools,object input,object items,ItemOperationOwnership ownership)
        {
            var p=NativeToolExecutionChecks.Reset(context,tools,input,ItemID.CopperPickaxe,0,0);
            var transfer=AccessTools.Field(typeof(ItemSlot),"OnItemTransferred");
            var enter=AccessTools.Field(typeof(Player.Hooks),"OnEnterWorld");
            var previous=(Delegate)transfer.GetValue(null);
            var oldEnter=enter.GetValue(null);
            var cooldowns=(int[])AccessTools.Field(typeof(LucyAxeMessage),"_messageCooldownsByType").GetValue(null);
            var oldCooldowns=(int[])cooldowns.Clone();
            var patch=new Harmony("JueMingR.Tests.LucyPopup");
            var popup=AccessTools.Method(typeof(LucyAxeMessage),"SpawnPopupText");
            try
            {
                if(previous==null || !previous.GetInvocationList().Any(h=>h.Method.DeclaringType==typeof(LucyAxeMessage)))
                    LucyAxeMessage.Initialize();
                LucyAxeMessage.PutMessageTypeOnCooldown(LucyAxeMessage.MessageSource.Storage,0);
                NativeProcessingFlowChecks.InitializeShop();
                Main.playerInventory=true;p.SetTalkNPC(0);Main.SetNPCShopIndex(1);
                var axe=p.inventory[12]=new Item(5095);
                p.GetItemExpectedPrice(axe,out long sell,out _);
                long before=NativeReforgeChecks.Total(p);
                interruptedSale=false;
                patch.Patch(popup,prefix:new HarmonyMethod(typeof(NativeInventoryStackingChecks),nameof(InterruptPopup)));
                Configure(items,ItemAutomationSettings.Default.WithTypes(ItemListKind.Sell,new[]{5095}).WithEnabled(ItemActionKind.Sell,true));
                Call(context,"UpdateRuntime");
                Require(interruptedSale && sell>0 && NativeReforgeChecks.Total(p)==before+Math.Max(1,sell/5) &&
                    Main.instance.shop[1].item.Any(i=>i.type==5095 && i.buyOnce) && ReferenceEquals(axe,p.inventory[12]) &&
                    axe.type==5095 && !ownership.SaleBlocked,"real Lucy subscription enters Create after credit, injected popup fault before removal");
                Console.WriteLine("PASS Lucy 5095 actual storage subscription, injected popup interruption, real sale and buyback");
            }
            finally
            {
                patch.Unpatch(popup,HarmonyPatchType.All,patch.Id);
                transfer.SetValue(null,previous);enter.SetValue(null,oldEnter);
                Array.Copy(oldCooldowns,cooldowns,cooldowns.Length);
                Configure(items,ItemAutomationSettings.Default);
                Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);
            }
        }

        // Keep the complete automatic sale, interruption, native split and
        // re-entry in one test. Special drop/equipment copies are out of scope.
        private static void CheckInterruptedSplit(object context, object tools, object input, object items, object world,
            ItemOperationOwnership ownership)
        {
            var p=NativeToolExecutionChecks.Reset(context,tools,input,ItemID.CopperPickaxe,0,0);
            const int type=ItemID.IronBar;
            int split=Main.stackSplit, fast=Main.superFastStack, mode=Main.cursorOverride;
            bool right=Main.mouseRight, release=Main.mouseRightRelease, left=Main.mouseLeft, leftRelease=Main.mouseLeftRelease;
            var patch=new Harmony("JueMingR.Tests.SaleRoutes");
            var transfer=AccessTools.Method(typeof(ItemSlot),"AnnounceTransfer");
            try
            {
                NativeProcessingFlowChecks.InitializeShop();
                p.SetTalkNPC(0); Main.playerInventory=true; Main.SetNPCShopIndex(1);
                Item original=p.inventory[12]=new Item(type){stack=3};
                int quantity=original.stack;
                p.GetItemExpectedPrice(original,out long sell,out _);
                Require(sell>0 && Main.shopSellbackHelper.GetAmount(original)==0,"normal sell price and no previous buy");
                long unit=Math.Max(1,sell/5);
                int Stock()=>Main.instance.shop[1].item.Take(39).Where(i=>i!=null && i.buyOnce && i.type==type).Sum(i=>i.stack);
                long before=NativeReforgeChecks.Total(p);
                var settings=ItemAutomationSettings.Default.WithTypes(ItemListKind.Sell,new[]{type}).WithEnabled(ItemActionKind.Sell,true);
                interruptedSale=false;
                patch.Patch(transfer,prefix:new HarmonyMethod(typeof(NativeInventoryStackingChecks),nameof(ThrowAfterCredit)));
                Configure(items,settings);
                try { Call(context,"UpdateRuntime"); }
                finally { patch.Unpatch(transfer,HarmonyPatchType.All,patch.Id); }
                long paid=NativeReforgeChecks.Total(p);
                Require(interruptedSale && paid==before+unit*quantity && ReferenceEquals(original,p.inventory[12]) &&
                    original.stack==quantity && Stock()==quantity && !ownership.SaleBlocked,
                    $"actual credit and shop before interruption delta={paid-before} expected={unit*quantity} stock={Stock()}");
                Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);
                Call(context,"UpdateRuntime");
                Main.playerInventory=true;Main.cursorOverride=0;Main.stackSplit=Main.superFastStack=0;
                Main.mouseItem=new Item();Main.mouseRight=Main.mouseRightRelease=true;
                ItemSlot.RightClick(p.inventory,0,12);
                Require(original.stack==2 && Main.mouseItem.stack==1 && Main.mouseItem.type==type,"manual split of paid source");
                Main.mouseRight=false;Main.mouseLeft=Main.mouseLeftRelease=true;
                p.inventory[13]=new Item(type);
                ItemSlot.LeftClick(p.inventory,0,13);
                var guard=Get(world,"Interrupted");
                Require(Main.mouseItem.IsAir && p.inventory[13].stack==2 && (bool)Call(guard,"Contains",p.inventory[13]) &&
                    (bool)Call(guard,"Contains",p.inventory[12]),"both the old remainder and mixed recipient are held");
                p.inventory[14]=new Item(type);
                Main.mouseLeft=false;
                for(int i=0;i<45;i++)NativeToolsChecks.Frame(context,input);
                p.SetTalkNPC(0);Main.playerInventory=true;Main.SetNPCShopIndex(1);
                p.GetItemExpectedPrice(p.inventory[14],out long reopened,out _);
                Require(reopened>0 && Main.shopSellbackHelper.GetAmount(p.inventory[14])==0,"independent quote on shop re-entry");
                for(int i=0;i<45;i++)NativeToolsChecks.Frame(context,input);
                long delta=NativeReforgeChecks.Total(p)-paid;
                Require(p.inventory[12].stack==2 && p.inventory[13].stack==2 && p.inventory[14].IsAir &&
                    delta==Math.Max(1,reopened/5) && Stock()==quantity+1,"only independent goods sell after reopening");
                Console.WriteLine("PASS actual interrupted sale split/merge credit="+(paid-before)+" independent="+delta);
            }
            finally
            {
                Main.mouseRight=right;Main.mouseRightRelease=release;Main.mouseItem=new Item();
                Main.mouseLeft=left;Main.mouseLeftRelease=leftRelease;
                Main.stackSplit=split;Main.superFastStack=fast;Main.cursorOverride=mode;
                Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);
                Configure(items,ItemAutomationSettings.Default);
            }
        }
    }
}
