using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using JueMingR.Platform.Items;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Items
{
    internal sealed partial class ItemNearbyStorage
    {
        private readonly ItemHostObservation world;
        private readonly ItemOperationOwnership ownership;
        private NativeChestStack nativeStack;
        private readonly object receiptGate = new object();
        private Pending pending;
        // Only the synchronous native stack writer (or its sender's lock)
        // may follow these exact sources while ordinary manual hooks are off.
        // SourceInventory already owns this array; no inventory snapshot.
        private Item[] activeSources;
        internal bool IsActiveSource(Item item)
        {
            if (activeSources != null)
                foreach (Item source in activeSources) if (ReferenceEquals(source,item)) return true;
            return false;
        }
        internal bool AwaitingReplies { get { lock (receiptGate) return pending != null; } }
        private readonly Dictionary<ItemIdentity, CapacityWait> capacityWaits = new Dictionary<ItemIdentity, CapacityWait>();
        private ulong nextCapacityExpiry;
        private Vector2 capacityPosition;
        private int capacityChanged;
        internal bool GuardsReady { get; set; }
        internal ulong Tick { get; set; }

        internal ItemNearbyStorage(ItemHostObservation world, ItemOperationOwnership ownership)
        {
            this.world = world; this.ownership = ownership;
        }
        internal void BindNativeOperation() { nativeStack = new NativeChestStack(); }

        // Both the human and companion supply only their already admitted
        // real slots. Private banks are resolved before the original
        // world-chest operation runs on any remaining slots.
        internal sealed partial class NativeChestStack
        {
            private readonly MethodInfo quickStack;
            private readonly Type sourceType;
            private readonly FieldInfo sourceItems, sourceCount, sourceSlots, sourceBlocked, sourcePosition;

            internal NativeChestStack()
            {
                sourceType = typeof(QuickStacking).GetNestedType("SourceInventory", BindingFlags.NonPublic);
                if (sourceType == null || !sourceType.IsValueType) throw new MissingMemberException("selective-storage-source-abi");
                sourceItems = Field("items", typeof(Item[])); sourceCount = Field("numItems", typeof(int));
                sourceSlots = Field("slots", typeof(PlayerItemSlotID.SlotReference[])); sourceBlocked = Field("transferBlocked", typeof(bool[]));
                sourcePosition = Field("position", typeof(Vector2));
                quickStack = typeof(QuickStacking).GetMethod("QuickStackToNearbyChests", BindingFlags.NonPublic | BindingFlags.Static,
                    null, new[] { typeof(Player), sourceType, typeof(bool) }, null);
                if (quickStack == null || quickStack.ReturnType != typeof(void)) throw new MissingMethodException("selective-storage-operation-abi");
                BindPersonalBanks();
            }

            private FieldInfo Field(string name, Type type)
            {
                FieldInfo field = sourceType.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (field == null || field.FieldType != type) throw new MissingFieldException("selective-storage-" + name);
                return field;
            }

            internal object Prepare(Player player, Item[] items, PlayerItemSlotID.SlotReference[] slots)
            {
                object native = Activator.CreateInstance(sourceType);
                sourceItems.SetValue(native, items); sourceCount.SetValue(native, items.Length); sourceSlots.SetValue(native, slots);
                sourceBlocked.SetValue(native, new bool[items.Length]); sourcePosition.SetValue(native, player.Center);
                return native;
            }

            internal void Execute(Player player, object native) => quickStack.Invoke(null, new[] { (object)player, native, false });
        }
        // Section data installs world chest and dresser origins before it
        // marks terrain loaded. Contents can arrive later. Never infer a miss
        // from an empty inventory, an unopened chest or a partial section.
        private static bool ClientKnowsNoWorldChest(Vector2 position)
        {
            // NearbyChests measures from player.position to (origin+1)*16.
            // Cover every possible origin, including either world edge.
            int x = (int)(position.X / 16), y = (int)(position.Y / 16);
            const int reach = 600 / 16 + 2;
            return x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY &&
                WorldTileKnowledge.RegionKnown(Math.Max(0, x - reach), Math.Max(0, y - reach),
                    Math.Min(Main.maxTilesX, x + reach + 1), Math.Min(Main.maxTilesY, y + reach + 1)) &&
                NearbyChests.GetChestsInRangeOf(position).Count == 0;
        }
        internal ItemOperationResult Execute(StoreItemsRequest request)
        {
            Player player = world.Player;
            if (!GuardsReady || player == null || !world.CanStartActions || request.Session != world.SessionGeneration || world.Busy ||
                player.HasLockedInventory() || Main.ServerSideCharacter) return Result(ItemOperationState.Rejected, "storage-capability-or-native-operation-busy");
            int count = request.Sources.Count;
            ItemIdentity identity = request.Sources[0].Identity;
            CapacityWait wait;
            if (capacityWaits.TryGetValue(identity, out wait) && wait.Position == player.position && Tick < wait.Until)
                return Result(ItemOperationState.Rejected, "recent-no-capacity-awaiting-change");
            var items = new Item[count]; var slots = new PlayerItemSlotID.SlotReference[count];
            ulong mask = 0; int originalQuantity = 0;
            for (int i = 0; i < count; i++)
            {
                ItemSlotObservation source = request.Sources[i];
                if (!source.Identity.Equals(identity) || request.RequireStackable && source.MaximumStack <= 1 || !world.Matches(source)) return Result(ItemOperationState.Rejected, "storage-source-changed");
                Item item = player.inventory[source.Slot];
                // The fishing mask identifies the exact members that asked for
                // bank + world storage. A committed transfer can add evidence
                // after observation without changing this reference or count.
                if ((request.PersonalBankSlots & (1UL << source.Slot)) != 0 && world.ReturnedFish.Contains(item))
                    return Result(ItemOperationState.Rejected, "fishing-source-unconfirmed");
                if (i > 0 && !Item.CanStack(items[0], item)) return Result(ItemOperationState.Rejected, "storage-incompatible-source");
                for (int j = 0; j < i; j++) if (ReferenceEquals(item, items[j])) return Result(ItemOperationState.Rejected, "storage-aliased-source");
                items[i] = item; slots[i] = new PlayerItemSlotID.SlotReference(player, PlayerItemSlotID.Inventory0 + source.Slot);
                mask |= 1UL << source.Slot; originalQuantity = checked(originalQuantity + item.stack);
            }
            if (ConsolidationOverlaps(mask) || !ownership.TryBeginStore(request.Session, mask))
                return Result(ItemOperationState.Rejected, "storage-range-busy");
            ItemOperationResult result;
            Exception failure=null;
            try
            {
                world.AutomaticOperation = true;
                activeSources = items;
                int bankMoved = 0;
                if (request.PersonalBankSlots != 0)
                {
                    int? movedToBank = nativeStack.ExecuteBanks(player, identity, items, slots, request.PersonalBankSlots,
                        bank => BankTargetAdmitted(bank, identity.Type), localPlayerSave: true);
                    if (!movedToBank.HasValue)
                    {
                        // Nothing changed. Wake the finite opportunity on the
                        // usual cadence even if inventory remains identical.
                        world.InvalidateObservation();
                        result = Result(ItemOperationState.Rejected, "player-save-in-progress");
                        ownership.FinishStore(request.Session, result);
                        return result;
                    }
                    bankMoved = movedToBank.Value;
                }
                if (bankMoved == originalQuantity)
                {
                    result = new ItemOperationResult(ItemOperationState.Completed, bankMoved);
                    ownership.FinishStore(request.Session, result);
                    return result;
                }
                // Banks are independent. Only check the world for real
                // leftovers. The local path already takes a target snapshot.
                List<Chest> targets = null;
                if (Main.netMode != 1)
                {
                    targets = new List<Chest>();
                    foreach (PositionedChest target in NearbyChests.GetChestsInRangeOf(player.position)) targets.Add(target.chest);
                }
                if (targets != null ? targets.Count == 0 : ClientKnowsNoWorldChest(player.position))
                {
                    result = new ItemOperationResult(bankMoved == 0 ? ItemOperationState.NotApplicable :
                        ItemOperationState.PartiallyCompleted, bankMoved);
                    ownership.FinishStore(request.Session, result);
                    if (bankMoved == 0) RememberNoCapacity(identity, player.position);
                    return result;
                }
                StoreItemsRequest worldRequest = request;
                if (bankMoved != 0)
                {
                    // A native bank insertion can swap the source Item for
                    // air. Re-read the actual slots before handing anything
                    // to the original world-chest authority or locking it.
                    var remainingItems = new List<Item>();
                    var remainingSlots = new List<PlayerItemSlotID.SlotReference>();
                    var remainingSources = new List<ItemSlotObservation>();
                    for (int i = 0; i < count; i++)
                    {
                        Item actual = slots[i].Item;
                        if (actual.IsAir) continue;
                        ItemSlotObservation source = request.Sources[i];
                        remainingItems.Add(actual); remainingSlots.Add(slots[i]);
                        remainingSources.Add(new ItemSlotObservation(source.Slot, source.Identity, actual.stack,
                            source.MaximumStack, source.Instance, source.Protected));
                    }
                    items = remainingItems.ToArray(); slots = remainingSlots.ToArray();
                    worldRequest = new StoreItemsRequest(request.Session, remainingSources, request.RequireStackable);
                }
                object native = nativeStack.Prepare(player, items, slots);
                long beforeTarget = 0;
                if (Main.netMode == 1)
                {
                    lock (receiptGate)
                    {
                        pending = new Pending(worldRequest, player, originalQuantity - bankMoved, bankMoved, Tick, consolidationRevision);
                        // Fully banked sources will never receive net5. They
                        // leave the lease before the world request is sent.
                        ownership.RetainStoreSources(request.Session, pending.Outstanding);
                    }
                }
                else
                {
                    // The native operation reuses the scanner scratch list.
                    // This snapshot checks the world's share of the transfer.
                    beforeTarget = Quantity(targets, identity);
                }
                // Only this already selected group reaches the original overload.
                // No real slot is masked, swapped, cleared, favorited or restored.
                activeSources = items;
                nativeStack.Execute(player, native);
                if (Main.netMode == 1) return ownership.StoreResult;
                int remaining = 0;
                foreach (ItemSlotObservation source in request.Sources)
                {
                    Item actual = player.inventory[source.Slot];
                    if (!actual.IsAir && (actual.type != identity.Type || actual.prefix != identity.Prefix)) throw new InvalidOperationException("storage-source-replaced");
                    if (!actual.IsAir) remaining = checked(remaining + actual.stack);
                }
                long added = Quantity(targets, identity) - beforeTarget;
                int moved = originalQuantity - remaining;
                result = moved >= bankMoved && remaining >= 0 && added == moved - bankMoved ?
                    new ItemOperationResult(moved == 0 ? ItemOperationState.NotApplicable : remaining == 0 ? ItemOperationState.Completed : ItemOperationState.PartiallyCompleted, moved) :
                    Result(ItemOperationState.Unconfirmed, "local-transfer-conservation-not-confirmed");
            }
            catch (Exception error) { failure=error; result = Result(ItemOperationState.Unconfirmed, "storage-interrupted-after-admission"); }
            finally { activeSources = null; world.AutomaticOperation = false; }
            if (result.State == ItemOperationState.Unconfirmed)
            {
                lock (receiptGate)
                {
                    // Vanilla locks each slot before sending. An exception may
                    // interrupt that loop. Never release an actual in-flight
                    // slot or wait for one that never reached the sender.
                    if (pending != null)
                    {
                        for (int i = 0; i < pending.Received.Length; i++)
                        {
                            int slot = pending.Request.Sources[i].Slot;
                            if (!pending.Received[i] && !player.inventoryChestStack[slot])
                            {
                                pending.Outstanding &= ~(1UL << slot);
                                world.Interrupted.Hold(player.inventory[slot]);
                                pending.Invalid = true;
                            }
                        }
                        if (pending.Outstanding == 0 && pending.Invalid) pending = null;
                        else ownership.RetainStoreSources(request.Session, pending.Outstanding);
                    }
                    else foreach (Item item in items) world.Interrupted.Hold(item);
                    world.InvalidateObservation();
                }
            }
            ownership.FinishStore(request.Session, result, AwaitingReplies);
            if(failure!=null)world.BusinessReport?.Report("items","storage",failure,AwaitingReplies?"awaiting-replies":"unconfirmed");
            if (result.State == ItemOperationState.NotApplicable) RememberNoCapacity(identity, player.position);
            return result;
        }

        private bool BankTargetAdmitted(Chest bank, int type)
        {
            // Restore/processing can hold a concrete bank slot independently
            // of this Store lease. Native Transfer can touch matching partial
            // stacks and empty slots, so keep that bank out when they overlap.
            int account = -bank.index - 1;
            for (int slot = 0; slot < bank.item.Length; slot++)
            {
                Item item = bank.item[slot];
                if ((item.IsAir || item.type == type && item.stack < item.maxStack) &&
                    (ownership.IsProtected(account, slot) || world.ManualMaterials.Contains(item) ||
                    (world.ProcessingProtection?.Invoke(item) ?? false) || (world.AdditionalProtection?.Invoke(item) ?? false)))
                    return false;
            }
            return true;
        }

        // Prefix/postfix observations bracket actual native message application.
        // A cleared lock alone is never a receipt and net85 is never a success ACK.
        internal Receipt BeforeMessage(MessageBuffer buffer, int start, int length)
        {
            lock (receiptGate)
            {
                if (Main.netMode == 1 && start >= 0 && length > 0 && start < buffer.readBuffer.Length && buffer.readBuffer[start] == 32) Interlocked.Exchange(ref capacityChanged, 1);
                Pending current = pending;
                if (current==null && manual!=null) return BeforeManualReply(buffer,start,length);
                if (current == null || Main.netMode != 1 || Main.ServerSideCharacter || current.Request.Session != world.SessionGeneration ||
                    !ReferenceEquals(world.SessionPlayer, current.Player) || !ReferenceEquals(current.Socket, Netplay.Connection?.Socket) || start < 0 || length < 10 || start > buffer.readBuffer.Length - 10) return default(Receipt);
                byte[] data = buffer.readBuffer;
                if (data[start] != 5 || data[start + 1] != current.Player.whoAmI) return default(Receipt);
                int slot = Signed(data, start + 2) - PlayerItemSlotID.Inventory0;
                for (int i = 0; i < current.Request.Sources.Count; i++)
                {
                    if (current.Request.Sources[i].Slot != slot) continue;
                    // Vanilla checks HasLockedInventory for the whole player.
                    // While another source is locked a duplicate could replace
                    // an already returned slot. Never filter a fresh native
                    // lock, a crafting/mouse action, another player or SSC.
                    if (current.Received[i] && !current.Player.inventoryChestStack[slot] &&
                        !Main.LocalPlayerHasPendingInventoryActions()) return new Receipt(true);
                    if (current.Received[i] || !current.Player.inventoryChestStack[slot]) continue;
                    var locked = current.Locked?[i];
                    return new Receipt(current, i, Signed(data, start + 7), data[start + 6], Signed(data, start + 4),
                        MatchesRemainder(locked,buffer,start,length) ? locked : null);
                }
                return default(Receipt);
            }
        }
        internal void AfterMessage(Receipt receipt)
        {
            if(receipt.Batch==null)
            {
                if(receipt.Locked!=null)lock(receiptGate) FollowRemainder(receipt);
                return;
            }
            lock (receiptGate)
            {
                Pending current = pending;
                if (!ReferenceEquals(current, receipt.Batch) || current.Request.Session != world.SessionGeneration ||
                    !ReferenceEquals(world.SessionPlayer, current.Player) || Main.netMode != 1) return;
                int slot = current.Request.Sources[receipt.Index].Slot;
                Item actual = current.Player.inventory[slot];
                if (current.Received[receipt.Index] || current.Player.inventoryChestStack[slot] ||
                    !ReferenceEquals(current.Socket, Netplay.Connection?.Socket)) return;
                var source = current.Request.Sources[receipt.Index];
                bool valid = actual != null && actual.type == receipt.Type && actual.stack == receipt.Quantity && actual.prefix == receipt.Prefix &&
                    (receipt.Type == 0 ? receipt.Quantity == 0 : receipt.Type == source.Identity.Type &&
                        receipt.Prefix == source.Identity.Prefix && receipt.Quantity > 0 && receipt.Quantity <= source.Stack);
                if (!valid) { current.Invalid = true; current.Unconfirmed |= 1UL << slot; }
                else if (receipt.Locked!=null) FollowRemainder(receipt);
                current.Received[receipt.Index] = true;
                current.Outstanding &= ~(1UL << slot);
                current.Remaining[receipt.Index] = valid ? receipt.Quantity : 0;
                current.RepliedItems[receipt.Index] = new Fragment(actual);
                current.Changed = true;
            }
        }
        internal void Update()
        {
            lock (receiptGate)
            {
                if (Interlocked.Exchange(ref capacityChanged, 0) != 0) InvalidateCapacity();
                // Movement must publish a revision before Feature's unchanged-
                // observation early return; checking only Execute cannot wake it.
                if (capacityWaits.Count != 0 && world.Player != null && world.Player.position != capacityPosition)
                    InvalidateCapacity();
                if (capacityWaits.Count != 0 && Tick >= nextCapacityExpiry)
                {
                    var expired = new List<ItemIdentity>(); nextCapacityExpiry = ulong.MaxValue;
                    foreach (var pair in capacityWaits)
                        if (Tick >= pair.Value.Until) expired.Add(pair.Key); else nextCapacityExpiry = Math.Min(nextCapacityExpiry, pair.Value.Until);
                    foreach (ItemIdentity identity in expired) capacityWaits.Remove(identity);
                    if (expired.Count != 0) world.InvalidateObservation();
                }
                UpdateConsolidations();
                Pending current = pending;
                if (current == null) return;
                if (current.Request.Session != world.SessionGeneration || !ReferenceEquals(world.SessionPlayer, current.Player)) { pending = null; return; }
                if (current.Changed)
                {
                    current.Changed = false;
                    // Only the game thread publishes ownership. No inventory
                    // replay or forced unlock follows a malformed applied reply.
                    ownership.RetainStoreSources(current.Request.Session, current.Outstanding);
                    world.InvalidateObservation();
                    int remaining = 0;
                    for (int i = 0; i < current.Received.Length; i++)
                    {
                        remaining = checked(remaining + current.Remaining[i]);
                        ulong bit = 1UL << current.Request.Sources[i].Slot;
                        if ((current.Unconfirmed & bit) == 0) continue;
                        world.Interrupted.Hold(current.RepliedItems[i]?.Item);
                        current.Unconfirmed &= ~bit;
                    }
                    if (current.Invalid || remaining > current.OriginalQuantity)
                    {
                        ownership.FinishStore(current.Request.Session, Result(ItemOperationState.Unconfirmed, "unexpected-source-reply"), current.Outstanding != 0);
                        current.Invalid = true;
                        if (current.Outstanding == 0) pending = null;
                        return;
                    }
                    else if (current.Outstanding == 0)
                    {
                        int moved = current.BankQuantity + current.OriginalQuantity - remaining;
                        ownership.FinishStore(current.Request.Session, new ItemOperationResult(moved == 0 ? ItemOperationState.NotApplicable :
                            remaining == 0 ? ItemOperationState.Completed : ItemOperationState.PartiallyCompleted, moved));
                        // A negative capacity result belongs to the request's
                        // location, never the position where a delayed reply
                        // arrived. A new pickup at B must retain its own chance.
                        if (moved == 0 && current.Player.position == current.Position)
                            RememberNoCapacity(current.Request.Sources[0].Identity, current.Position);
                        // Seal the authoritative result and release Store before
                        // optional local consolidation changes any source count.
                        pending = null;
                        if (current.Fragments != null && ConsolidationIsCurrent(current))
                        {
                            current.ConsolidationStarted = Main.GameUpdateCount;
                            deferredConsolidations.Add(current);
                            UpdateConsolidations();
                        }
                        return;
                    }
                }
                if (!current.Invalid && !current.TimedOut && unchecked(Tick - current.Started) >= 600)
                {
                    current.TimedOut = true;
                    ownership.FinishStore(current.Request.Session, Result(ItemOperationState.TimedOut, "source-replies-not-complete"), waitingForReplies: true);
                    // Stop deadline work. Keep only this finite source group for
                    // actual late replies; no resend and no forced native unlock.
                }
            }
        }
        internal void EndSession()
        {
            lock (receiptGate)
            {
                pending = null;
                if (Main.gameMenu || Main.netMode!=1 || Main.ActiveWorldFileData!=null) manual=null;
                deferredConsolidations.Clear();
                capacityWaits.Clear();
            }
        }
        internal void InvalidateCapacity()
        { lock (receiptGate) { if (capacityWaits.Count == 0) return; capacityWaits.Clear(); world.InvalidateObservation(); } }
        private void RememberNoCapacity(ItemIdentity identity, Vector2 position)
        {
            // A short backoff follows an actual zero-transfer result, including
            // complete authoritative client replies. Unknown local chest content
            // never creates it. New pickups coalesce while waiting; this stores
            // neither a permanent permission nor a quantity to replay.
            if (capacityWaits.Count != 0 && capacityPosition != position) InvalidateCapacity();
            capacityPosition = position;
            if (capacityWaits.Count == 64) capacityWaits.Clear();
            ulong until = Tick + 120;
            capacityWaits[identity] = new CapacityWait(position, until);
            if (capacityWaits.Count == 1 || until < nextCapacityExpiry) nextCapacityExpiry = until;
        }
        private readonly struct CapacityWait
        {
            internal readonly Vector2 Position;
            internal readonly ulong Until;
            internal CapacityWait(Vector2 position, ulong until) { Position = position; Until = until; }
        }
        private static int Signed(byte[] data, int offset) { return unchecked((short)(data[offset] | data[offset + 1] << 8)); }
        private static long Quantity(IEnumerable<Chest> targets, ItemIdentity identity)
        {
            long total = 0;
            foreach (Chest chest in targets) foreach (Item item in chest.item)
                if (item != null && item.type == identity.Type && item.prefix == identity.Prefix) total = checked(total + item.stack);
            return total;
        }
        private static ItemOperationResult Result(ItemOperationState state, string reason) { return new ItemOperationResult(state, reason: reason); }
        internal readonly struct Receipt
        {
            internal readonly Pending Batch;
            internal readonly LockedSource Locked;
            internal Receipt(LockedSource locked,int quantity) : this() { Locked=locked;Quantity=quantity; }
            internal readonly bool Duplicate;
            internal Receipt(bool duplicate) : this() { Duplicate = duplicate; }
            internal readonly int Index, Type, Quantity;
            internal readonly byte Prefix;
            internal Receipt(Pending batch, int index, int type, byte prefix, int quantity, LockedSource locked) : this()
            { Duplicate = false; Batch = batch; Index = index; Type = type; Prefix = prefix; Quantity = quantity; Locked=locked; }
        }
        internal sealed class Pending
        {
            internal readonly StoreItemsRequest Request;
            internal readonly object Socket = Netplay.Connection?.Socket;
            internal ulong Outstanding, Unconfirmed;
            internal readonly Player Player;
            internal readonly int OriginalQuantity;
            internal readonly int BankQuantity;
            internal readonly ulong Started;
            internal readonly long ConsolidationRevision;
            internal readonly Vector2 Position;
            internal readonly bool[] Received;
            internal readonly int[] Remaining;
            // Remaining is the immutable net5 quantity for Store accounting.
            // Local pickups may change the same object after that slot unlocks.
            internal readonly Fragment[] RepliedItems;
            internal LockedSource[] Locked;
            internal Fragment[] Fragments;
            internal uint ConsolidationStarted;
            internal bool Changed, Invalid, TimedOut;
            internal Pending(StoreItemsRequest request, Player player, int originalQuantity, int bankQuantity, ulong started, long consolidationRevision)
            { Request = request; Player = player; OriginalQuantity = originalQuantity; BankQuantity = bankQuantity; Started = started; Position = player.position;
                ConsolidationRevision = consolidationRevision;
                foreach (var source in request.Sources) Outstanding |= 1UL << source.Slot;
                Received = new bool[request.Sources.Count]; Remaining = new int[request.Sources.Count]; RepliedItems = new Fragment[request.Sources.Count]; }
        }
    }
}
