using System.Collections.Generic;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Items
{
    internal sealed partial class ItemNearbyStorage
    {
        // A native 85 has no transaction id. Only a disputed source actually
        // locked by its native sender can pass its veto to a returned remainder.
        // This never suppresses a 5, decides world storage, or owns a lock.
        private Dictionary<int,LockedSource> manual;
        internal sealed class LockedSource
        {
            internal Player Player;
            internal Item[] Array;
            internal Item Original;
            internal int Slot,Type,Stack,Who;
            internal byte Prefix;
            internal bool VoidBag;
            internal long Session;
            internal readonly object Socket=Netplay.Connection?.Socket, Connection=Netplay.Connection,
                World=Main.ActiveWorldFileData, File=Main.ActivePlayerFileData;
            internal bool Current(ItemHostObservation world, bool rejoining=false)
            {
                return Main.netMode==1 && !Main.ServerSideCharacter && (rejoining || Session==world.SessionGeneration) &&
                    Socket!=null && ReferenceEquals(Connection,Netplay.Connection) && ReferenceEquals(Socket,Netplay.Connection?.Socket) &&
                    World!=null && ReferenceEquals(World,Main.ActiveWorldFileData) && ReferenceEquals(File,Main.ActivePlayerFileData) &&
                    ReferenceEquals(Player,world.SessionPlayer) && ReferenceEquals(Player,Main.ActivePlayerFileData?.Player) &&
                    Who==Main.myPlayer && Who==Player.whoAmI && ReferenceEquals(Array,VoidBag?Player.bank4.item:Player.inventory);
            }
        }

        // No command, lease or automatic batch crosses EndSession. A native
        // manual lock can, when just the world reference was unpublished.
        // Rebind only that finite sender proof, never the lock itself.
        internal void RecheckManualSources()
        {
            lock(receiptGate)
            {
                if(manual==null)return;
                foreach(int id in new List<int>(manual.Keys))
                {
                    var source=manual[id];
                    if(!source.Current(world,rejoining:true) ||
                        !ReferenceEquals(source.Array[source.Slot],source.Original) ||
                        (source.VoidBag?source.Player.disableVoidBag<0:!source.Player.inventoryChestStack[source.Slot]))
                        manual.Remove(id);
                    else source.Session=world.SessionGeneration;
                }
                if(manual.Count==0)manual=null;
            }
        }

        internal void ObserveNativeLock(Player player,int id)
        {
            if(Main.netMode!=1 || Main.ServerSideCharacter || !ReferenceEquals(player,world.SessionPlayer))return;
            lock(receiptGate)
            {
                if(world.AutomaticOperation != (pending!=null))return;
                manual?.Remove(id);
                bool bag=id>=PlayerItemSlotID.Bank4_0;
                int slot=id-(bag?PlayerItemSlotID.Bank4_0:PlayerItemSlotID.Inventory0);
                var array=bag?player.bank4.item:player.inventory;
                if(slot<0 || slot>=array.Length || (bag?player.disableVoidBag!=slot:
                    slot>=player.inventoryChestStack.Length || !player.inventoryChestStack[slot]))return;
                var item=array[slot];
                if(!world.Held(item) || item.favorited)return;
                var source=new LockedSource{Player=player,Who=player.whoAmI,Session=world.SessionGeneration,
                    Array=array,Slot=slot,VoidBag=bag,Original=item,Type=item.type,Stack=item.stack,Prefix=item.prefix};
                if(!source.Current(world))return;
                if(pending!=null)
                {
                    // Keep automatic evidence on this batch only. Never rebind
                    // it as a manual source on a later runtime generation.
                    if(bag || !ReferenceEquals(player,pending.Player) || activeSources==null ||
                        !ownership.OwnsStore(pending.Request.Session,slot))return;
                    for(int i=0;i<pending.Request.Sources.Count;i++)
                    {
                        var admitted=pending.Request.Sources[i];
                        if(admitted.Slot!=slot || admitted.Stack!=item.stack || admitted.Identity.Type!=item.type ||
                            admitted.Identity.Prefix!=item.prefix || !ReferenceEquals(activeSources[i],item))continue;
                        if(pending.Locked==null)pending.Locked=new LockedSource[pending.Request.Sources.Count];
                        pending.Locked[i]=source;
                        break;
                    }
                    return;
                }
                if(manual==null)manual=new Dictionary<int,LockedSource>();
                manual[id]=source;
            }
        }

        private Receipt BeforeManualReply(MessageBuffer buffer,int start,int length)
        {
            var data=buffer.readBuffer;
            if(buffer.whoAmI!=256 || start<0 || length!=10 || start>data.Length-length ||
                data[start]!=5 || data[start+1]!=Main.myPlayer)return default;
            int id=Signed(data,start+2);
            if(!manual.TryGetValue(id,out var source))return default;
            manual.Remove(id);
            if(manual.Count==0)manual=null;
            return MatchesRemainder(source,buffer,start,length) ? new Receipt(source,Signed(data,start+4)) : default;
        }

        private bool MatchesRemainder(LockedSource source,MessageBuffer buffer,int start,int length)
        {
            if(source==null || buffer.whoAmI!=256 || length!=10 || !source.Current(world))return false;
            var data=buffer.readBuffer;
            // Void storage holds a single native lock for the entire batch,
            // released when the last transmitted void slot is applied.
            if(source.VoidBag?source.Player.disableVoidBag<0:!source.Player.inventoryChestStack[source.Slot])return false;
            var item=source.Array[source.Slot];
            int count=Signed(data,start+4);
            return ReferenceEquals(item,source.Original) && item.stack==source.Stack && item.type==source.Type &&
                item.prefix==source.Prefix && !item.favorited && count>0 && count<=source.Stack &&
                Signed(data,start+7)==source.Type && data[start+6]==source.Prefix && (data[start+9]&1)==0;
        }

        private void FollowRemainder(Receipt receipt)
        {
            var source=receipt.Locked;
            if(!source.Current(world) || !source.VoidBag && source.Player.inventoryChestStack[source.Slot])return;
            var actual=source.Array[source.Slot];
            if(actual==null || ReferenceEquals(actual,source.Original) || actual.favorited ||
                actual.stack!=receipt.Quantity || actual.type!=source.Type || actual.prefix!=source.Prefix)return;
            world.Transfer(source.Original,actual);
            if(receipt.Batch==null)world.InvalidateObservation();
        }
    }
}
