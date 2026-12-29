using System;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.GameInput;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Companions
{
    internal static partial class CompanionHooks
    {
        private static void InstallHeldSlots() =>
            Patch(typeof(ItemSlot), nameof(ItemSlot.Handle), nameof(HeldSlotBefore),
                args: new[] { typeof(Item[]), typeof(int), typeof(int), typeof(bool) });

        // Both native Handle overloads pass this point before LeftClick,
        // OverrideLeftClick and RightClick. Keep the native hover pass alive.
        private static void HeldSlotBefore(Item[] inv, int context, int slot, ref bool allowInteract)
        {
            if (!allowInteract || host == null || CurrentActor != null || !host.HasItemGesture ||
                !Main.mouseLeft && !Main.mouseRight) return;
            if (host.HeldSlotOccupied && !(host.ReforgeSlotOccupied && context == 5)) return;
            allowInteract = false;
            try { host.HandleHeldSlot(inv, context, slot); }
            catch (Exception) { host.CancelItemGesture(); host.ReportHeldSlotFailure(); }
        }
    }

    internal sealed partial class HostCompanions
    {
        internal void ReportHeldSlotFailure() => Feedback = "交接中断，请核对双方物品。";

        internal void HandleHeldSlot(Item[] inv, int context, int slot)
        {
            bool left = Main.mouseLeft && Main.mouseLeftRelease;
            bool right = !left && Main.mouseRight;
            if (!left && !right || !CanClaimNativeSlot(right) || !Main.playerInventory ||
                Main.blockInput || Main.drawingPlayerChat || PlayerInput.WritingText || Main.editChest || Main.editSign ||
                Main.CurrentInputTextTakerOverride != null || PlayerInput.IgnoreMouseInterface ||
                !ValidateItemGesture() || itemDraft == null || owner.itemAnimation > 0 || left && owner.itemTime > 0 ||
                inv == null || slot < 0 || slot >= inv.Length) return;
            ClaimNativeSlot(right);
            if (context == 15 || context == 5)
            {
                HeldServiceSlot?.Invoke(context, slot, right);
                return;
            }
            if (right && Main.stackSplit > 1) return;
            CompanionInventoryArea area;
            if (inv == owner.inventory && context >= 0 && context <= 2) area = CompanionInventoryArea.Inventory;
            else if (inv == owner.armor && context >= 8 && context <= 11) area = CompanionInventoryArea.Armor;
            else if (inv == owner.dye && context == 12) area = CompanionInventoryArea.Dye;
            else if (inv == owner.miscEquips && context >= 16 && context <= 20) area = CompanionInventoryArea.Misc;
            else if (inv == owner.miscDyes && context == 33) area = CompanionInventoryArea.MiscDye;
            else if (context == 6 && slot == 0 && inv[0] == owner.trashItem) area = CompanionInventoryArea.Trash;
            else if (context == 3 && ChangingHeldChest())
            {
                Feedback = unchecked((int)(Main.GameUpdateCount - openingChestDeadline)) < 0 ?
                    "正在换箱，请等新箱打开后再放。" : "换箱未确认，请关闭原箱再打开。";
                return;
            }
            else if (context == 3 && heldChest != null)
            { Feedback = "正在确认上次交接，请稍后再放。"; return; }
            else if (context == 3 && itemDraft.BindChest(inv, slot)) area = CompanionItemDraft.WorldChest;
            else if ((context == 4 || context == 32) && owner.chest <= -2 && owner.chest >= -5)
            {
                area = (CompanionInventoryArea)((int)CompanionInventoryArea.PiggyBank - owner.chest - 2);
                if (inv != CompanionResources.Items(owner, area)) return;
            }
            else return;
            if (right && !Item.CanStack(inv[slot], itemDraft.Cursor)) return;
            if (!ApplyItemGesture(itemDraft.Profile, true, area, slot,
                right ? CompanionItemGesture.Right : CompanionItemGesture.Left,
                right ? Main.superFastStack + 1 : 1)) return;
            // Handle(ref Item) unconditionally copies singleSlotArray back.
            if (area == CompanionInventoryArea.Trash) inv[0] = owner.trashItem;
            if (right) ItemSlot.RefreshStackSplitCooldown();
        }
    }
}
