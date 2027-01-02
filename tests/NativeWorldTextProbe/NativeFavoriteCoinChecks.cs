using System;
using System.Reflection;
using System.Threading;
using JueMingR.Features.CoinDeposit;
using Terraria;
using Terraria.UI;
using static NativeWorldTextProbe.NativeCoinChecks;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeFavoriteCoinChecks
    {
        internal static void Run(object context, object host)
        {
            Player p = Main.LocalPlayer;
            NativeCoinMatrix.Reset(p, host);
            NativeChestFavoriteChecks.Enabled(context, true);
            try
            {
                NativeChestFavoriteChecks.Ready(context, p.bank);
                Main.tile[40, 40].type = 29;
                Item[] bank = p.bank.item;
                bank[38] = Coin(72, 2); bank[39] = Coin(73, 1);
                p.chest = -2;
                for (int slot = 37; slot < 40; slot++) NativeChestFavoriteChecks.Toggle(context, bank, slot);
                p.chest = -1;
                Require(p.BuyItem(10200) && Total(bank, 40) + Total(p.inventory, 58) == 0,
                    "native payment spends reserved silver and gold normally");
                Item source = p.inventory[50] = Coin(73, 2);
                Require(NativeCoinSeedChecks.Execute(host) == "Completed" && ReferenceEquals(bank[39], source) &&
                    bank[0].IsAir && bank[37].IsAir && bank[38].IsAir, "fresh first stack uses matching remembered slot ahead of earlier ordinary blanks");
                Item favored = p.inventory[52] = Coin(74, 1); favored.favorited = true;
                p.inventory[50] = Coin(73, 5); p.inventory[51] = Coin(72, 4);
                DuringPlayerSave(host, p);
                Require(NativeCoinSeedChecks.Execute(host) == "Completed" && ReferenceEquals(bank[39], source) &&
                    source.stack == 7 && bank[38].type == 72 && bank[38].stack == 4 && bank[37].IsAir &&
                    ReferenceEquals(p.inventory[52], favored) && favored.stack == 1 && Total(bank, 40) == 70400,
                    "marked stack grows in place, empty memory refills, favorited wallet source stays out");
                p.inventory[52] = new Item();
                Require(p.BuyItem(1) && Total(bank, 40) + Total(p.inventory, 58) == 70399,
                    "native change from a marked balance conserves the unpaid remainder");
                var intent = (CoinIntent)Get(host, "Intent");
                Require(!intent.Protected && !intent.Pending, "payment and change are not manual withdrawals");
                NativeCoinMatrix.Reset(p, host); Main.tile[40, 40].type = 29;
                bank[39] = Coin(73, 2); p.chest = -2;
                ItemSlot.PickupItemIntoMouse(bank, 4, 39, p);
                Require(intent.Protected && Main.mouseItem.type == 73 && Main.mouseItem.stack == 1 &&
                    bank[39].type == 73 && bank[39].stack == 1, "the first real one-coin withdrawal protects every bank");
                ItemSlot.PickupItemIntoMouse(bank, 4, 39, p);
                Require(intent.Protected && Main.mouseItem.type == 73 && Main.mouseItem.stack == 2 && bank[39].IsAir,
                    "a second pickup empties the marked stack without retiring protection");
                p.chest = -1; p.inventory[50] = Main.mouseItem; Main.mouseItem = new Item();
                NativeChestFavoriteChecks.Enabled(context, false); NativeChestFavoriteChecks.Enabled(context, true);
                NativeChestFavoriteChecks.Ready(context, p.bank);
                p.inventory[51] = Coin(71, 4);
                NativeCoinMatrix.Tick(host, 0, 180);
                Require(intent.Protected && Total(p.inventory, 58) == 20004 && Total(bank, 40) == 0, "changing layout preference cannot clear withdrawal intent");
                Main.tile[40, 40].type = 0; NativeCoinMatrix.Tick(host, 180, 360);
                Require(!intent.Protected, "leaving the final entrance releases withdrawal intent");

                NativeCoinMatrix.Reset(p, host); Main.tile[40, 40].type = 29;
                for (int i = 0; i < 37; i++) { bank[i].SetDefaults(8); bank[i].stack = 1; }
                p.inventory[50] = Coin(74, 1);
                object transfer = Get(host, "Transfer");
                long calls = (long)Get(transfer, "NativeCalls");
                NativeCoinMatrix.Tick(host, 0, 500);
                Require((long)Get(transfer, "NativeCalls") == calls + 1 && p.inventory[50].stack == 1 && Total(bank, 40) == 0,
                    "blank and mismatched memories cannot seed platinum, stable full bank is tried once");
                p.chest = -2; NativeChestFavoriteChecks.Toggle(context, bank, 37); p.chest = -1;
                NativeCoinMatrix.Tick(host, 500, 700);
                Require(bank[37].type == 74 && bank[37].stack == 1 && Total(p.inventory, 58) == 0, "unmark alone wakes a blocked account");
                p.chest = -2;
                NativeChestFavoriteChecks.Toggle(context, bank, 38);
                NativeChestFavoriteChecks.Toggle(context, bank, 39);
                p.chest = -1;
                WorldCoins(context, p);
            }
            finally
            {
                p.chest = -1;
                NativeChestFavoriteChecks.Enabled(context, false);
                NativeCoinMatrix.Reset(p, host);
            }
            Console.WriteLine("PASS: reserved coin identities, legal change, fresh seed, withdrawal intent, blocked retry and world hopper capacity.");
        }

        private static void DuringPlayerSave(object host, Player player)
        {
            var gate = typeof(Player).GetField("IOLock", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var wallet = player.inventory[50];
            var bank = player.bank.item[39];
            // Hold only the native serialization gate, never write a save.
            // The upper wait bound also catches an accidental blocking lock.
            using (var held = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                var worker = new Thread(() =>
                {
                    lock (gate) { held.Set(); release.Wait(10000); }
                });
                worker.Start();
                try
                {
                    Require(held.Wait(5000), "native save gate held by another thread");
                    Require(NativeCoinSeedChecks.Execute(host) == "Cancelled" &&
                        ReferenceEquals(player.inventory[50], wallet) && wallet.stack == 5 &&
                        ReferenceEquals(player.bank.item[39], bank) && bank.stack == 2 &&
                        Total(player.bank.item, 40) == 20000 && player.inventory[51].stack == 4,
                        "busy player serialization defers both endpoints and leaves the same coins retryable");
                }
                finally { release.Set(); worker.Join(); }
            }
        }

        private static void WorldCoins(object context, Player player)
        {
            const int index = 7998;
            Require(Main.chest[index] == null && Chest.FindChest(46, 40) < 0, "isolated world chest location is free");
            Chest chest = Chest.CreateWorldChest(index, 46, 40);
            try
            {
                for (int i = 0; i < chest.maxItems - 2; i++) { chest.item[i].SetDefaults(8); chest.item[i].stack = 1; }
                Item saved = chest.item[38] = Coin(73, 97);
                player.chest = index;
                NativeChestFavoriteChecks.Ready(context, chest);
                NativeChestFavoriteChecks.Toggle(context, chest.item, 38);
                NativeChestFavoriteChecks.Toggle(context, chest.item, 39);
                player.inventory[50] = Coin(73, 5);
                Require(ChestUI.MoveCoins(player.inventory, chest) == 30000 && ReferenceEquals(saved, chest.item[38]) && saved.stack == 100 &&
                    Total(player.inventory, 58) == 20000 && chest.item[39].IsAir, "world deposit appends only available capacity, returns real excess");
                player.chest = -1;
                MethodInfo hopper = typeof(Wiring).GetMethod("TryMoveCoinsInChest", BindingFlags.Static | BindingFlags.NonPublic);
                var pickup = new WorldItem(Coin(73, 1));
                Require(!(bool)hopper.Invoke(null, new object[] { pickup, chest }) && pickup.active && pickup.stack == 1 && saved.stack == 100 &&
                    chest.item[39].IsAir, "full hopper cannot spend a world coin against a reserved blank");
                chest.item[0] = new Item();
                Require((bool)hopper.Invoke(null, new object[] { pickup, chest }) && !pickup.active && saved.stack == 100 &&
                    chest.item[0].type == 73 && Total(chest.item, chest.maxItems) == 1010000 && chest.item[39].IsAir,
                    "real hopper preserves marked balance, consumes only after proving a destination");
            }
            finally { player.chest = -1; Chest.RemoveChest(index); }
        }
    }
}
