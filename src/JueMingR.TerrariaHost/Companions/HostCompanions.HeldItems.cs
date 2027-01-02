using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.ChestFavorites;
using JueMingR.TerrariaHost.CoinDeposit;
using Terraria;
using Terraria.ID;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal bool ReforgeSlotOccupied { get; set; }
        internal bool HeldSlotOccupied => ResearchSlotOccupied || ReforgeSlotOccupied;
        internal Func<int, int, bool, bool> HeldServiceSlot { get; set; }

        internal bool TryHeldItem(out Actor actor, out Item item)
        {
            actor = null;
            item = null;
            var draft = itemDraft;
            if (draft == null || !draft.CompanionHeld || !ValidateItemGesture() ||
                draft.HasWorldHand(IsWorldHandSource) || !actors.TryGetValue(draft.Profile, out actor)) return false;
            item = draft.Cursor;
            return true;
        }

        private bool TryHeldSource(out Actor actor, out CompanionInventoryArea area, out Item[] array, out int slot, out int count)
        {
            actor = null;
            area = CompanionInventoryArea.Inventory;
            array = null;
            slot = -1;
            count = 0;
            return !HeldSlotOccupied && itemDraft != null && ValidateItemGesture() &&
                itemDraft.FirstSource(out area, out array, out slot, out count) &&
                actors.TryGetValue(itemDraft.Profile, out actor);
        }

        internal bool CanReplaceHeldItem(Actor actor, Item item) =>
            TryHeldItem(out var current, out var cursor) && current == actor && ReferenceEquals(cursor, item) &&
            itemDraft.CompleteSource;

        internal bool ReplaceHeldItem(Actor actor, Item item, Item replacement, Func<bool> beforeApply = null, bool deferCapture = false)
        {
            if (!CanReplaceHeldItem(actor, item) || replacement == null || replacement.type != item.type ||
                replacement.stack != item.stack) return false;
            itemDraft.Replace(replacement.Clone());
            ItemGestureRevision++;
            return CommitHeldItems(actor, "", beforeApply, deferCapture);
        }

        internal bool ConsumeHeldItem(Actor actor, Item item, int count, Func<bool> beforeApply = null)
        {
            if (!TryHeldItem(out var current, out var cursor) || current != actor || !ReferenceEquals(cursor, item) ||
                count <= 0 || count > cursor.stack) return false;
            itemDraft.Consume(count);
            ItemGestureRevision++;
            return CommitHeldItems(actor, "", beforeApply);
        }

        private void HeldSourceUsed(Actor actor, Item[] array, int slot, Item before, int consumed)
        {
            if (itemDraft == null || itemDraft.Companion != actor.Body || itemDraft.Generation != actor.Generation) return;
            var change = itemDraft.HandResult(array, slot, before, consumed);
            if (change == null) { CancelItemGesture(); return; }
            if (consumed == 0 && ReferenceEquals(change.Before, change.After) && !before.IsNetStateDifferent(change.After)) return;
            ItemGestureRevision++;
            if (itemDraft.Cursor.IsAir) CancelItemGesture();
            else itemDraft.ContinueHolding();
            // Keep the live body authoritative; continuous fire must not
            // serialize a character file on every shot.
            actor.Dirty = true;
            if (change.Area == CompanionInventoryArea.Inventory &&
                (before.type == ItemID.VoidLens || change.After.type == ItemID.VoidLens))
                CompanionHooks.RefreshVoidPickup(actor.Body);
            InvalidateItemSources(actor);
            if (Main.netMode == 1)
                QueueItemSync(actor.Body, actor, change.StoredLoadout >= 0
                    ? StoredLoadoutNetworkSlot(change.Area, change.StoredLoadout, slot) : NetworkSlot(change.Area, slot));
        }

        private void ObserveHeldPlacements(List<CompanionItemChange> changes)
        {
            // A split swap may first land on the third click, in a different
            // window. Only the committed owner cells describe that operation.
            // Neither a projected exchange nor its cancellation reaches here.
            foreach (var source in changes)
            {
                if (!source.Owner || !source.WorldChest && !CompanionResources.IsBank(source.Area)) continue;
                Item before = source.Before, after = source.After;
                if (source.Area == CompanionInventoryArea.PiggyBank && !after.IsAir &&
                    (before?.type != after.type || before.stack < after.stack))
                    FavoriteSlots.RecordBankPlacement(source.Array, source.Slot);
                if (before == null || before.IsAir || !before.IsACoin) continue;
                int removed = before.stack - (after.type == before.type ? after.stack : 0);
                if (removed <= 0) continue;

                // A real deposit from the AI, or coins sent back to the AI,
                // are not withdrawals. Follow this specific debited stack to
                // a growing local wallet cell, even in a denomination swap.
                foreach (var target in changes)
                {
                    if (!target.Owner || target.Array != owner.inventory || target.Slot >= 58 ||
                        target.After.type != before.type || target.Origins?.Contains(before) != true) continue;
                    int gained = target.After.stack - (target.Before?.type == before.type ? target.Before.stack : 0);
                    if (gained <= 0) continue;
                    CoinWithdrawalHooks.RecordHeldWithdrawal(owner, source.Array, before.type, Math.Min(removed, gained));
                    break;
                }
            }
        }

        private bool CommitHeldItems(Actor actor, string message, Func<bool> beforeApply = null, bool deferCapture = false,
            Func<List<CompanionItemChange>, bool> beforeChanges = null)
        {
            var draft = itemDraft;
            var mouse = Main.mouseItem;
            if (!draft.TryPrepare(out var changes) ||
                (draft.NativeMouse ? !ItemOwnerCurrent() || !draft.MouseCurrent(mouse) ||
                    draft.UsesCompanion && (!ItemActorCurrent(draft.Profile, actor) || actor.Body != draft.Companion ||
                    actor.Generation != draft.Generation) : !ValidateItemGesture()))
            { CancelItemGesture(); return Result(false, "物品已变化，请重新拿取。"); }

            CompanionItemChange trash = null;
            foreach (var change in changes)
                if (change.OwnerTrash && !change.After.IsAir && !draft.TookTrash(change.Owner)) trash = change;
            Item incoming = trash?.After.DeepClone();
            // The real native cursor is already debited from its source.
            // Only update slot 58 if it was actually mirroring that cursor.
            bool mirrored = draft.NativeMouse && owner.inventory[58] != null && !owner.inventory[58].IsNetStateDifferent(mouse);
            var mirror = mirrored ? draft.Cursor.Clone() : null;
            if (!PrepareHeldChest(actor, changes, out var receipt) || !draft.Validate() ||
                draft.NativeMouse && !draft.MouseCurrent(Main.mouseItem))
            { CancelItemGesture(); return Result(false, "交接条件已变化，请核对物品。"); }
            try
            {
                if (beforeApply != null && !beforeApply() || beforeChanges != null && !beforeChanges(changes))
                { CancelItemGesture(); return Result(false, "请求未发出，物品已保留。"); }
            }
            catch
            {
                // The caller owns the external outcome. Never keep a staged
                // debit that a subsequent click could commit a second time.
                CancelItemGesture();
                throw;
            }
            foreach (var change in changes) change.Apply();
            if (draft.NativeMouse)
            {
                Main.mouseItem = draft.Cursor;
                if (mirrored) owner.inventory[58] = mirror;
            }
            if (draft.NativeMouse || draft.Cursor.IsAir) CancelItemGesture();
            else draft.ContinueHolding();

            ObserveHeldPlacements(changes);
            if (receipt != null) SendHeldChest(receipt);
            bool result = FinishItemCommit(actor, changes, receipt == null ? message : "正在确认箱内物品。", deferCapture: deferCapture);
            if (trash != null)
            {
                try
                {
                    var old = trash.Before;
                    if (trash.Owner)
                    {
                        researchTrash(ref incoming, true);
                        researchTrash(ref old, false);
                        ItemSlot.AnnounceTransfer(new ItemSlot.ItemTransferInfo(trash.After, 21, 6));
                    }
                    else ResearchCompanionTrash(actor, incoming, old);
                }
                catch (Exception) { Feedback = "已丢入垃圾桶，研究结果尚未确认。"; }
            }
            return result;
        }
    }
}
