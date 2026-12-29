using System;
using System.Linq;
using HarmonyLib;
using JueMingR.Features.Items;
using JueMingR.Platform.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeInventoryStackingChecks
    {
        // CompanionSharedRosterCpu keeps the real handed-over stack. Switch
        // only the in-process transport for one additional catch. No runtime
        // reconnect, remote endpoint, live world or Steam peer participates.
        internal static void OwnerFishWire(object items, Player player, Action submit)
        {
            WithOwnerServer(player,()=>
            {
                var storage=Get(items,"Storage");
                var ownership=(ItemOperationOwnership)Get(items,"Ownership");
                submit();
                Require(packets.Select(frame=>frame[2]).SequenceEqual(new byte[]{5,85}) &&
                    player.inventoryChestStack[39] && !player.inventoryChestStack[38] && ownership.StoreBlocked,
                    "the mixed stack gets neither a client source frame nor a native lock");
                Slot(player,39);
                var result=Serve(player,packets.ToArray(),ItemID.Damselfish,3);
                var receiver=new MessageBuffer{whoAmI=256};
                var reply=result.Item3.Single(frame=>frame[2]==5);
                Require(BitConverter.ToInt16(reply,4)==PlayerItemSlotID.Inventory0+39 && result.Item2==0,
                    "isolated server stores just three and returns the independent slot");
                ReceiveFrame(receiver,reply);
                Call(storage,"Update");
                Require(!ownership.StoreBlocked && !player.inventoryChestStack[39] && player.inventory[39].IsAir &&
                    player.inventory[38].stack==20 && ownership.StoreResult.ConfirmedQuantity==3,
                    "native reply settles the one source without consuming the mixed stack");
                Console.WriteLine("PASS owner fishing client 5/85 -> isolated server +3 -> source 5, mixed 20 intact.");
            });
        }

        private static void WithOwnerServer(Player player,Action run)
        {
            var audit=new Harmony("JueMingR.Tests.ReturnedFish");
            var connection=Netplay.Connection;
            var buffer=NetMessage.buffer[256];
            var sections=Main.sectionManager;
            var chests=Main.chest;
            int mode=Main.netMode;
            var position=player.position;
            try
            {
                audit.Patch(typeof(NetMessage).GetMethod("SendData",Flags),
                    postfix:new HarmonyMethod(typeof(NativeInventoryStackingChecks),nameof(Capture)));
                Netplay.Connection=new RemoteServer{PendingTermination=true};
                NetMessage.buffer[256]=new MessageBuffer();
                Main.sectionManager=new WorldSections(1,1);
                Main.sectionManager.SetAllSectionsLoaded();
                Main.chest=new Chest[8000];
                Main.chest[0]=Chest.CreateOutOfArray(0,44,40,40);
                player.position=new Vector2(40*16,40*16);
                Main.netMode=1;
                packets.Clear();
                run();
            }
            finally
            {
                audit.UnpatchAll(audit.Id);
                packets.Clear();
                Main.netMode=mode;
                player.position=position;
                Main.sectionManager=sections;
                Main.chest=chests;
                NetMessage.buffer[256]=buffer;
                Netplay.Connection=connection;
            }
        }

        internal static void OwnerOrdinaryStorage(object items,Player player,Chest chest,Func<int> quest,Func<bool> giveBack)
        {
            const int type=ItemID.Damselfish;
            var storage=Get(items,"Storage");
            var feature=(ItemAutomationFeature)Get(items,"Feature");
            var ownership=(ItemOperationOwnership)Get(items,"Ownership");
            var world=Get(items,"World");
            var returned=Get(world,"ReturnedFish");
            bool Held(Item value)=>(bool)Call(returned,"Contains",value);
            var rules=ItemAutomationSettings.Default.WithEnabled(ItemActionKind.Stack,true);
            var previous=((JueMingR.Platform.Settings.PreferenceSnapshot<ItemAutomationSettings>)Get(items,"Preferences")).Value;
            void Apply(ItemAutomationSettings settings)
            {
                feature.Configure(settings);
                Call(storage,"ConfigureConsolidation",settings);
            }
            ulong tick=(ulong)Get(items,"Tick");
            try
            {
                Apply(rules);
                var donor=player.inventory[38];
                chest.item[0]=new Item(type);
                Require(Held(donor) && !Held(chest.item[0]),"start from the real handoff and an independent chest stack");
                CheckOwnerTransferWork(world,storage,donor,Held);
                Pickup(player,type,1);
                feature.Update(tick);
                Require(player.inventory[38].IsAir && chest.item[0].stack==22 && ownership.StoreResult.ConfirmedQuantity==21,
                    "real ordinary pickup can deposit the entire mixed source");
                int previousChest=player.chest;
                try
                {
                    player.chest=0;
                    Main.mouseLeft=Main.mouseLeftRelease=true;
                    Terraria.UI.ItemSlot.LeftClick(chest.item,3,0);
                    Main.mouseLeft=Main.mouseLeftRelease=true;
                    Terraria.UI.ItemSlot.LeftClick(player.inventory,0,38);
                }
                finally { player.chest=previousChest; Main.mouseLeft=false; }
                Require(chest.item[0].IsAir && player.inventory[38].stack==22 && Main.mouseItem.IsAir,
                    "real native clicks withdraw the entire 22-fish chest stack");
                Require(Held(player.inventory[38]),
                    "the native hand withdrawal of the merged chest stack retains disputed fish");
                donor.SetDefaults(type);
                player.inventory[39]=donor;
                chest.item[0]=new Item(type);
                Require(quest()==1 && player.inventory[38].stack==22 && player.inventory[39].IsAir && chest.item[0].stack==2,
                    "next quest scan stores only the independent refill of the exhausted original");

                WithOwnerServer(player,()=>
                {
                    void RoundTrip(int capacity,bool replace,bool consolidation)
                    {
                        // A new pickup is required for each ordinary invitation.
                        // Advance beyond the real zero-capacity backoff.
                        Set(storage,"Tick",(ulong)Get(storage,"Tick")+121UL);
                        Call(storage,"Update");
                        Pickup(player,type,1);
                        var source=player.inventory[38];
                        int before=source.stack;
                        packets.Clear();
                        feature.Update(++tick);
                        Require(packets.Select(b=>b[2]).SequenceEqual(new byte[]{5,85}) &&
                            player.inventoryChestStack[38] && ownership.StoreBlocked,"ordinary stack sends its own real source");
                        Slot(player,38);
                        var authority=Serve(player,packets.ToArray(),type,capacity);
                        if(replace)player.inventory[38]=source.Clone();
                        if(consolidation)
                        {
                            Pickup(player,type,1);
                            var fragment=player.inventory.Single(item=>item.type==type && item.stack==1);
                            // Model a separate existing veto on just the donor.
                            Call(returned,"Hold",fragment);
                        }
                        var reply=authority.Item3.Single(frame=>frame[2]==5);
                        ReceiveFrame(new MessageBuffer{whoAmI=256},reply);
                        var received=player.inventory[38];
                        Require(!ReferenceEquals(source,received) && received.stack==before-capacity &&
                            !player.inventoryChestStack[38] && Held(received)==(!replace && !consolidation),
                            "only the exact locked object follows its applied remainder, capacity="+capacity+" replaced="+replace);
                        Call(storage,"Update");
                        Require(!ownership.StoreBlocked && ownership.StoreResult.ConfirmedQuantity==capacity &&
                            received.stack==before-capacity+(consolidation?1:0) && Held(received)==!replace,
                            "local consolidation hands off evidence before retiring the fragment");
                        if(!replace)Require(quest()==0,"the next quest scan issues no request for the returned remainder");
                    }
                    RoundTrip(0,false,false);
                    RoundTrip(3,false,false);
                    RoundTrip(1,true,false);
                    RoundTrip(1,false,true);
                });
                Require(giveBack(),"manual return after ordinary storage preserves companion exclusion");
                Console.WriteLine("PASS ordinary pickup, manual withdrawal, zero and partial server returns, replacement and consolidation.");
            }
            finally { Apply(previous); }
        }

        private static void CheckOwnerTransferWork(object world,object storage,Item held,Func<Item,bool> marked)
        {
            var type=world.GetType().Assembly.GetType("JueMingR.TerrariaHost.Items.ItemRetryWrites",true);
            var move=(Action<Item,Item>)Delegate.CreateDelegate(typeof(Action<Item,Item>),type.GetMethod("QuickStackMoved",Flags));
            var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Flags);
            var allocated=method==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
            var target=held.Clone();
            var batch=Enumerable.Range(0,54).Select(i=>held.Clone()).ToArray();
            var source=batch[batch.Length-1];
            Require(!(bool)Get(world,"AutomaticOperation") && GetOptional(storage,"activeSources")==null,"no other operation in progress");
            try
            {
                // Same callback and objects, first outside a stack lease,
                // then at the last legal source of a maximal admitted group.
                Set(world,"AutomaticOperation",true);
                foreach(bool active in new[]{false,true})
                {
                    if(active)Set(storage,"activeSources",batch);
                    for(int i=0;i<16;i++)move(source,target);
                    long before=allocated?.Invoke()??0;
                    for(int i=0;i<2048;i++)move(source,target);
                    long delta=(allocated?.Invoke()??0)-before;
                    move(held,target);
                    Require(!marked(target) && delta==0,"no snapshots or unrelated transfers during automatic writes");
                    Console.WriteLine("PASS quick-stack writer calls=2048 active="+active+" allocated="+(allocated==null?"NA":delta.ToString()));
                }
                batch[batch.Length-1]=held;
                move(held,target);
                Require(marked(target),"the writer does follow a disputed member of its own batch");
            }
            finally { Set(storage,"activeSources",null); Set(world,"AutomaticOperation",false); }
        }
    }
}
