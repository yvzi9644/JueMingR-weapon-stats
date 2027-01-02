using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Items;
using JueMingR.Features.Fishing;
using JueMingR.Platform.Items;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // GetItem, Add, locks and serialization stay native. Client cases inject
    // source replies; isolated server cases consume real 5/85 and produce 5/32.
    // Both realms run in this process, without a live friend/Steam connection.
    internal static partial class NativeInventoryStackingChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<byte[]> packets = new List<byte[]>();
        private static readonly List<byte[]> serverPackets = new List<byte[]>();
        private static Action beforeProduct;
        private static void BeforeProduct() { Action action = beforeProduct; beforeProduct = null; action?.Invoke(); }
        private static bool SkipAchievement() { return false; }
        internal static void Run(object context)
        {
            var audit = new Harmony("JueMingR.Tests.InventoryStacking");
            MethodInfo send = typeof(NetMessage).GetMethod("SendData", Flags);
            audit.Patch(send, postfix: new HarmonyMethod(typeof(NativeInventoryStackingChecks), nameof(Capture)));
            // Match the existing native fishing/AFK fixture: the headless
            // process owns no Steam achievement manager. Item use stays native.
            foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning", "HandleOnEquip" })
                audit.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                    prefix: new HarmonyMethod(typeof(NativeInventoryStackingChecks), nameof(SkipAchievement)));
            var connection = Netplay.Connection; var buffer = NetMessage.buffer[256]; var sections = Main.sectionManager;
            var logger = Player.GetItemLogger;
            var chests = Main.chest;
            object tools = Get(context, "Tools"), input = Get(context, "Input"), items = Get(tools, "Items"), world = Get(items, "World"), storage = Get(items, "Storage");
            var feature = (ItemAutomationFeature)Get(items, "Feature");
            ItemAutomationSettings settings = null;
            var ownership = (ItemOperationOwnership)Get(items, "Ownership");
            try
            {
                NativeFishingChecks.InitializeNativeEnvironment();
                Terraria.UI.ItemSorting.SetupWhiteLists();
                NativeQuickItemChecks.Until(() => { Call(items, "PollPreferences"); return (bool)Get(Get(items, "Preferences"), "IsLoaded"); });
                settings = ((JueMingR.Platform.Settings.PreferenceSnapshot<ItemAutomationSettings>)Get(items, "Preferences")).Value;
                NativeChestFavoriteChecks.Run(context);
                FavoriteTransfers(context,storage);
                InterruptedDiscard(context, tools, input, items, world, ownership);
                InterruptedSale(context, tools, input, items, world, ownership);
                RetryTransfers(context,tools,input,items,world);
                CheckInterruptedRoutes(context,tools,input,items,world,ownership);
                Main.chest = new Chest[8000];
                Mining(context, tools, input, items, world, storage, feature, ownership);
                // Receipt cases have a nearby unopened container. Zero
                // capacity remains the server's decision, not the client's.
                Main.chest[7999] = Chest.CreateOutOfArray(7999, 44, 40, 40);
                var gapFailures = new List<Exception>();
                foreach (string gap in new[] { "growth", "first", "late" })
                {
                    try { ReplyGap(context, tools, input, items, world, storage, feature, ownership, gap); }
                    catch (JueMingR.Testing.BusinessAssertionException error)
                    { Console.WriteLine("FAIL native receive/pickup/update " + gap + ": " + error.Message); gapFailures.Add(error); }
                }
                if (gapFailures.Count != 0) throw new AggregateException("native reply-gap reception", gapFailures);
                var stacking = ItemAutomationSettings.Default.WithEnabled(ItemActionKind.Stack, true);
                foreach (string scenario in new[] { "zero", "bank-no-world", "partial", "all", "many", "limit", "favorite", "replace", "manual", "foreign", "lease", "selected", "selected-disable", "selected-toggle", "selected-rule", "selected-partial-disable", "selected-feedback", "save-lock", "disabled", "unknown", "late", "ammo", "server-zero", "server-partial", "server-bank", "server-all", "death", "bag", "full", "void" })
                {
                    Main.netMode = 0; Call(context, "UpdateRuntime");
                    var p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.CopperPickaxe, 0, 0);
                    Netplay.Connection = new RemoteServer { PendingTermination = true }; NetMessage.buffer[256] = new MessageBuffer();
                    Main.sectionManager = new WorldSections(1, 1); Main.sectionManager.SetAllSectionsLoaded(); Main.netMode = 1; Call(context, "UpdateRuntime");
                    Configure(items, stacking);
                    bool selected = scenario.StartsWith("selected", StringComparison.Ordinal);
                    bool partialCancellation = scenario == "selected-partial-disable";
                    bool cancelled = scenario == "disabled" || scenario == "selected-disable" || scenario == "selected-toggle" || scenario == "selected-rule" || partialCancellation;
                    p.IsVoidVaultEnabled = false; foreach (Item item in p.bank4.item) item.TurnToAir();
                    int type = scenario == "server-bank" ? ItemID.Wood : scenario == "ammo" ? ItemID.WoodenArrow : scenario == "bag" ? ItemID.Worm : ItemID.DirtBlock;
                    int source = scenario == "server-bank" ? 10 : scenario == "ammo" ? 54 : selected ? 3 : 12;
                    p.inventory[source].SetDefaults(type); p.inventory[source].stack = scenario == "server-bank" ? 7 : scenario == "limit" ? p.inventory[source].maxStack - 1 : 100;
                    int original = p.inventory[source].stack;
                    int banked = scenario == "partial" || scenario == "bank-no-world" ? 5 : 0;
                    if (banked != 0)
                    {
                        p.inventory[14].SetDefaults(type); p.inventory[14].stack = 20; original += 20;
                        p.inventory[15].SetDefaults(type); p.inventory[15].stack = banked;
                        p.bank.item[0].SetDefaults(type); p.bank.item[0].stack = 1;
                        for (int x = 0; x < 2; x++)
                        {
                            var tile = Main.tile[36+x,40]; tile.active(true); tile.type = TileID.PiggyBank;
                            tile.frameX = (short)(x*18); tile.frameY = 0;
                        }
                    }
                    Call(world, "InvalidateObservation");
                    object[] observation = { null };
                    Require((bool)Call(world, "TryObserveAcquisition", observation), "native source observation is available");
                    var inventory = (ItemInventoryObservation)observation[0];
                    var sources = inventory.Slots.Where(s => s.Slot == source || banked != 0 && (s.Slot == 14 || s.Slot == 15)).ToArray();
                    packets.Clear();
                    if (scenario == "bank-no-world") Main.chest[7999] = null;
                    var result = (ItemOperationResult)Call(storage, "Execute", new StoreItemsRequest(inventory.Session, sources, true, banked == 0 ? 0UL : 1UL << 15));
                    if (scenario == "bank-no-world")
                    {
                        Require(result.State == ItemOperationState.PartiallyCompleted && result.ConfirmedQuantity == banked &&
                            p.inventory[15].IsAir && p.bank.item[0].stack == 1 + banked && p.inventory[source].stack + p.inventory[14].stack == original &&
                            !ownership.StoreBlocked && !p.inventoryChestStack.Any(b => b) && !(bool)Get(world, "AutomaticOperation") && packets.Count == 0,
                            "known no world chest preserves bank movement, releases every slot and skips network work");
                        Main.chest[7999] = Chest.CreateOutOfArray(7999, 44, 40, 40);
                        Console.WriteLine("PASS I1/I2 native client stacking " + scenario);
                        continue;
                    }
                    if (banked != 0)
                        Require(p.inventory[15].IsAir && p.bank.item[0].stack == 1 + banked && !p.inventoryChestStack[15] &&
                            !ownership.IsProtected(15) && ownership.IsProtected(14) && ownership.IsProtected(source),
                            "personal bank completes and immediately releases its slot while both world sources remain protected");
                    Require(result.State == ItemOperationState.Executing && p.inventoryChestStack[source], "real client request locks original source");
                    byte[][] requestFrames = packets.ToArray();
                    if(scenario=="server-bank")
                    {
                        // Keep the real client lease and vanilla lock through
                        // the manual action. The existing Serve/5 assertions
                        // below still require exactly one original settlement.
                        var bank=(Item[])p.bank.item.Clone();
                        int previousChest=p.chest;
                        try
                        {
                            for(int i=0;i<bank.Length;i++)p.bank.item[i]=new Item();
                            p.chest=-2;
                            p.inventory[11]=new Item(ItemID.StoneBlock){stack=12};
                            p.bank.item[0]=new Item(ItemID.StoneBlock){stack=30};
                            Terraria.UI.ChestUI.QuickStack(false);
                            Require(p.inventory[11].IsAir && p.bank.item[0].stack==42 &&
                                p.inventory[source].stack==original && p.inventoryChestStack[source] && ownership.IsProtected(source),
                                "current piggy bank can stack independent stone before the real 5 arrives");
                            p.bank.item[1]=new Item(type);
                            Terraria.UI.ChestUI.QuickStack(false);
                            Require(p.inventory[source].stack==original && p.inventoryChestStack[source] &&
                                p.bank.item[1].stack==1,"overlapping personal deposit deferred");
                        }
                        finally{p.chest=previousChest;Array.Copy(bank,p.bank.item,bank.Length);}
                    }
                    // A preserved sentinel proves the observer does not clear or
                    // reconfigure vanilla's shared animation logger.
                    Player.GetItemLogger = new Terraria.DataStructures.PlayerGetItemLogger(); Player.GetItemLogger.Start();
                    Player.GetItemLogger.Add(p.bank4.item, 0, 32, 7);
                    if (scenario == "full" || scenario == "void")
                    {
                        foreach (int slot in Enumerable.Range(0, 58).Where(i => i != source && (i < 50 || i >= 54)))
                        { p.inventory[slot].SetDefaults(ItemID.StoneBlock); p.inventory[slot].stack = p.inventory[slot].maxStack; }
                        p.IsVoidVaultEnabled = scenario == "void";
                        var drop = new WorldItem(new Item(type) { stack = 1 }) { whoAmI = 399 };
                        Main.item[drop.whoAmI] = drop;
                        typeof(Player).GetMethod("PickupItem", Flags).Invoke(p, new object[] { drop });
                        int bank = p.bank4.item.Where(i => i.type == type).Sum(i => i.stack);
                        Require((scenario == "void" ? drop.IsAir && bank == 1 : !drop.IsAir && drop.stack == 1 && bank == 0) &&
                            GetOptional(Get(storage, "pending"), "Fragments") == null, "real full-main receipt remains world/void only and creates no main fragment");
                        var receiveOverflow = new MessageBuffer { whoAmI = 256 };
                        NativeChestLocatorChecks.Receive(receiveOverflow, 5, w => { w.Write((byte)p.whoAmI); w.Write((short)(PlayerItemSlotID.Inventory0 + source)); w.Write((short)original); w.Write((byte)0); w.Write((short)type); w.Write((byte)0); });
                        Call(storage, "Update");
                        Require(!ownership.StoreBlocked && p.inventory[source].stack == original && bank + (drop.IsAir ? 0 : drop.stack) == 1,
                            "known result cannot pull a void receipt or world remainder into the original source");
                        Player.GetItemLogger.Stop(); Player.GetItemLogger = logger;
                        Console.WriteLine("PASS I1/I2 native client stacking " + scenario); continue;
                    }
                    int gained = scenario == "many" || scenario == "limit" ? 3 : 1;
                    if (scenario == "bag")
                    {
                        p.inventory[10].SetDefaults(ItemID.CanOfWorms); p.inventory[10].stack = 1;
                        typeof(Terraria.UI.ItemSlot).GetMethod("TryOpenContainer", Flags).Invoke(null, new object[] { p.inventory, 0, 10, p });
                        gained = p.inventory.Where(i => i.type == type).Sum(i => i.stack) - original;
                        Require(gained >= 5 && gained <= 8 && p.inventory[10].IsAir, "real can of worms consumes one bag and grants its native product amount");
                    }
                    else for (int i = 0; i < gained; i++) Pickup(p, type, 1);
                    int fragment = Enumerable.Range(0, 58).First(i => i != source && i != 14 && p.inventory[i].type == type);
                    Item newItem = p.inventory[fragment];
                    var initialOpportunities = (IDictionary)Get(feature, "acquisitions");
                    object initialOpportunity = initialOpportunities[new ItemIdentity(type, 0)];
                    ulong started = initialOpportunity == null ? 0 : (ulong)Get(initialOpportunity, "Started");
                    Require(newItem.stack == gained && p.inventory[source].stack == original - (scenario == "partial" ? 20 : 0), "real GetItem picks a separate stack without touching locked sources");
                    if (scenario != "bag") Require(Player.GetItemLogger.Entries[0].Stack == 7 && ReferenceEquals(Player.GetItemLogger.Entries[0].TargetArray, p.bank4.item), "native logger entries survive the observer");
                    if (scenario == "favorite") newItem.favorited = true;
                    if (scenario == "replace") p.inventory[fragment] = newItem.Clone();
                    if (scenario == "manual")
                    {
                        var hand = Main.mouseItem;
                        bool left = Main.mouseLeft, release = Main.mouseLeftRelease;
                        try
                        {
                            Main.mouseItem = new Item(); Main.mouseLeft = Main.mouseLeftRelease = true;
                            Terraria.UI.ItemSlot.LeftClick(p.inventory, Terraria.UI.ItemSlot.Context.InventoryItem, fragment);
                            Require(p.inventory[fragment].IsAir && Main.mouseItem.type == type, "native manual pickup owns the fragment");
                            // A subsequent identical-looking slot cannot inherit the old receipt.
                            p.inventory[fragment] = Main.mouseItem.Clone();
                        }
                        finally { Main.mouseItem = hand; Main.mouseLeft = left; Main.mouseLeftRelease = release; }
                    }
                    if (scenario == "foreign") { var returned = new Item(type) { stack = 2 }; p.GetItem(returned, new GetItemSettings(NoText: true, NoSound: true)); }
                    if (scenario == "lease") Require(ownership.TryBeginUse(inventory.Session, fragment, 919), "foreign use takes the actual fragment slot");
                    if (scenario == "disabled") Configure(items, ItemAutomationSettings.Default);
                    if (scenario == "death") { p.dead = true; Call(items, "DiscardUnsubmittedAcquisitions"); p.dead = false; }
                    if (scenario == "late") { Set(storage, "Tick", (ulong)Get(Get(storage, "pending"), "Started") + 600); Call(storage, "Update"); Require(ownership.StoreResult.State == ItemOperationState.TimedOut && newItem.stack == gained, "unknown deadline does not consolidate"); }
                    var receive = new MessageBuffer { whoAmI = 256 };
                    void Reply(int slot, int id, int quantity)
                    {
                        NativeChestLocatorChecks.Receive(receive, 5, w => { w.Write((byte)p.whoAmI); w.Write((short)(PlayerItemSlotID.Inventory0 + slot)); w.Write((short)quantity); w.Write((byte)0); w.Write((short)id); w.Write((byte)0); });
                        Call(storage, "Update");
                    }
                    packets.Clear();
                    int remaining = scenario == "server-bank" ? 2 : scenario == "all" || scenario == "server-all" ? 0 : scenario == "partial" || scenario == "server-partial" || partialCancellation ? 60 : original;
                    if (partialCancellation || scenario.StartsWith("server-", StringComparison.Ordinal))
                    {
                        if (selected) Select(p, source);
                        int moved = original - remaining;
                        var authority = Serve(p, requestFrames, type, moved);
                        Require(authority.Item1 == moved && authority.Item2 == remaining, "real server capacity handling computes exact moved and remaining quantities");
                        foreach (byte[] frame in authority.Item3.Where(b => b[2] == 5))
                        { ReceiveFrame(receive, frame); Call(storage, "Update"); }
                    }
                    else if (scenario == "partial")
                    {
                        Reply(source, type, remaining);
                        Require(p.inventory[fragment].stack == gained && ownership.StoreBlocked && !ownership.IsProtected(source) &&
                            ownership.IsProtected(14) && p.HasLockedInventory(), "only the outstanding source keeps a real slot and native lock");
                        Item returned = p.inventory[source];
                        Reply(source, type, original);
                        Require(ReferenceEquals(returned, p.inventory[source]) && returned.stack == remaining && ownership.IsProtected(14),
                            "a repeated net5 cannot overwrite an already released slot under another source's global native lock");
                        Reply(14, 0, 0);
                    }
                    else
                    {
                        if (selected) Select(p, source);
                        if (scenario == "save-lock")
                        {
                            object saveLock = typeof(Player).GetField("IOLock", Flags).GetValue(null);
                            using (var locked = new ManualResetEventSlim())
                            using (var releaseSave = new ManualResetEventSlim())
                            {
                                string path = Path.Combine(Terraria.Program.SavePath, "stacking-save-lock.plr");
                                var file = new PlayerFileData(path, false) { Metadata = FileMetadata.FromCurrentSettings(FileType.Player), Player = p };
                                MethodInfo saveInventory = typeof(Player).GetMethod("InternalSavePlayerFile", Flags);
                                Exception saveFailure = null;
                                var worker = new Thread(() =>
                                {
                                    try
                                    {
                                        lock (saveLock)
                                        {
                                            locked.Set();
                                            if (!releaseSave.Wait(5000)) throw new TimeoutException("holding original save lock");
                                            saveInventory.Invoke(null, new object[] { file });
                                        }
                                    }
                                    catch (Exception error) { saveFailure = error; }
                                }) { IsBackground = true };
                                worker.Start();
                                try
                                {
                                    Require(locked.Wait(5000), "simulated save takes the native player lock");
                                    Reply(source, type, remaining);
                                    Require(!ownership.StoreBlocked && p.inventory[source].stack == remaining && p.inventory[fragment].stack == gained,
                                        "busy native save observes the entire untouched pair, not a partially moved stack");
                                }
                                finally { releaseSave.Set(); worker.Join(); }
                                if (saveFailure != null) throw new InvalidOperationException("original player inventory save", saveFailure);
                                var before = Player.LoadPlayer(path, false)?.Player;
                                Require(before?.inventory[source].stack == remaining && before.inventory[fragment].stack == gained,
                                    "original isolated save and readback observe both pre-move stacks");
                            }
                        }
                        else Reply(source, scenario == "unknown" ? ItemID.Wood : remaining == 0 ? 0 : type, remaining);
                    }
                    if (selected || scenario == "lease" || scenario == "save-lock")
                    {
                        Require(!ownership.StoreBlocked && p.inventory[source].stack == remaining && p.inventory[fragment].stack == gained,
                            "authority settles while a temporary guard preserves both stacks");
                        if (selected)
                        {
                            Require(ownership.StoreResult.State == (partialCancellation ? ItemOperationState.PartiallyCompleted : ItemOperationState.NotApplicable) &&
                                ownership.StoreResult.ConfirmedQuantity == original - remaining &&
                                ((ICollection)Get(storage, "deferredConsolidations")).Count == 1 && !packets.Any(b => b[2] == 5),
                                "normal authority reply queues exactly one local plan with no client slot writes");
                            if (scenario == "selected-disable" || partialCancellation) Configure(items, ItemAutomationSettings.Default);
                            if (scenario == "selected-toggle")
                            {
                                // Both commands are accepted before the next Poll/Update.
                                Require((bool)Call(items, "Change", ItemAutomationSettings.Default) && (bool)Call(items, "Change", stacking),
                                    "both off/on commands are accepted before the next update");
                                Call(items, "PollPreferences");
                            }
                            if (scenario == "selected-rule") Configure(items, stacking.WithTypes(ItemListKind.Discard, new[] { type }));
                            if (scenario == "selected-feedback") Configure(items, stacking.WithDiscardFeedbackEnabled(!stacking.DiscardFeedbackEnabled));
                            Select(p, 0);
                        }
                        if (scenario == "lease") ownership.EndUse(inventory.Session, 919);
                        Set(storage, "Tick", (ulong)Get(storage, "Tick") + 6);
                        Call(storage, "Update"); // No new pickup or reply wakes the deferred pair.
                    }
                    if (cancelled)
                        Require(((ICollection)Get(storage, "deferredConsolidations")).Count == 0 && !packets.Any(b => b[2] == 5) &&
                            ownership.StoreResult.State == (partialCancellation ? ItemOperationState.PartiallyCompleted : ItemOperationState.NotApplicable) &&
                            ownership.StoreResult.ConfirmedQuantity == original - remaining &&
                            ((IDictionary)Get(feature, "acquisitions")).Count == 0, "changed policy retires only local work, with no slot updates or revived opportunities");
                    bool skipped = cancelled || new[] { "favorite", "replace", "manual", "foreign", "unknown", "death" }.Contains(scenario);
                    if (scenario == "unknown") Require(ownership.StoreResult.State == ItemOperationState.Unconfirmed && !ownership.StoreBlocked &&
                        !ownership.SaleBlocked && GetOptional(storage, "pending") == null && p.inventory[fragment].stack == gained &&
                        !p.HasLockedInventory(), "applied wrong identity cannot confirm a transfer or strand a completed native slot");
                    else
                    {
                        Require(!ownership.StoreBlocked && ownership.StoreResult.ConfirmedQuantity == banked + original - remaining, "sealed server transfer result excludes later acquisitions");
                        if (scenario == "all" || scenario == "server-all") Require(p.inventory[source].IsAir && p.inventory[fragment].stack == gained, "all stored old items leave the original slot empty");
                        else if (skipped) Require(p.inventory[source].stack == remaining && !p.inventory[fragment].IsAir, "taken over or protected fragment remains where its owner left it");
                        else
                        {
                            int target = Math.Min(p.inventory[source].maxStack, remaining + gained);
                            Require(p.inventory[source].stack == target && p.inventory[fragment].stack == remaining + gained - target, "known result consolidates only bounded compatible quantity");
                            Slot(p, source); Slot(p, fragment);
                            if (scenario == "save-lock")
                            {
                                string path = Path.Combine(Terraria.Program.SavePath, "stacking-save-lock.plr");
                                var file = new PlayerFileData(path, false) { Metadata = FileMetadata.FromCurrentSettings(FileType.Player), Player = p };
                                lock (typeof(Player).GetField("IOLock", Flags).GetValue(null))
                                    typeof(Player).GetMethod("InternalSavePlayerFile", Flags).Invoke(null, new object[] { file });
                                var after = Player.LoadPlayer(path, false)?.Player;
                                Require(after?.inventory[source].stack == target && after.inventory[fragment].IsAir,
                                    "original isolated save and readback persist the entire moved pair");
                            }
                            var opportunities = (IDictionary)Get(feature, "acquisitions");
                            if (scenario == "late") Require(opportunities.Count == 0, "age expiry is never resurrected by consolidation");
                            else
                            {
                                object entry = opportunities[new ItemIdentity(type, 0)];
                                object[] mapped = { null }; Require((bool)Call(world, "TryObserveAcquisition", mapped), "mapped post-transfer inventory available");
                                ItemSlotObservation current = ((ItemInventoryObservation)mapped[0]).Slots.First(s => s.Slot == source);
                                Require(entry != null && (bool)Call(entry, "Contains", current), "real acquisition remains eligible at its exact surviving destination");
                                Require((ulong)Get(entry, "Started") == started, "consolidation preserves the first acquisition age");
                            }
                        }
                        int total = p.inventory.Where(x => x.type == type).Sum(x => x.stack);
                        Require(total + ownership.StoreResult.ConfirmedQuantity == banked + original + gained + (scenario == "foreign" ? 2 : 0), "client inventory and sealed server movement conserve all accepted quantities");
                        int beforePackets = packets.Count; Call(storage, "Update");
                        Require(packets.Count == beforePackets, "completed batch cannot consolidate or explicitly sync twice");
                    }
                    Player.GetItemLogger.Stop(); Player.GetItemLogger = logger;
                    if (scenario == "selected-disable")
                    {
                        Configure(items, stacking);
                        Set(storage, "Tick", (ulong)Get(storage, "Tick") + 120);
                        packets.Clear(); Call(storage, "Update");
                        feature.Update((ulong)Get(storage, "Tick"));
                        Require(!ownership.StoreBlocked && packets.Count == 0 && p.inventory[source].stack == original && p.inventory[fragment].stack == gained,
                            "re-enabling alone does not revive old storage or consolidation after the capacity wait");
                        Pickup(p, type, 1);
                        feature.Update((ulong)Get(storage, "Tick"));
                        Require(ownership.StoreBlocked && GetOptional(storage, "pending") != null && packets.Any(b => b[2] == 85) &&
                            p.inventory.Where(i => i.type == type).Sum(i => i.stack) == original + gained + 1,
                            "a new native pickup can create a new Store batch under the re-enabled policy");
                        // Reset reuses this player. Complete the fresh batch via
                        // actual source replies rather than leave its native lock.
                        foreach (byte[] frame in Serve(p, packets.ToArray(), type, 0).Item3.Where(b => b[2] == 5))
                            ReceiveFrame(receive, frame);
                        Call(storage, "Update");
                        Require(!ownership.StoreBlocked && !p.inventoryChestStack.Any(locked => locked), "new batch settles before the next fixture reuses this player");
                    }
                    Console.WriteLine("PASS I1/I2 native client stacking " + scenario);
                }
                Fishing(context, items, storage, world, feature);
                AfkAcrossStorage(context, items, storage, world, feature);
                // With no pending Store or deferred pair, Add retains nothing.
                Configure(items, ItemAutomationSettings.Default);
                Main.netMode = 0; Call(context, "UpdateRuntime");
                object hooks = items.GetType().Assembly.GetType("JueMingR.TerrariaHost.Items.ItemSourceHooks");
                for (int i = 0; i < 120; i++) Player.GetItemLogger.Add(Main.LocalPlayer.inventory, 12, 0, 1);
                Require(((Type)hooks).GetField("reception", Flags).GetValue(null) == null && GetOptional(storage, "pending") == null, "idle/disabled Add retains no reception or batch");
            }
            finally
            {
                Player.GetItemLogger = logger; if (settings != null) Configure(items, settings); Main.netMode = 0; Netplay.Connection = connection; NetMessage.buffer[256] = buffer; Main.sectionManager = sections;
                Main.chest = chests;
                foreach (MethodBase method in audit.GetPatchedMethods().ToArray()) audit.Unpatch(method, HarmonyPatchType.All, audit.Id);
                Call(context, "UpdateRuntime"); packets.Clear();
            }
        }
        private static bool interruptedSale;
        private static void ThrowAfterCredit()
        {
            if (Main.cursorOverride != 10) return;
            interruptedSale = true;
            throw new InvalidOperationException("injected after native credit, before source removal");
        }
        private static void InterruptedSale(object context, object tools, object input, object items, object world, ItemOperationOwnership ownership)
        {
            var p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.CopperPickaxe, 0, 0);
            var port = (IItemOperationPort)Get(items, "Operations");
            ItemOperationResult Sell(int slot)
            {
                ItemInventoryObservation inventory;
                Require(((IItemObservationSource)world).TryObserve(out inventory), "sale observes native source");
                return port.Execute(new SellItemRequest(inventory.Session, inventory.ShopIdentity, inventory.Slots[slot]));
            }
            var patch = new Harmony("JueMingR.Tests.InventorySaleFault");
            var transfer = AccessTools.Method(typeof(Terraria.UI.ItemSlot), "AnnounceTransfer");
            var originalWorld = Main.ActiveWorldFileData;
            var observations = (IItemObservationSource)world;
            var selling = ItemAutomationSettings.Default.WithTypes(ItemListKind.Sell, new[] { (int)ItemID.IronBar }).WithEnabled(ItemActionKind.Sell, true);
            NativeProcessingFlowChecks.InitializeShop(); p.SetTalkNPC(0); Main.playerInventory = true; Main.SetNPCShopIndex(1);
            try
            {
                p.inventory[12].SetDefaults(ItemID.IronBar); p.inventory[12].stack = 3;
                Item source = p.inventory[12]; interruptedSale = false;
                long before = NativeReforgeChecks.Total(p);
                patch.Patch(transfer, prefix: new HarmonyMethod(typeof(NativeInventoryStackingChecks), nameof(ThrowAfterCredit)));
                try
                {
                    Require(Sell(12).State == ItemOperationState.Unconfirmed && interruptedSale && ReferenceEquals(source, p.inventory[12]) &&
                        source.stack == 3 && NativeReforgeChecks.Total(p) > before && !ownership.SaleBlocked,
                        "native credit survives a real mid-sale interruption without retaining the 58-slot execution range");
                }
                finally { patch.Unpatch(transfer, HarmonyPatchType.All, patch.Id); }
                NativeFaultReportChecks.Drain(Get(items,"BusinessReport"));
                string reports=Path.Combine((string)Get(context,"gameDirectory"),"JueMingRData","diagnostics","faults");
                Require(Directory.GetFiles(reports).Select(File.ReadAllText).Any(text=>text.Contains("owner=items") &&
                    text.Contains("phase=sell") && text.Contains("outcome=unconfirmed")),"native sale interruption records real disposition");
                long credited = NativeReforgeChecks.Total(p);
                Require(Sell(12).State == ItemOperationState.Rejected && NativeReforgeChecks.Total(p) == credited, "no second credit");
                Configure(items, selling);
                long generation = observations.SessionGeneration;
                Main.ActiveWorldFileData = null; Call(context, "UpdateRuntime");
                Main.ActiveWorldFileData = originalWorld; Call(context, "UpdateRuntime");
                Require(observations.SessionGeneration > generation && ReferenceEquals(source, p.inventory[12]) && source.stack == 3 &&
                    Sell(12).State == ItemOperationState.Rejected && NativeReforgeChecks.Total(p) == credited,
                    "a real session rescan after a missing world cannot sell the credited stack twice");
                generation = observations.SessionGeneration;
                p.inventory[13] = source; p.inventory[12] = source.Clone();
                p.active = false; Call(context, "UpdateRuntime");
                p.active = true; Call(context, "UpdateRuntime");
                Require(observations.SessionGeneration > generation && p.inventory[12].IsAir && NativeReforgeChecks.Total(p) > credited &&
                    ReferenceEquals(source, p.inventory[13]) && source.stack == 3 && Sell(13).State == ItemOperationState.Rejected,
                    "resuming a body sells a fresh equivalent stack but preserves the moved source across generations");
                Configure(items, ItemAutomationSettings.Default);
                p.inventory[12] = source; p.inventory[13] = new Item();
                for (int i = 0; i < 54; i++) if (i != 12) p.inventory[i].SetDefaults(ItemID.StoneBlock);
                Require(!p.SellItem(new Item(ItemID.IronBar)) && !ReferenceEquals(source, p.inventory[12]) && Sell(12).State == ItemOperationState.Rejected,
                    "manual full-pack sale executes the real rollback and the restored interrupted source cannot replay");
                p.inventory[53].TurnToAir(); p.inventory[52].TurnToAir(); p.inventory[51].TurnToAir();
                Require(p.SellItem(new Item(ItemID.IronBar)), "manual sale is not blocked by the interrupted source");
                p.inventory[13] = p.inventory[12]; p.inventory[12] = source.Clone();
                Require(Sell(12).State == ItemOperationState.Completed && p.inventory[12].IsAir && p.inventory[13].stack == 3 &&
                    Sell(13).State == ItemOperationState.Rejected, "independent clone may sell while the moved original remains ineligible");
                Main.SetNPCShopIndex(0); p.SetTalkNPC(-1);
                for(int i=10;i<50;i++) if(i!=13)p.inventory[i].TurnToAir();
                Item receiver=p.inventory[10]=new Item(ItemID.IronBar);
                Terraria.UI.ItemSorting.SortInventory();
                int merged=Array.IndexOf(p.inventory,receiver);
                Require(merged>=10 && merged<50 && receiver.stack==4,"real sort moves the old three into the independent lower stack");
                p.SetTalkNPC(0); Main.SetNPCShopIndex(1);
                long afterSort=NativeReforgeChecks.Total(p);
                Require(Sell(merged).State==ItemOperationState.Rejected && NativeReforgeChecks.Total(p)==afterSort,
                    "merged old quantity cannot receive another payment");
                // The middle stack supplies one and receives one. Its net
                // count is unchanged, but the first receiver now also holds
                // disputed units. An unrelated full stack merely moves.
                Main.SetNPCShopIndex(0);p.SetTalkNPC(-1);
                p.inventory[merged]=new Item();
                Item first=p.inventory[10]=new Item(ItemID.IronBar){stack=receiver.maxStack-1};
                p.inventory[13]=receiver;
                p.inventory[14]=new Item(ItemID.IronBar);
                Item unrelated=p.inventory[15]=new Item(ItemID.IronBar){stack=receiver.maxStack};
                Terraria.UI.ItemSorting.SortInventory();
                int firstIndex=Array.IndexOf(p.inventory,first);
                int middleIndex=Array.IndexOf(p.inventory,receiver);
                p.SetTalkNPC(0);Main.SetNPCShopIndex(1);
                Require(firstIndex>=10 && middleIndex>=10 && receiver.stack==4 && first.stack==first.maxStack &&
                    Sell(firstIndex).State==ItemOperationState.Rejected && Sell(middleIndex).State==ItemOperationState.Rejected &&
                    !(bool)Call(Get(Get(items,"World"),"Interrupted"),"Contains",unrelated),
                    "equal-count intermediate propagates only to the actual receiving object");
                p.inventory[13]=receiver;if(middleIndex!=13)p.inventory[middleIndex]=new Item();
                Main.ActiveWorldFileData = new WorldFileData(Path.Combine(Terraria.Program.SavePath, "sale-new-world.wld"), false) { UniqueId = Guid.NewGuid() };
                Call(context, "UpdateRuntime");
                Require(Sell(13).State == ItemOperationState.Completed && p.inventory[13].IsAir, "confirmed different world retires the old retry restriction");
                Console.WriteLine("PASS native credited sale interruption, temporary identity gaps, full rollback clones, manual sale, replacement and world change.");
            }
            finally
            {
                Main.SetNPCShopIndex(0); Main.playerInventory = false; p.SetTalkNPC(-1);
                p.active = true; Main.ActiveWorldFileData = originalWorld; Configure(items, ItemAutomationSettings.Default); Call(context, "UpdateRuntime");
            }
        }
        private static bool interruptedTrash;
        private static void ThrowDuringTransfer()
        {
            if (Main.cursorOverride != 6) return;
            interruptedTrash = true;
            throw new InvalidOperationException("injected after native trash clone, before source removal");
        }
        private static void InterruptedDiscard(object context, object tools, object input, object items, object world, ItemOperationOwnership ownership)
        {
            Main.netMode = 0; Call(context, "UpdateRuntime");
            var p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.CopperPickaxe, 0, 0);
            var port = (IItemOperationPort)Get(items, "Operations");
            var observations = (IItemObservationSource)world;
            ItemOperationResult Discard(int slot)
            {
                ItemInventoryObservation inventory;
                Require(observations.TryObserve(out inventory), "discard observes native source");
                return port.Execute(new DiscardItemRequest(inventory.Session, inventory.Slots[slot]));
            }
            var patch = new Harmony("JueMingR.Tests.InventoryDiscardFault");
            var transfer = AccessTools.Method(typeof(Terraria.UI.ItemSlot), "AnnounceTransfer");
            p.inventory[12].SetDefaults(ItemID.DirtBlock); p.inventory[12].stack = 7;
            Item source = p.inventory[12]; interruptedTrash = false;
            patch.Patch(transfer, prefix: new HarmonyMethod(typeof(NativeInventoryStackingChecks), nameof(ThrowDuringTransfer)));
            try
            {
                Require(Discard(12).State == ItemOperationState.Unconfirmed && interruptedTrash && ReferenceEquals(source, p.inventory[12]) &&
                    source.stack == 7 && p.trashItem.type == source.type && !ownership.SaleBlocked && !ownership.DiscardBlocked,
                    "interrupted native trash keeps actual side effects, releases sale and trash ownership");
            }
            finally { patch.Unpatch(transfer, HarmonyPatchType.All, patch.Id); }
            Item trash = p.trashItem;
            Terraria.UI.ItemSorting.SortInventory();
            int moved = Array.IndexOf(p.inventory, source);
            Require(moved >= 0 && moved != 12 && Discard(moved).State == ItemOperationState.Rejected &&
                ReferenceEquals(trash, p.trashItem) && source.stack == 7, "manual sorting is available and moved stack cannot be discarded twice");
            p.inventory[12] = source.Clone();
            Require(Discard(12).State == ItemOperationState.Completed && p.inventory[12].IsAir && source.stack == 7,
                "fresh equivalent stack in the old slot can be discarded independently");
            Console.WriteLine("PASS native discard fault, manual sorting, no retry, independent equivalent replacement.");
        }
        private static void Configure(object items, ItemAutomationSettings settings)
        {
            Call(items, "Change", settings);
            Call(items, "PollPreferences");
        }
        private static void Select(Player player, int slot)
        {
            player.selectedItemState.Select(slot);
            player.selectedItemState.Update();
            Require(player.selectedItem == slot, "native selection commits the expected hotbar slot");
        }
        private static void Pickup(Player player, int type, int quantity)
        {
            var item = new Item(); item.SetDefaults(type); item.stack = quantity;
            var drop = new WorldItem(item) { whoAmI = 399 };
            Main.item[drop.whoAmI] = drop;
            typeof(Player).GetMethod("PickupItem", Flags).Invoke(player, new object[] { drop });
            Require(drop.IsAir, "real PickupItem consumes the accepted world source");
        }
        private static void ReplyGap(object context, object tools, object input, object items, object world, object storage,
            ItemAutomationFeature feature, ItemOperationOwnership ownership, string scenario)
        {
            Main.netMode = 0; Call(context, "UpdateRuntime");
            Player p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.CopperPickaxe, 0, 0);
            Netplay.Connection = new RemoteServer { PendingTermination = true }; NetMessage.buffer[256] = new MessageBuffer();
            Main.sectionManager = new WorldSections(1, 1); Main.sectionManager.SetAllSectionsLoaded(); Main.netMode = 1; Call(context, "UpdateRuntime");
            Configure(items, ItemAutomationSettings.Default.WithEnabled(ItemActionKind.Stack, true));
            p.inventory[12].SetDefaults(ItemID.DirtBlock); p.inventory[12].stack = 100; Call(world, "InvalidateObservation");
            object[] observed = { null }; Require((bool)Call(world, "TryObserveAcquisition", observed), "gap source observation");
            var inventory = (ItemInventoryObservation)observed[0];
            var request = new StoreItemsRequest(inventory.Session, inventory.Slots.Where(s => s.Slot == 12).ToArray());
            Require(((ItemOperationResult)Call(storage, "Execute", request)).State == ItemOperationState.Executing, "gap starts actual store");
            bool existing = scenario != "first";
            if (existing) Pickup(p, ItemID.DirtBlock, 1);
            var acquisitions = (IDictionary)Get(feature, "acquisitions"); var identity = new ItemIdentity(ItemID.DirtBlock, 0);
            object chance = acquisitions[identity]; ulong started = chance == null ? 0 : (ulong)Get(chance, "Started");
            if (existing)
            {
                NativeToolsChecks.Frame(context, input);
                Require((ulong)Get(items, "Tick") > started && ownership.StoreBlocked && p.inventoryChestStack[12],
                    "a real pending native frame separates the acquisition ages before Receive(5)");
            }
            if (scenario == "late")
            {
                Set(storage, "Tick", (ulong)Get(Get(storage, "pending"), "Started") + 600); Call(storage, "Update");
                Require(ownership.StoreResult.State == ItemOperationState.TimedOut && ownership.StoreBlocked, "timeout retains this original store source");
            }
            var receiver = new MessageBuffer { whoAmI = 256 };
            NativeChestLocatorChecks.Receive(receiver, 5, w => { w.Write((byte)p.whoAmI); w.Write((short)(PlayerItemSlotID.Inventory0 + 12)); w.Write((short)60); w.Write((byte)0); w.Write((short)ItemID.DirtBlock); w.Write((byte)0); });
            Require(!p.inventoryChestStack[12] && ownership.StoreBlocked && p.inventory[12].stack == 60,
                "real Receive(5) unlocks native slot before this pending Store is settled");
            Pickup(p, ItemID.DirtBlock, 2); // No Storage.Update or Runtime update between reply and pickup.
            int fragment = Enumerable.Range(0, 58).First(i => i != 12 && p.inventory[i].type == ItemID.DirtBlock);
            int gained = existing ? 3 : 2;
            Require(p.inventory[12].stack == 60 && p.inventory[fragment].stack == gained, "original Store protection keeps real late pickup separate");
            if (chance == null) { chance = acquisitions[identity]; started = (ulong)Get(chance, "Started"); }
            else Require(ReferenceEquals(chance, acquisitions[identity]), "new growth retains the same live acquisition opportunity");
            Call(storage, "Update");
            Require(!ownership.StoreBlocked && ownership.StoreResult.ConfirmedQuantity == 40 && p.inventory[12].stack == 60 + gained && p.inventory[fragment].IsAir,
                "receive/pickup/update merges confirmed new quantities after sealing only the original forty stored items");
            object[] mapped = { null }; Require((bool)Call(world, "TryObserveAcquisition", mapped), "gap mapped observation");
            var destination = ((ItemInventoryObservation)mapped[0]).Slots.First(s => s.Slot == 12);
            if (scenario == "late") Require(acquisitions.Count == 0, "late physical cleanup does not renew an expired opportunity");
            else Require(ReferenceEquals(chance, acquisitions[identity]) && (ulong)Get(chance, "Started") == started && (bool)Call(chance, "Contains", destination),
                "reply gap mapping preserves opportunity age and its exact surviving member");
            Require(p.inventory.Where(i => i.type == ItemID.DirtBlock).Sum(i => i.stack) + ownership.StoreResult.ConfirmedQuantity == 100 + gained,
                "reply gap server movement and inventory conserve all old and newly accepted units");
            Console.WriteLine("PASS native receive/pickup/update " + scenario + " received=60 new=" + gained + " stored=40");
        }
        private static void Fishing(object context, object items, object storage, object world, ItemAutomationFeature feature)
        {
            object fishing = Get(context, "Fishing"), tools = Get(context, "Tools"), input = Get(context, "Input");
            var settings = (FishingSettings)Get(fishing, "Settings"); FishingOptions saved = settings.Value;
            var audit = new Harmony("JueMingR.Tests.StackingFishingProduct");
            MethodInfo give = typeof(Projectile).GetMethod("AI_061_FishingBobber_GiveItemToPlayer", Flags);
            audit.Patch(give, prefix: new HarmonyMethod(typeof(NativeInventoryStackingChecks), nameof(BeforeProduct)) { priority = Priority.First });
            try
            {
                Main.netMode = 0; Call(context, "UpdateRuntime");
                var p = (Player)typeof(NativeFishingStorageChecks).GetMethod("Reset", Flags).Invoke(null, new[] { context, fishing, tools, input });
                Main.netMode = 1; Call(context, "UpdateRuntime"); Configure(items, ItemAutomationSettings.Default);
                NativeFishingChecks.Save(fishing, new FishingOptions(auto: true, storeMode: 1));
                Projectile bobber = NativeFishingChecks.CastToWaiting(context, input);
                p.inventory[12].SetDefaults(ItemID.Bass); p.inventory[12].stack = 100;
                byte[][] requests = null;
                beforeProduct = () =>
                {
                    Call(world, "InvalidateObservation"); object[] observed = { null };
                    Require((bool)Call(world, "TryObserveAcquisition", observed), "pre-product current source observation available");
                    var inventory = (ItemInventoryObservation)observed[0]; packets.Clear();
                    var result = (ItemOperationResult)Call(storage, "Execute", new StoreItemsRequest(inventory.Session, inventory.Slots.Where(s => s.Slot == 12)));
                    Require(result.State == ItemOperationState.Executing && p.inventoryChestStack[12], "real independent storage begins before actual returning fishing product");
                    requests = packets.ToArray();
                };
                bobber.ai[1] = -120; bobber.localAI[1] = ItemID.Bass; bobber.localAI[2] = ItemID.Worm;
                for (int i = 0; i < 240 && p.inventory.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) == 100; i++)
                    NativeFishingChecks.Step(context, input, new Microsoft.Xna.Framework.Vector2(850, 718), false, 0);
                Require(requests != null && p.inventory.Where(x => x.type == ItemID.Bass).Sum(x => x.stack) == 101, "real automatic consumed pull grants exactly one Bass through the native product/GetItem chain");
                int fragment = Enumerable.Range(0, 58).Single(i => i != 12 && p.inventory[i].type == ItemID.Bass);
                var opportunities = (IDictionary)Get(feature, "fishingAcquisitions");
                object entry = opportunities[new ItemIdentity(ItemID.Bass, 0)];
                Require(entry != null, "returning native fishing product creates its existing dedicated opportunity");
                ulong started = (ulong)Get(entry, "Started"); long token = (long)Get(feature, "fishingToken");
                var authority = Serve(p, requests, ItemID.Bass, 0); packets.Clear(); var receiver = new MessageBuffer { whoAmI = 256 };
                foreach (byte[] frame in authority.Item3.Where(b => b[2] == 5)) { ReceiveFrame(receiver, frame); Call(storage, "Update"); }
                Require(p.inventory[12].stack == 101 && p.inventory[fragment].IsAir, "real direct fishing product consolidates after authoritative zero result");
                object[] current = { null }; Require((bool)Call(world, "TryObserveAcquisition", current), "post-fishing inventory available");
                Require((bool)Call(entry, "Contains", ((ItemInventoryObservation)current[0]).Slots.First(s => s.Slot == 12)) &&
                    (ulong)Get(entry, "Started") == started && (long)Get(feature, "fishingToken") == token,
                    "fishing opportunity maps its exact member while retaining its first age and owner token");
                Require(((IDictionary)Get(feature, "acquisitions")).Count == 0, "direct fishing does not manufacture ordinary acquisition permission");
                Slot(p, 12); Slot(p, fragment);
                Console.WriteLine("PASS I1/I2 actual auto-pull/product/GetItem plus server85/source5 and dedicated opportunity mapping.");
            }
            finally { beforeProduct = null; audit.Unpatch(give, HarmonyPatchType.All, audit.Id); NativeFishingChecks.Save(fishing, saved); }
        }
        private static void Slot(Player p, int slot)
        {
            var packet = packets.Single(b => b[2] == 5 && BitConverter.ToInt16(b, 4) == PlayerItemSlotID.Inventory0 + slot);
            Item actual = p.inventory[slot];
            Require(BitConverter.ToInt16(packet, 6) == actual.stack && packet[8] == actual.prefix && BitConverter.ToInt16(packet, 9) == actual.type && ((packet[11] & 1) != 0) == actual.favorited,
                "message5 serializes exact current physical slot including Air/prefix/favorite");
        }
        private static void AfkAcrossStorage(object context, object items, object storage, object world, ItemAutomationFeature feature)
        {
            object afk = Get(context, "Afk"), tools = Get(context, "Tools"), input = Get(context, "Input");
            bool enabled = (bool)Get(afk, "ModeEnabled"); int gap = (int)Get(afk, "GapMilliseconds");
            try
            {
                Call(afk, "SetModeEnabled", false); Main.netMode = 0; Call(context, "UpdateRuntime");
                Player p = NativeToolExecutionChecks.Reset(context, tools, input, ItemID.CopperPickaxe, 0, 0);
                Main.netMode = 1; Call(context, "UpdateRuntime");
                Call(Get(context, "Shell"), "CloseAndSubmitPosition"); p.releaseUseItem = true; p.delayUseItem = false; Main.blockMouse = false;
                NativeCombatCadenceChecks.Step(context, false, false, 0);
                Call(afk, "SetGapMilliseconds", 0); Call(afk, "SetModeEnabled", true);
                NativeQuickItemChecks.Until(() => { Call(afk, "Poll"); return (bool)Get(afk, "ControlsEnabled"); });
                NativeCombatCadenceChecks.Step(context, true, false, 0);
                Require((bool)Get(afk, "Running") && (int)Get(afk, "Starts") > 0, "one accepted physical gesture starts the actual non-rod AFK operation");
                Configure(items, ItemAutomationSettings.Default.WithEnabled(ItemActionKind.Stack, true));
                p.inventory[12].SetDefaults(ItemID.DirtBlock); p.inventory[12].stack = 100;
                Call(world, "InvalidateObservation"); object[] observed = { null };
                Require((bool)Call(world, "TryObserveAcquisition", observed), "AFK-running storage observes unrelated current material");
                var inventory = (ItemInventoryObservation)observed[0]; packets.Clear();
                var result = (ItemOperationResult)Call(storage, "Execute", new StoreItemsRequest(inventory.Session, inventory.Slots.Where(s => s.Slot == 12)));
                Require(result.State == ItemOperationState.Executing && p.inventoryChestStack[12], "unrelated real material storage locks its source while AFK owns the held item");
                byte[][] requests = packets.ToArray(); int starts = (int)Get(afk, "Starts");
                for (int i = 0; i < 40; i++) NativeCombatCadenceChecks.Step(context, false, false, 0);
                Require((bool)Get(afk, "Running") && (int)Get(afk, "Starts") == starts && !p.controlUseItem,
                    "real network wait crosses AFK Sample/Sync: intent remains and no new owned output starts");
                Pickup(p, ItemID.DirtBlock, 1);
                int fragment = Enumerable.Range(0, 58).Single(i => i != 12 && p.inventory[i].type == ItemID.DirtBlock);
                var authority = Serve(p, requests, ItemID.DirtBlock, 0); packets.Clear(); var receiver = new MessageBuffer { whoAmI = 256 };
                foreach (byte[] frame in authority.Item3.Where(b => b[2] == 5)) { ReceiveFrame(receiver, frame); Call(storage, "Update"); }
                Require(!p.inventoryChestStack[12] && p.inventory[12].stack == 101 && p.inventory[fragment].IsAir &&
                    (bool)Get(afk, "Running"), "real source5 releases the batch and consolidates while the same AFK run survives");
                for (int i = 0; i < 90 && (int)Get(afk, "Starts") == starts; i++) NativeCombatCadenceChecks.Step(context, false, false, 0);
                Require((int)Get(afk, "Starts") > starts && (bool)Get(afk, "Running"), "AFK resumes an actual owned operation after unlock without another physical click");
                Console.WriteLine("PASS I1/B2 actual AFK gesture/use + unrelated locked storage + Pickup + server85/source5/consolidation + no-click resume.");
            }
            finally { Call(afk, "SetModeEnabled", false); Call(afk, "SetGapMilliseconds", gap); Call(afk, "SetModeEnabled", enabled); }
        }
        private static void Capture(int __0)
        {
            if (Main.netMode != 1 && Main.netMode != 2 || __0 != 5 && __0 != 85 && __0 != 32) return;
            byte[] buffer = NetMessage.buffer[256].writeBuffer;
            int length = BitConverter.ToUInt16(buffer, 0);
            (Main.netMode == 2 ? serverPackets : packets).Add(buffer.Take(length).ToArray());
        }
        private static void ReceiveFrame(MessageBuffer receiver, byte[] frame)
        {
            Array.Copy(frame, 2, receiver.readBuffer, 0, frame.Length - 2); receiver.ResetReader();
            int kind; receiver.GetData(0, frame.Length - 2, out kind);
            Require(kind == frame[2], "real GetData consumes a serialized frame");
        }
        private static Tuple<int, int, byte[][]> Serve(Player client, byte[][] requests, int type, int capacity)
        {
            var players = Main.player; var chests = Main.chest; var clientShadow = Main.clientPlayer;
            MessageBuffer[] buffers = NetMessage.buffer;
            FieldInfo coordinates = AccessTools.Field(typeof(Chest), "_chestsByCoords"); object previousCoordinates = coordinates.GetValue(null);
            var remoteClients = (RemoteClient[])Netplay.Clients.Clone();
            int mode = Main.netMode, me = Main.myPlayer; bool dedicated = Main.dedServ;
            try
            {
                Main.player = Enumerable.Range(0, players.Length).Select(i => new Player { whoAmI = i, chest = -1 }).ToArray();
                Player authority = Main.player[client.whoAmI]; authority.active = true; authority.position = client.position;
                Main.clientPlayer = new Player(); Main.chest = new Chest[8000];
                coordinates.SetValue(null, new Dictionary<Microsoft.Xna.Framework.Point, Chest>());
                var chest = Chest.CreateWorldChest(0, 44, 40);
                for (int i = 0; i < chest.item.Length; i++) { chest.item[i].SetDefaults(ItemID.StoneBlock); chest.item[i].stack = chest.item[i].maxStack; }
                chest.item[0].SetDefaults(type); chest.item[0].stack = chest.item[0].maxStack - capacity;
                int before = chest.item[0].stack;
                for (int i = 0; i < Netplay.Clients.Length; i++) Netplay.Clients[i] = new RemoteClient { Id = i, State = 10 };
                // Normal server dispatch owns the same per-client buffer that
                // GetData receives. Keep that invariant in this isolated realm.
                // Server SendData examines every buffer's broadcast flag before
                // checking disconnected sockets. A client-only fixture leaves
                // those slots null; the normal server initializer does not.
                NetMessage.buffer = Enumerable.Range(0, buffers.Length).Select(i => new MessageBuffer { whoAmI = i }).ToArray();
                Main.netMode = 2; Main.dedServ = true; Main.myPlayer = 255; serverPackets.Clear();
                var receiver = NetMessage.buffer[client.whoAmI];
                foreach (byte[] frame in requests)
                {
                    if (frame[2] == 85) serverPackets.Clear();
                    Console.WriteLine("I1 server dispatch native kind=" + frame[2] + " sender=" + client.whoAmI + " capacity=" + capacity);
                    ReceiveFrame(receiver, frame);
                }
                int moved = chest.item[0].stack - before;
                int remaining = authority.inventory.Where(i => i.type == type).Sum(i => i.stack);
                Require(moved == capacity && serverPackets.Any(b => b[2] == 5), "native85 actually handles server chest capacity and serializes authoritative source5");
                return Tuple.Create(moved, remaining, serverPackets.ToArray());
            }
            finally
            {
                Main.netMode = mode; Main.dedServ = dedicated; Main.myPlayer = me; Main.player = players; Main.chest = chests; Main.clientPlayer = clientShadow;
                NetMessage.buffer = buffers;
                coordinates.SetValue(null, previousCoordinates);
                Array.Copy(remoteClients, Netplay.Clients, remoteClients.Length); serverPackets.Clear();
            }
        }
    }
}
