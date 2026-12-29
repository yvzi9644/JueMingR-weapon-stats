using System;
using System.Collections.Generic;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // The server excludes the sender from message 32. The companion's
        // own FIFO stream observes the human's write without decoding it into
        // the shared chest a second time. Keep only this outstanding batch.
        private sealed class HeldChestReceipt
        {
            internal Actor Actor;
            internal CompanionConnection Receiver;
            internal object Socket, World;
            internal long Session, Generation;
            internal Chest Chest;
            internal int Index, X, Y, Buffered;
            internal uint Deadline;
            internal readonly List<ChestSlotWrite> Slots = new List<ChestSlotWrite>();
        }
        private sealed class ChestSlotWrite
        {
            internal CompanionItemChange Change;
            internal Item Expected;
        }
        private HeldChestReceipt heldChest;
        private int openingChestX, openingChestY;
        private object openingChestSocket;
        private uint openingChestDeadline;

        // A 31 does not close the old UI while the server is deciding.
        // The server can decline silently. Never retarget a click at the
        // old object, even if an earlier 33 arrives in the meantime. The
        // request belongs to the human socket, not to any cursor or AI.
        internal void OpeningHeldChest(int x, int y)
        {
            if (owner == null || owner.chest < 0) return;
            openingChestSocket = Netplay.Connection.Socket;
            openingChestDeadline = Main.GameUpdateCount + 300;
            openingChestX = x;
            openingChestY = y;
        }

        internal void OpenedHeldChest()
        {
            if (openingChestSocket != null && (owner == null || owner.chest < 0 ||
                owner.chestX == openingChestX && owner.chestY == openingChestY)) openingChestSocket = null;
        }

        private bool ChangingHeldChest()
        {
            if (openingChestSocket == null) return false;
            if (Main.netMode != 1 || Netplay.Connection?.Socket != openingChestSocket || owner == null || owner.chest < 0)
            { openingChestSocket = null; return false; }
            return true;
        }

        private bool PrepareHeldChest(Actor actor, List<CompanionItemChange> changes, out HeldChestReceipt receipt)
        {
            receipt = null;
            foreach (var change in changes)
            {
                if (!change.WorldChest) continue;
                int index = owner.chest;
                if (index < 0 || index >= Main.chest.Length || Main.chest[index]?.item != change.Array ||
                    change.Array[change.Slot] != change.Before || Main.chest[index].x != owner.chestX ||
                    Main.chest[index].y != owner.chestY || ChangingHeldChest() ||
                    Chest.IsLocked(owner.chestX, owner.chestY)) return false;
                if (Main.netMode != 1) continue;
                if (heldChest != null || !Netplay.Connection.IsConnected() || actor?.Connection == null ||
                    actor.Connection.Finished || !ItemActorCurrent(actor.Profile.Id, actor)) return false;
                if (receipt == null)
                    receipt = new HeldChestReceipt {
                        Actor = actor, Receiver = actor.Connection, Socket = Netplay.Connection.Socket,
                        World = world, Session = session, Generation = actor.Generation, Chest = Main.chest[index],
                        Index = index, X = owner.chestX, Y = owner.chestY, Deadline = Main.GameUpdateCount + 300
                    };
                receipt.Slots.Add(new ChestSlotWrite { Change = change, Expected = change.After.Clone() });
            }
            return true;
        }

        private void SendHeldChest(HeldChestReceipt receipt)
        {
            heldChest = receipt;
            receipt.Buffered = receipt.Receiver.BufferedReceiveCount;
            try
            {
                foreach (var write in receipt.Slots)
                    NetMessage.SendData(32, -1, -1, null, receipt.Index, write.Change.Slot);
            }
            catch (Exception)
            {
                // SendData may already have written to the socket. Never replay
                // a chest assignment, or replace a later item with the old one.
                receipt.Deadline = Main.GameUpdateCount;
            }
        }

        private bool HeldChestCurrent(HeldChestReceipt pending) =>
            Main.netMode == 1 && pending.Session == session && pending.World == world &&
            pending.Socket == Netplay.Connection?.Socket && pending.Actor.Generation == pending.Generation &&
            pending.Receiver == pending.Actor.Connection && Main.chest[pending.Index] == pending.Chest &&
            pending.Chest.x == pending.X && pending.Chest.y == pending.Y;

        private bool ObserveHeldChestFrame(Actor actor, byte[] packet)
        {
            if (packet.Length == 4 && packet[0] == 80 && packet[1] == owner?.whoAmI)
                actor.ObservedOwnerChest = BitConverter.ToInt16(packet, 2);
            var pending = heldChest;
            if (pending == null || pending.Actor != actor || pending.Receiver != actor.Connection) return false;
            if (pending.Buffered > 0) { pending.Buffered--; return false; }
            if (packet.Length != 9 || packet[0] != 32 || BitConverter.ToInt16(packet, 1) != pending.Index ||
                !HeldChestCurrent(pending) || actor.ObservedOwnerChest != pending.Index) return false;
            for (int i = 0; i < pending.Slots.Count; i++)
            {
                var change = pending.Slots[i].Change;
                if (packet[3] != change.Slot) continue;
                var item = change.After;
                if (change.Array != pending.Chest.item || change.Array[change.Slot] != item ||
                    item.IsNetStateDifferent(pending.Slots[i].Expected) ||
                    item.type != BitConverter.ToInt16(packet, 7) || item.prefix != packet[6] ||
                    item.stack != BitConverter.ToInt16(packet, 4)) return false;
                pending.Slots.RemoveAt(i);
                if (pending.Slots.Count == 0)
                {
                    heldChest = null;
                    if (Feedback == "正在确认箱内物品。") Feedback = "已交接。";
                }
                return true;
            }
            return false;
        }

        private void PumpHeldChestReceipt()
        {
            if (openingChestSocket != null) ChangingHeldChest();
            var pending = heldChest;
            if (pending == null || HeldChestCurrent(pending) && !pending.Receiver.FinishedAndDrained &&
                unchecked((int)(Main.GameUpdateCount - pending.Deadline)) < 0) return;
            heldChest = null;
            NotifyItemUnconfirmed(pending.Actor, "箱子交接");
            if (Feedback == "正在确认箱内物品。") Feedback = "";
        }
    }
}
