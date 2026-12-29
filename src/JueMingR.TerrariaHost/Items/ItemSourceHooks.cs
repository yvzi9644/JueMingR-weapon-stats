using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Items;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Items
{
    internal static class ItemSourceHooks
    {
        private static HostItems host;
        private static Origin current;
        private static ItemNearbyStorage.Reception reception;
        internal static void Install(HostItems owner, Harmony harmony)
        {
            host = owner;
            Patch(harmony, typeof(Player), "PickupItem", new[] { typeof(WorldItem) }, nameof(PickupBefore), nameof(OriginAfter), nameof(OriginFinalizer));
            Patch(harmony, typeof(ItemSlot), "TryOpenContainer", new[] { typeof(Item[]), typeof(int), typeof(int), typeof(Player) }, nameof(OpenBefore), nameof(OriginAfter), nameof(OriginFinalizer));
            Patch(harmony, typeof(ItemSlot), "TryOpenContainer_GrantItems", new[] { typeof(Item), typeof(Player) }, null, nameof(GrantAfter));
            Patch(harmony, typeof(ItemSlot), "OverrideLeftClick", new[] { typeof(Item[]), typeof(int), typeof(int) }, nameof(CreativeBefore), nameof(CreativeAfter), nameof(OriginFinalizer));
            Patch(harmony, typeof(Player), "GetItem", new[] { typeof(Item), typeof(GetItemSettings) }, nameof(GetBefore), nameof(GetAfter), nameof(GetFinalizer));
            Patch(harmony, typeof(PlayerGetItemLogger), "Add", new[] { typeof(Item[]), typeof(int), typeof(int), typeof(int) }, nameof(Received));
            Patch(harmony, typeof(MessageBuffer), "GetData", new[] { typeof(int), typeof(int), typeof(int).MakeByRefType() }, nameof(MessageBefore), nameof(MessageAfter));
            Patch(harmony, typeof(Player), "DropItems", new[] { typeof(bool) }, nameof(PlayerBoundary));
            Patch(harmony, typeof(Player), "DropCoins", Type.EmptyTypes, nameof(PlayerBoundary));
            Patch(harmony, typeof(WorldGen), "SaveAndQuit", new[] { typeof(Action) }, nameof(WorldBoundary));
        }
        internal static void Patch(Harmony harmony, Type type, string name, Type[] parameters, string prefix = null, string postfix = null, string finalizer = null)
        {
            MethodInfo original = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, parameters, null);
            if (original == null) throw new MissingMethodException(type.FullName, name);
            harmony.Patch(original, Hook(prefix), Hook(postfix), null, Hook(finalizer));
        }
        private static HarmonyMethod Hook(string name)
        { return name == null ? null : new HarmonyMethod(typeof(ItemSourceHooks).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)); }
        private static void PickupBefore(Player __instance, WorldItem __0, out Origin __state)
        {
            __state = null;
            if (!host.CanObserve || current != null || !ReferenceEquals(__instance, host.World.Player) || __0 == null || __0.inner == null) return;
            __state = new Origin(__instance, __0.inner, __0); current = __state; host.World.CausalDepth++;
        }
        private static void OpenBefore(Item[] __0, int __1, int __2, Player __3, out Origin __state)
        {
            __state = null;
            if (!host.CanObserve || current != null || !ReferenceEquals(__3, host.World.Player) || __0 == null || __2 < 0 || __2 >= __0.Length) return;
            Item item = __0[__2];
            if (item == null || item.type <= 0 || item.type >= ItemID.Sets.OpenableBag.Length || !ItemID.Sets.OpenableBag[item.type]) return;
            // A throwing bag owner must not leave a causal scope which no
            // postfix can balance. Resolve ownership before publishing it.
            bool manual;
            try { manual = ReferenceEquals(__0, __3.inventory) && !(host.ControlledBag?.Invoke(__0,__2)??false); }
            catch (Exception error) { host.SourceFailed("bag-owner", error); return; }
            __state = new Origin(__3, item, null); current = __state; host.World.CausalDepth++;
            if (manual) { host.World.ManualSlot = __2; host.World.ManualItem = item; }
        }
        private static void GrantAfter(Item __0, Player __1, bool __result)
        { if (current != null && current.WorldItem == null && ReferenceEquals(current.Item, __0) && ReferenceEquals(current.Player, __1)) current.Opened = __result; }
        private static void CreativeBefore(Item[] __0, int __1, int __2, out Origin __state)
        {
            __state = null;
            // Context 29 + native transfer cursor is the exact Shift-copy
            // branch. GetItem below must independently prove an actual gain;
            // merely opening a catalog never marks existing inventory as new.
            if (__1 != 29 || Main.cursorOverride != 7 || current != null || !host.CanCapture ||
                __0 == null || __2 < 0 || __2 >= __0.Length || __0[__2] == null || __0[__2].IsAir) return;
            __state = new Origin(host.World.Player, __0[__2], null) { CreativeDuplicate = true };
            current = __state; host.World.CausalDepth++;
        }
        private static void CreativeAfter(Origin __state, bool __result)
        { if (__state != null) { __state.Opened = __result; Finish(__state, true); } }
        // The fishing owner proves the full projectile and consumed pull token.
        // GetItem inside this one original Give call supplies actual product and
        // receipt facts. Later pickup cannot extend or replay this scope.
        internal static Origin BeginFishing(Player player,Item rod,int type,long token)
        {
            if(current!=null || !host.CanCaptureFishing || !ReferenceEquals(player,host.World.Player) || rod==null || type<=0 || type>=ItemID.Count)return null;
            var origin=new Origin(player,rod,null){FishingToken=token,FishingType=type,Produced=new HashSet<ItemIdentity>()};current=origin;host.World.CausalDepth++;return origin;
        }
        internal static void FinishFishing(Origin origin,bool returned){Finish(origin,returned);}
        private static void GetBefore(Player __instance, Item __0, out Gain __state)
        {
            // The native return is the unaccepted remainder, including the same
            // object on a full inventory/uniqueStack no-op. Keep its input count
            // without sampling inventory so a rejected pickup cannot wake caches.
            int incoming = ReferenceEquals(__instance, host?.World.SessionPlayer) && __0 != null && __0.type > 0 && __0.stack > 0 ? __0.stack : 0;
            ItemNearbyStorage.Reception previous = reception;
            __state = new Gain(null, default(ItemIdentity), 0, incoming, null, previous);
            try
            {
            reception = host.Storage.BeginReception(__instance, __0, current != null && ReferenceEquals(current.Player, __instance) &&
                !current.Cancelled && !current.CreativeDuplicate ? current : null);
            __state = new Gain(null, default(ItemIdentity), 0, incoming, reception, previous);
            if (current == null || !ReferenceEquals(current.Player, __instance) || __0 == null || __0.type <= 0 || __0.type >= 71 && __0.type <= 74) return;
            if(current.FishingToken!=0 && (__0.type!=current.FishingType || __0.stack<=0))return;
            var identity = new ItemIdentity(__0.type, __0.prefix);
            current.Touched.Add(identity);
            __state = new Gain(current, identity, Quantity(__instance, identity), incoming, reception, previous);
            }
            catch (Exception error) { reception = null; host.SourceFailed("get-before", error); }
        }
        private static void GetAfter(Player __instance, Gain __state,bool __runOriginal, Item __result)
        {
            try
            {
                host.Storage.EndReception(__state.Reception, __runOriginal);
                // Only an actual accepted quantity advances the hint. The
                // original returns Air on complete receipt and reduced stack on
                // partial receipt; no-op calls preserve the original count.
                if (__runOriginal && __state.IncomingStack > 0 && __result != null &&
                    (__result.IsAir || __result.stack < __state.IncomingStack) &&
                    ReferenceEquals(__instance, host?.World.SessionPlayer)) host.World.InvalidateObservation();
                if(__runOriginal && __state.Origin!=null && ReferenceEquals(current,__state.Origin) && current.FishingToken!=0)current.Produced.Add(__state.Identity);
                if (__state.Origin != null && ReferenceEquals(current, __state.Origin) && Quantity(__instance, __state.Identity) > __state.Before)
                    current.Gained.Add(__state.Identity);
            }
            catch (Exception error) { host.SourceFailed("get-after", error); }
        }
        private static void Received(PlayerGetItemLogger __instance, Item[] __0, int __1, int __3)
        {
            // Observe the native branch even while its shared logger is disabled;
            // never enable, clear or consume vanilla's animation entries.
            if (!ReferenceEquals(__instance, Player.GetItemLogger)) return;
            // A type match elsewhere in the bag is not a grant. Vanilla names
            // the actual destination before merging or assigning its Item.
            if (current != null && ReferenceEquals(current.Player.inventory, __0) && __1 >= 0 && __1 < 58 && __3 > 0)
                current.ReceivedSlots |= 1UL << __1;
            if (reception == null) return;
            try { host.Storage.Received(reception, __0, __1, __3); } catch (Exception error) { host.SourceFailed("receive", error); }
        }
        private static Exception GetFinalizer(Exception __exception, Gain __state)
        {
            try { if (__exception != null) host.Storage.EndReception(__state.Reception, false); }
            catch (Exception error) { host.SourceFailed("get-finalizer", error); }
            finally { reception = __state.PreviousReception; }
            return __exception;
        }
        private static void OriginAfter(Origin __state) { Finish(__state, true); }
        private static Exception OriginFinalizer(Exception __exception, Origin __state)
        { if (__exception != null) Finish(__state, false); return __exception; }
        private static void Finish(Origin origin, bool returned)
        {
            if (origin == null || !ReferenceEquals(origin, current)) return;
            current = null; host.World.CausalDepth = Math.Max(0, host.World.CausalDepth - 1);
            // An interrupted original grant may already have produced items.
            // Preserve those items and stop automation; do not reinterpret the
            // partially completed scope as ordinary sell/trash candidates.
            try
            {
            if (!returned) { try { host.Storage.ConfirmReception(origin, false); } finally { HoldInterrupted(origin); } return; }
            if (origin.Cancelled) { host.Storage.ConfirmReception(origin, false); return; }
            if(origin.FishingToken!=0)
            {
                host.Storage.ConfirmReception(origin, origin.Produced.Count != 0);
                if(!host.CanCaptureFishing || origin.Produced.Count==0)return;
                host.UpdateFishingStorage?.Invoke();ItemInventoryObservation fishInventory;
                if(host.World.TryObserveAcquisition(out fishInventory))host.Feature.RegisterFishingAcquisitions(origin.FishingToken,origin.Produced,fishInventory,host.Tick);
                return;
            }
            bool completed = returned && (origin.CreativeDuplicate ? origin.Opened : origin.WorldItem != null ? origin.WorldItem.stack < origin.Before :
                origin.Opened && (origin.Before==1 ? origin.Item.IsAir : origin.Item.stack == origin.Before - 1));
            host.Storage.ConfirmReception(origin, completed);
            if (!completed || !host.CanCapture || origin.Gained.Count == 0) return;
            ItemInventoryObservation inventory;
            if (!host.World.TryObserveAcquisition(out inventory)) return;
            // All products share one completed-scope sample. Later inventory
            // growth cannot fill a missing capture or add replacement members.
            host.Feature.RegisterAcquisitions(origin.Gained, inventory, host.Tick);
            }
            catch (Exception error) { host.SourceFailed("source-finish", error); }
        }
        private static void HoldInterrupted(Origin origin)
        {
            try
            {
                Player player = host.World.SessionPlayer; if (!ReferenceEquals(player, origin.Player)) return;
                host.World.Interrupted.Hold(origin.Item);
                for (int i = 0; i < 58; i++)
                {
                    Item item = player.inventory[i];
                    if (item != null && (host.World.ManualMaterials.Contains(item) ||
                        (origin.ReceivedSlots & (1UL << i)) != 0 && origin.Touched.Contains(new ItemIdentity(item.type, item.prefix))))
                        host.World.Interrupted.Hold(item);
                }
                host.World.InvalidateObservation();
                host.SourceMessage = "物品操作中断，相关物品已暂停自动处理；其他物品不受影响。";
            }
            catch (Exception error) { host.SourceFailed("interrupted-source", error); }
        }
        private static int Quantity(Player player, ItemIdentity identity)
        {
            int quantity = 0;
            for (int i = 0; i < 58; i++)
            {
                if (i >= 50 && i < 54) continue;
                Item item = player.inventory[i];
                if (item != null && item.type == identity.Type && item.prefix == identity.Prefix && item.stack > 0) quantity = checked(quantity + item.stack);
            }
            return quantity;
        }
        private static bool MessageBefore(MessageBuffer __instance, int __0, int __1, ref int __2, out ItemNearbyStorage.Receipt __state)
        {
            __state = default(ItemNearbyStorage.Receipt);
            try
            {
                __state = host.Storage.BeforeMessage(__instance, __0, __1);
                if (__state.Duplicate) { __2 = 5; return false; }
            }
            catch (Exception error) { host.SourceFailed("message-before", error); }
            return true;
        }
        private static void MessageAfter(ItemNearbyStorage.Receipt __state) { try { host.Storage.AfterMessage(__state); } catch (Exception error) { host.SourceFailed("message-after", error); } }
        private static void PlayerBoundary(Player __instance)
        { if (ReferenceEquals(__instance, host.World.SessionPlayer)) host.DiscardUnsubmittedAcquisitions(); }
        private static void WorldBoundary() { host.Runtime.InvalidateSession(); }
        internal static void EndSession() { current = null; reception = null; }
        // Keep the causal scope until its normal finally/postfix balances depth;
        // cancelling a source must not orphan a nested native operation.
        internal static void CancelPendingAcquisition() { if (current != null) current.Cancelled = true; }
        internal sealed class Origin
        {
            internal readonly Player Player;
            internal readonly Item Item;
            internal readonly WorldItem WorldItem;
            internal readonly int Before;
            internal readonly HashSet<ItemIdentity> Gained = new HashSet<ItemIdentity>();
            internal readonly HashSet<ItemIdentity> Touched = new HashSet<ItemIdentity>();
            internal bool Opened, Cancelled, CreativeDuplicate;
            internal ulong ReceivedSlots;
            // Only the touched endpoints wait for this outer grant to finish.
            internal List<ItemNearbyStorage.Fragment> Receipts;
            internal long FishingToken;
            internal int FishingType;
            internal HashSet<ItemIdentity> Produced;
            internal Origin(Player player, Item item, WorldItem worldItem) { Player = player; Item = item; WorldItem = worldItem; Before = item.stack; }
        }
        private readonly struct Gain
        {
            internal readonly Origin Origin;
            internal readonly ItemIdentity Identity;
            internal readonly int Before;
            internal readonly int IncomingStack;
            internal readonly ItemNearbyStorage.Reception Reception, PreviousReception;
            internal Gain(Origin origin, ItemIdentity identity, int before, int incomingStack, ItemNearbyStorage.Reception reception, ItemNearbyStorage.Reception previous)
            { Origin = origin; Identity = identity; Before = before; IncomingStack = incomingStack; Reception = reception; PreviousReception = previous; }
        }
    }
}
