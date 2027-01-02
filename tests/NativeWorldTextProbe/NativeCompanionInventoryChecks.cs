using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.GameContent.Creative;
using Terraria.GameContent.NetModules;
using Terraria.GameContent.UI.States;
using Terraria.Net;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionInventoryChecks
    {
        internal static void Run(object context, object host, Guid id, Player owner, Player ai)
        {
            var assembly = host.GetType().Assembly;
            var operation = assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionBulkOperation", true);
            bool Bulk(string name) => (bool)Call(host, "BulkItems", id, CompanionInventoryArea.Inventory, Enum.Parse(operation, name));
            var inventory = ai.inventory.ToArray();
            var human = owner.inventory.ToArray();
            var bank = ai.bank2.item.ToArray();
            var prior = Main.chest[0];
            var position = ai.position;
            var tiles = new Tile[4,2];
            var zones = AccessTools.Field(assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones", true), "current");
            var previousZones = zones.GetValue(null);
            try
            {
                for (int x = 0; x < 4; x++)
                    for (int y = 0; y < 2; y++)
                    {
                        tiles[x,y] = Main.tile[60+x,51+y];
                        var tile = new Tile { type = x < 2 ? TileID.Safes : TileID.Containers,
                            frameX = (short)(x % 2 * 18), frameY = (short)(y * 18) };
                        tile.active(true);
                        Main.tile[60+x,51+y] = tile;
                    }
                var favorite = ai.inventory[13] = new Item(ItemID.Wood) { stack = 100, favorited = true };
                ai.inventory[14] = new Item(ItemID.Wood) { stack = 20 };
                Require(Bulk("LootAll") && ReferenceEquals(ai.inventory[13], favorite) && favorite.stack == 100 &&
                    owner.inventory.Take(58).Where(i => i.type == ItemID.Wood).Sum(i => i.stack) == 20,
                    "loot takes the unmarked stock only");
                owner.inventory[20] = new Item(ItemID.Wood) { stack = 2 };
                Require(Bulk("QuickStack") && ReferenceEquals(ai.inventory[13], favorite) && favorite.stack == 100 &&
                    ai.inventory.Any(i => i.type == ItemID.Wood && !i.favorited),
                    "favorite qualifies a matching destination without accepting a single unit");
                var ammo = ai.inventory[54] = new Item(ItemID.WoodenArrow) { stack = 100, favorited = true };
                ai.inventory[18] = new Item(ItemID.WoodenArrow) { stack = 50 };
                Terraria.UI.ItemSorting.SetupWhiteLists();
                Bulk("Sort");
                Require(ReferenceEquals(ai.inventory[54], ammo) && ammo.stack == 100 && ammo.favorited &&
                    ai.inventory.Where(i => i.type == ItemID.WoodenArrow).Sum(i => i.stack) == 150 &&
                    ai.inventory.Skip(55).Take(3).Any(i => i.type == ItemID.WoodenArrow && i.stack == 50),
                    "ammunition sorting may fill another ammo cell without refilling a marked one");

                for (int i = 0; i < 58; i++) ai.inventory[i] = new Item();
                ai.Center = new Vector2(60*16, 51*16);
                Main.chest[0] = null;
                Chest.CreateWorldChest(0, 62, 51);
                var chest = Main.chest[0];
                for (int i = 0; i < chest.maxItems; i++) chest.item[i] = new Item(ItemID.IronHelmet);
                for (int i = 0; i < ai.bank2.item.Length; i++) ai.bank2.item[i] = new Item(ItemID.IronHelmet);
                ai.bank2.item[0] = new Item(ItemID.Wood) { stack = 1, favorited = true };
                ai.bank2.item[1] = new Item(ItemID.Wood) { stack = 9974 };
                chest.item[0] = new Item(ItemID.Wood) { stack = 9969 };
                ai.inventory[1] = new Item(ItemID.Wood) { stack = 8 };
                ai.inventory[10] = new Item(ItemID.Wood) { stack = 100 };
                ai.inventory[11] = new Item(ItemID.Wood) { stack = 4, favorited = true };
                ai.inventory[12] = new Item(ItemID.CopperCoin) { stack = 4 };
                zones.SetValue(null, AccessTools.Method(previousZones.GetType(), "Empty").Invoke(null,
                    new object[] { Main.maxTilesX, Main.maxTilesY }));
                chest.item[1] = new Item();
                NativeChestFavoriteInputChecks.SetMarks(context, chest, true, 0, 1);
                try
                {
                    Require((bool)Call(host, "NearbyStack", id) && ai.inventory[10].stack == 45 &&
                        ai.inventory[1].stack == 8 && ai.inventory[11].stack == 4 && ai.inventory[12].stack == 4 &&
                        ai.bank2.item[0].stack == 1 && ai.bank2.item[1].stack == 9999 && chest.item[0].stack == 9999 &&
                        chest.item[1].IsAir, "nearby stack: 25 safe + 30 marked stack + 45 remainder, reserved blank untouched: " + Get(host, "Feedback"));
                }
                finally { NativeChestFavoriteInputChecks.SetMarks(context, chest, false, 0, 1); }
                FishingSharing(host, owner, ai);
                Research(host, id, owner, ai);
                int Amount(int held, bool completeOnly) => (int)AccessTools.Method(host.GetType(), "ResearchAmount")
                    .Invoke(null, new object[] { held, 93, 100, completeOnly });
                Require(Amount(20,false)==7 && Amount(3,false)==3 && Amount(3,true)==0 && Amount(7,true)==7,
                    "research uses the deficit, incoming trash copies require completion");
            }
            finally
            {
                zones.SetValue(null, previousZones);
                Array.Copy(inventory, ai.inventory, inventory.Length);
                Array.Copy(human, owner.inventory, human.Length);
                Array.Copy(bank, ai.bank2.item, bank.Length);
                ai.position = position;
                Call(host, "CaptureActorState", Call(host, "Owned", ai), null, null);
                Main.chest[0] = prior;
                for (int x = 0; x < 4; x++)
                    for (int y = 0; y < 2; y++) Main.tile[60+x,51+y] = tiles[x,y];
            }
        }

        private static void FishingSharing(object host, Player human, Player ai)
        {
            int mode = Main.netMode, team = ai.team;
            bool humanInfo = human.accFishFinder, aiInfo = ai.accFishFinder;
            int slot = Array.FindIndex(Main.player, p => p != null && !p.active && p != ai && p != human);
            var previous = Main.player[slot];
            bool CanRead() => (bool)AccessTools.Method(host.GetType(), "CanReadFishingPower")
                .Invoke(null, new object[] { human, ai });
            try
            {
                ai.accFishFinder = human.accFishFinder = false;
                Main.netMode = 1;
                ai.team = 2;
                var other = Main.player[slot] = new Player { whoAmI = slot, team = 2, active = true, accFishFinder = true };
                other.Center = ai.Center + new Vector2(800, 0);
                Require(!CanRead(), "exactly 800 pixels is outside vanilla information sharing");
                other.Center -= Vector2.UnitX;
                Require(CanRead() && !ai.accFishFinder, "a teammate at 799 shares visibility without writing the actor's equipment");
                other.dead = true;
                Require(!CanRead(), "a dead teammate cannot share fishing information");
                human.accFishFinder = true;
                Require(CanRead(), "the owner's own effective information is sufficient");
                human.accFishFinder = false;
                ai.accFishFinder = true;
                Require(CanRead(), "the fishing actor's own information is sufficient");
            }
            finally
            {
                Main.netMode = mode; ai.team = team;
                Main.player[slot] = previous;
                human.accFishFinder = humanInfo; ai.accFishFinder = aiInfo;
            }
        }

        private static void Research(object host, Guid id, Player human, Player ai)
        {
            var oldTracker = ai.creativeTracker;
            var oldTrash = ai.trashItem;
            var difficulty = ai.difficulty;
            int gameMode = Main.GameMode;
            bool inventory = Main.playerInventory;
            var menu = Main.CreativeMenu;
            var priorPress = Get(host, "slotPress");
            var profiles = Get(host, "profiles");
            var gesture = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true);
            try
            {
                var catalog = CreativeItemSacrificesCatalog.Instance;
                if (catalog.SacrificeCountNeededByItemId.Count == 0) catalog.Initialize();
                Main.GameMode = 3; ai.difficulty = 3;
                ai.creativeTracker = new CreativeUnlocksTracker();
                var tracker = ai.creativeTracker.ItemSacrifices;
                int humanProgress = human.creativeTracker.ItemSacrifices.GetSacrificeCount(ItemID.Wood);
                Require(tracker.TryGetSacrificeNumbers(ItemID.Wood, out _, out int cap) && cap > 7,
                    "the original wood research requirement permits the partial-completion specimen");
                tracker.RegisterItemSacrifice(ItemID.Wood, cap - 7);
                ai.inventory[22] = new Item(ItemID.Wood) { stack = 20 };
                Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, 22, Enum.Parse(gesture,"Left")),
                    "research begins on the actor's own real preview");
                // The CPU fixture has no renderer. Use the original menu and
                // category state without activating the XNB-backed page layout.
                var research = Main.CreativeMenu = new CreativeUI();
                var page = new UICreativePowersMenu();
                Set(Get(page, "_mainCategory"), "CurrentOption", 2);
                Set(research, "_uiState", page);
                research.ResumeMenuFromGamepadSearch();
                Main.playerInventory = true;
                var slot = (Item[])Get(research, "_itemSlotsForUI");
                Item humanSlot = research.GetItemByIndex(0);
                object[] view = { slot, true, null };
                Require((bool)Call(host, "ResearchView", view) && (bool)Get(host,"ResearchSlotOccupied") &&
                    ((Item)view[2]).stack == 20 && humanSlot.IsAir && ReferenceEquals(slot[0], humanSlot),
                    "the native research view borrows the AI preview without populating the human return slot");
                object[] args = { 0 };
                var confirm = AccessTools.Method(typeof(CreativeUI), "SacrificeItem", new[] { typeof(int).MakeByRefType() });
                Require(confirm.Invoke(research, args).ToString() == "SacrificedAndDone" && (int)args[0] == 7 &&
                    ai.inventory[22].stack == 13 && ((Item)Get(host,"CursorItem")).stack == 13 &&
                    tracker.GetSacrificeCount(ItemID.Wood) == cap && human.creativeTracker.ItemSacrifices.GetSacrificeCount(ItemID.Wood) == humanProgress,
                    "the AI's own research consumes exactly seven and leaves thirteen on its own preview");
                Set(Get(page, "_mainCategory"), "CurrentOption", 1);
                Call(host, "ValidateResearchView");
                Require(!(bool)Get(host,"ResearchSlotOccupied") && ((Item)Get(host,"CursorItem")).stack == 13 &&
                    humanSlot.IsAir && ReferenceEquals(research.GetItemByIndex(0),humanSlot),
                    "leaving research restores the AI's remainder while the native return slot stays empty");
                Call(host, "CancelItemGesture");
                ai.trashItem = new Item(ItemID.StoneBlock) { stack = 2 };
                ai.inventory[23] = new Item(ItemID.DirtBlock) { stack = 1 };
                Require((bool)Call(host, "QuickTrashGesture", id, false, CompanionInventoryArea.Inventory, 23) &&
                    tracker.GetSacrificeCount(ItemID.StoneBlock) == 2 && tracker.GetSacrificeCount(ItemID.DirtBlock) == 0 &&
                    ai.trashItem.type == ItemID.DirtBlock && ai.trashItem.stack == 1,
                    "an insufficient incoming trash copy does not advance research, the displaced stack does");
                NativeQuickItemChecks.Until(() => { Call(profiles,"Pump"); return (bool)Call(profiles,"IsSaved",id); });
                var reloaded = (Player)Call(profiles, "LoadBody", Call(host, "Find", id));
                Require(reloaded.creativeTracker.ItemSacrifices.GetSacrificeCount(ItemID.Wood) == cap &&
                    reloaded.creativeTracker.ItemSacrifices.GetSacrificeCount(ItemID.StoneBlock) == 2 &&
                    reloaded.inventory[22].stack == 13 && reloaded.trashItem.IsAir,
                    "the actor's actual archive saves research and its debit, not transient trash");
                ResearchTransport(host, id, human, ai, page, confirm);
            }
            finally
            {
                Call(host, "CancelItemGesture");
                ai.creativeTracker = oldTracker; ai.trashItem = oldTrash;
                ai.difficulty = difficulty; Main.GameMode = gameMode;
                Main.playerInventory = inventory; Main.CreativeMenu = menu;
                Set(host, "slotPress", priorPress);
            }
        }

        private static void ResearchTransport(object host, Guid id, Player human, Player ai, UICreativePowersMenu page, MethodInfo confirm)
        {
            var actor = Call(host, "Owned", ai);
            var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            var previous = GetOptional(actor, "Connection");
            var mode = Main.netMode;
            int state = Netplay.Connection.State;
            var socket = Netplay.Connection.Socket;
            var buffer = NetMessage.buffer[256];
            var primary = new CombatSocket();
            var research = Main.CreativeMenu;
            var slots = (Item[])Get(research, "_itemSlotsForUI");
            var tracker = ai.creativeTracker.ItemSacrifices;
            var left = Enum.Parse(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true), "Left");
            var humanStone = human.creativeTracker.ItemSacrifices.GetSacrificeCount(ItemID.StoneBlock);
            int reports = 0;
            byte[] report = null;
            IDisposable Connection(params object[] args) => (IDisposable)Activator.CreateInstance(connectionType,
                BindingFlags.NonPublic | BindingFlags.Instance, null, args, null);
            void Forward(byte[] frame)
            {
                if (frame[2] != MessageID.NetModules) return;
                report = frame;
                reports++;
                // Simulate the Steam adapter failing the flow after handing
                // off this exact frame. Its final delivery cannot be inferred.
                Call(Get(actor, "Connection"), "Disconnect", "isolated relay failure");
                throw new System.IO.IOException("relay result unknown");
            }
            void Bind(int slot = 24)
            {
                Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, slot, left),
                    "fresh pickup for native research: " + GetOptional(host,"Feedback"));
                Require((bool)Call(host, "ResearchView", slots, true, null) && (bool)Get(host,"ResearchSlotOccupied"),
                    $"native research binding: mode={Main.GameMode}/{ai.difficulty} menu={research.IsShowingResearchMenu()} " +
                    $"blocked={research.Blocked} inventory={Main.playerInventory} ssc={Main.ServerSideCharacter} " +
                    $"nativeSlot={slots[0].type} held={Get(host,"HasItemGesture")} feedback={GetOptional(host,"Feedback")}");
            }
            bool Click(CreativeUI.ItemSacrificeResult result, int amount)
            {
                object[] args = { 0 };
                return (CreativeUI.ItemSacrificeResult)confirm.Invoke(research, args) == result && (int)args[0] == amount;
            }
            try
            {
                if (NetManager.Instance.GetModule<NetCreativeUnlocksPlayerReportModule>() == null)
                    Terraria.Initializers.NetworkInitializer.Load();
                Netplay.Connection.Socket = primary;
                Netplay.Connection.State = 10;
                NetMessage.buffer[256] = new MessageBuffer { whoAmI = 256 };
                Main.netMode = 1;
                Main.playerInventory = true;
                research.ResumeMenuFromGamepadSearch();
                Set(Get(page, "_mainCategory"), "CurrentOption", 2);
                Require(tracker.TryGetSacrificeNumbers(ItemID.StoneBlock, out int have, out int cap) && cap - have > 7,
                    "the second material supports a partial debit");
                tracker.RegisterItemSacrifice(ItemID.StoneBlock, cap - have - 7);
                var source = ai.inventory[24] = new Item(ItemID.StoneBlock) { stack = 20 };
                using (var queue = Connection("localhost", 0))
                {
                    Set(actor, "Connection", queue);
                    foreach (bool full in new[] { false, true })
                    {
                        // Exercise both real TrySend rejection branches without
                        // starting a socket worker or allocating a 4 MiB fixture.
                        Set(queue,"deathDeadline",full ? 0L : 1L);
                        Set(queue,"outgoingBytes",full ? 4 * 1024 * 1024 : 0);
                        Bind();
                        Require(Click(CreativeUI.ItemSacrificeResult.CannotSacrifice, 0) &&
                            ReferenceEquals(ai.inventory[24],source) && source.stack == 20 &&
                            tracker.GetSacrificeCount(ItemID.StoneBlock) == cap - 7 &&
                            !(bool)Get(host,"HasItemGesture") && !(bool)Get(host,"ResearchSlotOccupied") &&
                            slots[0].IsAir && ((string)Get(host,"Feedback")).Contains("未发出"),
                            "refusal or a full local queue preserves the original source and retires only the preview");
                    }
                    ai.inventory[25] = new Item(ItemID.DirtBlock) { stack = 2 };
                    Require((bool)Call(host,"QuickTrashGesture",id,false,CompanionInventoryArea.Inventory,25) &&
                        ai.inventory[25].IsAir && ai.trashItem.stack == 2 && tracker.GetSacrificeCount(ItemID.DirtBlock) == 0 &&
                        ((string)Get(host,"Feedback")).Contains("研究请求未发出"),
                        "an unsent trash report leaves the actual discard intact and gives no research credit");
                }
                using (var relay = Connection((Action<byte[]>)Forward, (Action)(() => { })))
                {
                    Set(actor, "Connection", relay);
                    Bind();
                    Require(Click(CreativeUI.ItemSacrificeResult.SacrificedAndDone, 7) && reports == 1 &&
                        report[5] == ai.whoAmI && BitConverter.ToUInt16(report, 6) == ItemID.StoneBlock &&
                        BitConverter.ToUInt16(report, 8) == 7 && tracker.GetSacrificeCount(ItemID.StoneBlock) == cap &&
                        human.creativeTracker.ItemSacrifices.GetSacrificeCount(ItemID.StoneBlock) == humanStone &&
                        ai.inventory[24].stack == 13 && ((Item)Get(host,"CursorItem")).stack == 13 &&
                        (bool)Get(host,"ResearchSlotOccupied") && slots[0].IsAir &&
                        ((string)Get(Call(host,"PendingFishNotice"),"Message")).Contains("同队共享未确认"),
                        "a relay exception reaches neither the caller nor the human tracker and debits seven once");
                    Require(Click(CreativeUI.ItemSacrificeResult.CannotSacrifice, 0) && reports == 1 &&
                        ai.inventory[24].stack == 13 && tracker.GetSacrificeCount(ItemID.StoneBlock) == cap,
                        "a repeat confirmation cannot replay the uncertain share");
                    Call(host,"ValidateItemGesture");
                    Require((bool)Get(relay,"Finished") && !(bool)Get(host,"HasItemGesture") &&
                        !(bool)Get(host,"ResearchSlotOccupied") && ai.inventory[24].stack == 13,
                        "the disconnected relay retires only the held projection");
                }
                var first = Call(host,"PendingFishNotice");
                using (var relay = Connection((Action<byte[]>)Forward, (Action)(() => { })))
                {
                    Set(actor, "Connection", relay);
                    ai.inventory[25] = new Item(ItemID.Wood);
                    Require((bool)Call(host,"QuickTrashGesture",id,false,CompanionInventoryArea.Inventory,25) &&
                        reports == 2 && BitConverter.ToUInt16(report, 6) == ItemID.DirtBlock &&
                        tracker.GetSacrificeCount(ItemID.DirtBlock) == 2 && ai.inventory[25].IsAir &&
                        ai.trashItem.type == ItemID.Wood && !ReferenceEquals(first,Call(host,"PendingFishNotice")) &&
                        ((string)Get(Call(host,"PendingFishNotice"),"Message")).Contains("同队共享未确认"),
                        "displaced trash uses the same personal settlement after the relay attempt");
                }
                using (var queue = Connection("localhost", 0))
                {
                    Set(actor, "Connection", queue);
                    ai.inventory[26] = new Item(ItemID.DirtBlock) { stack = 3 };
                    Bind(26);
                    Require(Click(CreativeUI.ItemSacrificeResult.SacrificedButNotDone, 3) &&
                        ai.inventory[24].stack == 13 && ai.inventory[26].IsAir && tracker.GetSacrificeCount(ItemID.DirtBlock) == 5 && reports == 2 &&
                        !(bool)Get(host,"ResearchSlotOccupied") && !(bool)Get(host,"HasItemGesture") &&
                        primary.Packets.All(p => p[2] != MessageID.NetModules),
                        "the next legal confirmation consumes only its own new stock after reconnecting");
                }
                Console.WriteLine("PASS native research confirmation: refusal, full FIFO, uncertain relay, single debit, repeat click and displaced trash.");
            }
            finally
            {
                Main.netMode = mode;
                Netplay.Connection.State = state;
                Netplay.Connection.Socket = socket;
                NetMessage.buffer[256] = buffer;
                Set(actor, "Connection", previous);
                Call(host, "FlushItemSync", true);
            }
        }
    }
}
