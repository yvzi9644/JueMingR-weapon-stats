using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.ChestFavorites;
using JueMingR.TerrariaHost.Items;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Only a click discovers entrances. The ordinary fish pump owns the one
        // in-flight 85 and its saved slot mask, even if fishing is switched off.
        internal bool NearbyStack(Guid id)
        {
            if (!ItemOwnerCurrent() || !actors.TryGetValue(id, out var actor) || !ItemActorCurrent(id, actor) ||
                Main.ServerSideCharacter || !CompanionZones.Current.Ready || CompanionHooks.FishingChestStack == null)
                return Result(false, "队友当前不能堆叠物品。");
            var player = actor.Body;
            if (itemDraft != null || Main.mouseItem?.IsAir == false || actor.DrainingActions || CraftPreparingArchive(actor) ||
                player.IsStackingItems() || actor.FishingLine.Storage?.Pending != null)
                return Result(false, "请先完成当前物品操作。");

            var state = actor.FishingLine.Storage ?? (actor.FishingLine.Storage = new CompanionFishStorage());
            var batch = new List<FishSource>();
            var types = new HashSet<int>();
            for (int slot = 10; slot < 50; slot++)
            {
                Item item = player.inventory[slot];
                if (!CanStackNearby(slot, item) || slot == player.selectedItem ||
                    state.RetainedSources?.Contains(item) == true || TaskChestSourceHeld(actor, slot) ||
                    !SupplyAdmitted(actor, player.inventory, 0, slot) || !FishingLoanAllowsDeposit(actor, slot)) continue;
                batch.Add(new FishSource { Slot = slot, Item = item, Type = item.type, Prefix = item.prefix, Stack = item.stack });
                types.Add(item.type);
            }
            if (batch.Count == 0) return Result(false, "普通背包里没有可堆叠的物品。");

            int moved = 0;
            bool localStarted = false;
            try
            {
                var banks = ItemNearbyStorage.NativeChestStack.ReachableBanksForBatch(player,
                    bank => HasNearbyType(bank, types), (CompanionZones.Current.Kinds & ZoneKind.Interact) == 0 ? null : FishEntrance);
                if (banks != null && banks.Count != 0 && !StackNearbyBanks(actor, batch, banks, out moved)) return false;
                if (batch.Count == 0) return Result(true, NearbyStackMessage(actor, moved));

                if (Main.netMode == 1)
                {
                    // Packet 85 cannot name destinations. Reject only kinds whose
                    // possible server-side targets would violate an interaction zone.
                    var denied = new HashSet<int>();
                    foreach (int type in types) if (!CanSendFishDeposit(player, type)) denied.Add(type);
                    batch.RemoveAll(s => denied.Contains(s.Type) || (state.ExpiredSlots & (1UL << s.Slot)) != 0);
                    if (batch.Count != 0)
                    {
                        state.ManualStack = true;
                        state.BankMoved = moved;
                        PrepareFishDeposit(actor, state, batch.ToArray());
                        return Result(true, moved == 0 ? "正在请求堆叠到队友附近的箱子。" : "已存入个人储存，正在请求堆叠剩余物品。");
                    }
                }
                else if (Main.netMode == 0)
                {
                    var targets = new List<PositionedChest>();
                    bool filter = (CompanionZones.Current.Kinds & ZoneKind.Interact) != 0;
                    foreach (var target in NearbyChests.GetChestsInRangeOf(player.position))
                    {
                        var chest = target.chest;
                        if (!chest.bankChest && !chest.IsLockedOrInUse() && (!filter || FishChestAllowed(chest)) &&
                            HasNearbyType(chest, types, FavoriteSlots.For(chest))) targets.Add(target);
                    }
                    if (targets.Count != 0)
                    {
                        var items = new Item[batch.Count];
                        var slots = new PlayerItemSlotID.SlotReference[batch.Count];
                        for (int i = 0; i < batch.Count; i++)
                        {
                            var source = batch[i];
                            if (!FishSourceCurrent(player, source)) return Result(false, "背包物品已变化，已停止堆叠。");
                            items[i] = source.Item;
                            slots[i] = new PlayerItemSlotID.SlotReference(player, PlayerItemSlotID.Inventory0 + source.Slot);
                        }
                        var native = CompanionHooks.FishingChestStack;
                        using (CompanionHooks.Enter(actor, actor.Aim, inventory: true))
                        {
                            var packed = native.Prepare(player, items, slots);
                            localStarted = true;
                            native.TransferSelected(player, packed, targets);
                        }
                        int deposited = 0;
                        foreach (var source in batch)
                        {
                            Item actual = player.inventory[source.Slot];
                            int delta = source.Stack - (actual.IsAir ? 0 : actual.stack);
                            if (delta == 0) continue;
                            deposited += delta;
                            FollowStoredPickup(actor, source, actual);
                            FishingManualItemCommitted(actor, source.Slot, actual);
                        }
                        if (deposited > 0)
                        {
                            actor.Dirty = true;
                            InvalidateItemSources(actor);
                            ItemGestureRevision++;
                            moved += deposited;
                            pendingItemCaptures.Add(id);
                            CaptureActorState(actor);
                            pendingItemCaptures.Remove(id);
                        }
                    }
                }
                return Result(moved != 0, NearbyStackMessage(actor, moved));
            }
            catch (Exception error)
            {
                if (localStarted)
                {
                    actor.Dirty = true;
                    foreach (var source in batch) RememberUnconfirmedSource(actor, source.Item, source.Type);
                }
                if (state.ManualStack) CancelUnsentFishStorage(actor);
                FaultReport?.Report("companion", "nearby-stack", error, "stopped");
                return Result(false, "堆叠中断，请核对队友背包和容器。");
            }
        }

        internal static bool CanStackNearby(int slot, Item item) => slot >= 10 && slot < 50 &&
            item?.IsAir == false && !item.favorited && !item.IsACoin;

        private static string NearbyStackMessage(Actor actor, int moved) =>
            actor.Profile.Name + (moved > 0 ? "已堆叠 " + moved + " 件物品。" : "附近没有能接收这些物品的容器。");

        private static bool CanSendBatch(Player player, FishSource[] sources)
        {
            if ((CompanionZones.Current.Kinds & ZoneKind.Interact) == 0) return CompanionZones.Current.Ready;
            var checkedTypes = new HashSet<int>();
            foreach (var source in sources)
                if (checkedTypes.Add(source.Type) && !CanSendFishDeposit(player, source.Type)) return false;
            return true;
        }

        // The fish pump checks one type, an explicit stack click checks a
        // batch. Keep the same short circuit for unmarked destinations.
        private static bool HasNearbyType(Chest chest, HashSet<int> types, SlotLayout marks = default, int singleType = 0)
        {
            bool match = false, room = !marks.HasMarks;
            for (int i = 0; i < chest.maxItems; i++)
            {
                var item = chest.item[i];
                if (item.IsAir) room = room || !marks.IsMarked(i);
                else if (types == null ? item.type == singleType : types.Contains(item.type))
                {
                    match = true;
                    room |= item.stack < item.maxStack;
                }
                if (match && room) return true;
            }
            return false;
        }

        // The native transfer visits every destination cell. Project only the
        // banks reached by this click so favorites and loan returns stay put.
        private bool StackNearbyBanks(Actor actor, List<FishSource> batch, List<PositionedChest> banks, out int moved)
        {
            var p = actor.Body;
            var id = actor.Profile.Id;
            moved = 0;
            var draft = new CompanionItemDraft(owner, p, id, actor.Generation, session, world,
                (o, area, slot) => ItemSlotBlocked(false, p, area, slot),
                bankCurrent: area => banks.Exists(b => ReferenceEquals(b.chest.item, CompanionResources.Items(p, area))));
            var projected = draft.Project(false, CompanionInventoryArea.Inventory, 50);
            var targets = new List<Tuple<CompanionInventoryArea, Item[], bool[]>>();
            foreach (var target in banks)
            {
                var bank = target.chest;
                int account = -bank.index - 1;
                var area = (CompanionInventoryArea)((int)CompanionInventoryArea.PiggyBank + account - 1);
                var blocked = new bool[bank.item.Length];
                for (int i = 0; i < blocked.Length; i++)
                    blocked[i] = bank.item[i].favorited || !SupplyAdmitted(actor, bank.item, account, i) ||
                        FishingGearSourceHeld(actor, bank.item, i) || draft.Blocked(false, area, i);
                targets.Add(Tuple.Create(area, draft.Project(false, area, blocked.Length), blocked));
            }
            for (int pass = 0; pass < 2; pass++)
                foreach (var target in targets)
                    foreach (var source in batch)
                        moved += StackNearbyInto(draft, ref projected[source.Slot], target.Item2, target.Item3, pass != 0);
            if (moved == 0) return true;
            draft.Stage(false, CompanionInventoryArea.Inventory, projected);
            foreach (var target in targets) draft.Stage(false, target.Item1, target.Item2);
            if (!ItemActorCurrent(id, actor) || !draft.TryPrepare(out var changes))
                return Result(false, "队友物品已变化，请重新堆叠。");
            foreach (var change in changes) change.Apply();
            ItemGestureRevision++;
            for (int i = batch.Count - 1; i >= 0; i--)
            {
                var source = batch[i];
                var actual = p.inventory[source.Slot];
                FollowStoredPickup(actor, source, actual);
                if (actual.IsAir) batch.RemoveAt(i);
                else { source.Item = actual; source.Stack = actual.stack; }
            }
            FinishItemCommit(actor, changes, "");
            return string.IsNullOrEmpty(Feedback);
        }

        internal static int StackNearbyInto(CompanionItemDraft draft, ref Item source, Item[] target, bool[] blocked, bool empty)
        {
            if (source.IsAir) return 0;
            int type = source.type;
            if (empty && !Array.Exists(target, item => !item.IsAir && item.type == type)) return 0;
            int before = source.stack;
            for (int slot = 0; slot < target.Length; slot++)
            {
                var item = target[slot];
                if (blocked[slot] || item.favorited || item.IsAir != empty || !empty && !Item.CanStack(item, source)) continue;
                int count = Math.Min(source.stack, empty ? source.maxStack : item.maxStack - item.stack);
                if (count <= 0) continue;
                if (empty) { item = target[slot] = source.Clone(); item.stack = 0; }
                item.stack += count;
                draft.Contribute(source, item);
                source.stack -= count;
                if (source.stack == 0) { source = new Item(); return before; }
            }
            return before - source.stack;
        }
    }
}
