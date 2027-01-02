using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using JueMingR.TerrariaHost.Companions;
using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.UI;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    internal static class FavoriteInputHooks
    {
        private static HostInputState input;
        private static Player pressedBy;
        private static Chest pressedChest;
        private static Item[] pressedItems;
        private static long pressedMapping, pressedFocus;
        private static int pressedRow;
        private static bool cancelled;

        internal static void Install(Harmony harmony, HostInputState state)
        {
            input = state;
            input.NativeLeftSample = ObserveLeft;
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemSlot), "Handle",
                    new[] { typeof(Item[]), typeof(int), typeof(int), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(FavoriteInputHooks), nameof(BeforeSlot)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(FavoriteInputHooks), nameof(AfterSlot)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ChestUI), "TryPlacingInChest",
                    new[] { typeof(Item[]), typeof(int), typeof(bool), typeof(int) }),
                prefix: new HarmonyMethod(typeof(FavoriteInputHooks), nameof(BeforeShift)),
                postfix: new HarmonyMethod(typeof(FavoriteInputHooks), nameof(AfterShift)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemSlot), "Draw",
                    new[] { typeof(SpriteBatch), typeof(Item[]), typeof(int), typeof(int), typeof(Vector2), typeof(Color) }),
                transpiler: new HarmonyMethod(typeof(FavoriteInputHooks), nameof(SlotDraw)));
        }

        internal static void Uninstall()
        {
            if (input != null) input.NativeLeftSample = null;
            input = null;
            ForgetPress();
        }

        private static void ForgetPress()
        {
            pressedBy = null;
            pressedChest = null;
            pressedItems = null;
            cancelled = false;
        }

        private static bool MayMark() => FavoriteSlots.Enabled && input.CanStartActions &&
            !input.HotkeyPointerOwned && input.NativeLeftAvailable && input.RawMouseLeft &&
            !Main.gameMenu && Main.playerInventory && Main.keyState.IsKeyDown(Main.FavoriteKey) &&
            Main.mouseItem?.IsAir == true && CompanionHooks.CurrentActor == null &&
            CompanionHooks.ConstructionHost?.HasItemGesture != true &&
            !Main.blockInput && !Main.drawingPlayerChat && !Main.editChest && !Main.editSign &&
            !PlayerInput.WritingText && Main.CurrentInputTextTakerOverride == null && !PlayerInput.IgnoreMouseInterface;

        private static Chest Container(Player player)
        {
            int id = player.chest;
            return id == -2 ? player.bank : (uint)id < (uint)Main.chest.Length ? Main.chest[id] : null;
        }

        private static bool SamePress() => input.FocusGeneration == pressedFocus &&
            ReferenceEquals(Main.LocalPlayer, pressedBy) && ReferenceEquals(Container(pressedBy), pressedChest) &&
            ReferenceEquals(pressedChest.item, pressedItems) && ChestUI.StartingRowForDrawing == pressedRow;

        // Frame skip can produce multiple trusted input mappings before one
        // chest Draw. Preserve the initiating chord, not a synthetic new edge.
        // Recheck its ownership after other consumers ran, and latch a veto
        // across a container/focus change until a genuine release.
        private static void ObserveLeft(bool priorEdge)
        {
            if (input.SampleFocused && !input.Hotkeys.IsDown(256)) { ForgetPress(); return; }
            if (input.Hotkeys.IsNew(256))
            {
                ForgetPress();
                if (!MayMark()) return;
                var player = Main.LocalPlayer;
                var chest = player == null ? null : Container(player);
                if (chest?.item == null) return;
                pressedBy = player;
                pressedChest = chest;
                pressedItems = chest.item;
                pressedMapping = input.Mapping;
                pressedFocus = input.FocusGeneration;
                pressedRow = ChestUI.StartingRowForDrawing;
                return;
            }
            if (pressedBy == null || cancelled) return;
            if (input.Mapping == pressedMapping + 1 && !priorEdge || !MayMark() || !SamePress()) cancelled = true;
        }

        private static bool Current(Item[] inv, int context, int slot)
        {
            if (context != 3 && context != 4 || !FavoriteSlots.Enabled || Main.gameMenu || Main.netMode == 2 ||
                inv == null || (uint)slot >= (uint)inv.Length || CompanionHooks.CurrentActor != null) return false;
            var player = Main.LocalPlayer;
            if (player == null) return false;
            int id = player.chest;
            Chest chest = context == 4 ? (id == -2 ? player.bank : null) :
                (uint)id < (uint)Main.chest.Length ? Main.chest[id] : null;
            return ReferenceEquals(chest?.item, inv) && slot < chest.maxItems;
        }

        // Handle is called on the real hovered cell, including scrolled rows.
        // The earlier mapping owns pick/announce and ordinary UI captures.
        // Never set Item.favorited or reserve Alt globally.
        private static void BeforeSlot(Item[] inv, int context, int slot, ref bool allowInteract, out Placement __state)
        {
            __state = default;
            if (!allowInteract || !Main.mouseLeft && !Main.mouseRight || !Current(inv, context, slot)) return;
            if (context == 4 && FavoriteSlots.IsMarked(inv, slot)) __state = new Placement(inv[slot]);
            if (!Main.mouseLeft || !Main.mouseLeftRelease || pressedBy == null || !input.NativeLeftAvailable ||
                Main.mouseItem?.IsAir != true || CompanionHooks.ConstructionHost?.HasItemGesture == true) return;
            bool mark = !cancelled && MayMark() && SamePress() &&
                (input.Mapping != pressedMapping || input.Hotkeys.IsNew(256));
            ForgetPress();

            // A rejected change (e.g. a loading layout) is still a mark
            // gesture. Do not let the same hold pick up a stack instead.
            if (input.Hotkeys.IsNew(256)) input.ClaimUiMousePress(256);
            else input.RetainFailedMousePress(256);
            Main.mouseLeft = Main.mouseLeftRelease = false;
            allowInteract = false;
            if (mark) FavoriteSlots.TryToggle(inv, slot);
        }

        private readonly struct Placement
        {
            private readonly int type, stack;
            private readonly bool observed;
            internal Placement(Item item)
            {
                observed = true;
                type = item?.type ?? 0;
                stack = item?.stack ?? 0;
            }
            internal bool Added(Item item) => observed && item?.IsAir == false &&
                (item.type != type || item.stack > stack);
        }

        // Observe only the successful manual write. Taking some or all coins,
        // receiving change and a cancelled click do not change the preference.
        private static void AfterSlot(Item[] inv, int slot, Placement __state)
        {
            if (inv != null && (uint)slot < (uint)inv.Length && __state.Added(inv[slot]))
                FavoriteSlots.RecordBankPlacement(inv, slot);
        }

        private static void BeforeShift(bool justCheck, out Placement[] __state)
        {
            __state = null;
            if (justCheck || !FavoriteSlots.Enabled || CompanionHooks.CurrentActor != null ||
                Main.LocalPlayer?.chest != -2) return;
            var bank = Main.LocalPlayer.bank;
            var layout = FavoriteSlots.For(bank);
            if (!layout.Ready || !layout.HasMarks) return;
            // A real Shift transfer can fill several stacks and one empty
            // cell. Hover probes never allocate or enumerate the bank.
            __state = new Placement[bank.maxItems];
            for (int i = 0; i < __state.Length; i++)
                if (layout.IsMarked(i)) __state[i] = new Placement(bank.item[i]);
        }

        private static void AfterShift(Placement[] __state)
        {
            if (__state == null || Main.LocalPlayer?.chest != -2) return;
            var items = Main.LocalPlayer.bank.item;
            for (int i = 0; i < __state.Length; i++)
                if (__state[i].Added(items[i])) FavoriteSlots.RecordBankPlacement(items, i);
        }

        // 1.4.6.2: replace only the texture argument of the background
        // Draw, after sorting/gamepad selection and before the item pass.
        private static IEnumerable<CodeInstruction> SlotDraw(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var dim = AccessTools.DeclaredMethod(typeof(ItemSlot), "GetDimSlotForMouseItem");
            int index = code.FindIndex(c => c.Calls(dim));
            for (int i = index + 1; index >= 0 && i + 2 < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ldarg_0 || !code[i+1].IsLdloc() || !code[i+2].IsLdarg(4)) continue;
                code.InsertRange(i+2, new[] {
                    new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_2),
                    new CodeInstruction(OpCodes.Ldarg_3),
                    new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FavoriteInputHooks), nameof(Background)))
                });
                return code;
            }
            throw new InvalidOperationException("ItemSlot.Draw background not found.");
        }

        private static Texture2D Background(Texture2D original, Item[] inv, int context, int slot)
        {
            if (!Current(inv, context, slot)) return original;
            var layout = FavoriteSlots.For(inv);
            if (!layout.Ready || !layout.IsMarked(slot)) return original;
            // Use live assets so a pack reload affects empty and filled slots alike.
            return ReferenceEquals(original, TextureAssets.InventoryBack14.Value)
                ? TextureAssets.InventoryBack17.Value : TextureAssets.InventoryBack10.Value;
        }
    }
}
