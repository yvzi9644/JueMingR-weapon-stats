using System;
using System.Collections.Generic;
using Terraria;

namespace JueMingR.TerrariaHost.Items
{
    // One synchronous mutation, only while an affected quantity is present.
    // Preserve the old values across SetDefaults, TurnToAir and stack writes.
    // These observations never reserve inventory space or grant a new action.
    internal sealed class ItemRetryTransfer
    {
        private readonly struct Source
        {
            internal readonly Item Original;
            internal readonly int Type, Prefix, Stack;
            internal readonly bool Excluded, Held;
            internal Source(Item item, ItemHostObservation world)
            {
                Held=world==null || world.Held(item);
                Original=item; Type=item?.type??0; Prefix=item?.prefix??0; Stack=item?.stack??0;
                Excluded=item==null || item.IsAir || item.favorited || item.stack>=item.maxStack;
            }
            internal bool Coin => Type>=71 && Type<=74;
            internal bool Matches(Item item) => item!=null && item.type==Type && item.prefix==Prefix;
            internal int Remaining => Matches(Original)?Original.stack:0;
        }

        private readonly ItemHostObservation world;
        private readonly Player owner;
        private readonly long session;
        private readonly Item[] primary, other;
        private readonly Source[] before;
        private readonly int directSlot;
        private Item At(int index) => index<primary.Length?primary[index]:
            index<before.Length-1?other[index-primary.Length]:Main.mouseItem;

        internal ItemRetryTransfer(ItemHostObservation world,Item[] array,Item[] extra=null,int directSlot=-1)
        {
            this.world=world; owner=world.SessionPlayer;session=world.SessionGeneration;
            primary=array;other=ReferenceEquals(extra,array)?null:extra;
            this.directSlot=directSlot;
            before=new Source[array.Length+(other?.Length??0)+1];
            for(int i=0;i<before.Length;i++)before[i]=new Source(At(i),world);
        }

        internal void Finish()
        {
            if(!ReferenceEquals(world.SessionPlayer,owner) || session!=world.SessionGeneration)return;
            bool coinTransfer=false;
            for(int i=0;i<before.Length;i++)
            {
                var from=before[i];
                if(!from.Held || from.Stack<=0 || from.Type<=0)continue;
                if(from.Coin){coinTransfer=true;continue;}
                // LeftClick swaps the references first, then merges back
                // into the slot. Either endpoint can now hold the receiver,
                // even the donor's former slot. Compare each actual object
                // with its own prior count. Bulk writers have separate hooks.
                if(directSlot<0 || i!=directSlot && i!=before.Length-1)continue;
                // A disappeared but unchanged original need not have merged.
                // EquipSwap clones *both* ends, even for identical hooks;
                // those exact directions are observed at the native writer.
                if(from.Remaining>=from.Stack)continue;
                FollowGain(from,At(directSlot));
                FollowGain(from,Main.mouseItem);
                if(from.Original.IsAir)world.Held(from.Original);
            }
            if(coinTransfer)
            {
                var transfer=new CoinChanges();
                for(int i=0;i<before.Length;i++)
                {
                    var source=before[i];
                    if(source.Coin)transfer.AddSource(source.Original,source.Type,source.Stack,source.Held);
                    transfer.AddTarget(At(i));
                }
                transfer.Finish(world.Transfer);
            }
            world.InvalidateObservation();
        }

        // A count normalization may rewrite every reference. Reserve unchanged
        // money first (including simple moves), then assign only net increases
        // to the remaining donors. Values are copper, so chained carries and
        // partial stacks do not spread a veto to unrelated denominations.
        internal sealed class CoinChanges
        {
            private sealed class Balance
            {
                internal readonly Item Item;
                internal readonly int Type;
                internal readonly bool Held;
                internal long Remaining;
                internal Balance(Item item,int type,int stack,bool held)
                {
                    Item=item;Type=type;Held=held;
                    Remaining=(long)stack*(type==71?1:type==72?100:type==73?10000:1000000);
                }
            }

            private readonly List<Balance> from=new List<Balance>(),to=new List<Balance>();
            internal void AddSource(Item item,int type,int stack,bool held=true)
            {
                if(stack>0)from.Add(new Balance(item,type,stack,held));
            }
            internal void AddTarget(Item item)
            {
                if(item!=null && !item.IsAir && item.IsACoin)to.Add(new Balance(item,item.type,item.stack,false));
            }
            internal void Finish(Action<Item,Item> transfer)
            {
                for(int pass=0;pass<4;pass++)
                    foreach(var input in from)
                    {
                        if(input.Remaining==0)continue;
                        foreach(var output in to)
                        {
                            if(output.Remaining==0 || pass<3 && input.Type!=output.Type ||
                                pass==0 && !ReferenceEquals(input.Item,output.Item) ||
                                pass==1 && input.Remaining!=output.Remaining)continue;
                            long amount=Math.Min(input.Remaining,output.Remaining);
                            input.Remaining-=amount;
                            output.Remaining-=amount;
                            if(input.Held)transfer(input.Item,output.Item);
                            if(input.Remaining==0)break;
                        }
                    }
            }
        }

        private void FollowGain(Source from,Item target)
        {
            if(target!=null && !target.IsAir && !ReferenceEquals(target,from.Original) && from.Matches(target) && Gained(target))
                world.Transfer(from.Original,target);
        }

        private bool Gained(Item target)
        {
            foreach(var prior in before)
                if(ReferenceEquals(prior.Original,target))
                    return !prior.Matches(target) || prior.Stack<target.stack;
            return true;
        }

        // The companion window invokes the same native sort on a detached
        // projection. Return its edges only to the draft until actual Apply.
        internal sealed class SortProjection
        {
            private readonly Source[] sources;
            internal SortProjection(Item[] items,List<int> ignored)
            {
                sources=new Source[items.Length];
                for(int i=0;i<items.Length;i++)
                    if(!ignored.Contains(i))sources[i]=new Source(items[i],null);
            }
            internal void Finish(Action<Item,Item> transfer)
            {
                for(int i=0;i<sources.Length;i++)
                {
                    var source=sources[i];
                    if(source.Held && !source.Excluded)
                        FollowSort(sources,0,i,source,transfer);
                }
            }
        }

        // Native Sort fills earlier compatible partial stacks in original
        // order, excluding full/favorite stacks. Reordering moves references.
        // Intersect this source interval with actual final receiver counts in
        // that same order, including both sides of a partially emptied stack.
        private static void FollowSort(Source[] before,int first,int index,Source from,Action<Item,Item> transfer)
        {
            int start=0,offset=0;
            for(int i=first;i<index;i++)
                if(!before[i].Excluded && before[i].Type==from.Type && before[i].Prefix==from.Prefix)
                    start+=before[i].Stack;
            for(int i=first;i<=index;i++)
            {
                var to=before[i];
                if(to.Excluded || to.Type!=from.Type || to.Prefix!=from.Prefix || to.Remaining<=0)continue;
                if(offset<start+from.Stack && offset+to.Remaining>start)
                    transfer(from.Original,to.Original);
                offset+=to.Remaining;
            }
        }
    }
}
