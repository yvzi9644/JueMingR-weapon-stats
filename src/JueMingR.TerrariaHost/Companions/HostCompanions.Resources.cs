using System;
using System.Collections.Generic;
using System.Threading;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Items;
using JueMingR.TerrariaHost.Items;
using Terraria;
using Terraria.GameContent.Achievements;
using Terraria.ID;
using Terraria.UI;
using Terraria.GameInput;
using System.Reflection;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal ItemOperationOwnership OwnerOperations { get; set; }
        internal HostItems OwnerItems { get; set; }
        private readonly int itemThread = Thread.CurrentThread.ManagedThreadId;
        private CompanionItemDraft itemDraft;
        private readonly Item emptyItemCursor = new Item();
        internal long ItemGestureRevision { get; private set; }
        internal bool HasItemGesture { get { return itemDraft != null && ArchiveIdentityCurrent(); } }
        internal Item CursorItem { get { return HasItemGesture ? itemDraft.Cursor : emptyItemCursor; } }
        private readonly HashSet<Guid> pendingItemCaptures = new HashSet<Guid>();
        private readonly List<ItemSync> pendingItemSync = new List<ItemSync>();
        private uint nextItemSync;
        private Player itemMaterialBody;
        private uint itemMaterialStep;
        private readonly HashSet<int> itemMaterialTypes = new HashSet<int>();

        private sealed class ItemSync
        {
            internal Player Body;
            internal Actor Actor;
            internal long Session, Generation;
            internal object World;
            internal object MainConnection, MainSocket, ActorConnection;
            internal int Slot;
        }

        internal void CancelItemGesture()
        {
            if (itemDraft == null) return;
            itemDraft = null;
            ReforgeSlotOccupied = false;
            ClearResearchSlot();
            itemMaterialBody = null;
            itemMaterialTypes.Clear();
            ItemGestureRevision++;
        }
        internal void CancelItemGestureForActor(Actor actor)
        {
            if (actor != null && itemDraft != null && itemDraft.UsesCompanion && itemDraft.Profile == actor.Profile.Id &&
                itemDraft.Generation == actor.Generation && ReferenceEquals(itemDraft.Companion, actor.Body)) CancelItemGesture();
        }

        internal static bool QuickTrashRequested(bool control, bool shift)
        {
            bool ctrlTrash = ItemSlot.Options.DisableLeftShiftTrashCan && !PlayerInput.UsingGamepad;
            return !ItemSlot.Options.DisableQuickTrash && (ctrlTrash ? control : shift || ItemSlot.ShiftForcedOn);
        }

        private delegate bool ResearchItem(ref Item item, bool onlyIfComplete);
        private static readonly ResearchItem researchTrash = (ResearchItem)Delegate.CreateDelegate(typeof(ResearchItem),
            typeof(ItemSlot).GetMethod("TryResearchingItem", BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(Item).MakeByRefType(), typeof(bool) }, null));

        internal bool QuickTrashGesture(Guid id, bool fromOwner, CompanionInventoryArea area, int slot)
        {
            if (!ItemOwnerCurrent() || Main.mouseItem != null && !Main.mouseItem.IsAir) return Result(false, "当前不能整理物品。");
            if (itemDraft != null) return Result(false, "请先放下手中的物品。");
            Actor actor; actors.TryGetValue(id, out actor);
            if (!fromOwner && !ItemActorCurrent(id, actor)) return Result(false, "队友尚未就绪，当前不能交接物品。");
            if (!fromOwner && CompanionResources.IsBank(area) && !StorageAvailable(id, area, out string reason)) return Result(false, reason);
            if (fromOwner && OwnerOperations?.DiscardBlocked == true) return Result(false, "垃圾桶正在使用，请稍后再试。");
            var access = bankAccess;
            var draft = new CompanionItemDraft(owner, actor?.Body, id, actor?.Generation ?? 0, session, world,
                (isOwner, a, s) => ItemSlotBlocked(isOwner, isOwner ? owner : actor?.Body, a, s),
                () => OwnerOperations?.DiscardBlocked == true, bankCurrent: bank => BankCurrent(access, bank));
            if (!draft.QuickTrash(fromOwner, area, slot)) return Result(false, "该物品当前不能丢弃。");
            List<CompanionItemChange> changes;
            if (!draft.TryPrepare(out changes)) return Result(false, "物品已变化，请重试。");
            Item sourceResearch = changes[0].Before.DeepClone(), oldTrash = (fromOwner ? owner : actor.Body).trashItem;
            if (!ItemOwnerCurrent() || draft.Session != session || !ReferenceEquals(draft.World, world) ||
                !ReferenceEquals(draft.Owner, owner) || !fromOwner && (!ItemActorCurrent(id, actor) || actor.Generation != draft.Generation || !ReferenceEquals(actor.Body, draft.Companion)) ||
                fromOwner && OwnerOperations?.DiscardBlocked == true || !draft.Validate()) return Result(false, "物品已变化，请重试。");
            // All allocations precede this short same-thread two-endpoint write.
            // A retry may publish/save the new slots, never replay this debit.
            ItemGestureRevision++;
            foreach (var change in changes) change.Apply();
            bool result = FinishItemCommit(actor, changes, "已丢入垃圾桶。");
            try
            {
                if (fromOwner)
                {
                    researchTrash(ref sourceResearch, true);
                    researchTrash(ref oldTrash, false);
                    ItemSlot.AnnounceTransfer(new ItemSlot.ItemTransferInfo(owner.trashItem, 0, 6));
                }
                else ResearchCompanionTrash(actor, sourceResearch, oldTrash);
            }
            catch (Exception) { Feedback = "已丢入垃圾桶，原版通知未完成。"; }
            return result;
        }

        private bool ItemOwnerCurrent()
        {
            return ItemCommandOwnerCurrent() &&
                !owner.dead && !owner.ghost && !Main.LocalPlayerHasPendingInventoryActions();
        }

        // Giving a command to a living teammate does not take a turn with the
        // human's inventory. Actual transfers still require ItemOwnerCurrent.
        private bool ItemCommandOwnerCurrent() =>
            Thread.CurrentThread.ManagedThreadId == itemThread && ArchiveIdentityCurrent() && owner.active;

        private bool ItemActorCurrent(Guid id, Actor actor)
        { return actor != null && CanTransfer(id) && !actor.Faulted && !actor.Body.ghost && profiles.OwnsActivation(id, actor.Generation); }

        internal bool ValidateItemGesture()
        {
            if (Thread.CurrentThread.ManagedThreadId != itemThread) return false;
            var draft = itemDraft;
            if (draft == null) return true;
            Actor actor;
            bool current = ItemOwnerCurrent() && ReferenceEquals(draft.Owner, owner) && draft.Session == session &&
                ReferenceEquals(draft.World, world) && (Main.mouseItem == null || Main.mouseItem.IsAir);
            if (current && draft.UsesCompanion)
                current = actors.TryGetValue(draft.Profile, out actor) && ItemActorCurrent(draft.Profile, actor) &&
                    actor.Generation == draft.Generation && ReferenceEquals(actor.Body, draft.Companion);
            if (current && draft.Validate()) return true;
            // A real loadout change invalidates range until the next native
            // equipment pass. Keep the preview, but authorize no action yet.
            if (current && draft.InvalidBank && draft.UsesCompanion && !ActorTileReachReady(draft.Companion)) return false;
            CancelItemGesture();
            Feedback = draft.InvalidBank ? "队友储存入口已失效，请重新打开储存。" : "物品已变化，请重新拿取。";
            return false;
        }

        internal Item ItemPreview(Guid id, bool fromOwner, CompanionInventoryArea area, int slot)
        {
            if (!ArchiveIdentityCurrent()) return null;
            if (CompanionResources.IsBank(area) && (fromOwner || bankAccess?.Profile != id || bankAccess.Area != area)) return null;
            if (itemDraft != null && itemDraft.Profile == id)
            { var preview = itemDraft.Preview(fromOwner, area, slot); if (preview != null) return preview; }
            var body = fromOwner ? owner : GetBody(id);
            if (area == CompanionInventoryArea.Trash) return slot == 0 ? body?.trashItem : null;
            return CompanionItemRules.ValidSlot(body, area, slot) ? CompanionResources.Items(body, area)[slot] : null;
        }
        internal Item ItemPreview(bool fromOwner, CompanionInventoryArea area, int slot)
        { return HasItemGesture ? itemDraft.Preview(fromOwner, area, slot) : null; }

        internal bool ItemGesture(Guid id, bool fromOwner, CompanionInventoryArea area, int slot, CompanionItemGesture gesture)
        { return ApplyItemGesture(id, fromOwner, area, slot, gesture, 1); }

        internal bool RepeatItemPickup(Guid id, bool fromOwner, CompanionInventoryArea area, int slot, int count)
        { return ApplyItemGesture(id, fromOwner, area, slot, CompanionItemGesture.RightRepeat, count); }

        private bool ApplyItemGesture(Guid id, bool fromOwner, CompanionInventoryArea area, int slot, CompanionItemGesture gesture, int take)
        {
            if (!ItemOwnerCurrent()) { CancelItemGesture(); return Result(false, "当前不能整理物品。"); }
            bool nativeMouse = Main.mouseItem?.IsAir == false;
            if (HeldSlotOccupied || itemDraft?.HasWorldHand(IsWorldHandSource) == true) return false;
            if (nativeMouse && (gesture == CompanionItemGesture.Mark || gesture == CompanionItemGesture.Shift ||
                owner.itemAnimation > 0 || owner.itemTime > 0)) return false;
            if (itemDraft != null && itemDraft.Profile != id) CancelItemGesture();
            if (!ValidateItemGesture()) return false;
            Actor actor; actors.TryGetValue(id, out actor);
            bool usesCompanion = !fromOwner || gesture == CompanionItemGesture.Shift;
            if (usesCompanion && !ItemActorCurrent(id, actor)) return Result(false, "队友尚未就绪，当前不能交接物品。");
            var targetArea = itemStorageProfile == id && CompanionResources.IsBank(itemStorageArea) ? itemStorageArea : CompanionInventoryArea.Inventory;
            if (!fromOwner && actor.FishingLine.Gear.ManualLoadout >= 0 &&
                (area == CompanionInventoryArea.Armor || area == CompanionInventoryArea.Dye))
                return Result(false, "正在切换配装。");
            var bankArea = !fromOwner ? area : gesture == CompanionItemGesture.Shift ? targetArea : CompanionInventoryArea.Inventory;
            if (CompanionResources.IsBank(bankArea) && !StorageAvailable(id, bankArea, out string reason)) return Result(false, reason);
            if (gesture == CompanionItemGesture.Shift && itemDraft != null) return Result(false, "请先放下手中的物品。");
            if (gesture == CompanionItemGesture.Right || gesture == CompanionItemGesture.RightRepeat)
            {
                if (area == CompanionInventoryArea.Trash) return false;
                var body = fromOwner ? owner : actor.Body;
                if (area != CompanionItemDraft.WorldChest && !CompanionItemRules.ValidSlot(body, area, slot) || body.itemAnimation > 0) return false;
                var source = itemDraft == null ? CompanionResources.Items(body, area)[slot] : itemDraft.Preview(fromOwner, area, slot);
                var action = CompanionSlotRightClick.Classify(area, slot, source, itemDraft?.Cursor ?? Main.mouseItem ?? emptyItemCursor);
                if (action != CompanionSlotRightClick.Kind.Pickup && area != CompanionItemDraft.WorldChest && CompanionItemRules.Available(body, area, slot))
                {
                    if (gesture == CompanionItemGesture.RightRepeat || nativeMouse) return false;
                    if (action != CompanionSlotRightClick.Kind.Mode)
                        return RunNativeRightClick(actor, fromOwner, area, slot, action);
                }
            }
            if (itemDraft == null)
            {
                // A page change may bind another bank, but never substitute
                // an entrance for a source whose provider disappeared.
                var accesses = new Dictionary<CompanionInventoryArea, BankAccess>();
                itemDraft = new CompanionItemDraft(owner, actor?.Body, id, actor?.Generation ?? 0, session, world,
                    (isOwner, a, s) => !isOwner && a != CompanionInventoryArea.Trash &&
                        IsWorldHandSource(actor?.Body, CompanionResources.Items(actor.Body, a), s)
                        ? false : ItemSlotBlocked(isOwner, isOwner ? owner : actor?.Body, a, s),
                    () => OwnerOperations?.DiscardBlocked == true, targetArea, bank =>
                    {
                        if ((!accesses.TryGetValue(bank, out var access) || !itemDraft.HoldsBank(bank)) && bankAccess?.Area == bank)
                            accesses[bank] = access = bankAccess;
                        return BankCurrent(access, bank);
                    });
                if (nativeMouse) itemDraft.TakeMouse(Main.mouseItem);
            }
            // Owner-only organization is allowed with an offline AI. A newly
            // joined AI cannot silently become the target of that older chain.
            if (usesCompanion && (itemDraft.Generation != actor.Generation || !ReferenceEquals(itemDraft.Companion, actor.Body)))
            { CancelItemGesture(); return Result(false, "队友已变化，请重新拿取。"); }
            string message;
            if (!itemDraft.Gesture(fromOwner, area, slot, gesture, take, out message))
            {
                if (itemDraft.Cursor.IsAir || nativeMouse) CancelItemGesture();
                if (message != null) Feedback = message;
                return false;
            }
            ItemGestureRevision++;
            if (!itemDraft.CanCommit) { Feedback = ""; return true; }
            return CommitHeldItems(actor, message);
        }

        private bool ItemSlotBlocked(bool isOwner, Player body, CompanionInventoryArea area, int slot)
        {
            if (area == CompanionInventoryArea.Trash) return body == null || isOwner && OwnerOperations?.DiscardBlocked == true;
            if (body == null || CompanionItemRules.Blocked(body, area, slot, isOwner ? OwnerOperations : null)) return true;
            if (SupplySlotBlocked(body, CompanionResources.Items(body, area), slot)) return true;
            if (!isOwner && area == CompanionInventoryArea.Inventory && CompanionProjectileMaterial(body, body.inventory[slot])) return true;
            return isOwner && OwnerItems != null && OwnerItems.CompanionSlotProtected(body, CompanionResources.Items(body, area), slot);
        }

        private bool CompanionProjectileMaterial(Player body, Item item)
        {
            if (item == null || item.IsAir || item.bait <= 0 && item.type != 530 && item.type != 849) return false;
            // Only an active draft requests this finite dependency scan, once
            // per body/world step even when Shift inspects several bait stacks.
            if (!ReferenceEquals(itemMaterialBody, body) || itemMaterialStep != Main.GameUpdateCount)
            {
                itemMaterialBody = body; itemMaterialStep = Main.GameUpdateCount; itemMaterialTypes.Clear();
                foreach (var projectile in Main.projectile)
                {
                    if (projectile == null || !projectile.active || projectile.owner != body.whoAmI) continue;
                    if (projectile.bobber && projectile.localAI[2] > 0) itemMaterialTypes.Add((int)projectile.localAI[2]);
                    if (projectile.type == 651) { itemMaterialTypes.Add(530); itemMaterialTypes.Add(849); }
                }
            }
            return itemMaterialTypes.Contains(item.type);
        }

        private bool FinishItemCommit(Actor actor, List<CompanionItemChange> changes, string message, bool nativeEquip = false,
            bool deferCapture = false)
        {
            // All real writes have succeeded. Publish quantity ownership
            // before any notifications, native sync or save can throw.
            // Same-value cells never wrote, so they cannot donate a veto.
            var written=new HashSet<Item>();
            foreach(var change in changes)if(change.Before!=null)written.Add(change.Before);
            foreach(var change in changes)
            {
                if(change.Origins==null)continue;
                foreach(var origin in change.Origins)
                {
                    if(!written.Contains(origin))continue;
                    var observation=OwnerItems?.World;
                    bool fish=actor?.FishingLine.Storage?.RetainedSources?.Contains(origin)==true ||
                        observation?.ReturnedFish.Contains(origin)==true;
                    observation?.Transfer(origin,change.After);
                    if(!fish)continue;
                    if(change.Owner)observation?.ReturnedFish.Hold(change.After);
                    else RememberUnconfirmedSource(actor,change.After,origin.type);
                }
            }
            bool companionChanged = false, backpackChanged = false; string failure = null;
            foreach (var change in changes)
            {
                if (change.WorldChest) continue;
                companionChanged |= !change.Owner;
                backpackChanged |= !change.Owner && change.Area == CompanionInventoryArea.Inventory;
                if (!change.Owner && change.Area == CompanionInventoryArea.Inventory)
                {
                    FishingManualItemCommitted(actor, change.Slot, change.After);
                    if (change.Slot < 50 && (change.Before?.fishingPole > 0 || change.After?.fishingPole > 0))
                        actor.FishingLine.NextRodScan = 0;
                }
                if (!change.Owner && change.Area == CompanionInventoryArea.Armor)
                    InvalidateActorTileReach(actor.Body);
                if (change.Owner && !change.OwnerTrash)
                {
                    try { OwnerItems?.NotifyManualItemReplacement(owner, change.Array, change.Slot, change.Before, change.After); }
                    catch (Exception) { failure = "物品已移动，物品状态通知失败。"; }
                    int context = CompanionItemRules.EquipmentContext(change.Area, change.Slot);
                    if (!nativeEquip && change.StoredLoadout < 0 && context >= 0 && change.After?.IsAir == false &&
                        (change.Before == null || change.After.IsNotTheSameAs(change.Before)))
                    {
                        // Only a completed human equipment write reaches the
                        // achievement helper; projected slots and AI never do.
                        try { AchievementsHelper.HandleOnEquip(owner, change.After, context); }
                        catch (Exception) { failure = "装备已移动，原版成就通知未完成。"; }
                    }
                }
                if (Main.netMode == 1 && (change.Owner || !actor.Closing)) QueueItemSync(change.Owner ? owner : actor.Body, change.Owner ? null : actor,
                    change.OwnerTrash ? PlayerItemSlotID.TrashItem : change.StoredLoadout >= 0 ?
                    StoredLoadoutNetworkSlot(change.Area, change.StoredLoadout, change.Slot) : NetworkSlot(change.Area, change.Slot));
            }
            if (companionChanged && actor != null)
            {
                if (backpackChanged) CompanionHooks.RefreshVoidPickup(actor.Body);
                InvalidateItemSources(actor);
                // Capture failure retains this exact latest body. Retry only
                // captures/sends; it never executes the accepted transfer twice.
                actor.Dirty = true;
                // Continuous reforge captures at the end of that operation.
                // Slot publication still follows each real debit immediately.
                if (!deferCapture)
                {
                    pendingItemCaptures.Add(actor.Profile.Id);
                    try { CaptureActorState(actor); pendingItemCaptures.Remove(actor.Profile.Id); }
                    catch (Exception) { failure = "物品已移动，人物保存失败，请重试保存。"; }
                }
            }
            FlushItemSync(true);
            if (pendingItemSync.Count != 0) failure = "物品已移动，同步未完成。";
            Feedback = failure ?? message ?? "";
            return true;
        }

        internal bool HasPendingItemCapture(Guid id) { return pendingItemCaptures.Contains(id); }
        internal void ItemCaptureSucceeded(Guid id) { pendingItemCaptures.Remove(id); }
        internal bool RetryItemCapture(Guid id)
        {
            Actor actor;
            if (!pendingItemCaptures.Contains(id) || !actors.TryGetValue(id, out actor) || !profiles.OwnsActivation(id, actor.Generation)) return false;
            try { CaptureActorState(actor); pendingItemCaptures.Remove(id); return Result(true, "正在重试保存。"); }
            catch (Exception) { return Result(false, "人物保存失败，请重试保存。"); }
        }

        private void QueueItemSync(Player body, Actor actor, int slot)
        {
            for (int i = pendingItemSync.Count - 1; i >= 0; i--)
                if (ReferenceEquals(pendingItemSync[i].Body, body) && pendingItemSync[i].Slot == slot) pendingItemSync.RemoveAt(i);
            pendingItemSync.Add(new ItemSync { Body = body, Actor = actor, Session = session, Generation = actor?.Generation ?? 0, World = world, Slot = slot,
                MainConnection = Netplay.Connection, MainSocket = Netplay.Connection?.Socket, ActorConnection = actor?.Connection });
        }
        private void FlushItemSync(bool immediate = false)
        {
            if (pendingItemSync.Count == 0 || CompanionHooks.CurrentActor != null || !immediate && Main.GameUpdateCount < nextItemSync) return;
            nextItemSync = Main.GameUpdateCount + 60;
            for (int i = pendingItemSync.Count - 1; i >= 0; i--)
            {
                var pending = pendingItemSync[i];
                bool current = Main.netMode == 1 && pending.Session == session && ReferenceEquals(pending.World, world) &&
                    ReferenceEquals(world, Main.ActiveWorldFileData) && ReferenceEquals(owner, Main.LocalPlayer) &&
                    ReferenceEquals(pending.MainConnection, Netplay.Connection) && ReferenceEquals(pending.MainSocket, Netplay.Connection?.Socket);
                if (pending.Actor != null) current &= pending.Actor.Ready && !pending.Actor.Closing && pending.Actor.Generation == pending.Generation &&
                    ReferenceEquals(pending.Actor.Body, pending.Body) && ReferenceEquals(pending.ActorConnection, pending.Actor.Connection) &&
                    profiles.OwnsActivation(pending.Actor.Profile.Id, pending.Generation);
                else current &= ReferenceEquals(pending.Body, owner);
                if (!current) { pendingItemSync.RemoveAt(i); continue; }
                if (pending.Actor != null && pending.Slot < pending.Body.inventoryChestStack.Length &&
                    pending.Body.inventoryChestStack[pending.Slot]) continue;
                // SendData silently returns without sending when the primary
                // socket is down; CompanionConnection likewise drops terminal
                // sends. Neither return is a successful publication or ACK.
                if (Netplay.Connection == null || !Netplay.Connection.IsConnected() ||
                    pending.Actor != null && (pending.Actor.Connection == null || pending.Actor.Connection.Finished)) continue;
                try
                {
                    if (pending.Actor == null) NetMessage.SendData(5, -1, -1, null, pending.Body.whoAmI, pending.Slot);
                    else using (var scope = CompanionHooks.Enter(pending.Actor, pending.Actor.Aim))
                    {
                        NetMessage.SendData(5, -1, -1, null, pending.Body.whoAmI, pending.Slot);
                        if (!scope.PacketAccepted) continue;
                    }
                    pendingItemSync.RemoveAt(i);
                }
                catch (Exception) { /* Latest real slots remain authoritative for the bounded retry. */ }
            }
        }

        // Preserve existing internal command consumers; the actual window now
        // owns only the gesture chain. Legacy calls also notify/publish changes.
        internal bool Transfer(Guid id, bool fromOwner, CompanionInventoryArea area, int slot, bool wholeStack)
        {
            if (CompanionResources.IsBank(area)) return Result(false, "请从当前储存页面转移物品。");
            return Resource(id, a => CompanionResources.Transfer(owner, a.Body, fromOwner, area, slot, wholeStack, OwnerOperations, SupplySlotBlocked));
        }
        internal bool Equip(Guid id, bool fromOwner, int inventorySlot)
        { return Resource(id, a => CompanionResources.Equip(owner, a.Body, fromOwner, inventorySlot, OwnerOperations, SupplySlotBlocked)); }
        internal bool Unequip(Guid id, int armorSlot) { return Unequip(id, CompanionInventoryArea.Armor, armorSlot); }
        internal bool Unequip(Guid id, CompanionInventoryArea area, int slot)
        { return Resource(id, a => CompanionResources.Unequip(owner, a.Body, area, slot, OwnerOperations, SupplySlotBlocked)); }
        private bool Resource(Guid id, Func<Actor, CompanionResourceResult> command)
        {
            Actor actor;
            if (!ItemOwnerCurrent() || !actors.TryGetValue(id, out actor) || !ItemActorCurrent(id, actor)) return Result(false, "队友尚未就绪，当前不能交接物品。");
            if (Main.mouseItem != null && !Main.mouseItem.IsAir) return Result(false, "请先放回原版鼠标上的物品。");
            CancelItemGesture();
            var snapshots = new List<CompanionItemChange>(); var values = new List<Item>();
            for (int side = 0; side < 2; side++) foreach (CompanionInventoryArea area in Enum.GetValues(typeof(CompanionInventoryArea)))
            {
                if (CompanionResources.IsBank(area) || area == CompanionInventoryArea.Trash) continue;
                var array = CompanionResources.Items(side == 0 ? owner : actor.Body, area);
                for (int slot = 0; slot < array.Length && (area != CompanionInventoryArea.Inventory || slot < 58); slot++)
                { snapshots.Add(new CompanionItemChange { Owner = side == 0, Area = area, Slot = slot, Array = array, Before = array[slot] }); values.Add(array[slot].Clone()); }
            }
            try
            {
                var result = command(actor); if (!result.Changed) return Result(false, result.Message);
                var changes = new List<CompanionItemChange>();
                for (int i = 0; i < snapshots.Count; i++)
                    if (snapshots[i].Array[snapshots[i].Slot].IsNetStateDifferent(values[i]))
                    { snapshots[i].After = snapshots[i].Array[snapshots[i].Slot]; changes.Add(snapshots[i]); }
                return FinishItemCommit(actor, changes, result.Message);
            }
            catch (Exception e) { return Result(false, e.Message); }
        }
    }
}
