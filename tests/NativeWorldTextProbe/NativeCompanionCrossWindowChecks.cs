using System;
using System.Linq;
using JueMingR.Features.CoinDeposit;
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
        private static void CrossWindow(object host, Guid id, object actor, Player human, Player ai, bool network,
            object window = null, object context = null)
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
                NativeChestFavoriteInputChecks.SetMarks(context, chest, true, 54);
                try
                {
                    Require(Take(18), "carry the remaining real stock to a protected blank");
                    ItemSlot.Handle(chest.item, 3, 54);
                    Require(chest.item[54].type == ItemID.Wood && chest.item[54].stack == 50 &&
                        ai.inventory[18].IsAir && !(bool)Get(host, "HasItemGesture"),
                        "the human's deliberate AI handoff still fills an empty protected slot");
                }
                finally { NativeChestFavoriteInputChecks.SetMarks(context, chest, false, 54); }
                DeferredCoinSwap(context, host, id, human, ai, chest);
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

        private static void DeferredCoinSwap(object context, object host, Guid id, Player human, Player ai, Chest chest)
        {
            var coins = Get(context, "CoinDeposit");
            var settings = (CoinSettings)Get(coins, "Settings");
            var intent = (CoinIntent)Get(coins, "Intent");
            NativeQuickItemChecks.Until(() => { Call(coins, "Poll"); return settings.Loaded && !settings.Busy; });
            bool wasEnabled = settings.Enabled;
            void Enable(bool value)
            {
                if (settings.Enabled != value) Require(settings.Set(value), "isolated coin preference accepted");
                NativeQuickItemChecks.Until(() => { Call(coins, "Poll"); return !settings.Busy; });
                Require(settings.Enabled == value, "isolated coin preference published");
            }
            var lookup = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.ChestFavorites.FavoriteSlots", true)
                .GetMethod("For", Flags, null, new[] { typeof(Chest) }, null);
            object Layout() => lookup.Invoke(null, new object[] { human.bank });
            int Remembered() => (int)Call(Layout(), "CoinType", 36);
            var piggy = human.bank.item;
            var prior = piggy[36];
            var priorAi = ai.bank.item[36];
            Projectile provider = null;
            int open = human.chest;
            void Split()
            {
                Put(ai.inventory, 18, ItemID.Wood, 4);
                human.inventory[24] = new Item();
                Require(Gesture(host, id, false, CompanionInventoryArea.Inventory, 18, "Right"), "split one real AI wood");
            }
            try
            {
                Enable(true);
                Require((bool)Get(coins, "Observing"), "coin intent bound to the actual human");
                human.chest = -2;
                Put(piggy, 36, ItemID.GoldCoin, 3);
                NativeChestFavoriteChecks.Enabled(context, true);
                NativeChestFavoriteChecks.Ready(context, human.bank);
                NativeChestFavoriteChecks.Toggle(context, piggy, 36);
                Split();
                ItemSlot.Handle(piggy, 4, 36);
                Require(((Item)Get(host, "CursorItem")).type == ItemID.GoldCoin && piggy[36].type == ItemID.GoldCoin &&
                    ai.inventory[18].stack == 4 && Remembered() == ItemID.GoldCoin && !intent.Protected && !intent.Pending,
                    "the swap is only projected until another slot accepts the gold");
                Call(host, "CancelItemGesture");
                Require(Remembered() == ItemID.GoldCoin && !intent.Protected && !intent.Pending &&
                    piggy[36].stack == 3 && human.inventory[24].IsAir, "cancel changes neither preference nor withdrawal intent");
                Split();
                ItemSlot.Handle(piggy, 4, 36);
                ItemSlot.Handle(human.inventory, 0, 24);
                Require(ai.inventory[18].stack == 3 && piggy[36].type == ItemID.Wood && piggy[36].stack == 1 &&
                    human.inventory[24].type == ItemID.GoldCoin && human.inventory[24].stack == 3 && intent.Protected &&
                    (bool)Call(Layout(), "IsMarked", 36) && Remembered() == 0,
                    "the third click commits all slots, forgets the denomination and protects the actual withdrawal");
                intent.ObserveRange(true, false);

                // Same slot number in the AI's independent bank. Its own
                // contents can reach the human without proving a withdrawal
                // from any of the local player's five container contexts.
                int projectile = Projectile.NewProjectile(human.GetProjectileSource_Item(human.HeldItem),
                    ai.Center, Microsoft.Xna.Framework.Vector2.Zero, ProjectileID.FlyingPiggyBank, 0, 0, human.whoAmI);
                provider = Main.projectile[projectile];
                var bankArea = CompanionInventoryArea.PiggyBank;
                Require((bool)Call(host, "OpenStorage", id, bankArea), "real provider opens the companion's piggy bank");
                Put(ai.bank.item, 36, ItemID.GoldCoin, 3);
                Split();
                Require(Gesture(host, id, false, bankArea, 36, "Left"), "swap with the companion's bank");
                ItemSlot.Handle(human.inventory, 0, 24);
                Require(ai.bank.item[36].type == ItemID.Wood && human.inventory[24].type == ItemID.GoldCoin &&
                    human.inventory[24].stack == 3 && Remembered() == 0 && !intent.Protected && !intent.Pending,
                    "the AI's bank never supplies the player's withdrawal evidence");
                Call(host, "SetItemStorage", id, CompanionInventoryArea.Inventory);

                // Automatic-deposit protection is independent of favorite marks.
                NativeChestFavoriteChecks.Toggle(context, piggy, 36);
                NativeChestFavoriteChecks.Enabled(context, false);
                foreach (int index in new[] { -3, -4, -5, chest.index })
                {
                    human.chest = index;
                    var items = human.GetCurrentContainer().item;
                    var previous = items[36];
                    try
                    {
                        Put(items, 36, ItemID.SilverCoin, 5);
                        Split();
                        ItemSlot.Handle(items, index >= 0 ? 3 : index == -5 ? 32 : 4, 36);
                        ItemSlot.Handle(human.inventory, 0, 24);
                        Require(items[36].type == ItemID.Wood && human.inventory[24].type == ItemID.SilverCoin &&
                            human.inventory[24].stack == 5 && intent.Protected, "real deferred withdrawal from context " + index);
                        intent.ObserveRange(true, false);
                    }
                    finally { items[36] = previous; }
                }
            }
            finally
            {
                Call(host, "CancelItemGesture");
                if (provider != null) provider.Kill();
                human.chest = open;
                piggy[36] = prior;
                ai.bank.item[36] = priorAi;
                Enable(wasEnabled);
            }
        }
    }
}
