using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.ChestFavorites;
using Terraria;
using Terraria.Net.Sockets;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private readonly Dictionary<Actor, TaskChestTransfer> taskChestTransfers = new Dictionary<Actor, TaskChestTransfer>();
        private ISocket expiredChestSocket;
        private Dictionary<(int Chest, int Slot, int Type, int Prefix, int Stack), WeakReference<CompanionConnection>> expiredChestWrites;

        private sealed class TaskChestTransfer
        {
            internal TaskExecution Execution;
            internal Chest Chest;
            internal Player Body;
            internal CompanionConnection Connection;
            internal RemoteServer Primary;
            internal ISocket PrimarySocket;
            internal int ActorSlot;
            internal long Fence, ReceiptActivation, PrimaryBarrier;
            internal uint Deadline;
            internal bool Opened, FenceSeen, Cancelled, Released, Sent, Deposit, WaitingForRevival;
            internal Item[] Snapshot;
            internal int Completed, InFlight, Slot;
            internal Item Expected;
            internal List<CompanionItemChange> Changes;
            internal Item[] Before;
            internal CompanionProfile ProtectedRevision;
            internal ulong HeldSlots;
        }

        private CompanionTaskOutcome BeginTaskChestTransfer(TaskExecution execution, TaskResourceEnd source, TaskResourceEnd destination)
        {
            var actor = execution.Actor;
            var chest = source.Chest ?? destination.Chest;
            if (taskChestTransfers.ContainsKey(actor) || taskChestTransfers.Values.Any(flow => ReferenceEquals(flow.Chest, chest)))
                return TaskOutcome("waiting", "正在结算上一次世界箱操作。");
            if (actor.Connection == null || actor.Body.chest != -1 || !TaskChestReachable(actor, chest))
                return TaskOutcome("failed", "队友暂时无法打开指定箱子。");
            var pending = new TaskChestTransfer { Execution = execution, Chest = chest, Body = actor.Body, Connection = actor.Connection,
                Primary = Netplay.Connection, PrimarySocket = Netplay.Connection?.Socket, ActorSlot = actor.Body.whoAmI,
                ReceiptActivation = actor.Generation,
                Fence = -(++wormholeSequence * 2), Deadline = Main.GameUpdateCount + 300, Deposit = destination.Chest != null };
            // Order this open after prior requests on the same role. An old
            // 33 from a cancelled visit may arrive on this same connection.
            if (!SendWormholeFence(actor, pending.Fence)) return TaskOutcome("failed", "队友连接未准备好打开箱子。");
            using (var scope = CompanionHooks.Enter(actor, actor.Aim))
            {
                NetMessage.SendData(31, number: chest.x, number2: chest.y);
                if (!scope.PacketAccepted) return TaskOutcome("failed", "队友连接未接受打开箱子的请求。");
            }
            taskChestTransfers.Add(actor, pending);
            execution.State = pending;
            return TaskOutcome("waiting", "正在等待服务器确认打开指定箱子。");
        }

        private CompanionTaskOutcome AdvanceTaskChestTransfer(TaskExecution execution, TaskChestTransfer pending)
        {
            if (!TaskChestCurrent(pending))
                return TaskOutcome(pending.Sent ? "unconfirmed" : "failed", "箱子连接或实例已改变。", pending.Completed);
            if (Main.GameUpdateCount >= pending.Deadline)
                return TaskOutcome(pending.Sent ? "unconfirmed" : pending.Completed > 0 ? "partial" : "failed",
                    pending.Sent ? TaskChestPendingDetail(pending) : "等待箱子内容、打开资格或物品保存超时。", pending.Completed);
            if (pending.Sent || !pending.Opened || pending.PrimaryBarrier > primarySource.Completed)
                return TaskOutcome("waiting", "正在等待原版箱子结果。", pending.Completed);
            if (pending.Expected != null) return SendTaskChestSlot(pending);
            if (pending.Completed >= execution.Number("amount"))
            {
                CloseTaskChest(pending);
                return TaskOutcome("succeeded", "服务器已确认移动 " + pending.Completed + " 件。", pending.Completed);
            }
            if (!TryTaskResourceEnd(execution.Actor, execution.Text("source"), out var source, out var reason) ||
                !TryTaskResourceEnd(execution.Actor, execution.Text("destination"), out var destination, out reason))
                return TaskOutcome(pending.Completed > 0 ? "partial" : "failed", reason, pending.Completed);
            var worldEnd = source.Chest != null ? source : destination;
            worldEnd.Items = pending.Snapshot;
            worldEnd.Count = pending.Snapshot.Length;
            (pending.Deposit ? source : destination).Count = CompanionBehavior.MainInventorySlots;
            var outcome = CommitTaskTransfer(execution, source, destination, pending);
            return outcome.State == "failed" && pending.Completed > 0 ? TaskOutcome("partial", outcome.Detail, pending.Completed) : outcome;
        }

        private bool TaskChestCurrent(TaskChestTransfer flow)
        {
            var actor = flow.Execution.Actor;
            return TaskChestReceiptCurrent(flow) && actor.Generation == flow.Execution.Job.Identity.Activation &&
                actor.Ready && !actor.Body.dead && !actor.DrainingActions;
        }

        private bool TaskChestReceiptCurrent(TaskChestTransfer flow) =>
            TaskChestReceiptContext(flow) && flow.Execution.Actor.Generation == flow.ReceiptActivation &&
            profiles.OwnsActivation(flow.Execution.Job.Identity.ProfileId, flow.ReceiptActivation);

        private bool TaskChestReceiptContext(TaskChestTransfer flow)
        {
            var actor = flow.Execution.Actor;
            var identity = flow.Execution.Job.Identity;
            var chest = flow.Chest;
            // The already-sent slot is acknowledged on the human primary
            // stream, not the actor's outbound relay. Actor EOF stops new
            // actions but does not replace that stream or its original lease.
            return Main.netMode == 1 && !actor.Closing && identity.WorldSession == session && ReferenceEquals(world, Main.ActiveWorldFileData) &&
                identity.ProfileId == actor.Profile.Id && identity.OwnerId == actor.Profile.OwnerId &&
                identity.DataEpoch == actor.Profile.DataEpoch &&
                ReferenceEquals(actor.Body, flow.Body) && flow.ActorSlot == actor.Body.whoAmI && ReferenceEquals(OwnedSlot(flow.ActorSlot), actor) &&
                ReferenceEquals(actor.Connection, flow.Connection) &&
                ReferenceEquals(flow.Primary, Netplay.Connection) && flow.PrimarySocket != null &&
                ReferenceEquals(flow.PrimarySocket, Netplay.Connection?.Socket) && flow.Primary.IsConnected() &&
                ReferenceEquals(Main.chest[chest.index], chest);
        }

        private void RenewTaskChestReceiptAfterDeath(Actor actor, long previous)
        {
            if (actor.Body.difficulty != 0 || !taskChestTransfers.TryGetValue(actor, out var flow) ||
                !flow.Sent || flow.Connection.Finished || !flow.Cancelled || flow.ReceiptActivation != previous || !TaskChestReceiptContext(flow)) return;
            // Only the original submitted slot survives softcore death.
            // Open, send and movement still require the original activation.
            flow.ReceiptActivation = actor.Generation;
            flow.WaitingForRevival = true;
            flow.Deadline = Main.GameUpdateCount + (uint)Math.Max(0, actor.Body.respawnTimer) + 300;
        }

        private void ReleaseTaskChestOpenForDeath(Actor actor)
        {
            if (actor.Body.dead && taskChestTransfers.TryGetValue(actor, out var flow) && flow.Sent &&
                flow.ReceiptActivation == actor.Generation && TaskChestReceiptContext(flow))
                ReleaseTaskChestOpen(flow);
        }

        private CompanionTaskOutcome PrepareTaskChestSlot(TaskChestTransfer pending, Item[] projected, int moved, List<CompanionItemChange> changes)
        {
            int slot = -1;
            // One original 32 and one exact backpack write set are kept per slot.
            for (int i = 0; i < projected.Length; i++)
                if (projected[i].IsNetStateDifferent(pending.Snapshot[i])) { slot = i; break; }
            var actor = pending.Execution.Actor;
            var held = actor.Body.inventoryChestStack;
            if (slot < 0 || changes.Count == 0 || changes.Any(change =>
                change.Owner || !ReferenceEquals(change.Array, actor.Body.inventory) || change.Slot >= held.Length ||
                held[change.Slot] || TaskChestSourceHeld(actor, change.Slot)))
                return TaskOutcome("failed", "队友背包与箱子的待移动槽位已变化。", pending.Completed);
            if (pending.Deposit && changes.Any(change => TaskChestDropsOnDeath(actor.Body, change.Before)))
                return TaskOutcome("failed", "这些物品可能在原版死亡时掉落，无法安全等待服务器收存。", pending.Completed);
            var result = projected[slot];
            var key = (pending.Chest.index, slot, result.type, (int)result.prefix, result.stack);
            if (ReferenceEquals(expiredChestSocket, pending.PrimarySocket) && expiredChestWrites != null &&
                expiredChestWrites.TryGetValue(key, out var writer))
            {
                // Only an identical 32 can credit this write. The same actor's
                // ordered 154/31 and complete open snapshot follow its old
                // write on the server. A *subsequent* primary 154 response
                // drains any resulting broadcast before a new 32 is sent.
                if (!writer.TryGetTarget(out var connection) || !ReferenceEquals(connection, pending.Connection))
                    return TaskOutcome("failed", "这个箱格上次存取未确认，请核对物品并换一个箱格。", pending.Completed);
                if (pending.PrimaryBarrier == 0)
                {
                    pending.PrimaryBarrier = primarySource.Sent + 1;
                    primarySource.Requested = true;
                    return TaskOutcome("waiting", "正在核对上一次箱子操作的回传顺序。", pending.Completed);
                }
                expiredChestWrites.Remove(key);
            }

            pending.Slot = slot;
            pending.Expected = projected[slot];
            pending.InFlight = moved;
            pending.Changes = changes;
            pending.Before = changes.Select(change => change.Before.Clone()).ToArray();
            pending.Deadline = Main.GameUpdateCount + 300;
            foreach (var change in changes)
            {
                held[change.Slot] = true;
                pending.HeldSlots |= 1UL << change.Slot;
            }
            // Persist exact sources before sending. Recovery retains local
            // inventory without guessing the contents of a remote chest.
            if (pending.Deposit)
            {
                CaptureActorState(actor, fishingDepositUnconfirmedSlots: pending.HeldSlots);
                pending.ProtectedRevision = actor.Profile;
            }
            return SendTaskChestSlot(pending);
        }

        private static bool TaskChestDropsOnDeath(Player actor, Item item) =>
            actor.difficulty == 1 || actor.difficulty == 2 || item.IsACoin ||
            item.type >= 1522 && item.type <= 1527 || item.type == 3643;

        private CompanionTaskOutcome SendTaskChestSlot(TaskChestTransfer pending)
        {
            var actor = pending.Execution.Actor;
            var chest = pending.Chest;
            int slot = pending.Slot;
            if (!TaskChestCurrent(pending) || !WorldWorkTravelReady(pending.Execution) || !TaskChestReachable(actor, chest) || actor.Body.chest != chest.index ||
                slot >= chest.item.Length || !TaskChestBackpackCurrent(pending))
                return TaskOutcome("failed", "发送前，箱子或队友背包槽位已变化。", pending.Completed);
            if (pending.Deposit)
            {
                if (!ReferenceEquals(actor.Profile, pending.ProtectedRevision) || profiles.SaveFailed(actor.Profile.Id))
                    return TaskOutcome("failed", "未确认存入记录的保存，箱子操作未发送。", pending.Completed);
                if (!profiles.IsRevisionSaved(pending.ProtectedRevision))
                    return TaskOutcome("waiting", "正在保存队友的待确认存入记录。", pending.Completed);
            }
            // A layout can change while the actor's pending deposit is saved.
            // Judge an append against the actor's confirmed snapshot, never
            // the primary connection's possibly stale local contents. Once
            // sent, continue processing the real receipt even if marked later.
            var before = pending.Snapshot[slot];
            if (FavoriteSlots.IsMarked(chest, slot) && (!pending.Deposit || before.IsAir ||
                !Item.CanStack(before, pending.Expected) || pending.Expected.stack <= before.stack))
                return TaskOutcome(pending.Completed > 0 ? "partial" : "failed", "这个箱格已受收藏保护。", pending.Completed);
            var original = chest.item[slot];
            try
            {
                // Native 32 serializes from the real indexed chest. The
                // primary stream remains the owner of its local world copy.
                chest.item[slot] = pending.Expected;
                using (var scope = CompanionHooks.Enter(actor, actor.Aim))
                {
                    NetMessage.SendData(32, number: chest.index, number2: slot);
                    if (!scope.PacketAccepted) return TaskOutcome("failed", "队友连接未发送箱子操作。", pending.Completed);
                }
            }
            catch (CompanionConnection.SendQueueFullException) when (!pending.Connection.IsRelay)
            { return TaskOutcome("failed", "队友连接的发送队列未接收箱子操作。", pending.Completed); }
            catch (Exception)
            {
                // A relay may have published bytes before throwing. Keep
                // the submitted slot protected and await original evidence.
            }
            finally { chest.item[slot] = original; }
            pending.Sent = true;
            pending.Execution.MarkSubmitted();
            pending.Deadline = Main.GameUpdateCount + 300;
            return TaskOutcome("waiting", "箱子操作已发送，等待服务器回传实际槽位。", pending.Completed);
        }

        private bool ConsumeTaskChestActorFrame(Actor actor, byte[] frame)
        {
            int id = frame[0];
            if (id != 32 && id != 33 && id != 155 || !taskChestTransfers.TryGetValue(actor, out var flow) || !TaskChestCurrent(flow)) return false;
            if (!flow.FenceSeen) return true;
            if (frame.Length < 3 || BitConverter.ToInt16(frame, 1) != flow.Chest.index) return true;
            // The open response is ordered after a native size frame and all
            // actual slots on this connection. Section broadcasts alone
            // cannot grant a private chest interaction.
            if (!flow.Opened && id == 155 && frame.Length == 5)
            {
                int count = BitConverter.ToInt16(frame, 3);
                flow.Snapshot = count > 0 && count <= Chest.AbsoluteMaxItemsWeCanEverReachInAChestForNow ? new Item[count] : null;
            }
            if (!flow.Opened && id == 32 && flow.Snapshot != null && frame.Length == 9 && frame[3] < flow.Snapshot.Length)
            {
                var item = new Item();
                item.SetDefaults(BitConverter.ToInt16(frame, 7));
                item.Prefix(frame[6]);
                item.stack = BitConverter.ToInt16(frame, 4);
                flow.Snapshot[frame[3]] = item;
            }
            if (id == 33 && frame.Length >= 8 && BitConverter.ToInt16(frame, 3) == flow.Chest.x &&
                BitConverter.ToInt16(frame, 5) == flow.Chest.y && flow.Snapshot != null && flow.Snapshot.All(item => item != null))
            {
                flow.Opened = true;
                actor.Body.chest = flow.Chest.index;
                actor.Body.chestX = flow.Chest.x;
                actor.Body.chestY = flow.Chest.y;
            }
            return true;
        }

        private void ObserveTaskChestFence(Actor actor)
        {
            if (actor.WorldSource.Pings.Count != 0 && taskChestTransfers.TryGetValue(actor, out var flow) &&
                TaskChestCurrent(flow) && actor.WorldSource.Pings.Peek() == flow.Fence) flow.FenceSeen = true;
        }

        internal void ObserveTaskChestPrimary(byte[] data, int start, int length)
        {
            if (taskChestTransfers.Count == 0 || length != 9) return;
            int index = BitConverter.ToInt16(data, start + 1);
            var flow = taskChestTransfers.Values.FirstOrDefault(candidate => candidate.Sent && candidate.Chest.index == index);
            if (flow == null || Main.GameUpdateCount >= flow.Deadline || !TaskChestReceiptCurrent(flow) || flow.Slot != data[start + 3]) return;
            var expected = flow.Expected;
            var actual = flow.Chest.item[flow.Slot];
            if (expected.stack != BitConverter.ToInt16(data, start + 4) || expected.prefix != data[start + 6] ||
                expected.type != BitConverter.ToInt16(data, start + 7) || actual == null || expected.IsNetStateDifferent(actual)) return;
            var actor = flow.Execution.Actor;
            if (!TaskChestBackpackCurrent(flow))
            {
                EndUnconfirmedTaskChest(flow, "服务器已更新箱子，但队友背包的预留槽位已变化，未结算背包。", receiptSeen: true);
                return;
            }
            flow.Snapshot[flow.Slot] = expected;
            flow.Completed += flow.InFlight;
            flow.Expected = null; flow.Sent = false;
            flow.Deadline = Main.GameUpdateCount + 300;
            var changes = flow.Changes;
            foreach (var change in changes) change.Apply();
            ReleaseTaskChestBackpack(flow);
            FinishItemCommit(actor, changes, "");
            bool complete = flow.Completed == flow.Execution.Number("amount");
            // Recall stops future chest slots, not this original primary 32.
            flow.Cancelled |= actor.DrainingActions;
            if (flow.Cancelled || complete)
            {
                CloseTaskChest(flow);
                flow.Execution.Settle(TaskOutcome(complete ? "succeeded" : "partial",
                    (flow.Cancelled ? "停止后确认实际移动 " : "服务器已确认移动 ") + flow.Completed + " 件。", flow.Completed));
            }
            else if (flow.Execution.Job.Paused)
                flow.Execution.Settle(TaskOutcome("waiting", "已确认移动 " + flow.Completed + " 件，恢复后继续。", flow.Completed));
        }

        private static bool TaskChestBackpackCurrent(TaskChestTransfer flow)
        {
            var inventory = flow.Execution.Actor.Body.inventory;
            for (int i = 0; i < flow.Changes.Count; i++)
            {
                var change = flow.Changes[i];
                // Native lock flags are a mirror for original consumers, not
                // proof that this particular request owns or has lost a slot.
                if (!ReferenceEquals(change.Array, inventory) || (flow.HeldSlots & (1UL << change.Slot)) == 0 ||
                    !ReferenceEquals(inventory[change.Slot], change.Before) || flow.Before[i].IsNetStateDifferent(change.Before) ||
                    flow.Before[i].favorited != change.Before.favorited)
                    return false;
            }
            return true;
        }

        private ulong TaskChestHeldSlots(Actor actor) =>
            taskChestTransfers.TryGetValue(actor, out var flow) && ReferenceEquals(actor.Body, flow.Body) ? flow.HeldSlots : 0;

        internal ulong LiveStorageSlots(Actor actor) => TaskChestHeldSlots(actor) | FishingStorageHeldSlots(actor);

        private static ulong ArchivedStorageSlots(Actor actor) => actor.Profile.FishingDepositUnconfirmedSlots & ~actor.ResolvedDepositSlots;

        internal bool TaskChestSourceHeld(Actor actor, int slot) =>
            (uint)slot < CompanionBehavior.MainInventorySlots && ((ArchivedStorageSlots(actor) | LiveStorageSlots(actor)) & (1UL << slot)) != 0;

        private bool TaskChestPreparingArchive(Actor actor) => taskChestTransfers.TryGetValue(actor, out var flow) &&
            flow.Deposit && !flow.Sent && flow.ProtectedRevision != null && flow.HeldSlots != 0;

        private static void ReleaseTaskChestBackpack(TaskChestTransfer flow)
        {
            if (flow.HeldSlots == 0) return;
            var actor = flow.Execution.Actor;
            var held = flow.Body.inventoryChestStack;
            ulong mask = flow.HeldSlots;
            flow.HeldSlots = 0; flow.Changes = null; flow.Before = null; flow.ProtectedRevision = null;
            var identity = flow.Execution.Job.Identity;
            if (!ReferenceEquals(actor.Body, flow.Body) || actor.Profile.Id != identity.ProfileId ||
                actor.Profile.OwnerId != identity.OwnerId || actor.Profile.DataEpoch != identity.DataEpoch) return;
            for (int i = 0; i < held.Length; i++)
                if ((mask & (1UL << i)) != 0) held[i] = false;
            if (flow.Deposit) actor.ResolvedDepositSlots |= actor.Profile.FishingDepositUnconfirmedSlots & mask;
        }

        private static string TaskChestPendingDetail(TaskChestTransfer flow) => flow.Deposit ?
            "世界箱存入未确认，已保留背包物品。请核对箱子。" : "世界箱取出未确认，队友背包未增加物品。";

        private void EndUnconfirmedTaskChest(TaskChestTransfer flow, string reason, bool receiptSeen = false)
        {
            // Primary 32 has no actor or request id. Remember only the exact
            // unobserved result, without retaining a disconnected actor.
            var actor = flow.Execution.Actor;
            if (flow.Sent && !receiptSeen && flow.PrimarySocket != null && ReferenceEquals(flow.PrimarySocket, Netplay.Connection?.Socket) &&
                ReferenceEquals(world, Main.ActiveWorldFileData) && flow.Execution.Job.Identity.WorldSession == session)
            {
                if (!ReferenceEquals(expiredChestSocket, flow.PrimarySocket))
                {
                    expiredChestSocket = flow.PrimarySocket;
                    expiredChestWrites = new Dictionary<(int, int, int, int, int), WeakReference<CompanionConnection>>();
                }
                var item = flow.Expected;
                expiredChestWrites[(flow.Chest.index, flow.Slot, item.type, item.prefix, item.stack)] =
                    new WeakReference<CompanionConnection>(flow.Connection);
            }
            if (!actor.Closing && ReferenceEquals(actor.Body, flow.Body) &&
                profiles.OwnsActivation(actor.Profile.Id, actor.Generation))
            {
                if (flow.Deposit)
                {
                    for (int i = 0; i < flow.Changes.Count; i++)
                        RememberUnconfirmedSource(actor, flow.Changes[i].Before, flow.Before[i].type);
                    actor.Dirty = true;
                }
                ReleaseTaskChestBackpack(flow);
            }
            CloseTaskChest(flow);
            flow.Execution.Settle(TaskOutcome("unconfirmed", reason, flow.Completed));
        }

        private void CancelTaskChestTransfer(TaskExecution execution)
        {
            if (!(execution.State is TaskChestTransfer flow)) return;
            flow.Cancelled = true;
            if (flow.Sent) return; // Keep this lease and original attempt until authoritative settlement.
            CloseUnsentTaskChest(flow);
            if (flow.Completed > 0 && execution.Job.State == "cancelled")
                execution.Settle(TaskOutcome("partial", "停止前已确认移动 " + flow.Completed + " 件。", flow.Completed));
        }

        private void CloseUnsentTaskChest(TaskChestTransfer flow)
        {
            ReleaseTaskChestBackpack(flow);
            CloseTaskChest(flow);
            var actor = flow.Execution.Actor;
            if (actor.ResolvedDepositSlots != 0) CaptureActorState(actor);
        }

        private void CloseTaskChest(TaskChestTransfer flow)
        {
            if (!taskChestTransfers.TryGetValue(flow.Execution.Actor, out var current) || !ReferenceEquals(current, flow)) return;
            taskChestTransfers.Remove(flow.Execution.Actor);
            ReleaseTaskChestOpen(flow);
        }

        private static void ReleaseTaskChestOpen(TaskChestTransfer flow)
        {
            if (flow.Released) return;
            flow.Released = true;
            var actor = flow.Execution.Actor;
            if (!ReferenceEquals(actor.Body, flow.Body) || actor.Generation != flow.Execution.Job.Identity.Activation) return;
            if (actor.Body.chest == flow.Chest.index) actor.Body.chest = -1;
            if (!ReferenceEquals(actor.Connection, flow.Connection) || flow.Connection.Finished) return;
            try { using (CompanionHooks.Enter(actor, actor.Aim)) NetMessage.SendData(33, number: -1); }
            catch (Exception)
            {
                // A failed release cannot keep a private chest lease behind.
                // The original server releases it when this actor disconnects.
                flow.Connection.Disconnect("无法关闭队友的世界箱操作。");
            }
        }

        private void RetireTaskChestConnection(Actor actor)
        {
            if (!taskChestTransfers.TryGetValue(actor, out var flow)) return;
            if (!flow.Sent) { CloseUnsentTaskChest(flow); return; }
            flow.Cancelled = true;
            flow.Execution.Settle(TaskOutcome("unconfirmed", "队友连接中断。" + TaskChestPendingDetail(flow), flow.Completed));
        }

        private void PumpTaskChestReceipts()
        {
            if (taskChestTransfers.Count == 0) return;
            foreach (var flow in taskChestTransfers.Values.Where(candidate => candidate.Sent).ToArray())
            {
                if (!TaskChestReceiptCurrent(flow))
                {
                    EndUnconfirmedTaskChest(flow, TaskChestPendingDetail(flow));
                    continue;
                }
                if (flow.WaitingForRevival)
                {
                    if (flow.Body.dead)
                    {
                        if (Main.GameUpdateCount < flow.Deadline) continue;
                        EndUnconfirmedTaskChest(flow, TaskChestPendingDetail(flow));
                        continue;
                    }
                    flow.WaitingForRevival = false;
                    if (!flow.Connection.Finished) flow.Deadline = Main.GameUpdateCount + 300;
                }
                if (Main.GameUpdateCount >= flow.Deadline)
                    EndUnconfirmedTaskChest(flow, TaskChestPendingDetail(flow));
            }
        }

        private bool WaitingForTaskChestActor(Actor actor) =>
            taskChestTransfers.TryGetValue(actor, out var flow) && flow.Sent;

        private bool TaskChestCanStillReply(Actor actor) => taskChestTransfers.TryGetValue(actor, out var flow) &&
            flow.Sent && Main.GameUpdateCount < flow.Deadline && TaskChestReceiptCurrent(flow);

        internal void ObserveTaskChestLease(int actorSlot, int chestIndex, bool closeFrame = false)
        {
            if (taskChestTransfers.Count == 0) return;
            var flow = taskChestTransfers.Values.FirstOrDefault(candidate => candidate.Sent &&
                (candidate.ActorSlot == actorSlot && candidate.Chest.index != chestIndex ||
                 candidate.ActorSlot != actorSlot && candidate.Chest.index == chestIndex));
            if (flow == null || !TaskChestReceiptCurrent(flow)) return;
            // The old body's own close releases its UI lease. An accepted
            // slot was sent before that close and still has its own receipt.
            if (closeFrame && actorSlot == flow.ActorSlot && chestIndex < 0 && flow.Released &&
                flow.ReceiptActivation != flow.Execution.Job.Identity.Activation) return;
            EndUnconfirmedTaskChest(flow, TaskChestPendingDetail(flow));
        }
    }
}
