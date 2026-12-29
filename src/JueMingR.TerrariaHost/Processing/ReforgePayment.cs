using System;
using JueMingR.TerrariaHost.Recovery;
using Terraria;

namespace JueMingR.TerrariaHost.Processing
{
    // Accumulate the uncapped balance during the existing change-slot pass.
    // Only a throwing BuyItem needs a second read. It never authorizes a roll.
    internal sealed class ReforgePayment
    {
        private readonly HostProcessing host;
        private long balance;
        internal bool Debited(Player p,long cost)
        {
            return cost>0 && ReferenceEquals(p,host.Player) && RecoverySource.TryCoinBalance(p,out long after) && balance-after==cost;
        }
        internal readonly ulong[] Slots=new ulong[5];
        internal ReforgePayment(HostProcessing host){this.host=host;}
        internal bool Capture(Player p)
        {
            Array.Clear(Slots,0,5);balance=0;
            for(int a=0;a<5;a++)
            {
                var array=RecoverySource.AccountItems(p,a);
                for(int i=0;i<(a==0?54:40);i++)
                {
                    Item item=array[i];
                    if(JueMingR.Features.CoinDeposit.CoinRules.TryValue(item.type,item.stack,out long value))balance+=value;
                    if(item.IsAir || item.IsACoin){if(host.Items.Ownership.IsProtected(a,i) || host.Items.World.ManualMaterials.Contains(item) || a==0 && (i==host.Items.World.ManualSlot || p.inventoryChestStack[i]))return false;Slots[a]|=1UL<<i;}
                }
            }
            return true;
        }
    }
}
