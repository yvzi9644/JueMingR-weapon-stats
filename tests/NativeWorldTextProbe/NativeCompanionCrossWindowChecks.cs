using System;
using System.Linq;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionItemGestureChecks
    {
        private static void CrossWindow(object host, Guid id, object actor, Player human, Player ai, bool network, object window = null)
        {
            var inv = CompanionInventoryArea.Inventory;
            var native = Main.mouseItem;
            var mirror = human.inventory[58];
            var previous = Main.chest[2];
            var tile = Main.tile[62, 50];
            var oldBag = human.inventory.ToArray();
            var oldAi = ai.inventory.ToArray();
            var pendingReach = Get(actor, "TileReachPending");
            int index = human.chest, x = human.chestX, y = human.chestY;
            bool inventory = Main.playerInventory, left = Main.mouseLeft, right = Main.mouseRight, release = Main.mouseLeftRelease;
            bool released = ai.releaseUseItem;
            var armor = ai.armor[3];
            var other = ai.Loadouts[1].Armor[3];
            var trash = ai.trashItem;
            var personal = human.bank2.item[2];
            bool Take(int slot) => Gesture(host, id, false, inv, slot, "Left");
            try
            {
                Main.playerInventory = Main.mouseLeft = Main.mouseLeftRelease = true;
                Main.mouseRight = false;
                Main.tile[62, 50] = new Tile { type = TileID.Containers };
                Main.tile[62, 50].active(true);
                var chest = Chest.CreateWorldChest(2, 62, 50);
                chest.Resize(60);
                human.chest = 2; human.chestX = 62; human.chestY = 50;
                Put(ai.inventory, 18, ItemID.Wood, 100);
                Put(chest.item, 55, ItemID.Wood, 9969);
                Put(chest.item, 3, ItemID.Wood, 9979);
                Require(Take(18), "AI stack held for a native chest");
                if (network)
                {
                    primaryPackets.Clear();
                    Call(host, "ObserveHeldChestFrame", actor, new byte[] { 80, (byte)human.whoAmI, 2, 0 });
                }
                ItemSlot.Handle(chest.item, 3, 55);
                Require(chest.item[55].stack == 9999 && ai.inventory[18].stack == 70 && ((Item)Get(host, "CursorItem")).stack == 70,
                    "native slot 55 accepts 30 immediately, no human intermediary: " + Get(host,"Feedback"));
                if (network)
                {
                    byte[] frame = primaryPackets.Single(p => p[2] == 32).Skip(2).ToArray();
                    Require(frame[3] == 55 && BitConverter.ToInt16(frame, 4) == 9999 && GetOptional(host, "heldChest") != null,
                        "a single human 32 serializes the actual chest, sending alone is not confirmation");
                    var old = frame.ToArray(); old[4]--;
                    Require(!(bool)Call(host, "ObserveHeldChestFrame", actor, old) && GetOptional(host, "heldChest") != null,
                        "a delayed old count cannot confirm the new write");
                    human.chest = -1;
                    Require((bool)Call(host, "ObserveHeldChestFrame", actor, frame) && GetOptional(host, "heldChest") == null &&
                        ai.inventory[18].stack == 70 && chest.item[55].stack == 9999,
                        "the AI observer confirms the human's broadcast once even after closing the chest");
                    human.chest = 2;
                    Call(window, "ToggleCore", true);
                    ItemSlot.Handle(chest.item, 3, 3);
                    Require(chest.item[3].stack == 9999 && ai.inventory[18].stack == 50,
                        "confirmation allows a distinct new partial transfer");
                    Call(window, "Close");
                    Set(Get(host,"heldChest"),"Deadline",Main.GameUpdateCount);
                    Call(host,"PumpHeldChestReceipt");
                    Call(window,"ToggleCore",true);
                    Call(window,"RefreshNotice");
                    var notice=Get(window,"fishNotice");
                    Require((Guid)Get(notice,"Profile")==id && ((string)Get(notice,"Message")).Contains("箱子交接") &&
                        (bool)Call(window,"CanDisplayFishNotice") && ai.inventory[18].stack == 50,
                        "an unconfirmed receipt survives a closed window and is offered for this AI on reopening");
                    Call(host,"FishNoticeDisplayed",notice);
                    Call(window,"Close");
                    Require(Call(host,"PendingFishNotice")==null, "acknowledging the exact displayed ticket clears it once");
                    return;
                }
                ItemSlot.Handle(chest.item, 3, 3);
                Call(host, "CancelItemGesture");
                Require(chest.item[3].stack == 9999 && ai.inventory[18].stack == 50,
                    "cancel keeps both real partial placements");
                Put(ai.inventory, 18, ItemID.Wood, 100);
                Put(human.inventory, 23, ItemID.Wood, 9996);
                Require((bool)Call(host, "RepeatItemPickup", id, false, inv, 18, 8), "eight-unit split");
                ItemSlot.Handle(human.inventory, 0, 23);
                Require(ai.inventory[18].stack == 97 && human.inventory[23].stack == 9999 &&
                    Preview(host, id, false, inv, 18).stack == 92 && ((Item)Get(host, "CursorItem")).stack == 5,
                    "the projected split and real source have separate remainders");
                human.chest = -3;
                human.bank2.item[2] = new Item();
                ItemSlot.Handle(human.bank2.item, 4, 2);
                Require(ai.inventory[18].stack == 92 && human.bank2.item[2].stack == 5 && !(bool)Get(host, "HasItemGesture"),
                    "only the currently open human bank accepts the remainder");

                Main.mouseItem = new Item(ItemID.Wood) { stack = 10 };
                human.inventory[58] = Main.mouseItem.Clone();
                Put(ai.inventory, 20, ItemID.Wood, 9996);
                Require(Take(20) && ai.inventory[20].stack == 9999 && Main.mouseItem.stack == 7 && human.inventory[58].stack == 7,
                    "real native mouse debits only three units and refreshes its actual 58 mirror");
                Put(ai.inventory, 21, ItemID.Aglet);
                Require(Take(21) && ai.inventory[21].stack == 7 && Main.mouseItem.type == ItemID.Aglet && human.inventory[58].type == ItemID.Aglet,
                    "real mouse receives the old AI item on swap");
                Require(Gesture(host, id, false, CompanionInventoryArea.Trash, 0, "Left") && Main.mouseItem.IsAir &&
                    human.inventory[58].IsAir && ai.trashItem.type == ItemID.Aglet, "real cursor can put an item in the AI trash");
                ai.inventory[21] = new Item();
                Require(Gesture(host, id, false, CompanionInventoryArea.Trash, 0, "Left") && Take(21) &&
                    ai.inventory[21].type == ItemID.Aglet && ai.trashItem.IsAir, "retrieve AI trash through its own scalar endpoint");

                Put(ai.inventory, 18, ItemID.Wood, 100);
                Require(Take(18), "pick up an actual world-use source");
                var before = ai.inventory[18].Clone();
                ai.inventory[18].stack--;
                Call(host, "HeldSourceUsed", actor, ai.inventory, 18, before, 1);
                Require((bool)Call(host, "ValidateItemGesture") && ((Item)Get(host, "CursorItem")).stack == 99 &&
                    ai.inventory[18].stack == 99, "one native consumption keeps the remaining 99 available without a second debit");
                Call(host, "CancelItemGesture");

                human.chest = -1;
                Put(ai.armor, 3, ItemID.Aglet);
                Put(ai.Loadouts[1].Armor, 3, ItemID.HermesBoots);
                ai.releaseUseItem = false;
                Require(Gesture(host, id, false, CompanionInventoryArea.Armor, 3, "Left") &&
                    (bool)Call(host, "TrySwitchCompanionLoadout", id, 1) && ai.CurrentLoadoutIndex == 0 &&
                    !Gesture(host, id, false, CompanionInventoryArea.Armor, 3, "Left") && ai.armor[3].type == ItemID.Aglet,
                    "deferred loadout request cannot route a second press into the old group");
                ai.releaseUseItem = true;
                Require((bool)Call(host, "TryManualFishingLoadout", actor) && ai.CurrentLoadoutIndex == 1,
                    "actual loadout swap follows the hand release");
                Require(Gesture(host, id, false, CompanionInventoryArea.Armor, 3, "Left") &&
                    ai.armor[3].type == ItemID.Aglet && ai.Loadouts[0].Armor[3].type == ItemID.HermesBoots &&
                    ((Item)Get(host, "CursorItem")).type == ItemID.HermesBoots, "swap binds both groups independently: " + Get(host, "Feedback"));
                Require((bool)Call(host, "TrySwitchCompanionLoadout", id, 0) && ai.CurrentLoadoutIndex == 0 &&
                    Gesture(host, id, false, CompanionInventoryArea.Armor, 3, "Left") && ai.armor[3].type == ItemID.HermesBoots &&
                    ai.Loadouts[1].Armor[3].type == ItemID.Aglet && !(bool)Get(host, "HasItemGesture"),
                    "placing the swapped item back never duplicates an equipment source");
                ai.armor[3].favorited = true;
                ai.Loadouts[1].Armor[3] = new Item();
                Require(Gesture(host, id, false, CompanionInventoryArea.Armor, 3, "Left") &&
                    (bool)Call(host, "TrySwitchCompanionLoadout", id, 1) && ai.armor[3].IsAir &&
                    ai.GetEffectiveArmor(3, out var shared).type == ItemID.HermesBoots && shared == 0 &&
                    Gesture(host, id, false, CompanionInventoryArea.Armor, 3, "Left") &&
                    ai.armor[3].type == ItemID.HermesBoots && !ai.armor[3].favorited && ai.Loadouts[0].Armor[3].IsAir &&
                    (bool)Call(host, "TrySwitchCompanionLoadout", id, 0) && ai.armor[3].IsAir,
                    "a shared loadout shadow accepts the original item without creating another copy");
            }
            finally
            {
                Call(host, "CancelItemGesture");
                Main.mouseItem = native; human.inventory[58] = mirror;
                Main.mouseLeft = left; Main.mouseRight = right; Main.mouseLeftRelease = release; Main.playerInventory = inventory;
                human.chest = index; human.chestX = x; human.chestY = y;
                Chest.RemoveChest(2);
                if (previous != null) Chest.Assign(previous);
                Main.tile[62, 50] = tile;
                ai.releaseUseItem = released;
                Set(actor, "TileReachPending", pendingReach);
                ai.armor[3] = armor; ai.Loadouts[1].Armor[3] = other; ai.trashItem = trash;
                Array.Copy(oldBag, human.inventory, oldBag.Length);
                Array.Copy(oldAi, ai.inventory, oldAi.Length);
                human.bank2.item[2] = personal;
            }
        }
    }
}
