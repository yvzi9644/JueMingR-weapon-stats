using System.Linq;
using HarmonyLib;
using JueMingR.TerrariaHost.Input;
using Terraria;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    internal static class FavoriteChestLifecycle
    {
        private static readonly Harmony harmony = new Harmony("JueMingR.ChestFavorites");
        internal static void Install(HostInputState input)
        {
            FavoriteInputHooks.Install(harmony, input);
            FavoriteTransferHooks.Install(harmony);
            FavoriteCoinHooks.Install(harmony);
            // RemoveChest also runs during world-file housekeeping. Capture an
            // actual object only at the local destroy or authoritative removal.
            harmony.Patch(AccessTools.Method(typeof(Chest), nameof(Chest.DestroyChest)),
                prefix: Hook(nameof(BeforeDestroy)), postfix: Hook(nameof(AfterDestroy)));
            harmony.Patch(AccessTools.Method(typeof(Chest), nameof(Chest.DestroyChestDirect)),
                prefix: Hook(nameof(BeforeDirect)), postfix: Hook(nameof(AfterDirect)));
        }
        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FavoriteChestLifecycle), name);

        internal static void Uninstall()
        {
            FavoriteInputHooks.Uninstall();
            foreach (var method in harmony.GetPatchedMethods().ToArray())
                harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id);
        }
        private static void BeforeDestroy(int __0, int __1, out Chest __state)
        {
            __state = null;
            if (FavoriteSlots.Enabled && Main.netMode == 0 && !Main.gameMenu)
                BeforeDirect(__0, __1, Chest.FindChest(__0, __1), out __state);
        }
        private static void BeforeDirect(int __0, int __1, int __2, out Chest __state)
        {
            __state = null;
            if (!FavoriteSlots.Enabled || Main.netMode == 2 || Main.gameMenu || (uint)__2 >= (uint)Main.chest.Length) return;
            var chest = Main.chest[__2];
            if (chest != null && chest.x == __0 && chest.y == __1 && chest.index == __2) __state = chest;
        }
        private static void AfterDestroy(bool __result, Chest __state)
        {
            if (__result) AfterDirect(__state);
        }
        private static void AfterDirect(Chest __state)
        {
            if (__state != null && Main.chest[__state.index] == null)
                FavoriteSlots.Owner?.Destroyed(__state.x, __state.y);
        }
    }
}
