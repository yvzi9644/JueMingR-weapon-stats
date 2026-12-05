using System;
using System.Collections.Generic;
using System.Threading;
using JueMingR.Features.Items;
using JueMingR.Platform.Items;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Items
{
    internal sealed partial class ItemNearbyStorage
    {
        // A closed batch keeps only its original pickup/target evidence. It
        // cannot hold manual input or a Store lease while waiting to consolidate.
        private readonly List<Pending> deferredConsolidations = new List<Pending>();
        internal Action<long, ItemSlotObservation, ItemSlotObservation, ItemSlotObservation, ItemSlotObservation, ulong> Consolidated;
        internal Func<bool> CanConsolidate;
        private ItemAutomationSettings consolidationRules = ItemAutomationSettings.Default;
        private long consolidationRevision;

        internal void ConfigureConsolidation(ItemAutomationSettings settings)
        {
            lock (receiptGate)
            {
                // An accepted rule change cancels local plans, not Store or its
                // receipts. An off/on round trip cannot revive the same plan.
                if (consolidationRules.HasSameAutomationRules(settings)) return;
                consolidationRules = settings;
                consolidationRevision++;
            }
        }

        private bool ConsolidationIsCurrent(Pending batch)
        {
            return batch.ConsolidationRevision == consolidationRevision && CanConsolidate?.Invoke() != false;
        }

        internal bool HasPendingReception
        {
            get
            {
                Pending batch = pending;
                return batch != null && !batch.Invalid && consolidationRules.StackEnabled && ConsolidationIsCurrent(batch);
            }
        }
        internal sealed class Fragment
        {
            internal Item Item;
            internal int Quantity, Type, Maximum;
            internal byte Prefix;
            internal object Origin;
        }
        internal sealed class Reception
        {
            internal Pending Batch;
            internal Item Input;
            internal object Origin;
            internal bool Eligible;
            internal List<ReceivedSlot> Slots;
        }
        internal sealed class ReceivedSlot
        {
            internal int Slot, Added;
            internal Item Item;
            internal Fragment Previous;
        }
        internal Reception BeginReception(Player player, Item input, object origin)
        {
            Pending batch = pending;
            if (batch == null || batch.Invalid || !ConsolidationIsCurrent(batch) || !ReferenceEquals(player, batch.Player) || batch.Request.Session != world.SessionGeneration ||
                !ReferenceEquals(world.SessionPlayer, player) || input == null) return null;
            bool eligible = false;
            // A real fishing product can use its independent policy while
            // ordinary stacking is off. An ordinary origin never inherits it.
            bool admittedOrigin = origin != null && (consolidationRules.StackEnabled || origin is ItemSourceHooks.Origin fishing && fishing.FishingToken != 0);
            if (admittedOrigin && input.maxStack > 1 && !input.IsAir)
                for (int i = 0; i < batch.Request.Sources.Count; i++)
                {
                    ItemSlotObservation source = batch.Request.Sources[i];
                    Item old = player.inventory[source.Slot];
                    // Native Receive(5) unlocks before Storage.Update seals the
                    // batch. Its Store source ownership survives that gap (and
                    // a timed-out wait); no foreign Use/Recovery mask qualifies.
                    bool held = ownership.OwnsStore(batch.Request.Session, source.Slot) &&
                        (player.inventoryChestStack[source.Slot] || batch.Received[i] && ReferenceEquals(old, batch.RepliedItems[i]) &&
                            old != null && old.stack == batch.Remaining[i] && old.stack <= source.Stack);
                    if (held && old != null && !old.IsAir && old.type == source.Identity.Type && old.prefix == source.Identity.Prefix &&
                        old.maxStack == source.MaximumStack && old.stack < old.maxStack && Item.CanStack(old, input))
                    { eligible = true; break; }
                }
            // A foreign GetItem still observes touched tracked slots so a
            // withdrawal or automatic return cannot inherit pickup evidence.
            if (!eligible && batch.Fragments == null) return null;
            return new Reception { Batch = batch, Input = input, Origin = origin, Eligible = eligible };
        }
        internal void Received(Reception scope, Item[] array, int slot, int added)
        {
            if (scope == null || !ReferenceEquals(scope.Batch, pending) || !ReferenceEquals(array, scope.Batch.Player.inventory) ||
                !LegalSlot(slot) || added <= 0) return;
            Pending batch = scope.Batch;
            Fragment previous = batch.Fragments == null ? null : batch.Fragments[slot];
            if (!scope.Eligible)
            { if (previous != null) batch.Fragments[slot] = null; return; }
            Item actual = array[slot];
            if (previous == null && !ReferenceEquals(actual, scope.Input)) return;
            if (scope.Slots == null) scope.Slots = new List<ReceivedSlot>();
            foreach (ReceivedSlot entry in scope.Slots)
                if (entry.Slot == slot) { entry.Added = checked(entry.Added + added); return; }
            scope.Slots.Add(new ReceivedSlot { Slot = slot, Item = actual, Previous = previous, Added = added });
        }
        internal void EndReception(Reception scope, bool returned)
        {
            if (scope == null || !ReferenceEquals(scope.Batch, pending) || scope.Slots == null) return;
            Pending batch = scope.Batch;
            foreach (ReceivedSlot received in scope.Slots)
            {
                Item actual = batch.Player.inventory[received.Slot];
                Fragment old = received.Previous;
                bool valid = returned && ReferenceEquals(actual, received.Item) && actual != null && !actual.IsAir && actual.maxStack > 1 &&
                    actual.type == scope.Input.type && actual.prefix == scope.Input.prefix && actual.stack == checked((old == null ? 0 : old.Quantity) + received.Added) &&
                    (old == null || ReferenceEquals(old.Item, actual) && old.Type == actual.type && old.Prefix == actual.prefix && old.Maximum == actual.maxStack);
                if (batch.Fragments == null) { if (!valid) continue; batch.Fragments = new Fragment[58]; }
                batch.Fragments[received.Slot] = valid ? new Fragment { Item = actual, Quantity = actual.stack, Type = actual.type,
                    Prefix = actual.prefix, Maximum = actual.maxStack, Origin = scope.Origin } : null;
            }
        }
        internal void ConfirmReception(object origin, bool completed)
        {
            Pending batch = pending;
            if (batch?.Fragments == null) return;
            for (int i = 0; i < batch.Fragments.Length; i++)
            {
                Fragment fragment = batch.Fragments[i];
                if (fragment == null || !ReferenceEquals(fragment.Origin, origin)) continue;
                if (completed) fragment.Origin = null; else batch.Fragments[i] = null;
            }
        }
        internal void RetireReception(Item[] array, int slot)
        {
            if (!LegalSlot(slot)) return;
            Pending batch = pending;
            if (batch?.Fragments != null && ReferenceEquals(array, batch.Player.inventory)) batch.Fragments[slot] = null;
            foreach (Pending closed in deferredConsolidations)
            {
                if (!ReferenceEquals(array, closed.Player.inventory)) continue;
                closed.Fragments[slot] = null;
                for (int i = 0; i < closed.Request.Sources.Count; i++)
                    if (closed.Request.Sources[i].Slot == slot) closed.RepliedItems[i] = null;
            }
        }
        internal void DiscardReceptions()
        {
            if (pending != null) pending.Fragments = null;
            deferredConsolidations.Clear();
        }
        private static bool LegalSlot(int slot) { return slot >= 0 && slot < 50 || slot >= 54 && slot < 58; }

        private bool ConsolidationOverlaps(ulong slots)
        {
            foreach (Pending closed in deferredConsolidations)
            {
                if (!ConsolidationIsCurrent(closed)) continue;
                for (int i = 0; i < closed.Fragments.Length; i++)
                    if ((slots & (1UL << i)) != 0 && closed.Fragments[i] != null) return true;
                for (int i = 0; i < closed.Request.Sources.Count; i++)
                    if ((slots & (1UL << closed.Request.Sources[i].Slot)) != 0 && closed.RepliedItems[i] != null && closed.Remaining[i] > 0) return true;
            }
            return false;
        }

        private void UpdateConsolidations()
        {
            if (deferredConsolidations.Count == 0) return;
            world.RefreshManualRelease();
            for (int i = 0; i < deferredConsolidations.Count;)
            {
                Pending closed = deferredConsolidations[i];
                // Check the rule epoch before any retry, even while protected.
                // Retiring the local evidence cannot undo a sealed Store result.
                if (!ConsolidationIsCurrent(closed) || Main.netMode != 1 || !ReferenceEquals(world.Player, closed.Player) ||
                    closed.Request.Session != world.SessionGeneration || Tick - closed.ConsolidationStarted >= 600 ||
                    Tick >= closed.NextConsolidation && !TryConsolidate(closed))
                {
                    deferredConsolidations.RemoveAt(i);
                    // An overlapping opportunity can now be reconsidered.
                    world.InvalidateObservation();
                }
                else i++;
            }
        }

        private bool TryConsolidate(Pending batch)
        {
            // Each retry is limited to this batch's recorded slots. No native
            // inventory scan or network retry runs while a guard remains busy.
            batch.NextConsolidation = Tick + 6;
            if (!world.CanStartActions || world.Busy) return true;
            Player player = batch.Player;
            ulong changed = 0;
            bool deferred = false;
            object saveLock = nativeStack.PlayerSaveLock;
            // Update owns receiptGate. Never wait for a native save with that
            // gate held; publish network changes only after releasing IOLock.
            if (!Monitor.TryEnter(saveLock)) return true;
            try
            {
                for (int slot = 0; slot < batch.Fragments.Length; slot++)
                {
                    Fragment fragment = batch.Fragments[slot];
                    if (fragment == null) continue;
                    Item item = player.inventory[slot];
                    bool waiting = false;
                    if (fragment.Origin == null && item != null && ReferenceEquals(item, fragment.Item) && !item.favorited && !ReferenceEquals(item, Main.mouseItem) &&
                        item.type == fragment.Type && item.prefix == fragment.Prefix && item.stack == fragment.Quantity && item.maxStack == fragment.Maximum)
                        for (int i = 0; i < batch.Request.Sources.Count && !item.IsAir; i++)
                        {
                            int targetSlot = batch.Request.Sources[i].Slot;
                            Item target = player.inventory[targetSlot];
                            if (targetSlot == slot || target == null || !ReferenceEquals(target, batch.RepliedItems[i]) || target.IsAir ||
                                target.favorited || ReferenceEquals(target, Main.mouseItem) || target.stack != batch.Remaining[i] ||
                                target.maxStack != batch.Request.Sources[i].MaximumStack || target.stack >= target.maxStack ||
                                item.stack > item.maxStack || ReferenceEquals(item, target) || !Item.CanStack(target, item)) continue;
                            if (world.IsProtected(player, target, targetSlot) || world.IsProtected(player, item, slot))
                            { waiting = true; continue; }
                            ItemSlotObservation beforeSource = world.ObserveSlot(slot), beforeTarget = world.ObserveSlot(targetSlot);
                            int moved = Math.Min(target.maxStack - target.stack, item.stack);
                            target.stack += moved; item.stack -= moved;
                            fragment.Quantity = item.stack;
                            if (item.stack == 0) item.TurnToAir();
                            batch.Remaining[i] = target.stack;
                            changed |= (1UL << slot) | (1UL << targetSlot);
                            world.InvalidateObservation();
                            Consolidated?.Invoke(batch.Request.Session, beforeSource, beforeTarget, world.ObserveSlot(slot), world.ObserveSlot(targetSlot), Tick);
                        }
                    if (waiting && !item.IsAir) deferred = true;
                    else batch.Fragments[slot] = null;
                }
            }
            finally
            {
                Monitor.Exit(saveLock);
                // Even if publication fails, a changed pair is current fact.
                for (int slot = 0; slot < 58 && changed != 0 && Main.netMode == 1; slot++)
                    if ((changed & (1UL << slot)) != 0)
                        NetMessage.SendData(5, -1, -1, null, player.whoAmI, PlayerItemSlotID.Inventory0 + slot);
            }
            return deferred;
        }
    }
}
