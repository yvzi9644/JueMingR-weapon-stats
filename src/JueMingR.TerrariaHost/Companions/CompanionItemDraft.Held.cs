using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionItemDraft
    {
        // A chest is a temporary native endpoint, never a storable player area.
        internal const CompanionInventoryArea WorldChest = (CompanionInventoryArea)(-1);
        private Chest chest;
        private Item[] chestItems;
        private int chestIndex, chestX, chestY;
        private bool placing, deferredExchange;
        internal bool NativeMouse { get; private set; }
        private Item mouseSource, mouseBaseline;
        private Cell trashSource;
        internal bool TookTrash(bool owner) => trashSource != null && trashSource.Owner == owner;
        internal bool MouseCurrent(Item item) => ReferenceEquals(item, mouseSource) && Same(item, mouseBaseline);
        internal bool CanCommit => Cursor.IsAir || NativeMouse || placing && !deferredExchange;

        internal void TakeMouse(Item mouse)
        {
            NativeMouse = true;
            mouseSource = mouse;
            mouseBaseline = mouse.Clone();
            Cursor = mouse.Clone();
            origins.GetOrCreateValue(Cursor).Add(mouse);
        }

        internal static int BankIndex(CompanionInventoryArea area) =>
            -2 - (int)area + (int)CompanionInventoryArea.PiggyBank;

        internal bool BindChest(Item[] array, int slot)
        {
            if (chest != null && array != chestItems)
            {
                foreach (var cell in cells) if (cell.Area == WorldChest) return false;
                chest = null;
            }
            if (chest == null)
            {
                int index = Owner.chest;
                if (index < 0 || index >= Main.chest.Length || Main.chest[index]?.item != array) return false;
                chest = Main.chest[index];
                chestItems = array;
                chestIndex = index;
                chestX = chest.x;
                chestY = chest.y;
            }
            return array == chestItems && ChestCurrent(slot);
        }

        private bool ChestCurrent(int slot) =>
            chest != null && Owner.chest == chestIndex && Owner.chestX == chestX && Owner.chestY == chestY &&
            Main.chest[chestIndex] == chest && chest.item == chestItems && chest.x == chestX && chest.y == chestY &&
            slot >= 0 && slot < chest.maxItems && slot < chestItems.Length;

        private bool Valid(bool owner, CompanionInventoryArea area, int slot) =>
            area == WorldChest ? owner && ChestCurrent(slot) : CompanionItemRules.ValidSlot(Body(owner), area, slot);

        private static bool UsesLoadout(CompanionInventoryArea area) =>
            area == CompanionInventoryArea.Armor || area == CompanionInventoryArea.Dye;

        // The native swap exchanges individual references, not array objects.
        // Move the binding only when the exact original arrived in the other array.
        private void Relocate(Cell cell)
        {
            var body = Body(cell.Owner);
            int stored = cell.Loadout == body.CurrentLoadoutIndex ? -1 : cell.Loadout;
            if (stored == cell.StoredLoadout) return;
            cell.StoredLoadout = stored;
            cell.Array = stored < 0 ? CompanionResources.Items(body, cell.Area) :
                cell.Area == CompanionInventoryArea.Armor ? body.Loadouts[stored].Armor : body.Loadouts[stored].Dye;
        }

        private Cell FirstShare()
        {
            foreach (var cell in cells) if (cell.Reserved > 0) return cell;
            return null;
        }

        internal bool HoldsBank(CompanionInventoryArea bank)
        {
            foreach (var cell in cells) if (!cell.Owner && cell.Area == bank) return true;
            return false;
        }

        // For exact swaps the previous item immediately belongs in the freed
        // source. A split or incompatible return slot keeps only this exchange
        // reversible until the player supplies a legal final location.
        private bool LandSwap(Cell target)
        {
            var source = FirstShare();
            if (source == null || source == target || !source.Preview.IsAir ||
                source.Reserved != target.Preview.stack || source.OwnerTrash || source.Area == WorldChest) return false;
            bool fits = source.StoredLoadout < 0
                ? Accepts(source.Owner, source.Area, source.Slot, Cursor)
                : CompanionItemRules.Accepts(Body(source.Owner), source.Area, source.Slot, Cursor,
                    (area, slot) => source.Array[slot]);
            if (!fits) return false;
            if (CompanionItemRules.EquipmentContext(source.Area, source.Slot) >= 0) Cursor.favorited = false;
            source.Reserved = Cursor.stack;
            placing = true;
            return true;
        }

        // Release the pointed cell's own share first. Otherwise putting a
        // split back on its source could count its remaining reservation twice.
        private void Spend(Cell target, int count, Item next)
        {
            if (NativeMouse || deferredExchange) { Contribute(Cursor, next); return; }
            placing = true;
            if (target != null) SpendFrom(target, ref count, next);
            foreach (var source in cells)
            {
                if (count == 0) break;
                if (source != target) SpendFrom(source, ref count, next);
            }
            if (count != 0) throw new InvalidOperationException("持物数量已变化。");
        }

        private void SpendFrom(Cell cell, ref int count, Item next)
        {
            int used = Math.Min(cell.Reserved, count);
            if (used == 0) return;
            if (next != null) origins.GetOrCreateValue(next).Add(cell.Original);
            count -= used;
            cell.Reserved -= used;
        }

        private Item Actual(Cell cell)
        {
            if (Cursor.IsAir || cell.Reserved == 0) return cell.Preview;
            var value = cell.Preview.IsAir ? Cursor.Clone() : cell.Preview.Clone();
            value.stack = cell.Reserved + (cell.Preview.IsAir ? 0 : cell.Preview.stack);
            if (value.type == cell.Baseline.type && value.prefix == cell.Baseline.prefix)
            {
                value.favorited = cell.Baseline.favorited;
                origins.GetOrCreateValue(value).Add(cell.Original);
            }
            else Contribute(Cursor, value);
            return value;
        }

        // Rebase only the outstanding shares. Previous recipients cease to be
        // dependencies as soon as the real writes have landed.
        internal void ContinueHolding()
        {
            placing = false;
            UsesCompanion = false;
            bool keepChest = false;
            for (int i = cells.Count - 1; i >= 0; i--)
            {
                var cell = cells[i];
                if (cell.Reserved == 0) { cells.RemoveAt(i); continue; }
                UsesCompanion |= !cell.Owner;
                keepChest |= cell.Area == WorldChest;
                cell.Original = cell.OwnerTrash ? Body(cell.Owner).trashItem : cell.Array[cell.Slot];
                cell.Baseline = cell.Original.Clone();
                cell.Preview = Remainder(cell.Original, cell.Reserved);
                if (!cell.Preview.IsAir) origins.GetOrCreateValue(cell.Preview).Add(cell.Original);
            }
            if (!keepChest) { chest = null; chestItems = null; }
            origins.Remove(Cursor);
            foreach (var cell in cells) origins.GetOrCreateValue(Cursor).Add(cell.Original);
        }

        internal bool HasWorldHand(Func<Player, Item[], int, bool> active)
        {
            foreach (var cell in cells)
                if (!cell.Owner && cell.Reserved > 0 && !cell.OwnerTrash && active(Companion, cell.Array, cell.Slot)) return true;
            return false;
        }

        internal bool CompanionHeld
        {
            get
            {
                if (deferredExchange || Cursor.IsAir || NativeMouse) return false;
                int held = 0;
                foreach (var cell in cells)
                {
                    if (cell.Reserved == 0) continue;
                    if (cell.Owner) return false;
                    held += cell.Reserved;
                }
                return held == Cursor.stack;
            }
        }

        internal bool CompleteSource => CompanionHeld && FirstShare().Reserved == Cursor.stack && FirstShare().Preview.IsAir;

        internal bool FirstSource(out CompanionInventoryArea area, out Item[] array, out int slot, out int count)
        {
            var cell = FirstShare();
            area = cell?.Area ?? CompanionInventoryArea.Inventory;
            array = cell?.Array;
            slot = cell?.Slot ?? -1;
            count = cell?.Reserved ?? 0;
            return array != null && CompanionHeld;
        }

        internal void Consume(int count)
        {
            Spend(null, count, null);
            Cursor = Remainder(Cursor, count);
        }

        internal void Replace(Item replacement)
        {
            Contribute(Cursor, replacement);
            Cursor = replacement;
            placing = true;
        }

        // The native hand has already debited its actual source. Never apply a
        // second debit or restore a pre-use snapshot, even on a mismatch.
        internal CompanionItemChange HandResult(Item[] array, int slot, Item before, int used)
        {
            var cell = FirstShare();
            if (cell == null || cell.Array != array || cell.Slot != slot || used < 0 || used > cell.Reserved ||
                !Same(before, cell.Baseline)) return null;
            var after = array[slot];
            if (after == null) return null;
            // Native ChangeItemType mutates one object in place. Its new
            // mode remains in hand. A consumed bucket instead leaves a
            // different product in the slot and ends the old preview.
            if (before.type != after.type && before.stack == 1 && after.stack == 1 &&
                ReferenceEquals(cell.Original, after) && ItemID.Sets.HasItemSwap[before.type] &&
                ItemID.Sets.HasItemSwap[after.type]) Cursor = after.Clone();
            else if ((after.IsAir ? 0 : after.stack) != before.stack - used ||
                !after.IsAir && (after.type != before.type || after.prefix != before.prefix)) Cursor = new Item();
            else
            {
                cell.Reserved -= used;
                Cursor = Remainder(Cursor, used);
            }
            return new CompanionItemChange { Area = cell.Area, Slot = slot, StoredLoadout = cell.StoredLoadout,
                Array = array, Before = cell.Original, After = after, Origins = new HashSet<Item> { cell.Original } };
        }
    }
}
