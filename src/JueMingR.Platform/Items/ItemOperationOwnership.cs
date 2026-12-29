using System;

namespace JueMingR.Platform.Items
{
    // Game-thread owner for real overlapping operations, not a scheduler. Native
    // receipt data belongs to the Host; only this owner releases conflict ranges.
    public sealed class ItemOperationOwnership
    {
        private const ulong AllInventorySlots = (1UL << 58) - 1;
        private ulong saleSlots, discardSlots, storeSlots, useSlots, coinSlots;
        private long useToken, coinToken, nextUseToken;
        private int useSource = -1;
        private ulong fallInventory;
        private uint fallArmor, fallMisc;
        private long fallToken;
        // Shared by QuickItems, extraction, tools and combat. A delayed native finalizer
        // cannot match a successor from another owner's local counter.
        public long NewUseToken(){if(nextUseToken==long.MaxValue)throw new InvalidOperationException("Use lease exhausted.");return ++nextUseToken;}
        private readonly ulong[] recoverySlots = new ulong[5];
        private long recoveryToken;
        private readonly ulong[] processingSlots = new ulong[5];
        private long processingToken;
        public long Session { get; private set; }
        public ItemOperationResult SaleResult { get; private set; }
        public ItemOperationResult DiscardResult { get; private set; }
        public ItemOperationResult StoreResult { get; private set; }
        public ulong ProtectedSlots { get { return saleSlots | discardSlots | storeSlots | useSlots | coinSlots | recoverySlots[0] | processingSlots[0] | fallInventory; } }
        // Only the real fall equipment endpoints live here. This does not own
        // loadouts, schedule actions, or block unrelated inventory/UI work.
        public bool IsFallEquipmentSlot(bool misc, int slot)
        { return slot>=0 && slot<(misc?5:20) && (((misc?fallMisc:fallArmor) & (1U<<slot))!=0); }
        public bool TryBeginFallEquipment(long generation, ulong inventory, uint armor, uint misc, long token)
        {
            if(generation<=0 || generation!=Session || token<=0 || fallToken!=0 ||
                (inventory&~((1UL<<50)-1))!=0 || (armor&~((1U<<20)-1))!=0 || (misc&~31U)!=0 ||
                (inventory|armor|misc)==0 || (ProtectedSlots&inventory)!=0)return false;
            fallInventory=inventory;fallArmor=armor;fallMisc=misc;fallToken=token;return true;
        }
        public void EndFallEquipment(long generation,long token)
        { if(generation==Session && token==fallToken){fallInventory=0;fallArmor=fallMisc=0;fallToken=0;} }
        public bool TryMoveFallEquipment(long generation,ulong inventory,uint armor,uint misc,long token)
        {
            if(generation<=0 || generation!=Session || token!=fallToken || token<=0 ||
                (inventory&~((1UL<<50)-1))!=0 || (armor&~((1U<<20)-1))!=0 || (misc&~31U)!=0 ||
                (inventory|armor|misc)==0 || ((ProtectedSlots&~fallInventory)&inventory)!=0)return false;
            fallInventory=inventory;fallArmor=armor;fallMisc=misc;return true;
        }
        public bool AnyProtected {get{return (ProtectedSlots|fallArmor|fallMisc|recoverySlots[1]|recoverySlots[2]|recoverySlots[3]|recoverySlots[4]|processingSlots[1]|processingSlots[2]|processingSlots[3]|processingSlots[4])!=0;}}
        public bool HasFallEquipment {get{return fallToken!=0;}}
        public bool OwnsFallEquipment(long generation,long token,bool misc,int slot)
        {return generation>0 && generation==Session && token>0 && token==fallToken && IsFallEquipmentSlot(misc,slot);}
        public bool IsProtected(int account,int slot)
        { return account==5?IsFallEquipmentSlot(false,slot):account==6?IsFallEquipmentSlot(true,slot):account>=0 && account<5 && slot>=0 && slot<(account==0?58:40) && (account==0?IsProtected(slot):((recoverySlots[account]|processingSlots[account])&(1UL<<slot))!=0); }
        // A separate owner from recovery: same finite account masks, but no
        // shared payment bypass, token or cancellation. Unknown results are
        // business facts, not inventory leases once the native writer returns.
        public bool TryBeginProcessing(long generation,ulong[] slots,long token)
        {
            if(generation<=0 || generation!=Session || token<=0 || processingToken!=0 || slots==null || slots.Length!=5)return false;
            if((slots[0]|slots[1]|slots[2]|slots[3]|slots[4])==0)return false;
            for(int a=0;a<5;a++)if((slots[a]&~((1UL<<(a==0?58:40))-1))!=0 || (slots[a]&(a==0?ProtectedSlots:recoverySlots[a]|processingSlots[a]))!=0)return false;
            for(int a=0;a<5;a++)processingSlots[a]|=slots[a];processingToken=token;return true;
        }
        public void EndProcessing(long generation,ulong[] slots,long token)
        {
            if(generation!=Session || token!=processingToken)return;
            for(int a=0;a<5;a++)processingSlots[a]&=~slots[a];processingToken=0;
        }
        public bool TryBeginRecovery(long generation,ulong[] slots,long token)
        {
            if(generation<=0 || generation!=Session || token<=0 || recoveryToken!=0 || slots==null || slots.Length!=5)return false;
            if((slots[0]|slots[1]|slots[2]|slots[3]|slots[4])==0)return false;
            for(int a=0;a<5;a++)if((slots[a]&~((1UL<<(a==0?58:40))-1))!=0 || (slots[a]&(a==0?ProtectedSlots:recoverySlots[a]|processingSlots[a]))!=0)return false;
            for(int a=0;a<5;a++)recoverySlots[a]|=slots[a];recoveryToken=token;return true;
        }
        public void EndRecovery(long generation,ulong[] slots,long token)
        {
            if(generation!=Session || token!=recoveryToken)return;
            for(int a=0;a<5;a++)recoverySlots[a]&=~slots[a];
            recoveryToken=0;
        }
        public bool TryBeginCoins(long generation, ulong slots, long token)
        {
            if (slots == 0 || (slots & ~AllInventorySlots) != 0 || token <= 0 || generation <= 0 ||
                generation != Session || coinSlots != 0 || (ProtectedSlots & slots) != 0) return false;
            coinSlots = slots; coinToken = token; return true;
        }
        public void EndCoins(long generation, long token)
        {
            if (generation == Session && token == coinToken) { coinSlots = 0; coinToken = 0; }
        }
        public bool OwnsCoins(long generation, ulong slots, long token)
        {
            return generation > 0 && generation == Session && token == coinToken && slots != 0 && coinSlots == slots &&
                ((saleSlots | discardSlots | storeSlots | useSlots) & slots) == 0;
        }
        public bool IsUseSlot(int slot) { return slot >= 0 && slot < 50 && (useSlots & (1UL << slot)) != 0; }
        // Planning a finite handoff may inspect a current use source, but not
        // a sale/recovery/transfer range overlapping it. This grants no use.
        public bool OnlyUseProtects(long generation, long token, int slot)
        { return OwnsUse(generation, token) && IsUseSlot(slot) && ((saleSlots | discardSlots | storeSlots | coinSlots | recoverySlots[0] | processingSlots[0] | fallInventory) & (1UL << slot)) == 0; }
        public bool HasUse {get{return useToken!=0;}}
        // A retained native preparation may continue only its current lease;
        // protected slots alone cannot distinguish a later use owner.
        public bool OwnsUse(long generation,long token)
        {return generation>0 && generation==Session && token>0 && token==useToken;}
        // Native cursor use has no inventory source range. Its input lease
        // excludes a concurrent borrowed use without pretending slot 58 is a
        // protected inventory slot or relaxing existing callers' slot contract.
        public bool TryBeginCursorUse(long generation,long token)
        {
            if(token<=0 || generation<=0 || generation!=Session || useToken!=0)return false;
            useToken=token;return true;
        }
        public bool TryBeginUse(long generation, int slot, long token)
        { return TryBeginUse(generation, slot, token, 0); }
        // A native building use can also consume the first selected paint or
        // actuator stack. The primary source remains 0..49; these additional
        // exact inventory slots belong to that same token, not another lease.
        public bool TryBeginUse(long generation, int slot, long token, ulong dependencies)
        {
            if (slot < 0 || slot >= 50 || token <= 0 || generation <= 0 || generation != Session || useToken != 0 ||
                (dependencies & ~AllInventorySlots) != 0 || (ProtectedSlots & (dependencies | (1UL << slot))) != 0) return false;
            useSlots = dependencies | (1UL << slot); useSource = slot; useToken = token; return true;
        }
        // A returned native generation may continue with the SAME held source
        // and token. The native owner must settle its old debit and validate
        // new Item identities first; this owner atomically exchanges only the
        // exact dependency mask, never authorizes input or a second lease.
        public bool TryContinueUse(long generation, int slot, long token, ulong expectedDependencies, ulong dependencies)
        {
            if (slot < 0 || slot >= 50 || useSource != slot || !OwnsUse(generation, token) ||
                (dependencies & ~AllInventorySlots) != 0 ||
                useSlots != (expectedDependencies | (1UL << slot)) ||
                ((ProtectedSlots & ~useSlots) & (dependencies | (1UL << slot))) != 0) return false;
            useSlots = dependencies | (1UL << slot); return true;
        }
        public void EndUse(long generation, long token)
        { if (generation == Session && token == useToken) { useSlots = 0; useToken = 0; useSource = -1; } }
        public bool SaleBlocked { get { return ProtectedSlots != 0; } }
        public bool DiscardBlocked { get { return discardSlots != 0; } }
        public bool StoreBlocked { get { return storeSlots != 0; } }
        // A retained/timed-out Store keeps its exact source mask until its own
        // settlement. Other operation masks cannot authorize batch reception.
        public bool OwnsStore(long generation, int slot)
        { return generation > 0 && generation == Session && slot >= 0 && slot < 58 && (storeSlots & (1UL << slot)) != 0; }

        public void SetSession(long generation)
        {
            if (generation == Session) return;
            // A new native session ends interpretation, not the vanilla transfer.
            // No inventory/lock is restored or cleared by this neutral owner.
            if (saleSlots != 0) SaleResult = Unknown();
            if (discardSlots != 0) DiscardResult = Unknown();
            if (storeSlots != 0) StoreResult = Unknown();
            saleSlots = discardSlots = storeSlots = useSlots = coinSlots = 0; useToken = coinToken = 0;
            useSource = -1;
            fallInventory=0;fallArmor=fallMisc=0;fallToken=0;
            Session = generation;
            Array.Clear(recoverySlots,0,recoverySlots.Length);recoveryToken=0;
            Array.Clear(processingSlots,0,processingSlots.Length);processingToken=0;
            // Old unknown results describe the ended session. A fresh session
            // has no current protected range and must not display them as live.
            if (generation > 0) SaleResult = DiscardResult = StoreResult = null;
        }
        public bool IsProtected(int slot)
        { return slot >= 0 && slot < 58 && (ProtectedSlots & (1UL << slot)) != 0; }
        public bool TryBeginSale(long generation)
        {
            if (generation != Session || generation <= 0 || SaleBlocked) return false;
            saleSlots = AllInventorySlots;
            SaleResult = new ItemOperationResult(ItemOperationState.Executing); return true;
        }
        public bool TryBeginDiscard(long generation, int slot)
        {
            ulong mask = SlotMask(slot);
            if (generation != Session || generation <= 0 || DiscardBlocked || (ProtectedSlots & mask) != 0) return false;
            discardSlots = mask;
            DiscardResult = new ItemOperationResult(ItemOperationState.Executing); return true;
        }
        public bool TryBeginStore(long generation, ulong slots)
        {
            if (slots == 0 || (slots & ~AllInventorySlots) != 0) throw new ArgumentOutOfRangeException(nameof(slots));
            if (generation != Session || generation <= 0 || StoreBlocked || (ProtectedSlots & slots) != 0) return false;
            storeSlots = slots;
            StoreResult = new ItemOperationResult(ItemOperationState.Executing); return true;
        }
        public void FinishSale(long generation, ItemOperationResult result)
        { if (generation == Session && saleSlots != 0) { SaleResult = Validate(result); saleSlots = 0; } }
        public void FinishDiscard(long generation, ItemOperationResult result)
        { if (generation == Session && discardSlots != 0) { DiscardResult = Validate(result); discardSlots = 0; } }
        // Only the game-thread receipt owner may shrink an active batch.
        // Keep the shared native scratch lease until its final reply is sealed.
        public void RetainStoreSources(long generation, ulong remaining)
        {
            if (generation == Session && remaining != 0 && (remaining & ~storeSlots) == 0) storeSlots = remaining;
        }
        public void FinishStore(long generation, ItemOperationResult result, bool waitingForReplies = false)
        {
            if (generation != Session || storeSlots == 0) return;
            StoreResult = Validate(result);
            if (!waitingForReplies) storeSlots = 0;
        }
        private static ItemOperationResult Validate(ItemOperationResult result)
        { return result ?? throw new ArgumentNullException(nameof(result)); }
        private static ItemOperationResult Unknown()
        { return new ItemOperationResult(ItemOperationState.Unconfirmed, reason: "session-ended-before-confirmation"); }
        private static ulong SlotMask(int slot)
        { if (slot < 0 || slot >= 58) throw new ArgumentOutOfRangeException(nameof(slot)); return 1UL << slot; }
    }
}
