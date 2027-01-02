using System;
using JueMingR.Features.ChestFavorites;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.Hotkeys;
using Terraria;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    // default means an unrestricted container. An unknown *supported*
    // container instead excludes automated removals and empty destinations.
    // Draw must check Ready before presenting a mark as fact.
    internal readonly struct SlotLayout
    {
        private readonly FavoriteLayout layout;
        private readonly int key, capacity;
        internal readonly long Revision;
        internal SlotLayout(FavoriteLayout layout, int key, int capacity, long revision)
        { this.layout = layout; this.key = key; this.capacity = capacity; Revision = revision; }
        internal bool Ready => layout != null || capacity == 0;
        internal bool HasMarks => !Ready || layout != null && layout.HasMarks(key);
        internal bool IsMarked(int slot) => (uint)slot < (uint)capacity && (layout == null || layout.At(key, slot) != 0);
        internal int CoinType(int slot)
        {
            if (layout == null || !layout.Bank || (uint)slot >= (uint)capacity) return 0;
            int type = layout.At(key, slot);
            return type >= 71 && type <= 74 ? type : 0;
        }
    }

    internal static class FavoriteSlots
    {
        internal const string ActionId = "items.chest-favorites.toggle";
        internal static HostChestFavorites Owner { get; set; }
        internal static bool Enabled => Owner?.Active == true;
        internal static bool ControlsEnabled => Owner?.ControlsEnabled == true;
        internal static int Selection => Owner?.Selection ?? -1;
        internal static void TakeFeedback(Action<string> display) => Owner?.TakeFeedback(display);
        internal static void SetEnabled(bool value) => Owner?.SetEnabled(value);
        internal static void Register(HotkeyRegistry registry, HotkeyStateFeedback feedback)
        {
            var owner = Owner;
            if (owner == null) return;
            Action toggle = () => owner.SetEnabled(!owner.Active);
            if (feedback != null)
                toggle = feedback.Committed(ActionId, "箱内收藏", toggle, () => owner.Active ? 1 : 0,
                    () => owner.ControlsEnabled, () => owner.Accepted, () => owner.Completed, () => owner.Succeeded);
            registry.RegisterReserved(new HotkeyAction(ActionId, "箱内收藏", HotkeyContext.Gameplay,
                () => owner.ControlsEnabled, toggle));
        }

        // Array consumers are limited to the open world chest and the real
        // player's piggy bank. Nearby and wiring paths pass the actual Chest.
        private static Chest Resolve(Item[] items, bool openOnly)
        {
            if (items == null || !Enabled || Main.netMode == 2 || Main.gameMenu) return null;
            Player player = Main.LocalPlayer;
            if (player == null) return null;
            if ((!openOnly || player.chest == -2) && ReferenceEquals(player.bank?.item, items)) return player.bank;
            int id = player.chest;
            if ((uint)id >= (uint)Main.chest.Length) return null;
            Chest chest = Main.chest[id];
            return ReferenceEquals(chest?.item, items) ? chest : null;
        }

        internal static SlotLayout For(Chest chest) => Owner?.Lookup(chest) ?? default;
        internal static SlotLayout For(Item[] items) => For(Resolve(items, false));
        internal static bool IsMarked(Chest chest, int slot) => For(chest).IsMarked(slot);
        internal static bool IsMarked(Item[] items, int slot) => For(items).IsMarked(slot);
        internal static bool TryToggle(Item[] items, int slot)
        {
            var chest = Resolve(items, true);
            return chest != null && Owner.Change(chest, slot, true);
        }
        internal static void RecordBankPlacement(Item[] items, int slot)
        {
            var chest = Resolve(items, true);
            if (chest != null && ReferenceEquals(chest, Main.LocalPlayer.bank)) Owner.Change(chest, slot, false);
        }
    }
}
