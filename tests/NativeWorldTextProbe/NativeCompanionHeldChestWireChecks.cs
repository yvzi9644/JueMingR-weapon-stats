using System;
using System.Net.Sockets;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionTeamChecks
    {
        // The client and the native server must see different chest and
        // inventory objects. Only framed bytes cross this boundary.
        private static void HeldChestWire(object host, Guid id, object actor, Player ai, Player human,
            Player[] server, Pair primary, TcpClient secondary)
        {
            var client = Main.player;
            var oldChest = Main.chest[2];
            var oldTile = Main.tile[62, 50];
            var oldSource = ai.inventory[19];
            var oldServerSource = server[ai.whoAmI].inventory[19];
            var oldCursor = Main.mouseItem;
            bool inventory = Main.playerInventory, left = Main.mouseLeft, right = Main.mouseRight, release = Main.mouseLeftRelease;
            int sender = human.whoAmI, index = human.chest, x = human.chestX, y = human.chestY;
            void Server(Chest chest)
            {
                Main.player = server; Main.netMode = 2; Main.dedServ = true; Main.myPlayer = 255;
                Chest.Assign(chest);
            }
            void Client()
            {
                Main.player = client; Main.netMode = 1; Main.dedServ = false; Main.myPlayer = sender;
            }
            try
            {
                Main.tile[62, 50] = new Tile { type = TileID.Containers };
                Main.tile[62, 50].active(true);
                Main.playerInventory = Main.mouseLeft = Main.mouseLeftRelease = true;
                Main.mouseRight = false;
                Main.mouseItem = new Item();
                var local = Chest.CreateWorldChest(2, 62, 50);
                Put(ai.inventory, 19, ItemID.Wood, 100);
                Put(server[ai.whoAmI].inventory, 19, ItemID.Wood, 100);
                var gesture = Enum.Parse(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture"), "Left");
                Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, 19, gesture),
                    "carry an actual AI stack before the human opens a chest");
                human.chest = -1;
                NetMessage.SendData(31, -1, -1, null, 62, 50);
                var open = ReadKind(primary.Peer.GetStream(), 31);
                var remote = Chest.CreateWorldChest(2, 62, 50);
                remote.Resize(60);
                Put(remote.item, 55, ItemID.Wood, 9969);
                Server(remote);
                Apply(open, sender);
                Require(server[sender].chest == 2, "native server grants the chest only to the human");
                Client();
                Chest.Assign(local);
                var primaryReplies = primary.Client.GetStream();
                Apply(ReadKind(primaryReplies, 155), 256);
                for (int slot = 0; slot < local.maxItems; slot++) Apply(ReadKind(primaryReplies, 32), 256);
                Apply(ReadKind(primaryReplies, 33), 256);
                Require(human.chest == 2 && human.chestX == 62 && human.chestY == 50 && local.maxItems == 60 &&
                    local.item[55].stack == 9969, "native 155, 32 and 33 bind the actual client chest and its full size");
                NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return (int)Get(actor, "ObservedOwnerChest") == 2; });
                ItemSlot.Handle(local.item, 3, 55);
                Require(GetOptional(host, "heldChest") != null && ai.inventory[19].stack == 70 && local.item[55].stack == 9999,
                    "human has issued the assignment, but server and observer are still pending");
                ItemSlot.Handle(local.item, 3, 2);
                Require(local.item[2].IsAir && ((Item)Get(host, "CursorItem")).stack == 70,
                    "a press during confirmation neither replays nor destroys the remaining preview");
                var assign = ReadKind(primary.Peer.GetStream(), 32);
                var debit = ReadKind(secondary.GetStream(), 5);
                Server(remote);
                Apply(assign, sender);
                Apply(debit, ai.whoAmI);
                Require(remote.item[55].stack == 9999 && server[ai.whoAmI].inventory[19].stack == 70,
                    "real server consumes the human 32 and the AI debit from separate TCP streams");
                Client();
                Chest.Assign(local);
                NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return GetOptional(host, "heldChest") == null; });
                Require(local.item[55].stack == 9999 && ai.inventory[19].stack == 70 && ((Item)Get(host, "CursorItem")).stack == 70,
                    "the original AI receive path confirms the server broadcast without reapplying it");
                NetMessage.SendData(31, -1, -1, null, 67, 50);
                ItemSlot.Handle(local.item, 3, 2);
                Require(local.item[2].IsAir && ((Item)Get(host, "CursorItem")).stack == 70,
                    "pending native switch cannot place into the old chest");
                Call(host, "CancelItemGesture");
                Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, 19, gesture),
                    "pick up again after cancellation");
                ItemSlot.Handle(local.item, 3, 2);
                Require(local.item[2].IsAir && ai.inventory[19].stack == 70,
                    "cancelling a draft cannot grant write access to the old chest");
                Call(host, "CancelItemGesture");
                human.chest = -1;
                Call(host, "PumpHeldChestReceipt");
                Require(GetOptional(host, "openingChestSocket") == null, "closing the old chest releases its guard");
                human.chest = 2;
                NetMessage.SendData(31, -1, -1, null, 68, 50);
                Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, 19, gesture),
                    "begin holding only after the native switch was requested");
                Set(host, "openingChestDeadline", Main.GameUpdateCount);
                ItemSlot.Handle(local.item, 3, 2);
                Require(local.item[2].IsAir && ai.inventory[19].stack == 70 &&
                    ((string)Get(host, "Feedback")).Contains("关闭原箱"), "silent refusal never authorizes the old chest");
                NetMessage.SendData(31, -1, -1, null, 62, 50);
                Apply(Packet(33, w => { w.Write((short)2); w.Write((short)62); w.Write((short)50); w.Write((byte)0); }), 256);
                Require(GetOptional(host, "openingChestSocket") == null, "a fresh matching native 33 releases the hold");
                Console.WriteLine("PASS loopback human 31, server 155/32/33, AI 80, human 32 and AI 5, AI-observed 32, pending switch across pickup and cancellation.");
            }
            finally
            {
                Client();
                Call(host, "CancelItemGesture");
                human.chest = index; human.chestX = x; human.chestY = y;
                server[sender].chest = -1;
                ai.inventory[19] = oldSource;
                server[ai.whoAmI].inventory[19] = oldServerSource;
                Set(actor, "ObservedOwnerChest", -1);
                Main.mouseItem = oldCursor;
                Main.mouseLeft = left; Main.mouseRight = right; Main.mouseLeftRelease = release; Main.playerInventory = inventory;
                Chest.RemoveChest(2);
                if (oldChest != null) Chest.Assign(oldChest);
                Main.tile[62, 50] = oldTile;
            }
        }
    }
}
