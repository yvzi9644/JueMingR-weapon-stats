using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Items;
using JueMingR.TerrariaHost.ChestFavorites;
using JueMingR.TerrariaHost.ChestLocator;
using JueMingR.TerrariaHost.Fishing;
using JueMingR.TerrariaHost.Items;
using JueMingR.TerrariaHost.World;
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
            internal long CapacityZoneRevision;
            internal int ActorSlot, Mode, TaskFish = -1, Moved;
            internal uint NextTaskRead;
            internal Vector2 RequestPosition, CapacityPosition;
            internal uint RequestedAt;
            internal int ReceiveRemaining = -1;
            internal ulong ExpiredSlots;
            internal ItemRetryGuard RetainedSources;
            internal bool Sent, StopBeforeSend, ManualStack;
            internal int BankMoved;
            internal void CancelQueued()
            {
                Queued.Clear();
                if (Pending != null && !Sent && !ManualStack) StopBeforeSend = true;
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

        // These presentation receipts never release inventory or authorize
        // a retry. Keep one immutable ticket per profile in occurrence order.
        // Updating a ticket invalidates any older pending draw of that ticket.
        internal sealed class FishNotice
        {
            internal Guid Owner, Profile;
            internal string Name, Message, Storage;
            internal bool Drop, Research;
            internal int Count;
        }
        private readonly List<FishNotice> fishNotices=new List<FishNotice>();

        private void NotifyFishUnconfirmed(Actor actor) =>
            NotifyItemUnconfirmed(actor, actor.FishingLine.Storage?.ManualStack == true ? "附近堆叠" : "存鱼");

        // A relay can disconnect before the caller observes its exception.
        // Keep these outcomes on the same named ticket across CloseActor and
        // window closure. A later storage result must not hide either one.
        private void NotifyItemUnconfirmed(Actor actor, string storage = null, bool drop = false, bool research = false)
        {
            var profile=actor.Profile;
            int index=fishNotices.FindIndex(n=>n.Profile==profile.Id && n.Owner==profile.OwnerId);
            var previous = index < 0 ? null : fishNotices[index];
            var next=new FishNotice
            {
                Owner=profile.OwnerId,Profile=profile.Id,Name=profile.Name,
                Drop = drop || previous?.Drop == true, Research = research || previous?.Research == true,
                Count = Math.Min(999, (previous?.Count ?? 0) + (storage == null ? 0 : 1)),
                Storage = storage != null && previous?.Storage != null && previous.Storage != storage
                    ? "存放" : storage ?? previous?.Storage
            };
            next.Message = (next.Drop ? "丢弃未确认，请核对掉落。" : "") +
                (next.Research ? ResearchShareUnknown : "") +
                (next.Count == 0 ? "" : (next.Count == 1 ? "" : next.Count + " 次") +
                    next.Storage + "未确认，请核对背包和箱子。");
            if(index>=0)fishNotices[index]=next;
            else
            {
                if(profiles.Ready && ArchiveIdentityCurrent()) fishNotices.RemoveAll(RetiredFishNotice);
                fishNotices.Add(next);
            }
        }

        // The default owner is only the creation destination. An unavailable
        // roster entry (including deletion in progress) may return on retry.
        private bool RetiredFishNotice(FishNotice ticket)
        {
            var profile=profiles.Find(ticket.Profile);
            return profile==null ? profiles.IsDeletionComplete(ticket.Profile) : profile.OwnerId!=ticket.Owner;
        }

        internal bool FishNoticeVisible(FishNotice ticket) => ticket!=null && profiles.Ready &&
            ArchiveIdentityCurrent() && profiles.Find(ticket.Profile)?.OwnerId==ticket.Owner;

        internal FishNotice PendingFishNotice()
        {
            if(fishNotices.Count==0 || !profiles.Ready || !ArchiveIdentityCurrent())return null;
            for(int i=0;i<fishNotices.Count;i++)
            {
                var next=fishNotices[i];
                if(RetiredFishNotice(next))fishNotices.RemoveAt(i--);
                else if(profiles.Find(next.Profile)!=null)return next;
            }
            return null;
        }

        internal void FishNoticeDisplayed(FishNotice drawn)
        {
            // A previously unavailable earlier entry may have become visible
            // during presentation. Remove only this exact, still valid event.
            if(FishNoticeVisible(drawn))fishNotices.Remove(drawn);
        }

        private Player fishStorageClientSnapshot;

        private const uint FishStorageWaitTicks = 600;
        private static bool FishPreparingArchive(Actor a) => a.FishingLine.Storage?.Pending != null && !FishDepositSubmitted(a);
        private static bool FishDepositSubmitted(Actor a) => a.FishingLine.Storage?.Sent == true;

        private static ulong FishingStorageHeldSlots(Actor a)
        {
            var state = a.FishingLine.Storage;
            return state?.Pending != null && ReferenceEquals(state.Body, a.Body) ? state.HeldSlots : 0;
        }

        private bool FishDepositCanStillReply(Actor a)
        {
            var state = a.FishingLine.Storage;
            return state?.Sent == true && FishDepositContextCurrent(a, state) && (state.ReceiveRemaining > 0 ||
                !state.Connection.FinishedAndDrained && Main.GameUpdateCount - state.RequestedAt < FishStorageWaitTicks);
        }

        private static void RememberUnconfirmedSources(Actor actor, ulong slots)
        {
            // Only a reopened archive lacks the original object references.
            for (int i = 0; i < CompanionBehavior.MainInventorySlots; i++)
            {
                if ((slots & (1UL << i)) == 0) continue;
                Item item = actor.Body.inventory[i];
                if (item != null) RememberUnconfirmedSource(actor, item, item.type);
            }
        }

        private static void RememberUnconfirmedSource(Actor actor, Item item, int type)
        {
            // A new catch can merge into or displace the original stack.
            // Suppress only that stack, never the new occupant of its slot.
            if (item == null || item.IsAir || item.type != type) return;
            var line = actor.FishingLine;
            if (line.Storage == null) line.Storage = new CompanionFishStorage();
            var state = line.Storage;
            if (state.RetainedSources == null) state.RetainedSources = new ItemRetryGuard();
            state.RetainedSources.Hold(item);
        }

        private void FreezeFishReceipts(Actor actor)
        {
            var state = actor.FishingLine.Storage;
            if (state?.Sent == true && state.ReceiveRemaining < 0 &&
                Main.GameUpdateCount - state.RequestedAt >= FishStorageWaitTicks &&
                FishDepositContextCurrent(actor, state))
                state.ReceiveRemaining = state.Connection.BufferedReceiveCount;
        }

        private void ExpireFishReceipts(Actor actor)
        {
            var state = actor.FishingLine.Storage;
            if (state?.Sent != true || state.ReceiveRemaining != 0 || actor.DrainingActions ||
                !FishDepositContextCurrent(actor, state)) return;
            // Message 5 has no request id. Once this source becomes usable
            // again no later 5 may change it, nor can a new 85 reuse its
            // number on this connection. Other slots can keep depositing.
            state.ExpiredSlots |= state.HeldSlots;
            actor.ResolvedDepositSlots |= state.HeldSlots;
            foreach (var entry in state.Pending)
            {
                if ((state.HeldSlots & (1UL << entry.Slot)) == 0) continue;
                RememberUnconfirmedSource(actor, entry.Item, entry.Type);
                actor.Body.inventoryChestStack[entry.Slot] = false;
            }
            NotifyFishUnconfirmed(actor);
            ClearFishDeposit(state);
            actor.Dirty = true;
        }

        private static ulong FishingDepositEvidence(Actor a) => FishDepositSubmitted(a) ? FishingStorageHeldSlots(a) : 0;

        private static void RetireDroppedFishStorage(Actor a)
        {
            var state = a.FishingLine.Storage;
            if (state?.Pending == null) return;
            // The server handles its own death drops after the submitted
            // quick-stack. A late pre-death 5 cannot resurrect them locally;
            // fence any old replies before a replacement can occupy the slot.
            if (state.Sent) state.ExpiredSlots |= state.HeldSlots;
            a.ResolvedDepositSlots |= state.HeldSlots;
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
            var state = a.FishingLine.Storage;
            if (state?.RetainedSources?.Contains(item)==true) return false;
            if (slot == p.selectedItem || item.favorited || TaskChestSourceHeld(a, slot) ||
                !SupplyAdmitted(a, p.inventory, 0, slot)) return false;
            var manual = a.FishingLine.Storage?.ManualSources;
            if (manual != null && manual.TryGetValue(slot, out var touched))
            {
                if (ReferenceEquals(item, touched.Item) && item.type == touched.Type &&
                    item.prefix == touched.Prefix && item.stack == touched.Stack) return false;
                manual.Remove(slot);
            }
            return FishingLoanAllowsDeposit(a, slot);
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
            if (Main.ServerSideCharacter || a.DrainingActions || CraftPreparingArchive(a) ||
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
            if (state.CapacityZoneRevision != CompanionZones.Current.Revision ||
                Vector2.DistanceSquared(state.CapacityPosition, p.position) > 16f * 16f)
            {
                state.CapacityBackoff.Clear();
                state.CapacityZoneRevision = CompanionZones.Current.Revision;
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
            if (native == null || !CompanionZones.Current.Ready) return;
            bool transferStarted=false;
            try
            {
                using (CompanionHooks.Enter(a, a.Aim, inventory: true))
                {
                    var identity = new ItemIdentity(first.Type, (byte)first.Prefix);
                    transferStarted=true;
                    int bankMoved = native.ExecuteBanks(p, identity, items, slots, ulong.MaxValue,
                        bank => FishBankAdmitted(a, bank, first.Type),
                        entranceAllowed: (CompanionZones.Current.Kinds & ZoneKind.Interact) == 0 ? null : FishEntrance).GetValueOrDefault();
                    transferStarted=false;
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
                            FollowStoredPickup(a,previous,item);
                            if (item.IsAir) continue;
                            items[remaining] = item; slots[remaining] = slots[i];
                            batch[remaining++] = new FishSource
                            { Slot = previous.Slot, Item = item, Type = item.type, Prefix = item.prefix, Stack = item.stack };
                        }
                        if (remaining == 0) return;
                        batch.RemoveRange(remaining, batch.Count - remaining);
                        Array.Resize(ref items, remaining); Array.Resize(ref slots, remaining);
                    }
                    if (Main.netMode == 0)
                    {
                        if (!SelectLocalFishChests(p, first.Type, out var targets))
                        {
                            if (bankMoved == 0) RememberFullFishChests(state, first, p.position);
                            return;
                        }
                        var packed = native.Prepare(p, items, slots);
                        transferStarted=true;
                        if (targets == null) native.Execute(p, packed);
                        else native.TransferSelected(p, packed, targets);
                        transferStarted=false;
                    }
                }
                if (Main.netMode == 1 && CanSendFishDeposit(p, first.Type))
                {
                    // Private storage and manual use do not expect a 5. Only
                    // a second world request would collide with a late frame.
                    if (state.ExpiredSlots != 0)
                        for (int i = batch.Count - 1; i >= 0; i--)
                            if ((state.ExpiredSlots & (1UL << batch[i].Slot)) != 0) batch.RemoveAt(i);
                    if (batch.Count != 0) PrepareFishDeposit(a, state, batch.ToArray());
                }
                else if (Main.netMode == 0)
                {
                    bool moved = false;
                    foreach (var source in batch)
                    {
                        Item item = p.inventory[source.Slot];
                        FollowStoredPickup(a,source,item);
                        moved |= item.IsAir || item.type == source.Type && item.prefix == source.Prefix && item.stack < source.Stack;
                        RememberTaskSlot(state, p, source.Slot);
                    }
                    if (!moved) RememberFullFishChests(state, first, p.position);
                }
            }
            catch (Exception error)
            {
                // A native bank write or local transfer can precede a throw.
                // Never requeue an unverified remainder as another catch.
                if(transferStarted)foreach(var source in batch)RememberUnconfirmedSource(a,source.Item,source.Type);
                Exception cleanup=null;
                try { CancelUnsentFishStorage(a); }
                catch(Exception failure){cleanup=failure;}
                FaultReport?.Report("companion","fish-prepare",error,transferStarted?"transfer-unconfirmed":"stopped",cleanup:cleanup);
                if(cleanup!=null)state.StopBeforeSend=true;
            }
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
                !actor.Faulted && !actor.PermanentDeathPending && !actor.Profile.PermanentlyDead && actor.Body.active &&
                state.Activation == actor.Generation &&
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
                actor.DrainingActions || state.Activation != actor.Generation || actor.Body.dead ||
                !ReferenceEquals(actor.Profile, state.ProtectedRevision) || profiles.SaveFailed(actor.Profile.Id) ||
                Main.GameUpdateCount - state.RequestedAt >= FishStorageWaitTicks ||
                (actor.Profile.FishingDepositUnconfirmedSlots & state.HeldSlots) != state.HeldSlots)
            { CancelUnsentFishStorage(actor); return; }
            if (!profiles.IsRevisionSaved(state.ProtectedRevision)) return;

            var native = CompanionHooks.FishingChestStack;
            var p = actor.Body;
            var sources = state.Pending;
            // Staging can span a save, edits and real movement. Only an
            // unsent batch can be released here; submitted replies keep their
            // original slot ownership and evidence regardless of later edits.
            // The fishing path batches one kind, the button may stage several.
            // A move during the archive write can change the eligible kinds.
            if (!CanSendBatch(p, sources)) { CancelUnsentFishStorage(actor); return; }
            var items = new Item[sources.Length];
            var slots = new PlayerItemSlotID.SlotReference[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                var source = sources[i];
                // The native source lock belongs to this staged request.
                // TaskChestSourceHeld also counts this very request, so
                // compare only other writers' masks during the final check.
                if (!FishSourceCurrent(p, source) || source.Slot == p.selectedItem || !p.inventoryChestStack[source.Slot] ||
                    state.RetainedSources?.Contains(source.Item)==true || (state.ExpiredSlots & (1UL<<source.Slot))!=0 ||
                    itemDraft?.DependsOn(p.inventory,source.Slot)==true || SupplySlotBlocked(p,p.inventory,source.Slot) ||
                    (TaskChestHeldSlots(actor) & (1UL<<source.Slot))!=0 || !FishingLoanAllowsDeposit(actor,source.Slot) ||
                    CompanionProjectileMaterial(p,source.Item))
                { CancelUnsentFishStorage(actor); return; }
                items[i] = source.Item;
                slots[i] = new PlayerItemSlotID.SlotReference(p, PlayerItemSlotID.Inventory0 + source.Slot);
            }
            state.RequestPosition = p.position;
            state.RequestedAt = Main.GameUpdateCount;
            try
            {
                // 85 carries no destination. With interaction zones the
                // server must not select around the previous periodic 13.
                // Use an isolated scope so a source mirror cannot stand in
                // for this position. FIFO acceptance is not a server ACK.
                if (state.ManualStack || (CompanionZones.Current.Kinds & ZoneKind.Interact) != 0)
                {
                    using (var position = CompanionHooks.Enter(actor, actor.Aim))
                    {
                        position.FishStorageConnection = state.Connection;
                        NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, p.whoAmI);
                        if (!position.PacketAccepted || p.position != state.RequestPosition ||
                            !FishDepositContextCurrent(actor, state))
                        { CancelUnsentFishStorage(actor); return; }
                    }
                }
                using (var scope = CompanionHooks.Enter(actor, actor.Aim))
                {
                    scope.FishStorageConnection = state.Connection;
                    scope.FishStorageSourceCount = sources.Length;
                    try { native.Execute(p, native.Prepare(p, items, slots)); }
                    finally { state.Sent = scope.FishStorageMayHaveSent; }
                }
            }
            catch (Exception error)
            {
                // Only the packet hook knows whether 85 may have escaped.
                // An uncertain send still owns its original receipt slots.
                Exception cleanup=null;
                if(!state.Sent)
                {
                    state.StopBeforeSend=true;
                    try { CancelUnsentFishStorage(actor); }
                    catch(Exception failure){cleanup=failure;}
                }
                FaultReport?.Report("companion","fish-send",error,state.Sent?"awaiting-replies":"not-sent",cleanup:cleanup);
                return;
            }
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
                if (state.ManualStack) Feedback = a.Profile.Name + "的附近箱子堆叠未发出，已存入个人储存的物品保留。";
            }
            ClearFishDeposit(state);
        }

        private static void ClearFishDeposit(CompanionFishStorage state)
        {
            state.Pending = null;
            state.Connection = null;
            state.Body = null;
            state.ProtectedRevision = null;
            state.ReceiveRemaining = -1;
            state.HeldSlots = 0;
            state.ManualStack = false;
            state.BankMoved = state.Moved = 0;
            state.Sent = state.StopBeforeSend = false;
        }

        private void CaptureSettledDepositSlots(Actor actor)
        {
            if (actor.ResolvedDepositSlots == 0 || profiles.SaveFailed(actor.Profile.Id)) return;
            // Batch all validated slots drained by this pump into one native
            // archive capture. A partial result never releases its other slots.
            try { CaptureActorState(actor); }
            catch (Exception error)
            {
                pendingItemCaptures.Add(actor.Profile.Id);
                FaultReport?.Report("companion","fish-capture",error,"capture-pending");
            }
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

        private static readonly Predicate<Rectangle> FishEntrance = box => !CompanionZones.Current.Intersects(
            box.Left, box.Top, box.Right - 1, box.Bottom - 1, ZoneKind.Interact);

        // Terraria 1.4.6.2 publishes the origin for each 2x2 chest or
        // 3x2 dresser in the section packet, before sending any contents.
        private static bool FishChestAllowed(Chest chest)
        {
            int x = chest.x, y = chest.y;
            if (!CompanionMobilityGeometry.Known(x, y)) return false;
            int width = Main.tile[x, y].type == TileID.Dressers ? 3 : 2;
            return FishEntrance(new Rectangle(x, y, width, 2));
        }

        private static bool FishChestHas(Chest chest, int type, SlotLayout marks = default) =>
            HasNearbyType(chest, null, marks, type);

        private static bool SelectLocalFishChests(Player player, int type, out List<PositionedChest> targets)
        {
            bool filter = (CompanionZones.Current.Kinds & ZoneKind.Interact) != 0;
            targets = null;
            foreach (var target in NearbyChests.GetChestsInRangeOf(player.position))
            {
                var chest = target.chest;
                // Local preflight only. Native QuickStacking makes the final
                // compatible append and excludes reserved empty destinations.
                // The server's message 85 choice has no local slot override.
                if (chest.bankChest || filter && !FishChestAllowed(chest) || chest.IsLockedOrInUse() ||
                    !FishChestHas(chest, type, FavoriteSlots.For(chest))) continue;
                if (!filter) return true;
                if (targets == null) targets = new List<PositionedChest>();
                targets.Add(target);
            }
            return targets != null;
        }

        // Packet 85 identifies source slots, never a destination. A loaded
        // section proves the chest locations, but an unobserved inventory
        // cannot rule out a match. Check only at staging and actual send.
        private static bool CanSendFishDeposit(Player player, int type)
        {
            var zones = CompanionZones.Current;
            if (!zones.Ready) return false;
            if ((zones.Kinds & ZoneKind.Interact) == 0) return true;
            Point center = player.position.ToTileCoordinates();
            const int reach = 600 / 16 + 2;
            int left = Math.Max(0, center.X - reach), right = Math.Min(Main.maxTilesX - 1, center.X + reach);
            int top = Math.Max(0, center.Y - reach), bottom = Math.Min(Main.maxTilesY - 1, center.Y + reach);
            if (!zones.Intersects(left, top, right, bottom, ZoneKind.Interact)) return true;
            if (!WorldTileKnowledge.RegionKnown(left, top, right + 1, bottom + 1))
            {
                // A marked last member can belong to a dresser whose origin
                // is in an adjacent, unloaded section. Test possible origins
                // against the same circle as NearbyChests, not the whole map.
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++)
                    {
                        if (WorldTileKnowledge.CellKnown(x, y) ||
                            Vector2.DistanceSquared(player.position, new Vector2(x * 16 + 16, y * 16 + 16)) > 600 * 600) continue;
                        if (zones.Intersects(x, y, x + 2, y + 1, ZoneKind.Interact)) return false;
                    }
            }
            foreach (var target in NearbyChests.GetChestsInRangeOf(player.position))
            {
                var chest = target.chest;
                if (chest.bankChest || FishChestAllowed(chest)) continue;
                if (!ChestReceiveObserver.TaskContentsCurrent(chest) || FishChestHas(chest, type)) return false;
            }
            return true;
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
                using (CompanionHooks.Enter(a, a.Aim, suppressSend: a.RetiringForOwner)) decoder.GetData(0, packet.Length, out _);
            }
            finally { Main.clientPlayer = humanSnapshot; Decoding = null; }
            var actual = p.inventory[slot];
            if (p.inventoryChestStack[slot] || actual.type != type || actual.stack != count || actual.prefix != prefix || actual.favorited)
            {
                p.inventoryChestStack[slot] = true; // Keep protecting an unmatched source; do not restore the old item.
                return;
            }
            FollowStoredPickup(a,source,actual);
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
            if (state.ManualStack)
            {
                ItemGestureRevision++;
                Feedback = NearbyStackMessage(a, state.Moved + state.BankMoved);
            }
            else if (state.Moved == 0 && Vector2.DistanceSquared(state.RequestPosition, p.position) <= 16f * 16f)
                RememberFullFishChests(state, source, state.RequestPosition);
            ClearFishDeposit(state);
        }
    }
}
