using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using JueMingR.Platform.Items;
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
                if (i > 0 && !Item.CanStack(items[0], item)) return Result(ItemOperationState.Rejected, "storage-incompatible-source");
                for (int j = 0; j < i; j++) if (ReferenceEquals(item, items[j])) return Result(ItemOperationState.Rejected, "storage-aliased-source");
                items[i] = item; slots[i] = new PlayerItemSlotID.SlotReference(player, PlayerItemSlotID.Inventory0 + source.Slot);
                mask |= 1UL << source.Slot; originalQuantity = checked(originalQuantity + item.stack);
            }
            if (ConsolidationOverlaps(mask) || !ownership.TryBeginStore(request.Session, mask))
                return Result(ItemOperationState.Rejected, "storage-range-busy");
            ItemOperationResult result;
            try
            {
                world.AutomaticOperation = true;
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
                List<Chest> targets = null; long beforeTarget = 0;
                if (Main.netMode == 1)
                {
                    lock (receiptGate) pending = new Pending(worldRequest, player, originalQuantity - bankMoved, bankMoved, Tick, consolidationRevision);
                }
                else
                {
                    // The native operation reuses the scanner scratch list.
                    // This snapshot checks the world's share of the transfer.
                    targets = new List<Chest>();
                    foreach (PositionedChest target in NearbyChests.GetChestsInRangeOf(player.position)) targets.Add(target.chest);
                    beforeTarget = Quantity(targets, identity);
                }
                // Only this already selected group reaches the original overload.
                // No real slot is masked, swapped, cleared, favorited or restored.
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
            catch { result = Result(ItemOperationState.Unconfirmed, "storage-interrupted-after-admission"); }
            finally { world.AutomaticOperation = false; }
            ownership.FinishStore(request.Session, result);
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
                if (current == null || Main.netMode != 1 || Main.ServerSideCharacter || current.Request.Session != world.SessionGeneration ||
                    !ReferenceEquals(world.SessionPlayer, current.Player) || start < 0 || length < 10 || start > buffer.readBuffer.Length - 10) return default(Receipt);
                byte[] data = buffer.readBuffer;
                if (data[start] != 5 || data[start + 1] != current.Player.whoAmI) return default(Receipt);
                int slot = Signed(data, start + 2) - PlayerItemSlotID.Inventory0;
                for (int i = 0; i < current.Request.Sources.Count; i++)
                {
                    if (current.Request.Sources[i].Slot != slot || current.Received[i] || !current.Player.inventoryChestStack[slot]) continue;
                    return new Receipt(current, i, Signed(data, start + 7), data[start + 6], Signed(data, start + 4));
                }
                return default(Receipt);
            }
        }
        internal void AfterMessage(Receipt receipt)
        {
            if (receipt.Batch == null) return;
            lock (receiptGate)
            {
                Pending current = pending;
                if (!ReferenceEquals(current, receipt.Batch) || current.Request.Session != world.SessionGeneration ||
                    !ReferenceEquals(world.SessionPlayer, current.Player) || Main.netMode != 1) return;
                int slot = current.Request.Sources[receipt.Index].Slot;
                Item actual = current.Player.inventory[slot];
                if (current.Player.inventoryChestStack[slot] || actual == null || actual.type != receipt.Type || actual.stack != receipt.Quantity || actual.prefix != receipt.Prefix) return;
                ItemIdentity identity = current.Request.Sources[0].Identity;
                if (receipt.Quantity < 0 || (receipt.Type != 0 && (receipt.Type != identity.Type || receipt.Prefix != identity.Prefix))) current.Invalid = true;
                current.Received[receipt.Index] = true; current.Remaining[receipt.Index] = receipt.Type == 0 ? 0 : receipt.Quantity;
                current.RepliedItems[receipt.Index] = actual;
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
                    bool all = true; int remaining = 0;
                    for (int i = 0; i < current.Received.Length; i++) { all &= current.Received[i]; remaining = checked(remaining + current.Remaining[i]); }
                    if (current.Invalid || remaining > current.OriginalQuantity)
                    {
                        ownership.FinishStore(current.Request.Session, Result(ItemOperationState.Unconfirmed, "unexpected-source-reply"));
                        current.Invalid = true;
                    }
                    else if (all)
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
                            current.ConsolidationStarted = Tick;
                            deferredConsolidations.Add(current);
                            UpdateConsolidations();
                        }
                        return;
                    }
                }
                if (!current.Invalid && !current.TimedOut && unchecked(Tick - current.Started) >= 600)
                {
                    current.TimedOut = true;
                    ownership.FinishStore(current.Request.Session, Result(ItemOperationState.TimedOut, "source-replies-not-complete"));
                    // Stop deadline work. Keep only this finite source group for
                    // actual late replies; no resend and no forced native unlock.
                }
            }
        }
        internal void EndSession() { lock (receiptGate) { pending = null; deferredConsolidations.Clear(); capacityWaits.Clear(); } }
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
            internal readonly int Index, Type, Quantity;
            internal readonly byte Prefix;
            internal Receipt(Pending batch, int index, int type, byte prefix, int quantity)
            { Batch = batch; Index = index; Type = type; Prefix = prefix; Quantity = quantity; }
        }
        internal sealed class Pending
        {
            internal readonly StoreItemsRequest Request;
            internal readonly Player Player;
            internal readonly int OriginalQuantity;
            internal readonly int BankQuantity;
            internal readonly ulong Started;
            internal readonly long ConsolidationRevision;
            internal readonly Vector2 Position;
            internal readonly bool[] Received;
            internal readonly int[] Remaining;
            internal readonly Item[] RepliedItems;
            internal Fragment[] Fragments;
            internal ulong ConsolidationStarted, NextConsolidation;
            internal bool Changed, Invalid, TimedOut;
            internal Pending(StoreItemsRequest request, Player player, int originalQuantity, int bankQuantity, ulong started, long consolidationRevision)
            { Request = request; Player = player; OriginalQuantity = originalQuantity; BankQuantity = bankQuantity; Started = started; Position = player.position;
                ConsolidationRevision = consolidationRevision;
                Received = new bool[request.Sources.Count]; Remaining = new int[request.Sources.Count]; RepliedItems = new Item[request.Sources.Count]; }
        }
    }
}
