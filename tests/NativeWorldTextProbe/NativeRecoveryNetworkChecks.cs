using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Recovery;
using JueMingR.Platform.Items;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeRecoveryNetworkChecks
    {
        private const BindingFlags Flags=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        private static readonly List<byte[]> packets=new List<byte[]>();
        internal static void Run(object context)
        {
            var patch=new Harmony("JueMingR.Tests.RecoveryPackets");var send=typeof(NetMessage).GetMethod("SendData",Flags);
            patch.Patch(send,postfix:new HarmonyMethod(typeof(NativeRecoveryNetworkChecks).GetMethod(nameof(Capture),Flags)));
            object host=Get(context,"Recovery"),input=Get(context,"Input");var ps=(RecoverySettings)Get(host,"Potions");var ss=(RecoverySettings)Get(host,"Services");var p=Main.LocalPlayer;
            try
            {
                // Native serialization runs; the enclosing fixture guards the
                // final SendPacket outlet. No connection or server is created.
                Netplay.Connection=new RemoteServer();Netplay.Connection.PendingTermination=true;NetMessage.buffer[256]=new MessageBuffer();Main.netMode=1;Main.clientPlayer=new Player();
                Call(context,"UpdateRuntime");NativeQuickItemChecks.Sample(input,new Microsoft.Xna.Framework.Input.Keys[0]);NativeQuickItemChecks.Sample(input,new Microsoft.Xna.Framework.Input.Keys[0]);
                foreach(var item in p.inventory)item.TurnToAir();p.inventory[3].SetDefaults(ItemID.HealingPotion);p.inventory[3].stack=2;p.statLifeMax2=500;p.statLife=300;p.potionDelay=0;
                NativeRecoveryChecks.Save(ps,new RecoveryOptions(1));packets.Clear();NativeRecoveryChecks.Frame(host,input,8500);Sync();
                Require(p.inventory[3].stack==1 && p.statLife==400 && packets.Any(b=>b[2]==5 && BitConverter.ToInt16(b,4)==3) && packets.Any(b=>b[2]==16),"ordinary client uses real native medication and inventory/life serialization");
                NativeRecoveryChecks.Save(ps,new RecoveryOptions());NativeRecoveryChecks.Save(ss,new RecoveryOptions(tax:true));Call(Get(context,"nativeNpcs"),"BeginTick");p.taxMoney=12345;p.SetTalkNPC(-1);Main.npcChatText="";long funds=NativeRecoveryServiceChecks.Total(p);packets.Clear();
                NativeRecoveryChecks.Frame(host,input,8600);var requests=packets.Where(b=>b[2]==21).ToArray();
                Require(p.taxMoney==0 && NativeRecoveryServiceChecks.Total(p)==funds && requests.Length>0 && requests.All(b=>BitConverter.ToInt16(b,3)==400),"client tax uses actual vanilla world-item request slot400 without wallet injection");
                int count=requests.Length;for(ulong t=8601;t<8700;t++)NativeRecoveryChecks.Frame(host,input,t);
                Require(packets.Count(b=>b[2]==21)==count,"no pickup/ACK cannot cause client tax replay");
                NativeRecoveryChecks.Save(ps,new RecoveryOptions(1));Main.ServerSideCharacter=true;p.statLife=300;p.potionDelay=0;p.taxMoney=100;
                NativeRecoveryChecks.Frame(host,input,8800);Require(p.statLife==300 && p.inventory[3].stack==1 && p.taxMoney==100,"SSC refuses local autonomous resource changes");
                Main.ServerSideCharacter=false;
                NativeRecoveryChecks.Save(ps,new RecoveryOptions());
                CheckNurseLocks(context,host,input,ss,p,patch);
                Console.WriteLine("PASS G07 client: real packets5/16 and tax21 slot400, no replay and SSC refusal; network outlet isolated, no real server acceptance.");
            }
            finally{Main.ServerSideCharacter=false;Main.netMode=0;foreach(var method in patch.GetPatchedMethods().ToArray())patch.Unpatch(method,HarmonyPatchType.All,patch.Id);NativeRecoveryChecks.Save(ps,new RecoveryOptions());NativeRecoveryChecks.Save(ss,new RecoveryOptions());p.taxMoney=0;Call(context,"UpdateRuntime");}
        }
        private static bool lockAfterQuote;
        private static void Quoted()
        {
            if(!lockAfterQuote || Main.LocalPlayer.talkNPC!=0)return;
            lockAfterQuote=false;
            Main.LocalPlayer.LockNetSlot(12);
        }

        private static void CheckNurseLocks(object context,object host,object input,RecoverySettings settings,Player p,Harmony patch)
        {
            var owner=(ItemOperationOwnership)Get(Get(host,"Items"),"Ownership");
            long session=owner.Session;
            var nurse=Get(host,"Nurse");
            foreach(var item in p.inventory)item.TurnToAir();
            for(int a=0;a<4;a++)foreach(var item in NativeCoinChecks.Bank(p,a).item)item.TurnToAir();
            Array.Clear(p.buffType,0,p.buffType.Length);Array.Clear(p.buffTime,0,p.buffTime.Length);
            p.statLife=400;p.statLifeMax2=500;p.discountAvailable=false;p.SetTalkNPC(-1);p.mouseInterface=false;p.tileInteractionHappened=false;
            Main.npc[0].position=p.position+new Microsoft.Xna.Framework.Vector2(30,0);
            Call(Get(context,"nativeNpcs"),"BeginTick");
            var wood=p.inventory[10]=new Item(ItemID.Wood){stack=7};
            var potion=p.inventory[11]=new Item(ItemID.HealingPotion){stack=3};
            p.inventory[50]=NativeCoinChecks.Coin(73,1);
            long funds=NativeRecoveryServiceChecks.Total(p);
            NativeRecoveryChecks.Save(settings,new RecoveryOptions(nurse:true));
            patch.Patch(typeof(Main).GetMethod("GetNurseHealCost",Flags),postfix:new HarmonyMethod(typeof(NativeRecoveryNetworkChecks),nameof(Quoted)));
            Require(owner.TryBeginStore(session,1UL<<10),"actual pending store lease");
            try
            {
                p.LockNetSlot(10);owner.FinishStore(session,new ItemOperationResult(ItemOperationState.Executing),true);
                NativeRecoveryChecks.Frame(host,input,9000);
                int price=(int)Get(nurse,"expectedCost");
                Require(price>0 && funds-NativeRecoveryServiceChecks.Total(p)==price && p.statLife==500 && p.talkNPC<0 &&
                    p.inventoryChestStack[10] && owner.IsProtected(10) && ReferenceEquals(wood,p.inventory[10]) && wood.stack==7 &&
                    ReferenceEquals(potion,p.inventory[11]) && potion.stack==3,"client nurse charges once with unrelated real wood lock");
                p.statLife=400;
                foreach(var item in p.inventory)if(item.IsACoin)item.TurnToAir();
                p.inventory[50]=NativeCoinChecks.Coin(73,1);
                long calls=(long)Get(nurse,"NativeCalls");
                void Blocked(ulong tick)
                {
                    NativeRecoveryChecks.Frame(host,input,tick);
                    Require((long)Get(nurse,"NativeCalls")==calls && p.talkNPC<0 && p.statLife==400 &&
                        NativeRecoveryServiceChecks.Total(p)==funds,"pending payment conflict blocks before chat "+tick);
                }
                p.LockNetSlot(50);Blocked(9001);p.inventoryChestStack[50]=false;
                p.LockNetSlot(12);Blocked(9002);Require(p.inventoryChestStack[12],"empty change slot lock survives check");p.inventoryChestStack[12]=false;
                p.bank4.item[1]=new Item(ItemID.StoneBlock);
                p.disableVoidBag=1;Blocked(9003);p.disableVoidBag=-1;
                Terraria.GameContent.FakeCursorItem.Add(wood);
                try{Blocked(9004);}finally{Terraria.GameContent.FakeCursorItem.Reset();}
                p.AddBuff(BuffID.Poisoned,600);
                // Publish the pre-treatment state with vanilla's own clone and serializer.
                Sync();
                Require(Main.clientPlayer.FindBuffIndex(BuffID.Poisoned)>=0 && Main.clientPlayer.inventory[50].type==ItemID.GoldCoin,
                    "client baseline contains poison and the original payment coin");
                packets.Clear();
                Main.ServerSideCharacter=true;
                try{Blocked(9005);}finally{Main.ServerSideCharacter=false;}
                lockAfterQuote=true;
                NativeRecoveryChecks.Frame(host,input,9006);
                Require(!lockAfterQuote && p.inventoryChestStack[12] && p.statLife==400 && p.talkNPC==0 &&
                    NativeRecoveryServiceChecks.Total(p)==funds && (int)Get(nurse,"payCalls")==0 &&
                    !owner.IsProtected(12) && !owner.IsProtected(50),"new change lock after dialog quote vetoes before debit");
                Require(p.FindBuffIndex(BuffID.Poisoned)>=0 && !packets.Any(b=>b[2]==35),
                    "neither SSC nor late veto may heal or emit a healing effect");
                p.inventoryChestStack[12]=false;p.SetTalkNPC(-1);Main.npcChatText="";
                NativeRecoveryChecks.Frame(host,input,9007);
                Require(p.statLife==500 && p.FindBuffIndex(BuffID.Poisoned)<0 && p.talkNPC<0 && p.inventoryChestStack[10] &&
                    funds-NativeRecoveryServiceChecks.Total(p)==(int)Get(nurse,"expectedCost"),"same nurse available after unlock and close");
                CheckTreatmentPackets(p);
                Console.WriteLine("PASS G07 client nurse wood lock, coins, change, void batch, pending action, SSC, late lock and recovery; serialized 5/16/35/50. Cost="+price);
            }
            finally
            {
                lockAfterQuote=false;p.inventoryChestStack[10]=p.inventoryChestStack[12]=p.inventoryChestStack[50]=false;p.disableVoidBag=-1;
                owner.FinishStore(session,new ItemOperationResult(ItemOperationState.NotApplicable));
            }
        }

        private static void CheckTreatmentPackets(Player p)
        {
            bool Sent(int id,Func<byte[],bool> payload)=>packets.Any(b=>b[2]==id && b[3]==p.whoAmI && payload(b));
            Require(packets.Count(b=>b[2]==35)==1 && Sent(35,b=>BitConverter.ToInt16(b,4)==100),
                "HealEffect serializes exactly the local patient's missing life");
            Sync();
            Require(Sent(5,b=>BitConverter.ToInt16(b,4)==50 && BitConverter.ToInt16(b,6)==p.inventory[50].stack &&
                BitConverter.ToInt16(b,9)==p.inventory[50].type) && Sent(50,b=>BitConverter.ToUInt16(b,4)==0),
                "the paid slot and now-empty buff list are serialized after the treatment");
            // TrySyncingMyPlayer throttles 16 for 60 sync calls. Do not reset
            // netLifeTime or mistake the immediate visual effect for life sync.
            for(int i=0;i<60 && !packets.Any(b=>b[2]==16);i++)Sync();
            Require(Sent(16,b=>BitConverter.ToInt16(b,4)==500),"native life sync eventually carries healed life");
        }
        private static void Sync(){typeof(Main).GetMethod("TrySyncingMyPlayer",Flags).Invoke(null,null);}
        private static void Capture(int __0)
        {if(Main.netMode!=1 || __0!=5 && __0!=16 && __0!=21 && __0!=35 && __0!=42 && __0!=50)return;byte[] bytes=NetMessage.buffer[256].writeBuffer;int n=BitConverter.ToUInt16(bytes,0);Require(n>=3 && n<=bytes.Length && bytes[2]==__0,"native serialized packet boundary");packets.Add(bytes.Take(n).ToArray());}
    }
}
