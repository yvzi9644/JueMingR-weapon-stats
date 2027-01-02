using Terraria;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    // This source-linked fixture has no chest-layout owner. Mirror only
    // FavoriteSlots.For's uninstalled result and the hotkey hint identity.
    // InventoryStackingCpu exercises real marks, capacity and native writes.
    internal static class FavoriteSlots
    {
        internal const string ActionId = "items.chest-favorites.toggle";
        internal static UnmarkedLayout For(Chest chest) => default;
        internal readonly struct UnmarkedLayout
        {
            internal bool IsMarked(int slot) => false;
        }
    }
}
