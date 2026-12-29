using System;
using System.Collections.Generic;
using JueMingR.Platform.Items;
using JueMingR.Platform.Runtime;

namespace JueMingR.Features.Items
{
    // This owner knows inventory rules and finite storage acquisitions. The
    // operation port owns actual conflicts/receipts, including its wider sale range.
    public sealed class ItemAutomationFeature : IRuntimeFeature
    {
        private readonly IItemObservationSource source;
        private readonly IItemOperationPort operations;
        private readonly Dictionary<ItemIdentity, ItemAcquisitionOpportunity> acquisitions = new Dictionary<ItemIdentity, ItemAcquisitionOpportunity>();
        private readonly Dictionary<ItemIdentity,ItemAcquisitionOpportunity> fishingAcquisitions=new Dictionary<ItemIdentity,ItemAcquisitionOpportunity>();
        private long fishingToken;
        private int fishingMode,questType;
        private bool fishingAdmitted, fishingUnavailable;
        private readonly Func<bool> canStartActions;
        private readonly Func<ulong> fishingClock;
        private readonly HashSet<int> sellTypes = new HashSet<int>(), discardTypes = new HashSet<int>();
        private readonly long[] attemptedRevision = new long[58];
        private ItemAutomationSettings settings = ItemAutomationSettings.Default;
        private bool active, immediate = true, hasTick;
        private ulong lastTick;
        private long session;
        private int nextSlot;
        public bool HasFailed { get; private set; }
        public bool OrdinaryEnabled {get{return !HasFailed && (settings.StackEnabled || settings.SellEnabled || settings.DiscardEnabled);}}
        public bool Enabled { get { return OrdinaryEnabled || FishingStorageEnabled; } }
        public bool FishingStorageEnabled {get{return !HasFailed && active && !fishingUnavailable && fishingMode!=0;}}
        public ItemAutomationFeature(IItemObservationSource source, IItemOperationPort operations, Func<bool> canStartActions = null,Func<ulong> fishingClock=null)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            this.operations = operations ?? throw new ArgumentNullException(nameof(operations));
            this.canStartActions = canStartActions ?? (() => true);
            this.fishingClock=fishingClock;
        }
        public ItemOperationResult LastResult(ItemActionKind action)
        {
            ItemAutomationSettings.Default.Enabled(action);
            return action == ItemActionKind.Sell ? operations.Ownership.SaleResult :
                action == ItemActionKind.Discard ? operations.Ownership.DiscardResult : operations.Ownership.StoreResult;
        }
        public void Configure(ItemAutomationSettings value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            bool changed = !settings.HasSameAutomationRules(value);
            settings = value;
            // Presentation-only preferences share the document, not the business
            // retry epoch. They must not revive attempts or cancel acquisitions.
            if (!changed) return;
            sellTypes.Clear(); discardTypes.Clear();
            foreach (int type in value.SellTypes) sellTypes.Add(type);
            foreach (int type in value.DiscardTypes) discardTypes.Add(type);
            acquisitions.Clear();
            ResetAttempts(); immediate = true;
        }
        public void OnSessionStarted()
        { session = source.SessionGeneration; active = true; acquisitions.Clear();ClearFishing(); ResetAttempts(); hasTick = false; immediate = true; }
        public void OnSessionEnded()
        { active = false; acquisitions.Clear();ClearFishing(); ResetAttempts(); }
        // Death retires opportunities that have not been submitted. The shared
        // world Session and operation-port receipt ownership remain untouched.
        public void DiscardPendingAcquisitions()
        { acquisitions.Clear();fishingAcquisitions.Clear(); ResetAttempts(); hasTick = false; immediate = true; }
        public void FailClosed() { HasFailed = true; active = false; acquisitions.Clear();ClearFishing(); }
        private void ClearFishing(){fishingAcquisitions.Clear();fishingToken=0;fishingMode=questType=0;fishingAdmitted=fishingUnavailable=false;}
        // A failed read revokes capture as well as dispatch. Keep the last
        // tuple only for change detection: a recovered read of that same
        // tuple must not revive attempts for unrelated inventory slots.
        // Sent requests and their receipts belong to the operation port.
        public void InvalidateFishingStorage()
        {
            fishingUnavailable=true;
            fishingAdmitted=false;
            fishingAcquisitions.Clear();
        }
        // Retained session intent and momentary action admission are distinct.
        // Pausing input/persistence must not renew or consume finite products.
        public void SetFishingStorage(long ownerSession,long token,int mode,int currentQuestType,bool admitted)
        {
            if(mode<0 || mode>2)throw new ArgumentOutOfRangeException(nameof(mode));
            if(!active || ownerSession!=session || token<=0){mode=0;token=0;currentQuestType=0;admitted=false;}
            if(fishingToken!=token || fishingMode!=mode || questType!=currentQuestType)
            {fishingAcquisitions.Clear();ResetAttempts();immediate=true;}
            else if(!fishingAdmitted && admitted)immediate=true;
            fishingToken=token;fishingMode=mode;questType=currentQuestType;fishingAdmitted=admitted;
            fishingUnavailable=false;
        }
        public void RegisterFishingAcquisitions(long token,IEnumerable<ItemIdentity> identities,ItemInventoryObservation inventory,ulong tick)
        {
            if(identities==null)throw new ArgumentNullException(nameof(identities));
            if(!FishingStorageEnabled || fishingMode!=1 || token!=fishingToken || inventory==null || inventory.Session!=session)return;
            tick=FishingTime(tick);
            Prune(fishingAcquisitions,null,tick);
            var types=new HashSet<int>();foreach(var identity in identities)if(identity.Type>0 && !ItemAutomationSettings.IsCoin(identity.Type))types.Add(identity.Type);
            var captured=new HashSet<ItemIdentity>();
            foreach(var slot in inventory.Slots)
            {
                if(!slot.IsCandidate || slot.FishingStorageBlocked || !types.Contains(slot.Identity.Type) || !captured.Add(slot.Identity))continue;
                ItemAcquisitionOpportunity opportunity;
                if(!fishingAcquisitions.TryGetValue(slot.Identity,out opportunity))
                {opportunity=new ItemAcquisitionOpportunity(tick, fishing:true);fishingAcquisitions.Add(slot.Identity,opportunity);}
                opportunity.Capture(slot.Identity,inventory);
                foreach(var member in inventory.Slots)if(!member.FishingStorageBlocked && member.Identity.Equals(slot.Identity))attemptedRevision[member.Slot]=Int64.MinValue;
            }
            Prune(fishingAcquisitions,inventory,tick);immediate=true;
        }

        // Only the Host's completed causal scope calls this. Positive inventory
        // polling, settings changes and ordinary GetItem calls never call it.
        public void RegisterAcquisitions(IEnumerable<ItemIdentity> identities, ItemInventoryObservation inventory, ulong tick)
        {
            if (identities == null) throw new ArgumentNullException(nameof(identities));
            if (!active || !OrdinaryEnabled || inventory == null || inventory.Session != session) return;
            PruneAcquisitions(null, tick);
            // Capture the whole causal batch before reconciling old members: two
            // products changing together must not reset each other's first age.
            foreach (ItemIdentity identity in identities)
            {
                if (identity.Type <= 0 || ItemAutomationSettings.IsCoin(identity.Type)) continue;
                ItemAcquisitionOpportunity opportunity;
                if (!acquisitions.TryGetValue(identity, out opportunity))
                {
                    // A stalled UI cannot turn high-rate acquisition into an unbounded
                    // journal. Overflow is a visible failure, not a fabricated origin.
                    if (acquisitions.Count == 128) { FailClosed(); return; }
                    opportunity = new ItemAcquisitionOpportunity(tick);
                    acquisitions.Add(identity, opportunity);
                }
                // Repeated acquisition coalesces evaluation, never extends the first
                // unresolved intention's lifetime into a permanent type permission.
                opportunity.Capture(identity, inventory);
                if (opportunity.Count == 0) acquisitions.Remove(identity);
                foreach (ItemSlotObservation slot in inventory.Slots)
                    if (slot.Identity.Equals(identity) && slot.Slot >= 0 && slot.Slot < 58) attemptedRevision[slot.Slot] = Int64.MinValue;
            }
            PruneAcquisitions(inventory, tick);
            immediate = true;
        }
        public void Update(ulong tick)
        {
            if (!active || !Enabled || source.SessionGeneration != session) return;
            PruneAcquisitions(null, tick);
            Prune(fishingAcquisitions,null,FishingTime(tick));
            // Sale/trash lists apply to current inventory. Only storage needs a
            // finite causal acquisition; do not fabricate one while scanning.
            bool inventoryDemand = settings.SellEnabled && sellTypes.Count != 0 || settings.DiscardEnabled && discardTypes.Count != 0;
            bool fishingDemand=fishingAdmitted && (fishingMode==2 && questType>0 || fishingMode==1 && fishingAcquisitions.Count!=0);
            if ((!inventoryDemand && (!settings.StackEnabled || acquisitions.Count == 0) && !fishingDemand) || !canStartActions()) return;
            if (!immediate && hasTick && unchecked(tick - lastTick) < 6) return;
            immediate = false; hasTick = true; lastTick = tick;
            ItemInventoryObservation inventory;
            if (!source.TryObserve(out inventory) || inventory == null || inventory.Session != session) return;
            PruneAcquisitions(inventory, tick);
            Prune(fishingAcquisitions,inventory,FishingTime(tick));
            // New low-slot products may arrive every Update. Continue after the
            // last attempted slot, then wrap once, so older high slots progress.
            for(int pass=0;pass<2;pass++)
            foreach (ItemSlotObservation slot in inventory.Slots)
            {
                if(pass==0 ? slot.Slot<nextSlot : slot.Slot>=nextSlot)continue;
                ItemAcquisitionOpportunity opportunity;
                acquisitions.TryGetValue(slot.Identity, out opportunity);
                ItemAcquisitionOpportunity fishOpportunity;fishingAcquisitions.TryGetValue(slot.Identity,out fishOpportunity);
                if (!slot.IsCandidate || operations.Ownership.IsProtected(slot.Slot) || attemptedRevision[slot.Slot] == inventory.Revision) continue;
                // Requests execute synchronously on the game thread. Recheck this
                // owner's current source/rules here; the Host then rechecks the
                // same input permission and live resource identity at admission.
                if (!canStartActions()) return;
                ItemOperationResult result = null;
                // Re-evaluate current shop and flags at the same decision point.
                // A disabled/closed sale never creates a reservation against trash.
                if (settings.SellEnabled && inventory.ShopAvailable && sellTypes.Contains(slot.Identity.Type))
                {
                    if (operations.Ownership.SaleBlocked) continue;
                    result = operations.Execute(new SellItemRequest(session, inventory.ShopIdentity, slot));
                }
                // Only a proved not-started result permits lower priority. Apply
                // this rule to every step, including a shop closing at admission.
                if ((result == null || result.State == ItemOperationState.NotApplicable) &&
                    settings.DiscardEnabled && discardTypes.Contains(slot.Identity.Type))
                {
                    if (operations.Ownership.DiscardBlocked) continue;
                    result = operations.Execute(new DiscardItemRequest(session, slot));
                }
                bool fishStore=fishingDemand && FishingMember(slot,fishOpportunity);
                if ((result == null || result.State == ItemOperationState.NotApplicable) &&
                    (fishStore || settings.StackEnabled && slot.MaximumStack > 1 && opportunity != null && opportunity.Contains(slot)))
                {
                    if (operations.Ownership.StoreBlocked) continue;
                    var group = new List<ItemSlotObservation>();ulong fishSlots=0;
                    foreach (ItemSlotObservation candidate in inventory.Slots)
                    {
                        bool fishMember=fishingDemand && FishingMember(candidate,fishOpportunity);
                        bool ordinaryMember=settings.StackEnabled && candidate.MaximumStack>1 && opportunity!=null && opportunity.Contains(candidate);
                        if (candidate.IsCandidate && !operations.Ownership.IsProtected(candidate.Slot) &&
                            candidate.Identity.Equals(slot.Identity) && (fishMember || ordinaryMember))
                        {
                            group.Add(candidate);
                            if (fishMember) fishSlots |= 1UL << candidate.Slot;
                        }
                    }
                    result = operations.Execute(new StoreItemsRequest(session, group,fishSlots==0,fishSlots));
                    // Rejected admission has not consumed a source opportunity.
                    // Executing or a terminal/no-target result does; actual late
                    // receipts remain the operation owner's responsibility.
                    foreach (ItemSlotObservation submitted in group)
                    {
                        attemptedRevision[submitted.Slot]=inventory.Revision;
                        if(result.State!=ItemOperationState.Rejected){opportunity?.Retire(submitted);fishOpportunity?.Retire(submitted);}
                    }
                }
                // Sale/trash may consume a storage member, but later withdrawals
                // must never inherit its storage permission. The host excludes
                // interrupted stacks from automatic retries without reserving
                // their slots. Only actual pending writes retain ownership.
                if (opportunity != null)
                {
                    if (result == null || result.State != ItemOperationState.Rejected) opportunity.Retire(slot);
                    if (opportunity.Count == 0) acquisitions.Remove(slot.Identity);
                }
                // A pause or an inapplicable higher-priority action cannot spend
                // a fish opportunity. Actual submitted storage retired its group.
                if(fishOpportunity!=null)
                {if(result!=null && result.State!=ItemOperationState.Rejected && result.State!=ItemOperationState.NotApplicable)fishOpportunity.Retire(slot);if(fishOpportunity.Count==0)fishingAcquisitions.Remove(slot.Identity);}
                if (result == null) continue;
                attemptedRevision[slot.Slot] = inventory.Revision;
                nextSlot=(slot.Slot+1)%58;
                return; // One admitted attempt per observation; no stale batch walks.
            }
        }
        private bool FishingMember(ItemSlotObservation slot, ItemAcquisitionOpportunity opportunity) =>
            !slot.FishingStorageBlocked && (fishingMode==2 ? slot.Identity.Type==questType : opportunity!=null && opportunity.Contains(slot));

        // Storage proves the exact local movement; existing opportunities alone
        // decide whether its resulting stacks retain storage permission. No new
        // origin, first-age, settings epoch or fishing token is manufactured.
        public void MapConsolidatedAcquisition(long ownerSession, ItemSlotObservation beforeSource, ItemSlotObservation beforeTarget,
            ItemSlotObservation afterSource, ItemSlotObservation afterTarget, ulong tick)
        {
            if (!active || HasFailed || ownerSession != session || source.SessionGeneration != session) return;
            PruneAcquisitions(null, tick); Prune(fishingAcquisitions, null, FishingTime(tick));
            ItemAcquisitionOpportunity opportunity;
            bool mapped = false;
            if (settings.StackEnabled && acquisitions.TryGetValue(beforeSource.Identity, out opportunity))
                mapped |= opportunity.MapTransfer(beforeSource, beforeTarget, afterSource, afterTarget);
            if (fishingMode == 1 && fishingAcquisitions.TryGetValue(beforeSource.Identity, out opportunity))
                mapped |= opportunity.MapTransfer(beforeSource, beforeTarget, afterSource, afterTarget);
            if (mapped)
            {
                attemptedRevision[beforeSource.Slot] = attemptedRevision[beforeTarget.Slot] = Int64.MinValue;
                immediate = true;
            }
        }
        private void PruneAcquisitions(ItemInventoryObservation inventory, ulong tick)
        {Prune(acquisitions,inventory,tick);}
        private ulong FishingTime(ulong tick){return fishingClock?.Invoke()??tick;}
        private static void Prune(Dictionary<ItemIdentity,ItemAcquisitionOpportunity> entries,ItemInventoryObservation inventory,ulong tick)
        {
            if (entries.Count == 0) return;
            var expired = new List<ItemIdentity>();
            foreach (KeyValuePair<ItemIdentity, ItemAcquisitionOpportunity> entry in entries)
            {
                if (inventory != null) entry.Value.Reconcile(inventory);
                if (entry.Value.Count == 0 || unchecked(tick - entry.Value.Started) >= 600) expired.Add(entry.Key);
            }
            foreach (ItemIdentity key in expired) entries.Remove(key);
        }
        private void ResetAttempts() { nextSlot=0;for (int i = 0; i < attemptedRevision.Length; i++) attemptedRevision[i] = Int64.MinValue; }
    }
}
