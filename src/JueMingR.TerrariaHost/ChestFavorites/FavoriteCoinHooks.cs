using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Terraria;
using Terraria.Audio;
using Terraria.UI;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    internal static class FavoriteCoinHooks
    {
        private static readonly object playerSave = typeof(Player)
            .GetField("IOLock", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        internal static long SaveDeferrals { get; private set; }

        internal static void Install(Harmony harmony)
        {
            if (playerSave == null) throw new MissingFieldException("Player", "IOLock");
            // Run after ownership checks and transfer observation. A rejected
            // vanilla operation must never turn into a protected deposit.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ChestUI), "MoveCoins", new[] { typeof(Item[]), typeof(Item[]), typeof(int) }),
                prefix: new HarmonyMethod(typeof(FavoriteCoinHooks), nameof(Move)) { priority = Priority.Last });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Wiring), "TryMoveCoinsInChest", new[] { typeof(WorldItem), typeof(Chest) }),
                prefix: new HarmonyMethod(typeof(FavoriteCoinHooks), nameof(Hopper)) { priority = Priority.Last });
        }

        private static bool Move(Item[] __0, Item[] __1, int __2, ref long __result)
        {
            if (!FavoriteSlots.Enabled) return true;
            SlotLayout layout = FavoriteSlots.For(__1);
            if (!layout.HasMarks) return true;
            __result = 0;
            if (!layout.Ready || __1 == null || __1.Length != __2) return false;

            // Keep the real no-coin normalization. The independent first-stack
            // permit in CoinTransfer is valid only after proving that exact path.
            for (int i = 0; i < __2; i++)
            {
                if (__1[i] == null) return false;
                if (!__1[i].IsACoin || __1[i].IsAir) continue;
                var plan = FavoriteCoinSlots.Prepare(__0, __1, layout, null);
                SlotLayout current = FavoriteSlots.For(__1);
                if (plan == null || !current.Ready || !current.HasMarks || current.Revision != layout.Revision) return false;
                // Player.Serialize reads the wallet before the piggy bank and
                // the void vault afterwards. A save must see both sides of
                // this transfer together. Keep planning, audio and sync out
                // of the lock and never wait behind file I/O on the game thread.
                bool enter = ReferenceEquals(__1, Main.LocalPlayer.bank?.item) && !Monitor.IsEntered(playerSave);
                if (enter && !Monitor.TryEnter(playerSave))
                {
                    SaveDeferrals++;
                    return false;
                }
                try { plan.Apply(); }
                finally { if (enter) Monitor.Exit(playerSave); }
                __result = plan.Moved;
                // Preserve the ordinary open-world-chest slot messages. A
                // personal bank never sends changes as the open world chest.
                int open = Main.LocalPlayer.chest;
                if (Main.netMode == 1 && open >= 0 && open < Main.chest.Length && ReferenceEquals(Main.chest[open]?.item, __1))
                    for (int slot = 0; slot < __2; slot++)
                        if (plan.Writes(slot)) NetMessage.SendData(32, -1, -1, null, open, slot);
                if (plan.Complete) SoundEngine.PlaySound(7);
                return false;
            }
            return true;
        }

        private static bool Hopper(WorldItem __0, Chest __1, ref bool __result)
        {
            if (Main.netMode != 0 || !FavoriteSlots.Enabled) return true;
            SlotLayout layout = FavoriteSlots.For(__1);
            if (!layout.HasMarks) return true;
            __result = false;
            if (!layout.Ready || __0?.inner == null || !__0.IsACoin || __0.IsAir || __1?.item == null || __1.item.Length != __1.maxItems) return false;
            Item[] target = __1.item;
            Item pickup = __0.inner;
            var plan = FavoriteCoinSlots.Prepare(null, target, layout, pickup);
            SlotLayout current = FavoriteSlots.For(__1);
            if (plan == null || !current.Ready || !current.HasMarks || current.Revision != layout.Revision ||
                !ReferenceEquals(target, __1.item) || !ReferenceEquals(pickup, __0.inner)) return false;
            // The native caller syncs, visualizes and sorts only on true.
            // There is no wallet for change, so partial pickup is forbidden.
            plan.Apply();
            __0.TurnToAir();
            __result = true;
            return false;
        }
    }
}
