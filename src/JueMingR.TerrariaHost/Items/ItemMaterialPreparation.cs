using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using JueMingR.TerrariaHost.Tools;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Items
{
    // One short native inventory preparation, not another item scheduler. Its
    // finite endpoints pass to the existing use token and return through the
    // same owner. Only original ItemSlot.LeftClick moves live Items.
    internal sealed partial class ItemMaterialPreparation
    {
        private enum Phase { Idle, Preparing, Ready, Using, Returning, Abandoning, Unknown }
        private enum TailStep { None, Neutral, Press }
        private sealed class Endpoint
        {
            internal int Slot, OriginalType, OriginalStack, Type, Stack;
            internal Item Original, Expected;
        }
        private readonly HostTools tools;
        private readonly Endpoint[] endpoints = new Endpoint[4];
        // Conversion keeps old cleanup plus its confirmed prefix (3+5 or 4+4).
        private readonly int[] forward = new int[5], history = new int[8];
        private int endpointCount, forwardCount, forwardCursor, historyCount, sourceSlot, destination, activeSlot = -1;
        private Player player;
        private Item[] inventory;
        private Item material, displaced, expectedCursor;
        private int materialType, cursorType, cursorStack;
        private long session, token, selection;
        private BlueprintProjectionIdentity identity;
        private Phase phase;
        private bool nativeClick, tailOpen, oldLeft, ownLeft, clickApplied, returnRequested;
        private bool ownsInventory, nativeInventoryChange;
        private long receiptEpoch, tailEpoch;
        private Player pauseTailPlayer;
        private Item[] pauseTailInventory;
        private long pauseTailSession, pauseTailSelection;
        private uint pauseTailWorld;
        private int nativeCalls;
        private bool tailPending, displacedMoved;
        // These are only live carried identities displaced by our own swap.
        // They own no use token or projection and never delay completion.
        private readonly List<Item> abandonedDisplaced = new List<Item>();
        private Player guardPlayer;
        private Item[] guardInventory;
        private long guardSession;
        private TailStep tailStep;
        internal static ItemMaterialPreparation Current { get; private set; }
        internal bool HasWork { get { return phase != Phase.Idle; } }
        internal bool Ready { get { return phase == Phase.Ready; } }
        internal long ReceiptEpoch { get { return receiptEpoch; } }
        internal bool ReadyTicketCurrent(Player p, BlueprintProjectionIdentity target, long epoch, Item expected)
        { return epoch==receiptEpoch && phase==Phase.Ready && identity!=null && identity.Equals(target) &&
            ReferenceEquals(material,expected) && SameSession(p) && !tailPending && !returnRequested && !ownsInventory &&
            tools.SelectionIntent==selection && !PhysicalInput && ExpectedCurrent(false,false) && PreparationItemsNotPending() && Main.mouseItem.IsAir; }
        internal bool Using { get { return phase == Phase.Using; } }
        internal bool Returning { get { return phase == Phase.Returning; } }
        internal bool Unknown { get { return phase == Phase.Unknown; } }
        internal bool Abandoning { get { return phase == Phase.Abandoning; } }
        internal bool ObservesRetainedSelection(HostTools owner, Player p)
        {
            // A failed Build may still be Using while vanilla consumes its
            // selection buffer/animation. Observe the real Select now, before
            // that edge disappears; this grants no failed-session actions.
            // The read accepts only the declared native debit without settling
            // it. Returning keeps its strict, already settled endpoints.
            if (!ReferenceEquals(owner, tools) || !OnGameThread || !tools.Runtime.HasFailed ||
                !SameSession(p) || !tools.MatchesRetainedSession(p)) return false;
            if (phase == Phase.Returning) return ExpectedCurrent(false, false);
            return phase == Phase.Using && tools.Use.Building && tools.Use.Operation == token && ExpectedCurrent(true, false);
        }
        // Retain only business intent across this owner's native inventory
        // sequence. This grants no ToolUse, source or consumer permission;
        // every action still requires its ordinary closed/empty-cursor gate.
        internal bool RetainsBuildIntent(Player p)
        {
            if (!OnGameThread) return false;
            if (pauseTailPlayer != null && (!Main.gamePaused || Main.GameUpdateCount != pauseTailWorld ||
                !tools.Runtime.IsSessionActive || pauseTailSession != tools.Runtime.Generation ||
                !ReferenceEquals(pauseTailPlayer, tools.Items.World.SessionPlayer) || !ReferenceEquals(pauseTailInventory, pauseTailPlayer.inventory) ||
                tools.SelectionIntent != pauseTailSelection || PhysicalInput || Main.playerInventory || Main.mouseItem == null || !Main.mouseItem.IsAir))
                ClearPauseIntentTail();
            // Closure can finish in vanilla's paused UI tail, including after
            // Return has destroyed the receipt. Only the same paused world
            // epoch retains intent; no token, Item permission or UI click is
            // resurrected, and the next actual world step expires this tail.
            if (phase == Phase.Idle) return ReferenceEquals(p, pauseTailPlayer) && pauseTailPlayer != null;
            return (phase == Phase.Preparing || phase == Phase.Returning || phase == Phase.Ready) && ReferenceEquals(p, player) &&
                SameSessionIdentity(p) && tools.Items.Ownership.OwnsUse(session, token) && !PhysicalInput &&
                tools.SelectionIntent == selection && Main.playerInventory == ownsInventory && ExpectedCurrent(false, false);
        }
        private void ClearPauseIntentTail()
        { pauseTailPlayer = null; pauseTailInventory = null; pauseTailSession = pauseTailSelection = 0; }
        internal Item Material { get { return material; } }
        internal string Reason { get; private set; }
        internal Func<int, int> UseConsumptionMaximum;
#if DEBUG
        internal long NativeClicks { get; private set; }
        internal long NativeNeutralTails { get; private set; }
#endif
        internal ulong Slots
        {
            get { ulong result = 0; for (int i = 0; i < endpointCount; i++) result |= 1UL << endpoints[i].Slot; return result; }
        }
        internal ItemMaterialPreparation(HostTools tools)
        { this.tools = tools ?? throw new ArgumentNullException(nameof(tools)); Current = this; }

        internal bool TryPrepare(Player p, int sourceSlot, int destination, BlueprintProjectionIdentity identity, out int currentSlot)
        {
            currentSlot = -1;
            if (!OnGameThread || p == null || identity == null || nativeCalls != 0 || lifecycleCalls != 0 || tailPending || destination != 0 && destination != 54) return false;
            ObserveInventory(p);
            if (HasWork)
            {
                if (!SameSessionIdentity(p)) { ClearSession(); return false; }
                if (phase == Phase.Unknown || phase == Phase.Abandoning) return false;
                if (!InputOwnershipCurrent()) return false;
                if (this.destination != destination ||
                    sourceSlot >= 0 && (sourceSlot >= 50 || !ReferenceEquals(p.inventory[sourceSlot], material)))
                { RequestReturn(); return false; }
                if (!ExpectedCurrent(phase == Phase.Using)) { LoseIdentity("material-preparation-identity-changed", PhysicalInput); return false; }
                if (!PreparationItemsNotPending()) { Reason = "material-preparation-endpoint-pending"; return false; }
                if (Reason == "material-preparation-endpoint-pending") Reason = null;
                if ((phase == Phase.Ready || phase == Phase.Using) && material != null && !material.IsAir && Main.mouseItem.IsAir)
                { currentSlot = MaterialSlot(); if (currentSlot >= 0) this.identity = identity; return currentSlot >= 0; }
                return false;
            }
            if (sourceSlot < 0 || sourceSlot >= 50 || sourceSlot >= p.inventory.Length || !StartAllowed(p) ||
                !EndpointAvailable(p, sourceSlot) || !tools.BuildInventoryEligible(sourceSlot, p.inventory[sourceSlot])) return false;
            var desired = p.inventory[sourceSlot];
            if (desired == null || desired.IsAir || destination >= p.inventory.Length ||
                destination == 54 && !desired.FitsAmmoSlot() || !EndpointAvailable(p, destination)) return false;
            int buffer = -1;
            var oldDestination = p.inventory[destination];
            if (sourceSlot != destination && !oldDestination.IsAir && (Item.CanStack(desired, oldDestination) || Item.CanStack(oldDestination, desired)))
            {
                // Isolate the old same-type stack before P ever reaches it.
                // A full main inventory is still usable when a third endpoint
                // C cannot stack with P/B: D,T,S,D rotates C into S and B into T.
                for (int pass = 0; pass < 2 && buffer < 0; pass++)
                    for (int slot = 0; slot < 50; slot++)
                    {
                        if (slot == sourceSlot || slot == destination || !EndpointAvailable(p, slot)) continue;
                        var candidate = p.inventory[slot];
                        if (pass == 0 ? candidate.IsAir : !candidate.IsAir &&
                            !Item.CanStack(candidate, desired) && !Item.CanStack(desired, candidate) &&
                            !Item.CanStack(candidate, oldDestination) && !Item.CanStack(oldDestination, candidate)) { buffer = slot; break; }
                    }
                if (buffer < 0) return false;
            }
            player = p; inventory = p.inventory; session = tools.Runtime.Generation; selection = tools.SelectionIntent;
            presentationSlot = p.selectedItem; presentationItem = presentationSlot >= 0 && presentationSlot < p.inventory.Length ? p.inventory[presentationSlot] : null;
            receiptEpoch++; displacedMoved = false;
            this.sourceSlot = sourceSlot; this.destination = destination; this.identity = identity;
            material = desired; materialType = desired.type; displaced = destination >= 50 && sourceSlot != destination ? oldDestination : null;
            endpointCount = forwardCount = forwardCursor = historyCount = 0;
            AddEndpoint(sourceSlot); if (destination != sourceSlot) AddEndpoint(destination); if (buffer >= 0) AddEndpoint(buffer);
            CaptureCursor(Main.mouseItem);
            token = tools.Items.Ownership.NewUseToken();
            if (!tools.Items.Ownership.TryBeginUse(session, sourceSlot, token, Slots)) { ResetReceipt(); return false; }
            if (sourceSlot == destination) phase = Phase.Ready;
            else if (buffer >= 0)
            { forward[forwardCount++] = destination; forward[forwardCount++] = buffer; forward[forwardCount++] = sourceSlot; forward[forwardCount++] = destination; phase = Phase.Preparing; }
            else
            {
                forward[forwardCount++] = sourceSlot; forward[forwardCount++] = destination;
                if (!oldDestination.IsAir) forward[forwardCount++] = sourceSlot;
                phase = Phase.Preparing;
            }
            Reason = null;
            if (phase == Phase.Ready) { currentSlot = sourceSlot; return true; }
            return false;
        }

        private bool OnGameThread { get { return Thread.CurrentThread.ManagedThreadId == tools.Items.ThreadId; } }
        private bool SameSessionIdentity(Player p)
        { return p != null && session > 0 && session == tools.Runtime.Generation && session == tools.Items.Ownership.Session && ReferenceEquals(player, p) &&
            ReferenceEquals(p, tools.Items.World.SessionPlayer) && ReferenceEquals(inventory, p.inventory); }
        private bool SameSession(Player p)
        { return SameSessionIdentity(p) && tools.Items.Ownership.OwnsUse(session, token); }
        private bool PhysicalInput
        {
            get
            {
                return tools.ManualLeft || tools.ManualRight || PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed ||
                    PlayerInput.MouseInfo.RightButton == ButtonState.Pressed || PlayerInput.Triggers.Current.SmartSelect ||
                    PlayerInput.Triggers.Current.Inventory || PlayerInput.Triggers.Current.Throw || Main.keyState.IsKeyDown(Keys.Escape);
            }
        }
        private static bool Modifiers
        { get { return Main.keyState.IsKeyDown(Keys.LeftShift) || Main.keyState.IsKeyDown(Keys.RightShift) ||
            Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl) ||
            Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt); } }
        private bool StartAllowed(Player p)
        {
            return tools.Runtime.IsSessionActive && tools.Input.CanRunAutomaticActions && !tools.Use.Active && !tools.Items.Ownership.HasUse &&
                tools.CanRetainUse(p, false) && OrdinaryInventoryUi(p) && !PhysicalInput && !Modifiers && p.itemAnimation == 0 && p.itemTime == 0 && p.reuseDelay == 0 &&
                !p.selectedItemState.HasActiveOverride && !p.selectedItemState.HasBufferedChange &&
                !Main.LocalPlayerHasPendingInventoryActions() && Main.mouseItem != null && Main.mouseItem.IsAir && PreparationItemNotPending(Main.mouseItem);
        }
        private bool EndpointAvailable(Player p, int slot)
        {
            var item = p.inventory[slot];
            return item != null && !p.inventoryChestStack[slot] && !tools.Items.Ownership.IsProtected(slot) &&
                !tools.Items.World.ManualMaterials.Contains(item) && !tools.ProtectedAfterYield(item) && PreparationItemNotPending(item);
        }
        private bool PreparationItemNotPending(Item item)
        { return item != null && !(tools.BuildPendingMaterial?.Invoke(item) ?? false); }
        private bool PreparationItemsNotPending()
        {
            // A detached native 109/110 receipt is a different owner from
            // our use token. Recheck every live endpoint, including Air, and
            // the actual cursor before our precise ItemSlot bypass can move
            // anything. A newly pending source waits in place; no old stack
            // or click history is replayed to get around its decoder.
            if (!PreparationItemNotPending(Main.mouseItem)) return false;
            for (int i = 0; i < endpointCount; i++)
                if (!PreparationItemNotPending(inventory[endpoints[i].Slot])) return false;
            return true;
        }
        private void AddEndpoint(int slot)
        {
            var value = inventory[slot];
            endpoints[endpointCount++] = new Endpoint { Slot = slot, Original = value, OriginalType = value.type, OriginalStack = value.stack,
                Expected = value, Type = value.type, Stack = value.stack };
        }
        private Endpoint At(int slot)
        { for (int i = 0; i < endpointCount; i++) if (endpoints[i].Slot == slot) return endpoints[i]; return null; }
        private void CaptureCursor(Item value)
        { expectedCursor = value; cursorType = value?.type ?? 0; cursorStack = value?.stack ?? 0; }
        private static bool Air(int type, int stack) { return type <= 0 || stack <= 0; }
        private static bool Matches(Item value, Item expected, int type, int stack)
        {
            if (value == null) return false;
            if (Air(type, stack)) return value.IsAir;
            return ReferenceEquals(value, expected) && value.type == type && value.stack == stack;
        }
        private bool ExpectedCurrent(bool consume, bool update = true)
        {
            if (!SameSession(player) || !Matches(Main.mouseItem, expectedCursor, cursorType, cursorStack)) return false;
            for (int i = 0; i < endpointCount; i++)
            {
                var endpoint = endpoints[i];
                var current = inventory[endpoint.Slot];
                if (Matches(current, endpoint.Expected, endpoint.Type, endpoint.Stack)) continue;
                if (!consume || current == null) return false;
                int maximum = UseConsumptionMaximum?.Invoke(endpoint.Slot) ?? 0;
                int remaining = current.IsAir ? 0 : current.stack;
                bool realRemainder = ReferenceEquals(current, endpoint.Expected) && (current.IsAir || current.type == endpoint.Type) ||
                    current.IsAir && endpoint.Expected.IsAir;
                if (maximum <= 0 || !realRemainder || remaining < 0 || remaining >= endpoint.Stack || endpoint.Stack - remaining > maximum) return false;
                if (!update) continue;
                // Each declared native generation has its own independent
                // common budget. Observe its actual monotone remainder here,
                // including held B or accessory paint, not just primary P.
                // Update that Item's original return endpoint as well: a
                // legal consume never becomes a promise to recreate old B/C.
                for (int origin = 0; origin < endpointCount; origin++)
                    if (ReferenceEquals(endpoints[origin].Original, endpoint.Expected))
                    {
                        endpoints[origin].Original = current; endpoints[origin].OriginalType = current.type; endpoints[origin].OriginalStack = current.stack;
                        break;
                    }
                endpoint.Expected = current; endpoint.Type = current.type; endpoint.Stack = current.stack;
            }
            return true;
        }
        private int MaterialSlot()
        {
            for (int i = 0; i < endpointCount; i++)
                if (ReferenceEquals(inventory[endpoints[i].Slot], material) && material.type == materialType && material.stack > 0) return endpoints[i].Slot;
            return -1;
        }
        internal bool TryReadSupply(Player p, int type, int targetDestination, out int slot)
        {
            slot = -1;
            if ((phase != Phase.Ready && phase != Phase.Using) || nativeCalls != 0 || tailPending || destination != targetDestination ||
                material == null || material.type != type || material.stack <= 0 || !SameSession(p) || PhysicalInput ||
                tools.SelectionIntent != selection || Main.playerInventory != ownsInventory || !ExpectedCurrent(phase == Phase.Using, false) ||
                !PreparationItemsNotPending() || Main.mouseItem == null || !Main.mouseItem.IsAir) return false;
            slot = MaterialSlot(); return slot >= 0;
        }
        internal bool ObserveUseConsumption(long useToken)
        {
            // Planning reads do not advance this receipt. The checked native
            // generation must settle its own real remainder before a later
            // flight installs another one-use budget on the same lease.
            return OnGameThread && phase == Phase.Using && token == useToken && nativeCalls == 0 && !tailPending &&
                tools.Items.Ownership.OwnsUse(session, useToken) && SameSessionIdentity(player) && ExpectedCurrent(true);
        }
        internal bool TryCompleteSettledEmptyUse(long useToken)
        {
            // Only the returned, positively confirmed native consumer may call
            // this after ObserveUseConsumption settled its exact debit. Empty
            // paint endpoints already at their updated originals have no inverse
            // ItemSlot work; clicking them would delay vanilla's next material.
            if (!OnGameThread || phase != Phase.Using || useToken <= 0 || token != useToken || destination != 54 ||
                !tools.Runtime.IsSessionActive || tools.Runtime.HasFailed || !tools.Input.CanRunAutomaticActions ||
                !tools.Use.Building || tools.Use.Operation != useToken || tools.Use.InNativeUse ||
                !SameSession(player) || tools.SelectionIntent != selection || PhysicalInput ||
                nativeCalls != 0 || lifecycleCalls != 0 || cursorSyncCalls != 0 || nativeClick || nativeInventoryChange ||
                tailOpen || tailPending || tailStep != TailStep.None || activeSlot >= 0 || ownsInventory || Main.playerInventory ||
                converting || returnRequested || endpointCount == 0 || historyCount == 0 || material == null || !material.IsAir ||
                Main.mouseItem == null || !Main.mouseItem.IsAir || Main.LocalPlayerHasPendingInventoryActions() ||
                !ExpectedCurrent(false, false) || !PreparationItemsNotPending()) return false;
            for (int i = 0; i < endpointCount; i++)
            {
                var endpoint = endpoints[i]; var current = inventory[endpoint.Slot];
                // Include the original source, which ordinary FinishReturn need
                // not compare. A displaced nonempty 54, tool, remainder or any
                // pending/manual endpoint must retain its real inverse route.
                if (!Air(endpoint.OriginalType, endpoint.OriginalStack) || !Air(endpoint.Type, endpoint.Stack) ||
                    !current.IsAir || !Matches(current, endpoint.Original, endpoint.OriginalType, endpoint.OriginalStack) ||
                    player.inventoryChestStack[endpoint.Slot] || tools.Items.World.ManualMaterials.Contains(current) ||
                    tools.ProtectedAfterYield(current)) return false;
            }
            // The existing ToolUse still owns this exact token and its source
            // through vanilla's natural animation/selection tail. Forget only
            // the completed preparation receipt; EndUse remains ToolUse's job.
            // This grants no successor, input, inventory move or failed-runtime
            // work, and leaves every nonempty return program unchanged.
            ResetReceipt(); return true;
        }
        internal bool IsDisplaced(Item item)
        { return item != null && !item.IsAir && (HasWork && ReferenceEquals(item, displaced) || abandonedDisplaced.Contains(item)); }
        internal void ObserveInventory(Player p)
        {
            if (!OnGameThread) return;
            if (phase == Phase.Unknown) FinishAbandonment();
            if (abandonedDisplaced.Count == 0) return;
            if (p == null || !ReferenceEquals(p, guardPlayer) || !ReferenceEquals(p.inventory, guardInventory) || guardSession != tools.Runtime.Generation)
            { abandonedDisplaced.Clear(); guardPlayer = null; guardInventory = null; guardSession = 0; return; }
            // Never sample half of a synchronous ItemSlot swap. Outside that
            // stack one complete carried/cursor observation retires dead refs.
            if (nativeCalls != 0 || tailPending) return;
            for (int at = abandonedDisplaced.Count - 1; at >= 0; at--)
            {
                var item = abandonedDisplaced[at]; bool carried = ReferenceEquals(Main.mouseItem, item);
                for (int slot = 0; !carried && slot < Math.Min(58, p.inventory.Length); slot++) carried = ReferenceEquals(p.inventory[slot], item);
                if (item.IsAir || !carried) abandonedDisplaced.RemoveAt(at);
            }
        }
        internal bool NativeMutation { get { return nativeClick || nativeCalls != 0; } }
        internal void AfterManualMutation(Item beforeSlot, Item beforeCursor, Item afterSlot, Item afterCursor, bool mainInventory)
        {
            if (!OnGameThread || NativeMutation || !mainInventory || guardPlayer == null) return;
            // This callback comes only from an actual physical native command,
            // never inventory publication, release, hover or our own click.
            for (int at = abandonedDisplaced.Count - 1; at >= 0; at--)
            {
                var item = abandonedDisplaced[at];
                if (!ReferenceEquals(item, beforeSlot) && !ReferenceEquals(item, beforeCursor)) continue;
                bool delivered = false;
                for (int slot = 0; slot < Math.Min(50, guardInventory.Length); slot++)
                    if (ReferenceEquals(guardInventory[slot], item) || item.IsAir && ReferenceEquals(guardInventory[slot], afterSlot))
                    { delivered = true; break; }
                if (delivered) abandonedDisplaced.RemoveAt(at);
            }
        }
        internal sealed class ManualSortState
        {
            internal Item[] Items;
            internal int[] Slots, Types, Stacks;
            internal bool[] Favorites;
        }
        internal void AfterManualReplacement(Item before, Item after, bool mainInventory)
        {
            if (!OnGameThread || NativeMutation || !mainInventory || guardPlayer == null ||
                before == null || ReferenceEquals(before, after)) return;
            // The panel commits preallocated replacements, unlike ItemSlot's
            // reference swap. Only an actual changed source loses its abandoned
            // return duty; cloning an unrelated slot is not manual acceptance.
            abandonedDisplaced.Remove(before);
        }
        internal ManualSortState ManualSortItems()
        {
            if (abandonedDisplaced.Count == 0 || NativeMutation || guardInventory == null) return null;
            var state = new ManualSortState { Items = abandonedDisplaced.ToArray(), Slots = new int[abandonedDisplaced.Count],
                Types = new int[abandonedDisplaced.Count], Stacks = new int[abandonedDisplaced.Count], Favorites = new bool[abandonedDisplaced.Count] };
            for (int at = 0; at < state.Items.Length; at++)
            { var item = state.Items[at]; state.Slots[at] = Array.IndexOf(guardInventory, item); state.Types[at] = item.type;
                state.Stacks[at] = item.stack; state.Favorites[at] = item.favorited; }
            return state;
        }
        internal void AfterManualSort(ManualSortState involved)
        {
            if (!OnGameThread || NativeMutation || guardInventory == null) return;
            for (int at = 0; at < involved.Items.Length; at++)
            {
                var item = involved.Items[at]; int slot = Array.IndexOf(guardInventory, item);
                bool changed = slot != involved.Slots[at] || item.type != involved.Types[at] || item.stack != involved.Stacks[at];
                // Sort ignores hotbar slots; SortAmmo may independently move
                // or merge one. An unrelated sort cannot requalify an untouched
                // hotbar Item merely because it is already in the main bag.
                bool ordinary = involved.Slots[at] >= 10 && involved.Slots[at] < 50 && !involved.Favorites[at];
                if ((ordinary || changed) && (item.IsAir || slot >= 0 && slot < 50)) abandonedDisplaced.Remove(item);
            }
        }
        internal bool OwnsEndpoint(Item[] array, int slot)
        { return HasWork && phase != Phase.Unknown && phase != Phase.Abandoning && ReferenceEquals(array, inventory) && At(slot) != null && ExpectedCurrent(phase == Phase.Using, false); }
        internal bool AllowsNativeSlot(Item[] array, int context, int slot)
        { return nativeClick && activeSlot == slot && ReferenceEquals(array, inventory) && context == (slot >= 54 ? 2 : 0) &&
            Main.mouseLeft && Main.mouseLeftRelease && OwnsEndpoint(array, slot) && PreparationItemsNotPending(); }

        internal bool TryAdoptUse(long nextToken, int toolSlot, ulong materialSlots)
        {
            if (!OnGameThread || phase != Phase.Ready || nextToken <= 0 || toolSlot < 0 || toolSlot >= 50 ||
                !SameSessionIdentity(player) || tailOpen || ownsInventory || !InputOwnershipCurrent() || !ExpectedCurrent(false) ||
                !PreparationItemsNotPending() || !Main.mouseItem.IsAir) return false;
            // No callback or native consumer runs in this single-threaded
            // transfer. A later EndUse(old) cannot release the new unique token.
            tools.Items.Ownership.EndUse(session, token);
            if (!tools.Items.Ownership.TryBeginUse(session, toolSlot, nextToken, materialSlots | Slots))
            { LoseIdentity("material-preparation-use-handoff", false); return false; }
            token = nextToken; phase = Phase.Using; return true;
        }
        internal void ReturnUse(long oldToken)
        { ReturnUseCore(oldToken,null); }
        internal bool TryReturnUseReady(long oldToken,BlueprintProjectionIdentity nextIdentity)
        {
            if(phase!=Phase.Using || token!=oldToken || nextIdentity==null || nextIdentity.SessionGeneration!=session ||
                nativeCalls!=0 || tailPending || ownsInventory || returnRequested)return false;
            ReturnUseCore(oldToken,nextIdentity);
            return phase==Phase.Ready;
        }
        internal bool TryReturnUseDiscovery(long oldToken)
        {
            if (phase != Phase.Using || token != oldToken || nativeCalls != 0 || tailPending || ownsInventory || returnRequested) return false;
            ReturnUseCore(oldToken, null, true);
            return phase == Phase.Ready;
        }
        private void ReturnUseCore(long oldToken,BlueprintProjectionIdentity nextIdentity, bool discovery = false)
        {
            if (!OnGameThread || phase != Phase.Using || token != oldToken || !SameSessionIdentity(player)) return;
            if (!InputOwnershipCurrent()) return;
            if (!ExpectedCurrent(true)) { LoseIdentity("material-preparation-used-source-changed", PhysicalInput); return; }
            // Freeze every actual endpoint remainder. A prepared original
            // tool or accessory source can legally consume too; the declared
            // per-slot vector above is the only authority to accept that loss.
            for (int i = 0; i < endpointCount; i++)
            {
                var endpoint = endpoints[i];
                var value = inventory[endpoint.Slot]; endpoint.Expected = value; endpoint.Type = value.type; endpoint.Stack = value.stack;
            }
            tools.Items.Ownership.EndUse(session, oldToken);
            long nextToken = tools.Items.Ownership.NewUseToken();
            if (!tools.Items.Ownership.TryBeginUse(session, sourceSlot, nextToken, Slots))
            { LoseIdentity("material-preparation-return-handoff", false); return; }
            token = nextToken; UseConsumptionMaximum = null;
            // Ready owns inventory endpoints, never gameplay input. Discovery
            // deliberately owns no completed projection; Host must bind a new
            // current target before adopting the next real use token.
            if(nextIdentity!=null || discovery){identity=nextIdentity;phase=Phase.Ready;return;}
            phase = Phase.Returning;
            if (historyCount == 0) FinishReturn();
        }
        internal void RequestReturn()
        {
            if (!HasWork || !OnGameThread) return;
            if (phase == Phase.Unknown || phase == Phase.Abandoning) return;
            if (!InputOwnershipCurrent()) return;
            if (phase == Phase.Using) return;
            // Invalidations can arrive from the native slot observer inside
            // this draw epoch. Record its completed swap before reversing the
            // finite history; do not interpret that same click as an undo.
            if (tailOpen) { returnRequested = true; return; }
            if (!ExpectedCurrent(false)) { LoseIdentity("material-preparation-return-identity", false); return; }
            phase = Phase.Returning;
            if (!tailOpen && historyCount == 0) FinishReturn();
        }
        internal bool Blocks(BlueprintProjectionIdentity value) { return HasWork && identity != null && identity.Equals(value); }
        internal void ClearSession()
        {
            if (!OnGameThread) return;
            ClearPauseIntentTail();
            RestoreHiddenPresentation();
            RestoreBorrowedInput();
            // Only an unchanged, still-owned UI with an empty cursor can be
            // closed. An occupied cursor is handed to the player in the real
            // open inventory; closing it would trigger vanilla GetOrDropItem.
            if (ownsInventory && SameSession(player) && !PhysicalInput && tools.SelectionIntent == selection &&
                Main.mouseItem != null && Main.mouseItem.IsAir && OrdinaryInventoryUi(player)) CloseNativeInventory();
            ClearPauseIntentTail();
            ownsInventory = false;
            if (session > 0) tools.Items.Ownership.EndUse(session, token);
            abandonedDisplaced.Clear(); guardPlayer = null; guardInventory = null; guardSession = 0;
            cursorHandoff = null; cursorPlayer = null; cursorOriginal = cursorClone = null;
            ResetReceipt();
        }
        private void LoseIdentity(string reason, bool manual)
        {
            ClearPauseIntentTail();
            RestoreHiddenPresentation();
            RestoreBorrowedInput(); Reason = reason;
            if (!manual && ownsInventory && SameSession(player) && Main.mouseItem != null && Main.mouseItem.IsAir &&
                OrdinaryInventoryUi(player)) CloseNativeInventory();
            // Never reopen after an external close or close a UI the player
            // has taken over. With a live cursor, leave the native UI open.
            ownsInventory = false;
            if (session > 0 && session == tools.Items.Ownership.Session)
            {
                // No inverse clicks after an unexplained change. Retain only
                // the actual material identities for automatic preparation,
                // never Air, displaced inventory positions or replacement Items.
                if (!manual)
                {
                    tools.InterruptedPreparation.Hold(material);
                    tools.InterruptedPreparation.Hold(conversionMaterial);
                    tools.Items.World.InvalidateObservation();
                    tools.Report("材料换位中断，请检查背包和鼠标上的物品。");
                }
                if (manual) tools.Items.Ownership.EndUse(session, token);
            }
            phase = manual ? Phase.Abandoning : Phase.Unknown; nativeClick = false;
            FinishAbandonment();
        }
        private void FinishAbandonment()
        {
            if ((phase != Phase.Abandoning && phase != Phase.Unknown) || nativeCalls != 0 || lifecycleCalls != 0 || tailPending ||
                tools.Use.InNativeUse && tools.Use.Operation == token) return;
            // Unknown lasts only through a synchronous native click/use or
            // its input tail. A delayed old callback cannot restore Ready.
            if (phase == Phase.Unknown) tools.Items.Ownership.EndUse(session, token);
            if (displacedMoved && displaced != null && !displaced.IsAir && !ReferenceEquals(inventory[54], displaced) && !abandonedDisplaced.Contains(displaced))
            {
                guardPlayer = player; guardInventory = inventory; guardSession = session;
                abandonedDisplaced.Add(displaced);
            }
            ResetReceipt();
        }
        private void ResetReceipt()
        {
            RestoreHiddenPresentation(); presentationItem = null; presentationSlot = -1;
            if (hotbarView != null) Array.Clear(hotbarView, 0, hotbarView.Length);
            phase = Phase.Idle; player = null; inventory = null; material = displaced = expectedCursor = null;
            receiptEpoch++; displacedMoved = false;
            for (int i = 0; i < endpointCount; i++) endpoints[i] = null;
            endpointCount = forwardCount = forwardCursor = historyCount = 0;
            session = token = selection = 0; identity = default(BlueprintProjectionIdentity); Reason = null;
            UseConsumptionMaximum = null; converting = false; conversionMaterial = null;
            ownsInventory = nativeInventoryChange = false;
            nativeClick = tailOpen = tailPending = clickApplied = returnRequested = false; tailStep = TailStep.None; activeSlot = -1;
        }

        internal static void BeforeNativeInputTail() { Current?.BeforeTail(); }
        internal static void AfterNativeInputTail() { Current?.AfterTail(); }
        internal static bool BeforeNativeInventoryToggle(Player p)
        {
            var current = Current;
            if (current == null || current.nativeInventoryChange || !ReferenceEquals(p, current.player)) return true;
            // The first actual Inventory action reveals our already-open
            // logical inventory. Escape bound to Inventory has this same intent.
            bool reveal = PlayerInput.Triggers.Current.Inventory && current.HiddenInventoryCurrent(true);
            current.ExternalInventoryChange();
            if (!reveal) return true;
            current.nativeInventoryChange = true;
            try { Player.OpenInventory(quiet: false); }
            finally { current.nativeInventoryChange = false; }
            return false;
        }
        internal static void BeforeNativeInventoryOpen() { Current?.ExternalInventoryChange(); }
        private void ExternalInventoryChange()
        {
            if (nativeInventoryChange) return;
            ClearPauseIntentTail();
            RestoreHiddenPresentation(); presentationIntent++;
            if (!OnGameThread || !HasWork || phase == Phase.Unknown || nativeInventoryChange || !SameSession(player)) return;
            // This prefix observes intent before ToggleInv can close the UI
            // and dropItemCheck can reinterpret its cursor in the same Update.
            LoseIdentity("material-preparation-player-inventory", true);
        }
        private static bool OrdinaryInventoryUi(Player p)
        {
            return p != null && !Main.mapFullscreen && !Main.ingameOptionsWindow && !Main.inFancyUI && !Main.onlyDrawFancyUI &&
                !Main.clothesWindow && !Main.hairWindow && !Terraria.GameContent.UI.NewCraftingUI.Visible &&
                !Terraria.Graphics.Capture.CaptureManager.Instance.Active && !PlayerInput.InBuildingMode && !PlayerInput.UsingGamepadUI &&
                !Main.InGuideCraftMenu && !Main.InReforgeMenu && p.talkNPC < 0 && p.sign < 0 && p.chest == -1 && Main.npcShop == 0;
        }
        private bool InputOwnershipCurrent()
        {
            if (!SameSessionIdentity(player)) { ClearSession(); return false; }
            if (!tools.Items.Ownership.OwnsUse(session, token))
            { LoseIdentity("material-preparation-use-owner-changed", PhysicalInput); return false; }
            if (PhysicalInput || tools.SelectionIntent != selection || Main.playerInventory != ownsInventory)
            { LoseIdentity("material-preparation-player-takeover", true); return false; }
            return true;
        }
        private bool OpenOwnedInventory()
        {
            if (ownsInventory) return Main.playerInventory;
            if (Main.playerInventory || Main.mouseItem == null || !Main.mouseItem.IsAir || !OrdinaryInventoryUi(player)) return false;
            nativeInventoryChange = true;
            try { Player.OpenInventory(quiet: true); }
            catch { ownsInventory = false; LoseIdentity("material-preparation-inventory-open-failed", false); throw; }
            finally { nativeInventoryChange = false; }
            ownsInventory = Main.playerInventory;
            if (!ownsInventory) LoseIdentity("material-preparation-inventory-open-failed", false);
            return ownsInventory;
        }
        private bool CloseNativeInventory()
        {
            if (!ownsInventory || !Main.playerInventory || Main.mouseItem == null || !Main.mouseItem.IsAir || !OrdinaryInventoryUi(player)) return false;
            nativeInventoryChange = true;
            try { player.ToggleInv(); }
            catch { ownsInventory = false; LoseIdentity("material-preparation-inventory-close-failed", false); throw; }
            finally { nativeInventoryChange = false; }
            if (Main.playerInventory) return false;
            if (Main.netMode == 0 && Main.autoPause && Main.gamePaused && SameSession(player))
            {
                pauseTailPlayer = player; pauseTailInventory = inventory;
                pauseTailSession = session; pauseTailSelection = selection; pauseTailWorld = Main.GameUpdateCount;
            }
            ownsInventory = false; return true;
        }
        private bool FinishInventoryPhase()
        {
            if (!InputOwnershipCurrent()) return false;
            if (!ownsInventory) return true;
            if (CloseNativeInventory()) return true;
            LoseIdentity("material-preparation-inventory-close-failed", false); return false;
        }
        private bool OwnsNativeCursorOverride
        {
            get
            {
                // SelectedItemState.Update selects vanilla cursor slot 58
                // while this exact prepared Item is carried. BeforeTail has
                // already proved every endpoint; only this cursor override is
                // admissible, and vanilla alone clears it after cursor Air.
                return ownsInventory && player.selectedItem == 58 && Main.mouseItem != null && !Main.mouseItem.IsAir &&
                    Matches(Main.mouseItem, expectedCursor, cursorType, cursorStack);
            }
        }
        private bool CanReturnAfterFailure
        {
            get
            {
                // Only inverse clicks of this already-owned receipt survive
                // common failure. Ready/Using/new preparation never acquire
                // this permission; the original token, endpoints and actual
                // player/world/socket must all still match before each tail.
                return phase==Phase.Returning && tools.Runtime.HasFailed && tools.MatchesRetainedSession(player) &&
                    SameSession(player) && !PhysicalInput && tools.SelectionIntent==selection && Main.playerInventory==ownsInventory &&
                    ExpectedCurrent(false,false);
            }
        }
        private bool CanClickNow
        {
            get
            {
                return (tools.Runtime.IsSessionActive || CanReturnAfterFailure) && ((tools.Input.CanRunAutomaticActions || CanContinueExternalModal) && !Main.gamePaused || CanContinuePausedInventory) && PreparationInterfaceAllowed &&
                    !tools.Use.Active && !player.dead && !player.CCed && !player.cursed && !player.noItems && !player.isOperatingAnotherEntity &&
                    !player.HasLockedInventory() && !Main.gameMenu && !Main.blockInput && !Main.mapFullscreen &&
                    !Main.inFancyUI && !Main.onlyDrawFancyUI && !Main.ingameOptionsWindow && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest &&
                    !PlayerInput.WritingText && Main.CurrentInputTextTakerOverride == null && !PlayerInput.UsingGamepadUI &&
                    player.chest == -1 && player.talkNPC < 0 && player.sign < 0 && Main.npcShop == 0 &&
                    !Main.LocalPlayerHasPendingInventoryActions() && player.itemAnimation == 0 && player.itemTime == 0 && player.reuseDelay == 0 &&
                    (!player.selectedItemState.HasActiveOverride || OwnsNativeCursorOverride) &&
                    !player.selectedItemState.HasBufferedChange && !Modifiers && OrdinaryInventoryUi(player);
            }
        }
        private bool CanContinueExternalModal
        {
            get
            {
                // A native file window blocks discovery and StartAllowed, but
                // cannot strand the one already-owned Item on the cursor. Only
                // this accepted finite endpoint path may finish/return; Ready
                // and Using never gain a new world action from this exception.
                return tools.Input.ExternalModalBusy && tools.Input.CanRunOwnedContinuation &&
                    (phase == Phase.Preparing || phase == Phase.Returning) && SameSession(player) &&
                    !PhysicalInput && ExpectedCurrent(false, false);
            }
        }
        private bool CanContinuePausedInventory
        {
            get
            {
                // Vanilla permits inventory UI while single-player auto pause
                // stops the world. Finish only our already-owned ItemSlot duty
                // using this epoch's real UI input; StartAllowed and ToolUse
                // still require a world step, so Ready/Using cannot build here.
                return Main.netMode == 0 && Main.autoPause && Main.gamePaused && Main.CanUpdateGameplay &&
                    (tools.Input.CanStartActions || tools.Input.CanContinueModalInventory) &&
                    (phase == Phase.Preparing || phase == Phase.Returning) && ownsInventory && Main.playerInventory &&
                    !Main.InGameUI.IsVisible && SameSession(player) && ExpectedCurrent(false, false);
            }
        }
        private bool PreparationInterfaceAllowed
        {
            get
            {
                // Returning may first need to reopen its own native inventory.
                // The shell still owns real text/pointer/modal arbitration;
                // its terminal branch grants no new preparation or world use.
                if(CanReturnAfterFailure)return tools.CanInventoryPreparationInterface?.Invoke()??false;
                if (!ownsInventory) return tools.CanInterface?.Invoke() ?? false;
                // This is continuation of the one exact native ItemSlot use,
                // never permission to start a new preparation or gameplay use.
                // Keep Shell's real text/pointer/overlay owners authoritative
                // while accepting hover from our already-open inventory.
                return (phase == Phase.Preparing || phase == Phase.Returning) && Main.playerInventory && SameSession(player) &&
                    !PhysicalInput && ExpectedCurrent(false) && (tools.CanInventoryPreparationInterface?.Invoke() ?? false);
            }
        }
        private void BeforeTail()
        {
            RefreshCursorHandoff();
            if (!OnGameThread || !HasWork || phase == Phase.Using || phase == Phase.Ready || phase == Phase.Unknown || phase == Phase.Abandoning) return;
            // A skipped tail cannot be replaced by another scheduling call.
            // Its original input write must finish before a next native click.
            if (tailOpen) { tailPending = false; LoseIdentity("material-preparation-native-tail-missing", false); return; }
            if (!SameSessionIdentity(player)) { ClearSession(); return; }
            if (!InputOwnershipCurrent()) return;
            if (!ExpectedCurrent(false)) { LoseIdentity("material-preparation-endpoint-changed", false); return; }
            if (!PreparationItemsNotPending()) { Reason = "material-preparation-endpoint-pending"; return; }
            if (Reason == "material-preparation-endpoint-pending") Reason = null;
            if (!CanClickNow) return;
            if (phase == Phase.Returning && historyCount == 0) { FinishReturn(); return; }
            // Real ItemSlot clicks may leave the cursor occupied for several
            // Draw/Update epochs. Vanilla dropItemCheck returns/drops it when
            // the inventory is closed, so hold the actual UI until cursor Air.
            if (!OpenOwnedInventory()) return;
            tailStep = Main.mouseLeftRelease ? TailStep.Press : TailStep.Neutral;
            oldLeft = Main.mouseLeft; ownLeft = tailStep == TailStep.Press; Main.mouseLeft = ownLeft; tailOpen = tailPending = true; tailEpoch = receiptEpoch; clickApplied = false;
            if (tailStep == TailStep.Neutral) return;
            activeSlot = phase == Phase.Returning ? history[historyCount - 1] : forward[forwardCursor];
            int slot = activeSlot; long epoch = receiptEpoch;
            var array = inventory; int context = slot >= 54 ? 2 : 0;
            var beforeSlot = array[slot]; var beforeCursor = Main.mouseItem;
            int slotType = beforeSlot.type, slotStack = beforeSlot.stack, oldCursorType = beforeCursor.type, oldCursorStack = beforeCursor.stack;
            if (ItemSlot.PickItemMovementAction(inventory, context, activeSlot, beforeCursor) != 0 ||
                !beforeSlot.IsAir && !beforeCursor.IsAir && (Item.CanStack(beforeSlot, beforeCursor) || Item.CanStack(beforeCursor, beforeSlot)))
            { LoseIdentity("material-preparation-native-swap-not-legal", false); return; }
            try
            {
                nativeClick = true; nativeCalls++;
                ItemSlot.LeftClick(array, context, slot);
            }
            catch { LoseIdentity("material-preparation-native-click-failed", false); throw; }
            finally { nativeClick = false; nativeCalls--; }
            bool swapped = Matches(array[slot], beforeCursor, oldCursorType, oldCursorStack) &&
                Matches(Main.mouseItem, beforeSlot, slotType, slotStack);
            if (epoch != receiptEpoch) return;
            if (swapped && displaced != null && !ReferenceEquals(array[54], displaced)) displacedMoved = true;
            // A manual callback can run inside LeftClick. Its old returning
            // stack may prove the move, but cannot publish endpoints or Ready.
            if (phase == Phase.Abandoning || phase == Phase.Unknown) { FinishAbandonment(); return; }
            if (swapped)
            {
                var endpoint = At(slot); endpoint.Expected = array[slot]; endpoint.Type = array[slot].type; endpoint.Stack = array[slot].stack;
                CaptureCursor(Main.mouseItem); clickApplied = true;
            }
            else if (!ExpectedCurrent(false)) LoseIdentity("material-preparation-unexpected-native-movement", false);
        }
        private void AfterTail()
        {
            if (!tailPending) { FinishAbandonment(); return; }
            long epoch = tailEpoch; tailPending = false;
            if (epoch != receiptEpoch) return;
            if (phase == Phase.Abandoning || phase == Phase.Unknown) { RestoreBorrowedInput(); FinishAbandonment(); return; }
            bool nativeEdge = tailStep == TailStep.Press ? !Main.mouseLeftRelease : Main.mouseLeftRelease;
            TailStep completed = tailStep;
            RestoreBorrowedInput();
            if (!nativeEdge) { LoseIdentity("material-preparation-native-tail-not-observed", false); return; }
#if DEBUG
            if (completed == TailStep.Neutral) NativeNeutralTails++;
            if (completed == TailStep.Press && clickApplied) NativeClicks++;
#endif
            if (!clickApplied || completed != TailStep.Press)
            {
                if (returnRequested) { returnRequested = false; phase = Phase.Returning; if (historyCount == 0) FinishReturn(); }
                return;
            }
            if (!ExpectedCurrent(false)) { LoseIdentity("material-preparation-post-tail-identity", PhysicalInput); return; }
            if (phase == Phase.Preparing)
            {
                history[historyCount++] = activeSlot; forwardCursor++;
                if (forwardCursor == forwardCount)
                {
                    if (converting && !CompleteSupplyConversion()) return;
                    if (!Main.mouseItem.IsAir || MaterialSlot() != destination) { LoseIdentity("material-preparation-not-ready", false); return; }
                    if (!FinishInventoryPhase()) return;
                    phase = Phase.Ready;
                }
            }
            else if (phase == Phase.Returning)
            { historyCount--; if (historyCount == 0) FinishReturn(); }
            if (HasWork && returnRequested) { returnRequested = false; phase = Phase.Returning; if (historyCount == 0) FinishReturn(); }
            activeSlot = -1;
        }
        private void RestoreBorrowedInput()
        {
            if (!tailOpen) return;
            tailOpen = false;
            if (Main.mouseLeft == ownLeft) Main.mouseLeft = oldLeft;
            tailStep = TailStep.None;
        }
        private void FinishReturn()
        {
            if (!ExpectedCurrent(false) || !Main.mouseItem.IsAir) { LoseIdentity("material-preparation-return-not-complete", PhysicalInput); return; }
            for (int i = 0; i < endpointCount; i++)
            {
                var endpoint = endpoints[i];
                if (endpoint.Slot == sourceSlot) continue;
                if (!Matches(inventory[endpoint.Slot], endpoint.Original, endpoint.OriginalType, endpoint.OriginalStack))
                { LoseIdentity("material-preparation-original-endpoint-not-returned", false); return; }
            }
            if (!FinishInventoryPhase()) return;
            tools.Items.Ownership.EndUse(session, token); ResetReceipt();
        }

#if DEBUG
        private static bool checkTailInstalled;
        // This executes only the original, contiguous two-button release tail.
        // It is a CPU consumer fixture, not a substitute for drawing Terraria.
        internal static void NativeInputTailForChecks()
        {
            if (!checkTailInstalled)
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Static;
                var original = AccessTools.Method(typeof(Main), "DoDraw", new[] { typeof(GameTime) });
                Harmony.ReversePatch(original, new HarmonyMethod(typeof(ItemMaterialPreparation).GetMethod(nameof(NativeTail), flags)),
                    typeof(ItemMaterialPreparation).GetMethod(nameof(ExtractNativeTail), flags));
                checkTailInstalled = true;
            }
            BeforeNativeInputTail();
            try { NativeTail(Main.instance, null); }
            finally { AfterNativeInputTail(); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NativeTail(Main instance, GameTime time) { throw new InvalidOperationException("material-native-tail-not-installed"); }
        private static IEnumerable<CodeInstruction> ExtractNativeTail(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int start, end; LocateNativeInputTail(code, out start, out end);
            for (int i = start; i < end; i++)
            {
                var copy = new CodeInstruction(code[i].opcode, code[i].operand); copy.labels.AddRange(code[i].labels); yield return copy;
            }
            var ret = new CodeInstruction(OpCodes.Ret); ret.labels.AddRange(code[end].labels); yield return ret;
        }
#endif
        // Production's DoDraw hook and the DEBUG reverse copy share this exact
        // locked-source boundary. No calls, locals or external branches belong
        // to this original release tail; an ABI change fails closed.
        internal static void LocateNativeInputTail(IList<CodeInstruction> code, out int start, out int end)
        {
            var anchor = AccessTools.Method(typeof(Main), "DrawIMEPanel", Type.EmptyTypes);
            var left = AccessTools.Field(typeof(Main), "mouseLeft"); var right = AccessTools.Field(typeof(Main), "mouseRight");
            var leftRelease = AccessTools.Field(typeof(Main), "mouseLeftRelease"); var rightRelease = AccessTools.Field(typeof(Main), "mouseRightRelease");
            start = end = -1; int anchors = 0;
            for (int i = 0; i < code.Count; i++) if (code[i].Calls(anchor)) { start = i + 1; anchors++; }
            if (anchors != 1 || start < 0 || start >= code.Count) throw new InvalidOperationException("material-native-tail-anchor");
            int leftReads = 0, rightReads = 0, leftWrites = 0, rightWrites = 0;
            for (int i = start; i < code.Count; i++)
            {
                var instruction = code[i];
                if (instruction.blocks.Count != 0) throw new InvalidOperationException("material-native-tail-exception-block");
                if (instruction.LoadsField(left)) leftReads++;
                else if (instruction.LoadsField(right)) rightReads++;
                else if (instruction.StoresField(leftRelease)) leftWrites++;
                else if (instruction.StoresField(rightRelease)) rightWrites++;
                else if (instruction.opcode != OpCodes.Nop && instruction.opcode != OpCodes.Ldc_I4_0 && instruction.opcode != OpCodes.Ldc_I4_1 &&
                    instruction.opcode.FlowControl != FlowControl.Branch && instruction.opcode.FlowControl != FlowControl.Cond_Branch)
                    throw new InvalidOperationException("material-native-tail-unexpected-instruction");
                if (rightWrites == 2) { end = i + 1; break; }
            }
            if (leftReads != 1 || rightReads != 1 || leftWrites != 2 || rightWrites != 2 || end >= code.Count)
                throw new InvalidOperationException("material-native-tail-fields");
            var labels = new Dictionary<Label, int>();
            for (int i = 0; i < code.Count; i++) foreach (var label in code[i].labels) labels[label] = i;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode.FlowControl != FlowControl.Branch && code[i].opcode.FlowControl != FlowControl.Cond_Branch) continue;
                if (!(code[i].operand is Label))
                { if (i >= start && i < end) throw new InvalidOperationException("material-native-tail-branch-kind"); continue; }
                int target;
                if (!labels.TryGetValue((Label)code[i].operand, out target)) throw new InvalidOperationException("material-native-tail-missing-label");
                bool inside = i >= start && i < end, targetInside = target >= start && target < end;
                if (inside && (target < start || target > end) || !inside && targetInside)
                    throw new InvalidOperationException("material-native-tail-open-branch");
            }
        }
    }
}
