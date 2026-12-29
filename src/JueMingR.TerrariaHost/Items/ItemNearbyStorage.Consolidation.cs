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
        // Both endpoints use the same receipt proof. A real Add can occur
        // before or after the count write, so compare only once GetItem returns.
        internal sealed class Fragment
        {
            internal Item Item;
            internal int Quantity;
            internal readonly int Type, Maximum;
            internal readonly byte Prefix;
            internal bool Confirmed;
            internal Fragment(Item item)
            {
                Item = item;
                if (item == null) return;
                Quantity = item.stack; Type = item.type; Prefix = item.prefix; Maximum = item.maxStack;
                Confirmed = true;
            }
            internal bool Matches(Item item, int added = 0) =>
                Item != null && ReferenceEquals(Item, item) && !item.IsAir && item.type == Type &&
                item.prefix == Prefix && item.maxStack == Maximum && item.stack == Quantity + added && item.stack <= Maximum;
        }
        internal sealed class Reception
        {
            internal Pending NewFragmentOwner;
            internal Player Player;
            internal Item Input;
            internal ItemSourceHooks.Origin Origin;
            internal List<ReceivedSlot> Slots;
        }
        internal sealed class ReceivedSlot
        {
            internal int Slot, Added;
            internal Fragment Evidence;
        }

        internal Reception BeginReception(Player player, Item input, ItemSourceHooks.Origin origin)
        {
            Pending batch = pending;
            if (batch == null && deferredConsolidations.Count == 0 || input == null ||
                !ReferenceEquals(world.SessionPlayer, player)) return null;
            // Only the actual Store mask can explain a NEW split. A previously
            // proven pair can still receive pickups after either or both replies.
            bool reliable = origin != null && (consolidationRules.StackEnabled || origin.FishingToken != 0);
            Pending owner = null;
            if (reliable && batch != null && !batch.Invalid && ConsolidationIsCurrent(batch) &&
                ReferenceEquals(player, batch.Player) && batch.Request.Session == world.SessionGeneration &&
                input.maxStack > 1 && !input.IsAir)
                for (int i = 0; i < batch.Request.Sources.Count; i++)
                {
                    ItemSlotObservation source = batch.Request.Sources[i];
                    Item old = player.inventory[source.Slot];
                    // Native Receive(5) unlocks before Storage.Update publishes
                    // ownership. During that gap the original Store still blocks fills.
                    bool held = ownership.OwnsStore(batch.Request.Session, source.Slot) &&
                        (player.inventoryChestStack[source.Slot] || batch.Received[i] && batch.RepliedItems[i]?.Matches(old) == true);
                    if (held && old != null && !old.IsAir && old.type == source.Identity.Type && old.prefix == source.Identity.Prefix &&
                        old.maxStack == source.MaximumStack && old.stack < old.maxStack && Item.CanStack(old, input))
                    { owner = batch; break; }
                }
            if (owner == null && batch?.Fragments == null && deferredConsolidations.Count == 0) return null;
            return new Reception { NewFragmentOwner = owner, Player = player, Input = input, Origin = reliable ? origin : null };
        }

        internal void Received(Reception scope, Item[] array, int slot, int added)
        {
            if (scope == null || !ReferenceEquals(array, scope.Player.inventory) || !LegalSlot(slot) || added <= 0) return;
            Item actual = array[slot];
            Fragment evidence = Tracked(pending, scope.Player, slot);
            if (evidence == null)
                foreach (Pending closed in deferredConsolidations)
                {
                    evidence = Tracked(closed, scope.Player, slot);
                    if (evidence != null) break;
                }
            if (evidence == null)
            {
                Pending batch = scope.NewFragmentOwner;
                if (batch == null || !ReferenceEquals(batch, pending) || !ReferenceEquals(actual, scope.Input)) return;
                if (batch.Fragments == null) batch.Fragments = new Fragment[58];
                evidence = batch.Fragments[slot] = new Fragment(actual) { Quantity = 0 };
            }
            // Withdrawal, return or replacement ends this specific endpoint.
            if (scope.Origin == null || !ReferenceEquals(evidence.Item, actual))
            { evidence.Item = null; return; }
            if (scope.Slots == null) scope.Slots = new List<ReceivedSlot>();
            foreach (ReceivedSlot entry in scope.Slots)
                if (entry.Slot == slot) { entry.Added = checked(entry.Added + added); return; }
            scope.Slots.Add(new ReceivedSlot { Slot = slot, Evidence = evidence, Added = added });
        }

        private Fragment Tracked(Pending batch, Player player, int slot)
        {
            if (batch?.Fragments == null || batch.Invalid || !ReferenceEquals(batch.Player, player) ||
                batch.Request.Session != world.SessionGeneration || !ConsolidationIsCurrent(batch)) return null;
            if (batch.Fragments[slot]?.Item != null) return batch.Fragments[slot];
            for (int i = 0; i < batch.RepliedItems.Length; i++)
                if (batch.Request.Sources[i].Slot == slot && batch.Remaining[i] > 0 && batch.RepliedItems[i]?.Item != null)
                    return batch.RepliedItems[i];
            return null;
        }

        internal void EndReception(Reception scope, bool returned)
        {
            if (scope?.Slots == null) return;
            foreach (ReceivedSlot received in scope.Slots)
            {
                Item actual = scope.Player.inventory[received.Slot];
                Fragment evidence = received.Evidence;
                if (!returned || !evidence.Matches(actual, received.Added) || !Item.CanStack(actual, scope.Input))
                { evidence.Item = null; continue; }
                evidence.Quantity = actual.stack;
                evidence.Confirmed = false;
                if (scope.Origin.Receipts == null) scope.Origin.Receipts = new List<Fragment>();
                scope.Origin.Receipts.Add(evidence);
            }
        }
        internal void ConfirmReception(ItemSourceHooks.Origin origin, bool completed)
        {
            if (origin.Receipts == null) return;
            foreach (Fragment evidence in origin.Receipts)
                if (completed) evidence.Confirmed = true; else evidence.Item = null;
        }
        internal void RetireReception(Item[] array, int slot)
        {
            if (!LegalSlot(slot)) return;
            RetireEndpoint(pending, array, slot);
            foreach (Pending closed in deferredConsolidations) RetireEndpoint(closed, array, slot);
        }
        private static void RetireEndpoint(Pending batch, Item[] array, int slot)
        {
            if (batch == null || !ReferenceEquals(array, batch.Player.inventory)) return;
            if (batch.Fragments != null) batch.Fragments[slot] = null;
            for (int i = 0; i < batch.Request.Sources.Count; i++)
                if (batch.Request.Sources[i].Slot == slot && batch.Received[i] && !batch.Invalid) batch.RepliedItems[i] = null;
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
                    if ((slots & (1UL << i)) != 0 && closed.Fragments[i]?.Item != null) return true;
                for (int i = 0; i < closed.Request.Sources.Count; i++)
                    if ((slots & (1UL << closed.Request.Sources[i].Slot)) != 0 && closed.RepliedItems[i]?.Item != null && closed.Remaining[i] > 0) return true;
            }
            return false;
        }

        private void UpdateConsolidations()
        {
            if (deferredConsolidations.Count == 0) return;
            // A frame-skip return may process the reply without a world
            // step. Neither age nor a fixed retry phase belongs to that clock.
            bool admitted = world.CanStartActions && !world.Busy;
            if (admitted) world.RefreshManualRelease();
            for (int i = 0; i < deferredConsolidations.Count;)
            {
                Pending closed = deferredConsolidations[i];
                // Check the rule epoch before any retry, even while protected.
                // Retiring the local evidence cannot undo a sealed Store result.
                if (!ConsolidationIsCurrent(closed) || Main.netMode != 1 || !ReferenceEquals(world.Player, closed.Player) ||
                    closed.Request.Session != world.SessionGeneration || unchecked(Main.GameUpdateCount - closed.ConsolidationStarted) >= 600 ||
                    admitted && !TryConsolidate(closed))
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
                    if (fragment.Confirmed && fragment.Matches(item) && !item.favorited && !ReferenceEquals(item, Main.mouseItem))
                        for (int i = 0; i < batch.Request.Sources.Count && !item.IsAir; i++)
                        {
                            int targetSlot = batch.Request.Sources[i].Slot;
                            Item target = player.inventory[targetSlot];
                            Fragment replied = batch.RepliedItems[i];
                            if (targetSlot == slot || replied == null || !replied.Confirmed || !replied.Matches(target) ||
                                target.favorited || ReferenceEquals(target, Main.mouseItem) ||
                                target.maxStack != batch.Request.Sources[i].MaximumStack || target.stack >= target.maxStack ||
                                item.stack > item.maxStack || ReferenceEquals(item, target) || !Item.CanStack(target, item)) continue;
                            if (world.IsProtected(player, target, targetSlot) || world.IsProtected(player, item, slot))
                            { waiting = true; continue; }
                            ItemSlotObservation beforeSource = world.ObserveSlot(slot), beforeTarget = world.ObserveSlot(targetSlot);
                            int moved = Math.Min(target.maxStack - target.stack, item.stack);
                            target.stack += moved; item.stack -= moved;
                            // This is an actual local transfer after settlement,
                            // not evidence of a destination chosen by the server.
                            // Publish it before retiring the donor or remapping
                            // any earlier fishing / pickup opportunities.
                            if (world.HasRetry)
                            {
                                world.Transfer(item, target);
                                if (item.stack == 0) world.Held(item);
                            }
                            fragment.Quantity = item.stack;
                            if (item.stack == 0) item.TurnToAir();
                            replied.Quantity = target.stack;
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
