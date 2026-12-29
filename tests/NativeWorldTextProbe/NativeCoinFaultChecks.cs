using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.CoinDeposit;
using Terraria;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeCoinChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCoinFaultChecks
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static int fault;
        internal static void Run(object context, object host)
        { Run(context, host, true); }
        internal static void RunTransactionFaults(object context, object host)
        { Run(context, host, false); }
        private static void Run(object context, object host, bool worldRecovery)
        {
            var p = Main.LocalPlayer; var intent = (CoinIntent)Get(host, "Intent"); var transfer = Get(host, "Transfer");
            NativeCoinMatrix.Reset(p, host);
            Main.tile[40, 40].type = 29; p.inventory[50] = Coin(73, 1); p.bank.item[0] = Coin(71, 1);
            // A real shared member alias must be rejected before entering the
            // native function, not discovered after it can duplicate or clear it.
            Item other = p.bank2.item[0]; p.bank2.item[0] = p.inventory[50];
            long calls = (long)Get(transfer, "NativeCalls"); NativeCoinMatrix.Tick(host, 0, 130);
            Require((long)Get(transfer, "NativeCalls") == calls && !intent.Faulted, "alias refused before native write without inventing a transaction fault");
            p.bank2.item[0] = other; NativeCoinMatrix.Tick(host, 130, 250);
            Require(Total(p.inventory, 58) == 0, "safe prewrite refusal recovers on actual corrected identity");

            var audit = new Harmony("JueMingR.Tests.CoinNativeFaults");
            MethodInfo native = typeof(ChestUI).GetMethod("MoveCoins", Flags, null, new[] { typeof(Item[]), typeof(Item[]), typeof(int) }, null);
            audit.Patch(native, postfix: new HarmonyMethod(typeof(NativeCoinFaultChecks).GetMethod(nameof(AfterNative), Flags)));
            try
            {
                NativeCoinMatrix.Reset(p, host); Main.tile[40, 40].type = 29; p.inventory[50] = Coin(73, 1); p.bank.item[0] = Coin(71, 1);
                long sum = Total(p.inventory, 58) + Total(p.bank.item, 40); fault = 1;
                NativeCoinMatrix.Tick(host, 0, 130);
                Require(intent.Faulted && Get(transfer, "Outcome").ToString() == "Unconfirmed", "exception after real native write retains unknown boundary");
                Require(Total(p.inventory, 58) + Total(p.bank.item, 40) == sum && Total(p.inventory, 58) == 0, "catch never refills pre-transfer wallet or duplicates deposited money");
                NativeFaultReportChecks.Drain(Get(Get(host,"Items"),"BusinessReport"));
                Require(System.IO.Directory.GetFiles(System.IO.Path.Combine((string)Get(context,"gameDirectory"),"JueMingRData","diagnostics","faults"))
                    .Select(System.IO.File.ReadAllText).Any(s=>s.Contains("owner=coins") && s.Contains("phase=move") &&
                        s.Contains("outcome=unconfirmed") && s.Contains("first=NativeWorldTextProbe.NativeCoinFaultChecks+AfterMoveFailure ") && s.Contains(".MoveCoins")), "preserve actual native coin fault and disposition");
                calls = (long)Get(transfer, "NativeCalls");
                var settings = (CoinSettings)Get(host, "Settings");
                Require(settings.Set(false), "faulted preference can turn off"); NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !settings.Busy; });
                object shell=Get(context,"Shell"),state=Get(shell,"State"),page=Get(shell,"items"),renderer=Get(shell,"renderer");
                Set(state,"Ready",true);Call(state,"Navigate",0);Call(state,"RestoreVisible");Call(renderer,"RefreshResources");
                Call(renderer,"Prepare",state,960f,760f,1f);Call(page,"PrepareLayout",Microsoft.Xna.Framework.Matrix.Identity,new Microsoft.Xna.Framework.Vector2(960,760));
                var alerts=new System.Collections.Generic.List<string>();Call(host,"TakeFeedback",(Action<string>)alerts.Add);
                Require(alerts.Any(message=>message.Contains("结果未确认")) && ((string)Get(host,"NameHint")).Contains("结果未确认"),
                    "real unknown transaction alerts and stays readable after turning the feature off");
                int alertCount=alerts.Count;for(int i=0;i<20;i++)Call(host,"TakeFeedback",(Action<string>)alerts.Add);
                Require(alerts.Count==alertCount,"same unknown transaction does not repeat its alert");
                Call(state,"Close");
                Require(settings.Set(true), "faulted preference can turn on without settlement"); NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !settings.Busy; });
                NativeCoinMatrix.Tick(host, 130, 280);
                var ownership = (JueMingR.Platform.Items.ItemOperationOwnership)Get(Get(host, "Items"), "Ownership");
                Require(!intent.Faulted && (long)Get(transfer,"NativeCalls")==calls && !ownership.AnyProtected && !ownership.SaleBlocked,
                    "off/on with no new money never replays a transfer and does not freeze sales");
                // A zero-return pass still has the entire wallet intact. An
                // exception forbids automatic fallback through a second bank.
                NativeCoinMatrix.Reset(p,host); Main.tile[40,40].type=29;
                p.inventory[50]=Coin(72,5); var interrupted=p.inventory[50];fault=1;
                NativeCoinMatrix.Tick(host,0,300);
                Require(intent.Faulted && (long)Get(transfer,"NativeCalls")==calls+1 && ReferenceEquals(p.inventory[50],interrupted) &&
                    interrupted.stack==5 && !ownership.SaleBlocked && !ownership.AnyProtected,
                    "unchanged movable money cannot replay after a zero-pass fault");
                calls++;
                p.inventory[50]=Coin(72,5);Main.tile[40,40].type=97;p.bank2.item[0]=Coin(71,1);
                NativeCoinMatrix.Tick(host,300,600);
                Require(!intent.Faulted && (long)Get(transfer,"NativeCalls")==calls+1 && p.inventory[50].IsAir &&
                    Total(p.bank2.item,40)==501 && interrupted.stack==5, "replacement coins deposit once in an independent account without restoring previous money");
                calls++;
                // Reproduce both ways an unresolved source used to bypass
                // revalidation: changing denomination and a temporary favorite.
                NativeCoinMatrix.Reset(p,host); Main.tile[40,40].type=29;
                p.inventory[50]=Coin(72,99);fault=1;
                NativeCoinMatrix.Tick(host,0,200);
                Require(intent.Faulted && (long)Get(transfer,"NativeCalls")==++calls,"99 silver retained after empty-bank fault");
                p.GetItem(Coin(72,1),new GetItemSettings(NoText:true,NoSound:true));
                Require(p.inventory[50].type==73 && p.inventory[50].stack==1,"native pickup carries silver into gold");
                NativeCoinMatrix.Tick(host,200,400);
                Require((long)Get(transfer,"NativeCalls")==calls && Total(p.inventory,58)==10000 &&
                    Total(p.bank.item,40)==0,"the real carry cannot reauthorize moving unresolved silver");
                p.inventory[50].favorited=true;p.inventory[51]=Coin(71,1);Main.tile[40,40].type=0;
                Call(Get(host,"Range"),"Clear");
                NativeCoinMatrix.Tick(host,400,520);
                Require(!intent.Faulted && Total(p.inventory,58)==10001,"independent copper can start an independent intent");
                p.inventory[51].TurnToAir();p.inventory[50].favorited=false;Main.tile[40,40].type=29;
                NativeCoinMatrix.Tick(host,520,820);
                Require((long)Get(transfer,"NativeCalls")==calls && Total(p.inventory,58)==10000 &&
                    Total(p.bank.item,40)==0,"restoring the old source after the warning cleared cannot deposit it");
                p.inventory[50].favorited=true;p.inventory[51]=Coin(73,1);p.bank.item[0]=Coin(71,1);
                NativeCoinMatrix.Tick(host,820,1120);
                Require((long)Get(transfer,"NativeCalls")==++calls && Total(p.bank.item,40)==10001 &&
                    p.inventory[50].favorited && p.inventory[50].stack==1 && p.inventory[51].IsAir,
                    "an independent equal coin deposits exactly once while the old coin stays favorited");
                NativeCoinMatrix.Reset(p,host);Main.tile[40,40].type=29;
                var silver=p.inventory[53]=Coin(72,99);
                p.inventory[52]=Coin(73,1);
                fault=1;NativeCoinMatrix.Tick(host,0,180);
                Require(intent.Faulted && (long)Get(transfer,"NativeCalls")==++calls,"interrupted carry source");
                NativeProcessingFlowChecks.InitializeShop();
                Main.playerInventory=true;p.SetTalkNPC(0);Main.SetNPCShopIndex(1);p.currentShoppingSettings.PriceAdjustment=1f;
                p.inventory[12]=new Item(84);
                Main.cursorOverride=10;
                typeof(ItemSlot).GetMethod("OverrideLeftClick",Flags).Invoke(null,new object[]{p.inventory,0,12});
                Main.cursorOverride=0;Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);Main.playerInventory=false;
                Require(p.inventory[12].IsAir && ReferenceEquals(silver,p.inventory[53]) && silver.stack==39 &&
                    silver.type==72 && p.inventory[52].type==73 && p.inventory[52].stack==2,"actual carry retires 100 and refills 39 silver");
                p.inventory[52].favorited=true;
                NativeCoinMatrix.Tick(host,180,480);
                Require(silver.stack==39 && Total(p.bank.item,40)==3900 && p.inventory[53].IsAir &&
                    (long)Get(transfer,"NativeCalls")==++calls,"39 independent new silver can deposit once");
                p.inventory[52].favorited=false;
                NativeCoinMatrix.Tick(host,480,720);
                Require(Total(p.inventory,58)==20000 && Total(p.bank.item,40)==3900 &&
                    (long)Get(transfer,"NativeCalls")==calls,"both original gold remain in the wallet");
                // A special death drop is no longer a tracked transfer. The
                // original converted wallet must still be held across ticks.
                NativeCoinMatrix.Tick(host,720,980);
                Require((long)Get(transfer,"NativeCalls")==calls && Total(p.inventory,58)==20000 &&
                    (bool)Call(Get(transfer,"interrupted"),"Contains",p.inventory[52]),"carried gold remains protected");
                NativeCoinMatrix.Reset(p,host);Main.tile[40,40].type=29;
                for(int i=0;i<52;i++)p.inventory[i]=new Item(Terraria.ID.ItemID.StoneBlock);
                silver=p.inventory[53]=Coin(72,99);p.inventory[52]=Coin(73,1);
                fault=1;NativeCoinMatrix.Tick(host,0,180);
                Require(intent.Faulted && (long)Get(transfer,"NativeCalls")==++calls,"real unresolved source before rollback");
                p.currentShoppingSettings.PriceAdjustment=1.5f;
                Require(!p.SellItem(new Item(84)) && p.inventory[53].stack==99 && p.inventory[52].stack==1 &&
                    !ReferenceEquals(silver,p.inventory[53]) && (bool)Call(Get(transfer,"interrupted"),"Contains",p.inventory[53]),
                    "copper cannot fit after carry, original protected silver is restored from backup");
                p.currentShoppingSettings.PriceAdjustment=1f;
                NativeCoinMatrix.Tick(host,180,480);
                Require((long)Get(transfer,"NativeCalls")==calls && Total(p.inventory,58)==19900,"rollback cannot reauthorize old coins");
                foreach(bool change in new[]{true,false})
                {
                    NativeCoinMatrix.Reset(p,host); Main.tile[40,40].type=29;
                    p.inventory[change?50:53]=change?Coin(73,1):Coin(72,3);
                    var original=p.inventory[change?50:53];
                    fault=1;
                    NativeCoinMatrix.Tick(host,0,180);
                    Require(intent.Faulted && (long)Get(transfer,"NativeCalls")==++calls,"empty bank left payment source unresolved");
                    NativeProcessingFlowChecks.InitializeShop();
                    Main.playerInventory=true;p.SetTalkNPC(0);Main.SetNPCShopIndex(1);
                    p.discountAvailable=false;p.currentShoppingSettings.PriceAdjustment=1f;
                    var shop=Main.instance.shop[1];
                    var potion=shop.item[0]=new Item(Terraria.ID.ItemID.LesserHealingPotion){isAShopItem=true};
                    p.GetItemExpectedPrice(potion,out _,out long price);
                    Require(price==300,"native standard merchant price "+price);
                    Main.cursorOverride=0;Main.mouseRight=true;Main.stackSplit=Main.superFastStack=0;
                    ItemSlot.RightClick(shop.item,15,0);
                    Main.mouseRight=false;Main.mouseLeft=Main.mouseLeftRelease=true;
                    ItemSlot.LeftClick(p.inventory,0,15);
                    Main.mouseLeft=false;
                    Require(Main.mouseItem.IsAir && p.inventory[15].type==potion.type && p.inventory[15].stack==1 &&
                        Total(p.inventory,58)==(change?9700:0),"actual shop purchase and manual placement consume exactly 300");
                    if(change)
                        Require(p.inventory[53].type==72 && p.inventory[53].stack==97 && !ReferenceEquals(p.inventory[53],original),
                            "change comes from the single old gold");
                    else
                    {
                        p.inventory[12]=new Item(84);
                        p.GetItemExpectedPrice(p.inventory[12],out long sell,out _);
                        Main.cursorOverride=10;
                        typeof(ItemSlot).GetMethod("OverrideLeftClick",Flags).Invoke(null,new object[]{p.inventory,0,12});
                        Main.cursorOverride=0;
                        Require(sell/5==4000 && p.inventory[12].IsAir && ReferenceEquals(p.inventory[53],original) &&
                            original.type==72 && original.stack==40,"native proceeds reuse the actual exhausted silver object");
                    }
                    Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);Main.playerInventory=false;
                    for(int account=0;account<4;account++)Require(Total(Bank(p,account).item,40)==0,"no hidden payment source");
                    Require(Main.mouseItem.IsAir && p.inventory[58].IsAir,"no payment in transit");
                    NativeCoinMatrix.Tick(host,180,480);
                    Require(Total(p.inventory,58)==(change?9700:0) && Total(p.bank.item,40)==(change?0:4000) &&
                        (long)Get(transfer,"NativeCalls")==calls+(change?0:1),
                        "only actual change inherits a disputed payment, change="+change+" wallet="+Total(p.inventory,58));
                    if(!change)calls++;
                }
                if (!worldRecovery) return;
                var world = Main.ActiveWorldFileData;
                try { Main.ActiveWorldFileData = null; Call(context, "UpdateRuntime"); }
                finally { Main.ActiveWorldFileData = world; }
                Call(context, "UpdateRuntime");
                Require(!intent.Faulted && !ownership.AnyProtected && !ownership.SaleBlocked &&
                    (long)Get(transfer, "NativeCalls") == calls, "identity recovery cannot revive an ended writer or a prior request");
                Main.gamePaused = true;
                try
                {
                    Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(System.IO.Path.Combine(Terraria.Program.SavePath, "coin-new-world.wld"), false);
                    Call(context, "UpdateRuntime");
                    Require(!intent.Faulted && ownership.ProtectedSlots == 0 &&
                        (long)Get(transfer, "NativeCalls") == calls, "positively new world retires old conflict facts without a replay");
                }
                finally { Main.ActiveWorldFileData = world; Call(context, "UpdateRuntime"); Main.gamePaused = false; }
            }
            finally { fault = 0; audit.Unpatch(native, HarmonyPatchType.All, audit.Id); }
            Console.WriteLine("PASS: true native alias admission and post-write exception; no rollback, replay or false success.");
        }
        private sealed class AfterMoveFailure : InvalidOperationException { }
        private static void AfterNative() { if (fault == 1) { fault = 0; throw new AfterMoveFailure(); } }
    }
}
