using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Items;
using JueMingR.TerrariaHost.Fishing;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal sealed class CompanionFishStorage
        {
            internal readonly List<FishSource> Queued = new List<FishSource>();
            internal FishSource[] Pending;
            internal FishSource[] TaskObserved;
            internal Dictionary<int, FishSource> ManualSources;
            internal readonly Dictionary<int, uint> CapacityBackoff = new Dictionary<int, uint>();
            internal CompanionConnection Connection;
            internal Player Body;
            internal CompanionProfile ProtectedRevision;
            internal ulong HeldSlots;
            internal long Session, Activation;
            internal int ActorSlot, Mode, TaskFish = -1, Moved;
            internal uint NextTaskRead;
            internal Vector2 RequestPosition, CapacityPosition;
            internal uint RequestedAt;
            internal bool Sent, StopBeforeSend;
            internal void CancelQueued()
            {
                Queued.Clear();
                if (Pending != null && !Sent) StopBeforeSend = true;
            }
        }

        internal sealed class FishSource
        {
            internal int Slot, Type, Prefix, Stack;
            internal Item Item;
        }

        internal sealed class FishingGrant
        {
            internal Actor Actor;
            internal TaskExecution Attempt;
            internal TaskFish AttemptTally;
            internal CompanionBobber ProductSource;
            internal int Type, Prefix, Mode;
            internal int BeforeTaskInventory, Accepted;
            internal Item Overflow;
            internal long Generation;
            internal bool Produced, Settled;
        }

        private Player fishStorageClientSnapshot;

        private const uint FishStorageWaitTicks = 600;
        private static bool FishingStorageAwaiting(Actor a) => a.FishingLine.Storage?.Pending != null;
        private static bool FishDepositSubmitted(Actor a) => a.FishingLine.Storage?.Sent == true;

        private static ulong FishingStorageHeldSlots(Actor a)
        {
            var state = a.FishingLine.Storage;
            return state?.Pending != null && ReferenceEquals(state.Body, a.Body) ? state.HeldSlots : 0;
        }

        private bool FishDepositCanStillReply(Actor a)
        {
            var state = a.FishingLine.Storage;
            return state?.Sent == true && FishDepositContextCurrent(a, state) && (state.Connection.Finished ?
                !state.Connection.FinishedAndDrained : Main.GameUpdateCount - state.RequestedAt < FishStorageWaitTicks);
        }

        private static ulong FishingDepositEvidence(Actor a) => FishDepositSubmitted(a) ? FishingStorageHeldSlots(a) : 0;

        private static void RetireDroppedFishStorage(Actor a)
        {
            var state = a.FishingLine.Storage;
            if (state?.Pending == null) return;
            // The server handles its own death drops after the submitted
            // quick-stack. A late pre-death 5 cannot resurrect them locally;
            // keep durable uncertainty for any slot not actually confirmed.
            foreach (var entry in state.Pending)
                if ((state.HeldSlots & (1UL << entry.Slot)) != 0) a.Body.inventoryChestStack[entry.Slot] = false;
            ClearFishDeposit(state);
        }

        internal FishingGrant BeforeFishingGrant(Actor a, Projectile bobber, int type)
        {
            int mode = a.Preferences.Fishing.StoreMode;
            var line = a.FishingLine;
            if (Main.ServerSideCharacter || !line.PullReceived || !FishingActivityOwns(a, bobber, out var tracked) || !tracked.Pullable ||
                tracked.ProductObserved ||
                !FishingObservation.Live(tracked.Body, a.Body) || type <= 0 || type >= ItemID.Count ||
                type >= ItemID.CopperCoin && type <= ItemID.PlatinumCoin)
                return null;
            var tally = line.PullTally;
            int prior = tally != null && (tally.Type == 0 || tally.Type == type) ? CountTaskInventory(a, type) : -1;
            if (mode == 2 && ActorQuestType(a) != type) mode = 0;
            if (mode == 0 && prior < 0) return null;
            return new FishingGrant
            {
                Actor = a, Type = type, Mode = mode, Generation = a.Generation, BeforeTaskInventory = prior,
                Attempt = prior >= 0 ? line.PullAttempt : null, AttemptTally = prior >= 0 ? tally : null, ProductSource = tracked
            };
        }

        internal void FinishFishingGrant(FishingGrant grant)
        {
            if (grant == null || !grant.Produced || grant.Settled) return;
            grant.Settled = true;
            grant.ProductSource.ProductObserved = true;
            var a = grant.Actor;
            RecordTaskCatch(grant);
            var line = a.FishingLine;
            if (line.PullAttempt != null && ReferenceEquals(line.PullAttempt, grant.Attempt))
            {
                // The native bobber can remain active through the end of
                // this update. A fully observed reel is already settled.
                bool pending = false;
                foreach (var tracked in line.Bobbers)
                    if (tracked.Pullable && !tracked.ProductObserved && FishingObservation.Live(tracked.Body, a.Body) &&
                        tracked.Body.Projectile.ai[0] >= 1)
                    { pending = true; break; }
                line.PullAttempt.Job.FishingPullPending = pending;
            }
            if (a.Closing || grant.Generation != a.Generation) return;
            a.Dirty = true;
            if (grant.Mode == 0 || grant.Mode != a.Preferences.Fishing.StoreMode) return;
            if (line.Storage == null) line.Storage = new CompanionFishStorage();
            var state = line.Storage;
            if (state.Mode != grant.Mode) { state.CancelQueued(); state.Mode = grant.Mode; }
            for (int slot = 0; slot < 50; slot++)
            {
                Item item = a.Body.inventory[slot];
                if (item == null || item.IsAir || item.type != grant.Type || item.prefix != grant.Prefix ||
                    !CanStoreFishSource(a, slot)) continue;
                // Match the human all-catch rule: an actual native product,
                // even one that overflowed, permits current matching stacks.
                // A later pickup or replacement cannot join that opportunity.
                state.Queued.RemoveAll(source => source.Slot == slot);
                state.Queued.Add(new FishSource { Slot = slot, Item = item, Type = item.type, Prefix = item.prefix, Stack = item.stack });
            }
        }

        private bool CanStoreFishSource(Actor a, int slot)
        {
            var p = a.Body;
            var item = p.inventory[slot];
            if (slot == p.selectedItem || item.favorited || TaskChestSourceHeld(a, slot) ||
                !SupplyAdmitted(a, p.inventory, 0, slot)) return false;
            var manual = a.FishingLine.Storage?.ManualSources;
            if (manual != null && manual.TryGetValue(slot, out var touched))
            {
                if (ReferenceEquals(item, touched.Item) && item.type == touched.Type &&
                    item.prefix == touched.Prefix && item.stack == touched.Stack) return false;
                manual.Remove(slot);
            }
            return !FishingGearSourceHeld(a, p.inventory, slot);
        }

        private static void FishingManualItemCommitted(Actor a, int slot, Item actual)
        {
            if (slot < 0 || slot >= 50 || !FishingActive(a) || a.Preferences.Fishing.StoreMode == 0) return;
            var line = a.FishingLine;
            if (line.Storage == null) line.Storage = new CompanionFishStorage { Mode = a.Preferences.Fishing.StoreMode };
            var state = line.Storage;
            state.Queued.RemoveAll(entry => entry.Slot == slot);
            if (actual == null || actual.IsAir)
            {
                state.ManualSources?.Remove(slot);
                return;
            }
            if (state.ManualSources == null) state.ManualSources = new Dictionary<int, FishSource>();
            // The native quest check may rediscover old stock. This actual
            // player handoff owns its concrete stack until it changes, so a
            // 30-step rescan cannot immediately undo the owner's interaction.
            state.ManualSources[slot] = new FishSource
            { Slot = slot, Item = actual, Type = actual.type, Prefix = actual.prefix, Stack = actual.stack };
        }

        private void AdvanceFishStorage(Actor a)
        {
            var state = a.FishingLine.Storage;
            var p = a.Body;
            if (state.Mode != a.Preferences.Fishing.StoreMode)
            {
                state.CancelQueued();
                state.Mode = a.Preferences.Fishing.StoreMode;
                state.TaskObserved = null;
                state.TaskFish = -1;
                state.ManualSources?.Clear();
            }
            if (state.Pending != null)
            {
                if (!state.Sent) SendPreparedFishDeposit(a, state);
                return;
            }
            if (Main.ServerSideCharacter || a.RecallAfterItemReceipt || CraftPreparingArchive(a) ||
                Main.netMode == 1 && (a.Connection == null || a.Connection.Finished) || p.dead || a.Closing) return;
            if (state.Mode == 2) ObserveQuestStock(a);
            if (state.Queued.Count == 0 || p.IsStackingItems()) return;
            for (int i = state.Queued.Count - 1; i >= 0; i--)
            {
                var source = state.Queued[i];
                var actual = p.inventory[source.Slot];
                if (state.Mode == 2 && ActorQuestType(a) != source.Type || !CanStoreFishSource(a, source.Slot) ||
                    !ReferenceEquals(actual, source.Item) || actual.type != source.Type ||
                    actual.prefix != source.Prefix || actual.stack != source.Stack) state.Queued.RemoveAt(i);
            }
            if (state.Queued.Count == 0) return;
            if (Vector2.DistanceSquared(state.CapacityPosition, p.position) > 16f * 16f)
            {
                state.CapacityBackoff.Clear();
                state.CapacityPosition = p.position;
            }
            FishSource first = null;
            foreach (var source in state.Queued)
                if (!state.CapacityBackoff.TryGetValue(StorageKey(source), out uint until) || Main.GameUpdateCount >= until)
                { first = source; break; }
            if (first == null) return;
            var batch = new List<FishSource>();
            foreach (var source in state.Queued)
                if (source.Type == first.Type && source.Prefix == first.Prefix && Item.CanStack(first.Item, source.Item))
                    batch.Add(source);
            // Some unique quest fish have maxStack 1. A native nonstackable
            // singleton still has a legal same-type destination.
            if (batch.Count == 0) batch.Add(first);
            foreach (var source in batch) state.Queued.Remove(source);
            var items = new Item[batch.Count];
            var slots = new PlayerItemSlotID.SlotReference[batch.Count];
            for (int i = 0; i < slots.Length; i++)
            {
                var source = batch[i];
                items[i] = source.Item;
                slots[i] = new PlayerItemSlotID.SlotReference(p, PlayerItemSlotID.Inventory0 + source.Slot);
            }
            var native = CompanionHooks.FishingChestStack;
            if (native == null) return;
            try
            {
                using (CompanionHooks.Enter(a, a.Aim, inventory: true))
                {
                    var identity = new ItemIdentity(first.Type, (byte)first.Prefix);
                    int bankMoved = native.ExecuteBanks(p, identity, items, slots, ulong.MaxValue,
                        bank => FishBankAdmitted(a, bank, first.Type)).GetValueOrDefault();
                    if (bankMoved != 0)
                    {
                        // Private slots are saved and synchronized by this
                        // actor. Only a remaining stack belongs to message 85.
                        a.Dirty = true;
                        int remaining = 0;
                        for (int i = 0; i < batch.Count; i++)
                        {
                            FishSource previous = batch[i];
                            RememberTaskSlot(state, p, previous.Slot);
                            Item item = slots[i].Item;
                            if (item.IsAir) continue;
                            items[remaining] = item; slots[remaining] = slots[i];
                            batch[remaining++] = new FishSource
                            { Slot = previous.Slot, Item = item, Type = item.type, Prefix = item.prefix, Stack = item.stack };
                        }
                        if (remaining == 0) return;
                        batch.RemoveRange(remaining, batch.Count - remaining);
                        Array.Resize(ref items, remaining); Array.Resize(ref slots, remaining);
                    }
                    if (Main.netMode == 0 && !HasLocalFishChest(p, first.Type))
                    {
                        if (bankMoved == 0) RememberFullFishChests(state, first, p.position);
                        return;
                    }
                    if (Main.netMode == 0) native.Execute(p, native.Prepare(p, items, slots));
                }
                if (Main.netMode == 1) PrepareFishDeposit(a, state, batch.ToArray());
                else if (Main.netMode == 0)
                {
                    bool moved = false;
                    foreach (var source in batch)
                    {
                        Item item = p.inventory[source.Slot];
                        moved |= item.IsAir || item.type == source.Type && item.prefix == source.Prefix && item.stack < source.Stack;
                        RememberTaskSlot(state, p, source.Slot);
                    }
                    if (!moved) RememberFullFishChests(state, first, p.position);
                }
            }
            catch (Exception) { CancelUnsentFishStorage(a); }
        }

        private void PrepareFishDeposit(Actor actor, CompanionFishStorage state, FishSource[] sources)
        {
            // The same archive owner as task world-box deposits captures the
            // intact sources and their quarantine before any real 85 can send.
            state.Pending = sources;
            state.Body = actor.Body;
            state.Connection = actor.Connection;
            state.Session = session;
            state.Activation = actor.Generation;
            state.ActorSlot = actor.Body.whoAmI;
            state.RequestedAt = Main.GameUpdateCount;
            foreach (var source in sources)
            {
                state.HeldSlots |= 1UL << source.Slot;
                actor.Body.inventoryChestStack[source.Slot] = true;
            }
            CaptureActorState(actor, fishingDepositUnconfirmedSlots: state.HeldSlots);
            state.ProtectedRevision = actor.Profile;
        }

        private bool FishDepositContextCurrent(Actor actor, CompanionFishStorage state)
        {
            var expected = state.ProtectedRevision;
            return expected != null && Main.netMode == 1 && !Main.ServerSideCharacter && !actor.Closing && actor.Ready &&
                session == state.Session && ReferenceEquals(world, Main.ActiveWorldFileData) &&
                ReferenceEquals(actor.Connection, state.Connection) && state.Connection != null && ReferenceEquals(actor.Body, state.Body) &&
                state.ActorSlot == actor.Body.whoAmI && ReferenceEquals(Owned(state.Body), actor) &&
                actor.Profile.Id == expected.Id && actor.Profile.OwnerId == expected.OwnerId && actor.Profile.DataEpoch == expected.DataEpoch &&
                profiles.OwnsActivation(actor.Profile.Id, actor.Generation);
        }

        private static bool FishSourceCurrent(Player player, FishSource source)
        {
            Item actual = player.inventory[source.Slot];
            return ReferenceEquals(actual, source.Item) && actual.stack == source.Stack &&
                actual.type == source.Type && actual.prefix == source.Prefix && !actual.favorited;
        }

        private void SendPreparedFishDeposit(Actor actor, CompanionFishStorage state)
        {
            if (!FishDepositContextCurrent(actor, state) || state.Connection.Finished || state.StopBeforeSend ||
                actor.RecallAfterItemReceipt || state.Activation != actor.Generation || actor.Body.dead ||
                !ReferenceEquals(actor.Profile, state.ProtectedRevision) || profiles.SaveFailed(actor.Profile.Id) ||
                Main.GameUpdateCount - state.RequestedAt >= FishStorageWaitTicks ||
                (actor.Profile.FishingDepositUnconfirmedSlots & state.HeldSlots) != state.HeldSlots)
            { CancelUnsentFishStorage(actor); return; }
            if (!profiles.IsRevisionSaved(state.ProtectedRevision)) return;

            var native = CompanionHooks.FishingChestStack;
            var p = actor.Body;
            var sources = state.Pending;
            var items = new Item[sources.Length];
            var slots = new PlayerItemSlotID.SlotReference[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                var source = sources[i];
                if (!FishSourceCurrent(p, source) || source.Slot == p.selectedItem)
                { CancelUnsentFishStorage(actor); return; }
                items[i] = source.Item;
                slots[i] = new PlayerItemSlotID.SlotReference(p, PlayerItemSlotID.Inventory0 + source.Slot);
            }
            state.RequestPosition = p.position;
            state.RequestedAt = Main.GameUpdateCount;
            try
            {
                using (var scope = CompanionHooks.Enter(actor, actor.Aim))
                {
                    scope.FishStorageConnection = state.Connection;
                    scope.FishStorageSourceCount = sources.Length;
                    try { native.Execute(p, native.Prepare(p, items, slots)); }
                    finally { state.Sent = scope.FishStorageMayHaveSent; }
                }
            }
            catch (Exception) { /* The send hook distinguishes a rejected frame from an ambiguous 85. */ }
            if (!state.Sent) CancelUnsentFishStorage(actor);
        }

        private bool FishBankAdmitted(Actor actor, Chest bank, int type)
        {
            // A loan's empty return cell has the same owner as a held
            // supply or draft cell. Native Transfer can also fill partial stacks.
            int account = -bank.index - 1;
            for (int slot = 0; slot < bank.item.Length; slot++)
            {
                Item item = bank.item[slot];
                if ((item.IsAir || item.type == type && item.stack < item.maxStack) &&
                    (!SupplyAdmitted(actor, bank.item, account, slot) || FishingGearSourceHeld(actor, bank.item, slot))) return false;
            }
            return true;
        }

        internal void CancelUnsentFishStorage(Actor a)
        {
            var state = a.FishingLine.Storage;
            if (state?.Pending == null || state.Sent) return;
            if (ReferenceEquals(a.Body, state.Body) && (state.ProtectedRevision == null ||
                a.Profile.Id == state.ProtectedRevision.Id && a.Profile.DataEpoch == state.ProtectedRevision.DataEpoch))
            {
                foreach (var source in state.Pending)
                {
                    a.Body.inventoryChestStack[source.Slot] = false;
                    RememberTaskSlot(state, a.Body, source.Slot);
                }
                a.ResolvedDepositSlots |= ArchivedStorageSlots(a) & state.HeldSlots;
            }
            ClearFishDeposit(state);
        }

        private static void ClearFishDeposit(CompanionFishStorage state)
        {
            state.Pending = null;
            state.Connection = null;
            state.Body = null;
            state.ProtectedRevision = null;
            state.HeldSlots = 0;
            state.Moved = 0;
            state.Sent = state.StopBeforeSend = false;
        }

        private void CaptureSettledDepositSlots(Actor actor)
        {
            if (actor.ResolvedDepositSlots == 0 || profiles.SaveFailed(actor.Profile.Id)) return;
            // Batch all validated slots drained by this pump into one native
            // archive capture. A partial result never releases its other slots.
            try { CaptureActorState(actor); }
            catch (Exception) { pendingItemCaptures.Add(actor.Profile.Id); }
        }

        private void ObserveQuestStock(Actor a)
        {
            var line = a.FishingLine;
            var state = line.Storage;
            int type = FishingActive(a) && line.Confirmed && Main.GameUpdateCount - line.LastWet < 60 ? ActorQuestType(a) : -1;
            if (type != state.TaskFish)
            {
                state.TaskFish = type;
                state.TaskObserved = null;
                state.NextTaskRead = 0;
            }
            if (type <= 0 || Main.GameUpdateCount < state.NextTaskRead) return;
            state.NextTaskRead = Main.GameUpdateCount + 30;
            if (state.TaskObserved == null) state.TaskObserved = new FishSource[50];
            for (int slot = 0; slot < 50; slot++)
            {
                Item item = a.Body.inventory[slot];
                if (item.IsAir || item.type != type || !CanStoreFishSource(a, slot))
                {
                    state.TaskObserved[slot] = null;
                    continue;
                }
                var prior = state.TaskObserved[slot];
                if (prior != null && ReferenceEquals(prior.Item, item) && prior.Prefix == item.prefix && prior.Stack == item.stack) continue;
                RememberTaskSlot(state, a.Body, slot);
                state.Queued.RemoveAll(source => source.Slot == slot);
                state.Queued.Add(state.TaskObserved[slot]);
            }
        }

        private static void RememberTaskSlot(CompanionFishStorage state, Player player, int slot)
        {
            if (state.TaskObserved == null) return;
            Item item = player.inventory[slot];
            state.TaskObserved[slot] = !item.IsAir && item.type == state.TaskFish
                ? new FishSource { Slot = slot, Item = item, Type = item.type, Prefix = item.prefix, Stack = item.stack } : null;
        }

        private static bool HasLocalFishChest(Player player, int type)
        {
            foreach (var target in NearbyChests.GetChestsInRangeOf(player.position))
            {
                var chest = target.chest;
                if (chest.bankChest || chest.IsLockedOrInUse()) continue;
                for (int i = 0; i < chest.maxItems; i++)
                    if (!chest.item[i].IsAir && chest.item[i].type == type) return true;
            }
            return false;
        }

        private static int StorageKey(FishSource source) => (source.Type << 8) | source.Prefix;

        private static void RememberFullFishChests(CompanionFishStorage state, FishSource source, Vector2 position)
        {
            if (state.CapacityBackoff.Count == 64 || Vector2.DistanceSquared(state.CapacityPosition, position) > 16f * 16f)
                state.CapacityBackoff.Clear();
            state.CapacityPosition = position;
            state.CapacityBackoff[StorageKey(source)] = Main.GameUpdateCount + 120;
        }

        private void DecodeFishStorageReply(Actor a, byte[] packet)
        {
            var state = a.FishingLine.Storage;
            if (state?.Sent != true || packet.Length != 10 || packet[1] != state.ActorSlot || !FishDepositContextCurrent(a, state)) return;
            int slot = BitConverter.ToInt16(packet, 2) - PlayerItemSlotID.Inventory0;
            if ((uint)slot >= CompanionBehavior.MainInventorySlots) return;
            ulong bit = 1UL << slot;
            if ((state.HeldSlots & ArchivedStorageSlots(a) & bit) == 0) return;
            FishSource source = null;
            foreach (var member in state.Pending)
                if (member.Slot == slot) { source = member; break; }
            var p = a.Body;
            if (source == null || !FishSourceCurrent(p, source)) return;
            int count = BitConverter.ToInt16(packet, 4);
            int prefix = packet[6];
            int type = BitConverter.ToInt16(packet, 7);
            if (count < 0 || count > source.Stack || (packet[9] & 1) != 0 ||
                (type == 0 ? count != 0 || prefix != 0 : type != source.Type || prefix != source.Prefix || count == 0)) return;
            Buffer.BlockCopy(packet, 0, decoder.readBuffer, 0, packet.Length);
            decoder.ResetReader();
            Decoding = a;
            var humanSnapshot = Main.clientPlayer;
            try
            {
                if (fishStorageClientSnapshot == null) fishStorageClientSnapshot = new Player();
                Main.clientPlayer = fishStorageClientSnapshot;
                // Native case 5 owns the actual item replacement and unlock.
                using (CompanionHooks.Enter(a, a.Aim)) decoder.GetData(0, packet.Length, out _);
            }
            finally { Main.clientPlayer = humanSnapshot; Decoding = null; }
            var actual = p.inventory[slot];
            if (p.inventoryChestStack[slot] || actual.type != type || actual.stack != count || actual.prefix != prefix || actual.favorited)
            {
                p.inventoryChestStack[slot] = true; // Keep protecting an unmatched source; do not restore the old item.
                return;
            }
            state.HeldSlots &= ~bit;
            a.ResolvedDepositSlots |= bit;
            a.Dirty = true;
            state.Moved += source.Stack - count;
            RememberTaskSlot(state, p, slot);
            // The server already owns this state. Update the actor's share
            // baseline without sending the same slot back across the wire.
            int index = Array.BinarySearch(a.NetworkSlotIds, PlayerItemSlotID.Inventory0 + slot);
            if (index >= 0 && a.SyncType != null)
            {
                a.SyncType[index] = type; a.SyncStack[index] = count;
                a.SyncPrefix[index] = prefix; a.SyncFavorite[index] = actual.favorited;
            }
            if (state.HeldSlots != 0) return;
            if (state.Moved == 0 && Vector2.DistanceSquared(state.RequestPosition, p.position) <= 16f * 16f)
                RememberFullFishChests(state, source, state.RequestPosition);
            ClearFishDeposit(state);
        }
    }
}
