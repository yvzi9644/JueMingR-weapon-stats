using System;
using System.Collections.Generic;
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
        // InterruptedSale proves the actual mid-sale credit and marker. Here
        // seed only that outcome, then exercise each native writer and the
        // real sale port separately so all failing edges are visible.
        private static void RetryTransfers(object context,object tools,object input,object items,object world)
        {
            var failures=new List<Exception>();
            var port=(IItemOperationPort)Get(items,"Operations");
            var guard=Get(world,"Interrupted");
            var connection=Netplay.Connection;
            var buffer=NetMessage.buffer[256];
            var sections=Main.sectionManager;
            var cursor=Main.mouseItem;
            var previous=Main.chest[0];
            Item Bar(int count=1)=>new Item(ItemID.IronBar){stack=count};
            bool Held(Item item)=>(bool)Call(guard,"Contains",item);
            foreach(string route in new[]{"nearby","consolidate","mouse","mouse-partial","craft","quick-craft",
                "manual-zero","manual-partial","manual-replaced","manual-socket","manual-void","manual-gone","manual-gone-partial","manual-gone-full","paired","ammo","trash","reforge",
                "left-slot","left-slot-partial","left-cursor","left-cursor-partial"})
            {
                try
                {
                    Main.netMode=0;
                    Call(context,"UpdateRuntime");
                    var p=NativeToolExecutionChecks.Reset(context,tools,input,ItemID.CopperPickaxe,0,0);
                    Main.mouseItem=new Item();
                    Main.playerInventory=false;
                    bool client=route.StartsWith("manual-",StringComparison.Ordinal);
                    if(client)
                    {
                        Netplay.Connection=new RemoteServer{PendingTermination=true};
                        NetMessage.buffer[256]=new MessageBuffer();
                        Main.sectionManager=new WorldSections(1,1);
                        Main.sectionManager.SetAllSectionsLoaded();
                        Main.netMode=1;
                        Call(context,"UpdateRuntime");
                    }
                    bool bag=route=="manual-void";
                    var original=route=="ammo"?new Item(ItemID.WoodenArrow):
                        Bar(client || route=="mouse-partial" || route.StartsWith("left-",StringComparison.Ordinal)?3:1);
                    if(route=="reforge")
                    {
                        // Let the fixed game's actual item catalogue decide
                        // whether a legal split can reach this branch.
                        var sample=ContentSamples.ItemsByType.Values.FirstOrDefault(i=>i.type>0 && i.maxStack>1 && i.CanHavePrefixes());
                        Require(sample!=null,"native catalogue contains a legal reforge split");
                        original=new Item(sample.type){stack=2};
                        Require(original.CanHavePrefixes() && original.maxStack>1,"native reforge item supports stacking and prefixes");
                        Console.WriteLine("Native reforge split type="+original.type);
                    }
                    int max=original.maxStack;
                    int receiver=10;
                    int independent=-1;
                    int heldRemainder=-1;
                    int expected=max;
                    if(route=="nearby")RetryCost(world,guard,p);
                    Call(guard,"Hold",original);
                    if(client)
                    {
                        p.IsVoidVaultEnabled=false;
                        if(bag)
                        {
                            p.inventory[1]=new Item(ItemID.VoidLens);
                            for(int i=0;i<p.bank4.item.Length;i++)p.bank4.item[i]=new Item();
                            p.bank4.item[0]=original;
                            p.bank4.item[1]=Bar();
                        }
                        else p.inventory[10]=original;
                        packets.Clear();
                        QuickStacking.QuickStackToNearbyChests(p);
                        Require((bag?p.disableVoidBag==1:p.inventoryChestStack[10]) && packets.Count(f=>f[2]==85)==1,"native manual request owns the real lock");
                        int accepted=route=="manual-partial" || route=="manual-gone-partial"?1:route=="manual-gone-full"?3:0;
                        var result=Serve(p,packets.ToArray(),ItemID.IronBar,accepted);
                        if(route=="manual-replaced")p.inventory[10]=original.Clone();
                        if(route=="manual-socket")Netplay.Connection=new RemoteServer{PendingTermination=true};
                        if(route.StartsWith("manual-gone",StringComparison.Ordinal))
                        {
                            Require(GetOptional(Get(items,"Storage"),"manual")!=null,"manual source is actually awaiting its native reply");
                            var prior=Main.ActiveWorldFileData;
                            Main.ActiveWorldFileData=null;
                            long generation=((IItemObservationSource)world).SessionGeneration;
                            try{Call(context,"UpdateRuntime");}
                            finally{Main.ActiveWorldFileData=prior;Call(context,"UpdateRuntime");}
                            Require(((IItemObservationSource)world).SessionGeneration>generation,"missing world retired the old command");
                        }
                        var reply=new MessageBuffer{whoAmI=256};
                        foreach(var frame in result.Item3.Where(f=>f[2]==5))ReceiveFrame(reply,frame);
                        if(bag)
                        {
                            Require(p.disableVoidBag<0 && !ReferenceEquals(original,p.bank4.item[0]) && p.bank4.item[0].stack==3 &&
                                p.bank4.item[1].stack==1 && !Held(p.bank4.item[1]),"two native void slots share one lock without sharing provenance");
                            var stored=p.bank4.item[0];
                            p.bank4.item[0]=p.GetItem(stored,new GetItemSettings(NoText:true,NoSound:true));
                            receiver=Array.IndexOf(p.inventory,stored);
                            Require(receiver>=0 && p.bank4.item[0].IsAir && stored.stack==3,"native withdrawal from returned void slot");
                        }
                        else Require(!p.inventoryChestStack[10] && !ReferenceEquals(p.inventory[10],original) &&
                            p.inventory[10].stack+accepted==3 && result.Item1==accepted,"manual source5 reads back real remaining stock");
                        if(route=="manual-replaced" || route=="manual-socket" || route=="manual-gone-full")
                        {
                            Require(!Held(p.inventory[10]),"same slot/value across ownership replacement cannot acquire an old manual receipt");
                            Console.WriteLine("PASS interrupted native route "+route);
                            continue;
                        }
                        if(route.StartsWith("manual-gone",StringComparison.Ordinal))
                        {
                            independent=12;p.inventory[independent]=Bar();expected=3-accepted;
                        }
                    }
                    else if(route.StartsWith("left-",StringComparison.Ordinal))
                    {
                        bool partial=route.EndsWith("-partial",StringComparison.Ordinal);
                        bool oldSlot=route.StartsWith("left-slot",StringComparison.Ordinal);
                        var fresh=Bar(partial?max-1:1);
                        Main.mouseItem=oldSlot?fresh:original;
                        p.inventory[10]=oldSlot?original:fresh;
                        independent=12;p.inventory[independent]=Bar();
                        int mode=Main.cursorOverride;bool down=Main.mouseLeft,release=Main.mouseLeftRelease;
                        try
                        {
                            Main.cursorOverride=0;Main.mouseLeft=Main.mouseLeftRelease=true;
                            ItemSlot.LeftClick(p.inventory,0,10);
                            expected=partial?max:4;
                            Require(ReferenceEquals(p.inventory[10],oldSlot?fresh:original) && p.inventory[10].stack==expected &&
                                (partial?ReferenceEquals(Main.mouseItem,oldSlot?original:fresh) && Main.mouseItem.stack==2:Main.mouseItem.IsAir),
                                "native left click swaps references before merging");
                            if(partial)
                            {
                                Main.mouseLeft=Main.mouseLeftRelease=true;
                                ItemSlot.LeftClick(p.inventory,0,11);
                                Require(Main.mouseItem.IsAir && p.inventory[11].stack==2 && Held(p.inventory[11])==oldSlot,
                                    "native remainder retains only its own provenance");
                                if(oldSlot)heldRemainder=11;else independent=11;
                            }
                            Require(!Held(p.inventory[12]),"a separate third pile stays independent");
                        }
                        finally{Main.cursorOverride=mode;Main.mouseLeft=down;Main.mouseLeftRelease=release;}
                    }
                    else if(route=="nearby" || route=="consolidate")
                    {
                        for(int i=0;i<p.bank.item.Length;i++)p.bank.item[i]=new Item();
                        p.bank.item[0]=Bar(route=="nearby"?1:max);
                        if(route=="consolidate")p.inventory[10]=Bar();
                        p.inventory[11]=original;
                        for(int x=0;x<2;x++)
                        {
                            var tile=Main.tile[36+x,40];
                            tile.active(true);tile.type=TileID.PiggyBank;
                            tile.frameX=(short)(x*18);tile.frameY=0;
                        }
                        QuickStacking.QuickStackToNearbyInventories(p);
                        int index=route=="nearby"?0:1;
                        Require(p.inventory[10].IsAir && p.inventory[11].IsAir &&
                            p.bank.item[index].type==ItemID.IronBar && p.bank.item[index].stack==2,"actual private bank transfer");
                        var stored=p.bank.item[index];
                        p.bank.item[index]=p.GetItem(stored,new GetItemSettings(NoText:true,NoSound:true));
                        receiver=Array.IndexOf(p.inventory,stored);
                        Require(receiver>=0 && p.bank.item[index].IsAir && stored.stack==2,"actual native withdrawal");
                    }
                    else if(route=="trash" || route=="reforge")
                    {
                        bool reforge=route=="reforge";
                        var trash=p.trashItem;var prior=Main.reforgeItem;bool open=Main.InReforgeMenu;
                        int mode=Main.cursorOverride;bool down=Main.mouseLeft,release=Main.mouseLeftRelease;
                        try
                        {
                            p.trashItem=new Item();Main.reforgeItem=new Item();
                            Main.InReforgeMenu=reforge;
                            p.inventory[10]=original;
                            Main.mouseLeft=Main.mouseLeftRelease=true;
                            Main.cursorOverride=reforge?9:6;
                            ItemSlot.LeftClick(p.inventory,0,10);
                            Item moved=reforge?Main.reforgeItem:p.trashItem;
                            Require(moved.stack==1 && !ReferenceEquals(original,moved) &&
                                (reforge?original.stack==1 && Held(original):p.inventory[10].IsAir),
                                "real native shortcut commits one unit to "+route);
                            Main.mouseLeft=Main.mouseLeftRelease=true;Main.cursorOverride=7;
                            if(reforge)ItemSlot.Handle(ref Main.reforgeItem,5);
                            else ItemSlot.Handle(ref p.trashItem,6);
                            receiver=reforge?10:Array.IndexOf(p.inventory,moved);
                            Require(receiver>=0 && p.inventory[receiver].stack==(reforge?2:1) &&
                                (reforge?Main.reforgeItem:p.trashItem).IsAir,"native shortcut returns to pack from "+route);
                            Require(Held(moved),"committed copy preserves old ownership in "+route);
                        }
                        finally
                        {
                            Main.cursorOverride=mode;Main.mouseLeft=down;Main.mouseLeftRelease=release;
                            Main.InReforgeMenu=open;Main.reforgeItem=prior;p.trashItem=trash;
                        }
                    }
                    else if(route=="ammo")
                    {
                        p.inventory[10]=original;
                        p.inventory[11]=new Item(ItemID.WoodenArrow);
                        for(int i=54;i<56;i++)p.inventory[i]=new Item(ItemID.WoodenArrow){stack=max-1};
                        ItemSorting.FillAmmoFromInventory();
                        Require(p.inventory[10].IsAir && p.inventory[11].IsAir && p.inventory[54].stack==max && p.inventory[55].stack==max &&
                            Held(p.inventory[54]) && !Held(p.inventory[55]),"two ammo slots refill from two separate sources");
                        Console.WriteLine("PASS interrupted native route "+route);
                        continue;
                    }
                    else if(route=="paired")
                    {
                        p.chest=0;
                        var chest=Main.chest[0]=Chest.CreateOutOfArray(0,44,40,40);
                        for(int i=0;i<chest.item.Length;i++)chest.item[i]=new Item();
                        chest.item[0]=Bar(max-1);chest.item[1]=Bar(max-1);
                        p.inventory[10]=original;p.inventory[11]=Bar();
                        ChestUI.QuickStack();
                        Require(chest.item[0].stack==max && chest.item[1].stack==max &&
                            p.inventory[10].IsAir && p.inventory[11].IsAir,"native quick stack fills two targets");
                        var first=chest.item[0];var second=chest.item[1];
                        ChestUI.LootAll();
                        receiver=Array.IndexOf(p.inventory,first);
                        independent=Array.IndexOf(p.inventory,second);
                        Require(receiver>=0 && independent>=0 && receiver!=independent &&
                            chest.item[0].IsAir && chest.item[1].IsAir && first.stack==max && second.stack==max,
                            "native loot returns both full original stacks");
                        p.chest=-1;
                    }
                    else
                    {
                        bool partial=route=="mouse-partial";
                        p.inventory[10]=Bar(partial?max-1:1);
                        Main.mouseItem=original;
                        if(route!="mouse" && !partial)
                        {
                            var recipe=new Recipe();
                            recipe.createItem=Bar();
                            Main.CraftItem_GrantItem(recipe,Bar(),route=="quick-craft");
                            if(route=="craft")
                            {
                                Require(Main.mouseItem.stack==2 && !ReferenceEquals(original,Main.mouseItem),"native craft replaces cursor");
                                Require(Held(Main.mouseItem),"new crafted cursor contains old unit");
                            }
                        }
                        p.dropItemCheck();
                        Require(Main.mouseItem.IsAir && p.inventory[10].stack==(partial?max:route=="mouse"?2:3),"actual cursor return conserves the resulting stack");
                        if(partial)Require(Array.IndexOf(p.inventory,original)>=0 && original.stack==2 && Held(original),
                            "partial native fill preserves original residual stack");
                    }
                    NativeProcessingFlowChecks.InitializeShop();p.SetTalkNPC(0);Main.playerInventory=true;Main.SetNPCShopIndex(1);
                    Call(world,"InvalidateObservation");
                    long before=NativeReforgeChecks.Total(p);
                    Require(((IItemObservationSource)world).TryObserve(out var observation),"sale observes native receiver");
                    var sale=port.Execute(new SellItemRequest(observation.Session,observation.ShopIdentity,observation.Slots[receiver]));
                    Require(sale.State==ItemOperationState.Rejected && NativeReforgeChecks.Total(p)==before && Held(p.inventory[receiver]),
                        "actual receiver cannot be paid twice after "+route);
                    if(heldRemainder>=0)
                    {
                        Require(((IItemObservationSource)world).TryObserve(out observation),"observe native remainder");
                        var denied=port.Execute(new SellItemRequest(observation.Session,observation.ShopIdentity,observation.Slots[heldRemainder]));
                        Require(denied.State==ItemOperationState.Rejected && p.inventory[heldRemainder].stack==2 &&
                            NativeReforgeChecks.Total(p)==before,"old remainder cannot sell after native cursor placement");
                    }
                    if(independent>=0)
                    {
                        Require(((IItemObservationSource)world).TryObserve(out observation),"observe independent native withdrawal");
                        var allowed=port.Execute(new SellItemRequest(observation.Session,observation.ShopIdentity,observation.Slots[independent]));
                        Require(allowed.State==ItemOperationState.Completed && p.inventory[independent].IsAir &&
                            NativeReforgeChecks.Total(p)>before && p.inventory[receiver].stack==expected && Held(p.inventory[receiver]),
                            "independent receiver sells for real without disturbing old quantity");
                    }
                    Console.WriteLine("PASS interrupted native route "+route);
                }
                catch(Exception error){Console.WriteLine("FAIL interrupted native route "+route+": "+error.Message);failures.Add(error);}
                finally
                {
                    Main.netMode=0;Main.SetNPCShopIndex(0);Main.LocalPlayer.SetTalkNPC(-1);Main.LocalPlayer.chest=-1;
                    Main.chest[0]=previous;Main.mouseItem=cursor;Main.playerInventory=false;
                    Netplay.Connection=connection;NetMessage.buffer[256]=buffer;Main.sectionManager=sections;
                }
            }
            if(failures.Count!=0)throw new AggregateException("interrupted native transfers",failures);
        }

        // Isolate the added hook cost from pickup text, effects and logging.
        // Real native dispatch and the next operation are checked above.
        private static void RetryCost(object world,object guard,Player p)
        {
            var type=world.GetType().Assembly.GetType("JueMingR.TerrariaHost.Items.ItemRetryWrites",true);
            var observe=(Action<Player,Item,Item>)Delegate.CreateDelegate(typeof(Action<Player,Item,Item>),type.GetMethod("Filled",Flags));
            var payment=(Func<Item,Item,Item>)Delegate.CreateDelegate(typeof(Func<Item,Item,Item>),type.GetMethod("PaymentCopy",Flags));
            var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Flags);
            var allocated=method==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
            var source=new Item(ItemID.IronBar);var target=source.Clone();var other=source.Clone();
            void Probe(){observe(p,source,target);payment(source,target);}
            foreach(bool marked in new[]{false,true})
            {
                if(marked)Call(guard,"Hold",other);
                Require((bool)Get(world,"HasRetry")==marked,"native retry cost precondition");
                for(int i=0;i<16;i++)Probe();
                long before=allocated?.Invoke()??0;
                for(int i=0;i<2048;i++)Probe();
                long delta=(allocated?.Invoke()??0)-before;
                Require(delta==0 && !(bool)Call(guard,"Contains",target),"unrelated native writes allocate no retry snapshots or entries");
                Console.WriteLine("PASS native retry hooks fill/payment sets=2048 marked="+marked+" allocated="+(allocated==null?"NA":delta.ToString()));
            }
            observe(p,other,target);
            Require((bool)Call(guard,"Contains",target),"cost probe exercises the actual receiver hook");
        }
    }
}
