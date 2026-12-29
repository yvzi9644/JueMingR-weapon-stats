using System;
using Terraria;

namespace JueMingR.TerrariaHost.Recovery
{
    internal sealed class NursePayment
    {
        private readonly HostRecovery host;
        private readonly Item[][] arrays=new Item[5][];
        private readonly Item[][] refs=new Item[5][];
        private readonly int[][] types=new int[5][],stacks=new int[5][];
        internal readonly ulong[] Slots=new ulong[5];
        internal NursePayment(HostRecovery host){this.host=host;for(int a=0;a<5;a++){int n=a==0?54:40;refs[a]=new Item[n];types[a]=new int[n];stacks[a]=new int[n];}}
        internal bool Balance(Player p,out long total) => RecoverySource.TryCoinBalance(p,out total);
        // HasLockedInventory also rejects unrelated items and clears an
        // empty slot's lock. A void batch stores only its last source
        // index, so the bag remains busy as a unit until that reply.
        private bool Locked(Player p,int account,int slot)
        {
            return account==0 && (slot==host.Items.World.ManualSlot || p.inventoryChestStack[slot]) ||
                account==4 && p.disableVoidBag>=0;
        }
        internal bool Capture(Player p)
        {
            Array.Clear(Slots,0,5);
            for(int a=0;a<5;a++)
            {
                var array=arrays[a]=RecoverySource.AccountItems(p,a);int count=a==0?54:40;
                for(int i=0;i<count;i++)
                {
                    Item item=array[i];refs[a][i]=item;types[a][i]=item.type;stacks[a][i]=item.stack;
                    if(!item.IsAir && !item.IsACoin)continue;
                    if(Locked(p,a,i) || host.Items.Ownership.IsProtected(a,i))return false;
                    Slots[a]|=1UL<<i;
                }
            }
            return true;
        }
        // BuyItem can refuse a funded purchase for lack of change space.
        // Compare the last attempted layout by value. Vanilla may replace
        // Item objects while restoring a failed purchase. Locks and object
        // identity matter again when taking the next real lease.
        internal bool SameChangeOptions(Player p)
        {
            for(int a=0;a<5;a++)
            {
                var array=RecoverySource.AccountItems(p,a);
                for(int i=0;i<types[a].Length;i++)
                {
                    var item=array[i];
                    if((Slots[a]&(1UL<<i))==0)
                    {
                        if(item.IsAir || item.IsACoin)return false;
                    }
                    else if(item.type!=types[a][i] || item.stack!=stacks[a][i])return false;
                }
            }
            return true;
        }
        internal bool Unchanged(Player p)
        {
            // The recovery lease already owns Slots. Recheck native locks
            // and candidates without rejecting the lease itself. Ignore a
            // non-candidate changing into another unrelated non-candidate.
            for(int a=0;a<5;a++)
            {
                var array=RecoverySource.AccountItems(p,a);
                if(!ReferenceEquals(array,arrays[a]))return false;
                for(int i=0;i<refs[a].Length;i++)
                {
                    var item=array[i];
                    if(item==null)return false;
                    if((Slots[a]&(1UL<<i))==0)
                    {
                        if(item.IsAir || item.IsACoin)return false;
                        continue;
                    }
                    if(Locked(p,a,i) || !ReferenceEquals(item,refs[a][i]) ||
                        item.type!=types[a][i] || item.stack!=stacks[a][i])return false;
                }
            }
            return true;
        }
    }
}
