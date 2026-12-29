using System;
using System.Runtime.CompilerServices;
using JueMingR.Platform.Items;
using JueMingR.Platform.Runtime;
using System.Collections.Generic;
using Terraria;
using Terraria.GameInput;
using Microsoft.Xna.Framework.Input;

namespace JueMingR.TerrariaHost.Items
{
    // A finished operation can veto its own automatic retry. A weak key
    // follows a real stack through moves, never owns a slot or retains a
    // discarded Item. Reusing Air or changing type retires that association.
    internal sealed class ItemRetryGuard
    {
        private sealed class Entry { internal int Type, Prefix; }
        private ConditionalWeakTable<Item, Entry> entries;
        internal bool Active => entries != null;
        internal void Clear() { entries = null; }
        internal void Hold(Item item)
        {
            if (item == null || item.IsAir) return;
            if (entries == null) entries = new ConditionalWeakTable<Item, Entry>();
            entries.Remove(item);
            entries.Add(item, new Entry { Type = item.type, Prefix = item.prefix });
        }
        internal bool Contains(Item item)
        {
            Entry entry;
            if (entries == null || item == null || !entries.TryGetValue(item, out entry)) return false;
            if (!item.IsAir && item.type == entry.Type && item.prefix == entry.Prefix) return true;
            entries.Remove(item);
            return false;
        }
        // Only committed native/draft edges call this. A split of a mixed
        // stack cannot identify individual units, so both nonempty parts may
        // contain the disputed quantity. No independent same-type scan.
        internal void FollowClone(Item original, Item current)
        {
            Entry entry;
            if (entries != null && original != null && entries.TryGetValue(original, out entry) &&
                current != null && !current.IsAir &&
                (current.type == entry.Type && current.prefix == entry.Prefix ||
                    current.IsACoin && entry.Type >= 71 && entry.Type <= 74)) Hold(current);
        }
    }

    // All arrays and Item references stay on the game-thread side of the port.
    internal sealed class ItemHostObservation : IItemObservationSource
    {
        internal readonly ItemRetryGuard Interrupted = new ItemRetryGuard();
        // Fish handed to the owner can later return via a different draft.
        // Veto only automatic fishing storage on either side of the handoff.
        // Ordinary pickup stacking, sale and discard retain their own rules.
        internal readonly ItemRetryGuard ReturnedFish = new ItemRetryGuard();
        private readonly List<ItemRetryGuard> retries = new List<ItemRetryGuard>();
        internal void Track(ItemRetryGuard guard) { retries.Add(guard); }
        internal bool HasRetry
        {
            get
            {
                if (Interrupted.Active || ReturnedFish.Active) return true;
                foreach (var guard in retries) if (guard.Active) return true;
                return false;
            }
        }
        internal bool Held(Item item)
        {
            if (Interrupted.Contains(item) || ReturnedFish.Contains(item)) return true;
            foreach (var guard in retries) if (guard.Contains(item)) return true;
            return false;
        }
        internal void Transfer(Item before, Item after)
        {
            if (before == null || after == null || after.IsAir) return;
            Interrupted.FollowClone(before, after);
            ReturnedFish.FollowClone(before, after);
            foreach (var guard in retries) guard.FollowClone(before, after);
        }
        internal event Action<int, Item, Item> SaleRestored;
        // Called only on the known synchronous clone-restore branch of
        // Player.SellItem. Ordinary equal replacements remain independent.
        internal void FollowSaleRestore(int slot, Item before, Item current)
        {
            Transfer(before, current);
            SaleRestored?.Invoke(slot, before, current);
        }
        internal F5.F5FailureReport BusinessReport { get; set; }
        private readonly Func<long> generation;
        private readonly ItemOperationOwnership ownership;
        private readonly Func<bool> canStartActions;
        private readonly Func<bool> canReleaseManualInput;
        private readonly Item[] references = new Item[58];
        private readonly long[] instances = new long[58];
        private ItemSlotObservation[] previous;
        private ItemInventoryObservation cached;
        private long nextInstance, revision, shopIdentity;
        // Mutation hint for finite borrowers. Reading it never samples inventory;
        // native item/slot events and an already-requested observation advance
        // it, so a rejected rescue need not rescan unchanged carried items.
        internal long Revision { get; private set; }
        private Chest previousShop;
        private NPC previousNpc;
        private Player sessionPlayer;
        private Player retryPlayer;
        private object retryWorld, retrySocket;
        private int retryMode;
        private int previousAdmissionGates;
        internal int ManualSlot { get; set; } = -1;
        internal Item ManualItem { get; set; }
        internal readonly HashSet<Item> ManualMaterials = new HashSet<Item>();
        internal int CausalDepth { get; set; }
        internal bool AutomaticOperation { get; set; }
        internal Func<Item, bool> AdditionalProtection { get; set; }
        internal Func<Item, bool> ProcessingProtection { get; set; }
        internal Action<Item[], int> BeforeManualFallSlot { get; set; }
        // StartUse alone may consume this exact rescue-call permission. Slot
        // mutation, material, sale and discard guards never consult it.
        internal Func<Player,Item,bool> AllowsOwnedFallNativeUse { get; set; }
        internal ItemHostObservation(Func<long> generation, ItemOperationOwnership ownership, Func<bool> canStartActions)
            :this(generation,ownership,canStartActions,canStartActions) { }
        internal ItemHostObservation(Func<long> generation, ItemOperationOwnership ownership, Func<bool> canStartActions,Func<bool> canReleaseManualInput)
        { this.generation = generation; this.ownership = ownership; this.canStartActions = canStartActions ?? throw new ArgumentNullException(nameof(canStartActions)); this.canReleaseManualInput=canReleaseManualInput??throw new ArgumentNullException(nameof(canReleaseManualInput)); }
        internal bool CanStartActions { get { return canStartActions(); } }
        public long SessionGeneration { get { return generation(); } }
        internal Player Player
        { get { Player current = SessionPlayer; return current != null && !current.dead ? current : null; } }
        // Receipt/resource identity survives death. New operations must continue
        // to use Player above; this projection grants no action permission.
        internal Player SessionPlayer
        {
            get
            {
                Player current = Main.LocalPlayer;
                return !Main.gameMenu && !Main.dedServ && (Main.netMode == 0 || Main.netMode == 1) && current != null &&
                    current.active && ReferenceEquals(current, sessionPlayer) && current.inventory != null && current.inventory.Length >= 58 ? current : null;
            }
        }
        // A companion's native consumer temporarily owns Main.myPlayer.
        // A split payment still names the registered human session body.
        internal bool OwnsSessionPlayer(Player player)
        {
            return player != null && ReferenceEquals(player, sessionPlayer) &&
                ReferenceEquals(player, Main.ActivePlayerFileData?.Player) && player.active && !Main.gameMenu &&
                !Main.dedServ && (Main.netMode == 0 || Main.netMode == 1);
        }
        internal void BeginSession()
        {
            // A temporary loss of the published world or active body also
            // retires the runtime generation. Only a confirmed identity change
            // permits a rescan to retry a source that may already have paid.
            // A missing socket alone proves neither departure nor replacement.
            Player owner = Main.ActivePlayerFileData?.Player;
            object world = Main.ActiveWorldFileData;
            object socket = Main.netMode == 1 ? Netplay.Connection?.Socket : null;
            if (owner != null && owner.active && world != null)
            {
                bool changed = !ReferenceEquals(owner, retryPlayer) || !ReferenceEquals(world, retryWorld) ||
                    retryMode != Main.netMode || socket != null && retrySocket != null && !ReferenceEquals(socket, retrySocket);
                if (changed) { Interrupted.Clear(); ReturnedFish.Clear(); }
                retryPlayer = owner; retryWorld = world; retryMode = Main.netMode;
                if (changed || socket != null) retrySocket = socket;
            }
            sessionPlayer = Main.LocalPlayer; previous = null; cached = null; previousShop = null; previousNpc = null; ClearManual(); Array.Clear(references, 0, references.Length);
        }
        internal void EndSession() { sessionPlayer = null; cached = null; previous = null; ClearManual(); CausalDepth = 0; }
        private void ClearManual() { ManualSlot = -1; ManualItem = null; ManualMaterials.Clear(); }
        // Gesture retirement is shared by the coin consumer, which deliberately
        // does not request the noncoin inventory/acquisition snapshot. Only real
        // physical release under valid input admission ends these manual facts.
        internal void RefreshManualRelease()
        {
            if (HasManualOperation && Player != null && CausalDepth == 0 && !AutomaticOperation && canReleaseManualInput() &&
                PlayerInput.MouseInfo.LeftButton == ButtonState.Released && PlayerInput.MouseInfo.RightButton == ButtonState.Released) ClearManual();
        }
        internal bool HasManualOperation { get { return ManualSlot >= 0 || ManualMaterials.Count != 0; } }
        internal void InvalidateObservation() { cached = null; Revision++; }
        internal void DiscardUnsubmittedObservation() { cached = null; previous = null; ClearManual(); }
        internal bool Busy
        { get { return CausalDepth != 0 || AutomaticOperation || Main.LocalPlayerHasPendingInventoryActions(); } }

        public bool TryObserve(out ItemInventoryObservation observation)
        { return ReadObservation(out observation, false); }
        // A completed causal scope records facts even while a native operation's
        // admission gate or focus is closed. Its protected slots stay protected;
        // this path never admits an action or postpones capture to a later tick.
        internal bool TryObserveAcquisition(out ItemInventoryObservation observation)
        { return ReadObservation(out observation, true); }
        private bool ReadObservation(out ItemInventoryObservation observation, bool acquisition)
        {
            observation = null;
            Player player = Player;
            if (player == null || CausalDepth != 0 || AutomaticOperation || !acquisition && Main.LocalPlayerHasPendingInventoryActions()) return false;
            RefreshManualRelease();
            Chest shop; NPC npc;
            bool available = TryShop(out shop, out npc);
            // These temporary native gates can change without changing a single
            // inventory value. Their release must wake previously rejected work.
            int admissionGates = (player.HasLockedInventory() ? 1 : 0) | (HasManualOperation ? 2 : 0) |
                (player.itemAnimation > 0 || player.itemTime > 0 ? 4 : 0) | (player.tileEntityAnchor.IsInValidUseTileEntity() ? 8 : 0);
            if (!ReferenceEquals(previousShop, shop) || !ReferenceEquals(previousNpc, npc))
            { previousShop = shop; previousNpc = npc; shopIdentity++; }
            bool changed = previous == null || cached == null || cached.Session != SessionGeneration ||
                cached.ShopAvailable != available || cached.ShopIdentity != shopIdentity || previousAdmissionGates != admissionGates;
            bool referencesChanged = false;
            var current = new ItemSlotObservation[58];
            for (int i = 0; i < current.Length; i++)
            {
                Item item = player.inventory[i];
                if (!ReferenceEquals(item, references[i])) { references[i] = item; instances[i] = ++nextInstance; referencesChanged = true; }
                current[i] = item == null ? new ItemSlotObservation(i, default(ItemIdentity), 0, 0, instances[i], true) :
                    new ItemSlotObservation(i, new ItemIdentity(item.type, item.prefix), item.stack, item.maxStack, instances[i],
                        IsProtected(player, item, i), ReturnedFish.Contains(item));
                if (!changed && !Equal(previous[i], current[i])) changed = true;
            }
            // Ordinary equal-value replacements still get new member identities,
            // without inventing a business revision from reference churn alone.
            // The proved synchronous rejection restoration is accepted separately.
            if (changed || referencesChanged)
            { if (changed) revision++; Revision++; previous = current; cached = new ItemInventoryObservation(SessionGeneration, revision, available, shopIdentity, current); }
            previousAdmissionGates = admissionGates; observation = cached; return true;
        }
        internal bool Matches(ItemSlotObservation observed)
        {
            Player player = Player;
            if (player == null || !CanStartActions || Busy || !observed.IsCandidate || observed.Slot >= player.inventory.Length) return false;
            Item item = player.inventory[observed.Slot];
            return item != null && ReferenceEquals(item, references[observed.Slot]) && observed.Instance == instances[observed.Slot] &&
                item.type == observed.Identity.Type && item.prefix == observed.Identity.Prefix && item.stack == observed.Stack &&
                item.maxStack == observed.MaximumStack && !IsProtected(player, item, observed.Slot);
        }
        // Only the two proven consolidation endpoints need identities here;
        // this is not a new acquisition or a whole-inventory recapture.
        internal ItemSlotObservation ObserveSlot(int slot)
        {
            Player player = Player;
            Item item = player.inventory[slot];
            if (!ReferenceEquals(item, references[slot])) { references[slot] = item; instances[slot] = ++nextInstance; }
            return new ItemSlotObservation(slot, new ItemIdentity(item.type, item.prefix), item.stack, item.maxStack, instances[slot],
                IsProtected(player, item, slot), ReturnedFish.Contains(item));
        }
        internal void AcceptRejectedSaleRestoration()
        {
            Player player = Player;
            if (player == null || previous == null || Busy) return;
            // Only the synchronously verified no-effect native sale calls this.
            // Vanilla restores its 58 cloned slots on rejection. Keep member
            // identities through that exact restoration, never through a later
            // arbitrary equal replacement observed by the ordinary reader.
            for (int i = 0; i < 58; i++)
            {
                Item item = player.inventory[i]; ItemSlotObservation before = previous[i];
                if (item == null || item.type != before.Identity.Type || item.prefix != before.Identity.Prefix ||
                    item.stack != before.Stack || item.maxStack != before.MaximumStack || IsProtected(player, item, i) != before.Protected) return;
            }
            for (int i = 0; i < 58; i++) references[i] = player.inventory[i];
        }
        internal bool MatchesShop(long identity)
        {
            Chest shop; NPC npc;
            return TryShop(out shop, out npc) && identity == shopIdentity && ReferenceEquals(shop, previousShop) && ReferenceEquals(npc, previousNpc);
        }
        internal bool TryShop(out Chest shop, out NPC npc)
        {
            shop = null; npc = null;
            Player player = Player;
            if (player == null || !Main.playerInventory || Main.instance == null || Main.npcShop <= 0 || Main.instance.shop == null || Main.npcShop >= Main.instance.shop.Length ||
                player.talkNPC < 0 || player.talkNPC >= Main.npc.Length) return false;
            NPC current = Main.npc[player.talkNPC];
            Chest currentShop = Main.instance.shop[Main.npcShop];
            if (current == null || !current.active || !current.friendly || currentShop == null || currentShop.item == null || currentShop.item.Length < 39) return false;
            shop = currentShop; npc = current; return true;
        }
        internal bool IsProtected(Player player, Item item, int slot)
        {
            return Interrupted.Contains(item) || item.favorited || slot == player.selectedItem || slot == ManualSlot ||
                ManualMaterials.Contains(item) || ReferenceEquals(item, Main.mouseItem) ||
                player.inventoryChestStack[slot] || ownership.IsProtected(slot) || (ProcessingProtection?.Invoke(item)??false) ||
                (AdditionalProtection != null && AdditionalProtection(item));
        }
        private static bool Equal(ItemSlotObservation a, ItemSlotObservation b)
        { return a.Identity.Equals(b.Identity) && a.Stack == b.Stack && a.MaximumStack == b.MaximumStack &&
            a.Protected == b.Protected && a.FishingStorageBlocked == b.FishingStorageBlocked; }
    }

    internal sealed class ItemSessionProbe : IGameSessionIdentityProbe
    {
        private Player player;
        private object world, socket, token;
        private int mode;
        // Active file publication is the human identity. Main.LocalPlayer may
        // temporarily be an AI while a native hurt/item consumer borrows its slot.
        internal Player OwnerPlayer { get { return Main.ActivePlayerFileData?.Player; } }
        public bool IsSessionActive
        { get { Player current = OwnerPlayer; return !Main.gameMenu && !Main.dedServ && (Main.netMode == 0 || Main.netMode == 1 && Netplay.Connection != null) &&
                    current != null && current.active && Main.ActiveWorldFileData != null; } }
        public object SessionIdentity
        {
            get
            {
                if (!IsSessionActive) return null;
                Player current = OwnerPlayer;
                object currentWorld = Main.ActiveWorldFileData;
                object currentSocket = Main.netMode == 1 ? Netplay.Connection.Socket : null;
                if (token == null || !ReferenceEquals(player, current) || !ReferenceEquals(world, currentWorld) ||
                    !ReferenceEquals(socket, currentSocket) || mode != Main.netMode)
                { player = current; world = currentWorld; socket = currentSocket; mode = Main.netMode; token = new object(); }
                return token;
            }
        }
    }
}
