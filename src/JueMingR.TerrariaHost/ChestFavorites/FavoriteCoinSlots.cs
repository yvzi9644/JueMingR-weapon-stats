using System;
using System.Collections.Generic;
using JueMingR.Features.CoinDeposit;
using Terraria;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    // Only a protected destination needs this placement pass. No live stack
    // is cleared while proving change, capacity or the two balance deltas.
    internal sealed class FavoriteCoinSlots
    {
        private readonly Item[] wallet, bank, walletWrites, bankWrites;
        private readonly int[] append;
        private readonly SlotLayout layout;
        internal long Moved { get; private set; }
        internal bool Complete { get; private set; }

        private FavoriteCoinSlots(Item[] wallet, Item[] bank, SlotLayout layout)
        {
            this.wallet = wallet; this.bank = bank; this.layout = layout;
            walletWrites = new Item[wallet?.Length ?? 0];
            bankWrites = new Item[bank.Length];
            append = new int[bank.Length];
        }

        internal static int SeedTarget(Item[] bank, int type, SlotLayout layout)
        {
            if (!layout.Ready || !CoinRules.IsCoin(type)) return -1;
            int ordinary = -1;
            for (int i = 0; i < bank.Length; i++)
            {
                if (!bank[i].IsAir) continue;
                if (layout.IsMarked(i))
                {
                    if (layout.CoinType(i) == type) return i;
                }
                else if (ordinary < 0) ordinary = i;
            }
            return ordinary;
        }

        internal static FavoriteCoinSlots Prepare(Item[] wallet, Item[] bank, SlotLayout layout, Item pickup)
        {
            if (!layout.Ready || (wallet == null) == (pickup == null) || ReferenceEquals(wallet, bank)) return null;
            var plan = new FavoriteCoinSlots(wallet, bank, layout);
            return plan.Build(pickup) ? plan : null;
        }

        private bool Build(Item pickup)
        {
            var seen = new HashSet<Item>();
            int[] incoming = new int[4];
            long sourceValue = 0, oldValue = 0, freeValue = 0;
            if (pickup != null)
            {
                if (!Valid(pickup, seen) || !pickup.IsACoin || pickup.IsAir) return false;
                incoming[pickup.type - 71] = pickup.stack;
                sourceValue = Value(pickup.type, pickup.stack);
            }
            for (int i = 0; i < walletWrites.Length; i++)
            {
                Item coin = wallet[i];
                if (!Valid(coin, seen)) return false;
                if (i == 58 || coin.favorited || coin.IsAir || !coin.IsACoin) continue;
                incoming[coin.type - 71] += coin.stack;
                sourceValue += Value(coin.type, coin.stack);
                walletWrites[i] = new Item();
            }
            if (sourceValue == 0) return false;

            // Only matching incoming currency can increase a marked stack.
            // The previous balance is still counted but never fed into carry.
            for (int i = 0; i < bank.Length; i++)
            {
                Item item = bank[i];
                if (!Valid(item, seen)) return false;
                if (!item.IsAir && !item.IsACoin) continue;
                long value = item.IsAir ? 0 : Value(item.type, item.stack);
                oldValue += value;
                if (!layout.IsMarked(i))
                {
                    bankWrites[i] = new Item();
                    freeValue += value;
                }
                else if (!item.IsAir)
                {
                    int d = item.type - 71;
                    append[i] = Math.Min(incoming[d], item.maxStack - item.stack);
                    incoming[d] -= append[i];
                }
            }

            for (int d = 0; d < 4; d++) freeValue += Value(71 + d, incoming[d]);
            int[] amounts = Utils.CoinsSplit(freeValue);
            // An exhausted piggy-bank slot accepts only its remembered type.
            // An empty world slot and a deliberately blank piggy slot have none.
            for (int i = 0; i < bank.Length; i++)
            {
                int type = layout.CoinType(i);
                if (!layout.IsMarked(i) || !bank[i].IsAir || !CoinRules.IsCoin(type) || amounts[type - 71] == 0) continue;
                bankWrites[i] = new Item();
                Fill(bankWrites[i], amounts, type - 71);
            }
            // MoveCoins reuses the old denomination first, then repurposes
            // vacated coin positions before ordinary empty positions.
            if (wallet != null)
            {
                for (int i = 0; i < bank.Length; i++)
                    if (bankWrites[i] != null && !bank[i].IsAir) Fill(bankWrites[i], amounts, bank[i].type - 71);
                for (int i = 0; i < bank.Length; i++)
                    if (bankWrites[i] != null && !bank[i].IsAir && bankWrites[i].IsAir) FillHighest(bankWrites[i], amounts);
            }
            for (int i = 0; i < bank.Length; i++)
                if (bankWrites[i] != null && bankWrites[i].IsAir) FillHighest(bankWrites[i], amounts);

            long remaining = 0, newValue = 0;
            for (int i = 0; i < walletWrites.Length; i++)
            {
                if (walletWrites[i] == null) continue;
                FillHighest(walletWrites[i], amounts);
                remaining += Value(walletWrites[i].type, walletWrites[i].stack);
            }
            for (int d = 0; d < 4; d++) if (amounts[d] != 0) return false;
            for (int i = 0; i < bank.Length; i++)
            {
                Item item = bankWrites[i] ?? bank[i];
                newValue += Value(item.type, item.stack + append[i]);
            }
            Moved = CoinRules.Conserved(sourceValue, remaining, oldValue, newValue);
            Complete = remaining == 0;
            return Moved > 0 && (wallet != null || Complete);
        }

        private static bool Valid(Item item, HashSet<Item> seen)
        {
            return item != null && seen.Add(item) && item.stack >= 0 && (!item.IsACoin ||
                item.prefix == 0 && item.maxStack == (item.type == 74 ? 9999 : 100) && item.stack <= item.maxStack);
        }

        private static long Value(int type, int count)
        { long amount; return CoinRules.TryValue(type, count, out amount) ? amount : 0; }

        private static void FillHighest(Item item, int[] amounts)
        {
            for (int d = 3; d >= 0; d--)
                if (amounts[d] > 0) { Fill(item, amounts, d); return; }
        }

        private static void Fill(Item item, int[] amounts, int denomination)
        {
            if (amounts[denomination] == 0) return;
            item.SetDefaults(71 + denomination);
            item.stack = Math.Min(item.maxStack, amounts[denomination]);
            amounts[denomination] -= item.stack;
        }

        internal bool Writes(int slot) => bankWrites[slot] != null || append[slot] > 0;
        internal bool EmptyAfter(int slot) => (bankWrites[slot] ?? bank[slot]).IsAir;

        internal void Apply()
        {
            // Plain stores only. Current marked coins retain their identity
            // and all fields except the proved non-negative stack increment.
            for (int i = 0; i < walletWrites.Length; i++)
                if (walletWrites[i] != null) wallet[i] = walletWrites[i];
            for (int i = 0; i < bank.Length; i++)
                if (bankWrites[i] != null) bank[i] = bankWrites[i];
                else if (append[i] > 0) bank[i].stack += append[i];
        }
    }
}
